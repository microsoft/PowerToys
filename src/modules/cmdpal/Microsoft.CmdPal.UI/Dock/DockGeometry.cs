// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Dock;

internal static class DockGeometry
{
    public const double DefaultDockHeight = 38;
    public const double CompactDockHeight = 24;
    public const double DefaultDockWidth = 86;

    public static bool IsHorizontal(DockSide side) => side is DockSide.Top or DockSide.Bottom;

    public static DockSize GetEffectiveSize(DockSize size, DockSide side) =>
        IsHorizontal(side) ? size : DockSize.Default;

    public static double GetCrossAxisSize(DockSize size, DockSide side) =>
        IsHorizontal(side) ? GetHeightForSize(size) : DefaultDockWidth;

    public static double GetHeightForSize(DockSize size) =>
        size switch
        {
            DockSize.Default => DefaultDockHeight,
            DockSize.Compact => CompactDockHeight,
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null),
        };

    public static double GetCapsuleRadius(double width, double height, Orientation orientation)
    {
        if (width <= 0 || height <= 0)
        {
            return 0;
        }

        var crossAxis = orientation == Orientation.Horizontal ? height : width;
        var longAxis = orientation == Orientation.Horizontal ? width : height;
        return Math.Min(crossAxis, longAxis) / 2;
    }

    public static CornerRadius ResolveCornerRadius(
        ThemeDockContourPreset contour,
        DockSide side,
        DockBandRegion region,
        double width,
        double height,
        ThemeDockCornerPreset edgeCorners,
        ThemeDockCornerPreset openCorners)
    {
        var horizontal = side is DockSide.Top or DockSide.Bottom;
        var orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        var capsuleRadius = GetCapsuleRadius(width, height, orientation);

        return contour switch
        {
            ThemeDockContourPreset.Capsule => new CornerRadius(capsuleRadius),
            ThemeDockContourPreset.ScreenEdge => ResolveScreenEdgeCorners(
                side,
                region,
                GetCornerSize(edgeCorners, capsuleRadius),
                GetCornerSize(openCorners, capsuleRadius)),
            ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab or
                ThemeDockContourPreset.Rectangle or ThemeDockContourPreset.Chamfered or
                ThemeDockContourPreset.OppositeChamfer or ThemeDockContourPreset.Leaf or
                ThemeDockContourPreset.Ticket => new CornerRadius(0),
            ThemeDockContourPreset.Rounded => new CornerRadius(
                GetCornerSize(ThemeDockCornerPreset.Rounded, capsuleRadius)),
            _ => new CornerRadius(
                GetCornerSize(openCorners, capsuleRadius)),
        };
    }

    public static double GetShoulderOverflow(ThemeDockContourPreset contour, double crossAxis) =>
        contour switch
        {
            ThemeDockContourPreset.EdgeIslandSCurve => crossAxis / 2,
            ThemeDockContourPreset.Tab => crossAxis / 4,
            _ => 0,
        };

    // WinUI rounds arranged bounds to device pixels. Treat a fractional edge
    // as visible, but keep a cut-off command in the overflow list.
    public static bool FitsViewport(double start, double length, double viewport) =>
        length > 0 && start >= -0.5 && start + length <= viewport + 0.5;

    // Center the visible pins and the overflow button together, regardless of
    // which side holds the button or how much of the next pin had to be clipped.
    public static (double Pins, double Button) GetOverflowOffsets(double viewport, double first, double span, bool leading)
    {
        var spare = Math.Max(0, viewport - span);
        var before = Math.Round(spare / 2);
        return (span > 0 ? before - first : 0, leading ? before : before - spare);
    }

    public static double GetIslandLengthLimit(double available, double spacing, int count, bool centerVisible, bool preview)
    {
        if (available <= 0 || count == 0)
        {
            return double.PositiveInfinity;
        }

        var usable = Math.Max(0, available - (2 * spacing));
        if (preview)
        {
            return Math.Floor(usable / count);
        }

        // An Auto band can otherwise crowd both star-sized neighbors out of the
        // live dock. Allow a full label, its icon and padding, and the More button.
        const double commandAndOverflow = 176;
        var neighbors = count == 1 ? 0 : centerVisible ? 2 : 1;
        var reserve = Math.Min(commandAndOverflow, usable / (neighbors + 1));
        return Math.Floor(usable - (neighbors * reserve));
    }

    public static Thickness WithoutDisplayEdge(Thickness stroke, DockSide side) => side switch
    {
        DockSide.Top => new Thickness(stroke.Left, 0, stroke.Right, stroke.Bottom),
        DockSide.Bottom => new Thickness(stroke.Left, stroke.Top, stroke.Right, 0),
        DockSide.Left => new Thickness(0, stroke.Top, stroke.Right, stroke.Bottom),
        _ => new Thickness(stroke.Left, stroke.Top, 0, stroke.Bottom),
    };

    public static double GetContentInset(
        ThemeDockContourPreset contour,
        double crossAxis,
        ThemeDockSlantPreset slant,
        double slantAngle)
    {
        var inset = contour switch
        {
            ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab =>
                GetShoulderOverflow(contour, crossAxis) / 2,
            ThemeDockContourPreset.Chamfered or ThemeDockContourPreset.OppositeChamfer or
                ThemeDockContourPreset.Leaf or ThemeDockContourPreset.Ticket => crossAxis / 4,
            _ => 0,
        };

        return inset + GetSlantOffset(crossAxis, slant, slantAngle);
    }

    public static DockContour BuildContour(
        double contentWidth,
        double contentHeight,
        DockSide side,
        DockBandRegion region,
        double borderThickness,
        ThemeDockContourPreset contour,
        ThemeDockCornerPreset edgeCorners = ThemeDockCornerPreset.Square,
        ThemeDockCornerPreset openCorners = ThemeDockCornerPreset.Rounded,
        ThemeDockSlantPreset slant = ThemeDockSlantPreset.None,
        double slantAngle = 0,
        string? customPath = null,
        bool showDisplayEdgeBorder = true)
    {
        if (!double.IsFinite(contentWidth) || !double.IsFinite(contentHeight) ||
            contentWidth <= 0 || contentHeight <= 0)
        {
            return DockContour.Empty;
        }

        // Draw in top-dock coordinates, with the screen edge at y = 0.
        var horizontal = IsHorizontal(side);
        var primary = horizontal ? contentWidth : contentHeight;
        var secondary = horizontal ? contentHeight : contentWidth;
        var inset = Math.Min(Math.Clamp(borderThickness, 0, 4) / 2, Math.Min(primary, secondary) / 4);
        var width = primary - (2 * inset);
        var edgeInset = showDisplayEdgeBorder ? inset : 0;
        var height = secondary - inset - edgeInset;
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            if (ThemeDockPath.Parse(customPath) is not { } path)
            {
                return DockContour.Empty;
            }

            var ends = DockPathInsets.FromPath(path);
            var outline = new DockContourSegment[path.Segments.Count];
            for (var index = 0; index < outline.Length; index++)
            {
                var segment = path.Segments[index];
                outline[index] = segment.Control1 is { } control1 && segment.Control2 is { } control2
                    ? new(DockContourSegmentKind.Bezier, Scale(segment.End), Scale(control1), Scale(control2))
                    : new(DockContourSegmentKind.Line, Scale(segment.End));
            }

            return new(Scale(path.Start), outline, 0);

            DockContourPoint Scale(ThemeDockPathPoint point) =>
                ToScreen(ends.MapPosition(point.X / 100, width, secondary), height * (point.Y / 100));
        }

        var offset = Math.Min(GetSlantOffset(height, slant, slantAngle), width / 3);
        var halfWidth = (width / 2) - offset;
        var shoulder = GetShoulderOverflow(contour, height);
        var segments = new List<DockContourSegment>(8);
        var start = default(DockContourPoint);
        var overflow = 0d;

        AddEnd(leading: false);
        AddEnd(leading: true);
        return new(start, [.. segments], overflow);

        DockContourPoint ToScreen(double x, double y)
        {
            var along = inset + x;
            var across = side is DockSide.Bottom or DockSide.Right ? secondary - edgeInset - y : edgeInset + y;
            return horizontal ? new(along, across) : new(across, along);
        }

        // Traverse the trailing end from top to bottom and the leading end from bottom to top.
        void AddEnd(bool leading)
        {
            const double arc = 0.5522847498307936; // Cubic control distance for a quarter circle.
            var attached = region == (leading ? DockBandRegion.Start : DockBandRegion.End);
            var squareEnd = shoulder > 0 && (attached || region == DockBandRegion.Surface);
            var endOffset = squareEnd ? 0 : offset;
            var leanFromBottom = slant == ThemeDockSlantPreset.Parallelogram && !leading;
            var radius = Math.Min(halfWidth, height / 2);
            var cut = Math.Min(halfWidth, height / 3);
            var corner = GetCornerSize(
                contour == ThemeDockContourPreset.ScreenEdge && attached ? edgeCorners : openCorners,
                radius);

            // Negative radii extend beyond the island at the screen edge, turning inward first.
            var (first, last) = contour switch
            {
                ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab when squareEnd => (0d, 0d),
                ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab =>
                    leading ? (shoulder, -shoulder) : (-shoulder, shoulder),
                ThemeDockContourPreset.Rectangle => (0d, 0d),
                ThemeDockContourPreset.Capsule => (radius, radius),
                ThemeDockContourPreset.Rounded => (Math.Min(16, radius), Math.Min(16, radius)),
                ThemeDockContourPreset.Chamfered or ThemeDockContourPreset.Ticket => (cut, cut),
                ThemeDockContourPreset.OppositeChamfer => (0d, cut),
                ThemeDockContourPreset.Leaf => (radius, 0d),
                _ => (corner, corner),
            };

            // Keep the outside tip on the screen edge even if the slant exceeds the shoulder radius.
            var tipInset = leanFromBottom ? 0 : endOffset;
            var firstX = Math.Clamp(first, -halfWidth, halfWidth) - (first < 0 ? tipInset : 0);
            var lastX = Math.Clamp(last, -halfWidth, halfWidth) - (last < 0 ? tipInset : 0);
            var firstY = Math.Abs(first);
            var lastY = Math.Abs(last);
            var chamfer = contour is ThemeDockContourPreset.Chamfered or ThemeDockContourPreset.OppositeChamfer;
            var ticket = contour == ThemeDockContourPreset.Ticket;
            var from = Point(firstX, 0);
            if (leading)
            {
                segments.Add(new(DockContourSegmentKind.Line, from));
            }
            else
            {
                start = from;
            }

            if (firstY > 0)
            {
                var end = Point(0, firstY);
                segments.Add(chamfer
                    ? new(DockContourSegmentKind.Line, end)
                    : new(
                        DockContourSegmentKind.Bezier,
                        end,
                        ticket ? Point(firstX, firstY * arc) : Point(firstX * (1 - arc), 0),
                        ticket ? Point(firstX * arc, firstY) : Point(0, firstY * (1 - arc))));
            }

            if (firstY + lastY < height)
            {
                segments.Add(new(DockContourSegmentKind.Line, Point(0, height - lastY)));
            }

            if (lastY > 0)
            {
                var end = Point(lastX, height);
                segments.Add(chamfer
                    ? new(DockContourSegmentKind.Line, end)
                    : new(
                        DockContourSegmentKind.Bezier,
                        end,
                        ticket ? Point(lastX * arc, height - lastY) : Point(0, height - (lastY * (1 - arc))),
                        ticket ? Point(lastX, height - (lastY * arc)) : Point(lastX * (1 - arc), height)));
            }

            DockContourPoint Point(double inward, double distance)
            {
                var y = leading ? height - distance : distance;
                var lean = leanFromBottom ? y : height - y;
                var x = inward + (endOffset * (lean / height));
                overflow = Math.Max(overflow, -x);
                return ToScreen(leading ? x : width - x, y);
            }
        }
    }

    public static DockLayoutBudget CalculateLayoutBudget(
        double contentWidth,
        double contentHeight,
        double decorationWidth,
        double decorationHeight)
    {
        return new(
            contentWidth,
            contentHeight,
            Math.Max(contentWidth, 0) + Math.Max(decorationWidth, 0),
            Math.Max(contentHeight, 0) + Math.Max(decorationHeight, 0));
    }

    private static CornerRadius ResolveScreenEdgeCorners(
        DockSide side,
        DockBandRegion region,
        double edge,
        double open)
    {
        if (region == DockBandRegion.Center || side is DockSide.Top or DockSide.Bottom)
        {
            return region switch
            {
                DockBandRegion.Start => new CornerRadius(edge, open, open, edge),
                DockBandRegion.End => new CornerRadius(open, edge, edge, open),
                _ => new CornerRadius(open),
            };
        }

        return region switch
        {
            DockBandRegion.Start => new CornerRadius(edge, edge, open, open),
            DockBandRegion.End => new CornerRadius(open, open, edge, edge),
            _ => new CornerRadius(open),
        };
    }

    private static double GetCornerSize(ThemeDockCornerPreset preset, double capsuleRadius)
    {
        return preset switch
        {
            ThemeDockCornerPreset.Square => 0,
            ThemeDockCornerPreset.Rounded => Math.Min(16, capsuleRadius),
            _ => Math.Min(8, capsuleRadius),
        };
    }

    private static double GetSlantOffset(double crossAxis, ThemeDockSlantPreset slant, double angle) =>
        slant == ThemeDockSlantPreset.None || !double.IsFinite(angle)
            ? 0
            : crossAxis * Math.Tan(Math.Clamp(angle, 0, ThemeDockGeometryDefinition.MaximumSlantAngle) * Math.PI / 180);
}

