// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UI.Extensions;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Peek.UI.UnitTests;

[TestClass]
public sealed class PlacementTests
{
    [TestInitialize]
    public void ResetMonitor()
    {
        PInvoke_PeekUI.Dpi = 96;
        PInvoke_PeekUI.Bounds = new RECT { left = 400, top = 200, right = 1000, bottom = 600 };
        PInvoke_PeekUI.Monitor = new MONITORINFO
        {
            rcMonitor = new RECT { left = -1920, top = 0, right = 0, bottom = 1080 },
            rcWork = new RECT { left = -1920, top = 0, right = 0, bottom = 1040 },
        };
        PInvoke_PeekUI.Placement = default;
        PInvoke_PeekUI.PlacementWrites = 0;
    }

    [TestMethod]
    [DataRow(96u, -1160, 440, 400, 200)]
    [DataRow(144u, -1260, 390, 600, 300)]
    public void FirstPlacementCentersOnForegroundMonitorAndScalesOnce(uint dpi, int x, int y, int width, int height)
    {
        PInvoke_PeekUI.Dpi = dpi;
        new Window { Handle = 1 }.CenterOnMonitor(new HWND(2), 400, 200);
        Assert.AreEqual((x, y, width, height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE), PInvoke_PeekUI.Positioned);
        Assert.AreEqual(0, PInvoke_PeekUI.PlacementWrites, "Do not restore a non-maximized window.");
    }

    [TestMethod]
    public void NavigationKeepsPeekCenterWithinWorkArea()
    {
        PInvoke_PeekUI.Monitor = new MONITORINFO
        {
            rcMonitor = new RECT { right = 1920, bottom = 1080 },
            rcWork = new RECT { left = 50, top = 30, right = 1900, bottom = 1000 },
        };
        new Window { Handle = 1 }.CenterOnMonitor(new HWND(1), 800, 600, keepCenter: true);
        Assert.AreEqual((300, 100, 800, 600, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE), PInvoke_PeekUI.Positioned);
    }

    [TestMethod]
    [DataRow(-500, -500, 50, 30)]
    [DataRow(1900, 1000, 1100, 400)]
    public void NavigationClampsToWorkArea(int left, int top, int expectedLeft, int expectedTop)
    {
        PInvoke_PeekUI.Bounds = new RECT { left = left, top = top, right = left + 600, bottom = top + 400 };
        PInvoke_PeekUI.Monitor = new MONITORINFO
        {
            rcMonitor = new RECT { right = 1920, bottom = 1080 },
            rcWork = new RECT { left = 50, top = 30, right = 1900, bottom = 1000 },
        };
        new Window { Handle = 1 }.CenterOnMonitor(new HWND(1), 800, 600, keepCenter: true);
        Assert.AreEqual((expectedLeft, expectedTop, 800, 600, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE), PInvoke_PeekUI.Positioned);
    }

    [TestMethod]
    public void ReopenOrOtherForegroundDoesNotReusePreviousPeekCenter()
    {
        new Window { Handle = 1 }.CenterOnMonitor(new HWND(2), 400, 200, keepCenter: true);
        Assert.AreEqual((-1160, 440, 400, 200, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE), PInvoke_PeekUI.Positioned);
    }

    [TestMethod]
    public void MissingSizeKeepsPhysicalDimensionsAndRestoresMaximizedWindow()
    {
        PInvoke_PeekUI.Placement = new WINDOWPLACEMENT { showCmd = SHOW_WINDOW_CMD.SW_MAXIMIZE };
        PInvoke_PeekUI.Dpi = 144;
        new Window { Handle = 1 }.CenterOnMonitor(new HWND(2));
        Assert.AreEqual(SHOW_WINDOW_CMD.SW_SHOWNORMAL, PInvoke_PeekUI.Placement.showCmd);
        Assert.AreEqual(1, PInvoke_PeekUI.PlacementWrites);
        Assert.AreEqual((-1260, 340, 600, 400, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE), PInvoke_PeekUI.Positioned);
    }
}
