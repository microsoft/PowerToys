// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Services;

/// <summary>
/// Tracks the asynchronous open/close lifecycle of the PowerDisplay desktop flyout,
/// preserving the trigger source across queued reopens and preventing a tray-icon
/// click that dismissed the flyout from immediately reopening it on button-up.
/// </summary>
public sealed class PowerDisplayFlyoutState
{
    public const long ImplicitDismissGracePeriodMs = 200;

    private enum TrayDismissPhase
    {
        None,
        Holding,
        Released,
    }

    private TransitionState _state;
    private bool _explicitHideRequested;
    private bool _reopenPending;
    private int _reopenGeneration;
    private TriggerSource _pendingTriggerSource;
    private TrayDismissPhase _trayDismissPhase;
    private long? _pendingTrayDismissReleasedTickMs;
    private TrayIconBounds? _pendingTrayDismissBounds;

    public enum FlyoutAction
    {
        None,
        Show,
        Hide,
    }

    public enum TransitionState
    {
        Closed,
        Opening,
        Open,
        Closing,
    }

    public enum TriggerSource
    {
        CursorWorkArea,
        TrayIcon,
    }

    public readonly record struct Command(
        FlyoutAction Action,
        TriggerSource Source = TriggerSource.CursorWorkArea);

    public readonly record struct TrayPressResult(
        bool SuppressLeftButtonUp,
        Command FlyoutCommand);

    public TransitionState CurrentState => _state;

    public bool IsVisibleOrOpening => _state is TransitionState.Opening or TransitionState.Open;

    public bool HasPendingTrayDismiss => _trayDismissPhase != TrayDismissPhase.None;

    public TrayIconBounds? PendingTrayDismissBounds => _pendingTrayDismissBounds;

    private bool IsVisibilityRequested =>
        _state switch
        {
            TransitionState.Open => true,
            TransitionState.Opening => !_explicitHideRequested,
            _ => _reopenPending,
        };

    public Command RequestShow(TriggerSource triggerSource)
    {
        ClearPendingTrayDismiss();

        if (_state == TransitionState.Open)
        {
            return default;
        }

        if (_state == TransitionState.Closing)
        {
            _reopenPending = true;
            _pendingTriggerSource = triggerSource;
            return default;
        }

        if (_state == TransitionState.Closed)
        {
            _reopenPending = false;
            _reopenGeneration++;
        }

        _explicitHideRequested = false;

        // Forward Show in Closed (open) and Opening (cancel DesktopFlyout's deferred hide without restarting animation).
        return new Command(FlyoutAction.Show, triggerSource);
    }

    public Command RequestHide()
    {
        _reopenPending = false;
        _reopenGeneration++;
        ClearPendingTrayDismiss();

        if (_state is TransitionState.Opening or TransitionState.Open)
        {
            _explicitHideRequested = true;
            return new Command(FlyoutAction.Hide);
        }

        if (_state == TransitionState.Closing)
        {
            _explicitHideRequested = true;
        }

        return default;
    }

    public Command RequestToggle(TriggerSource triggerSource)
    {
        return IsVisibilityRequested
            ? RequestHide()
            : RequestShow(triggerSource);
    }

    public TrayPressResult HandleTrayLeftButtonDown(long nowTickMs, TrayIconBounds? currentTrayBounds = null)
    {
        if (_state == TransitionState.Open || (_state == TransitionState.Opening && !_explicitHideRequested))
        {
            return new TrayPressResult(SuppressLeftButtonUp: true, RequestHide());
        }

        if (_state == TransitionState.Opening)
        {
            // A hide is already pending during Opening; let WM_LBUTTONUP flow through
            // RequestToggle so the click can cancel the pending hide (or queue a reopen).
            return new TrayPressResult(SuppressLeftButtonUp: false, default);
        }

        if (_trayDismissPhase != TrayDismissPhase.None && _pendingTrayDismissBounds is TrayIconBounds dismissBounds)
        {
            var phase = _trayDismissPhase;
            var releasedAt = _pendingTrayDismissReleasedTickMs;
            ClearPendingTrayDismiss();

            bool matchesDismissBounds = currentTrayBounds is { IsValid: true } currentBounds
                && dismissBounds.IntersectsWith(currentBounds);
            bool matchesOriginalPress = phase == TrayDismissPhase.Holding
                || (releasedAt is long upAt
                    && nowTickMs - upAt >= 0
                    && nowTickMs - upAt <= ImplicitDismissGracePeriodMs);
            if (matchesDismissBounds && matchesOriginalPress)
            {
                // This WM_LBUTTONDOWN belongs to the original tray press that dismissed
                // the flyout. Suppress the paired WM_LBUTTONUP once so releasing the button
                // does not immediately reopen the flyout.
                if (_state == TransitionState.Closing)
                {
                    _reopenPending = false;
                    _reopenGeneration++;
                    _explicitHideRequested = true;
                }

                return new TrayPressResult(SuppressLeftButtonUp: true, default);
            }
        }

        return new TrayPressResult(SuppressLeftButtonUp: false, default);
    }

