// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.UI.Dock;

internal static class DockAutoHideRevealArea
{
    private const int HitTestMarginPixels = 1;

    internal static Rectangle GetBounds(RECT dock, RECT monitor, DockSide side)
    {
        // Include the area reserved outside the dock on this edge (for example, the taskbar).
        var area = side switch
        {
            DockSide.Top => Rectangle.FromLTRB(dock.left, monitor.top, dock.right, dock.top + HitTestMarginPixels + 1),
            DockSide.Bottom => Rectangle.FromLTRB(dock.left, dock.bottom - HitTestMarginPixels, dock.right, monitor.bottom),
            DockSide.Left => Rectangle.FromLTRB(monitor.left, dock.top, dock.left + HitTestMarginPixels + 1, dock.bottom),
            DockSide.Right => Rectangle.FromLTRB(dock.right - HitTestMarginPixels, dock.top, monitor.right, dock.bottom),
            _ => Rectangle.Empty,
        };

        return Rectangle.Intersect(area, Rectangle.FromLTRB(monitor.left, monitor.top, monitor.right, monitor.bottom));
    }
}
