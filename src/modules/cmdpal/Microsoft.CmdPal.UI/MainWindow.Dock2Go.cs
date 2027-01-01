// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using WinUIEx;
using VirtualKey = Windows.System.VirtualKey;

namespace Microsoft.CmdPal.UI;

public sealed partial class MainWindow
{
    private SettingsModel? _lastDock2GoSettings;
    private Dock2GoControl? _dock2Go;
    private double _dock2GoHeight;
    private Dock2GoLayout.PlacementLimit? _dock2GoPlacementLimit;
    private bool _dock2GoEditSpaceReserved;
    private RectInt32[] _dock2GoClientBounds = [];
    private DispatcherQueueTimer? _dock2GoVisibilityTimer;
    private int? _dock2GoRevealBandCount;

    internal bool IsEditingDock2Go => _dock2Go?.IsEditing == true;

    internal bool CanEditDock2Go => _dock2Go is { IsEnabled: true } && !_isLoadedFromDock && !_dialogFullExpandActive;

    private bool HasDock2GoContent => _dock2Go is { IsEnabled: true } dock &&
        (dock.IsEditing || dock.BandCount >= (_dock2GoRevealBandCount ?? 1));

    internal void BeginDock2GoEditing(PinnedCommandSettings? band)
    {
        if (IsVisibleToUser && CanEditDock2Go)
        {
            _dock2Go?.BeginEditing(band);
        }
    }

    private void ApplyDock2GoSettings(SettingsModel settings)
    {
        var wasEnabled = _lastDock2GoSettings?.EnableDock2Go;
        var sizeChanged = _lastDock2GoSettings is { } previous && settings.Dock2GoSize != previous.Dock2GoSize;
        _lastDock2GoSettings = settings;
        if (settings.EnableDock2Go)
        {
            if (_dock2Go is null)
            {
                var services = App.Current.Services;
                var commands = services.GetRequiredService<TopLevelCommandManager>();
                var viewModel = new Dock2GoViewModel(
                    commands,
                    services.GetRequiredService<ISettingsService>(),
                    services.GetRequiredService<IContextMenuFactory>(),
                    services.GetRequiredService<TaskScheduler>());
                var imageTemplate = (DataTemplate)WindowLayout.Resources["PaletteBackgroundImageTemplate"];
                _dock2Go = new Dock2GoControl(viewModel, commands, ViewModel, imageTemplate, RootElement.ShadowPadding);
                _dock2Go.LayoutChanged += Dock2Go_LayoutChanged;
                _dock2Go.ViewportChanged += Dock2Go_ViewportChanged;
                _dock2Go.FocusReturnRequested += Dock2Go_FocusReturnRequested;
                _dock2Go.SetIsInputActive(RootElement.IsInputActive);
                Dock2GoHost.Content = _dock2Go;
                ScheduleBackdropUpdate();
            }

            _dock2Go.IsPaletteVisible = IsVisibleToUser && Dock2GoHost.Visibility == Visibility.Visible;
            _dock2Go.StackFromRight = settings.Dock2GoStackFromRight;
            _dock2Go.SetBandLayout(new Dock2GoLayout(settings.Dock2GoSize));
            _dock2Go.ViewModel.UpdatePins(settings);
            if (wasEnabled == false && IsVisibleToUser)
            {
                _dock2GoVisibilityTimer?.Stop();
                _dock2Go.IsEnabled = true;
                _dock2Go.IsHitTestVisible = true;
                _dock2GoRevealBandCount = Dock2GoLayout.GetRevealBandCount(
                    _dock2Go.BandCount,
                    _dock2Go.ViewModel.Bands.Count,
                    _dock2Go.ViewModel.PendingPinCount);
                if (_dock2GoRevealBandCount > 1)
                {
                    // Reveal the initial layout together, but don't wait indefinitely for an empty or stalled band.
                    StartDock2GoVisibilityTimer(TimeSpan.FromSeconds(1));
                }
            }
        }
        else if (IsVisibleToUser && Dock2GoHost.Visibility == Visibility.Visible && _dock2Go is { } dock)
        {
            if (dock.IsEnabled)
            {
                var returnFocus = FocusManager.GetFocusedElement(WindowLayout.XamlRoot) is FrameworkElement focused &&
                    ReferenceEquals(focused.FindAscendant<Dock2GoControl>(), dock);
                dock.CancelBandDrag();
                dock.CloseMenu();
                dock.IsPaletteVisible = false;
                dock.IsEnabled = false;
                dock.IsHitTestVisible = false;
                if (returnFocus)
                {
                    ShellContent.FocusFromDock2Go();
                }

                if (dock.CanAnimate)
                {
                    dock.AnimateVisibility(show: false);
                    StartDock2GoVisibilityTimer(Dock2GoControl.ExitDuration);
                    return;
                }
            }
        }
        else
        {
            DetachDock2Go();
        }

        RefreshDock2GoPlacement(repositionWindow: sizeChanged);
    }

