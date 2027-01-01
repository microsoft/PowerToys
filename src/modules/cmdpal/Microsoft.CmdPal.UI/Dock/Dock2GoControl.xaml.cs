// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Numerics;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using VirtualKey = Windows.System.VirtualKey;

namespace Microsoft.CmdPal.UI.Dock;

internal sealed partial class Dock2GoControl : UserControl
{
    private const double DragThreshold = 4;

    internal static readonly TimeSpan ExitDuration = TimeSpan.FromMilliseconds(160);

    private static readonly TimeSpan EnterDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan SlideInDuration = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan BandExitDuration = TimeSpan.FromMilliseconds(180);

    private readonly ContextMenuHost _menuHost;
    private readonly MainWindowViewModel _paletteViewModel;
    private readonly DataTemplate _backgroundImageTemplate;
    private readonly Thickness _bandPadding;
    private DockBandViewModel[] _bands = [];
    private DockBandViewModel[] _visibleBands = [];
    private DockItemViewModel? _menuItem;
    private MenuFlyout? _overflowFlyout;
    private (Pointer Pointer, int Index, Point Start, Button? Grip)? _bandDrag;
    private WeakReference<object>? _lastFocusedItem;
    private (BackdropParameters Backdrop, BackdropControllerKind Kind, bool ImageMode, bool Colorized)? _appearance;
    private TransitionCollection? _bandTransitions;
    private CompositionScopedBatch? _removingBands;
    private Vector3KeyFrameAnimation? _bandSlide;
    private Visual? _visibilityVisual;
    private UISettings? _uiSettings;
    private bool _isInputActive = true;
    private bool _refreshQueued;
    private bool _layoutQueued;
    private bool _suppressMouseTap;

    internal Dock2GoViewModel ViewModel { get; }

    internal int BandCount => BandPanel.Tiles.Count;

    internal bool IsMenuOpen => ItemContextMenuFlyout.IsOpen || _overflowFlyout?.IsOpen == true || IsEditMenuOpen;

    internal bool IsPaletteVisible { get; set; }

    internal bool CanAnimate => IsLoaded && (_uiSettings ??= new()).AnimationsEnabled;

    private IEnumerable<CmdPalMainControl> BandCards
    {
        get
        {
            var cards = BandPanel.Children.Select(tile => tile.FindDescendant<CmdPalMainControl>()).OfType<CmdPalMainControl>();
            return IsEditing ? cards.Append(EditToolbarCard) : cards;
        }
    }

    private IEnumerable<Control> FocusableItems =>
        BandPanel.Tiles.SelectMany(tile => tile.FindDescendants().OfType<Control>())
            .Where(item => item.Tag is DockItemViewModel or DockBandViewModel &&
                item.IsLoaded && item.IsEnabled && item.IsTabStop && item.Visibility == Visibility.Visible && item.ActualWidth > 0);

    internal bool StackFromRight
    {
        get => BandPanel.StackFromRight;
        set
        {
            UpdateBandTransitions();
            BandPanel.StackFromRight = value;
        }
    }

    internal event EventHandler? LayoutChanged;

    internal event EventHandler? ViewportChanged;

    internal event EventHandler? FocusReturnRequested;

    internal void SetBandLayout(Dock2GoLayout layout)
    {
        if (BandPanel.BandLayout == layout)
        {
            return;
        }

        CancelBandDrag();
        CloseMenu();
        BandPanel.SetBandLayout(layout);
        foreach (var control in BandPanel.FindDescendants().OfType<Control>())
        {
            if (control is DockItemControl or Button { Name: "BandOverflowButton" })
            {
                ApplyItemSize(control);
            }
        }
    }

