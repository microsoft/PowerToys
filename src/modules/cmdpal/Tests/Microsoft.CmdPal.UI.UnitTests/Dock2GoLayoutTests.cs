// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class Dock2GoLayoutTests
{
    private static readonly Dock2GoLayout DefaultLayout = new(DockSize.Default);
    private static readonly Dock2GoLayout CompactLayout = new(DockSize.Compact);

    [TestMethod]
    [DataRow(0, 6, 0, 6)]
    [DataRow(0, 3, 3, 6)]
    [DataRow(3, 6, 0, 1)]
    [DataRow(3, 3, 3, 1)]
    [DataRow(0, 0, 0, 1)]
    public void GetRevealBandCount_WaitsForTheInitialBatchOnly(int loaded, int resolved, int pending, int expected)
    {
        Assert.AreEqual(expected, Dock2GoLayout.GetRevealBandCount(loaded, resolved, pending));
    }

    [TestMethod]
    [DataRow(1, 0)]
    [DataRow(3, 80)]
    [DataRow(6, 200)]
    [DataRow(21, 200)]
    public void GetBandRevealDelay_StaggersInPinOrderWithABoundedDuration(int count, int lastDelayMs)
    {
        var previous = Dock2GoLayout.GetBandRevealDelay(0, count);
        Assert.AreEqual(TimeSpan.Zero, previous);
        for (var index = 1; index < count; index++)
        {
            var delay = Dock2GoLayout.GetBandRevealDelay(index, count);
            Assert.IsTrue(delay > previous);
            previous = delay;
        }

        Assert.AreEqual(TimeSpan.FromMilliseconds(lastDelayMs), previous);
    }

    [TestMethod]
    [DataRow(132, 3)]
    [DataRow(125, 3)]
    [DataRow(124, 1)]
    [DataRow(78, 1)]
    [DataRow(77, 0)]
    [DataRow(30, 0)]
    public void CountVisibleItems_ReservesOverflowSpaceOnlyWhenNeeded(int availableWidth, int expectedCount)
    {
        Assert.AreEqual(expectedCount, Dock2GoLayout.CountVisibleItems([40, 50, 31], availableWidth, spacing: 2, overflowWidth: 36));
    }

    [TestMethod]
    public void CountVisibleItems_KeepsCommandOrderWhenAMiddleCommandDoesNotFit()
    {
        Assert.AreEqual(1, Dock2GoLayout.CountVisibleItems([40, 120, 35], 116, spacing: 2, overflowWidth: 36));
    }

    [TestMethod]
    public void Pack_CompactBandsWrapUpwardAndKeepTheSameDropTargets()
    {
        var (extent, tiles) = CompactLayout.Pack([70, 120, 40, 170], 220);

        Assert.AreEqual(new Size(220, 72), extent);
        CollectionAssert.AreEqual(
            new[] { new Rect(0, 40, 81, 32), new Rect(89, 40, 131, 32), new Rect(0, 0, 40, 32), new Rect(48, 0, 170, 32) },
            tiles);
        Assert.AreEqual((2, false), Dock2GoLayout.FindDropTarget(tiles, 0, new Point(210, 16), 220, fromRight: true));
    }

    [TestMethod]
    public void Pack_FillsCompletedRowsAndWrapsUpward()
    {
        var (extent, tiles) = DefaultLayout.Pack([70, 120, 40, 170], 220);

        Assert.AreEqual(new Size(220, 104), extent);
        CollectionAssert.AreEqual(
            new[] { new Rect(0, 56, 81, 48), new Rect(89, 56, 131, 48), new Rect(0, 0, 40, 48), new Rect(48, 0, 170, 48) },
            tiles);
    }

    [TestMethod]
    public void Pack_DistributesSpareWidthInEachCompletedRow()
    {
        var (extent, tiles) = DefaultLayout.Pack([30, 50, 50, 25, 30], 100);

        Assert.AreEqual(new Size(100, 160), extent);
        CollectionAssert.AreEqual(
            new[] { new Rect(0, 112, 36, 48), new Rect(44, 112, 56, 48), new Rect(0, 56, 58.5, 48), new Rect(66.5, 56, 33.5, 48), new Rect(0, 0, 30, 48) },
            tiles);
    }

    [TestMethod]
    public void Pack_UsesNaturalWidthsForASingleRow()
    {
        var (extent, tiles) = DefaultLayout.Pack([70, 120], 220);

        Assert.AreEqual(new Size(198, 48), extent);
        CollectionAssert.AreEqual(new[] { new Rect(0, 0, 70, 48), new Rect(78, 0, 120, 48) }, tiles);
    }

    [TestMethod]
    public void AlignTile_StacksFromTheRightWithoutChangingRowsOrWidths()
    {
        var (_, tiles) = DefaultLayout.Pack([70, 120, 40, 170], 220);

        var rightAligned = tiles.Select(tile => Dock2GoLayout.AlignTile(tile, 220, fromRight: true)).ToArray();

        CollectionAssert.AreEqual(
            new[] { new Rect(139, 56, 81, 48), new Rect(0, 56, 131, 48), new Rect(180, 0, 40, 48), new Rect(2, 0, 170, 48) },
            rightAligned);
    }

    [TestMethod]
    [DataRow(false, 0)]
    [DataRow(true, 70)]
    public void GetRowBounds_LeavesSpaceBesideTheShortRow(bool fromRight, int topX)
    {
        var (_, tiles) = DefaultLayout.Pack([30, 50, 50, 25, 30], 100);
        var rows = Dock2GoLayout.GetRowBounds(tiles, 100, fromRight).ToArray();

        CollectionAssert.AreEqual(
            new[] { new Rect(0, 112, 100, 48), new Rect(0, 56, 100, 48), new Rect(topX, 0, 30, 48) },
            rows);
        var clip = new RectInt32(0, 0, 100, 170);
        var shadows = rows.Select(row => Dock2GoLayout.GetShadowBounds(
            new RectInt32((int)row.X, (int)row.Y, (int)row.Width, (int)row.Height), clip, 16));
        var emptyCorner = new Point(fromRight ? 10 : 90, 20);
        Assert.IsFalse(shadows.Any(rect => new Rect(rect.X, rect.Y, rect.Width, rect.Height).Contains(emptyCorner)));
    }

    [TestMethod]
    public void GetRowBounds_UsesNaturalWidthAndExcludesTheGapAboveThePalette()
    {
        var (extent, tiles) = CompactLayout.Pack([42, 30], 200);
        var row = Dock2GoLayout.GetRowBounds(tiles, 200, fromRight: true).Single();

        Assert.AreEqual(new Rect(120, 0, 80, 32), row);
        Assert.AreEqual(extent.Height, row.Bottom);
        Assert.IsFalse(row.Contains(new Point(130, extent.Height + (Dock2GoLayout.Spacing / 2))));
        Assert.IsEmpty(Dock2GoLayout.GetRowBounds([], 200, fromRight: false));
    }

    [TestMethod]
    public void Pack_UsesTheAvailableWidthInsteadOfLimitingTheTileCount()
    {
        var (extent, tiles) = DefaultLayout.Pack([40, 50, 45, 36, 32], 235);

        Assert.AreEqual(new Size(235, 48), extent);
        Assert.AreEqual(new Rect(203, 0, 32, 48), tiles[^1]);
    }

    [TestMethod]
    public void Pack_ClampsAnOversizedTileToTheViewportWidth()
    {
        var (extent, tiles) = DefaultLayout.Pack([400, 60], 200);

        Assert.AreEqual(new Size(200, 104), extent);
        Assert.AreEqual(new Rect(0, 56, 200, 48), tiles[0]);
        Assert.AreEqual(new Rect(0, 0, 60, 48), tiles[1]);
    }

    [TestMethod]
    public void Pack_LeavesAnEmptyPanelWithNoExtent()
    {
        var (extent, tiles) = DefaultLayout.Pack([], 220);

        Assert.AreEqual(new Size(0, 0), extent);
        Assert.AreEqual(0, tiles.Length);
    }

    [TestMethod]
    [DataRow(false, 0, 128, 24, 3, false)]
    [DataRow(false, 0, 160, 24, 3, true)]
    [DataRow(false, 3, 10, 78, 0, false)]
    [DataRow(false, 3, 220, 78, 1, true)]
    [DataRow(true, 0, 92, 24, 3, false)]
    [DataRow(true, 0, 60, 24, 3, true)]
    [DataRow(true, 3, 210, 78, 0, false)]
    [DataRow(true, 3, 0, 78, 1, true)]
    public void FindDropTarget_UsesTheNearestRowAndTheStackingDirection(
        bool fromRight, int source, int x, int y, int index, bool after)
    {
        var (_, tiles) = DefaultLayout.Pack([70, 120, 40, 170], 220);

        Assert.AreEqual((index, after), Dock2GoLayout.FindDropTarget(tiles, source, new Point(x, y), 220, fromRight));
    }

    [TestMethod]
    public void FindDropTarget_IgnoresGapsOnEitherSideOfTheDraggedBand()
    {
        var (_, tiles) = DefaultLayout.Pack([70, 120, 40, 170], 220);

        Assert.IsNull(Dock2GoLayout.FindDropTarget(tiles, 1, new Point(78, 80), 220, fromRight: false));
        Assert.IsNull(Dock2GoLayout.FindDropTarget(tiles, 1, new Point(199, 80), 220, fromRight: false));
    }

    [TestMethod]
    [DataRow(VirtualKey.Left, 0)]
    [DataRow(VirtualKey.Right, 2)]
    [DataRow(VirtualKey.Up, 4)]
    [DataRow(VirtualKey.Down, -1)]
    public void FindDirectionalItem_UsesTheSameRowOrClosestCommandInTheAdjacentRow(VirtualKey key, int expected)
    {
        (int Row, double CenterX)[] commands = [(2, 20), (2, 160), (2, 220), (1, 50), (1, 190), (0, 160)];

        Assert.AreEqual(expected, Dock2GoLayout.FindDirectionalItem(commands, 1, key));
    }

    [TestMethod]
    public void FindDirectionalItem_UsesScreenOrderWhenBandsStackFromTheRight()
    {
        (int Row, double CenterX)[] commands = [(1, 210), (1, 160), (0, 240), (0, 120)];

        Assert.AreEqual(1, Dock2GoLayout.FindDirectionalItem(commands, 0, VirtualKey.Left));
        Assert.AreEqual(-1, Dock2GoLayout.FindDirectionalItem(commands, 0, VirtualKey.Right));
        Assert.AreEqual(2, Dock2GoLayout.FindDirectionalItem(commands, 0, VirtualKey.Up));
        Assert.AreEqual(0, Dock2GoLayout.FindDirectionalItem(commands, 2, VirtualKey.Down));
    }

    [TestMethod]
    public void GetShadowBounds_IncludesRoomForBandShadowsWithinTheWindowClip()
    {
        var clip = new RectInt32(1, 1, 798, 533);
        var content = new RectInt32(650, 16, 134, 48);

        Assert.AreEqual(new RectInt32(634, 1, 165, 79), Dock2GoLayout.GetShadowBounds(content, clip, 16));
        Assert.AreEqual(default, Dock2GoLayout.GetShadowBounds(default, clip, 16));
    }

    [TestMethod]
    public void Place_CompactFitsTwoRowsInTheSpaceOfOneDefaultRowAt125Percent()
    {
        var palette = new RectInt32(80, 140, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 720);

        var (bounds, rows, limit) = CompactLayout.Place(palette, workArea, 3, 1.25);

        Assert.AreEqual(1, DefaultLayout.Place(palette, workArea, 3, 1.25).VisibleRows);
        Assert.AreEqual(2, rows);
        Assert.AreEqual(new RectInt32(80, 40, 800, 580), bounds);
        Assert.AreEqual(palette, Dock2GoLayout.GetPaletteBounds(bounds, 100, 1.25, limit, workArea));
    }

    [TestMethod]
    [DataRow(DockSize.Default)]
    [DataRow(DockSize.Compact)]
    public void Place_ReservesRoomForTheToolbarAndOneRowPerPinWhenSpaceAllows(DockSize size)
    {
        var layout = new Dock2GoLayout(size);
        var palette = new RectInt32(80, 320, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 900);
        var toolbarHeight = 48 + Dock2GoLayout.Spacing;

        var normal = layout.Place(palette, workArea, 3, 1);
        var editing = layout.Place(palette, workArea, 3, 1, isEditing: true);

        Assert.IsTrue(normal.VisibleRows * layout.RowPitch >= toolbarHeight + (3 * layout.RowPitch));
        Assert.AreEqual(normal.Bounds, editing.Bounds);
    }

    [TestMethod]
    [DataRow(DockSize.Default, 0, 1.0)]
    [DataRow(DockSize.Compact, 0, 1.0)]
    [DataRow(DockSize.Default, 3, 1.0)]
    [DataRow(DockSize.Compact, 3, 1.0)]
    [DataRow(DockSize.Default, 3, 1.25)]
    [DataRow(DockSize.Compact, 3, 1.25)]
    public void Place_EditingAtTopEdgeFitsToolbarAndFirstRowThenRestoresPalette(DockSize size, int pins, double scale)
    {
        var layout = new Dock2GoLayout(size);
        var palette = new RectInt32(80, 48, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 600);
        var normal = layout.Place(palette, workArea, pins, scale);
        var original = Dock2GoLayout.GetPaletteBounds(normal.Bounds, (int)(normal.VisibleRows * layout.RowPitch * scale), scale, normal.Limit, workArea);

        var (bounds, rows, limit) = layout.Place(original, workArea, pins, scale, isEditing: true);

        Assert.IsTrue(rows * layout.RowPitch >= 48 + Dock2GoLayout.Spacing + layout.RowPitch);
        Assert.AreEqual(workArea.Y, bounds.Y);
        Assert.IsTrue(bounds.Height <= workArea.Height);
        var restored = Dock2GoLayout.GetPaletteBounds(bounds, (int)(rows * layout.RowPitch * scale), scale, limit, workArea);
        Assert.AreEqual(palette, restored);
        Assert.AreEqual(normal.Bounds, layout.Place(restored, workArea, pins, scale).Bounds);
    }

    [TestMethod]
    public void Place_EditingRespectsAManualMoveAwayFromTheTopEdge()
    {
        var palette = new RectInt32(80, 120, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 900);
        var (bounds, rows, limit) = DefaultLayout.Place(palette, workArea, 3, 1, isEditing: true);

        bounds.Y += 100;
        var dockHeight = rows * DefaultLayout.RowPitch;
        Assert.AreEqual(bounds.Y + dockHeight, Dock2GoLayout.GetPaletteBounds(bounds, dockHeight, 1, limit, workArea).Y);
    }

    [TestMethod]
    public void Place_PreservesPalettePositionAndSizeWhenThereIsSpaceAboveIt()
    {
        var palette = new RectInt32(-1600, 320, 1200, 720);
        var workArea = new RectInt32(-1920, 40, 1920, 1080);

        var (bounds, visibleRows, limit) = DefaultLayout.Place(palette, workArea, 1, 1.5);

        Assert.AreEqual(2, visibleRows);
        Assert.AreEqual(new RectInt32(-1600, 152, 1200, 888), bounds);
        Assert.IsNull(limit);
    }

    [TestMethod]
    public void Place_MovesThePaletteJustFarEnoughToShowOneRowAtTheTopEdge()
    {
        var palette = new RectInt32(80, 48, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 600);

        var (bounds, visibleRows, _) = DefaultLayout.Place(palette, workArea, 3, 1);

        Assert.AreEqual(1, visibleRows);
        Assert.AreEqual(new RectInt32(80, 40, 800, 536), bounds);
    }

    [TestMethod]
    public void Place_ScrollsExtraRowsInsteadOfMovingAnAnchoredPalette()
    {
        var palette = new RectInt32(80, 120, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 720);

        var (bounds, visibleRows, limit) = DefaultLayout.Place(palette, workArea, 3, 1);

        Assert.AreEqual(1, visibleRows);
        Assert.AreEqual(palette, Dock2GoLayout.GetPaletteBounds(bounds, DefaultLayout.RowPitch, 1, limit, workArea));
    }

    [TestMethod]
    public void Place_LeavesThePaletteAtTheTopWhenMovementIsDisabled()
    {
        var palette = new RectInt32(80, 48, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 600);

        var (bounds, visibleRows, limit) = DefaultLayout.Place(palette, workArea, 3, 1, allowMoveDown: false);

        Assert.AreEqual(palette, bounds);
        Assert.AreEqual(0, visibleRows);
        Assert.IsNull(limit);
    }

    [TestMethod]
    [DataRow(DockSize.Default, 48)]
    [DataRow(DockSize.Compact, 48)]
    [DataRow(DockSize.Default, 320)]
    [DataRow(DockSize.Compact, 320)]
    public void Place_LeavesEmptyDockOutOfTheWindowBounds(DockSize size, int y)
    {
        var palette = new RectInt32(80, y, 800, 480);
        var workArea = new RectInt32(0, 40, 1024, 900);

        var (bounds, visibleRows, limit) = new Dock2GoLayout(size).Place(palette, workArea, 0, 1);
        Assert.AreEqual(palette, bounds);
        Assert.AreEqual(0, visibleRows);
        Assert.IsNull(limit);
    }

    [TestMethod]
    [DataRow(1.0, 56)]
    [DataRow(1.25, 70)]
    public void Place_PreservesRequestedPaletteHeightWhenOneRowForcesAClamp(double scale, int rowHeight)
    {
        var workArea = new RectInt32(0, 40, 1200, 1000);
        var palette = new RectInt32(80, 60, 800, 980);

        var (bounds, visibleRows, limit) = DefaultLayout.Place(palette, workArea, 2, scale);

        Assert.AreEqual(1, visibleRows);
        Assert.AreEqual(workArea.Height, bounds.Height);
        Assert.IsNotNull(limit);
        Assert.AreEqual(palette, Dock2GoLayout.GetPaletteBounds(bounds, rowHeight, scale, limit, workArea));

        bounds.Height -= 10;
        Assert.AreEqual(bounds.Height - rowHeight, Dock2GoLayout.GetPaletteBounds(bounds, rowHeight, scale, limit, workArea).Height);
    }

    [TestMethod]
    public void Place_KeepsTheCompactPaletteAnchorWhenTheWindowExtendsPastTheWorkArea()
    {
        var palette = new RectInt32(80, 320, 800, 480);
        var workArea = new RectInt32(0, 0, 1024, 600);

        var (bounds, visibleRows, _) = DefaultLayout.Place(palette, workArea, 2, 1);

        Assert.AreEqual(2, visibleRows);
        Assert.AreEqual(new RectInt32(80, 208, 800, 592), bounds);
    }
}
