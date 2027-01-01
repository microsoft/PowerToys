// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Microsoft.CmdPal.UI.Dock;

internal static class DockAppBar
{
    internal delegate nuint SendAppBarMessage(uint message, ref APPBARDATA data);

    internal static bool Position(ref APPBARDATA data, RECT monitorBounds, DockSide side, int thicknessPixels, bool isPinned, SendAppBarMessage sendMessage)
    {
        var previousEdge = data.uEdge;
        var previousBounds = data.rc;

        // Start from the full monitor every time. The work area can already exclude our own pinned reservation.
        data.uEdge = DockSettingsToViews.GetAppBarEdge(side);
        data.rc = ApplyDockThickness(monitorBounds, data.uEdge, thicknessPixels);
        _ = sendMessage(PInvoke.ABM_QUERYPOS, ref data);

        // The Shell can move the outer edge past the inner edge. Restore the thickness from the adjusted edge.
        data.rc = ApplyDockThickness(data.rc, data.uEdge, thicknessPixels);
        if (previousEdge == data.uEdge && previousBounds.Equals(data.rc))
        {
            // Reapplying an unchanged reservation can trigger another round of appbar notifications.
            return false;
        }

        if (isPinned)
        {
            _ = sendMessage(PInvoke.ABM_SETPOS, ref data);
        }

        return previousEdge != data.uEdge || !previousBounds.Equals(data.rc);
    }

    internal static RECT ApplyDockThickness(RECT bounds, uint edge, int thicknessPixels) => edge switch
    {
        PInvoke.ABE_TOP => bounds with { bottom = bounds.top + thicknessPixels },
        PInvoke.ABE_BOTTOM => bounds with { top = bounds.bottom - thicknessPixels },
        PInvoke.ABE_LEFT => bounds with { right = bounds.left + thicknessPixels },
        PInvoke.ABE_RIGHT => bounds with { left = bounds.right - thicknessPixels },
        _ => throw new ArgumentOutOfRangeException(nameof(edge)),
    };
}
