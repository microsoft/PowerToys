// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Converters;
using ManagedCommon;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.Win32;
using Windows.Win32.Foundation;
using WinUIEx;

namespace Microsoft.CmdPal.UI.Tray;

public sealed partial class TrayPaletteWindow : WindowEx,
    IRecipient<RequestShowPaletteAtMessage>,
    IRecipient<HideWindowMessage>,
    IRecipient<DismissMessage>,
    IDisposable
{
    // Tile rows + content padding (12 top/bottom) + divider + footer; must match TrayPaletteWindow.xaml.
    private const int QuickActionsChromeHeight = 12 + 12 + 1 + 48;

    private readonly IThemeService _themeService;
    private readonly ISettingsService _settingsService;
    private readonly HiddenOwnerWindowBehavior _hiddenOwner = new();
    private readonly TrayDockPageHost _pageHost;
    private readonly DockPageFlyoutController _pageController;
    private RECT _anchor;
    private HWND _windowBeforeActivation;
    private bool _closed;
    private bool _visible;
    private bool _isDragging;
    private bool _refreshPending;
    private TrayPaletteItemViewModel? _draggedItem;
    private TrayPaletteItemViewModel? _contextItem;
    private int _contextRequestVersion;

    public TrayPaletteViewModel ViewModel { get; }

    public TrayPaletteWindow()
    {
        var services = App.Current.Services;
        _settingsService = services.GetRequiredService<ISettingsService>();
        _themeService = services.GetRequiredService<IThemeService>();
        ViewModel = new(_settingsService, services.GetRequiredService<TopLevelCommandManager>(), services.GetRequiredService<IContextMenuFactory>());
        InitializeComponent();
        ContextControl.CloseRequested += ContextControl_CloseRequested;
        ContextControl.BackRequested += ContextControl_CloseRequested;
        ContextControl.ViewModel.CommandInvoking += ContextCommandInvoking;
        _pageHost = new(PageHost);
        _pageController = new(
            _pageHost,
            DispatcherQueue,
            TaskScheduler.FromCurrentSynchronizationContext(),
            services.GetRequiredService<IPageViewModelFactoryService>(),
            services.GetRequiredService<IAppHostService>(),
            () => this.GetWindowHwnd(),
            () => DockSide.Bottom,
            () => false,
            () => { },
            ShowQuickActions);
        _pageHost.Opened += PageHost_Opened;
        _pageController.Closed += PageController_Closed;
        WeakReferenceMessenger.Default.Register<RequestShowPaletteAtMessage>(this);
        WeakReferenceMessenger.Default.Register<HideWindowMessage>(this);
        WeakReferenceMessenger.Default.Register<DismissMessage>(this);
        Title = ResourceLoaderInstance.GetString("TrayPalette_Title");
        SystemBackdrop = new DesktopAcrylicBackdrop();
        _hiddenOwner.ShowInTaskbar(this, false);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;

            presenter.SetBorderAndTitleBar(false, false);
        }

        // The non-resizable presenter retains WS_DLGFRAME even with its border hidden.
        HwndExtensions.ToggleWindowStyle(this.GetWindowHwnd(), false, WindowStyle.TiledWindow);

        Root.RequestedTheme = _themeService.Current.Theme;
        Root.KeyDown += Root_KeyDown;
        Activated += Window_Activated;
        AppWindow.Closing += AppWindow_Closing;
        Closed += Window_Closed;
        _themeService.ThemeChanged += ThemeChanged;
        _settingsService.SettingsChanged += SettingsChanged;
    }

    internal void Toggle(RECT anchor)
    {
        if (_visible)
        {
            Dismiss();
            return;
        }

        _anchor = anchor;
        _windowBeforeActivation = PInvoke.GetForegroundWindow();
        _visible = true;
        QuickActions.Visibility = Visibility.Visible;
        _pageController.Activate();
        PositionWindow();
        Activate();
        PInvoke.SetForegroundWindow(this.GetWindowHwnd());
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            await ViewModel.RefreshAsync();
            if (!_closed && _visible && !_pageHost.IsOpen)
            {
                await ViewModel.LoadSmallContentAsync(
                    TaskScheduler.FromCurrentSynchronizationContext(),
                    new(TrayPaletteLayout.Width, TrayPaletteLayout.SmallContentHeight));
                if (!_closed && _visible && !_pageHost.IsOpen)
                {
                    PositionWindow();
                    CommandsGrid.Focus(FocusState.Programmatic);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to refresh Tray Palette.", ex);
        }
    }

    private void PositionWindow()
    {
        var display = DisplayArea.GetFromPoint(new((_anchor.left + _anchor.right) / 2, (_anchor.top + _anchor.bottom) / 2), DisplayAreaFallback.Nearest);
        var scale = FlyoutWindowHelper.GetDpiScale(display);
        var work = display.WorkArea;
        var bounds = TrayPaletteLayout.GetItemBounds(ViewModel.Items.Select(item => item.HasSmallContent));
        var contentHeight = Math.Max(TrayPaletteLayout.TileHeight, bounds.LastOrDefault().Bottom);
        var heightDip = _pageHost.IsOpen ? 560 : contentHeight + QuickActionsChromeHeight + (ViewModel.HasLoadError ? 40 : 0);

        // Leave the full tile grid in the client area, including on a different-DPI monitor.
        var currentScale = Root.XamlRoot?.RasterizationScale ?? scale;
        var borderWidth = (int)Math.Ceiling((AppWindow.Size.Width - AppWindow.ClientSize.Width) * scale / currentScale);
        var borderHeight = (int)Math.Ceiling((AppWindow.Size.Height - AppWindow.ClientSize.Height) * scale / currentScale);
        var width = Math.Min(FlyoutWindowHelper.ScaleToPhysicalPixels(_pageHost.IsOpen ? 500 : 360, scale) + borderWidth, work.Width);
        var height = Math.Min(FlyoutWindowHelper.ScaleToPhysicalPixels((int)Math.Ceiling(heightDip), scale) + borderHeight, work.Height - FlyoutWindowHelper.ScaleToPhysicalPixels(16, scale));
        var gap = FlyoutWindowHelper.ScaleToPhysicalPixels(8, scale);
        var x = Math.Clamp(_anchor.right - width, work.X, work.X + work.Width - width);
        var y = _anchor.top >= work.Y + (work.Height / 2)
            ? _anchor.top - height - gap
            : _anchor.bottom + gap;
        y = Math.Clamp(y, work.Y, work.Y + work.Height - height);
        FlyoutWindowHelper.MoveAndResizeOnDisplay(this, display, new RectInt32(x, y, width, height));
    }

    private void CommandsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_isDragging || e.ClickedItem is not TrayPaletteItemViewModel item || item.HasSmallContent)
        {
            return;
        }

        var message = item.CreateMessage();
        if (PrepareCommand(message))
        {
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    private bool PrepareCommand(PerformCommandMessage message)
    {
        if (message.Command.IsPage)
        {
            _pageController.OpenPage(message, Root, new Point(0, 0));
            return false;
        }

        message.ShowWindowIfPage = true;
        message.OnBeforeShowConfirmation = ShowPalette;
        Dismiss();
        return true;
    }

    private async void CommandsGrid_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var (item, element) = e.OriginalSource switch
        {
            SelectorItem container => (CommandsGrid.ItemFromContainer(container) as TrayPaletteItemViewModel, container),
            FrameworkElement { DataContext: TrayPaletteItemViewModel model } target => (model, target),
            _ => (null, null),
        };
        if (item is null || element is null || _isDragging)
        {
            return;
        }

        e.Handled = true;
        var position = e.TryGetPosition(element, out var point) ? point : new Point(0, element.ActualHeight);
        var version = ++_contextRequestVersion;
        try
        {
            await Task.Run(item.Item.SlowInitializeProperties);
            if (_closed || !_visible || version != _contextRequestVersion || !ViewModel.Items.Contains(item))
            {
                return;
            }

            _contextItem = item;
            ContextControl.PrepareForOpen(item.Item, ContextMenuFilterLocation.Top);
            ItemContextMenu.XamlRoot = element.XamlRoot;
            ItemContextMenu.ShowAt(element, new FlyoutShowOptions { ShowMode = FlyoutShowMode.Standard, Position = position });
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to open a Tray Palette context menu.", ex);
            item.PageContext.ShowException(ex);
        }
    }

    private void ContextCommandInvoking(object? sender, CommandInvokingEventArgs e)
    {
        e.Handled = true;
        if (_contextItem is not { } item)
        {
            return;
        }

        var message = e.Message with { Context = item.CreateMessage().Context };
        ItemContextMenu.Hide();
        if (PrepareCommand(message))
        {
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    private void ItemContextMenu_Opened(object sender, object e)
    {
        ContextControl.FocusSearchBox();
        ContextControl.AnnounceOpened(() => ItemContextMenu.IsOpen);
    }

    private void ContextControl_CloseRequested(object? sender, EventArgs e) => ItemContextMenu.Hide();

    private void ItemContextMenu_Closed(object sender, object e)
    {
        _contextItem = null;
        ContextControl.ViewModel.Close();
        if (_refreshPending && !_isDragging && !_closed && _visible)
        {
            _refreshPending = false;
            _ = RefreshAsync();
        }
    }

    private void TrayItem_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: TrayPaletteItemViewModel item } &&
            CommandsGrid.ContainerFromItem(item) is SelectorItem container)
        {
            AutomationProperties.SetName(container, item.Item.Title);
            AutomationProperties.SetAutomationId(container, $"TrayPalette_{item.Pin.ProviderId}_{item.Pin.CommandId}");
            container.SetBinding(FrameworkElement.StyleProperty, new Binding
            {
                Source = item,
                Path = new PropertyPath(nameof(TrayPaletteItemViewModel.HasSmallContent)),
                Mode = BindingMode.OneWay,
                Converter = new BoolToObjectConverter
                {
                    TrueValue = Root.Resources["TrayWidgetContainerStyle"],
                    FalseValue = Root.Resources["TrayButtonContainerStyle"],
                },
            });
        }
    }

    private void SmallContent_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is Border border)
        {
            var visual = ElementCompositionPreview.GetElementVisual(border);
            var geometry = visual.Compositor.CreateRoundedRectangleGeometry();
            geometry.Size = new((float)args.NewSize.Width, (float)args.NewSize.Height);
            geometry.CornerRadius = new((float)border.CornerRadius.TopLeft);
            visual.Clip = visual.Compositor.CreateGeometricClip(geometry);
        }
    }

    private void CommandsGrid_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        _draggedItem = e.Items.Count == 1 ? e.Items[0] as TrayPaletteItemViewModel : null;
        e.Cancel = ViewModel.IsLoading || _draggedItem is null;
        _isDragging = !e.Cancel;
        if (_isDragging)
        {
            e.Data.RequestedOperation = DataPackageOperation.Move;
        }
    }

    private void CommandsGrid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = _isDragging ? DataPackageOperation.Move : DataPackageOperation.None;
        e.Handled = true;
    }

    private void CommandsGrid_Drop(object sender, DragEventArgs e)
    {
        if (!_isDragging || _draggedItem is null || CommandsGrid.ItemsPanelRoot is not { } panel)
        {
            return;
        }

        var sourceIndex = ViewModel.Items.IndexOf(_draggedItem);
        if (sourceIndex < 0)
        {
            return;
        }

        var bounds = TrayPaletteLayout.GetItemBounds(ViewModel.Items.Select(item => item.HasSmallContent));
        var targetIndex = TrayPaletteLayout.GetInsertionIndex(bounds, e.GetPosition(panel));
        if (targetIndex > sourceIndex)
        {
            targetIndex--;
        }

        ViewModel.Items.Move(sourceIndex, targetIndex);
        PositionWindow();
        e.AcceptedOperation = DataPackageOperation.Move;
        e.Handled = true;
    }

    private void CommandsGrid_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        _isDragging = false;
        _draggedItem = null;
        if (args.DropResult == DataPackageOperation.Move)
        {
            ViewModel.SaveOrder();
        }

        if (_refreshPending)
        {
            _refreshPending = false;
            _ = RefreshAsync();
        }
    }

    private void OpenPalette_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        ShowPalette();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        Dismiss();
        WeakReferenceMessenger.Default.Send(new OpenSettingsMessage());
    }

    private static void ShowPalette() =>
        WeakReferenceMessenger.Default.Send<HotkeySummonMessage>(new(string.Empty, HWND.Null));

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !_pageHost.IsOpen)
        {
            Dismiss();
            e.Handled = true;
        }
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            Dismiss();
        }
    }

    private void Dismiss()
    {
        if (_closed || !_visible)
        {
            return;
        }

        var restoreFocus = PInvoke.GetForegroundWindow() == new HWND((nint)this.GetWindowHwnd());
        var previous = _windowBeforeActivation;
        _windowBeforeActivation = HWND.Null;
        ++_contextRequestVersion;
        _visible = false;
        ItemContextMenu.Hide();
        _pageController.Deactivate();
        ViewModel.ClearSmallContent();
        AppWindow.Hide();
        if (restoreFocus && previous != HWND.Null && PInvoke.IsWindow(previous))
        {
            PInvoke.SetForegroundWindow(previous);
        }
    }

    void IRecipient<HideWindowMessage>.Receive(HideWindowMessage message) => DismissOnUiThread();

    void IRecipient<DismissMessage>.Receive(DismissMessage message) => DismissOnUiThread();

    private void DismissOnUiThread()
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            Dismiss();
        }
        else
        {
            DispatcherQueue.TryEnqueue(Dismiss);
        }
    }

    private void PageHost_Opened(object? sender, EventArgs e)
    {
        ViewModel.ClearSmallContent();
        QuickActions.Visibility = Visibility.Collapsed;
        PositionWindow();
    }

    private void PageController_Closed(object? sender, EventArgs e)
    {
        if (_visible && QuickActions.Visibility != Visibility.Visible)
        {
            Dismiss();
        }
    }

    private void ShowQuickActions()
    {
        QuickActions.Visibility = Visibility.Visible;
        PositionWindow();
        CommandsGrid.Focus(FocusState.Programmatic);
        _ = RefreshAsync();
    }

    void IRecipient<RequestShowPaletteAtMessage>.Receive(RequestShowPaletteAtMessage message)
    {
        if (message.OwnerHwnd != (nint)this.GetWindowHwnd())
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed)
            {
                return;
            }

            Dismiss();
            WeakReferenceMessenger.Default.Send(new ShowPaletteAtMessage(new(_anchor.right, _anchor.top), AnchorPoint.BottomRight));
        });
    }

    private void ThemeChanged(object? sender, ThemeChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed)
            {
                Root.RequestedTheme = _themeService.Current.Theme;
            }
        });

    private void SettingsChanged(ISettingsService sender, SettingsModel settings) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && _visible)
            {
                if (_isDragging || ItemContextMenu.IsOpen)
                {
                    _refreshPending = true;
                }
                else
                {
                    _ = RefreshAsync();
                }
            }
        });

    private static void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args) => args.Cancel = true;

    private void Window_Closed(object sender, WindowEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _visible = false;
        AppWindow.Closing -= AppWindow_Closing;
        _themeService.ThemeChanged -= ThemeChanged;
        _settingsService.SettingsChanged -= SettingsChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        ItemContextMenu.Hide();
        ContextControl.CloseRequested -= ContextControl_CloseRequested;
        ContextControl.BackRequested -= ContextControl_CloseRequested;
        ContextControl.ViewModel.CommandInvoking -= ContextCommandInvoking;
        _pageController.Dispose();
        ViewModel.Dispose();
        GC.SuppressFinalize(this);
    }
}