    private void DetachDock2Go()
    {
        _dock2GoRevealBandCount = null;
        _dock2GoVisibilityTimer?.Stop();
        if (_dock2Go is { } dock)
        {
            dock.LayoutChanged -= Dock2Go_LayoutChanged;
            dock.ViewportChanged -= Dock2Go_ViewportChanged;
            dock.FocusReturnRequested -= Dock2Go_FocusReturnRequested;
            dock.Detach();
            Dock2GoHost.Content = null;
            _dock2Go = null;
        }
    }

    private void UpdateDock2GoSettings(ISettingsService service, SettingsModel settings)
    {
        if (settings.HasDock2GoChanges(_lastDock2GoSettings))
        {
            DispatcherQueue.TryEnqueue(() => ApplyDock2GoSettings(service.Settings));
        }
    }

    private void Dock2Go_FocusReturnRequested(object? sender, EventArgs e)
    {
        ShellContent.FocusFromDock2Go();
    }

    private void StartDock2GoVisibilityTimer(TimeSpan duration)
    {
        if (_dock2GoVisibilityTimer is null)
        {
            _dock2GoVisibilityTimer = DispatcherQueue.CreateTimer();
            _dock2GoVisibilityTimer.IsRepeating = false;
            _dock2GoVisibilityTimer.Tick += Dock2GoVisibilityTimer_Tick;
        }

        _dock2GoVisibilityTimer.Interval = duration;
        _dock2GoVisibilityTimer.Start();
    }

