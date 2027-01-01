// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.ViewManagement;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.ExtViews.Controls;

public sealed partial class ImageContentViewer : UserControl
{
    private const double MaxHeightSafetyPadding = 12 + 20 + 20; // a few pixels to be safe
    private const double ZoomButtonMinPreviewSizeFactor = 2;

    public static readonly DependencyProperty UniformFitEnabledProperty = DependencyProperty.Register(
        nameof(UniformFitEnabled), typeof(bool), typeof(ImageContentViewer), new PropertyMetadata(true));

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(ContentImageViewModel), typeof(ImageContentViewer), new PropertyMetadata(null, OnViewModelChanged));

    private readonly object? _zoomButtonToolTip;
    private DispatcherQueueTimer? _resizeDebounceTimer;
    private Microsoft.UI.Xaml.Controls.Page? _parentPage;
    private ScrollViewer? _detailsViewport;
    private long _viewportWidthToken;
    private long _viewportHeightToken;
    private long _viewportMaxHeightToken;
    private long _viewportVisibilityToken;
    private bool _openZoomAfterMenuCloses;
    private Action<bool>? _closeZoomOverlay;
    private ContentImageViewModel? _observedViewModel;
    private UISettings? _uiSettings;
    private Storyboard? _zoomButtonAnimation;
    private double? _expandedZoomButtonWidth;
    private double _targetZoomButtonWidth;
    private bool _zoomButtonHovered;
    private bool _previewHovered;
    private bool _zoomButtonOnDemand;
    private Size _availableSize;
    private ImagePreviewDecode? _previewDecode;

    public bool UniformFitEnabled
    {
        get => (bool)GetValue(UniformFitEnabledProperty);
        set => SetValue(UniformFitEnabledProperty, value);
    }

    public ContentImageViewModel? ViewModel
    {
        get => (ContentImageViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public ImageContentViewer()
    {
        InitializeComponent();
        Image.DecodeMode = ImageDecodeMode.Preview;
        _targetZoomButtonWidth = OpenZoomOverlayButton.Width;
        _zoomButtonToolTip = ToolTipService.GetToolTip(OpenZoomOverlayButton);
        Image.SourceRequestCompleted += Image_SourceRequestCompleted;
        Loaded += ImageContentViewer_Loaded;
        Unloaded += ImageContentViewer_Unloaded;
        RegisterPropertyChangedCallback(VisibilityProperty, ZoomSourceVisibility_Changed);
    }

    private void ImageContentViewer_Loaded(object sender, RoutedEventArgs e)
    {
        // Debounce timer for resize
        var dq = DispatcherQueue.GetForCurrentThread();
        _resizeDebounceTimer = dq.CreateTimer();
        _resizeDebounceTimer.Interval = TimeSpan.FromMilliseconds(120);
        _resizeDebounceTimer.IsRepeating = false;
        _resizeDebounceTimer.Tick += ResizeDebounceTimer_Tick;

        _detailsViewport = FindDetailsViewport();
        if (_detailsViewport is { } viewport)
        {
            _viewportWidthToken = viewport.RegisterPropertyChangedCallback(ScrollViewer.ViewportWidthProperty, DetailsViewport_Changed);
            _viewportHeightToken = viewport.RegisterPropertyChangedCallback(ScrollViewer.ViewportHeightProperty, DetailsViewport_Changed);
            _viewportMaxHeightToken = viewport.RegisterPropertyChangedCallback(MaxHeightProperty, DetailsViewport_Changed);
            _viewportVisibilityToken = viewport.RegisterPropertyChangedCallback(VisibilityProperty, ZoomSourceVisibility_Changed);
        }
        else
        {
            _parentPage = FindParentPage();
            if (_parentPage is not null)
            {
                _parentPage.SizeChanged += ParentPage_SizeChanged;
            }
        }

        ApplyViewModel();
    }

    private void ImageContentViewer_Unloaded(object sender, RoutedEventArgs e)
    {
        DismissZoomForSourceChange();
        ObserveViewModel(null);
        PreviewLayout.MinHeight = 0;
        _zoomButtonHovered = false;
        _previewHovered = false;
        _expandedZoomButtonWidth = null;
        UpdateZoomButtonWidth(animate: false);
        _zoomButtonAnimation?.Stop();
        _zoomButtonAnimation = null;

        if (_resizeDebounceTimer is not null)
        {
            _resizeDebounceTimer.Stop();
            _resizeDebounceTimer.Tick -= ResizeDebounceTimer_Tick;
            _resizeDebounceTimer = null;
        }

        if (_detailsViewport is { } viewport)
        {
            viewport.UnregisterPropertyChangedCallback(ScrollViewer.ViewportWidthProperty, _viewportWidthToken);
            viewport.UnregisterPropertyChangedCallback(ScrollViewer.ViewportHeightProperty, _viewportHeightToken);
            viewport.UnregisterPropertyChangedCallback(MaxHeightProperty, _viewportMaxHeightToken);
            viewport.UnregisterPropertyChangedCallback(VisibilityProperty, _viewportVisibilityToken);
            _detailsViewport = null;
        }

        if (_parentPage is not null)
        {
            _parentPage.SizeChanged -= ParentPage_SizeChanged;
            _parentPage = null;
        }
    }

    // Templates bind ViewModel, so a recycled viewer follows its new item however the item arrives.
    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ImageContentViewer { IsLoaded: true } viewer)
        {
            viewer.DismissZoomForSourceChange();
            viewer.ApplyViewModel();
        }
    }

    private void ApplyViewModel()
    {
        ObserveViewModel(ViewModel);
        ApplyMaxDimensions();
        UpdateBorderMaxHeight();
        ApplyImage();
        if (_previewDecode is not null)
        {
            ScheduleResizeUpdate();
        }

        LayoutOverlayButton();
    }

    private void ObserveViewModel(ContentImageViewModel? viewModel)
    {
        if (ReferenceEquals(_observedViewModel, viewModel))
        {
            return;
        }

        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        }

        _observedViewModel = viewModel;
        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void DetailsViewport_Changed(DependencyObject sender, DependencyProperty property) => ScheduleResizeUpdate();

    private void ParentPage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ScheduleResizeUpdate();
        LayoutOverlayButton();
    }

    private void ScheduleResizeUpdate()
    {
        if (_resizeDebounceTimer is { } timer)
        {
            timer.Stop();
            timer.Start();
        }
    }

    private void ResizeDebounceTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        UpdateBorderMaxHeight();
        LayoutOverlayButton();

        if (_previewDecode is { } decode && XamlRoot is { } root)
        {
            var bounds = GetPreviewDecodeBounds();
            if (decode.NeedsRefresh(bounds, root.RasterizationScale))
            {
                Image.RefreshSourceForSizeChange();
            }
        }
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _observedViewModel))
        {
            return;
        }

        var name = e.PropertyName;
        if (name == nameof(ContentImageViewModel.Image))
        {
            ApplyImage();
            LayoutOverlayButton();
        }
        else if (name is nameof(ContentImageViewModel.MaxWidth) or nameof(ContentImageViewModel.MaxHeight))
        {
            ApplyMaxDimensions();
            UpdateBorderMaxHeight();
            ScheduleResizeUpdate();
            LayoutOverlayButton();
        }
    }

    private void ApplyImage()
    {
        var sourceKey = ViewModel?.Image;
        if (ReferenceEquals(sourceKey, Image.SourceKey))
        {
            return;
        }

        DismissZoomForSourceChange();
        if (sourceKey is null)
        {
            PreviewLayout.MinHeight = 0;
        }
        else if (Image.Source is not null)
        {
            // Keep the preview height while the replacement image loads.
            PreviewLayout.MinHeight = PreviewLayout.ActualHeight;
        }

        _previewDecode = null;
        Image.SourceKey = sourceKey;
    }

    private void Image_SourceRequestCompleted(object? sender, EventArgs e)
    {
        PreviewLayout.MinHeight = 0;
        if (_previewDecode is { } decode)
        {
            decode.Complete(Image.Source is ImageIconSource { ImageSource: BitmapImage });
            ScheduleResizeUpdate();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_availableSize.Equals(availableSize))
        {
            _availableSize = availableSize;
            if (_previewDecode is not null)
            {
                ScheduleResizeUpdate();
            }
        }

        return base.MeasureOverride(availableSize);
    }

    private void Image_SourceRequested(IconBox sender, SourceRequestedEventArgs args)
    {
        if (!CanDecodeToBounds(args.Key as IconInfoViewModel, args.Theme))
        {
            _previewDecode = null;
            IconProvider.SourceRequestedPreview(args);
            return;
        }

        var bounds = GetPreviewDecodeBounds();
        var decode = new ImagePreviewDecode(bounds);
        _previewDecode = decode;
        if (!bounds.IsEmpty)
        {
            IconProvider.SourceRequestedPreview(args, decode);
        }
    }

    private Size GetPreviewDecodeBounds()
    {
        var viewportSize = _detailsViewport is { } viewport
            ? new Size(viewport.ViewportWidth, GetDetailsPreviewHeight(viewport))
            : XamlRoot?.Size ?? Size.Empty;
        return ImagePreviewDecode.GetBounds(
            _availableSize,
            new Size(FitViewbox.MaxWidth, ImageBorder.MaxHeight),
            viewportSize);
    }

    // Bitmap streams and files decode to the preview bounds; the zoom viewer loads them at full size.
    private static bool CanDecodeToBounds(IconInfoViewModel? image, ElementTheme theme)
    {
        var data = image?.IconForTheme(theme == ElementTheme.Light);
        return string.IsNullOrEmpty(data?.Icon)
            ? data?.Data?.Unsafe is not null
            : ImagePreviewDecode.TryGetBitmapFilePath(data.Icon, out _);
    }

    // The preview may be decoded below native size, so copies come from the source.
    private static async Task<RandomAccessStreamReference?> GetOriginalBitmapAsync(IconInfoViewModel? image, ElementTheme theme)
    {
        if (image?.IconForTheme(theme == ElementTheme.Light) is not { } data)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(data.Icon))
        {
            return ImagePreviewDecode.TryGetBitmapFilePath(data.Icon, out var path)
                ? RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(path))
                : null;
        }

        return data.Data?.Unsafe switch
        {
            null => null,
            RandomAccessStreamReference reference => reference,
            { } reference => RandomAccessStreamReference.CreateFromStream(await reference.OpenReadAsync()),
        };
    }

    private void ApplyMaxDimensions()
    {
        FitViewbox.MaxWidth = ViewModel?.MaxWidth ?? double.PositiveInfinity;
        FitViewbox.MaxHeight = ViewModel?.MaxHeight ?? double.PositiveInfinity;
        ImageBorder.MaxWidth = FitViewbox.MaxWidth;
    }

    private async void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        if (this.Image.Source is FontIconSource fontIconSource)
        {
            ClipboardHelper.SetText(fontIconSource.Glyph);
            SendCopiedImageToast();
            return;
        }

        try
        {
            if (await GetOriginalBitmapAsync(ViewModel?.Image, ActualTheme) is { } originalBitmap)
            {
                var originalPackage = new DataPackage();
                originalPackage.SetBitmap(originalBitmap);
                Clipboard.SetContent(originalPackage);
                SendCopiedImageToast();
                return;
            }

            var renderTarget = new RenderTargetBitmap();
            await renderTarget.RenderAsync(this.Image);

            var pixelBuffer = await renderTarget.GetPixelsAsync();
            var pixels = pixelBuffer.ToArray();

            var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                (uint)renderTarget.PixelWidth,
                (uint)renderTarget.PixelHeight,
                96,
                96,
                pixels);
            await encoder.FlushAsync();

            var dataPackage = new DataPackage();
            dataPackage.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(dataPackage);
            SendCopiedImageToast();
        }
        catch
        {
            CopyImageUri_Click(sender, e);
        }
    }

    private void CopyImageUri_Click(object sender, RoutedEventArgs e)
    {
        var iconVm = ViewModel?.Image;
        var lightTheme = ActualTheme == ElementTheme.Light;
        var data = lightTheme ? iconVm?.Light : iconVm?.Dark;
        var srcKey = data?.Icon ?? string.Empty;
        if (Uri.TryCreate(srcKey, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https")
        {
            ClipboardHelper.SetText(srcKey);
            WeakReferenceMessenger.Default.Send(new ShowToastMessage(RS_.GetString("ImageContentViewer_Toast_CopiedLink")));
        }
    }

    private static void SendCopiedImageToast()
    {
        WeakReferenceMessenger.Default.Send(new ShowToastMessage(RS_.GetString("ImageContentViewer_Toast_CopiedImage")));
    }

    private void OpenZoomOverlay_Click(object sender, RoutedEventArgs e) => OpenZoomOverlay();

    private void OpenZoomOverlayFromMenu_Click(object sender, RoutedEventArgs e)
    {
        _openZoomAfterMenuCloses = true;
        if (!PreviewMenu.IsOpen)
        {
            QueueZoomAfterMenuCloses();
        }
    }

    private void PreviewMenu_Closed(object sender, object e) => QueueZoomAfterMenuCloses();

    private void QueueZoomAfterMenuCloses()
    {
        if (_openZoomAfterMenuCloses)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_openZoomAfterMenuCloses)
                {
                    _openZoomAfterMenuCloses = false;
                    OpenZoomOverlay();
                }
            });
        }
    }

    private void ZoomSourceVisibility_Changed(DependencyObject sender, DependencyProperty property)
    {
        if (sender is UIElement { Visibility: Visibility.Collapsed })
        {
            DismissZoomForSourceChange();
        }
    }

    private void DismissZoomForSourceChange()
    {
        _openZoomAfterMenuCloses = false;
        _closeZoomOverlay?.Invoke(false);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);

        // The viewer stands in for the zoom button only while it is the focus target.
        if (!e.Handled && IsTabStop && ReferenceEquals(e.OriginalSource, this) &&
            e.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            e.Handled = true;
            OpenZoomOverlay();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ImageContentViewerAutomationPeer(this);

    private bool FocusKeyboardTarget(FocusState focusState)
    {
        if (IsTabStop)
        {
            return Focus(focusState);
        }

        return OpenZoomOverlayButton.Visibility == Visibility.Visible && OpenZoomOverlayButton.Focus(focusState);
    }

    private void OpenZoomOverlay()
    {
        if (_closeZoomOverlay is not null || !IsLoaded || Visibility != Visibility.Visible ||
            _detailsViewport?.Visibility == Visibility.Collapsed || XamlRoot is not { } root ||
            Image.SourceKey is not { } sourceKey)
        {
            return;
        }

        var dockPage = this.FindAscendant<DockPageControl>();
        var popup = dockPage is null ? new Popup { XamlRoot = root } : null;
        var overlay = new Grid
        {
            Background = new AcrylicBrush
            {
                TintColor = Microsoft.UI.Colors.Black,
                TintOpacity = 0.7,
                TintLuminosityOpacity = 0.5,
                FallbackColor = Microsoft.UI.Colors.Gray,
                AlwaysUseFallback = false,
            },
            TabFocusNavigation = KeyboardNavigationMode.Cycle,
        };

        overlay.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Escape)
            {
                Close(restoreFocus: true);
                args.Handled = true;
            }
        };

        var closeBtn = new Button
        {
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new SymbolIcon { Symbol = Symbol.Cancel },
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12),
        };

        AutomationProperties.SetName(closeBtn, RS_.GetString("ImageContentViewer_CloseZoomViewer"));
        closeBtn.Click += (_, _) => Close(restoreFocus: true);

        var viewer = new ImageViewer();
        viewer.Initialize(sourceKey);
        viewer.CancelRequested += (_, _) => Close(restoreFocus: true);
        overlay.Children.Add(viewer);
        overlay.Children.Add(closeBtn);

        Action<bool> closeOverlay = Close;
        _closeZoomOverlay = closeOverlay;
        closeBtn.Loaded += (_, _) => DispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () =>
            {
                if (ReferenceEquals(_closeZoomOverlay, closeOverlay) && !viewer.Focus(FocusState.Programmatic))
                {
                    closeBtn.Focus(FocusState.Programmatic);
                }
            });

        if (dockPage is not null)
        {
            if (!dockPage.TryShowPageOverlay(overlay, viewer, closeOverlay))
            {
                _closeZoomOverlay = null;
            }
        }
        else if (popup is not null)
        {
            void SizeOverlay(XamlRoot sender, XamlRootChangedEventArgs args)
            {
                overlay.Width = sender.Size.Width;
                overlay.Height = sender.Size.Height;
            }

            overlay.Width = root.Size.Width;
            overlay.Height = root.Size.Height;
            popup.Child = overlay;
            root.Changed += SizeOverlay;
            popup.Closed += (_, _) =>
            {
                if (ReferenceEquals(_closeZoomOverlay, closeOverlay))
                {
                    _closeZoomOverlay = null;
                }

                root.Changed -= SizeOverlay;
                popup.Child = null;
            };
            popup.IsOpen = true;
        }

        void Close(bool restoreFocus)
        {
            if (_closeZoomOverlay != Close)
            {
                return;
            }

            _closeZoomOverlay = null;
            if (dockPage is not null)
            {
                dockPage.HidePageOverlay(overlay);
            }
            else if (popup is not null)
            {
                popup.IsOpen = false;
            }

            if (restoreFocus && IsLoaded)
            {
                FocusKeyboardTarget(FocusState.Programmatic);
            }
        }
    }

    private void ZoomButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch)
        {
            _zoomButtonHovered = true;
            UpdateZoomButtonWidth(animate: true);
        }
    }

    private void ZoomButton_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch)
        {
            _zoomButtonHovered = false;
            UpdateZoomButtonWidth(animate: true);
        }
    }

    private void ZoomButton_FocusChanged(object sender, RoutedEventArgs e)
    {
        UpdateZoomButtonReveal();
        UpdateZoomButtonWidth(animate: true);
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        SetPreviewHovered(true);
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        SetPreviewHovered(false);
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        SetPreviewHovered(false);
    }

    private void SetPreviewHovered(bool hovered)
    {
        _previewHovered = hovered;
        UpdateZoomButtonReveal();
    }

    // On mid-sized previews the button stays hidden until the preview is hovered or the button has focus.
    private void UpdateZoomButtonReveal()
    {
        var button = OpenZoomOverlayButton;
        var revealed = !_zoomButtonOnDemand || _previewHovered || button.FocusState != FocusState.Unfocused;
        button.Opacity = revealed ? 1 : 0;
    }

    private void ZoomButtonLabelSlot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var size = e.NewSize;
        ZoomButtonLabelClip.Rect = new Rect(0, 0, size.Width, size.Height);
        CenterZoomButtonLabel();
    }

    private void ZoomButtonLabel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        CenterZoomButtonLabel();
        LayoutOverlayButton();
    }

    private void CenterZoomButtonLabel()
    {
        Canvas.SetTop(ZoomButtonLabel, Math.Max(0, (ZoomButtonLabelSlot.ActualHeight - ZoomButtonLabel.ActualHeight) / 2));
    }

    private void Preview_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutOverlayButton();

    private ScrollViewer? FindDetailsViewport()
    {
        var isInDetailsPane = false;
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is DetailsPane)
            {
                isInDetailsPane = true;
            }
            else if (isInDetailsPane && parent is ScrollViewer viewport)
            {
                return viewport;
            }
        }

        return null;
    }

    private Microsoft.UI.Xaml.Controls.Page? FindParentPage()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            current = VisualTreeHelper.GetParent(current);
            if (current is Microsoft.UI.Xaml.Controls.Page page)
            {
                return page;
            }
        }

        return null;
    }

    private static double GetDetailsPreviewHeight(ScrollViewer viewport)
    {
        // The Dock viewport grows with its contents. Use its height limit to size those contents.
        return double.IsFinite(viewport.MaxHeight)
            ? Math.Max(0, viewport.MaxHeight - viewport.BorderThickness.Top - viewport.BorderThickness.Bottom)
            : viewport.ViewportHeight;
    }

    private void UpdateBorderMaxHeight()
    {
        var height = _detailsViewport is { } viewport
            ? GetDetailsPreviewHeight(viewport)
            : _parentPage?.ActualHeight ?? XamlRoot?.Size.Height ?? 0;
        var padding = _detailsViewport is null ? MaxHeightSafetyPadding : 0;
        var viewportLimit = height > 0 ? Math.Max(0, height - padding) : double.PositiveInfinity;
        var imageLimit = ViewModel?.MaxHeight ?? double.PositiveInfinity;
        ImageBorder.MaxHeight = Math.Min(viewportLimit, imageLimit);
    }

    private void LayoutOverlayButton()
    {
        if (!IsLoaded)
        {
            return;
        }

        const double preferredInset = 8;
        var width = FitViewbox.ActualWidth;
        var height = FitViewbox.ActualHeight;
        var buttonSize = OpenZoomOverlayButton.Height;
        var showButton = width >= buttonSize && height >= buttonSize;

        // The button would hide most of a preview smaller than twice its size.
        var minAlwaysVisibleSize = ZoomButtonMinPreviewSizeFactor * buttonSize;
        _zoomButtonOnDemand = showButton && (width < minAlwaysVisibleSize || height < minAlwaysVisibleSize);
        UpdateZoomButtonReveal();

        // Previews too small for the zoom button take keyboard focus themselves.
        var viewerIsTarget = !showButton && width > 0 && height > 0;
        var movedFocus = IsTabStop == viewerIsTarget
            ? FocusState.Unfocused
            : IsTabStop ? FocusState : OpenZoomOverlayButton.FocusState;
        IsTabStop = viewerIsTarget;

        ZoomButtonOverlay.Width = width;
        ZoomButtonOverlay.Height = height;
        OpenZoomOverlayButton.Visibility = showButton ? Visibility.Visible : Visibility.Collapsed;
        if (!showButton)
        {
            _zoomButtonHovered = false;
        }

        if (movedFocus != FocusState.Unfocused)
        {
            FocusKeyboardTarget(movedFocus);
        }

        var insetX = Math.Clamp((width - buttonSize) / 2, 0, preferredInset);
        var insetY = Math.Clamp((height - buttonSize) / 2, 0, preferredInset);
        OpenZoomOverlayButton.Margin = new Thickness(insetX, insetY, insetX, 0);

        var labelWidth = ZoomButtonLabel.ActualWidth;
        var expandedWidth = buttonSize + Canvas.GetLeft(ZoomButtonLabel) + labelWidth;
        var border = OpenZoomOverlayButton.BorderThickness;
        var labelFits = showButton && labelWidth > 0
            && expandedWidth + (2 * insetX) <= width
            && ZoomButtonLabel.ActualHeight <= buttonSize - border.Top - border.Bottom;
        _expandedZoomButtonWidth = labelFits ? expandedWidth : null;

        var toolTip = labelFits ? null : _zoomButtonToolTip;
        if (!ReferenceEquals(ToolTipService.GetToolTip(OpenZoomOverlayButton), toolTip))
        {
            ToolTipService.SetToolTip(OpenZoomOverlayButton, toolTip);
        }

        UpdateZoomButtonWidth(animate: false);
    }

    private void UpdateZoomButtonWidth(bool animate)
    {
        var button = OpenZoomOverlayButton;
        var expandedWidth = _zoomButtonHovered || button.FocusState == FocusState.Keyboard
            ? _expandedZoomButtonWidth
            : null;
        var width = expandedWidth ?? button.Height;
        if (width == _targetZoomButtonWidth)
        {
            return;
        }

        _targetZoomButtonWidth = width;
        var previousWidth = button.ActualWidth;
        _zoomButtonAnimation?.Stop();
        _zoomButtonAnimation = null;
        button.Width = width;

        if (!animate || previousWidth <= 0 || !(_uiSettings ??= new UISettings()).AnimationsEnabled)
        {
            return;
        }

        var motion = new DoubleAnimation
        {
            From = previousWidth,
            To = width,
            Duration = TimeSpan.FromMilliseconds(expandedWidth.HasValue ? 140 : 100),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(motion, button);
        Storyboard.SetTargetProperty(motion, nameof(Width));

        // The canvas keeps these width changes out of the preview's layout.
        var transition = new Storyboard { FillBehavior = FillBehavior.Stop };
        transition.Children.Add(motion);
        _zoomButtonAnimation = transition;
        transition.Begin();
    }

    private sealed partial class ImageContentViewerAutomationPeer(ImageContentViewer owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        public void Invoke() => owner.OpenZoomOverlay();

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke && owner.IsTabStop ? this : base.GetPatternCore(patternInterface);

        protected override string GetClassNameCore() => nameof(ImageContentViewer);

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            owner.IsTabStop ? AutomationControlType.Button : AutomationControlType.Custom;

        // Exposed only while the viewer stands in for the hidden zoom button.
        protected override bool IsControlElementCore() => owner.IsTabStop;

        protected override bool IsContentElementCore() => owner.IsTabStop;

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? AutomationProperties.GetName(owner.OpenZoomOverlayButton) : name;
        }
    }
}
