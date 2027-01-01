// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Dock;

/// <summary>
/// A control that arranges Start, Center, and End sections in a dock layout
/// with built-in ScrollContainers. When <see cref="IsCenterVisible"/> is false,
/// the center is collapsed, the start section stretches, and the end section
/// auto-sizes. Supports horizontal/vertical orientation and edit mode styling.
/// </summary>
public sealed partial class DockContentControl : UserControl
{
    public static readonly DependencyProperty OrientationProperty =
        DependencyProperty.Register(nameof(Orientation), typeof(Orientation), typeof(DockContentControl), new PropertyMetadata(Orientation.Horizontal, OnLongAxisLayoutPropertyChanged));

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public static readonly DependencyProperty DockSideProperty =
        DependencyProperty.Register(nameof(DockSide), typeof(DockSide), typeof(DockContentControl), new PropertyMetadata(DockSide.Top, OnStripChanged));

    public DockSide DockSide
    {
        get => (DockSide)GetValue(DockSideProperty);
        set => SetValue(DockSideProperty, value);
    }

    public static readonly DependencyProperty DockSizeProperty =
        DependencyProperty.Register(nameof(DockSize), typeof(DockSize), typeof(DockContentControl), new PropertyMetadata(DockSize.Default));

    public DockSize DockSize
    {
        get => (DockSize)GetValue(DockSizeProperty);
        set => SetValue(DockSizeProperty, value);
    }

    public static readonly DependencyProperty EdgeStripThicknessProperty =
        DependencyProperty.Register(nameof(EdgeStripThickness), typeof(double), typeof(DockContentControl), new PropertyMetadata(0d, OnStripChanged));

    public double EdgeStripThickness
    {
        get => (double)GetValue(EdgeStripThicknessProperty);
        set => SetValue(EdgeStripThicknessProperty, value);
    }

    public bool IsPreview
    {
        get => StartDecoration.IsPreview;
        set => StartDecoration.IsPreview = CenterDecoration.IsPreview = EndDecoration.IsPreview = EdgeStrip.IsPreview = value;
    }

    public static readonly DependencyProperty IsCenterVisibleProperty =
        DependencyProperty.Register(nameof(IsCenterVisible), typeof(bool), typeof(DockContentControl), new PropertyMetadata(true, OnLongAxisLayoutPropertyChanged));

    public bool IsCenterVisible
    {
        get => (bool)GetValue(IsCenterVisibleProperty);
        set => SetValue(IsCenterVisibleProperty, value);
    }

    public static readonly DependencyProperty IsEditModeProperty =
        DependencyProperty.Register(nameof(IsEditMode), typeof(bool), typeof(DockContentControl), new PropertyMetadata(false));

    public bool IsEditMode
    {
        get => (bool)GetValue(IsEditModeProperty);
        set => SetValue(IsEditModeProperty, value);
    }

    public static readonly DependencyProperty IsLongAxisCompressedProperty =
        DependencyProperty.Register(nameof(IsLongAxisCompressed), typeof(bool), typeof(DockContentControl), new PropertyMetadata(false, OnLongAxisLayoutPropertyChanged));

    public bool IsLongAxisCompressed
    {
        get => (bool)GetValue(IsLongAxisCompressedProperty);
        set => SetValue(IsLongAxisCompressedProperty, value);
    }

