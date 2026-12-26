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

    internal static RECT GetDockRect(RECT monitorBounds, RECT monitorWorkArea, DockSide side, int thicknessPixels, bool isAutoHide)
    {
        // In auto-hide mode, use the full work area so the dock and its reveal area stay
        // clear of the taskbar on both the dock's own edge and perpendicular edges
        // (for example, the bottom-right Windows "Show Desktop" corner).
        var area = isAutoHide ? monitorWorkArea : monitorBounds;

        return side switch
        {
            DockSide.Top => new RECT { left = area.left, top = area.top, right = area.right, bottom = area.top + thicknessPixels },
            DockSide.Bottom => new RECT { left = area.left, top = area.bottom - thicknessPixels, right = area.right, bottom = area.bottom },
            DockSide.Left => new RECT { left = area.left, top = area.top, right = area.left + thicknessPixels, bottom = area.bottom },
            DockSide.Right => new RECT { left = area.right - thicknessPixels, top = area.top, right = area.right, bottom = area.bottom },
            _ => default,
        };
    }
}
