// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Threading;
using DesktopFlyouts;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using PowerDisplay.Common.Services;
using PowerDisplay.Configuration;
using PowerDisplay.Helpers;
using PowerDisplay.ViewModels;
using Windows.Graphics;
using WinUIEx;

namespace PowerDisplay.Services;

/// <summary>
/// Coordinates PowerDisplay's DesktopFlyout lifecycle, global hotkey and WM_DISPLAYCHANGE
/// routing, CLI pipe server startup, and trigger-aware positioning.
/// </summary>
internal sealed partial class PowerDisplayFlyoutHost : IDisposable
{
    private const uint WmSettingChange = 0x001A;
    private const uint WmDisplayChange = 0x007E;
    private const nuint SpiSetWorkArea = 0x002F;

    private readonly SettingsUtils _settingsUtils;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly MainViewModel _viewModel;
    private readonly PowerDisplayFlyout _flyout;
    private readonly PowerDisplayFlyoutState _visibilityState = new();
    private readonly HotkeyService _hotkeyService;
    private readonly WindowMessageHook _messageHook;

    private Func<Rectangle?>? _getTrayIconBounds;
    private Func<Rectangle?>? _getActiveTrayPressBounds;
    private Rectangle? _pendingTrayDismissBounds;
    private DisplayArea? _activeDisplayArea;
    private CancellationTokenSource? _cliServerCts;
    private bool _hasInitialized;
    private bool _displayRefreshPending;
    private bool _displayModesRefreshNeeded;
    private bool _contentSizeChangedDuringOpening;
    private bool _disposed;

    public PowerDisplayFlyoutHost(WindowEx messageWindow, SettingsUtils settingsUtils)
    {
        ArgumentNullException.ThrowIfNull(messageWindow);
        _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        Logger.LogInfo("PowerDisplayFlyoutHost: Initializing");

        _viewModel = new MainViewModel();
        _viewModel.InitializationCompleted += OnViewModelInitializationCompleted;

        _flyout = new PowerDisplayFlyout(_viewModel, HideFlyout, GetAdaptiveSubFlyoutMaxWidthDip);
        _flyout.TransitionStateChanged += OnFlyoutTransitionStateChanged;
        _flyout.ContentSizeChanged += OnFlyoutContentSizeChanged;
        _flyout.DisplayScaleChanged += OnFlyoutDisplayScaleChanged;

        // Register in-process hotkey on the hidden message window (CmdPal pattern).
        var hwnd = messageWindow.GetWindowHandle();
        _hotkeyService = new HotkeyService(_settingsUtils, () => ToggleFlyout(PowerDisplayFlyoutState.TriggerSource.CursorWorkArea));
        _hotkeyService.Initialize(hwnd);

        // Subclass the message window to route WM_HOTKEY and observe display/work-area changes.
        _messageHook = new WindowMessageHook(messageWindow, (uMsg, wParam, _) =>
        {
            if (uMsg == WmDisplayChange)
            {
                // WM_DISPLAYCHANGE can arrive re-entrantly while our own ChangeDisplaySettingsEx
                // call is still inside a ComboBox selection handler, so defer and coalesce re-reads.
                ScheduleDisplayRefresh(refreshDisplayModes: true);
                return false;
            }

            if (uMsg == WmSettingChange && wParam == SpiSetWorkArea)
            {
                ScheduleDisplayRefresh(refreshDisplayModes: false);
                return false;
            }

            return _hotkeyService.HandleMessage(uMsg, wParam);
        });

        Logger.LogInfo("PowerDisplayFlyoutHost: Initialization completed");
    }

    public MainViewModel ViewModel => _viewModel;

    public void SetTrayIconProviders(
        Func<Rectangle?> getTrayIconBounds,
        Func<Rectangle?> getActiveTrayPressBounds)
    {
        _getTrayIconBounds = getTrayIconBounds;
        _getActiveTrayPressBounds = getActiveTrayPressBounds;
    }

    public void ShowFlyout(PowerDisplayFlyoutState.TriggerSource triggerSource)
    {
        if (_disposed)
        {
            return;
        }

        ExecuteCommand(_visibilityState.RequestShow(triggerSource));
    }

    public void HideFlyout()
    {
        if (_disposed)
        {
            return;
        }

        ExecuteCommand(_visibilityState.RequestHide());
    }

