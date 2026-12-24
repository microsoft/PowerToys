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

    private TransitionState _state;
    private bool _explicitHideRequested;
    private bool _reopenPending;
    private int _reopenGeneration;
    private TriggerSource _pendingTriggerSource;
    private long? _lastImplicitCloseTickMs;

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

    private bool IsVisibilityRequested =>
        _state switch
        {
            TransitionState.Open => true,
            TransitionState.Opening => !_explicitHideRequested,
            _ => _reopenPending,
        };

    public Command RequestShow(TriggerSource triggerSource)
    {
        _lastImplicitCloseTickMs = null;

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
        _lastImplicitCloseTickMs = null;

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

    public TrayPressResult HandleTrayLeftButtonDown(long nowTickMs)
    {
        if (_state is TransitionState.Opening or TransitionState.Open)
        {
            return new TrayPressResult(SuppressLeftButtonUp: true, RequestHide());
        }

        if (_state == TransitionState.Closing)
        {
            if (_explicitHideRequested)
            {
                // Close was initiated explicitly (e.g., Escape, hotkey, or an earlier tray press)
                // rather than by focus loss from this click, so let WM_LBUTTONUP toggle normally.
                return new TrayPressResult(SuppressLeftButtonUp: false, default);
            }

            // Focus loss already started the close transition before WM_LBUTTONDOWN arrived.
            // Mark this close as handled so a subsequent click during Closing can queue a reopen,
            // cancel any queued reopen, and suppress the matching WM_LBUTTONUP.
            _reopenPending = false;
            _reopenGeneration++;
            _explicitHideRequested = true;
            return new TrayPressResult(SuppressLeftButtonUp: true, default);
        }

        if (_lastImplicitCloseTickMs is long closedAt)
        {
            long elapsedMs = nowTickMs - closedAt;
            if (elapsedMs >= 0 && elapsedMs <= ImplicitDismissGracePeriodMs)
            {
                // When Windows animations are disabled, DesktopFlyout completes its focus-loss
                // close synchronously before WM_LBUTTONDOWN reaches the tray icon window.
                _lastImplicitCloseTickMs = null;
                return new TrayPressResult(SuppressLeftButtonUp: true, default);
            }
        }

        return new TrayPressResult(SuppressLeftButtonUp: false, default);
    }

    public int? OnTransitionStateChanged(TransitionState state, long nowTickMs)
    {
        var previous = _state;
        _state = state;

        if (state is TransitionState.Opening or TransitionState.Open)
        {
            _reopenPending = false;
            _reopenGeneration++;
            _explicitHideRequested = false;
            _lastImplicitCloseTickMs = null;
            return null;
        }

        if (state == TransitionState.Closed)
        {
            bool closedImplicitly = previous != TransitionState.Closed && !_explicitHideRequested && !_reopenPending;
            _lastImplicitCloseTickMs = closedImplicitly ? nowTickMs : null;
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
            _lastImplicitCloseTickMs = null;
            return new Command(FlyoutAction.Show, _pendingTriggerSource);
        }

        return default;
    }
}