    /// <summary>
    /// Called when a new physical primary mouse button press begins. Any prior tray-dismiss
    /// press that has not yet delivered a tray notification has ended without triggering our
    /// icon, so the new press must not be suppressed.
    /// </summary>
    public void OnPhysicalPrimaryButtonDown()
    {
        ClearPendingTrayDismiss();
    }

    /// <summary>
    /// Called when the physical primary mouse button is released while a tray-dismiss press
    /// is being tracked.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the press ended inside the tray icon bounds and enters the
    /// brief post-release notification window; <see langword="false"/> when the press was
    /// canceled outside the icon (or no press was being held).
    /// </returns>
    public bool OnPhysicalPrimaryButtonUp(long nowTickMs, bool releasedInsideDismissBounds)
    {
        if (_trayDismissPhase != TrayDismissPhase.Holding)
        {
            return false;
        }

        if (!releasedInsideDismissBounds)
        {
            ClearPendingTrayDismiss();
            return false;
        }

        _trayDismissPhase = TrayDismissPhase.Released;
        _pendingTrayDismissReleasedTickMs = nowTickMs;
        return true;
    }

    /// <summary>
    /// Clears a released tray-dismiss press once its post-release delivery window has elapsed.
    /// </summary>
    public void OnTrayDismissReleaseGracePeriodElapsed(long nowTickMs)
    {
        if (_trayDismissPhase == TrayDismissPhase.Released
            && _pendingTrayDismissReleasedTickMs is long releasedAt)
        {
            long elapsedMs = nowTickMs - releasedAt;
            if (elapsedMs < 0 || elapsedMs > ImplicitDismissGracePeriodMs)
            {
                ClearPendingTrayDismiss();
            }
        }
    }

    public int? OnTransitionStateChanged(
        TransitionState state,
        long nowTickMs,
        TrayIconBounds? activeTrayPressBounds = null)
    {
        var previous = _state;
        _state = state;

        if (state is TransitionState.Opening or TransitionState.Open)
        {
            _reopenPending = false;
            _reopenGeneration++;
            _explicitHideRequested = false;
            ClearPendingTrayDismiss();
            return null;
        }

        if (state == TransitionState.Closing)
        {
            if (previous is TransitionState.Opening or TransitionState.Open
                && !_explicitHideRequested
                && activeTrayPressBounds is { IsValid: true } pressBounds)
            {
                _trayDismissPhase = TrayDismissPhase.Holding;
                _pendingTrayDismissBounds = pressBounds;
                _pendingTrayDismissReleasedTickMs = null;
            }
            else
            {
                ClearPendingTrayDismiss();
            }

            return null;
        }

        if (state == TransitionState.Closed)
        {
            if (_explicitHideRequested || _reopenPending)
            {
                ClearPendingTrayDismiss();
            }
            else if (previous == TransitionState.Closing)
            {
                // Preserve the tracked original press (Holding or Released) across Closing -> Closed.
                if (_trayDismissPhase == TrayDismissPhase.None || !_pendingTrayDismissBounds.HasValue)
                {
                    ClearPendingTrayDismiss();
                }
            }
            else if (previous is TransitionState.Opening or TransitionState.Open
                && activeTrayPressBounds is { IsValid: true } directPressBounds)
            {
                _trayDismissPhase = TrayDismissPhase.Holding;
                _pendingTrayDismissBounds = directPressBounds;
                _pendingTrayDismissReleasedTickMs = null;
            }
            else
            {
                ClearPendingTrayDismiss();
            }

            _explicitHideRequested = false;

            if (_reopenPending)
            {
                return _reopenGeneration;
            }
        }

        return null;
    }

    public Command ConsumePendingReopen(int generation)
    {
        if (_state == TransitionState.Closed && _reopenPending && generation == _reopenGeneration)
        {
            _reopenPending = false;
            _explicitHideRequested = false;
            ClearPendingTrayDismiss();
            return new Command(FlyoutAction.Show, _pendingTriggerSource);
        }

        return default;
    }

    private void ClearPendingTrayDismiss()
    {
        _trayDismissPhase = TrayDismissPhase.None;
        _pendingTrayDismissReleasedTickMs = null;
        _pendingTrayDismissBounds = null;
    }
}
