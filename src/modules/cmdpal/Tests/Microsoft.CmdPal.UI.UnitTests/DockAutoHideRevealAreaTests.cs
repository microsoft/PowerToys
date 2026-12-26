// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Win32.Foundation;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class DockAutoHideRevealAreaTests
{
    [TestMethod]
    [DataRow(DockSide.Top, -100, -60, 0, -40, -50, -100, -50, -59, -50, -58, -50, -101)]
    [DataRow(DockSide.Bottom, -100, -60, 0, -40, -50, -1, -50, -41, -50, -42, -50, 0)]
    [DataRow(DockSide.Left, -60, -100, -40, 0, -100, -50, -59, -50, -58, -50, -101, -50)]
    [DataRow(DockSide.Right, -60, -100, -40, 0, -1, -50, -41, -50, -42, -50, 0, -50)]
    public void GetBounds_IncludesTaskbarAndDockEdgeButNotOtherMonitorOrDockInterior(
        DockSide side,
        int left,
        int top,
        int right,
        int bottom,
        int taskbarX,
        int taskbarY,
        int edgeX,
        int edgeY,
        int interiorX,
        int interiorY,
        int adjacentMonitorX,
        int adjacentMonitorY)
    {
        var monitor = new RECT { left = -100, top = -100, right = 0, bottom = 0 };
        var dock = new RECT { left = left, top = top, right = right, bottom = bottom };

        var area = DockAutoHideRevealArea.GetBounds(dock, monitor, side);

        Assert.IsTrue(area.Contains(taskbarX, taskbarY), "The taskbar should still activate the dock.");
        Assert.IsTrue(area.Contains(edgeX, edgeY), "The dock edge should still activate the dock.");
        Assert.IsFalse(area.Contains(interiorX, interiorY), "The rest of the dock should not activate it.");
        Assert.IsFalse(area.Contains(adjacentMonitorX, adjacentMonitorY), "The next monitor should not activate the dock.");
    }

    [TestMethod]
    public void GetBounds_BottomWithoutTaskbarActivatesAtLastScreenPixel()
    {
        var monitor = new RECT { left = 0, top = 0, right = 1920, bottom = 1080 };
        var dock = new RECT { left = 0, top = 1040, right = 1920, bottom = 1080 };

        var area = DockAutoHideRevealArea.GetBounds(dock, monitor, DockSide.Bottom);

        Assert.IsTrue(area.Contains(960, 1079));
        Assert.IsFalse(area.Contains(960, 1078));
        Assert.IsFalse(area.Contains(960, 1080));
    }

    [TestMethod]
    public void GetBounds_RightDockClampedToWorkAreaExcludesBottomTaskbarCorner()
    {
        var monitor = new RECT { left = 0, top = 0, right = 1920, bottom = 1080 };
        var workArea = new RECT { left = 0, top = 0, right = 1920, bottom = 1032 };
        var dock = DockAutoHideRevealArea.GetDockRect(monitor, workArea, DockSide.Right, thicknessPixels: 60, isAutoHide: true);

        Assert.AreEqual(workArea.bottom, dock.bottom);

        var area = DockAutoHideRevealArea.GetBounds(dock, monitor, DockSide.Right);

        Assert.IsTrue(area.Contains(1919, 500));
        Assert.IsFalse(area.Contains(1919, 1079));
        Assert.IsFalse(area.Contains(1919, 1032));
    }
}
