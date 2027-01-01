// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using ManagedCommon;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Controls;

/// <summary>
/// The visible "card" of the Command Palette — a control that renders the rounded
/// corners, border, shadow and system backdrop. The HWND that hosts it is borderless
/// and transparent, so all the chrome lives here instead of in window non-client area.
/// </summary>
public sealed partial class CmdPalMainControl : UserControl, IDisposable
{
    private readonly TintedControllerBackdrop _backdrop = new();
    private Color _cardFallbackBackground;
    private SolidColorBrush? _cardBackgroundBrush;
    private CompactResize? _resize;
    private long _lastResizeFrame;
    private int _framesBeforeClip;
    private bool _measuringCard;
    private bool _cardLayoutInitialized;
    private bool _cardLayoutStretch;
    private double _cardLayoutMaxHeight;

    public static readonly DependencyProperty MainContentProperty =
        DependencyProperty.Register(
            nameof(MainContent),
            typeof(object),
            typeof(CmdPalMainControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty BackgroundLayerProperty =
        DependencyProperty.Register(
            nameof(BackgroundLayer),
            typeof(object),
            typeof(CmdPalMainControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ShadowPaddingProperty =
        DependencyProperty.Register(
            nameof(ShadowPadding),
            typeof(Thickness),
            typeof(CmdPalMainControl),
            new PropertyMetadata(new Thickness(16)));

    public static readonly DependencyProperty CardCornerRadiusProperty =
        DependencyProperty.Register(
            nameof(CardCornerRadius),
            typeof(CornerRadius),
            typeof(CmdPalMainControl),
            new PropertyMetadata(new CornerRadius(8)));

    public static readonly DependencyProperty CardBorderBrushProperty =
        DependencyProperty.Register(
            nameof(CardBorderBrush),
            typeof(Brush),
            typeof(CmdPalMainControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CardBorderThicknessProperty =
        DependencyProperty.Register(
            nameof(CardBorderThickness),
            typeof(Thickness),
            typeof(CmdPalMainControl),
            new PropertyMetadata(new Thickness(1)));

    /// <summary>
    /// Gets or sets the main UI content hosted inside the card (e.g. the ShellPage).
    /// </summary>
    public object? MainContent
    {
        get => GetValue(MainContentProperty);
        set => SetValue(MainContentProperty, value);
    }

    /// <summary>
    /// Gets or sets a background layer rendered between the backdrop and the main content
    /// (e.g. the BlurImageControl). Hit-testing is disabled on this layer.
    /// </summary>
    public object? BackgroundLayer
    {
        get => GetValue(BackgroundLayerProperty);
        set => SetValue(BackgroundLayerProperty, value);
    }

    /// <summary>
    /// Gets or sets the amount of transparent padding around the card. The drop shadow
    /// is rendered into this padded area.
    /// </summary>
    public Thickness ShadowPadding
    {
        get => (Thickness)GetValue(ShadowPaddingProperty);
        set => SetValue(ShadowPaddingProperty, value);
    }

    /// <summary>
    /// Gets or sets the corner radius of the card. Applied to both the clipping border
    /// and the backdrop element.
    /// </summary>
    public CornerRadius CardCornerRadius
    {
        get => (CornerRadius)GetValue(CardCornerRadiusProperty);
        set => SetValue(CardCornerRadiusProperty, value);
    }

    public Brush? CardBorderBrush
    {
        get => (Brush?)GetValue(CardBorderBrushProperty);
        set => SetValue(CardBorderBrushProperty, value);
    }

    public Thickness CardBorderThickness
    {
        get => (Thickness)GetValue(CardBorderThicknessProperty);
        set => SetValue(CardBorderThicknessProperty, value);
    }

    /// <summary>
    /// Gets the visible card surface. Drag regions should be computed against this element
    /// so they line up with what the user sees, not the (larger, transparent) HWND.
    /// </summary>
    public FrameworkElement CardElement => CardSurface;

    internal event Action? CardBoundsChanged;

    /// <summary>
    /// Gets the panel inside the card that hosts the backdrop, background layer, and main
    /// content. Overlay UI (e.g. the dev ribbon) can be added to this panel so it draws
    /// inside the rounded card.
    /// </summary>
    public Panel CardContentPanel => CardContent;

    public CmdPalMainControl()
    {
        this.InitializeComponent();
        CardSurface.SizeChanged += CardSurface_SizeChanged;
        _backdrop.BackdropAttachmentChanged += OnBackdropAttachmentChanged;
        BackdropElement.SizeChanged += (_, _) => UpdateBackdropMask();
        RegisterPropertyChangedCallback(CardCornerRadiusProperty, (_, _) => UpdateBackdropMask());
    }

    private TintedControllerBackdrop.BackdropMask? GetBackdropMask() =>
        TintedControllerBackdrop.BackdropMask.Rounded(BackdropElement, CardCornerRadius.TopLeft);

    private void UpdateBackdropMask()
    {
        // A temporary target height would stretch the corners of the visible card.
        if (!_measuringCard)
        {
            _backdrop.UpdateMask(GetBackdropMask());
        }
    }

    private void CardSurface_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        // SetWindowRgn takes effect before the corresponding XAML frame. A temporary
        // measurement or a shrinking region would cut off the card still on screen.
        if (!_measuringCard && _framesBeforeClip == 0 && _resize is not { IsCollapsing: true })
        {
            CardBoundsChanged?.Invoke();
        }
    }

    /// <summary>
    /// Applies the compact card's target layout. A settled content page can change
    /// the target height without changing the work area or the expanded state.
    /// </summary>
    public void SetCardLayout(bool stretch, double maxHeightDip, bool allowAnimations, bool remeasure = false)
    {
        var layoutChanged = !_cardLayoutInitialized ||
            stretch != _cardLayoutStretch ||
            !AreEquivalentLengths(maxHeightDip, _cardLayoutMaxHeight);

        _cardLayoutInitialized = true;
        _cardLayoutStretch = stretch;
        _cardLayoutMaxHeight = maxHeightDip;

        if (!layoutChanged && !remeasure)
        {
            return;
        }

        var currentHeight = CardSurface.ActualHeight;
        var previousResize = _resize;
        StopCardResize();

        CardSurface.VerticalAlignment = stretch ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        CardSurface.MaxHeight = maxHeightDip;
        CardSurface.Height = double.NaN;
        _measuringCard = true;
        try
        {
            CardSurface.UpdateLayout();
        }
        finally
        {
            _measuringCard = false;
        }

        var targetHeight = CardSurface.ActualHeight;
        if (!allowAnimations ||
            stretch ||
            currentHeight <= 0 ||
            targetHeight <= 0 ||
            Math.Abs(targetHeight - currentHeight) < 0.5 ||
            !IsPaletteResizeMotionEnabled())
        {
            UpdateBackdropMask();
            if (remeasure && targetHeight > 0 && currentHeight > targetHeight + 0.5 && CardSurface.IsLoaded)
            {
                // The smaller XAML card is ready immediately. Let two render passes
                // reach the compositor before clipping the old command bar away.
                _framesBeforeClip = 3;
                CompositionTarget.Rendering += ResizeCardOnRendering;
            }
            else
            {
                CardBoundsChanged?.Invoke();
            }

            return;
        }

        if (targetHeight > currentHeight)
        {
            // Keep results and the command bar at their final positions. The card
            // reveals the laid-out page without squeezing it into each interim height.
            MainContentPresenter.MinHeight = MainContentPresenter.ActualHeight;
        }

        if (previousResize?.HasTarget(targetHeight) == true)
        {
            _resize = previousResize;
        }
        else
        {
            _resize = new CompactResize(currentHeight, targetHeight, GetPaletteResizeDuration());
            _lastResizeFrame = Stopwatch.GetTimestamp();
        }

        CardSurface.Height = currentHeight;
        CompositionTarget.Rendering += ResizeCardOnRendering;
    }

    /// <summary>
    /// Returns the current height of the visible card (in DIPs). When the card is in its
    /// compact layout this is the height of just the search box, which callers use to center
    /// the collapsed card on screen.
    /// </summary>
    public double GetCardHeight()
    {
        CardSurface.UpdateLayout();
        return CardSurface.ActualHeight;
    }

    internal void StopCardResize()
    {
        if (_resize is null && _framesBeforeClip == 0)
        {
            return;
        }

        CompositionTarget.Rendering -= ResizeCardOnRendering;
        _framesBeforeClip = 0;
        _resize = null;
        MainContentPresenter.ClearValue(MinHeightProperty);
        CardSurface.Height = double.NaN;
    }

    /// <summary>
    /// Releases the active controller on the XAML thread while keeping the projected
    /// backdrop target rooted until WinUI disconnects it during shutdown.
    /// </summary>
    public void ClearBackdrop()
    {
        Dispose();
    }

    public void Dispose()
    {
        StopCardResize();
        _backdrop.Dispose();
    }

    /// <summary>
    /// Applies a backdrop configuration to the embedded <see cref="SystemBackdropElement"/>.
    /// </summary>
    /// <param name="backdrop">Tint / opacity / fallback parameters from the theme service.</param>
    /// <param name="kind">The controller kind selected by the user's backdrop style.</param>
    /// <param name="isImageMode">When true, the background image control draws the tint, so no tint is applied to the backdrop itself.</param>
    /// <param name="hasColorization">When true, custom tint properties are applied to Mica backdrops.</param>
    public void ApplyBackdrop(BackdropParameters backdrop, BackdropControllerKind kind, bool isImageMode, bool hasColorization)
    {
        try
        {
            // The border fill sits underneath SystemBackdropElement and remains a ready
            // fallback if a controller or composition brush cannot attach.
            _cardFallbackBackground = ThemeMaterialResolver.GetBackdropFallbackColor(backdrop, kind);
            SetCardBackground(_cardFallbackBackground);

            BackdropElement.Visibility = Visibility.Visible;
            if (BackdropElement.SystemBackdrop is null)
            {
                BackdropElement.SystemBackdrop = _backdrop;
            }

            // Update the controller behind the one long-lived SystemBackdrop. Replacing the
            // SystemBackdrop property would create short-lived, thread-affine target
            // projections that C#/WinRT can otherwise release from its finalizer thread.
            _backdrop.Update(backdrop, kind, isImageMode, hasColorization, GetBackdropMask());
            UpdateCardBackground(_backdrop.IsBackdropAttached);
        }
        catch (Exception ex)
        {
            SetCardBackground(backdrop.FallbackColor);
            Logger.LogError("Failed to apply backdrop to CmdPalMainControl", ex);
        }
    }

    /// <summary>
    /// Paints the embedded preview over its own wallpaper without attaching a desktop backdrop.
    /// </summary>
    internal void ApplyPreviewBackdrop(BackdropParameters backdrop)
    {
        BackdropElement.Visibility = Visibility.Collapsed;
        CardSurface.Background = ThemeMaterialResolver.CreateSurfaceBrush(backdrop, isEmbeddedPreview: true);
    }

    private void SetCardBackground(Color color)
    {
        _cardBackgroundBrush ??= new SolidColorBrush();
        _cardBackgroundBrush.Color = color;
        CardSurface.Background = _cardBackgroundBrush;
    }

    private static bool AreEquivalentLengths(double left, double right)
    {
        if (double.IsInfinity(left) && double.IsInfinity(right))
        {
            return true;
        }

        return Math.Abs(left - right) < 0.5;
    }

    private static bool IsPaletteResizeMotionEnabled()
    {
        return Application.Current.Resources["CmdPal.Motion.MainShell.Resize.Enabled"] is true;
    }

    private static TimeSpan GetPaletteResizeDuration()
    {
        return Application.Current.Resources["CmdPal.Motion.MainShell.Resize.Duration"] is Duration { HasTimeSpan: true } duration
            ? duration.TimeSpan
            : TimeSpan.FromMilliseconds(140);
    }

    private void ResizeCardOnRendering(object? sender, object args)
    {
        if (_framesBeforeClip > 0)
        {
            if (--_framesBeforeClip == 0)
            {
                CompositionTarget.Rendering -= ResizeCardOnRendering;
                CardBoundsChanged?.Invoke();
            }

            return;
        }

        if (_resize is not { } resize)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var height = resize.Advance(Stopwatch.GetElapsedTime(_lastResizeFrame, now));
        _lastResizeFrame = now;
        if (!resize.IsComplete)
        {
            CardSurface.Height = height;
            return;
        }

        StopCardResize();
        CardSurface.UpdateLayout();
        CardBoundsChanged?.Invoke();
    }

    private void OnBackdropAttachmentChanged(bool isBackdropAttached)
    {
        UpdateCardBackground(isBackdropAttached);
    }

    private void UpdateCardBackground(bool isBackdropAttached)
    {
        SetCardBackground(isBackdropAttached ? Colors.Transparent : _cardFallbackBackground);
    }
}
