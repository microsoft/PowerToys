// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class DockGeometryTests
{
    private const double Tolerance = 0.000001;

    [TestMethod]
    public void DockMetricsShareTheRuntimeCrossAxisSizes()
    {
        Assert.AreEqual(38, DockGeometry.GetCrossAxisSize(DockSize.Default, DockSide.Top), Tolerance);
        Assert.AreEqual(24, DockGeometry.GetCrossAxisSize(DockSize.Compact, DockSide.Bottom), Tolerance);
        Assert.AreEqual(86, DockGeometry.GetCrossAxisSize(DockSize.Compact, DockSide.Left), Tolerance);
        Assert.AreEqual(DockSize.Default, DockGeometry.GetEffectiveSize(DockSize.Compact, DockSide.Right));
    }

    [DataTestMethod]
    [DataRow(240d, 38d, Orientation.Horizontal, 19d)]
    [DataRow(240d, 24d, Orientation.Horizontal, 12d)]
    [DataRow(86d, 480d, Orientation.Vertical, 43d)]
    [DataRow(0d, 24d, Orientation.Horizontal, 0d)]
    public void CapsuleRadiusUsesTheContentCrossAxis(
        double width,
        double height,
        Orientation orientation,
        double expected)
    {
        Assert.AreEqual(expected, DockGeometry.GetCapsuleRadius(width, height, orientation), Tolerance);
    }

    [TestMethod]
    public void ScreenEdgeCornersRoundOnlyTheOpenEdgeForHorizontalBands()
    {
        var start = DockGeometry.ResolveCornerRadius(
            ThemeDockContourPreset.ScreenEdge,
            DockSide.Top,
            DockBandRegion.Start,
            240,
            38,
            ThemeDockCornerPreset.Square,
            ThemeDockCornerPreset.Rounded);
        var end = DockGeometry.ResolveCornerRadius(
            ThemeDockContourPreset.ScreenEdge,
            DockSide.Top,
            DockBandRegion.End,
            240,
            38,
            ThemeDockCornerPreset.Square,
            ThemeDockCornerPreset.Rounded);

        AssertCornerRadius(start, 0, 16, 16, 0);
        AssertCornerRadius(end, 16, 0, 0, 16);
    }

    [TestMethod]
    public void ScreenEdgeCornersRoundOnlyTheOpenEdgeForVerticalBands()
    {
        var start = DockGeometry.ResolveCornerRadius(
            ThemeDockContourPreset.ScreenEdge,
            DockSide.Left,
            DockBandRegion.Start,
            86,
            240,
            ThemeDockCornerPreset.Square,
            ThemeDockCornerPreset.Rounded);
        var end = DockGeometry.ResolveCornerRadius(
            ThemeDockContourPreset.ScreenEdge,
            DockSide.Left,
            DockBandRegion.End,
            86,
            240,
            ThemeDockCornerPreset.Square,
            ThemeDockCornerPreset.Rounded);

        AssertCornerRadius(start, 0, 0, 16, 16);
        AssertCornerRadius(end, 16, 16, 0, 0);
    }

    [DataTestMethod]
    [DataRow(DockSide.Top, DockBandRegion.Start)]
    [DataRow(DockSide.Bottom, DockBandRegion.End)]
    [DataRow(DockSide.Left, DockBandRegion.Start)]
    [DataRow(DockSide.Right, DockBandRegion.End)]
    public void ScreenEdgeMaskKeepsTheAttachedEndSquareAndTheOpenEndRounded(DockSide side, DockBandRegion region)
    {
        var horizontal = DockGeometry.IsHorizontal(side);
        var contour = DockGeometry.BuildContour(
            horizontal ? 120 : 36,
            horizontal ? 36 : 120,
            side,
            region,
            0,
            ThemeDockContourPreset.ScreenEdge,
            ThemeDockCornerPreset.Square,
            ThemeDockCornerPreset.Rounded);

        var corners = contour.Segments.Where(segment => segment.Kind == DockContourSegmentKind.Bezier).ToArray();
        Assert.AreEqual(2, corners.Length);
        var trailing = region == DockBandRegion.Start;
        var along = corners.Select(segment => horizontal ? segment.End.X : segment.End.Y).Order().ToArray();
        Assert.AreEqual(trailing ? 104 : 0, along[0], Tolerance);
        Assert.AreEqual(trailing ? 120 : 16, along[1], Tolerance);
        Assert.AreEqual(0, contour.Overflow, Tolerance);
    }

    [TestMethod]
    public void StartShoulderJoinsConcaveAndConvexQuartersWithAVerticalTangent()
    {
        var contour = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.Start, 0, ThemeDockContourPreset.EdgeIslandSCurve);

        Assert.AreEqual(4, contour.Segments.Length);
        Assert.AreEqual(16, contour.Overflow, Tolerance);
        AssertPoint(contour.Start, 160, 0);
        var shoulder = contour.Segments[0];
        var corner = contour.Segments[1];
        Assert.AreEqual(DockContourSegmentKind.Bezier, shoulder.Kind);
        Assert.AreEqual(DockContourSegmentKind.Bezier, corner.Kind);
        AssertPoint(shoulder.Control1!.Value, 151.163444, 0);
        AssertPoint(shoulder.Control2!.Value, 144, 7.163444);
        AssertPoint(shoulder.End, 144, 16);
        AssertPoint(corner.Control1!.Value, 144, 24.836556);
        AssertPoint(corner.Control2!.Value, 136.836556, 32);
        AssertPoint(corner.End, 128, 32);
        AssertPoint(contour.Segments[2].End, 0, 32);
        AssertPoint(contour.Segments[3].End, 0, 0);
    }

    [TestMethod]
    public void EndShoulderFollowsTheStrokeInsetAndKeepsTheAttachedEndFlat()
    {
        var contour = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.End, 2, ThemeDockContourPreset.EdgeIslandSCurve);

        Assert.AreEqual(4, contour.Segments.Length);
        Assert.AreEqual(15, contour.Overflow, Tolerance);
        AssertPoint(contour.Start, 143, 1);
        AssertPoint(contour.Segments[0].End, 143, 31);
        AssertPoint(contour.Segments[1].End, 16, 31);
        AssertPoint(contour.Segments[2].End, 1, 16);
        AssertPoint(contour.Segments[3].End, -14, 1);
    }

    [TestMethod]
    public void CenterShouldersExtendOutsideBothEnds()
    {
        var contour = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.EdgeIslandSCurve);

        Assert.AreEqual(5, contour.Segments.Length);
        AssertPoint(contour.Start, 160, 0);
        AssertPoint(contour.Segments[0].End, 144, 16);
        AssertPoint(contour.Segments[1].End, 128, 32);
        AssertPoint(contour.Segments[2].End, 16, 32);
        AssertPoint(contour.Segments[3].End, 0, 16);
        AssertPoint(contour.Segments[4].End, -16, 0);
    }

    [DataTestMethod]
    [DataRow(DockSide.Top, 1d, 0d, 3d, 4d)]
    [DataRow(DockSide.Bottom, 1d, 2d, 3d, 0d)]
    [DataRow(DockSide.Left, 0d, 2d, 3d, 4d)]
    [DataRow(DockSide.Right, 1d, 2d, 0d, 4d)]
    public void DisplayEdgeFollowsTheMonitorSide(DockSide side, double left, double top, double right, double bottom)
    {
        var widths = new Microsoft.UI.Xaml.Thickness(1, 2, 3, 4);
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(left, top, right, bottom), DockGeometry.WithoutDisplayEdge(widths, side));

        const string petal = "M 0 0 L 100 0 C 100 65 96 100 87 100 L 13 100 C 4 100 0 65 0 0 Z";
        var mask = DockGeometry.BuildContour(
            120, 38, side, DockBandRegion.Center, 2, ThemeDockContourPreset.Inherit, customPath: petal, showDisplayEdgeBorder: false);
        var border = mask.OpenStroke(side, 120, 38).ToArray();

        Assert.AreEqual(4, mask.Segments.Length);
        Assert.AreEqual(3, border.Length);
        Assert.AreEqual(mask.Segments[0].End, border[0].Start);
        Assert.AreEqual(mask.Start, border[^1].Segment.End);
        Assert.AreEqual(DockContourSegmentKind.Bezier, border[0].Segment.Kind);
        Assert.AreEqual(DockContourSegmentKind.Bezier, border[^1].Segment.Kind);
    }

    [TestMethod]
    public void OpenTabFillsToTheEdgeAndKeepsTheDesktopFacingStrokeInset()
    {
        var mask = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.Center, 2, ThemeDockContourPreset.Tab, showDisplayEdgeBorder: false);
        Assert.AreEqual(0, mask.Start.Y, Tolerance);
        Assert.AreEqual(31, mask.Segments.Max(segment => segment.End.Y), Tolerance);
        Assert.AreEqual(mask.Segments.Length, mask.OpenStroke(DockSide.Top, 144, 32).Count());
    }

    [TestMethod]
    public void OpenStrokeKeepsCurvesBetweenTwoEdgePointsAndTheImplicitSide()
    {
        const string notched = "M 0 0 L 35 0 C 35 30 65 30 65 0 L 100 0 L 100 100 L 0 100 Z";
        var mask = DockGeometry.BuildContour(
            100, 40, DockSide.Top, DockBandRegion.Center, 1, ThemeDockContourPreset.Inherit, customPath: notched, showDisplayEdgeBorder: false);
        var border = mask.OpenStroke(DockSide.Top, 100, 40).ToArray();

        Assert.AreEqual(4, border.Length);
        Assert.AreEqual(DockContourSegmentKind.Bezier, border[0].Segment.Kind);
        Assert.AreEqual(mask.Start, border[^1].Segment.End);
    }

    [DataTestMethod]
    [DataRow(186d, 0d, 138d, false, 24d, -24d)]
    [DataRow(186d, 48d, 138d, true, -24d, 24d)]
    [DataRow(100d, 100d, 0d, false, 0d, -50d)]
    [DataRow(100d, 100d, 0d, true, 0d, 50d)]
    [DataRow(101d, 0d, 101d, false, 0d, 0d)]
    public void OverflowButtonSitsNextToTheVisiblePins(double viewport, double first, double span, bool leading, double pins, double button)
    {
        Assert.AreEqual((pins, button), DockGeometry.GetOverflowOffsets(viewport, first, span, leading));
    }

    [TestMethod]
    public void TabHasStraightSidesBetweenItsShouldersAndFreeEdge()
    {
        var contour = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Tab);

        Assert.AreEqual(7, contour.Segments.Length);
        Assert.AreEqual(8, contour.Overflow, Tolerance);
        AssertPoint(contour.Start, 152, 0);
        AssertPoint(contour.Segments[0].End, 144, 8);
        Assert.AreEqual(DockContourSegmentKind.Line, contour.Segments[1].Kind);
        AssertPoint(contour.Segments[1].End, 144, 24);
        AssertPoint(contour.Segments[2].End, 136, 32);
        AssertPoint(contour.Segments[3].End, 8, 32);
        AssertPoint(contour.Segments[4].End, 0, 24);
        Assert.AreEqual(DockContourSegmentKind.Line, contour.Segments[5].Kind);
        AssertPoint(contour.Segments[5].End, 0, 8);
        AssertPoint(contour.Segments[6].End, -8, 0);
    }

    [DataTestMethod]
    [DataRow(ThemeDockContourPreset.EdgeIslandSCurve, 16d)]
    [DataRow(ThemeDockContourPreset.Tab, 8d)]
    public void SlantKeepsShouldersOutsideBothEnds(ThemeDockContourPreset preset, double overhang)
    {
        var contour = DockGeometry.BuildContour(
            144,
            32,
            DockSide.Top,
            DockBandRegion.Center,
            0,
            preset,
            slant: ThemeDockSlantPreset.Trapezoid,
            slantAngle: 30);

        Assert.AreEqual(overhang, DockGeometry.GetShoulderOverflow(preset, 32), Tolerance);
        Assert.AreEqual(overhang, contour.Overflow, Tolerance);
        AssertPoint(contour.Start, 144 + overhang, 0);
        AssertPoint(contour.Segments[^1].End, -overhang, 0);
    }

    [DataTestMethod]
    [DataRow(ThemeDockContourPreset.Rectangle, 120d, 3, 0)]
    [DataRow(ThemeDockContourPreset.Rounded, 104d, 7, 4)]
    [DataRow(ThemeDockContourPreset.Capsule, 102d, 5, 4)]
    [DataRow(ThemeDockContourPreset.Chamfered, 108d, 7, 0)]
    [DataRow(ThemeDockContourPreset.OppositeChamfer, 120d, 5, 0)]
    [DataRow(ThemeDockContourPreset.Leaf, 102d, 5, 2)]
    [DataRow(ThemeDockContourPreset.Ticket, 108d, 7, 4)]
    public void PresetsUseDistinctCutsAndCurves(
        ThemeDockContourPreset preset,
        double startX,
        int segments,
        int curves)
    {
        var contour = DockGeometry.BuildContour(120, 36, DockSide.Top, DockBandRegion.Center, 0, preset);

        AssertPoint(contour.Start, startX, 0);
        Assert.AreEqual(segments, contour.Segments.Length);
        Assert.AreEqual(curves, contour.Segments.Count(segment => segment.Kind == DockContourSegmentKind.Bezier));
        Assert.AreEqual(0, contour.Overflow, Tolerance);
    }

    [TestMethod]
    public void TicketCurvesCutIntoTheCorners()
    {
        var contour = DockGeometry.BuildContour(
            120, 36, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Ticket);

        var corner = contour.Segments[0];
        AssertPoint(corner.Control1!.Value, 108, 6.627417);
        AssertPoint(corner.Control2!.Value, 113.372583, 12);
        AssertPoint(corner.End, 120, 12);
    }

    [TestMethod]
    public void ScreenEdgeRespectsIndependentAttachedAndOpenCornerSettings()
    {
        var contour = DockGeometry.BuildContour(
            120,
            36,
            DockSide.Top,
            DockBandRegion.Start,
            0,
            ThemeDockContourPreset.ScreenEdge,
            ThemeDockCornerPreset.Standard,
            ThemeDockCornerPreset.Square);

        AssertPoint(contour.Start, 120, 0);
        AssertPoint(contour.Segments[0].End, 120, 36);
        AssertPoint(contour.Segments[1].End, 8, 36);
        AssertPoint(contour.Segments[2].End, 0, 28);
        AssertPoint(contour.Segments[3].End, 0, 8);
        AssertPoint(contour.Segments[4].End, 8, 0);
    }

    [DataTestMethod]
    [DataRow(ThemeDockSlantPreset.None, 30d, 0d, 0d)]
    [DataRow(ThemeDockSlantPreset.Trapezoid, -1d, 0d, 0d)]
    [DataRow(ThemeDockSlantPreset.Trapezoid, 30d, 17.320508d, 0d)]
    [DataRow(ThemeDockSlantPreset.Parallelogram, 16d, 0d, 8.602362d)]
    [DataRow(ThemeDockSlantPreset.Parallelogram, 60d, 0d, 17.320508d)]
    public void SlantControlsTheEndDirectionAndClampsTheAngle(
        ThemeDockSlantPreset slant,
        double angle,
        double topRightInset,
        double bottomRightInset)
    {
        var contour = DockGeometry.BuildContour(
            120,
            30,
            DockSide.Top,
            DockBandRegion.Center,
            0,
            ThemeDockContourPreset.Rectangle,
            slant: slant,
            slantAngle: angle);

        var inset = topRightInset + bottomRightInset;
        AssertPoint(contour.Start, 120 - topRightInset, 0);
        AssertPoint(contour.Segments[0].End, 120 - bottomRightInset, 30);
        AssertPoint(contour.Segments[1].End, 0, 30);
        AssertPoint(contour.Segments[2].End, inset, 0);
        Assert.AreEqual(inset, DockGeometry.GetContentInset(ThemeDockContourPreset.Rectangle, 30, slant, angle), Tolerance);
    }

    [TestMethod]
    public void AllContoursRotateWithTheDockIncludingSlantedControlPoints()
    {
        foreach (var preset in Enum.GetValues<ThemeDockContourPreset>())
        {
            foreach (var slant in Enum.GetValues<ThemeDockSlantPreset>())
            {
                var top = DockGeometry.BuildContour(120, 38, DockSide.Top, DockBandRegion.Center, 1, preset, slant: slant, slantAngle: 16);
                var bottom = DockGeometry.BuildContour(120, 38, DockSide.Bottom, DockBandRegion.Center, 1, preset, slant: slant, slantAngle: 16);
                var left = DockGeometry.BuildContour(38, 120, DockSide.Left, DockBandRegion.Center, 1, preset, slant: slant, slantAngle: 16);
                var right = DockGeometry.BuildContour(38, 120, DockSide.Right, DockBandRegion.Center, 1, preset, slant: slant, slantAngle: 16);

                AssertMirroredSecondary(top, bottom, 38);
                AssertTransposed(top, left);
                AssertTransposed(bottom, right);
            }
        }
    }

    [DataTestMethod]
    [DataRow(138d, 36d, 17.94)]
    [DataRow(176d, 36d, 22.88)]
    [DataRow(180d, 36d, 23.4)]
    [DataRow(673d, 36d, 23.4)]
    [DataRow(960d, 24d, 15.6)]
    [DataRow(960d, 84d, 54.6)]
    public void PetalKeepsTheEntireScrollViewportInsideBothCurves(double length, double thickness, double expectedEnd)
    {
        const string petal = "M 0 0 L 100 0 C 100 65 96 100 87 100 L 13 100 C 4 100 0 65 0 0 Z";
        var insets = DockPathInsets.FromPath(petal);
        var start = insets.LeadingLength(length, thickness);
        var viewport = insets.ContentLength(length, thickness);

        Assert.AreEqual(expectedEnd, start, Tolerance);
        Assert.AreEqual(length - expectedEnd, start + viewport, Tolerance);
        Assert.AreEqual(length, insets.OuterLength(viewport, thickness), Tolerance);

        var top = DockGeometry.BuildContour(length, thickness, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Rectangle, customPath: petal);
        var right = DockGeometry.BuildContour(thickness, length, DockSide.Right, DockBandRegion.Center, 0, ThemeDockContourPreset.Rectangle, customPath: petal);
        AssertPoint(top.Segments[1].End, start + viewport, thickness);
        AssertPoint(top.Segments[2].End, start, thickness);
        AssertPoint(top.Segments[3].Control1!.Value, expectedEnd * 4 / 13, thickness);
        AssertPoint(right.Segments[1].End, 0, start + viewport);
        AssertPoint(right.Segments[2].End, 0, start);
    }

    [TestMethod]
    public void WideCustomPathStretchesTheMiddleBetweenAsymmetricEnds()
    {
        const string path = "M0 0L100 0L80 100L45 100L10 100Z";
        var outline = DockGeometry.BuildContour(800, 40, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Rectangle, customPath: path);
        var insets = DockPathInsets.FromPath(path);

        AssertPoint(outline.Segments[1].End, 760, 40);
        AssertPoint(outline.Segments[2].End, 390, 40);
        AssertPoint(outline.Segments[3].End, 20, 40);
        Assert.AreEqual(740, insets.ContentLength(800, 40), Tolerance);
        Assert.AreEqual(800, insets.OuterLength(740, 40), Tolerance);
    }

    [TestMethod]
    public void CustomPathInsetsIncludeBezierControlsAndTheClosingEdge()
    {
        var insets = DockPathInsets.FromPath("M8 0L100 0C78 25 86 75 94 100L12 100Z");
        Assert.AreEqual(0.12, insets.Leading, Tolerance);
        Assert.AreEqual(0.22, insets.Trailing, Tolerance);
        Assert.AreEqual(66, insets.ContentLength(100, 36), Tolerance);
        Assert.AreEqual(100, insets.OuterLength(66, 36), Tolerance);
        Assert.IsTrue(double.IsPositiveInfinity(insets.ContentLength(double.PositiveInfinity, double.PositiveInfinity)));
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("M0 0L100 0L100 100L0 100Z")]
    [DataRow("M0 0L80 50")]
    public void PresetRectangleAndInvalidPathDoNotReserveCurvedEnds(string? path)
    {
        var insets = DockPathInsets.FromPath(path);
        Assert.AreEqual(0d, insets.Leading);
        Assert.AreEqual(0d, insets.Trailing);
        Assert.AreEqual(240, insets.OuterLength(240, double.PositiveInfinity));
    }

    [DataTestMethod]
    [DataRow(1024d, 3, true, false, 656d)]
    [DataRow(1024d, 2, true, false, 656d)]
    [DataRow(1024d, 2, false, false, 832d)]
    [DataRow(1024d, 1, true, false, 1008d)]
    [DataRow(316d, 3, true, false, 100d)]
    [DataRow(892d, 3, true, true, 292d)]
    public void IslandLengthLimitReservesSpaceForNeighboringScrollers(
        double available,
        int count,
        bool centerVisible,
        bool preview,
        double expected)
    {
        Assert.AreEqual(expected, DockGeometry.GetIslandLengthLimit(available, 8, count, centerVisible, preview), Tolerance);
    }

    [TestMethod]
    public void InwardCurveCanHaveAControlPointAcrossTheMidpoint()
    {
        var insets = DockPathInsets.FromPath("M0 0 L100 0 C100 50 45 50 100 100 L0 100 Z");
        Assert.AreEqual(0, insets.Leading, Tolerance);
        Assert.AreEqual(1d / 3, insets.Trailing, Tolerance);
    }

    [DataTestMethod]
    [DataRow(0d, 138d, 186d, true)]
    [DataRow(138d, 138d, 186d, false)]
    [DataRow(-34d, 48d, 186d, false)]
    [DataRow(-0.4d, 48d, 186d, true)]
    [DataRow(48d, 138.4d, 186d, true)]
    [DataRow(48d, 139d, 186d, false)]
    [DataRow(0d, 0d, 186d, false)]
    [DataRow(0d, 48d, 0d, false)]
    public void OverflowIncludesCutOffItemsAtEitherEdge(double start, double length, double viewport, bool visible)
    {
        Assert.AreEqual(visible, DockGeometry.FitsViewport(start, length, viewport));
    }

    [TestMethod]
    public void PinchedPathCannotCollapseTheViewport()
    {
        var insets = DockPathInsets.FromPath("M0 0L100 0L51 50L100 100L0 100L49 50Z");
        Assert.AreEqual(100, insets.ContentLength(300, 36), Tolerance);
        Assert.AreEqual(0, insets.ContentLength(0, 36));
        Assert.AreEqual(300, insets.OuterLength(100, 36), Tolerance);
        Assert.AreEqual(147, insets.MapPosition(0.49, 300, 36), Tolerance);
    }

    [TestMethod]
    public void CustomCurveScalesToTheStrokeInsetAndReplacesThePresetAndSlant()
    {
        const string path = "M 0,0 L 100 0 C 100,62.5 85,100 75,100 L25 100 C15 100 0 65 0 0 Z";
        var contour = DockGeometry.BuildContour(
            202,
            42,
            DockSide.Top,
            DockBandRegion.Start,
            2,
            ThemeDockContourPreset.EdgeIslandSCurve,
            slant: ThemeDockSlantPreset.Trapezoid,
            slantAngle: 30,
            customPath: path);

        Assert.IsTrue(ThemeDockPath.IsValid(path));
        Assert.AreEqual(0, contour.Overflow, Tolerance);
        Assert.AreEqual(4, contour.Segments.Length);
        AssertPoint(contour.Start, 1, 1);
        Assert.AreEqual(DockContourSegmentKind.Line, contour.Segments[0].Kind);
        AssertPoint(contour.Segments[0].End, 201, 1);
        Assert.AreEqual(DockContourSegmentKind.Bezier, contour.Segments[1].Kind);
        AssertPoint(contour.Segments[1].Control1!.Value, 201, 26);
        AssertPoint(contour.Segments[1].Control2!.Value, 171, 41);
        AssertPoint(contour.Segments[1].End, 151, 41);
        AssertPoint(contour.Segments[2].End, 51, 41);
        AssertPoint(contour.Segments[3].End, 1, 1);
    }

    [TestMethod]
    public void CustomCurveFollowsTheScreenEdgeOnEveryDockSide()
    {
        const string path = "M0 0L100 0C100 75 50 100 0 80Z";
        const ThemeDockContourPreset preset = ThemeDockContourPreset.Rectangle;
        var top = DockGeometry.BuildContour(120, 38, DockSide.Top, DockBandRegion.Center, 1, preset, customPath: path);
        var bottom = DockGeometry.BuildContour(120, 38, DockSide.Bottom, DockBandRegion.Center, 1, preset, customPath: path);
        var left = DockGeometry.BuildContour(38, 120, DockSide.Left, DockBandRegion.Center, 1, preset, customPath: path);
        var right = DockGeometry.BuildContour(38, 120, DockSide.Right, DockBandRegion.Center, 1, preset, customPath: path);

        Assert.AreEqual(2, top.Segments.Length);
        AssertMirroredSecondary(top, bottom, 38);
        AssertTransposed(top, left);
        AssertTransposed(bottom, right);
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  \t\r\n")]
    public void BlankCustomPathPreservesTheSelectedPreset(string? path)
    {
        var contour = DockGeometry.BuildContour(
            144, 32, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Tab, customPath: path);

        Assert.IsTrue(ThemeDockPath.IsValid(path));
        Assert.AreEqual(8, contour.Overflow, Tolerance);
        Assert.AreEqual(7, contour.Segments.Length);
    }

    [DataTestMethod]
    [DataRow("M0 0Z")]
    [DataRow("M0 0L100 0Z")]
    [DataRow("M0 0L100 0L0 100")]
    [DataRow("M0 0L100 0L0 100Z L1 2")]
    [DataRow("M0 0L100 0M0 100Z")]
    [DataRow("m0 0l100 0l0 100z")]
    [DataRow("M0 0Q0 50 100 0Z")]
    [DataRow("M0 0C100 0 100 100 0Z")]
    [DataRow("M0 0C100 0 100.1 100 0 100Z")]
    [DataRow("M0 0L-1 0L0 100Z")]
    [DataRow("M0 0LNaN 0L0 100Z")]
    [DataRow("M0 0L10e1 0L0 100Z")]
    [DataRow("M0,,0L100 0L0 100Z")]
    [DataRow("M0 0L10.4.3 0L0 100Z")]
    [DataRow("<Path Data='M0 0 L100 0 L0 100 Z'/>")]
    public void UnsupportedOrMalformedCustomPathsProduceNoPartialOutline(string path)
    {
        Assert.IsFalse(ThemeDockPath.IsValid(path));
        var contour = DockGeometry.BuildContour(
            120, 38, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.Rectangle, customPath: path);
        Assert.AreEqual(0, contour.Segments.Length);
    }

    [TestMethod]
    public void CustomPathLengthAndSegmentLimitsAreInclusive()
    {
        var path = "M0 0" + string.Concat(Enumerable.Repeat("L100 0L0 100", ThemeDockPath.MaximumSegments / 2)) + "Z";
        var padded = path.PadRight(ThemeDockPath.MaximumLength);

        Assert.IsTrue(ThemeDockPath.IsValid(padded));
        Assert.IsFalse(ThemeDockPath.IsValid(padded + " "));
        Assert.IsFalse(ThemeDockPath.IsValid(path.Insert(path.Length - 1, "L0 0")));
    }

    [DataTestMethod]
    [DataRow(0d, 24d)]
    [DataRow(120d, -1d)]
    [DataRow(double.NaN, 24d)]
    [DataRow(120d, double.PositiveInfinity)]
    public void InvalidBoundsProduceNoPath(double width, double height)
    {
        var contour = DockGeometry.BuildContour(
            width, height, DockSide.Top, DockBandRegion.Center, 0, ThemeDockContourPreset.EdgeIslandSCurve);

        Assert.AreEqual(0, contour.Segments.Length);
    }

    [TestMethod]
    public void LayoutBudgetAddsDecorationWithoutChangingContentBounds()
    {
        var budget = DockGeometry.CalculateLayoutBudget(120, 24, 7.2, 0);

        Assert.AreEqual(120, budget.ContentWidth, Tolerance);
        Assert.AreEqual(24, budget.ContentHeight, Tolerance);
        Assert.AreEqual(127.2, budget.OuterWidth, Tolerance);
        Assert.AreEqual(24, budget.OuterHeight, Tolerance);
    }

    private static void AssertCornerRadius(
        Microsoft.UI.Xaml.CornerRadius actual,
        double topLeft,
        double topRight,
        double bottomRight,
        double bottomLeft)
    {
        Assert.AreEqual(topLeft, actual.TopLeft, Tolerance);
        Assert.AreEqual(topRight, actual.TopRight, Tolerance);
        Assert.AreEqual(bottomRight, actual.BottomRight, Tolerance);
        Assert.AreEqual(bottomLeft, actual.BottomLeft, Tolerance);
    }

    private static void AssertMirroredSecondary(DockContour original, DockContour actual, double secondary)
    {
        Assert.AreEqual(original.Segments.Length, actual.Segments.Length);
        AssertPoint(actual.Start, original.Start.X, secondary - original.Start.Y);
        for (var index = 0; index < original.Segments.Length; index++)
        {
            var expected = original.Segments[index];
            var current = actual.Segments[index];
            AssertPoint(current.End, expected.End.X, secondary - expected.End.Y);
            AssertOptionalPoint(current.Control1, expected.Control1, (point) => new(point.X, secondary - point.Y));
            AssertOptionalPoint(current.Control2, expected.Control2, (point) => new(point.X, secondary - point.Y));
        }
    }

    private static void AssertTransposed(DockContour original, DockContour actual)
    {
        Assert.AreEqual(original.Segments.Length, actual.Segments.Length);
        AssertPoint(actual.Start, original.Start.Y, original.Start.X);
        for (var index = 0; index < original.Segments.Length; index++)
        {
            var expected = original.Segments[index];
            var current = actual.Segments[index];
            AssertPoint(current.End, expected.End.Y, expected.End.X);
            AssertOptionalPoint(current.Control1, expected.Control1, (point) => new(point.Y, point.X));
            AssertOptionalPoint(current.Control2, expected.Control2, (point) => new(point.Y, point.X));
        }
    }

    private static void AssertOptionalPoint(
        DockContourPoint? actual,
        DockContourPoint? expected,
        Func<DockContourPoint, DockContourPoint> transform)
    {
        Assert.AreEqual(expected.HasValue, actual.HasValue);
        if (expected.HasValue && actual.HasValue)
        {
            var transformed = transform(expected.Value);
            AssertPoint(actual.Value, transformed.X, transformed.Y);
        }
    }

    private static void AssertPoint(DockContourPoint actual, double x, double y)
    {
        Assert.AreEqual(x, actual.X, Tolerance);
        Assert.AreEqual(y, actual.Y, Tolerance);
    }
}
