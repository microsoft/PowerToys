// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.UI.Dock;

internal static class DockAutoHideSlide
{
    internal static (int OffsetX, int OffsetY, RECT Region) GetFrame(RECT revealed, DockSide side, double visibleFraction)
    {
        var width = revealed.right - revealed.left;
        var height = revealed.bottom - revealed.top;
        var thickness = DockGeometry.IsHorizontal(side) ? height : width;
        var hidden = thickness - (int)Math.Round(thickness * Math.Clamp(visibleFraction, 0, 1));
        var (dx, dy) = side switch
        {
            DockSide.Top => (0, -hidden),
            DockSide.Bottom => (0, hidden),
            DockSide.Left => (-hidden, 0),
            DockSide.Right => (hidden, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };

        // The HWND stays at its revealed bounds. Clip to the translated content in window pixels.
        var region = new RECT
        {
            left = Math.Max(0, dx),
            top = Math.Max(0, dy),
            right = width + Math.Min(0, dx),
            bottom = height + Math.Min(0, dy),
        };

        return (dx, dy, region);
    }
}
