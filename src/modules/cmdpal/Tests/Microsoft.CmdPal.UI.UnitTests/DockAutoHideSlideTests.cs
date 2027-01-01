// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class DockAutoHideSlideTests
{
    [TestMethod]
    [DataRow(DockSide.Top, -1920, -1080, 0, -1042, 0, -24)]
    [DataRow(DockSide.Bottom, 0, 994, 1920, 1032, 0, 24)]
    [DataRow(DockSide.Left, 3840, 0, 3926, 1080, -54, 0)]
    [DataRow(DockSide.Right, -86, -1080, 0, 0, 54, 0)]
    public void GetFrame_TranslatesContentAndClipsWithinStationaryWindow(
        DockSide side,
        int left,
        int top,
        int right,
        int bottom,
        int dx,
        int dy)
    {
        var revealed = new RECT { left = left, top = top, right = right, bottom = bottom };

        var (offsetX, offsetY, region) = DockAutoHideSlide.GetFrame(revealed, side, 0.375);

        Assert.AreEqual(dx, offsetX);
        Assert.AreEqual(dy, offsetY);
        Assert.AreEqual(Math.Max(left, left + dx), left + region.left);
        Assert.AreEqual(Math.Max(top, top + dy), top + region.top);
        Assert.AreEqual(Math.Min(right, right + dx), left + region.right);
        Assert.AreEqual(Math.Min(bottom, bottom + dy), top + region.bottom);
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(0.01)]
    [DataRow(0.5)]
    [DataRow(1.0)]
    public void GetFrame_SharedEdgeClipsToEachMonitorsPhysicalPixels(double fraction)
    {
        var primary = new RECT { left = 3754, top = 0, right = 3840, bottom = 2112 };
        var secondary = new RECT { left = 3840, top = 0, right = 4012, bottom = 2064 };

        var right = DockAutoHideSlide.GetFrame(primary, DockSide.Right, fraction);
        var left = DockAutoHideSlide.GetFrame(secondary, DockSide.Left, fraction);

        Assert.AreEqual(3840, primary.left + right.Region.right);
        Assert.AreEqual(3840, secondary.left + left.Region.left);
        Assert.AreEqual(right.OffsetX, right.Region.left);
        Assert.AreEqual(172 + left.OffsetX, left.Region.right);
        Assert.AreEqual((int)Math.Round(86 * fraction), right.Region.right - right.Region.left);
        Assert.AreEqual((int)Math.Round(172 * fraction), left.Region.right - left.Region.left);
    }
}