    public void ToggleFlyout(PowerDisplayFlyoutState.TriggerSource triggerSource)
    {
        if (_disposed)
        {
            return;
        }

        Logger.LogInfo($"ToggleFlyout: Called, state={_visibilityState.CurrentState}, triggerSource={triggerSource}");
        ExecuteCommand(_visibilityState.RequestToggle(triggerSource));
    }

    public bool HandleTrayLeftButtonDown()
    {
        if (_disposed)
        {
            return false;
        }

        bool matchesDismissBounds = true;
        if (_pendingTrayDismissBounds is Rectangle dismissBounds)
        {
            _pendingTrayDismissBounds = null;
            if (_getTrayIconBounds?.Invoke() is Rectangle currentBounds)
            {
                matchesDismissBounds = dismissBounds.IntersectsWith(currentBounds);
            }
        }

        var result = _visibilityState.HandleTrayLeftButtonDown(Environment.TickCount64, matchesDismissBounds);
        ExecuteCommand(result.FlyoutCommand);
        return result.SuppressLeftButtonUp;
    }

    public void ReloadHotkeySettings()
    {
        if (_disposed)
        {
            return;
        }

        _hotkeyService.ReloadSettings();
    }

    private void OnViewModelInitializationCompleted(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _hasInitialized = true;
        Logger.LogInfo("PowerDisplayFlyoutHost: Initialization completed via ViewModel event");

        // Start the CLI pipe server once, immediately after monitor discovery.
        if (_cliServerCts is null)
        {
            _cliServerCts = new CancellationTokenSource();
            var handler = new PowerDisplay.Ipc.CliRequestHandler(_viewModel, _dispatcherQueue);
            new PowerDisplay.Ipc.CliPipeServer(handler, new PowerDisplay.Ipc.ManagedCliLogger()).Start(_cliServerCts.Token);
            Logger.LogInfo("PowerDisplayFlyoutHost: CLI pipe server started");
        }
    }

    private void ExecuteCommand(PowerDisplayFlyoutState.Command command)
    {
        if (_disposed || command.Action == PowerDisplayFlyoutState.FlyoutAction.None)
        {
            return;
        }

        if (command.Action == PowerDisplayFlyoutState.FlyoutAction.Show)
        {
            _pendingTrayDismissBounds = null;

            if (_flyout.TransitionState == DesktopFlyoutTransitionState.Opening)
            {
                // Cancel DesktopFlyout's deferred hide without restarting the opening animation
                // or overwriting the active display metrics of the in-flight show.
                _flyout.Show(CreateCursorWorkAreaPosition());
                return;
            }

            if (!_hasInitialized)
            {
                Logger.LogWarning("ShowFlyout: ViewModel not fully initialized yet, showing anyway");
            }
            else
            {
                // Re-query display modes so refresh-rate controls reflect external display changes.
                _viewModel.RefreshDisplayModes();
            }

            var (position, targetDisplay) = ResolvePosition(command.Source);
            _activeDisplayArea = targetDisplay;
            _flyout.UpdateAdaptiveMaxHeight(GetAdaptiveMaxHeightDip(targetDisplay));
            _flyout.Show(position);
        }
        else if (command.Action == PowerDisplayFlyoutState.FlyoutAction.Hide)
        {
            _pendingTrayDismissBounds = null;
            _flyout.Hide();
        }
    }

    private (DesktopFlyoutPosition Position, DisplayArea? TargetDisplay) ResolvePosition(
        PowerDisplayFlyoutState.TriggerSource triggerSource)
    {
        DesktopFlyoutPosition position;
        DisplayArea? targetDisplay = null;

        if (triggerSource == PowerDisplayFlyoutState.TriggerSource.TrayIcon)
        {
            var initialBounds = _getTrayIconBounds?.Invoke();
            if (initialBounds is Rectangle trayBounds)
            {
                targetDisplay = GetDisplayAreaForRect(trayBounds);
                position = DesktopFlyoutPosition.FromTrayIconBounds(GetLiveBounds);

                Rectangle? GetLiveBounds()
                {
                    // Use the bounds already queried for the initial show, then query the Shell for live updates.
                    var bounds = initialBounds;
                    initialBounds = null;
                    return bounds ?? _getTrayIconBounds?.Invoke();
                }
            }
            else
            {
                position = CreateCursorWorkAreaPosition();
            }
        }
        else
        {
            position = CreateCursorWorkAreaPosition();
        }

        if (targetDisplay is null && FlyoutWindowHelper.TryGetDisplayAreaAtCursor(out var cursorDisplay))
        {
            targetDisplay = cursorDisplay;
        }

        return (position, targetDisplay);
    }