public enum DockBandRegion
{
    Surface,
    Start,
    Center,
    End,
}

internal enum DockContourSegmentKind
{
    Line,
    Bezier,
}

internal readonly record struct DockContourPoint(double X, double Y);

internal readonly record struct DockContourSegment(
    DockContourSegmentKind Kind,
    DockContourPoint End,
    DockContourPoint? Control1 = null,
    DockContourPoint? Control2 = null);

internal readonly record struct DockContour(
    DockContourPoint Start,
    DockContourSegment[] Segments,
    double Overflow)
{
    public static DockContour Empty { get; } = new(default, [], 0);

    // Keep the fill and acrylic mask closed. The border can have multiple open
    // runs when a custom mask touches the display edge more than once.
    public IEnumerable<(DockContourPoint Start, DockContourSegment Segment)> OpenStroke(DockSide side, double width, double height)
    {
        var from = Start;
        for (var index = 0; index <= Segments.Length; index++)
        {
            var segment = index == Segments.Length ? new DockContourSegment(DockContourSegmentKind.Line, Start) : Segments[index];
            if (!OnEdge(from) || !OnEdge(segment.End) ||
                (segment.Control1 is { } first && !OnEdge(first)) ||
                (segment.Control2 is { } last && !OnEdge(last)))
            {
                if (segment.Kind != DockContourSegmentKind.Line || from != segment.End)
                {
                    yield return (from, segment);
                }
            }

            from = segment.End;
        }

        bool OnEdge(DockContourPoint point) => side switch
        {
            DockSide.Top => point.Y == 0,
            DockSide.Bottom => point.Y == height,
            DockSide.Left => point.X == 0,
            _ => point.X == width,
        };
    }
}

