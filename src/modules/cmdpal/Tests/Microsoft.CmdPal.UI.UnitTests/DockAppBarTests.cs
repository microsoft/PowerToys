// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class DockAppBarTests
{
    [TestMethod]
    [DataRow(DockSide.Left, 0, 0)]
    [DataRow(DockSide.Right, 3754, 3839)]
    public void Position_AutoHideUpdatesDockAndRevealAreaWhenBottomTaskbarChanges(DockSide side, int left, int edgeX)
    {
        var monitor = new RECT { right = 3840, bottom = 2160 };
        var proposed = monitor with { left = left, right = left + 86 };
        var availableBottom = monitor.bottom;
        APPBARDATA data = default;

        AssertFullHeight();

        // The taskbar appears without changing the monitor bounds or the dock's edge.
        availableBottom = 2112;
        Assert.IsTrue(DockAppBar.Position(ref data, monitor, side, 86, isPinned: false, Send));
        Assert.AreEqual(proposed with { bottom = 2112 }, data.rc);
        var trigger = DockAutoHideRevealArea.GetBounds(data.rc, monitor, side);
        Assert.IsTrue(trigger.Contains(edgeX, 2111));
        Assert.IsFalse(trigger.Contains(edgeX, 2112));
        Assert.IsFalse(trigger.Contains(edgeX, 2159));

        availableBottom = monitor.bottom;
        AssertFullHeight();

        void AssertFullHeight()
        {
            Assert.IsTrue(DockAppBar.Position(ref data, monitor, side, 86, isPinned: false, Send));
            Assert.AreEqual(proposed, data.rc);
            Assert.IsTrue(DockAutoHideRevealArea.GetBounds(data.rc, monitor, side).Contains(edgeX, 2159));
        }

        nuint Send(uint message, ref APPBARDATA request)
        {
            Assert.AreEqual(PInvoke.ABM_QUERYPOS, message);
            Assert.AreEqual(side == DockSide.Left ? PInvoke.ABE_LEFT : PInvoke.ABE_RIGHT, request.uEdge);
            Assert.AreEqual(proposed, request.rc);
            request.rc.bottom = availableBottom;
            return 1;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Position_RestoresThicknessAfterQueryAndReservesSpaceOnlyWhenPinned(bool isPinned)
    {
        var monitor = new RECT { left = -1920, top = -1080 };
        var data = new APPBARDATA { rc = monitor with { bottom = -86 } };
        var messages = new List<uint>();

        Assert.IsTrue(DockAppBar.Position(ref data, monitor, DockSide.Bottom, 38, isPinned, Send));

        uint[] expected = isPinned ? [PInvoke.ABM_QUERYPOS, PInvoke.ABM_SETPOS] : [PInvoke.ABM_QUERYPOS];
        CollectionAssert.AreEqual(expected, messages);
        Assert.AreEqual(monitor with { left = isPinned ? -1900 : -1920, top = -86, bottom = -48 }, data.rc);

        nuint Send(uint message, ref APPBARDATA request)
        {
            messages.Add(message);
            Assert.AreEqual(PInvoke.ABE_BOTTOM, request.uEdge);
            if (message == PInvoke.ABM_QUERYPOS)
            {
                Assert.AreEqual(monitor with { top = -38 }, request.rc);

                // The taskbar is taller than the dock. The Shell adjusts only the bottom edge.
                request.rc.bottom = -48;
            }
            else
            {
                Assert.AreEqual(monitor with { top = -86, bottom = -48 }, request.rc);
                request.rc.left = -1900;
            }

            return 1;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Position_RepeatedNotifications_QueryEveryTimeAndReserveOnlyWhenBoundsChange(bool isPinned)
    {
        var monitor = new RECT { left = 1920, right = 4480, bottom = 1440 };
        APPBARDATA data = default;
        var bottom = 1392;
        var queries = 0;
        var reservations = 0;

        Assert.IsTrue(DockAppBar.Position(ref data, monitor, DockSide.Right, 86, isPinned, Send));
        for (var i = 0; i < 100; i++)
        {
            Assert.IsFalse(DockAppBar.Position(ref data, monitor, DockSide.Right, 86, isPinned, Send));
        }

        Assert.AreEqual(isPinned ? 1 : 0, reservations);
        bottom = monitor.bottom;
        Assert.IsTrue(DockAppBar.Position(ref data, monitor, DockSide.Right, 86, isPinned, Send));
        Assert.AreEqual(monitor with { left = 4394 }, data.rc);
        Assert.AreEqual(102, queries);
        Assert.AreEqual(isPinned ? 2 : 0, reservations);

        nuint Send(uint message, ref APPBARDATA request)
        {
            if (message == PInvoke.ABM_QUERYPOS)
            {
                queries++;
                Assert.AreEqual(monitor with { left = 4394 }, request.rc);
                request.rc.bottom = bottom;
            }
            else
            {
                Assert.AreEqual(PInvoke.ABM_SETPOS, message);
                reservations++;
            }

            return 1;
        }
    }

    [TestMethod]
    public void Position_EdgeChangesWithIdenticalBounds_UpdatesPinnedReservation()
    {
        var monitor = new RECT { right = 86, bottom = 1080 };
        var data = new APPBARDATA { uEdge = PInvoke.ABE_LEFT, rc = monitor };
        var messages = new List<uint>();

        Assert.IsTrue(DockAppBar.Position(ref data, monitor, DockSide.Right, 86, isPinned: true, Send));
        Assert.AreEqual(monitor, data.rc);
        CollectionAssert.AreEqual(new uint[] { PInvoke.ABM_QUERYPOS, PInvoke.ABM_SETPOS }, messages);

        nuint Send(uint message, ref APPBARDATA request)
        {
            Assert.AreEqual(PInvoke.ABE_RIGHT, request.uEdge);
            messages.Add(message);
            return 1;
        }
    }
}
