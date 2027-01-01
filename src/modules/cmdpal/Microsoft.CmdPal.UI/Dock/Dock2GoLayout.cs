// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace Microsoft.CmdPal.UI.Dock;

internal readonly record struct Dock2GoLayout(DockSize BandSize)
{
    public const int Spacing = 8;

    public bool IsCompact => BandSize == DockSize.Compact;

    public int TileHeight => IsCompact ? 32 : 48;

    public int ItemHeight => IsCompact ? 24 : 36;

    public int ItemMinWidth => IsCompact ? 28 : 36;

    public int RowPitch => TileHeight + Spacing;

    // The 48 DIP edit toolbar and its gap need two rows at compact size.
    private int ToolbarRows => IsCompact ? 2 : 1;

    // Reuse a loaded layout immediately. On first load, nested commands can still be resolving.
    public static int GetRevealBandCount(int loadedBands, int resolvedBands, int pendingPins)
    {
        return loadedBands > 0 ? 1 : Math.Max(1, resolvedBands + pendingPins);
    }

    // Keep the first band immediate and start the last within 200 ms, even across several rows.
    public static TimeSpan GetBandRevealDelay(int index, int count)
    {
        return TimeSpan.FromMilliseconds(index * Math.Min(40, 200.0 / Math.Max(1, count - 1)));
    }

    public static double GetItemStripWidth(IReadOnlyList<double> itemWidths, double spacing)
    {
        return itemWidths.Sum() + (Math.Max(0, itemWidths.Count - 1) * spacing);
    }

    public static int CountVisibleItems(IReadOnlyList<double> itemWidths, double availableWidth, double spacing, double overflowWidth)
    {
        if (GetItemStripWidth(itemWidths, spacing) <= availableWidth)
        {
            return itemWidths.Count;
        }

        var spaceLeft = availableWidth - overflowWidth;
        var count = 0;
        foreach (var width in itemWidths)
        {
            spaceLeft -= width + spacing;
            if (spaceLeft < 0)
            {
                break;
            }

            count++;
        }

        return count;
    }

    public (Size Extent, Rect[] Tiles) Pack(IReadOnlyList<double> desiredWidths, double availableWidth)
    {
        if (desiredWidths.Count == 0 || availableWidth <= 0)
        {
            return (default, []);
        }

        var tiles = new Rect[desiredWidths.Count];
        double rowWidth = 0;
        double y = 0;
        var rowStart = 0;
        for (var index = 0; index < tiles.Length; index++)
        {
            var width = Math.Min(desiredWidths[index], availableWidth);
            var x = index == rowStart ? 0 : rowWidth + Spacing;
            if (x + width > availableWidth)
            {
                var extraWidth = (availableWidth - rowWidth) / (index - rowStart);
                for (var tileIndex = rowStart; tileIndex < index; tileIndex++)
                {
                    tiles[tileIndex].X += (tileIndex - rowStart) * extraWidth;
                    tiles[tileIndex].Width += extraWidth;
                }

                rowStart = index;
                x = 0;
                y += RowPitch;
            }

            tiles[index] = new Rect(x, y, width, TileHeight);
            rowWidth = x + width;
        }

        // Keep the first row next to the palette and build each additional row above it.
        for (var index = 0; index < tiles.Length; index++)
        {
            tiles[index].Y = y - tiles[index].Y;
        }

        var extentWidth = rowStart == 0 ? rowWidth : availableWidth;
        return (new Size(extentWidth, y + TileHeight), tiles);
    }

    public static Rect AlignTile(Rect tile, double availableWidth, bool fromRight)
    {
        return fromRight ? new Rect(availableWidth - (tile.X + tile.Width), tile.Y, tile.Width, tile.Height) : tile;
    }

    public static IEnumerable<Rect> GetRowBounds(IReadOnlyList<Rect> tiles, double availableWidth, bool fromRight)
    {
        // Pack starts each row at zero. Its final tile includes all the space distributed across that row.
        for (var index = 0; index < tiles.Count; index++)
        {
            var tile = tiles[index];
            if (index + 1 == tiles.Count || tiles[index + 1].Y != tile.Y)
            {
                yield return AlignTile(new Rect(0, tile.Y, tile.Right, tile.Height), availableWidth, fromRight);
            }
        }
    }

    public static (int Index, bool After)? FindDropTarget(
        IReadOnlyList<Rect> tiles,
        int sourceIndex,
        Point point,
        double width,
        bool fromRight)
    {
        if (tiles.Count == 0)
        {
            return null;
        }

        var stackX = fromRight ? width - point.X : point.X;
        var row = tiles.MinBy(tile => Math.Abs(tile.Y + (tile.Height / 2) - point.Y)).Y;
        var targetIndex = 0;
        for (var index = 0; index < tiles.Count; index++)
        {
            var tile = tiles[index];
            if (tile.Y == row)
            {
                targetIndex = index;
                if (stackX < tile.X + (tile.Width / 2))
                {
                    break;
                }
            }
        }

        var target = tiles[targetIndex];
        var after = stackX >= target.X + (target.Width / 2);
        var gap = targetIndex + (after ? 1 : 0);
        return gap == sourceIndex || gap == sourceIndex + 1 ? null : (targetIndex, after);
    }

    public static RectInt32 GetShadowBounds(RectInt32 content, RectInt32 clip, int padding)
    {
        if (content.Width <= 0 || content.Height <= 0)
        {
            return default;
        }

        var left = Math.Max(clip.X, content.X - padding);
        var top = Math.Max(clip.Y, content.Y - padding);
        var right = Math.Min(clip.X + clip.Width, content.X + content.Width + padding);
        var bottom = Math.Min(clip.Y + clip.Height, content.Y + content.Height + padding);
        return new RectInt32(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static int FindDirectionalItem(IReadOnlyList<(int Row, double CenterX)> items, int fromIndex, VirtualKey key)
    {
        var origin = items[fromIndex];
        var step = key is VirtualKey.Left or VirtualKey.Up ? -1 : 1;
        var horizontal = key is VirtualKey.Left or VirtualKey.Right;
        var bestIndex = -1;
        var bestDistance = double.PositiveInfinity;
        var bestOffset = double.PositiveInfinity;

        for (var index = 0; index < items.Count; index++)
        {
            var rowDelta = items[index].Row - origin.Row;
            var xDelta = items[index].CenterX - origin.CenterX;
            var distance = (horizontal ? xDelta : rowDelta) * step;
            var offset = horizontal ? 0 : Math.Abs(xDelta);
            if (distance > 0 && (!horizontal || rowDelta == 0) &&
                (distance < bestDistance || (distance == bestDistance && offset < bestOffset)))
            {
                bestIndex = index;
                bestDistance = distance;
                bestOffset = offset;
            }
        }

        return bestIndex;
    }

    public (RectInt32 Bounds, int VisibleRows, PlacementLimit? Limit) Place(
        RectInt32 paletteBounds, RectInt32 workArea, int pinCount, double scale, bool allowMoveDown = true, bool isEditing = false)
    {
        var rowPitchPx = RowPitch * scale;
        if ((pinCount == 0 && !isEditing) || workArea.Height <= rowPitchPx)
        {
            return (paletteBounds, 0, null);
        }

        // Keep the palette anchored when possible. Only the bands scroll, so the editor
        // needs a full row below its toolbar even before the first pin is added.
        var requestedRows = Math.Max(1, pinCount) + ToolbarRows;
        var minimumRows = isEditing ? ToolbarRows + 1 : 1;
        var rowsThatFit = (int)Math.Floor((workArea.Height - paletteBounds.Height) / rowPitchPx);
        var rowsAbovePalette = (int)Math.Floor((paletteBounds.Y - workArea.Y) / rowPitchPx);
        var visibleRows = Math.Min(requestedRows, Math.Max(allowMoveDown ? minimumRows : 0, Math.Min(rowsThatFit, rowsAbovePalette)));
        if (visibleRows == 0)
        {
            return (paletteBounds, 0, null);
        }

        var dockHeight = (int)Math.Round(visibleRows * rowPitchPx);
        var requestedWindowHeight = paletteBounds.Height + dockHeight;
        var height = Math.Min(requestedWindowHeight, workArea.Height);

        // The invisible lower portion of a compact palette can already extend past the work area.
        var bottom = Math.Max(workArea.Y + workArea.Height, paletteBounds.Y + paletteBounds.Height);
        var top = Math.Clamp(paletteBounds.Y - dockHeight, workArea.Y, bottom - height);
        var shift = top + dockHeight - paletteBounds.Y;
        PlacementLimit? limit = height < requestedWindowHeight || shift > 0 ? new(height, paletteBounds.Height, scale, shift) : null;

        return (new RectInt32(paletteBounds.X, top, paletteBounds.Width, height), visibleRows, limit);
    }

    public static RectInt32 GetPaletteBounds(
        RectInt32 windowBounds, int dockHeight, double scale, PlacementLimit? limit, RectInt32? workArea)
    {
        var palette = new RectInt32(windowBounds.X, windowBounds.Y + dockHeight, windowBounds.Width, windowBounds.Height - dockHeight);
        if (limit is { } placement && placement.GetRequestedHeight(windowBounds.Height, scale) is int requestedHeight)
        {
            palette.Height = requestedHeight;
            if (workArea is { } area)
            {
                // Undo a forced shift at the top edge unless the user moved the window.
                if (windowBounds.Y == area.Y)
                {
                    palette.Y -= (int)Math.Round(placement.Shift * scale / placement.Scale);
                }

                palette.Y = Math.Clamp(palette.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - palette.Height));
            }
        }

        return palette;
    }

    internal readonly record struct PlacementLimit(int WindowHeight, int PaletteHeight, double Scale, int Shift)
    {
        internal int? GetRequestedHeight(int currentWindowHeight, double currentScale)
        {
            var ratio = currentScale / Scale;
            return currentWindowHeight == (int)Math.Round(WindowHeight * ratio)
                ? (int)Math.Round(PaletteHeight * ratio)
                : null;
        }
    }
}