    private static DesktopFlyoutPosition CreateCursorWorkAreaPosition() =>
        DesktopFlyoutPosition.InWorkArea(
            DesktopFlyoutWorkAreaPosition.BottomRight,
            DesktopFlyoutMonitorSelection.Cursor);

    private static DisplayArea? GetDisplayAreaForRect(Rectangle rect)
    {
        int centerX = rect.Left + (rect.Width / 2);
        int centerY = rect.Top + (rect.Height / 2);
        return DisplayArea.GetFromPoint(new PointInt32(centerX, centerY), DisplayAreaFallback.Nearest);
    }

    private static int GetAdaptiveMaxHeightDip(DisplayArea? displayArea)
    {
        if (displayArea is null)
        {
            return AppConstants.UI.WindowMaxHeightDip;
        }

        double dpiScale = FlyoutWindowHelper.GetDpiScale(displayArea);
        int workAreaHeightDip = FlyoutWindowHelper.ScaleToDip(displayArea.WorkArea.Height, dpiScale);
        int adaptiveMaxHeight = (int)Math.Floor(workAreaHeightDip * AppConstants.UI.WindowMaxWorkAreaHeightRatio);
        return Math.Max(AppConstants.UI.WindowMinHeightDip, adaptiveMaxHeight);
    }

    private double GetAdaptiveSubFlyoutMaxWidthDip()
    {
        var displayArea = _activeDisplayArea;
        if (displayArea is null && !FlyoutWindowHelper.TryGetDisplayAreaAtCursor(out displayArea))
        {
            return AppConstants.UI.FlyoutContextMenuMaxWidthDip;
        }

        if (displayArea is null)
        {
            return AppConstants.UI.FlyoutContextMenuMaxWidthDip;
        }

        double dpiScale = FlyoutWindowHelper.GetDpiScale(displayArea);
        int workAreaWidthDip = FlyoutWindowHelper.ScaleToDip(displayArea.WorkArea.Width, dpiScale);
        double adaptiveMaxWidthDip = Math.Floor(workAreaWidthDip * AppConstants.UI.FlyoutContextMenuMaxWorkAreaWidthRatio);

        return Math.Max(
            AppConstants.UI.FlyoutContextMenuMaxWidthDip,
            Math.Min(AppConstants.UI.FlyoutContextMenuAdaptiveMaxWidthDip, adaptiveMaxWidthDip));
    }

