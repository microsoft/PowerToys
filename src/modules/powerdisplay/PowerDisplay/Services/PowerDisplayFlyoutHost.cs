// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
    private const uint WmInput = 0x00FF;
    private const nuint SpiSetWorkArea = 0x002F;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;
    private const uint RidevRemove = 0x00000001;
    private const uint RidevInputSink = 0x00000100;
    private const ushort HidUsagePageGeneric = 0x01;
    private const ushort HidUsageGenericMouse = 0x02;
    private const ushort RiMouseLeftButtonDown = 0x0001;
    private const ushort RiMouseLeftButtonUp = 0x0002;
    private const ushort RiMouseRightButtonDown = 0x0004;
    private const ushort RiMouseRightButtonUp = 0x0008;
    private const int SmSwapButton = 23;

    private readonly SettingsUtils _settingsUtils;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly DispatcherQueueTimer _trayDismissExpiryTimer;
    private readonly nint _messageWindowHwnd;
    private readonly MainViewModel _viewModel;
    private readonly PowerDisplayFlyout _flyout;
    private readonly PowerDisplayFlyoutState _visibilityState = new();
    private readonly HotkeyService _hotkeyService;
    private readonly WindowMessageHook _messageHook;
    private readonly Queue<int> _pendingProfileIds = new();

    private Func<Rectangle?>? _getTrayIconBounds;
    private Func<Rectangle?>? _getActiveTrayPressBounds;
    private Func<TrayIconBounds?, bool>? _isCursorOverTrayDismissBounds;
    private DisplayArea? _activeDisplayArea;
    private CancellationTokenSource? _cliServerCts;
    private bool _hasInitialized;
    private bool _isDrainingPendingProfiles;
    private bool _isRawMouseTrackingActive;
    private bool _displayRefreshPending;
    private bool _displayModesRefreshNeeded;
    private bool _contentSizeChangedDuringOpening;
    private bool _disposed;

    public PowerDisplayFlyoutHost(WindowEx messageWindow, SettingsUtils settingsUtils)
    {
        ArgumentNullException.ThrowIfNull(messageWindow);
        _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _trayDismissExpiryTimer = _dispatcherQueue.CreateTimer();
        _trayDismissExpiryTimer.Interval = TimeSpan.FromMilliseconds(PowerDisplayFlyoutState.ImplicitDismissGracePeriodMs + 16);
        _trayDismissExpiryTimer.IsRepeating = false;
        _trayDismissExpiryTimer.Tick += OnTrayDismissExpiryTimerTick;

        Logger.LogInfo("PowerDisplayFlyoutHost: Initializing");

        _viewModel = new MainViewModel();
        _viewModel.InitializationCompleted += OnViewModelInitializationCompleted;

        _flyout = new PowerDisplayFlyout(_viewModel, HideFlyout, GetAdaptiveSubFlyoutMaxWidthDip);
        _flyout.TransitionStateChanged += OnFlyoutTransitionStateChanged;
        _flyout.ContentSizeChanged += OnFlyoutContentSizeChanged;
        _flyout.DisplayScaleChanged += OnFlyoutDisplayScaleChanged;

        // Register in-process hotkey on the hidden message window (CmdPal pattern).
        _messageWindowHwnd = messageWindow.GetWindowHandle();
        _hotkeyService = new HotkeyService(_settingsUtils, () => ToggleFlyout(PowerDisplayFlyoutState.TriggerSource.CursorWorkArea));
        _hotkeyService.Initialize(_messageWindowHwnd);

        // Subclass the message window to route WM_HOTKEY, raw mouse tracking, and display/work-area changes.
        _messageHook = new WindowMessageHook(messageWindow, (uMsg, wParam, lParam) =>
        {
            if (uMsg == WmInput && _isRawMouseTrackingActive)
            {
                HandleRawMouseInput(lParam);
                return false;
            }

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
        Func<Rectangle?> getActiveTrayPressBounds,
        Func<TrayIconBounds?, bool> isCursorOverTrayDismissBounds)
    {
        _getTrayIconBounds = getTrayIconBounds;
        _getActiveTrayPressBounds = getActiveTrayPressBounds;
        _isCursorOverTrayDismissBounds = isCursorOverTrayDismissBounds;
    }

    public void EnqueueProfileApplication(int profileId)
    {
        if (_disposed)
        {
            return;
        }

        _pendingProfileIds.Enqueue(profileId);
        if (_hasInitialized)
        {
            _ = DrainPendingProfileApplicationsAsync();
        }
        else
        {
            Logger.LogInfo($"[NamedPipe] Holding ApplyProfile id={profileId} until monitor discovery and startup restore complete");
        }
    }

    public void ShowFlyout(PowerDisplayFlyoutState.TriggerSource triggerSource)
    {
        if (_disposed)
        {
            return;
        }

        var command = _visibilityState.RequestShow(triggerSource);
        SyncRawMousePressTracking();
        ExecuteCommand(command);
    }

    public void HideFlyout()
    {
        if (_disposed)
        {
            return;
        }

        var command = _visibilityState.RequestHide();
        SyncRawMousePressTracking();
        ExecuteCommand(command);
    }

    public void ToggleFlyout(PowerDisplayFlyoutState.TriggerSource triggerSource)
    {
        if (_disposed)
        {
            return;
        }

        Logger.LogInfo($"ToggleFlyout: Called, state={_visibilityState.CurrentState}, triggerSource={triggerSource}");
        var command = _visibilityState.RequestToggle(triggerSource);
        SyncRawMousePressTracking();
        ExecuteCommand(command);
    }

    public bool HandleTrayLeftButtonDown()
    {
        if (_disposed)
        {
            return false;
        }

        var currentBounds = ToTrayIconBounds(_getTrayIconBounds?.Invoke());
        var result = _visibilityState.HandleTrayLeftButtonDown(Environment.TickCount64, currentBounds);
        SyncRawMousePressTracking();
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

        if (_pendingProfileIds.Count > 0)
        {
            _ = DrainPendingProfileApplicationsAsync();
        }
    }

    private async Task DrainPendingProfileApplicationsAsync()
    {
        if (_isDrainingPendingProfiles)
        {
            return;
        }

        _isDrainingPendingProfiles = true;
        try
        {
            while (!_disposed && _pendingProfileIds.Count > 0)
            {
                var profileId = _pendingProfileIds.Dequeue();
                Logger.LogInfo($"[NamedPipe] Applying profile id: {profileId}");
                await _viewModel.ApplyProfileByIdAsync(profileId);
            }
        }
        finally
        {
            _isDrainingPendingProfiles = false;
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
        TrayIconBounds? activeTrayPressBounds = null;
        if (transitionState is PowerDisplayFlyoutState.TransitionState.Closing or PowerDisplayFlyoutState.TransitionState.Closed
            && _visibilityState.IsVisibleOrOpening
            && ToTrayIconBounds(_getActiveTrayPressBounds?.Invoke()) is { IsValid: true } pressedBounds
            && TryEnsureRawMousePressTracking())
        {
            activeTrayPressBounds = pressedBounds;
        }

        var pendingReopenGeneration = _visibilityState.OnTransitionStateChanged(
            transitionState,
            Environment.TickCount64,
            activeTrayPressBounds);

        SyncRawMousePressTracking();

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

        var command = _visibilityState.ConsumePendingReopen(generation);
        SyncRawMousePressTracking();
        ExecuteCommand(command);
    }

    private bool TryEnsureRawMousePressTracking()
    {
        if (_isRawMouseTrackingActive)
        {
            return true;
        }

        if (_disposed || _messageWindowHwnd == 0)
        {
            return false;
        }

        var device = new RawInputDevice
        {
            UsagePage = HidUsagePageGeneric,
            Usage = HidUsageGenericMouse,
            Flags = RidevInputSink,
            TargetHwnd = _messageWindowHwnd,
        };

        if (RegisterRawInputDevices(ref device, 1, (uint)Unsafe.SizeOf<RawInputDevice>()))
        {
            _isRawMouseTrackingActive = true;
            return true;
        }

        return false;
    }

    private void SyncRawMousePressTracking()
    {
        if (!_visibilityState.HasPendingTrayDismiss)
        {
            StopRawMousePressTracking();
        }
    }

    private void StopRawMousePressTracking()
    {
        _trayDismissExpiryTimer.Stop();

        if (!_isRawMouseTrackingActive)
        {
            return;
        }

        _isRawMouseTrackingActive = false;

        var device = new RawInputDevice
        {
            UsagePage = HidUsagePageGeneric,
            Usage = HidUsageGenericMouse,
            Flags = RidevRemove,
            TargetHwnd = 0,
        };

        _ = RegisterRawInputDevices(ref device, 1, (uint)Unsafe.SizeOf<RawInputDevice>());
    }

    private void HandleRawMouseInput(nint rawInputHandle)
    {
        uint size = (uint)Unsafe.SizeOf<RawInputMouseData>();
        if (GetRawInputData(
                rawInputHandle,
                RidInput,
                out var raw,
                ref size,
                (uint)Unsafe.SizeOf<RawInputHeader>()) == unchecked((uint)-1)
            || raw.Header.Type != RimTypeMouse)
        {
            return;
        }

        bool swapped = GetSystemMetrics(SmSwapButton) != 0;
        ushort primaryDownFlag = swapped ? RiMouseRightButtonDown : RiMouseLeftButtonDown;
        ushort primaryUpFlag = swapped ? RiMouseRightButtonUp : RiMouseLeftButtonUp;
        ushort buttonFlags = raw.Mouse.ButtonFlags;

        if ((buttonFlags & primaryDownFlag) != 0)
        {
            _visibilityState.OnPhysicalPrimaryButtonDown();
            SyncRawMousePressTracking();
        }
        else if ((buttonFlags & primaryUpFlag) != 0)
        {
            bool releasedInsideBounds = _isCursorOverTrayDismissBounds?.Invoke(_visibilityState.PendingTrayDismissBounds) == true;
            if (_visibilityState.OnPhysicalPrimaryButtonUp(Environment.TickCount64, releasedInsideBounds))
            {
                _trayDismissExpiryTimer.Stop();
                _trayDismissExpiryTimer.Start();
            }

            SyncRawMousePressTracking();
        }
    }

    private void OnTrayDismissExpiryTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed)
        {
            return;
        }

        _visibilityState.OnTrayDismissReleaseGracePeriodElapsed(Environment.TickCount64);
        SyncRawMousePressTracking();
    }

    private static TrayIconBounds? ToTrayIconBounds(Rectangle? rect)
    {
        return rect is Rectangle r
            ? new TrayIconBounds(r.Left, r.Top, r.Right, r.Bottom)
            : null;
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

        _pendingProfileIds.Clear();
        _trayDismissExpiryTimer.Tick -= OnTrayDismissExpiryTimerTick;
        StopRawMousePressTracking();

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

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(
        ref RawInputDevice pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint GetRawInputData(
        nint hRawInput,
        uint uiCommand,
        out RawInputMouseData pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint TargetHwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public nint Device;
        public nuint WParam;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RawMouse
    {
        [FieldOffset(0)]
        public ushort Flags;

        [FieldOffset(4)]
        public ushort ButtonFlags;

        [FieldOffset(6)]
        public ushort ButtonData;

        [FieldOffset(8)]
        public uint RawButtons;

        [FieldOffset(12)]
        public int LastX;

        [FieldOffset(16)]
        public int LastY;

        [FieldOffset(20)]
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputMouseData
    {
        public RawInputHeader Header;
        public RawMouse Mouse;
    }
}