    internal Dock2GoControl(
        Dock2GoViewModel viewModel,
        TopLevelCommandManager commands,
        MainWindowViewModel paletteViewModel,
        DataTemplate backgroundImageTemplate,
        Thickness paletteShadowPadding)
    {
        ViewModel = viewModel;
        _paletteViewModel = paletteViewModel;
        _backgroundImageTemplate = backgroundImageTemplate;
        InitializeComponent();
        InitializeBandEditing(commands);
        _bandPadding = new Thickness(paletteShadowPadding.Left, paletteShadowPadding.Top, paletteShadowPadding.Right, Dock2GoLayout.Spacing);
        BandScrollerContent.Padding = _bandPadding;

        // The toolbar uses the top shadow padding so the bands stay anchored to the palette.
        EditToolbarCard.Margin = new Thickness(0, _bandPadding.Top, 0, 0);
        BandScrollerContent.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(BandPointerPressed), true);
        _menuHost = new(() => GetMenuAnchor(this), ItemContextMenuFlyout);
        ItemContextMenuFlyout.ViewModel.CommandInvoking += Menu_CommandInvoking;
        BandPanel.ExtentChanged += BandPanel_ExtentChanged;
        BandScroller.ViewChanged += BandScroller_ViewChanged;

        ViewModel.Bands.CollectionChanged += Bands_CollectionChanged;
        UpdateBandSubscriptions();
    }

    internal void Detach()
    {
        _removingBands = null;
        CancelBandDrag();
        CloseMenu();
        foreach (var card in BandCards)
        {
            card.ClearBackdrop();
        }

        if (!IsEditing)
        {
            EditToolbarCard.ClearBackdrop();
        }

        _refreshQueued = false;
        _layoutQueued = false;
        ItemContextMenuFlyout.ViewModel.CommandInvoking -= Menu_CommandInvoking;
        BandPanel.ExtentChanged -= BandPanel_ExtentChanged;
        BandScroller.ViewChanged -= BandScroller_ViewChanged;
        ViewModel.Bands.CollectionChanged -= Bands_CollectionChanged;
        foreach (var band in _bands)
        {
            band.PropertyChanged -= Band_PropertyChanged;
            band.Items.CollectionChanged -= BandItems_CollectionChanged;
        }

        ViewModel.Dispose();
    }

    internal void ApplyBackdrop(BackdropParameters backdrop, BackdropControllerKind kind, bool isImageMode, bool hasColorization)
    {
        _appearance = (backdrop, kind, isImageMode, hasColorization);
        foreach (var card in BandCards)
        {
            ApplyBandBackdrop(card);
        }
    }

    internal void SetIsInputActive(bool isActive)
    {
        _isInputActive = isActive;
        if (!isActive)
        {
            CancelBandDrag();
        }

        foreach (var card in BandCards)
        {
            card.SetIsInputActive(isActive);
        }
    }

    private void BandItems_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        ApplyItemSize((DockItemControl)args.Element);
    }

    private void ApplyItemSize(Control control)
    {
        var layout = BandPanel.BandLayout;
        control.Height = layout.ItemHeight;
        if (control is DockItemControl item)
        {
            var padding = layout.IsCompact ? 4 : 8;
            item.IsCompact = layout.IsCompact;
            item.MinWidth = layout.ItemMinWidth;
            item.Padding = new Thickness(padding, 0, padding, 0);
        }
        else
        {
            control.Width = layout.ItemMinWidth;
        }
    }

    private void BandCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is CmdPalMainControl card)
        {
            card.SetCardStretch(true);
            card.CardElement.Translation = new(0, 0, 8);
            card.SetIsInputActive(_isInputActive);
            ApplyBandBackdrop(card);
        }
    }

    private void ApplyBandBackdrop(CmdPalMainControl card)
    {
        if (_appearance is { } appearance)
        {
            card.BackgroundLayer = appearance.ImageMode
                ? card.BackgroundLayer ?? new ContentPresenter
                {
                    Content = _paletteViewModel,
                    ContentTemplate = _backgroundImageTemplate,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch,
                }
                : null;
            card.ApplyBackdrop(appearance.Backdrop, appearance.Kind, appearance.ImageMode, appearance.Colorized);
        }
    }

    internal bool TryFocusBand()
    {
        object? remembered = null;
        _lastFocusedItem?.TryGetTarget(out remembered);
        var items = FocusableItems.ToArray();
        var lastItem = items.FirstOrDefault(item => ReferenceEquals(item.Tag, remembered));
        return (lastItem is not null && FocusItem(lastItem)) || items.Any(FocusItem) || (IsEditing && FocusItem(EditAddBandButton));
    }

    internal void CloseMenu()
    {
        _menuHost.Close();
        _overflowFlyout?.Hide();
        CloseEditMenus();
        _menuItem = null;
    }

    internal bool CancelBandDrag()
    {
        if (_bandDrag is not { } drag)
        {
            return false;
        }

        _bandDrag = null;
        BandPanel.Tiles[drag.Index].Opacity = 1;
        BandDropIndicator.Visibility = Visibility.Collapsed;
        BandScrollerContent.ReleasePointerCapture(drag.Pointer);
        return true;
    }

    internal void ScrollToFirstRow()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            BandScroller.ChangeView(null, BandScroller.ScrollableHeight, null, disableAnimation: true));
    }

    internal IEnumerable<Rect> GetContentBounds()
    {
        if (IsEditing)
        {
            yield return EditToolbarCard.TransformToVisual(null).TransformBounds(new Rect(0, 0, EditToolbarCard.ActualWidth, EditToolbarCard.ActualHeight));
        }

        var viewport = BandScroller.TransformToVisual(null).TransformBounds(new Rect(0, 0, BandScroller.ActualWidth, BandScroller.ActualHeight));
        var transform = BandPanel.TransformToVisual(null);
        foreach (var row in BandPanel.GetRowBounds())
        {
            var bounds = transform.TransformBounds(IsEditing ? GetEditHandleBounds(row) : row);
            bounds.Intersect(viewport);
            if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                yield return bounds;
            }
        }

        if (BandScroller.ScrollableHeight > 0 && BandScroller.FindDescendant<ScrollBar>(bar => bar.Orientation == Orientation.Vertical) is { } scrollbar)
        {
            yield return scrollbar.TransformToVisual(null).TransformBounds(new Rect(0, 0, scrollbar.ActualWidth, scrollbar.ActualHeight));
        }
    }

    private void BandScroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BandViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ScrollToFirstRow();
    }

    private void BandPanel_ExtentChanged(object? sender, EventArgs e)
    {
        // Refresh the HWND after measure and arrange have finished.
        if (!_layoutQueued)
        {
            _layoutQueued = DispatcherQueue.TryEnqueue(() =>
            {
                if (_layoutQueued)
                {
                    _layoutQueued = false;
                    LayoutChanged?.Invoke(this, EventArgs.Empty);
                }
            });
        }
    }

    private void Bands_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QueueBandRefresh();
    }

    private void BandItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QueueBandRefresh();
    }

    private void Band_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DockBandViewModel.IsLoadingDock2GoItems))
        {
            QueueBandRefresh();
        }
    }

    private void QueueBandRefresh()
    {
        // Let the repeaters finish their collection notifications before changing the visual tree.
        if (!_refreshQueued)
        {
            _refreshQueued = DispatcherQueue.TryEnqueue(() =>
            {
                if (_refreshQueued)
                {
                    _refreshQueued = false;
                    UpdateBandSubscriptions();
                }
            });
        }
    }

    private void UpdateBandSubscriptions()
    {
        foreach (var band in _bands)
        {
            band.PropertyChanged -= Band_PropertyChanged;
            band.Items.CollectionChanged -= BandItems_CollectionChanged;
        }

        _bands = [.. ViewModel.Bands];
        foreach (var band in _bands)
        {
            if (band.IsLoadingDock2GoItems)
            {
                band.PropertyChanged += Band_PropertyChanged;
            }

            band.Items.CollectionChanged += BandItems_CollectionChanged;
        }

        UpdateLayoutForBands();
    }

    internal void AnimateVisibility(bool show, bool fromHidden = false)
    {
        if (!CanAnimate)
        {
            ResetVisibilityAnimations();
            return;
        }

        var visual = _visibilityVisual ??= ElementCompositionPreview.GetElementVisual(this);
        var compositor = visual.Compositor;
        ElementCompositionPreview.GetElementVisual(BandScroller).Clip ??= compositor.CreateInsetClip();
        var slide = _bandSlide ??= compositor.CreateVector3KeyFrameAnimation();
        slide.Target = nameof(UIElement.Translation);
        slide.Duration = show ? SlideInDuration : ExitDuration;
        var easing = show
            ? compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.8f), new Vector2(0.25f, 1))
            : compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.8f, 0.5f));
        slide.InsertKeyFrame(1, show ? Vector3.Zero : new Vector3(0, (float)BandScroller.ActualHeight, 0), easing);

        for (var index = 0; index < BandCount; index++)
        {
            var tile = BandPanel.Tiles[index];
            slide.DelayTime = fromHidden ? Dock2GoLayout.GetBandRevealDelay(index, BandCount) : TimeSpan.Zero;
            if (fromHidden)
            {
                // Start at the palette edge without changing the arranged slot or pin order.
                var distance = BandPanel.ActualHeight + Dock2GoLayout.Spacing - LayoutInformation.GetLayoutSlot((FrameworkElement)tile).Y;
                tile.Translation = new Vector3(0, (float)distance, 0);
                FadeInBand(tile, slide.DelayTime);
            }

            tile.StartAnimation(slide);
        }

        if (fromHidden && !IsEditing)
        {
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Opacity = 1;
        }
        else
        {
            Fade(visual, show ? 1 : 0, show ? EnterDuration : ExitDuration);
        }
    }

    internal void OnPaletteHidden()
    {
        IsPaletteVisible = false;
        UpdateBandTransitions();
        if (_removingBands is not null)
        {
            _removingBands = null;
            UpdateLayoutForBands(finishingRemoval: true);
        }

        ResetVisibilityAnimations();
    }

    private void ResetVisibilityAnimations()
    {
        if (_visibilityVisual is { } visual)
        {
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Opacity = 1;
        }

        foreach (var tile in BandPanel.Tiles)
        {
            if (_bandSlide is not null)
            {
                tile.StopAnimation(_bandSlide);
                tile.Translation = Vector3.Zero;
            }

            var tileVisual = ElementCompositionPreview.GetElementVisual(tile);
            tileVisual.StopAnimation(nameof(Visual.Opacity));
            tileVisual.Opacity = 1;
        }
    }

    private static void FadeInBand(UIElement tile, TimeSpan delay)
    {
        var visual = ElementCompositionPreview.GetElementVisual(tile);
        visual.Opacity = 0;
        Fade(visual, 1, EnterDuration, delay);
    }

    private static void Fade(Visual visual, float opacity, TimeSpan duration, TimeSpan delay = default)
    {
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.DelayTime = delay;
        fade.Duration = duration;
        fade.InsertKeyFrame(1, opacity);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
    }

    private void UpdateBandTransitions()
    {
        BandPanel.ChildrenTransitions = IsPaletteVisible && CanAnimate
            ? _bandTransitions ??= new TransitionCollection { new RepositionThemeTransition { IsStaggeringEnabled = false } }
            : null;
    }

    private void UpdateLayoutForBands(bool finishingRemoval = false)
    {
        if (_removingBands is not null && !finishingRemoval)
        {
            return;
        }

        // Keep a presented tile in place until its replacement has read the provider's items.
        var bands = _bands.Select(band => band.IsLoadingDock2GoItems && band.Items.Count == 0
                ? _visibleBands.FirstOrDefault(old => old.Dock2GoPin == band.Dock2GoPin) ?? band
                : band)
            .Where(band => band.Items.Count > 0).ToArray();
        if (bands.SequenceEqual(_visibleBands) && !finishingRemoval)
        {
            return;
        }

        CancelBandDrag();
        var returnFocus = IsMenuOpen ||
            (XamlRoot is { } root &&
             FocusManager.GetFocusedElement(root) is FrameworkElement focused &&
             ReferenceEquals(focused.FindAscendant<Dock2GoControl>(), this));
        CloseMenu();

        var existingTiles = BandPanel.Children.OfType<ContentControl>()
            .ToDictionary(tile => (DockBandViewModel)tile.Content);
        var removedTiles = _visibleBands.Except(bands).Select(band => existingTiles[band]).ToArray();
        var outgoingTiles = IsPaletteVisible && CanAnimate
            ? removedTiles.Where(tile => tile.IsEnabled && tile.Content is DockBandViewModel { Items.Count: > 0 } old &&
                !bands.Any(band => band.Dock2GoPin == old.Dock2GoPin)).ToArray()
            : [];
        if (outgoingTiles.Length > 0)
        {
            AnimateBandRemoval(outgoingTiles);
        }
        else
        {
            UpdateTileOrder(bands, existingTiles, removedTiles);
        }

        if (returnFocus)
        {
            if (IsEditing)
            {
                QueueEditFocus();
            }
            else
            {
                FocusReturnRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void AnimateBandRemoval(ContentControl[] removedTiles)
    {
        // Keep the layout fixed while the full cards shrink into their centers.
        var batch = ElementCompositionPreview.GetElementVisual(this).Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _removingBands = batch;
        batch.Completed += (_, _) =>
        {
            if (_removingBands == batch)
            {
                _removingBands = null;
                UpdateLayoutForBands(finishingRemoval: true);
            }
        };

        foreach (var tile in removedTiles)
        {
            tile.IsEnabled = false;
            tile.IsHitTestVisible = false;

            var visual = ElementCompositionPreview.GetElementVisual(tile);
            visual.CenterPoint = new Vector3((float)(tile.ActualWidth / 2), (float)(tile.ActualHeight / 2), 0);
            var scale = visual.Compositor.CreateVector3KeyFrameAnimation();
            scale.Duration = BandExitDuration;
            scale.InsertKeyFrame(1, new Vector3(0.15f, 0.15f, 1));
            visual.StartAnimation(nameof(Visual.Scale), scale);

            var opacity = visual.Compositor.CreateScalarKeyFrameAnimation();
            opacity.Duration = BandExitDuration;
            opacity.InsertKeyFrame(0.35f, 1);
            opacity.InsertKeyFrame(1, 0);
            visual.StartAnimation(nameof(Visual.Opacity), opacity);
        }

        batch.End();
    }

    private void UpdateTileOrder(DockBandViewModel[] bands, Dictionary<DockBandViewModel, ContentControl> existingTiles, ContentControl[] removedTiles)
    {
        UpdateBandTransitions();
        foreach (var tile in removedTiles)
        {
            tile.FindDescendant<CmdPalMainControl>()?.ClearBackdrop();
            BandPanel.Children.Remove(tile);
            ViewModel.ReleaseBand((DockBandViewModel)tile.Content);
        }

        var animate = BandPanel.ChildrenTransitions is not null && (_visibleBands.Length > 0 || IsEditing);
        if (animate && !IsEditing && removedTiles.Length == 0 && bands.Length > _visibleBands.Length)
        {
            // A late band can grow the panel upward. Fade it in without sliding existing rows down.
            BandPanel.ChildrenTransitions = null;
        }

        var template = (DataTemplate)Resources["BandTemplate"];
        var tiles = new UIElement[bands.Length];
        var addedCount = bands.Length - (existingTiles.Count - removedTiles.Length);
        var addedIndex = 0;
        for (var index = 0; index < bands.Length; index++)
        {
            var band = bands[index];
            if (!existingTiles.TryGetValue(band, out var tile))
            {
                tile = new ContentControl
                {
                    Content = band,
                    ContentTemplate = template,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch,
                    IsTabStop = false,
                };
                BandPanel.Children.Add(tile);
                ViewModel.RetainBand(band);
                if (animate && !_visibleBands.Any(old => old.Dock2GoPin == band.Dock2GoPin))
                {
                    FadeInBand(tile, Dock2GoLayout.GetBandRevealDelay(addedIndex++, addedCount));
                }
            }
            else if (!tile.IsEnabled)
            {
                tile.IsEnabled = true;
                tile.IsHitTestVisible = true;
                var visual = ElementCompositionPreview.GetElementVisual(tile);
                visual.StopAnimation(nameof(Visual.Opacity));
                visual.Opacity = 1;
                visual.StopAnimation(nameof(Visual.Scale));
                visual.Scale = Vector3.One;
            }

            tile.TabIndex = index;

            // Bands in upper rows slide behind the rows closer to the palette.
            Canvas.SetZIndex(tile, -index);
            tiles[index] = tile;
        }

        // Keep the backdrop connected while moving an existing tile.
        BandPanel.UpdateTileOrder(tiles);
        _visibleBands = bands;

        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BandPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_removingBands is not null)
        {
            return;
        }

        var point = e.GetCurrentPoint(BandPanel);
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse ||
            point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        Button? grip = null;
        if (IsEditing && e.OriginalSource is FrameworkElement origin)
        {
            var button = origin as Button ?? origin.FindAscendant<Button>();
            grip = button is { Name: EditGripName } ? button : null;
        }

        _suppressMouseTap = IsEditing ? grip is not null : KeyModifiers.GetCurrent().OnlyAlt;
        if (!_suppressMouseTap)
        {
            return;
        }

        e.Handled = true;
        var index = grip?.Tag is DockBandViewModel band ? Array.IndexOf(_visibleBands, band) : BandPanel.GetTileAt(point.Position);
        grip?.ReleasePointerCapture(e.Pointer);
        if (index >= 0 && (grip is not null || _visibleBands.Length > 1) && BandScrollerContent.CapturePointer(e.Pointer))
        {
            _bandDrag = (e.Pointer, index, point.Position, grip);
        }
    }

    private void BandPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_bandDrag is not { } drag || e.Pointer.PointerId != drag.Pointer.PointerId)
        {
            return;
        }

        e.Handled = true;
        if (drag.Grip is null && !KeyModifiers.GetCurrent().OnlyAlt)
        {
            CancelBandDrag();
            return;
        }

        if (GetBandDropTarget(e, drag.Index, drag.Start) is not { } target)
        {
            BandDropIndicator.Visibility = Visibility.Collapsed;
            return;
        }

        BandPanel.Tiles[drag.Index].Opacity = 0.65;
        var insertOnRight = target.After != BandPanel.AlignFromRight;
        var edge = insertOnRight
            ? target.Bounds.Right + (Dock2GoLayout.Spacing / 2.0)
            : target.Bounds.Left - (Dock2GoLayout.Spacing / 2.0);
        var maxLeft = Math.Max(0, BandPanel.ActualWidth - BandDropIndicator.Width);
        BandDropIndicator.Height = Math.Min(32, target.Bounds.Height - Dock2GoLayout.Spacing);
        Canvas.SetLeft(BandDropIndicator, Math.Clamp(edge - (BandDropIndicator.Width / 2), 0, maxLeft));
        Canvas.SetTop(BandDropIndicator, target.Bounds.Y + ((target.Bounds.Height - BandDropIndicator.Height) / 2));
        BandDropIndicator.Visibility = Visibility.Visible;
    }

    private void BandPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_bandDrag is not { } drag || e.Pointer.PointerId != drag.Pointer.PointerId ||
            e.GetCurrentPoint(BandPanel).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
        {
            return;
        }

        var target = drag.Grip is not null || KeyModifiers.GetCurrent().OnlyAlt ? GetBandDropTarget(e, drag.Index, drag.Start) : null;
        var gripClick = drag.Grip is not null && !MovedPastDragThreshold(drag.Start, e.GetCurrentPoint(BandPanel).Position);
        CancelBandDrag();
        e.Handled = true;
        if (target is { } drop)
        {
            ViewModel.MoveBand(_visibleBands[drag.Index], _visibleBands[drop.Index], drop.After);
        }
        else if (gripClick && drag.Grip is { } grip)
        {
            ShowBandEditMenu(grip);
        }
    }

    private void BandPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_bandDrag?.Pointer.PointerId == e.Pointer.PointerId)
        {
            CancelBandDrag();
        }
    }

    private (int Index, bool After, Rect Bounds)? GetBandDropTarget(PointerRoutedEventArgs e, int sourceIndex, Point start)
    {
        var point = e.GetCurrentPoint(BandPanel).Position;
        var viewport = new Rect(0, 0, BandScroller.ViewportWidth, BandScroller.ViewportHeight);
        if (!MovedPastDragThreshold(start, point) ||
            !viewport.Contains(e.GetCurrentPoint(BandScroller).Position))
        {
            return null;
        }

        if (IsEditing && GetEditHandleBounds(new Rect(0, 0, BandPanel.ActualWidth, BandPanel.ActualHeight)).Contains(point))
        {
            point = new Point(Math.Clamp(point.X, 0, BandPanel.ActualWidth), Math.Max(0, point.Y));
        }

        return BandPanel.FindDropTarget(sourceIndex, point);
    }

    private static bool MovedPastDragThreshold(Point start, Point end)
    {
        return Math.Abs(end.X - start.X) >= DragThreshold || Math.Abs(end.Y - start.Y) >= DragThreshold;
    }

    private static ContextMenuAnchor GetMenuAnchor(FrameworkElement element)
    {
        return new(element, null, FlyoutPlacementMode.Bottom, ContextMenuFilterLocation.Top);
    }

    private void Item_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (sender is DockItemControl { Tag: DockItemViewModel item } control &&
            CreateMenuRequest(control, item, null) is { } request)
        {
            _menuHost.Show(request);
            e.Handled = true;
        }
    }

    private void Item_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        if (modifiers.OnlyCtrl && e.Key == VirtualKey.K && control is Button { Name: EditGripName } grip)
        {
            ShowBandEditMenu(grip);
            e.Handled = true;
            return;
        }

        if (modifiers.None && e.Key == VirtualKey.Escape)
        {
            FocusReturnRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (modifiers.None && e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)
        {
            if (!TryMoveFocus(control, e.Key) && e.Key == VirtualKey.Down)
            {
                if (IsEditing)
                {
                    FocusItem(EditAddBandButton);
                }
                else
                {
                    FocusReturnRequested?.Invoke(this, EventArgs.Empty);
                }
            }

            e.Handled = true;
            return;
        }

        if (control is DockItemControl { Tag: DockItemViewModel item } dockItem)
        {
            var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key, 0);
            e.Handled = DockItemActions.TryHandleKey(
                item,
                chord,
                InvokeItem,
                submenu => _menuHost.ShowAfterKeyEvent(() => ReferenceEquals(dockItem.Tag, item) && dockItem.FocusState != FocusState.Unfocused
                    ? CreateMenuRequest(dockItem, item, submenu)
                    : null));
        }
    }

    private void Item_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: { } item })
        {
            _lastFocusedItem = new(item);
        }
    }

    private bool TryMoveFocus(Control current, VirtualKey key)
    {
        var items = FocusableItems.ToArray();
        var fromIndex = Array.IndexOf(items, current);
        if (fromIndex < 0)
        {
            return false;
        }

        var positions = items.Select(item =>
        {
            var center = item.TransformToVisual(BandPanel).TransformPoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2));
            return ((int)(center.Y / BandPanel.BandLayout.RowPitch), center.X);
        }).ToArray();

        // The panel's local X axis is mirrored in right-to-left layouts.
        if (BandPanel.FlowDirection == FlowDirection.RightToLeft && key is VirtualKey.Left or VirtualKey.Right)
        {
            key = key == VirtualKey.Left ? VirtualKey.Right : VirtualKey.Left;
        }

        var nextIndex = Dock2GoLayout.FindDirectionalItem(positions, fromIndex, key);
        return nextIndex >= 0 && FocusItem(items[nextIndex]);
    }

    private static bool FocusItem(Control item)
    {
        if (!item.IsEnabled || !item.IsTabStop || !item.Focus(FocusState.Keyboard))
        {
            return false;
        }

        item.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        return true;
    }

    private static Dock2GoItemLayout GetBandItemLayout(Button button)
    {
        var repeater = (ItemsRepeater)button.FindName("BandItems");
        return (Dock2GoItemLayout)repeater.Layout;
    }

    private void BandOverflowButton_Loaded(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        ApplyItemSize(button);
        GetBandItemLayout(button).SetOverflowButton(button);
    }

    private void OverflowFlyout_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout { Target: Button { Tag: DockBandViewModel band } button } flyout)
        {
            return;
        }

        _overflowFlyout = flyout;
        flyout.Items.Clear();
        foreach (var item in band.Items.Skip(GetBandItemLayout(button).VisibleItemCount))
        {
            var iconBox = new IconBox { Width = 16, Height = 16, SourceKey = item.Icon };
            iconBox.SourceRequested += IconProvider.SourceRequested16;
            var menuItem = new MenuFlyoutItem
            {
                Text = string.IsNullOrWhiteSpace(item.Tooltip) ? item.Name : item.Tooltip.Replace('\n', ' '),
                Icon = new ContentIcon { Content = iconBox },
            };
            menuItem.Click += (_, _) =>
            {
                var index = band.Items.IndexOf(item);
                if (index >= 0)
                {
                    InvokeItem(band.Items[index]);
                }
            };
            flyout.Items.Add(menuItem);
        }
    }

    private void OverflowFlyout_Closed(object sender, object e)
    {
        if (ReferenceEquals(sender, _overflowFlyout))
        {
            _overflowFlyout = null;
        }
    }

    private ContextMenuRequest? CreateMenuRequest(DockItemControl control, DockItemViewModel item, CommandContextItemViewModel? submenu)
    {
        if (!control.IsLoaded || !item.CanOpenContextMenu)
        {
            return null;
        }

        _menuItem = item;
        return new ContextMenuRequest(item) { Anchor = GetMenuAnchor(control), InitialSubmenu = submenu };
    }

    private void Item_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is DockItemControl { Tag: DockItemViewModel item })
        {
            if (!IsEditing && (!_suppressMouseTap || e.PointerDeviceType != PointerDeviceType.Mouse))
            {
                InvokeItem(item);
            }

            e.Handled = true;
        }
    }

    private static void InvokeItem(CommandItemViewModel item)
    {
        var message = DockItemActions.CreateInvocationMessage(item);
        message.TransientPage = false;
        WeakReferenceMessenger.Default.Send(message);
    }

    private void Menu_CommandInvoking(object? sender, CommandInvokingEventArgs e)
    {
        if (_menuItem is { } item)
        {
            e.Handled = true;
            var message = DockItemActions.WithOwnerContext(e.Message, e.Command);
            WeakReferenceMessenger.Default.Send(DockItemActions.WithOwnerContext(message, item));
        }
    }
}