    private void ScheduleDisplayRefresh(bool refreshDisplayModes)
    {
        _displayModesRefreshNeeded |= refreshDisplayModes;
        if (_displayRefreshPending)
        {
            return;
        }

        _displayRefreshPending = _dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            bool shouldRefreshDisplayModes = _displayModesRefreshNeeded;
            _displayRefreshPending = false;
            _displayModesRefreshNeeded = false;

            if (_disposed)
            {
                return;
            }

            if (shouldRefreshDisplayModes)
            {
                _viewModel.RefreshDisplayModes();
            }

            RefreshActiveDisplayMetrics();
        });

        if (!_displayRefreshPending)
        {
            _displayModesRefreshNeeded = false;
        }
    }

    private void RefreshActiveDisplayMetrics()
    {
        if (!_visibilityState.IsVisibleOrOpening)
        {
            return;
        }

        var displayArea = ResolveActiveDisplayArea();
        if (displayArea is null)
        {
            return;
        }

        _activeDisplayArea = displayArea;
        int maxHeightDip = GetAdaptiveMaxHeightDip(displayArea);
        Logger.LogTrace($"RefreshActiveDisplayMetrics: displayId={displayArea.DisplayId.Value}, workArea={displayArea.WorkArea.Width}x{displayArea.WorkArea.Height}, maxHeightDip={maxHeightDip}");
        bool maxHeightChanged = _flyout.UpdateAdaptiveMaxHeight(maxHeightDip);
        if (maxHeightChanged && _flyout.TransitionState == DesktopFlyoutTransitionState.Opening)
        {
            _contentSizeChangedDuringOpening = true;
        }
    }

    private DisplayArea? ResolveActiveDisplayArea()
    {
        if (_flyout.TryGetCurrentDisplayArea() is { } flyoutDisplay)
        {
            return flyoutDisplay;
        }

        if (_activeDisplayArea is { } previousDisplay
            && DisplayArea.GetFromDisplayId(previousDisplay.DisplayId) is { } refreshedDisplay)
        {
            return refreshedDisplay;
        }

        return FlyoutWindowHelper.TryGetDisplayAreaAtCursor(out var cursorDisplay)
            ? cursorDisplay
            : null;
    }

    private void OnFlyoutContentSizeChanged(object? sender, EventArgs e)
    {
        if (!_disposed && _flyout.TransitionState == DesktopFlyoutTransitionState.Opening)
        {
            _contentSizeChangedDuringOpening = true;
        }
    }

    private void OnFlyoutDisplayScaleChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            ScheduleDisplayRefresh(refreshDisplayModes: false);
        }
    }

    private void OnFlyoutTransitionStateChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var transitionState = MapTransitionState(_flyout.TransitionState);
        bool dismissedByTrayPress = false;
        if (transitionState is PowerDisplayFlyoutState.TransitionState.Closing or PowerDisplayFlyoutState.TransitionState.Closed
            && _visibilityState.IsVisibleOrOpening)
        {
            if (_getActiveTrayPressBounds?.Invoke() is Rectangle pressedBounds)
            {
                dismissedByTrayPress = true;
                _pendingTrayDismissBounds = pressedBounds;
            }
            else
            {
                _pendingTrayDismissBounds = null;
            }
        }
        else if (transitionState is PowerDisplayFlyoutState.TransitionState.Opening or PowerDisplayFlyoutState.TransitionState.Open)
        {
            _pendingTrayDismissBounds = null;
        }

        var pendingReopenGeneration = _visibilityState.OnTransitionStateChanged(
            transitionState,
            Environment.TickCount64,
            dismissedByTrayPress);

        switch (transitionState)
        {
            case PowerDisplayFlyoutState.TransitionState.Opening:
                _contentSizeChangedDuringOpening = false;
                break;

            case PowerDisplayFlyoutState.TransitionState.Open:
                if (_contentSizeChangedDuringOpening)
                {
                    _contentSizeChangedDuringOpening = false;
                    _flyout.RefreshOpenLayout();
                }

                break;

            case PowerDisplayFlyoutState.TransitionState.Closed:
                _contentSizeChangedDuringOpening = false;
                if (pendingReopenGeneration is int generation)
                {
                    // Replay on the next dispatcher turn after CompleteClose finishes tearing down the closed state.
                    _dispatcherQueue.TryEnqueue(() => ReplayPendingShow(generation));
                }

                break;
        }
    }

    private void ReplayPendingShow(int generation)
    {
        if (_disposed)
        {
            return;
        }

        ExecuteCommand(_visibilityState.ConsumePendingReopen(generation));
    }

    private static PowerDisplayFlyoutState.TransitionState MapTransitionState(DesktopFlyoutTransitionState transitionState)
    {
        return transitionState switch
        {
            DesktopFlyoutTransitionState.Opening => PowerDisplayFlyoutState.TransitionState.Opening,
            DesktopFlyoutTransitionState.Open => PowerDisplayFlyoutState.TransitionState.Open,
            DesktopFlyoutTransitionState.Closing => PowerDisplayFlyoutState.TransitionState.Closing,
            _ => PowerDisplayFlyoutState.TransitionState.Closed,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _cliServerCts?.Cancel();
        _cliServerCts?.Dispose();
        _cliServerCts = null;

        _viewModel.InitializationCompleted -= OnViewModelInitializationCompleted;
        _flyout.TransitionStateChanged -= OnFlyoutTransitionStateChanged;
        _flyout.ContentSizeChanged -= OnFlyoutContentSizeChanged;
        _flyout.DisplayScaleChanged -= OnFlyoutDisplayScaleChanged;

        _hotkeyService.Dispose();
        _messageHook.Dispose();
        _flyout.Dispose();
        _viewModel.Dispose();
        GC.SuppressFinalize(this);
    }
}
