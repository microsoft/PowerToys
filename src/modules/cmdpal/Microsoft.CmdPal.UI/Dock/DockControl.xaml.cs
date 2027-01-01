// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.CmdPal.Ext.Bookmarks;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;

using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class DockControl : UserControl, IRecipient<EnterDockEditModeMessage>, IRecipient<ExitDockEditModeMessage>, IRecipient<CrossMonitorBandDropMessage>, IDisposable
{
    private static readonly TimeSpan DropTimeout = TimeSpan.FromSeconds(3);

    private readonly DockPageFlyoutController _pageFlyoutController;
    private readonly ContextMenuHost _menuHost;
    private readonly SystemBackdrop _defaultPageFlyoutSystemBackdrop;

    private DockViewModel _viewModel;
    private WeakReference<DockItemViewModel>? _lastFocusedItem;

    internal DockViewModel ViewModel => _viewModel;

    internal bool HasRememberedFocus => _lastFocusedItem?.TryGetTarget(out _) == true;

    /// <summary>
    /// Gets or sets the HWND of the parent DockWindow that owns this control.
    /// Used to target palette-show messages to the correct DockWindow in multi-monitor setups.
    /// </summary>
    internal IntPtr OwnerHwnd { get; set; }

    internal bool HasOpenTransientUi =>
        ContentGrid.HasOpenOverflow ||
        ItemContextMenuFlyout.IsOpen ||
        AddBandFlyout.IsOpen ||
        EditModeContextMenu.IsOpen ||
        EditButtonsTeachingTip.IsOpen ||
        _pageFlyoutController.HasOpenTransientUi;

    internal bool IsDragOperationActive => _draggedBand is not null;

    public static readonly DependencyProperty ItemsOrientationProperty =
        DependencyProperty.Register(nameof(ItemsOrientation), typeof(Orientation), typeof(DockControl), new PropertyMetadata(Orientation.Horizontal));

    public Orientation ItemsOrientation
    {
        get => (Orientation)GetValue(ItemsOrientationProperty);
        set => SetValue(ItemsOrientationProperty, value);
    }

    public static readonly DependencyProperty DockSideProperty =
        DependencyProperty.Register(nameof(DockSide), typeof(DockSide), typeof(DockControl), new PropertyMetadata(DockSide.Top));

    public DockSide DockSide
    {
        get => (DockSide)GetValue(DockSideProperty);
        set => SetValue(DockSideProperty, value);
    }

    public static readonly DependencyProperty DockSizeProperty =
        DependencyProperty.Register(nameof(DockSize), typeof(DockSize), typeof(DockControl), new PropertyMetadata(DockSize.Default));

    public DockSize DockSize
    {
        get => (DockSize)GetValue(DockSizeProperty);
        set => SetValue(DockSizeProperty, value);
    }

    public static readonly DependencyProperty IsTransparentBackdropProperty =
        DependencyProperty.Register(nameof(IsTransparentBackdrop), typeof(bool), typeof(DockControl), new PropertyMetadata(false));

    public bool IsTransparentBackdrop
    {
        get => (bool)GetValue(IsTransparentBackdropProperty);
        set => SetValue(IsTransparentBackdropProperty, value);
    }

    public static readonly DependencyProperty IsEditModeProperty =
        DependencyProperty.Register(nameof(IsEditMode), typeof(bool), typeof(DockControl), new PropertyMetadata(false, OnIsEditModeChanged));

    public bool IsEditMode
    {
        get => (bool)GetValue(IsEditModeProperty);
        set => SetValue(IsEditModeProperty, value);
    }

    private static void OnIsEditModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockControl control && e.NewValue is bool isEditMode)
        {
            control.UpdateEditMode(isEditMode);
        }
    }

    internal DockControl(DockViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        _defaultPageFlyoutSystemBackdrop = DockPageFlyout.SystemBackdrop
            ?? throw new InvalidOperationException("Dock page flyout must define a default system backdrop.");
        DockPageFlyout.Opening += DockPageFlyout_Opening;
        var services = App.Current.Services;
        _pageFlyoutController = new(
            DockPageFlyout,
            DispatcherQueue,
            TaskScheduler.FromCurrentSynchronizationContext(),
            services.GetRequiredService<IPageViewModelFactoryService>(),
            services.GetRequiredService<IAppHostService>(),
            () => OwnerHwnd,
            () => DockSide,
            () => !IsEditMode,
            () => Focus(FocusState.Programmatic));
        _menuHost = new ContextMenuHost(GetDefaultContextMenuAnchor, ItemContextMenuFlyout);
        ContentGrid.OverflowInvoked += ContentGrid_OverflowInvoked;
        ContentGrid.OverflowContextRequested += ContentGrid_OverflowContextRequested;
        ContentGrid.OverflowEscapeRequested += RequestKeyboardFocusRelease;
        Loaded += DockControl_Loaded;
        Unloaded += DockControl_Unloaded;

        // Start with edit mode disabled - normal click behavior
        UpdateEditMode(false);
    }

    private void DockControl_Loaded(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        WeakReferenceMessenger.Default.Register<EnterDockEditModeMessage>(this);
        WeakReferenceMessenger.Default.Register<ExitDockEditModeMessage>(this);
        WeakReferenceMessenger.Default.Register<CrossMonitorBandDropMessage>(this);
        _pageFlyoutController.Activate();

        ItemContextMenuFlyout.ViewModel.CommandInvoking -= ContextMenu_CommandInvoking;
        ItemContextMenuFlyout.ViewModel.CommandInvoking += ContextMenu_CommandInvoking;

        ViewModel.StartItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.CenterItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.EndItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.StartItems.CollectionChanged += BandItems_CollectionChanged;
        ViewModel.CenterItems.CollectionChanged += BandItems_CollectionChanged;
        ViewModel.EndItems.CollectionChanged += BandItems_CollectionChanged;

        // Bands can be added before Loaded fires (or while unloaded),
        // and those CollectionChanged notifications are missed. Re-evaluate now.
        UpdateBandVisibility();

        UpdateEditModeTeachingTip();
    }

    private void DockControl_Unloaded(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        ContentGrid.CloseOverflow();
        _pageFlyoutController.Deactivate();
        _menuHost.Close();

        ItemContextMenuFlyout.ViewModel.CommandInvoking -= ContextMenu_CommandInvoking;

        ViewModel.StartItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.CenterItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.EndItems.CollectionChanged -= BandItems_CollectionChanged;

        if (EditButtonsTeachingTip.IsOpen)
        {
            EditButtonsTeachingTip.IsOpen = false;
        }

        if (AddBandFlyout.IsOpen)
        {
            AddBandFlyout.Hide();
        }

        if (EditModeContextMenu.IsOpen)
        {
            EditModeContextMenu.Hide();
        }
    }

    private void BandItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateBandVisibility();
    }

    private void UpdateBandVisibility()
    {
        ContentGrid.IsCenterVisible = IsEditMode || ViewModel.CenterItems.Count > 0;
        ContentGrid.SetOuterBandsVisible(IsEditMode || ViewModel.StartItems.Count > 0, IsEditMode || ViewModel.EndItems.Count > 0);
    }

    public void Receive(EnterDockEditModeMessage message)
    {
        // Message may arrive from a background thread, dispatch to UI thread
        DispatcherQueue.TryEnqueue(() =>
        {
            EnterEditMode();
        });
    }

    public void Receive(ExitDockEditModeMessage message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (message.Discard)
            {
                DiscardEditMode();
            }
            else
            {
                ExitEditMode();
            }
        });
    }

    private void UpdateEditMode(bool isEditMode)
    {
        if (isEditMode)
        {
            ContentGrid.CloseOverflow();
        }

        // Update center visibility based on edit mode and center items
        UpdateBandVisibility();

        // Enable/disable drag-and-drop based on edit mode
        StartListView.CanDragItems = isEditMode;
        StartListView.CanReorderItems = isEditMode;
        StartListView.AllowDrop = isEditMode;

        CenterListView.CanDragItems = isEditMode;
        CenterListView.CanReorderItems = isEditMode;
        CenterListView.AllowDrop = isEditMode;

        EndListView.CanDragItems = isEditMode;
        EndListView.CanReorderItems = isEditMode;
        EndListView.AllowDrop = isEditMode;

        if (isEditMode)
        {
            EditButtonsTeachingTip.PreferredPlacement = DockSide switch
            {
                DockSide.Left => TeachingTipPlacementMode.Right,
                DockSide.Right => TeachingTipPlacementMode.Left,
                DockSide.Top => TeachingTipPlacementMode.Bottom,
                DockSide.Bottom => TeachingTipPlacementMode.Top,
                _ => TeachingTipPlacementMode.Auto,
            };
        }

        UpdateEditModeTeachingTip();
    }

    private void UpdateEditModeTeachingTip()
    {
        if (XamlRoot is null || ContentGrid.XamlRoot is null || EditButtonsTeachingTip.Parent is null)
        {
            return;
        }

        if (!IsEditMode)
        {
            if (EditButtonsTeachingTip.IsOpen)
            {
                EditButtonsTeachingTip.IsOpen = false;
            }

            return;
        }

        if (!EditButtonsTeachingTip.IsOpen)
        {
            EditButtonsTeachingTip.IsOpen = true;
        }
    }

    internal void EnterEditMode()
    {
        // Snapshot current state so we can restore on discard
        ViewModel.SnapshotBandOrder();
        IsEditMode = true;
    }

    internal void ExitEditMode()
    {
        IsEditMode = false;

        // Save all changes when exiting edit mode
        ViewModel.SaveBandOrder();
    }

    internal void DiscardEditMode()
    {
        IsEditMode = false;

        // Restore the original band order from snapshot
        ViewModel.RestoreBandOrder();
    }

    private void DoneEditingButton_Click(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.Send(new ExitDockEditModeMessage(Discard: false));
    }

    private void DiscardEditingButton_Click(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.Send(new ExitDockEditModeMessage(Discard: true));
    }

    internal void ApplyForeground(DockThemeSnapshot theme) =>
        ContentGrid.ApplyForeground(
            theme.Surface,
            theme.Appearance,
            new ThemeBrushResolver(theme.BasePreset ?? ThemeBasePreset.Normal, theme.Theme == ElementTheme.Dark, isEmbeddedPreview: false));

    internal void UpdateSettings(
        DockSettings settings,
        DockSide side,
        DockThemeSnapshot theme)
    {
        DockSide = side;

        // Compact mode is only supported for Top/Bottom positions
        var isHorizontal = DockGeometry.IsHorizontal(side);
        var effectiveSize = DockGeometry.GetEffectiveSize(settings.DockSize, side);
        DockSize = effectiveSize;

        ItemsOrientation = isHorizontal ? Orientation.Horizontal : Orientation.Vertical;

        IsTransparentBackdrop = theme.Material == ThemeMaterialPreset.Transparent ||
            (theme.Material == ThemeMaterialPreset.Inherit && theme.Backdrop == DockBackdrop.Transparent);
        DockPageFlyout.SystemBackdrop = theme.UseFlyoutSystemBackdrop ? _defaultPageFlyoutSystemBackdrop : null;
        if (DockPageFlyout.Content is DockPageControl page)
        {
            page.ApplyFlyoutTheme(theme);
        }
    }

    private void DockPageFlyout_Opening(object? sender, object args)
    {
        // The page is created for each flyout session, after the dock has loaded.
        if (DockPageFlyout.Content is DockPageControl page)
        {
            page.ApplyFlyoutTheme(App.Current.Services.GetRequiredService<IThemeService>().CurrentDockTheme);
        }
    }

    private void BandItem_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // Ignore clicks when in edit mode - allow drag behavior instead
        if (TryInvokeBandItem(sender))
        {
            e.Handled = true;
        }
    }

    private void BandItem_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is DockItemControl { Tag: DockItemViewModel item })
        {
            _lastFocusedItem = new(item);
        }
    }

    internal void ResetRememberedFocus() => _lastFocusedItem = null;

    private void BandItem_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Edit mode owns Escape while bands are being edited.
        if (!IsEditMode && e.Key == VirtualKey.Escape)
        {
            RequestKeyboardFocusRelease();
            e.Handled = true;
            return;
        }

        if (IsEditMode || sender is not DockItemControl dockItem || dockItem.Tag is not DockItemViewModel item)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key, 0);
        e.Handled = DockItemActions.TryHandleKey(
            item,
            chord,
            command => InvokeItem(command, dockItem, GetDockItemCenter(dockItem)),
            submenu => TryShowBandContextMenu(dockItem, item, submenu, afterKeyEvent: true));
    }

    /// <summary>
    /// Raised when the user presses Escape while focus is in the dock.
    /// </summary>
    internal event EventHandler? KeyboardFocusReleaseRequested;

    private void RequestKeyboardFocusRelease()
    {
        if (!IsEditMode)
        {
            KeyboardFocusReleaseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Moves focus across bands in either direction, optionally wrapping within this dock.
    /// </summary>
    internal bool TryFocusNextItem(bool moveFromCurrent, bool wrap, bool reverse, bool restoreLastFocus)
    {
        ListView[] listViews = [StartListView, CenterListView, EndListView];
        List<(ItemsRepeater? Repeater, int Index, Button? Overflow)> items = [];
        var focusedItem = moveFromCurrent ? FocusManager.GetFocusedElement(XamlRoot) : null;
        var focusedIndex = -1;
        var rememberedIndex = -1;
        DockItemViewModel? rememberedItem = null;
        if (restoreLastFocus)
        {
            _lastFocusedItem?.TryGetTarget(out rememberedItem);
        }

        foreach (var listView in listViews)
        {
            var overflow = listView.FindAscendant<ScrollContainer>()?.VisibleOverflowButton;
            if (overflow is not null && listView == EndListView)
            {
                AddOverflow(overflow);
            }

            for (var bandIndex = 0; bandIndex < listView.Items.Count; bandIndex++)
            {
                var container = listView.ContainerFromIndex(bandIndex) as ListViewItem;
                var repeater = container?.FindDescendant<ItemsRepeater>();
                if (repeater?.ItemsSourceView is not { } source)
                {
                    continue;
                }

                // Recycled visual children need not be in data order.
                for (var itemIndex = 0; itemIndex < source.Count; itemIndex++)
                {
                    var element = repeater.TryGetElement(itemIndex);
                    if (overflow is not null && element is not DockItemControl { IsTabStop: true })
                    {
                        // The overflow menu owns clipped and unrealized commands.
                        continue;
                    }

                    if (focusedItem is not null && ReferenceEquals(element, focusedItem))
                    {
                        focusedIndex = items.Count;
                    }

                    if (rememberedItem is not null && ReferenceEquals(source.GetAt(itemIndex), rememberedItem))
                    {
                        rememberedIndex = items.Count;
                    }

                    items.Add((repeater, itemIndex, null));
                }
            }

            if (overflow is not null && listView != EndListView)
            {
                AddOverflow(overflow);
            }
        }

        void AddOverflow(Button button)
        {
            if (ReferenceEquals(button, focusedItem))
            {
                focusedIndex = items.Count;
            }

            items.Add((null, 0, button));
        }

        return DockFocusNavigation.TryFocusNext(
            items.Count,
            focusedIndex,
            index =>
            {
                var (repeater, itemIndex, overflow) = items[index];
                if (overflow is not null)
                {
                    return overflow.Focus(FocusState.Keyboard);
                }

                if (repeater?.GetOrCreateElement(itemIndex) is not DockItemControl item)
                {
                    return false;
                }

                // Realized items need a layout position before focus can scroll them into view.
                item.UpdateLayout();
                if (!item.Focus(FocusState.Keyboard))
                {
                    return false;
                }

                item.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                return true;
            },
            wrap,
            reverse,
            rememberedIndex);
    }

    private bool TryInvokeBandItem(object sender)
    {
        if (IsEditMode)
        {
            return false;
        }

        if (sender is not DockItemControl dockItem || dockItem.Tag is not DockItemViewModel item)
        {
            return false;
        }

        // Use the center of the border as the point to open at.
        var borderCenter = GetDockItemCenter(dockItem);
        InvokeItem(item, dockItem, borderCenter);
        return true;
    }

    private void ContentGrid_OverflowInvoked(Button anchor, DockItemViewModel item, CommandItemViewModel command)
    {
        if (CanUseOverflowItem(anchor, item))
        {
            InvokeItem(command, anchor, GetDockItemCenter(anchor));
        }
    }

    private void ContentGrid_OverflowContextRequested(Button anchor, DockItemViewModel item, CommandContextItemViewModel? initialSubmenu)
    {
        if (CanUseOverflowItem(anchor, item) && item.CanOpenContextMenu)
        {
            _menuHost.Show(CreateBandContextMenuRequest(anchor, item, initialSubmenu));
        }
    }

    // Providers can replace items while the overflow flyout is open or closing.
    private bool CanUseOverflowItem(Button anchor, DockItemViewModel item) =>
        IsLoaded && !IsEditMode && anchor.IsLoaded &&
        ViewModel.StartItems.Concat(ViewModel.CenterItems).Concat(ViewModel.EndItems)
            .Any(band => band.Items.Any(candidate => ReferenceEquals(candidate, item)));

    private ContextMenuAnchor GetDefaultContextMenuAnchor()
    {
        return new(
            RootGrid,
            null,
            FlyoutPlacementHelper.ForDockSide(DockSide),
            DockSide == DockSide.Bottom ? ContextMenuFilterLocation.Bottom : ContextMenuFilterLocation.Top);
    }

    // Stores the band that was right-clicked for edit mode context menu
    private DockBandViewModel? _editModeContextBand;

    // The dock item whose context menu is open. Page commands from that menu open at the
    // item, and confirmations surface the palette there. Null for the dock's own menu.
    private BandMenuInvocation? _bandContextMenu;

    private sealed record BandMenuInvocation(FrameworkElement Target, DockItemViewModel Item, Point Position);

    private void BandItem_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (sender is DockItemControl dockItem && dockItem.DataContext is DockBandViewModel band && dockItem.Tag is DockItemViewModel item)
        {
            // In edit mode, show the edit mode context menu (show/hide labels)
            if (IsEditMode)
            {
                // Find the parent DockBandViewModel for this item
                _editModeContextBand = band;
                if (_editModeContextBand != null)
                {
                    // Update toggle menu item checked state based on current settings
                    ShowTitlesMenuItem.IsChecked = _editModeContextBand.ShowTitles;
                    ShowSubtitlesMenuItem.IsChecked = _editModeContextBand.ShowSubtitles;

                    // Hide subtitle toggle in compact mode — no subtitle in the template
                    ShowSubtitlesMenuItem.Visibility = DockSize == DockSize.Compact
                        ? Visibility.Collapsed
                        : Visibility.Visible;

                    UIHelper.PreparePopupForShow(EditModeContextMenu, dockItem);
                    EditModeContextMenu.Placement = FlyoutPlacementHelper.ForDockSide(DockSide);
                    EditModeContextMenu.ShowAt(
                        dockItem,
                        new FlyoutShowOptions()
                        {
                            ShowMode = FlyoutShowMode.Standard,
                            Placement = EditModeContextMenu.Placement,
                        });
                    e.Handled = true;
                }

                return;
            }

            e.Handled = TryShowBandContextMenu(dockItem, item);
        }
    }

    private bool TryShowBandContextMenu(DockItemControl dockItem, DockItemViewModel item, CommandContextItemViewModel? initialSubmenu = null, bool afterKeyEvent = false)
    {
        if (!item.CanOpenContextMenu)
        {
            return false;
        }

        if (afterKeyEvent)
        {
            _menuHost.ShowAfterKeyEvent(CreateRequest);
        }
        else if (CreateRequest() is { } request)
        {
            _menuHost.Show(request);
        }

        return true;

        ContextMenuRequest? CreateRequest()
        {
            if (!IsLoaded || IsEditMode || !dockItem.IsLoaded || !ReferenceEquals(dockItem.Tag, item) ||
                (afterKeyEvent && dockItem.FocusState == FocusState.Unfocused))
            {
                return null;
            }

            return CreateBandContextMenuRequest(dockItem, item, initialSubmenu);
        }
    }

    private ContextMenuRequest CreateBandContextMenuRequest(FrameworkElement anchor, DockItemViewModel item, CommandContextItemViewModel? initialSubmenu)
    {
        // Keep pages and confirmations anchored to the dock after the menu closes.
        _bandContextMenu = new(anchor, item, GetDockItemCenter(anchor));
        return new ContextMenuRequest(item)
        {
            Anchor = GetDefaultContextMenuAnchor() with { Element = anchor },
            InitialSubmenu = initialSubmenu,
        };
    }

    private void ShowTitlesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_editModeContextBand != null)
        {
            _editModeContextBand.ShowTitles = ShowTitlesMenuItem.IsChecked;
        }
    }

    private void ShowSubtitlesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_editModeContextBand != null)
        {
            _editModeContextBand.ShowSubtitles = ShowSubtitlesMenuItem.IsChecked;
        }
    }

    private void UnpinBandMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_editModeContextBand != null)
        {
            ViewModel.UnpinBand(_editModeContextBand);
            _editModeContextBand = null;
        }
    }

    private void InvokeItem(CommandItemViewModel item, FrameworkElement anchor, Point pos)
    {
        try
        {
            var message = DockItemActions.CreateInvocationMessage(item);
            if (item.Command.IsPage)
            {
                _pageFlyoutController.OpenPage(message, anchor, pos);
            }
            else
            {
                SendCommand(message, item.Command, pos);
            }
        }
        catch (COMException e)
        {
            Logger.LogError("Error invoking dock command", e);
        }
    }

    /// <summary>
    /// Sends a command that is not a page. Confirmations, and commands that need the
    /// palette, surface the palette at the dock item.
    /// </summary>
    private void SendCommand(PerformCommandMessage message, CommandViewModel command, Point pos)
    {
        var hwnd = OwnerHwnd;
        message.OnBeforeShowConfirmation = () =>
            WeakReferenceMessenger.Default.Send<RequestShowPaletteAtMessage>(new(pos, hwnd));
        WeakReferenceMessenger.Default.Send(message);
        if (DockItemActions.ShouldShowPalette(command))
        {
            WeakReferenceMessenger.Default.Send<RequestShowPaletteAtMessage>(new(pos, hwnd));
        }
    }

    private static Point GetDockItemCenter(FrameworkElement dockItem)
    {
        var borderPos = dockItem.TransformToVisual(null).TransformPoint(new Point(0, 0));
        return new Point(
            borderPos.X + (dockItem.ActualWidth / 2),
            borderPos.Y + (dockItem.ActualHeight / 2));
    }

    private void ContextMenu_CommandInvoking(object? sender, CommandInvokingEventArgs e)
    {
        // Commands from a dock band's menu run as if the band item were invoked directly.
        // The dock's own menu has no band, so its commands are sent unchanged.
        if (_bandContextMenu is not { } invocation)
        {
            return;
        }

        _bandContextMenu = null;
        e.Handled = true;

        if (invocation.Target is Button button && !CanUseOverflowItem(button, invocation.Item))
        {
            return;
        }

        var message = DockItemActions.WithOwnerContext(e.Message, e.Command);
        message = DockItemActions.WithOwnerContext(message, invocation.Item);
        try
        {
            if (e.Command.Command.IsPage)
            {
                _menuHost.Close();
                _pageFlyoutController.OpenPage(message, invocation.Target, invocation.Position);
            }
            else
            {
                SendCommand(message, e.Command.Command, invocation.Position);
            }
        }
        catch (COMException ex)
        {
            Logger.LogError("Error invoking dock context command", ex);
        }
    }

    private void RootGrid_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        // Don't show the dock context menu while in edit mode
        if (IsEditMode)
        {
            return;
        }

        // This context menu is for the dock itself (not a band), so the palette
        // should not be opened on invocation.
        _bandContextMenu = null;

        var item = this.ViewModel.GetContextMenuForDock();
        if (item.CanOpenContextMenu)
        {
            _menuHost.Show(new ContextMenuRequest(item)
            {
                Anchor = GetDefaultContextMenuAnchor() with
                {
                    Position = e.TryGetPosition(RootGrid, out var pos) ? pos : null,
                },
                ShowFilterBox = false,
            });
            e.Handled = true;
        }
    }

    private void RootGrid_ContextCanceled(UIElement sender, RoutedEventArgs e)
    {
        _menuHost.Close();
        EditModeContextMenu.Hide();
    }

    private DockBandViewModel? _draggedBand;

    private void BandListView_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items.Count > 0 && e.Items[0] is DockBandViewModel band)
        {
            _draggedBand = band;
            e.Data.RequestedOperation = DataPackageOperation.Move;

            // Only advertise cross-monitor data when we have a real monitor ID.
            // Without one (single-monitor / global dock) the cross-monitor path
            // cannot safely distinguish source from target.
            if (ViewModel.MonitorDeviceId is not null)
            {
                e.Data.Properties["DockBandId"] = band.Id;
                e.Data.Properties["SourceMonitorDeviceId"] = ViewModel.MonitorDeviceId;
            }
        }
    }

    private void BandListView_DragOver(object sender, DragEventArgs e)
    {
        if (_draggedBand != null || e.DataView.Properties.ContainsKey("DockBandId"))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
        }
    }

    private void BandListView_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        // Reordering within the same list is handled automatically by ListView
        // We just need to sync the ViewModel order without saving
        if (args.DropResult == DataPackageOperation.Move && _draggedBand != null)
        {
            DockPinSide targetSide;
            ObservableCollection<DockBandViewModel> targetCollection;

            if (sender == StartListView)
            {
                targetSide = DockPinSide.Start;
                targetCollection = ViewModel.StartItems;
            }
            else if (sender == CenterListView)
            {
                targetSide = DockPinSide.Center;
                targetCollection = ViewModel.CenterItems;
            }
            else
            {
                targetSide = DockPinSide.End;
                targetCollection = ViewModel.EndItems;
            }

            // Find the new index and sync ViewModel (without saving)
            var newIndex = targetCollection.IndexOf(_draggedBand);
            if (newIndex >= 0)
            {
                ViewModel.SyncBandPosition(_draggedBand, targetSide, newIndex);
            }
        }

        _draggedBand = null;
    }

    private void StartListView_Drop(object sender, DragEventArgs e)
    {
        HandleCrossListDrop(DockPinSide.Start, e);
        ResetListViewState(sender);
    }

    private void CenterListView_Drop(object sender, DragEventArgs e)
    {
        HandleCrossListDrop(DockPinSide.Center, e);
        ResetListViewState(sender);
    }

    private void EndListView_Drop(object sender, DragEventArgs e)
    {
        HandleCrossListDrop(DockPinSide.End, e);
        ResetListViewState(sender);
    }

    private void HandleCrossListDrop(DockPinSide targetSide, DragEventArgs e)
    {
        if (_draggedBand != null)
        {
            HandleLocalCrossListDrop(targetSide, e);
            return;
        }

        // Cross-monitor drag from another DockControl
        if (e.DataView.Properties.TryGetValue("DockBandId", out var bandIdObj) &&
            e.DataView.Properties.TryGetValue("SourceMonitorDeviceId", out var sourceMonitorObj) &&
            bandIdObj is string bandId &&
            sourceMonitorObj is string sourceMonitorDeviceId)
        {
            HandleCrossMonitorDrop(bandId, sourceMonitorDeviceId, targetSide, e);
        }
    }

    private void HandleLocalCrossListDrop(DockPinSide targetSide, DragEventArgs e)
    {
        // Check which list the band is currently in
        var isInStart = ViewModel.StartItems.Contains(_draggedBand!);
        var isInCenter = ViewModel.CenterItems.Contains(_draggedBand!);

        DockPinSide sourceSide;
        if (isInStart)
        {
            sourceSide = DockPinSide.Start;
        }
        else if (isInCenter)
        {
            sourceSide = DockPinSide.Center;
        }
        else
        {
            sourceSide = DockPinSide.End;
        }

        // Only handle cross-list drops here; same-list reorders are handled in DragItemsCompleted
        if (sourceSide != targetSide)
        {
            var targetListView = targetSide switch
            {
                DockPinSide.Start => StartListView,
                DockPinSide.Center => CenterListView,
                _ => EndListView,
            };
            var targetCollection = targetSide switch
            {
                DockPinSide.Start => ViewModel.StartItems,
                DockPinSide.Center => ViewModel.CenterItems,
                _ => ViewModel.EndItems,
            };

            var dropIndex = GetDropIndex(targetListView, e, targetCollection.Count);

            // Move the band to the new side (without saving - save happens on Done)
            ViewModel.MoveBandWithoutSaving(_draggedBand!, targetSide, dropIndex);
            e.Handled = true;
        }
    }

    private void HandleCrossMonitorDrop(string bandId, string sourceMonitorDeviceId, DockPinSide targetSide, DragEventArgs e)
    {
        var targetListView = targetSide switch
        {
            DockPinSide.Start => StartListView,
            DockPinSide.Center => CenterListView,
            _ => EndListView,
        };
        var targetCollection = targetSide switch
        {
            DockPinSide.Start => ViewModel.StartItems,
            DockPinSide.Center => ViewModel.CenterItems,
            _ => ViewModel.EndItems,
        };

        var dropIndex = GetDropIndex(targetListView, e, targetCollection.Count);

        ViewModel.AcceptBandFromMonitor(bandId, targetSide, dropIndex);

        if (!string.IsNullOrEmpty(sourceMonitorDeviceId))
        {
            WeakReferenceMessenger.Default.Send(new CrossMonitorBandDropMessage(bandId, sourceMonitorDeviceId));
        }

        e.Handled = true;
    }

    private int GetDropIndex(ListView listView, DragEventArgs e, int itemCount)
    {
        var position = e.GetPosition(listView);

        // Find the item at the drop position
        for (var i = 0; i < itemCount; i++)
        {
            if (listView.ContainerFromIndex(i) is ListViewItem container)
            {
                var itemBounds = container.TransformToVisual(listView).TransformBounds(
                    new Rect(0, 0, container.ActualWidth, container.ActualHeight));

                if (ItemsOrientation == Orientation.Horizontal)
                {
                    // For horizontal layout, check X position
                    if (position.X < itemBounds.X + (itemBounds.Width / 2))
                    {
                        return i;
                    }
                }
                else
                {
                    // For vertical layout, check Y position
                    if (position.Y < itemBounds.Y + (itemBounds.Height / 2))
                    {
                        return i;
                    }
                }
            }
        }

        // If we're past all items, insert at the end
        return itemCount;
    }

    // Tracks which section (Start/Center/End) the add button was clicked for
    private DockPinSide _addBandTargetSide;

    private void AddBandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string sideTag)
        {
            _addBandTargetSide = sideTag switch
            {
                "Start" => DockPinSide.Start,
                "Center" => DockPinSide.Center,
                "End" => DockPinSide.End,
                _ => DockPinSide.Center,
            };

            // Populate the list with available bands (not already in the dock)
            var availableBands = ViewModel.GetAvailableBandsToAdd().ToList();
            AddBandListView.ItemsSource = availableBands;

            // Show/hide empty state text based on whether there are bands to add
            var hasAvailableBands = availableBands.Count > 0;
            NoAvailableBandsText.Visibility = hasAvailableBands ? Visibility.Collapsed : Visibility.Visible;
            AddBandListView.Visibility = hasAvailableBands ? Visibility.Visible : Visibility.Collapsed;

            // Show the flyout
            UIHelper.PreparePopupForShow(AddBandFlyout, button);
            AddBandFlyout.ShowAt(button);
        }
    }

    private void AddBandListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TopLevelViewModel topLevel)
        {
            // Add the band to the target section
            ViewModel.AddBandToSection(topLevel, _addBandTargetSide);

            // Close the flyout
            AddBandFlyout.Hide();
        }
    }

    private void BandListView_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is ListView view && (_draggedBand != null || e.DataView.Properties.ContainsKey("DockBandId")))
        {
            view.Background = Application.Current.Resources["ControlAltFillColorQuarternaryBrush"] as SolidColorBrush;
            e.DragUIOverride.IsGlyphVisible = false;
            e.DragUIOverride.IsCaptionVisible = false;
        }
    }

    private void BandListView_DragLeave(object sender, DragEventArgs e)
    {
        ResetListViewState(sender);
    }

    private void ResetListViewState(object sender)
    {
        if (sender is ListView listView)
        {
            listView.Background = new SolidColorBrush(Colors.Transparent);
        }
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        // Don't intercept internal band drag-drop during edit mode
        if (_draggedBand != null)
        {
            return;
        }

        if (e.DataView.Contains(StandardDataFormats.StorageItems) ||
            e.DataView.Contains(StandardDataFormats.Uri))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = RS_.GetString("Dock_DropFile_Caption");
            e.DragUIOverride.IsGlyphVisible = true;
            e.DragUIOverride.IsCaptionVisible = true;

            // DON'T mark the event as handled - if you do, we won't get the Drop event.
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        // Don't intercept internal band drag-drop during edit mode
        if (_draggedBand != null)
        {
            Logger.LogDebug("[DockDrop] RootGrid_Drop: ignoring (internal band drag in progress)");
            return;
        }

        var hasStorageItems = e.DataView.Contains(StandardDataFormats.StorageItems);
        var hasUri = e.DataView.Contains(StandardDataFormats.Uri);

        if (!hasStorageItems && !hasUri)
        {
            return;
        }

        e.Handled = true;

        using var timeout = new CancellationTokenSource(DropTimeout);
        var deferral = e.GetDeferral();
        try
        {
            var bookmarksManager = App.Current.Services.GetService<IBookmarksManager>();
            if (bookmarksManager == null)
            {
                Logger.LogWarning("[DockDrop] IBookmarksManager service is not registered; cannot pin dropped item");
                return;
            }

            if (hasStorageItems)
            {
                var items = await e.DataView.GetStorageItemsAsync().AsTask().WaitAsync(timeout.Token);
                var bookmarks = new List<(string Name, string Target)>();
                foreach (var item in items)
                {
                    var path = item.Path;
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    bookmarks.Add(await DockDropHelper.GetBookmarkAsync(path, timeout.Token));
                }

                timeout.Token.ThrowIfCancellationRequested();
                foreach (var (name, target) in bookmarks)
                {
                    AddBookmarkAndPinToDock(bookmarksManager, name, target);
                }

                if (bookmarks.Count > 0)
                {
                    return;
                }
            }

            if (hasUri)
            {
                var uri = await e.DataView.GetUriAsync().AsTask().WaitAsync(timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                var url = uri.AbsoluteUri;
                var name = uri.Host;
                AddBookmarkAndPinToDock(bookmarksManager, name, url);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Logger.LogWarning("[DockDrop] Timed out resolving dropped items");
            WeakReferenceMessenger.Default.Send(new ShowToastMessage(RS_.GetString("Dock_Drop_TimedOut")));
        }
        catch (Exception ex)
        {
            Logger.LogError("[DockDrop] Error handling file drop on dock", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static void AddBookmarkAndPinToDock(IBookmarksManager bookmarksManager, string name, string bookmarkValue)
    {
        var bookmark = bookmarksManager.Add(name, bookmarkValue);

        // Make the command ID exactly the same as the ID it would have in the
        // top-level list, so that pinning to the dock from the top-level is seamless.
        var commandId = Ext.Bookmarks.Helpers.CommandIds.GetLaunchBookmarkItemId(bookmark.Id);
        Logger.LogDebug($"[DockDrop] Pinning dropped item '{name}' as bookmark id={bookmark.Id} (commandId='{commandId}')");
        WeakReferenceMessenger.Default.Send(new PinToDockMessage("Bookmarks", commandId, true, WithReload: false));
    }

    public void Receive(CrossMonitorBandDropMessage message)
    {
        // Only match if this dock has a real monitor ID that matches the source.
        if (ViewModel.MonitorDeviceId is null)
        {
            return;
        }

        if (!string.Equals(ViewModel.MonitorDeviceId, message.SourceMonitorDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.RemoveBandById(message.BandId);
        });
    }

    public void Dispose()
    {
        Loaded -= DockControl_Loaded;
        Unloaded -= DockControl_Unloaded;
        ContentGrid.OverflowInvoked -= ContentGrid_OverflowInvoked;
        ContentGrid.OverflowContextRequested -= ContentGrid_OverflowContextRequested;
        ContentGrid.OverflowEscapeRequested -= RequestKeyboardFocusRelease;
        ContentGrid.CloseOverflow();
        _menuHost.Close();
        ItemContextMenuFlyout.ViewModel.CommandInvoking -= ContextMenu_CommandInvoking;
        ViewModel.StartItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.CenterItems.CollectionChanged -= BandItems_CollectionChanged;
        ViewModel.EndItems.CollectionChanged -= BandItems_CollectionChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _pageFlyoutController.Dispose();
        DockPageFlyout.Opening -= DockPageFlyout_Opening;
        GC.SuppressFinalize(this);
    }
}
