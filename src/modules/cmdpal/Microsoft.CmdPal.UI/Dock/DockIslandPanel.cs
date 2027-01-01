// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.Dock;

/// <summary>
/// Reserves the custom outline's ends during measure and arrange so the
/// scrollable band stays inside the same curves that clip the backdrop.
/// </summary>
public sealed partial class DockIslandPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var decoration = (DockSurfaceDecoration)Children[0];
        var content = Children[1];
        var insets = decoration.PathInsets;
        var horizontal = DockGeometry.IsHorizontal(decoration.DockSide);
        var thickness = GetThickness(decoration, availableSize, horizontal);
        decoration.Measure(availableSize);
        content.Measure(horizontal
            ? new Size(insets.ContentLength(availableSize.Width, thickness), availableSize.Height)
            : new Size(availableSize.Width, insets.ContentLength(availableSize.Height, thickness)));

        var desired = content.DesiredSize;
        return new Size(
            Math.Max(decoration.DesiredSize.Width, horizontal ? insets.OuterLength(desired.Width, thickness) : desired.Width),
            Math.Max(decoration.DesiredSize.Height, horizontal ? desired.Height : insets.OuterLength(desired.Height, thickness)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var decoration = (DockSurfaceDecoration)Children[0];
        var insets = decoration.PathInsets;
        var horizontal = DockGeometry.IsHorizontal(decoration.DockSide);
        var thickness = GetThickness(decoration, finalSize, horizontal);
        var length = horizontal ? finalSize.Width : finalSize.Height;
        var start = insets.LeadingLength(length, thickness);
        var viewport = insets.ContentLength(length, thickness);
        decoration.Arrange(new Rect(default, finalSize));
        Children[1].Arrange(horizontal
            ? new Rect(start, 0, viewport, finalSize.Height)
            : new Rect(0, start, finalSize.Width, viewport));
        return finalSize;
    }

    private static double GetThickness(DockSurfaceDecoration decoration, Size size, bool horizontal)
    {
        // The connecting strip occupies the decoration's margin at the display edge.
        var margin = decoration.Margin;
        return Math.Max(0, horizontal ? size.Height - margin.Top - margin.Bottom : size.Width - margin.Left - margin.Right);
    }
}
