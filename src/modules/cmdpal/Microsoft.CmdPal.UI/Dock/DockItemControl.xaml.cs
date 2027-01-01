// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Microsoft.CmdPal.UI.Dock;

[ContentProperty(Name = nameof(Icon))]
public sealed partial class DockItemControl : Control
{
    private static readonly UISettings UserInterfaceSettings = new();

    public DockItemControl()
    {
        DefaultStyleKey = typeof(DockItemControl);
        RegisterPropertyChangedCallback(FlowDirectionProperty, OnFlowDirectionChanged);
    }

    public static readonly DependencyProperty AnimateChangesProperty =
        DependencyProperty.Register(nameof(AnimateChanges), typeof(bool), typeof(DockItemControl), new PropertyMetadata(true));

    public bool AnimateChanges
    {
        get => (bool)GetValue(AnimateChangesProperty);
        set => SetValue(AnimateChangesProperty, value);
    }

    public static readonly DependencyProperty ToolTipProperty =
        DependencyProperty.Register(nameof(ToolTip), typeof(string), typeof(DockItemControl), new PropertyMetadata(null, OnToolTipPropertyChanged));

    public string ToolTip
    {
        get => (string)GetValue(ToolTipProperty);
        set => SetValue(ToolTipProperty, value);
    }

    private static void OnToolTipPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.UpdateToolTip();
        }
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(DockItemControl), new PropertyMetadata(null, OnTextPropertyChanged));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(DockItemControl), new PropertyMetadata(null, OnTextPropertyChanged));

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public static readonly DependencyProperty ShowTitleProperty =
        DependencyProperty.Register(nameof(ShowTitle), typeof(bool), typeof(DockItemControl), new PropertyMetadata(true, OnTextPropertyChanged));

    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    public static readonly DependencyProperty ShowSubtitleProperty =
        DependencyProperty.Register(nameof(ShowSubtitle), typeof(bool), typeof(DockItemControl), new PropertyMetadata(true, OnTextPropertyChanged));

    public bool ShowSubtitle
    {
        get => (bool)GetValue(ShowSubtitleProperty);
        set => SetValue(ShowSubtitleProperty, value);
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(DockItemControl), new PropertyMetadata(null, OnIconPropertyChanged));

    public object Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public static readonly DependencyProperty InnerMarginProperty =
        DependencyProperty.Register(nameof(InnerMargin), typeof(Thickness), typeof(DockItemControl), new PropertyMetadata(new Thickness(0)));

    public Thickness InnerMargin
    {
        get => (Thickness)GetValue(InnerMarginProperty);
        set => SetValue(InnerMarginProperty, value);
    }

    public static readonly DependencyProperty TextVisibilityProperty =
        DependencyProperty.Register(nameof(TextVisibility), typeof(Visibility), typeof(DockItemControl), new PropertyMetadata(null, OnTextPropertyChanged));

    public Visibility TextVisibility
    {
        get => (Visibility)GetValue(TextVisibilityProperty);
        set => SetValue(TextVisibilityProperty, value);
    }

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(DockItemControl), new PropertyMetadata(false, OnIsCompactPropertyChanged));

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public static readonly DependencyProperty UseTabularDigitsProperty =
        DependencyProperty.Register(nameof(UseTabularDigits), typeof(bool), typeof(DockItemControl), new PropertyMetadata(false, OnUseTabularDigitsPropertyChanged));

    public bool UseTabularDigits
    {
        get => (bool)GetValue(UseTabularDigitsProperty);
        set => SetValue(UseTabularDigitsProperty, value);
    }

    private static void OnUseTabularDigitsPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.UpdateTabularDigitsState();
        }
    }

    public static readonly DependencyProperty UseTrailingLabelAlignmentProperty =
        DependencyProperty.Register(nameof(UseTrailingLabelAlignment), typeof(bool), typeof(DockItemControl), new PropertyMetadata(false, OnUseTrailingLabelAlignmentPropertyChanged));

    public bool UseTrailingLabelAlignment
    {
        get => (bool)GetValue(UseTrailingLabelAlignmentProperty);
        set => SetValue(UseTrailingLabelAlignmentProperty, value);
    }

    private static void OnUseTrailingLabelAlignmentPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.UpdateTextAlignmentState();
        }
    }

    private void OnFlowDirectionChanged(DependencyObject sender, DependencyProperty dp) => UpdateTextAlignmentState();

    private static void OnIsCompactPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.UpdateCompactState();
        }
    }

    private void UpdateCompactState()
    {
        VisualStateManager.GoToState(this, IsCompact ? "Compact" : "DefaultLayout", true);
        UpdateInnerMargin();
        UpdateTextVisibility();
    }

    private const string IconPresenterName = "IconPresenter";
    private const string BackPlateName = "PART_BackPlate";

    // Gap between neighbouring items, on the axis the dock stacks them.
    private const double HorizontalChromeSeparation = 2;
    private const double VerticalChromeSeparation = 1;

    // Mirrors the margin DockControl keeps on the dock's inner side (its Padding there
    // is on a UserControl, which never renders it).
    private const double DockEdgeGap = 2;

    private FrameworkElement? _iconPresenter;
    private FrameworkElement? _backPlate;
    private ISettingsService? _settingsService;

    // Width floor in a horizontal dock, height floor in a vertical one.
    private double _backPlateMinSize;
    private DockContentControl? _parentDock;
    private ScrollContainer? _parentScroller;
    private ToolTip? _toolTip;
    private IconBox? _observedIcon;
    private long _iconSourceKeyCallbackToken = -1;
    private long _iconSourceCallbackToken = -1;
    private long _dockSideCallbackToken = -1;
    private long _dockSizeCallbackToken = -1;

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.UpdateTextVisibility();
            control.UpdateAlignment();
        }
    }

    private static void OnIconPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockItemControl control)
        {
            control.StopWatchingIcon();
            if (control.IsLoaded)
            {
                control.WatchIcon();
            }

            control.UpdateIconVisibility();
            control.UpdateAlignment();
        }
    }

    private void WatchIcon()
    {
        if (Icon is not IconBox icon || ReferenceEquals(_observedIcon, icon))
        {
            return;
        }

        _observedIcon = icon;
        _iconSourceKeyCallbackToken = icon.RegisterPropertyChangedCallback(IconBox.SourceKeyProperty, OnIconSourceChanged);
        _iconSourceCallbackToken = icon.RegisterPropertyChangedCallback(IconBox.SourceProperty, OnIconSourceChanged);
    }

    private void StopWatchingIcon()
    {
        if (_observedIcon is null)
        {
            return;
        }

        _observedIcon.UnregisterPropertyChangedCallback(IconBox.SourceKeyProperty, _iconSourceKeyCallbackToken);
        _observedIcon.UnregisterPropertyChangedCallback(IconBox.SourceProperty, _iconSourceCallbackToken);
        _observedIcon = null;
        _iconSourceKeyCallbackToken = -1;
        _iconSourceCallbackToken = -1;
    }

    private void OnIconSourceChanged(DependencyObject sender, DependencyProperty dp)
    {
        UpdateIconVisibility();
        UpdateAlignment();
    }

    // Explicit row widths keep their slots when text is temporarily empty.
    internal bool HasTitle => ShowTitle && (!string.IsNullOrEmpty(Title) || LabelWidthConstraints?.TitleWidth is not null);

    internal bool HasSubtitle => ShowSubtitle && !IsCompact && (!string.IsNullOrEmpty(Subtitle) || LabelWidthConstraints?.SubtitleWidth is not null);

    internal bool HasText => HasTitle || HasSubtitle;

    internal bool IsIconOnly => ShouldShowIcon() && (TextVisibility == Visibility.Collapsed || !HasText);

    private void UpdateTextVisibility()
    {
        UpdateTextVisibilityState();
        UpdateSubtitleVisibilityState();
        UpdateContentSpacingState();
        UpdateChromeSize();
        UpdateLabelWidth();
    }

    private void UpdateTextVisibilityState()
    {
        // When TextVisibility is Collapsed, always hide text and collapse the
        // grid column/spacing so the icon-only layout doesn't waste space.
        if (TextVisibility == Visibility.Collapsed)
        {
            VisualStateManager.GoToState(this, "TextHidden", true);
            return;
        }

        // Determine which visual state to use based on title/subtitle presence
        var stateName = (HasTitle, HasSubtitle) switch
        {
            (true, true) => "TextVisible",
            (true, false) => "TitleOnly",
            (false, true) => "SubtitleOnly",
            (false, false) => "TextHidden",
        };

        VisualStateManager.GoToState(this, stateName, true);
    }

    private void UpdateSubtitleVisibilityState()
    {
        VisualStateManager.GoToState(this, HasSubtitle ? "SubtitleVisible" : "SubtitleHidden", true);
    }

    private void UpdateIconVisibility()
    {
        var shouldShowIcon = ShouldShowIcon();
        if (_iconPresenter is not null)
        {
            _iconPresenter.Visibility = shouldShowIcon ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateIconVisibilityState();
        UpdateContentSpacingState();
        UpdateChromeSize();
    }

    // Squares icon-only items against the height a horizontal dock hands us; a vertical
    // dock stretches items to its width instead, so there the chrome just needs a floor.
    private void UpdateChromeSize()
    {
        if (_backPlate is null)
        {
            return;
        }

        var vertical = _parentDock?.DockSide is DockSide.Left or DockSide.Right;

        // Before the first layout pass there's no height to square against yet.
        var square = !vertical && IsIconOnly && _backPlate.ActualHeight > 0;
        var minWidth = square ? _backPlate.ActualHeight : _backPlateMinSize;
        var minHeight = vertical ? _backPlateMinSize : 0;

        if (Math.Abs(_backPlate.MinWidth - minWidth) > 0.5)
        {
            _backPlate.MinWidth = minWidth;
        }

        if (Math.Abs(_backPlate.MinHeight - minHeight) > 0.5)
        {
            _backPlate.MinHeight = minHeight;
        }
    }

    private void BackPlate_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateChromeSize();
        _parentScroller?.OnPinLayoutChanged();
    }

    private void UpdateIconVisibilityState()
    {
        VisualStateManager.GoToState(this, ShouldShowIcon() ? "IconVisible" : "IconHidden", true);
    }

    private void UpdateContentSpacingState()
    {
        var showSpacing = TextVisibility != Visibility.Collapsed && HasText && ShouldShowIcon();
        VisualStateManager.GoToState(this, showSpacing ? "ContentSpacingVisible" : "ContentSpacingHidden", true);
    }

    private void UpdateAlignment()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        UpdateTextAlignmentState();
    }

    private bool ShouldShowIcon()
    {
        if (Icon is IconBox icoBox)
        {
            if (icoBox.SourceKey is IconInfoViewModel icon)
            {
                return icon.HasIcon(ActualTheme == ElementTheme.Light);
            }

            return icoBox.Source is not null;
        }

        return Icon is not null;
    }

    private void UpdateTextAlignmentState()
    {
        if (UseTrailingLabelAlignment)
        {
            var trailingState = FlowDirection == FlowDirection.RightToLeft ? "TextLeftAligned" : "TextRightAligned";
            VisualStateManager.GoToState(this, trailingState, true);
            return;
        }

        var verticalDock = _parentDock?.DockSide is DockSide.Left or DockSide.Right;
        var shouldCenterText = verticalDock && !ShouldShowIcon();
        VisualStateManager.GoToState(this, shouldCenterText ? "TextCentered" : "TextLeftAligned", true);
    }

    private void UpdateTabularDigitsState()
    {
        VisualStateManager.GoToState(this, UseTabularDigits ? "TabularDigits" : "DefaultNumeralAlignment", true);
    }

    private void UpdateAllVisibility()
    {
        UpdateTextVisibility();
        UpdateIconVisibility();
        UpdateToolTip();
        UpdateAlignment();
        UpdateTabularDigitsState();
        UpdateCompactState();
    }

    private void UpdateToolTip()
    {
        var text = ToolTip;
        if (string.IsNullOrEmpty(text))
        {
            ToolTipService.SetToolTip(this, null);
            _toolTip = null;
            return;
        }

        // Wait until the control is connected to a XamlRoot before creating
        // the tooltip popup; dock items are materialized very early in startup.
        if (XamlRoot is null)
        {
            return;
        }

        _toolTip ??= new ToolTip();
        _toolTip.Content = text;
        _toolTip.XamlRoot = XamlRoot;
        ToolTipService.SetToolTip(this, _toolTip);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        IsEnabledChanged -= OnIsEnabledChanged;
        ActualThemeChanged -= DockItemControl_ActualThemeChanged;

        PointerEntered -= Control_PointerEntered;
        PointerExited -= Control_PointerExited;
        Loaded -= DockItemControl_Loaded;
        Unloaded -= DockItemControl_Unloaded;

        ActualThemeChanged += DockItemControl_ActualThemeChanged;
        PointerEntered += Control_PointerEntered;
        PointerExited += Control_PointerExited;
        Loaded += DockItemControl_Loaded;
        Unloaded += DockItemControl_Unloaded;

        IsEnabledChanged += OnIsEnabledChanged;

        if (_backPlate is not null)
        {
            _backPlate.SizeChanged -= BackPlate_SizeChanged;
        }

        // Get template children for visibility updates
        _iconPresenter = GetTemplateChild(IconPresenterName) as FrameworkElement;
        _backPlate = GetTemplateChild(BackPlateName) as FrameworkElement;

        if (_backPlate is not null)
        {
            // Remember the template's floor so non-square items can be put back.
            _backPlateMinSize = _backPlate.MinWidth;
            _backPlate.SizeChanged += BackPlate_SizeChanged;
        }

        InitializeLabelWidth();

        // Set initial visibility
        UpdateAllVisibility();
    }

    private void DockItemControl_Loaded(object sender, RoutedEventArgs e)
    {
        WatchIcon();

        // Walk the visual tree to find our metric-owning DockContentControl and watch its layout.
        // This lets us extend the hit-test area toward the screen edge.
        DependencyObject? parent = VisualTreeHelper.GetParent(this);
        while (parent is not null and not DockContentControl)
        {
            if (parent is ScrollContainer scroller)
            {
                _parentScroller = scroller;
                scroller.OnPinLayoutChanged();
            }

            parent = VisualTreeHelper.GetParent(parent);
        }

        if (parent is DockContentControl dock)
        {
            _parentDock = dock;
            UpdateInnerMargin();
            UpdateCompactFromParent(dock);
            _dockSideCallbackToken = dock.RegisterPropertyChangedCallback(
                DockContentControl.DockSideProperty,
                OnParentDockSideChanged);
            _dockSizeCallbackToken = dock.RegisterPropertyChangedCallback(
                DockContentControl.DockSizeProperty,
                OnParentDockSizeChanged);
        }

        UpdateAllVisibility();
        InvalidateLabelFont();
    }

    private void DockItemControl_ActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateIconVisibility();
        UpdateAlignment();
    }

    private void DockItemControl_Unloaded(object sender, RoutedEventArgs e)
    {
        StopWatchingIcon();
        _parentScroller?.OnPinLayoutChanged();
        _parentScroller = null;

        if (_parentDock is not null)
        {
            if (_dockSideCallbackToken >= 0)
            {
                _parentDock.UnregisterPropertyChangedCallback(
                    DockContentControl.DockSideProperty,
                    _dockSideCallbackToken);
                _dockSideCallbackToken = -1;
            }

            if (_dockSizeCallbackToken >= 0)
            {
                _parentDock.UnregisterPropertyChangedCallback(
                    DockContentControl.DockSizeProperty,
                    _dockSizeCallbackToken);
                _dockSizeCallbackToken = -1;
            }

            _parentDock = null;
        }

        ToolTipService.SetToolTip(this, null);
        _toolTip = null;
        StopWatchingLabelFont();
    }

    private void OnParentDockSideChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (sender is DockContentControl)
        {
            UpdateInnerMargin();
            UpdateAlignment();
            UpdateChromeSize();
            UpdateLabelWidth();
        }
    }

    private void OnParentDockSizeChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (sender is DockContentControl dock)
        {
            UpdateCompactFromParent(dock);
        }
    }

    private void UpdateCompactFromParent(DockContentControl dock)
    {
        IsCompact = dock.DockSize == DockSize.Compact;
    }

    // Insets the chrome from the item's bounds, which stay hit-testable so the button
    // still reaches the screen edge (Fitts's law) without looking flush against it.
    private void UpdateInnerMargin()
    {
        var side = _parentDock?.DockSide ?? DockSide.Top;
        var vertical = side is DockSide.Left or DockSide.Right;

        // Compact trades the gap for height.
        var edgeGap = IsCompact ? 0 : DockEdgeGap;

        InnerMargin = vertical
            ? new Thickness(
                side == DockSide.Left ? edgeGap : 0,
                VerticalChromeSeparation,
                side == DockSide.Right ? edgeGap : 0,
                VerticalChromeSeparation)
            : new Thickness(
                HorizontalChromeSeparation,
                side == DockSide.Top ? edgeGap : 0,
                HorizontalChromeSeparation,
                side == DockSide.Bottom ? edgeGap : 0);
    }

    private void UpdateInteractionState(string state)
    {
        var animate = AnimateChanges && MotionPreferences.AreAnimationsEnabled(
            (_settingsService ??= App.Current.Services.GetRequiredService<ISettingsService>()).Settings.DisableAnimations,
            UserInterfaceSettings.AnimationsEnabled);
        if (_backPlate is Grid grid && (grid.BackgroundTransition is not null) != animate)
        {
            grid.BackgroundTransition = animate ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(100) } : null;
        }

        // Disabling generated transitions alone still runs the pressed state's storyboard.
        VisualStateManager.GoToState(this, !animate && state == "Pressed" ? "PressedStatic" : state, animate);
    }

    private void Control_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        UpdateInteractionState("PointerOver");
    }

    private void Control_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        UpdateInteractionState("Normal");
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        if (IsEnabled)
        {
            base.OnPointerPressed(e);
            UpdateInteractionState("Pressed");
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);

        // Still over us on release; PointerExited takes it to Normal from there.
        if (IsEnabled)
        {
            UpdateInteractionState("PointerOver");
        }
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        UpdateInteractionState(IsEnabled ? "Normal" : "Disabled");
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateInteractionState(IsEnabled ? "Normal" : "Disabled");
    }
}