    public static readonly DependencyProperty StartSourceProperty =
        DependencyProperty.Register(nameof(StartSource), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object StartSource
    {
        get => GetValue(StartSourceProperty);
        set => SetValue(StartSourceProperty, value);
    }

    public static readonly DependencyProperty StartActionButtonProperty =
        DependencyProperty.Register(nameof(StartActionButton), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object StartActionButton
    {
        get => GetValue(StartActionButtonProperty);
        set => SetValue(StartActionButtonProperty, value);
    }

    public static readonly DependencyProperty CenterSourceProperty =
        DependencyProperty.Register(nameof(CenterSource), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object CenterSource
    {
        get => GetValue(CenterSourceProperty);
        set => SetValue(CenterSourceProperty, value);
    }

    public static readonly DependencyProperty CenterActionButtonProperty =
        DependencyProperty.Register(nameof(CenterActionButton), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object CenterActionButton
    {
        get => GetValue(CenterActionButtonProperty);
        set => SetValue(CenterActionButtonProperty, value);
    }

    public static readonly DependencyProperty EndSourceProperty =
        DependencyProperty.Register(nameof(EndSource), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object EndSource
    {
        get => GetValue(EndSourceProperty);
        set => SetValue(EndSourceProperty, value);
    }

    public static readonly DependencyProperty EndActionButtonProperty =
        DependencyProperty.Register(nameof(EndActionButton), typeof(object), typeof(DockContentControl), new PropertyMetadata(null));

    public object EndActionButton
    {
        get => GetValue(EndActionButtonProperty);
        set => SetValue(EndActionButtonProperty, value);
    }

    internal event Action<Button, DockItemViewModel, CommandItemViewModel>? OverflowInvoked;

    internal event Action<Button, DockItemViewModel, CommandContextItemViewModel?>? OverflowContextRequested;

    internal event Action? OverflowEscapeRequested;

    internal bool HasOpenOverflow => StartScroller.HasOpenOverflow || CenterScroller.HasOpenOverflow || EndScroller.HasOpenOverflow;

    internal void CloseOverflow()
    {
        StartScroller.CloseOverflow();
        CenterScroller.CloseOverflow();
        EndScroller.CloseOverflow();
    }

    internal void InvokeOverflow(Button anchor, DockItemViewModel item, CommandItemViewModel command) =>
        OverflowInvoked?.Invoke(anchor, item, command);

    internal void RequestOverflowContext(Button anchor, DockItemViewModel item, CommandContextItemViewModel? submenu) =>
        OverflowContextRequested?.Invoke(anchor, item, submenu);

    internal void RequestOverflowEscape() => OverflowEscapeRequested?.Invoke();

    public DockContentControl()
    {
        InitializeComponent();
        StartScroller.Dock = CenterScroller.Dock = EndScroller.Dock = this;
        Loaded += DockContentControl_Loaded;
        SizeChanged += (_, _) => UpdateBandConstraints();
    }

    internal void ApplyForeground(ThemeSurfaceDefinition? surface, ThemeDockAppearanceDefinition? appearance, ThemeBrushResolver brushes)
    {
        // The live dock and preview share these hosts. Keep island overrides dormant in full-width mode.
        var islands = surface is not null && appearance is { Enabled: true, Layout: not ThemeDockLayoutPreset.FullWidth } ? appearance : null;
        Apply(ContentGrid, surface);
        Apply(StartIsland, islands?.StartIsland);
        Apply(CenterIsland, islands?.CenterIsland);
        Apply(EndIsland, islands?.EndIsland);

        void Apply(FrameworkElement scope, ThemeSurfaceDefinition? source) =>
            PaletteText.ApplyPanel(scope, ThemeMaterialResolver.ResolveForeground(source, brushes), ThemePaletteRegion.Results);
    }

    private static void OnLongAxisLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DockContentControl control && control.IsLoaded)
        {
            _ = control.DispatcherQueue.TryEnqueue(control.UpdateLongAxisLayoutState);
        }
    }

    private void DockContentControl_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateLongAxisLayoutState();
        UpdateEdgeStrip();
    }

    private static void OnStripChanged(DependencyObject d, DependencyPropertyChangedEventArgs args)
    {
        if (d is DockContentControl { IsLoaded: true } control)
        {
            control.UpdateEdgeStrip();
        }
    }

    private void UpdateEdgeStrip()
    {
        CloseOverflow();
        var thickness = EdgeStripThickness;
        var horizontal = DockGeometry.IsHorizontal(DockSide);
        EdgeStrip.Visibility = thickness > 0 ? Visibility.Visible : Visibility.Collapsed;
        EdgeStrip.Height = horizontal ? thickness : double.NaN;
        EdgeStrip.Width = horizontal ? double.NaN : thickness;
        EdgeStrip.HorizontalAlignment = DockSide switch
        {
            DockSide.Left => HorizontalAlignment.Left,
            DockSide.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Stretch,
        };
        EdgeStrip.VerticalAlignment = DockSide switch
        {
            DockSide.Top => VerticalAlignment.Top,
            DockSide.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Stretch,
        };

        // Keep the content and hit targets at the display edge. Only the backgrounds
        // move inward, so acrylic is sampled exactly once where the strip meets them.
        var margin = DockSide switch
        {
            DockSide.Top => new Thickness(0, thickness, 0, 0),
            DockSide.Bottom => new Thickness(0, 0, 0, thickness),
            DockSide.Left => new Thickness(thickness, 0, 0, 0),
            _ => new Thickness(0, 0, thickness, 0),
        };
        StartDecoration.Margin = CenterDecoration.Margin = EndDecoration.Margin = margin;
    }

    private void UpdateLongAxisLayoutState()
    {
        var stateName = !IsLongAxisCompressed
            ? "RuntimeLongAxisState"
            : Orientation == Orientation.Horizontal
                ? "CompressedHorizontalState"
                : "CompressedVerticalState";
        VisualStateManager.GoToState(this, stateName, true);
        UpdateBandConstraints();
    }

    internal void SetOuterBandsVisible(bool start, bool end)
    {
        StartIslandHost.Visibility = start ? Visibility.Visible : Visibility.Collapsed;
        EndIslandHost.Visibility = end ? Visibility.Visible : Visibility.Collapsed;
        UpdateBandConstraints();
    }

    private void UpdateBandConstraints()
    {
        var horizontal = Orientation == Orientation.Horizontal;
        var space = horizontal ? ActualWidth - Padding.Left - Padding.Right : ActualHeight - Padding.Top - Padding.Bottom;
        var spacing = horizontal ? ContentGrid.ColumnSpacing : ContentGrid.RowSpacing;
        var count = (StartIslandHost.Visibility == Visibility.Visible ? 1 : 0) +
            (IsCenterVisible ? 1 : 0) +
            (EndIslandHost.Visibility == Visibility.Visible ? 1 : 0);
        var maxLength = DockGeometry.GetIslandLengthLimit(space, spacing, count, IsCenterVisible, IsPreview);
        StartIslandHost.MaxWidth = CenterIslandHost.MaxWidth = EndIslandHost.MaxWidth = horizontal ? maxLength : double.PositiveInfinity;
        StartIslandHost.MaxHeight = CenterIslandHost.MaxHeight = EndIslandHost.MaxHeight = horizontal ? double.PositiveInfinity : maxLength;
    }
}
