// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class Dock2GoPanel : Panel
{
    private Rect[] _tiles = [];
    private bool _stackFromRight;

    internal IReadOnlyList<UIElement> Tiles { get; private set; } = [];

    internal Size Extent { get; private set; }

    internal Dock2GoLayout BandLayout { get; private set; }

    internal void SetBandLayout(Dock2GoLayout layout)
    {
        BandLayout = layout;
        InvalidateMeasure();
    }

    internal bool StackFromRight
    {
        get => _stackFromRight;
        set
        {
            if (_stackFromRight != value)
            {
                _stackFromRight = value;
                InvalidateArrange();
                ExtentChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    internal bool AlignFromRight => StackFromRight != (FlowDirection == FlowDirection.RightToLeft);

    internal event EventHandler? ExtentChanged;

    internal IEnumerable<Rect> GetRowBounds()
    {
        return Dock2GoLayout.GetRowBounds(_tiles, ActualWidth, AlignFromRight);
    }

    internal void UpdateTileOrder(IReadOnlyList<UIElement> tiles)
    {
        Tiles = tiles;
        InvalidateMeasure();
    }

    internal int GetTileAt(Point point)
    {
        return Array.FindIndex(_tiles, tile => Dock2GoLayout.AlignTile(tile, ActualWidth, AlignFromRight).Contains(point));
    }

    internal (int Index, bool After, Rect Bounds)? FindDropTarget(int sourceIndex, Point point)
    {
        if (new Rect(0, 0, ActualWidth, ActualHeight).Contains(point) &&
            Dock2GoLayout.FindDropTarget(_tiles, sourceIndex, point, ActualWidth, AlignFromRight) is { } target)
        {
            return (target.Index, target.After, Dock2GoLayout.AlignTile(_tiles[target.Index], ActualWidth, AlignFromRight));
        }

        return null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var tileConstraint = new Size(availableSize.Width, BandLayout.TileHeight);
        var widths = new double[Tiles.Count];
        for (var index = 0; index < widths.Length; index++)
        {
            var tile = Tiles[index];
            tile.Measure(tileConstraint);
            widths[index] = tile.DesiredSize.Width;
        }

        var (extent, tiles) = BandLayout.Pack(widths, availableSize.Width);

        // The last row can change width without changing the overall panel extent.
        if (!Extent.Equals(extent) || !_tiles.AsSpan().SequenceEqual(tiles))
        {
            _tiles = tiles;
            Extent = extent;
            ExtentChanged?.Invoke(this, EventArgs.Empty);
        }

        return extent;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var alignFromRight = AlignFromRight;
        for (var index = 0; index < _tiles.Length; index++)
        {
            Tiles[index].Arrange(Dock2GoLayout.AlignTile(_tiles[index], finalSize.Width, alignFromRight));
        }

        return finalSize;
    }
}