    private void Dock2GoVisibilityTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_dock2GoRevealBandCount is not null)
        {
            _dock2GoRevealBandCount = 1;
        }

        // Keep the loaded tiles until the palette closes so re-enabling can reuse them.
        RefreshDock2GoPlacement();
    }

    private void WindowLayout_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Escape or VirtualKey.F6) || _dock2Go is not { } dock)
        {
            return;
        }

        if (e.Key == VirtualKey.Escape && dock.CancelBandDrag())
        {
            e.Handled = true;
            return;
        }

        if (!IsVisibleToUser ||
            Dock2GoHost.Visibility != Visibility.Visible ||
            dock.IsMenuOpen ||
            FocusManager.GetFocusedElement(WindowLayout.XamlRoot) is not FrameworkElement focused)
        {
            return;
        }

        var isDockFocused = ReferenceEquals(focused, dock) || ReferenceEquals(focused.FindAscendant<Dock2GoControl>(), dock);
        if (e.Key == VirtualKey.Escape)
        {
            if (isDockFocused && dock.EndEditing(save: false))
            {
                e.Handled = true;
            }

            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        if (modifiers.Ctrl || modifiers.Alt || modifiers.Win)
        {
            return;
        }

        if (isDockFocused)
        {
            if (!e.KeyStatus.WasKeyDown)
            {
                ShellContent.FocusFromDock2Go();
            }

            e.Handled = true;
        }
        else if (ShellContent.CanSwitchFocusToDock2Go(focused))
        {
            e.Handled = e.KeyStatus.WasKeyDown || dock.TryFocusBand();
        }

        if (e.Handled)
        {
            _accessKeyMode.Exit();
        }
    }

    private void Dock2Go_LayoutChanged(object? sender, EventArgs e)
    {
        RefreshDock2GoPlacement();
    }

    private void Dock2Go_ViewportChanged(object? sender, EventArgs e)
    {
        UpdateRegionsForCustomTitleBar();
    }

    private void RefreshDock2GoPlacement(bool repositionWindow = false)
    {
        if (!IsVisibleToUser || _isShowing || _isLoadedFromDock || (_dock2Go is null && _dock2GoHeight == 0))
        {
            return;
        }

        var editing = _dock2Go is { IsEnabled: true, IsEditing: true };
        var emptied = _dock2GoHeight > 0 && _dock2Go is { BandCount: 0, ViewModel.DisplayedPins.Count: 0 } && !editing;
        if (repositionWindow || (!_dialogFullExpandActive && (editing != _dock2GoEditSpaceReserved || emptied || (_dock2GoHeight == 0 && HasDock2GoContent))))
        {
            MovePaletteWindow(GetPaletteBoundsFromCurrentWindow());
        }
        else
        {
            UpdateDock2GoViewport();
        }

        if (!repositionWindow)
        {
            HandleExpandCompactOnUiThread(_lastExpandRequested);
        }
    }

    private RectInt32 GetPaletteBoundsFromCurrentWindow()
    {
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        var dpi = (int)this.GetDpiForWindow();
        var windowBounds = new RectInt32(position.X, position.Y, size.Width, size.Height);
        var display = _dock2GoPlacementLimit is null ? null : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        return Dock2GoLayout.GetPaletteBounds(windowBounds, GetDock2GoHeightInPixels(dpi), dpi / 96.0, _dock2GoPlacementLimit, display?.WorkArea);
    }

    private void MovePaletteWindow(RectInt32 bounds, DisplayArea? display = null, bool reserveDockSpace = true)
    {
        var dockHeight = 0;
        Dock2GoLayout.PlacementLimit? placementLimit = null;
        _dock2GoEditSpaceReserved = false;
        if (reserveDockSpace && !_isLoadedFromDock && !_dialogFullExpandActive && _lastDock2GoSettings is { } settings)
        {
            _dock2GoEditSpaceReserved = settings.EnableDock2Go && IsEditingDock2Go;
            var pins = _dock2Go?.ViewModel.DisplayedPins.Count ?? settings.GetActiveDock2GoPins().Count;
            if (pins > 0 || _dock2GoEditSpaceReserved)
            {
                display ??= DisplayArea.GetFromRect(bounds, DisplayAreaFallback.Nearest);
                if (display is not null)
                {
                    // Reserve space for the pins and the edit toolbar before changing the HWND.
                    var scale = WindowPositionHelper.GetDpiForDisplay(display) / 96.0;
                    var layout = new Dock2GoLayout(settings.Dock2GoSize);
                    (bounds, var reservedRows, placementLimit) = layout.Place(bounds, display.WorkArea, pins, scale, settings.EnableDock2Go, _dock2GoEditSpaceReserved);
                    dockHeight = reservedRows * layout.RowPitch;
                }
            }
        }

        var minHeight = MinHeight + dockHeight - _dock2GoHeight;
        _dock2GoHeight = dockHeight;
        Dock2GoRow.Height = new GridLength(dockHeight);
        Dock2GoHost.Height = dockHeight + RootElement.ShadowPadding.Top;

        var position = AppWindow.Position;
        var size = AppWindow.Size;
        if (position.X != bounds.X || position.Y != bounds.Y || size.Width != bounds.Width || size.Height != bounds.Height)
        {
            MoveAndResizeDpiAware(bounds, minHeight);
        }
        else
        {
            MinHeight = minHeight;
        }

        _dock2GoPlacementLimit = placementLimit;
        UpdateDock2GoViewport();
    }

    private void UpdateDock2GoViewport()
    {
        var visible = _dock2GoHeight > 0 && !_dialogFullExpandActive && HasDock2GoContent;
        var wasHidden = Dock2GoHost.Visibility == Visibility.Collapsed;
        Dock2GoHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        // The reserved rows move the palette card even when the dock is hidden.
        WindowLayout.UpdateLayout();

        if (_dock2Go is { } currentDock)
        {
            currentDock.IsPaletteVisible = visible && IsVisibleToUser;
            if (_dock2GoRevealBandCount is not null && currentDock.IsPaletteVisible && !_isShowing)
            {
                _dock2GoRevealBandCount = null;
                _dock2GoVisibilityTimer?.Stop();
                currentDock.AnimateVisibility(show: true, fromHidden: wasHidden);
            }
        }

        UpdateRegionsForCustomTitleBar();
    }

    private int GetDock2GoHeightInPixels(int dpi)
    {
        return (int)Math.Round(_dock2GoHeight * dpi / 96.0);
    }
}