internal readonly record struct DockPathInsets(double Leading, double Trailing)
{
    // A custom path keeps its original proportions up to a 5:1 island. Beyond
    // that, stretch the middle and keep the ends proportional to dock thickness.
    private const double MaxEndAspectRatio = 5;

    public static DockPathInsets FromPath(string? value) =>
        !string.IsNullOrWhiteSpace(value) && ThemeDockPath.Parse(value) is { } path ? FromPath(path) : default;

    // The control hull bounds each cubic, including inward bends between endpoints.
    public static DockPathInsets FromPath(ThemeDockPath path)
    {
        var leading = 0d;
        var trailing = 0d;
        var previous = path.Start;
        foreach (var segment in path.Segments)
        {
            IncludeSide(previous, segment);
            previous = segment.End;
        }

        IncludeSide(previous, new ThemeDockPathSegment(path.Start));

        // Keep at least a third of the island scrollable for decorative paths
        // that pinch in the middle or have no full-height interior.
        return new(Math.Min(leading / 100, 1d / 3), Math.Min(trailing / 100, 1d / 3));

        void IncludeSide(ThemeDockPathPoint from, ThemeDockPathSegment segment)
        {
            var end = segment.End;
            var first = segment.Control1 ?? from;
            var last = segment.Control2 ?? end;
            if (from.Y == end.Y && first.Y == from.Y && last.Y == from.Y)
            {
                return;
            }

            var min = Math.Min(Math.Min(from.X, end.X), Math.Min(first.X, last.X));
            var max = Math.Max(Math.Max(from.X, end.X), Math.Max(first.X, last.X));
            if (from.X <= 50 && end.X <= 50)
            {
                leading = Math.Max(leading, max);
            }
            else if (from.X >= 50 && end.X >= 50)
            {
                trailing = Math.Max(trailing, 100 - min);
            }
        }
    }

    public double MapPosition(double fraction, double length, double thickness)
    {
        var scale = EndScale(length, thickness);
        var middle = Math.Clamp((fraction - Leading) / (1 - Leading - Trailing), 0, 1);
        return (fraction * scale) + (middle * (length - scale));
    }

    public double LeadingLength(double length, double thickness) => Leading == 0 ? 0 : Leading * EndScale(length, thickness);

    public double ContentLength(double length, double thickness) =>
        double.IsPositiveInfinity(length) ? length : length - ((Leading + Trailing) * EndScale(length, thickness));

    public double OuterLength(double content, double thickness)
    {
        // Invert the proportional and fixed-end cases without depending on the
        // previous arrange pass. Auto-sized bands can be measured unbounded.
        var ends = Leading + Trailing;
        if (ends == 0)
        {
            return content;
        }

        var proportional = content / (1 - ends);
        return content + (ends * EndScale(proportional, thickness));
    }

    private double EndScale(double length, double thickness)
    {
        // A path that reaches into the middle third has no reliable separation
        // between its ends and its center. Preserve the full outline in that case.
        return Leading >= 1d / 3 || Trailing >= 1d / 3 ? length : Math.Min(length, MaxEndAspectRatio * thickness);
    }
}

internal readonly record struct DockLayoutBudget(
    double ContentWidth,
    double ContentHeight,
    double OuterWidth,
    double OuterHeight);
