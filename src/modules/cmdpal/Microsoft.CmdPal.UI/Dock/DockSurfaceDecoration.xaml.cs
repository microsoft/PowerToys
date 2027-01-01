// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Numerics;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Composition;
using Point = Windows.Foundation.Point;

namespace Microsoft.CmdPal.UI.Dock;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The XAML Unloaded event disposes the backdrop on the owning UI thread. The control can load again.")]
public sealed partial class DockSurfaceDecoration : UserControl
{
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(DockSurfaceDecoration), new PropertyMetadata(null, OnAppearanceChanged));

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(DockSurfaceDecoration), new PropertyMetadata(null, OnAppearanceChanged));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(nameof(StrokeThickness), typeof(Thickness), typeof(DockSurfaceDecoration), new PropertyMetadata(default(Thickness), OnAppearanceChanged));

    public static readonly DependencyProperty ShowDisplayEdgeBorderProperty =
        DependencyProperty.Register(nameof(ShowDisplayEdgeBorder), typeof(bool), typeof(DockSurfaceDecoration), new PropertyMetadata(true, OnAppearanceChanged));

    public static readonly DependencyProperty ContourValueProperty =
        DependencyProperty.Register(nameof(ContourValue), typeof(int), typeof(DockSurfaceDecoration), new PropertyMetadata(0, OnAppearanceChanged));

    public static readonly DependencyProperty EdgeCornersValueProperty =
        DependencyProperty.Register(nameof(EdgeCornersValue), typeof(int), typeof(DockSurfaceDecoration), new PropertyMetadata(0, OnAppearanceChanged));

    public static readonly DependencyProperty OpenCornersValueProperty =
        DependencyProperty.Register(nameof(OpenCornersValue), typeof(int), typeof(DockSurfaceDecoration), new PropertyMetadata(2, OnAppearanceChanged));

    public static readonly DependencyProperty DockSideProperty =
        DependencyProperty.Register(nameof(DockSide), typeof(DockSide), typeof(DockSurfaceDecoration), new PropertyMetadata(DockSide.Top, OnAppearanceChanged));

    public static readonly DependencyProperty BandRegionProperty =
        DependencyProperty.Register(nameof(BandRegion), typeof(DockBandRegion), typeof(DockSurfaceDecoration), new PropertyMetadata(DockBandRegion.Surface, OnAppearanceChanged));

    public static readonly DependencyProperty ContentInsetProperty =
        DependencyProperty.Register(nameof(ContentInset), typeof(Thickness), typeof(DockSurfaceDecoration), new PropertyMetadata(new Thickness(0)));

    public static readonly DependencyProperty SlantValueProperty =
        DependencyProperty.Register(nameof(SlantValue), typeof(int), typeof(DockSurfaceDecoration), new PropertyMetadata(0, OnAppearanceChanged));

    public static readonly DependencyProperty SlantAngleProperty =
        DependencyProperty.Register(nameof(SlantAngle), typeof(double), typeof(DockSurfaceDecoration), new PropertyMetadata(0d, OnAppearanceChanged));

    public static readonly DependencyProperty CustomPathProperty =
        DependencyProperty.Register(nameof(CustomPath), typeof(string), typeof(DockSurfaceDecoration), new PropertyMetadata(string.Empty, OnAppearanceChanged));

    private TintedControllerBackdrop? _backdrop;
    private SystemBackdropElement? _backdropElement;
    private bool _refreshPending;

    internal bool IsPreview { get; set; }

    internal DockPathInsets PathInsets { get; private set; }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Thickness StrokeThickness
    {
        get => (Thickness)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public bool ShowDisplayEdgeBorder
    {
        get => (bool)GetValue(ShowDisplayEdgeBorderProperty);
        set => SetValue(ShowDisplayEdgeBorderProperty, value);
    }

    public int ContourValue
    {
        get => (int)GetValue(ContourValueProperty);
        set => SetValue(ContourValueProperty, value);
    }

    public int EdgeCornersValue
    {
        get => (int)GetValue(EdgeCornersValueProperty);
        set => SetValue(EdgeCornersValueProperty, value);
    }

    public int OpenCornersValue
    {
        get => (int)GetValue(OpenCornersValueProperty);
        set => SetValue(OpenCornersValueProperty, value);
    }

    public DockSide DockSide
    {
        get => (DockSide)GetValue(DockSideProperty);
        set => SetValue(DockSideProperty, value);
    }

    public DockBandRegion BandRegion
    {
        get => (DockBandRegion)GetValue(BandRegionProperty);
        set => SetValue(BandRegionProperty, value);
    }

    public Thickness ContentInset
    {
        get => (Thickness)GetValue(ContentInsetProperty);
        private set => SetValue(ContentInsetProperty, value);
    }

    public int SlantValue
    {
        get => (int)GetValue(SlantValueProperty);
        set => SetValue(SlantValueProperty, value);
    }

    public double SlantAngle
    {
        get => (double)GetValue(SlantAngleProperty);
        set => SetValue(SlantAngleProperty, value);
    }

    public string CustomPath
    {
        get => (string)GetValue(CustomPathProperty);
        set => SetValue(CustomPathProperty, value);
    }

    public DockSurfaceDecoration()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateDecoration();
        Unloaded += (_, _) => DetachBackdrop();
        SizeChanged += (_, _) => UpdateDecoration();
    }

    private static void OnAppearanceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var decoration = (DockSurfaceDecoration)sender;
        if (args.Property == CustomPathProperty)
        {
            decoration.PathInsets = DockPathInsets.FromPath(decoration.CustomPath);
        }

        if ((args.Property == CustomPathProperty || args.Property == DockSideProperty) && decoration.Parent is DockIslandPanel island)
        {
            island.InvalidateMeasure();
        }

        // A theme swap invalidates every brush and geometry resource at once.
        // Wait for the final values before allocating paths or updating controllers.
        if (decoration.IsLoaded && !decoration._refreshPending)
        {
            decoration._refreshPending = decoration.DispatcherQueue.TryEnqueue(decoration.UpdateDecoration);
        }
    }

    private void UpdateDecoration()
    {
        _refreshPending = false;
        if (!IsLoaded || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var contour = (ThemeDockContourPreset)ContourValue;
        var edge = (ThemeDockCornerPreset)EdgeCornersValue;
        var open = (ThemeDockCornerPreset)OpenCornersValue;
        var slant = (ThemeDockSlantPreset)SlantValue;
        var horizontal = DockGeometry.IsHorizontal(DockSide);
        var crossAxis = horizontal ? ActualHeight : ActualWidth;
        var custom = !string.IsNullOrWhiteSpace(CustomPath);
        var overflow = custom ? 0 : DockGeometry.GetShoulderOverflow(contour, crossAxis);
        var openStroke = DockGeometry.WithoutDisplayEdge(StrokeThickness, DockSide);
        var thickness = ShowDisplayEdgeBorder ? StrokeThickness : openStroke;
        var stroke = Math.Max(Math.Max(thickness.Left, thickness.Right), Math.Max(thickness.Top, thickness.Bottom));
        var padding = custom ? stroke : DockGeometry.GetContentInset(contour, crossAxis, slant, SlantAngle);
        var leading = overflow == 0 || BandRegion != DockBandRegion.Start;
        var trailing = overflow == 0 || BandRegion != DockBandRegion.End;
        var reserve = Math.Ceiling(overflow + padding);
        var before = leading ? reserve : 0;
        var after = trailing ? reserve : 0;
        ContentInset = horizontal ? new Thickness(before, 0, after, 0) : new Thickness(0, before, 0, after);

        var usePath = custom || slant != ThemeDockSlantPreset.None || contour is
            ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab or
            ThemeDockContourPreset.Chamfered or ThemeDockContourPreset.OppositeChamfer or
            ThemeDockContourPreset.Leaf or ThemeDockContourPreset.Ticket;
        var acrylic = !IsPreview && Fill is AcrylicBrush;
        TintedControllerBackdrop.BackdropMask? mask = null;
        var radius = DockGeometry.ResolveCornerRadius(contour, DockSide, BandRegion, ActualWidth, ActualHeight, edge, open);
        RoundedBorder.Visibility = usePath ? Visibility.Collapsed : Visibility.Visible;
        ContourPath.Visibility = usePath ? Visibility.Visible : Visibility.Collapsed;
        OpenBorder.Data = null;
        if (usePath)
        {
            // Reserve the entire shoulder in the measured host. Neighboring groups can
            // therefore scroll without cutting into this island's backdrop.
            var available = horizontal ? ActualWidth : ActualHeight;
            var count = (leading ? 1 : 0) + (trailing ? 1 : 0);
            overflow = Math.Min(overflow, Math.Max(0, available - 1) / count);
            var extent = available - (overflow * count);
            var showEdge = stroke == 0 || !thickness.Equals(openStroke);
            var path = DockGeometry.BuildContour(
                horizontal ? extent : ActualWidth,
                horizontal ? ActualHeight : extent,
                DockSide,
                BandRegion,
                stroke,
                contour,
                edge,
                open,
                slant,
                SlantAngle,
                CustomPath,
                showEdge);
            var x = horizontal && leading ? overflow : 0;
            var y = !horizontal && leading ? overflow : 0;
            DrawContour(path, x, y, showEdge);
            if (acrylic)
            {
                mask = CreateAcrylicMask(path, x, y);
            }

            ContourPath.Stroke = showEdge ? Stroke : null;
            OpenBorder.Stroke = showEdge ? null : Stroke;
            OpenBorder.StrokeThickness = stroke;
            ContourPath.StrokeThickness = stroke;
            RoundedBorder.Background = null;
        }
        else
        {
            RoundedBorder.BorderBrush = Stroke;
            RoundedBorder.BorderThickness = thickness;
            RoundedBorder.CornerRadius = radius;
            ContourPath.Data = null;
            ContourPath.Fill = null;

            // SystemBackdropElement clips rounded corners to whole pixels. Mask the
            // full fill and let RoundedBorder draw its own per-edge strokes on top.
            if (acrylic)
            {
                mask = radius.Equals(new CornerRadius(radius.TopLeft))
                    ? TintedControllerBackdrop.BackdropMask.Rounded(this, radius.TopLeft)
                    : CreateAcrylicMask(DockGeometry.BuildContour(ActualWidth, ActualHeight, DockSide, BandRegion, 0, contour, edge, open), 0, 0);
            }
        }

        if (acrylic && Fill is AcrylicBrush brush)
        {
            ApplyAcrylic(brush, mask);
        }
        else if (_backdrop is not null)
        {
            // Keep the native backdrop link connected across material changes. Only
            // the controller is needed while the island is actually using acrylic.
            BackdropHost.Opacity = 0;
            _backdrop.Suspend();
        }

        UpdateFill();
    }

    private void DrawContour(DockContour contour, double x, double y, bool showEdge)
    {
        Point ToPoint(DockContourPoint p) => new(p.X + x, p.Y + y);

        PathSegment ToSegment(DockContourSegment segment) =>
            segment.Kind == DockContourSegmentKind.Line
                ? new LineSegment { Point = ToPoint(segment.End) }
                : new BezierSegment
                {
                    Point1 = ToPoint(segment.Control1 ?? segment.End),
                    Point2 = ToPoint(segment.Control2 ?? segment.End),
                    Point3 = ToPoint(segment.End),
                };

        var origin = ToPoint(contour.Start);
        var figure = new PathFigure { StartPoint = origin, IsClosed = true, IsFilled = true };
        foreach (var segment in contour.Segments)
        {
            figure.Segments.Add(ToSegment(segment));
        }

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        ContourPath.Data = geometry;
        if (!showEdge)
        {
            var border = new PathGeometry();
            PathFigure? run = null;
            var previous = default(DockContourPoint);
            foreach (var (start, segment) in contour.OpenStroke(DockSide, ActualWidth, ActualHeight))
            {
                if (run is null || previous != start)
                {
                    run = new PathFigure { StartPoint = ToPoint(start), IsClosed = false, IsFilled = false };
                    border.Figures.Add(run);
                }

                run.Segments.Add(ToSegment(segment));
                previous = segment.End;
            }

            OpenBorder.Data = border;
        }
    }

    private TintedControllerBackdrop.BackdropMask CreateAcrylicMask(DockContour contour, double x, double y)
    {
        Vector2 ToVector(DockContourPoint point) => new((float)(point.X + x), (float)(point.Y + y));

        using var builder = new CanvasPathBuilder(null);
        builder.BeginFigure(ToVector(contour.Start));
        foreach (var segment in contour.Segments)
        {
            var end = ToVector(segment.End);
            if (segment.Control1 is { } first && segment.Control2 is { } second)
            {
                builder.AddCubicBezier(ToVector(first), ToVector(second), end);
            }
            else
            {
                builder.AddLine(end);
            }
        }

        builder.EndFigure(CanvasFigureLoop.Closed);
        using var canvasGeometry = CanvasGeometry.CreatePath(builder);
        return new TintedControllerBackdrop.BackdropMask(
            new CompositionPath(canvasGeometry),
            new Vector2((float)ActualWidth, (float)ActualHeight),
            (float)XamlRoot.RasterizationScale);
    }

    private void ApplyAcrylic(AcrylicBrush brush, TintedControllerBackdrop.BackdropMask? mask)
    {
        // XAML acrylic can sample the preview wallpaper. The live dock is a transparent
        // window, so each island needs its own clipped desktop backdrop instead.
        if (_backdrop is null)
        {
            _backdrop = new TintedControllerBackdrop();
            _backdrop.BackdropAttachmentChanged += OnBackdropAttachmentChanged;
        }

        var parameters = new BackdropParameters(
            brush.TintColor, brush.FallbackColor, (float)brush.TintOpacity, (float)(brush.TintLuminosityOpacity ?? 0));
        _backdrop.Update(parameters, BackdropControllerKind.Acrylic, isImageMode: false, hasColorization: true, mask: mask);
        if (_backdropElement is null)
        {
            _backdropElement = new SystemBackdropElement { SystemBackdrop = _backdrop };
            BackdropHost.Children.Add(_backdropElement);
        }

        BackdropHost.Opacity = 1;
    }

    private void OnBackdropAttachmentChanged(bool attached) => UpdateFill();

    // The native backdrop isn't part of a XAML render target. Use the same
    // geometry with its translucent tint for the outgoing frame.
    internal void UpdateFill(bool forSnapshot = false)
    {
        var fill = Fill;
        if (_backdrop is not null && fill is AcrylicBrush brush)
        {
            fill = _backdrop.IsBackdropAttached ? null : new SolidColorBrush(brush.FallbackColor);
            if (forSnapshot && _backdrop.IsBackdropAttached)
            {
                fill = new SolidColorBrush(brush.TintColor)
                {
                    Opacity = Math.Max(brush.TintOpacity, brush.TintLuminosityOpacity ?? 0),
                };
            }

            BackdropHost.Opacity = forSnapshot ? 0 : 1;
        }

        if (ContourPath.Visibility == Visibility.Visible)
        {
            ContourPath.Fill = fill;
        }
        else
        {
            RoundedBorder.Background = fill;
        }
    }

    private void DetachBackdrop()
    {
        if (_backdrop is null)
        {
            return;
        }

        _backdrop.BackdropAttachmentChanged -= OnBackdropAttachmentChanged;
        if (_backdropElement is not null)
        {
            _backdropElement.SystemBackdrop = null;
            BackdropHost.Children.Clear();
            _backdropElement = null;
        }

        _backdrop.Dispose();
        _backdrop = null;
    }
}
