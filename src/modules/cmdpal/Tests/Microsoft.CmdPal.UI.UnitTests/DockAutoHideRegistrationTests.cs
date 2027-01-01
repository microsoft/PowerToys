// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class DockAutoHideRegistrationTests
{
    private static readonly HWND Window = (HWND)(nint)42;
    private static readonly RECT Monitor = new() { left = -3840, top = -100, right = 0, bottom = 2060 };
    private static readonly RECT Pinned = new() { left = -86, top = -100, right = 0, bottom = 2012 };

    [TestMethod]
    public void TryRecover_OtherAppBarOwnsEdge_KeepsPinnedReservation()
    {
        var shell = new TestShell(PInvoke.ABE_RIGHT, Monitor) { Owner = 1 };
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_RIGHT, Monitor, shell.Send);
        Assert.IsFalse(registration.TryRegister(taskbarConflict: false));

        for (var i = 0; i < 100; i++)
        {
            Assert.IsFalse(registration.TryRecover(false, Pinned));
        }

        shell.Owner = 2;
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.AreEqual(1, shell.Attempts);
        Assert.IsNull(shell.Reservation);
    }

    [TestMethod]
    public void TryRecover_RegistrationRejectedWithoutOwner_DoesNotRetryOnWorkAreaChanges()
    {
        var shell = new TestShell(PInvoke.ABE_RIGHT, Monitor) { Reject = true };
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_RIGHT, Monitor, shell.Send);

        Assert.IsFalse(registration.TryRegister(taskbarConflict: false));
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.AreEqual(1, shell.Attempts);
        Assert.IsNull(shell.Reservation);
    }

    [TestMethod]
    public void TryRecover_OwnerTemporarilyMissing_RejectedRetryNeverReleasesSpace()
    {
        var shell = new TestShell(PInvoke.ABE_RIGHT, Monitor) { Owner = 1 };
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_RIGHT, Monitor, shell.Send);
        Assert.IsFalse(registration.TryRegister(taskbarConflict: false));

        shell.Owner = 0;
        shell.Reject = true;
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.AreEqual(2, shell.Attempts);
        Assert.IsNull(shell.Reservation);

        shell.Owner = 1;
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        shell.Owner = 0;
        shell.Reject = false;
        Assert.IsTrue(registration.TryRecover(false, Pinned));
        Assert.AreEqual(3, shell.Attempts);
        Assert.AreEqual(Pinned with { left = Pinned.right }, shell.Reservation);
    }

    [TestMethod]
    public void Position_FallbackThenRecovery_QueriesFromMonitorBoundsAndStopsReservingSpace()
    {
        var shell = new TestShell(PInvoke.ABE_RIGHT, Monitor) { Owner = 1 };
        var placements = new List<uint>();
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_RIGHT, Monitor, Send);
        var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = Window };

        Assert.IsFalse(registration.TryRegister(taskbarConflict: false));
        Assert.IsTrue(DockAppBar.Position(ref data, Monitor, DockSide.Right, 86, isPinned: true, Send));
        Assert.IsFalse(registration.TryRecover(false, data.rc));
        Assert.IsFalse(DockAppBar.Position(ref data, Monitor, DockSide.Right, 86, isPinned: true, Send));
        Assert.AreEqual(Pinned, data.rc);

        shell.Owner = 0;
        Assert.IsTrue(registration.TryRecover(false, data.rc));
        Assert.IsFalse(DockAppBar.Position(ref data, Monitor, DockSide.Right, 86, isPinned: false, Send));

        Assert.AreEqual(Pinned, data.rc);
        Assert.AreEqual(Pinned with { left = Pinned.right }, shell.Reservation);
        uint[] expected =
        [
            PInvoke.ABM_QUERYPOS, PInvoke.ABM_SETPOS,
            PInvoke.ABM_QUERYPOS, // Same position, so leave the pinned reservation untouched.
            PInvoke.ABM_SETPOS, // Release the pinned reservation after claiming auto-hide.
            PInvoke.ABM_QUERYPOS,
        ];
        CollectionAssert.AreEqual(expected, placements);

        nuint Send(uint message, ref APPBARDATA request)
        {
            if (message == PInvoke.ABM_QUERYPOS)
            {
                placements.Add(message);
                Assert.AreEqual(Monitor with { left = -86 }, request.rc);
                request.rc.bottom = Pinned.bottom;
                return 1;
            }

            if (message == PInvoke.ABM_SETPOS)
            {
                placements.Add(message);
                if (!shell.Registered)
                {
                    Assert.AreEqual(Pinned, request.rc);
                    return 1;
                }
            }

            return shell.Send(message, ref request);
        }
    }

    [TestMethod]
    public void TryRecover_TaskbarReleasesPrimaryEdge_WaitsForOtherAppBar()
    {
        var shell = new TestShell(PInvoke.ABE_BOTTOM, null) { Owner = 1 };
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_BOTTOM, null, shell.Send);

        Assert.IsFalse(registration.TryRegister(taskbarConflict: true));
        Assert.IsFalse(registration.TryRecover(true, Pinned));
        Assert.IsFalse(registration.TryRecover(false, Pinned));
        Assert.AreEqual(0, shell.Attempts);
        Assert.IsNull(shell.Reservation);

        shell.Owner = 0;
        Assert.IsTrue(registration.TryRecover(false, Pinned));
        Assert.AreEqual(1, shell.Attempts);
        Assert.AreEqual(Pinned with { top = Pinned.bottom }, shell.Reservation);
    }

    [TestMethod]
    [DataRow(PInvoke.ABE_LEFT, -86, -100, -86, 2012)]
    [DataRow(PInvoke.ABE_RIGHT, 0, -100, 0, 2012)]
    [DataRow(PInvoke.ABE_TOP, -86, -100, 0, -100)]
    [DataRow(PInvoke.ABE_BOTTOM, -86, 2012, 0, 2012)]
    public void TryRecover_ClaimSucceeds_ReleasesOnlyThePinnedStrip(uint edge, int left, int top, int right, int bottom)
    {
        var shell = new TestShell(edge, Monitor) { Owner = 1 };
        var registration = new DockAutoHideRegistration(Window, edge, Monitor, shell.Send);
        Assert.IsFalse(registration.TryRegister(taskbarConflict: false));

        shell.Owner = 0;
        Assert.IsTrue(registration.TryRecover(false, Pinned));
        Assert.AreEqual(new RECT { left = left, top = top, right = right, bottom = bottom }, shell.Reservation);
        Assert.AreEqual(2, shell.Attempts);
    }

    [TestMethod]
    public void TryRegister_FreeEdge_RegistersAndUnregistersWithoutReservingSpace()
    {
        var shell = new TestShell(PInvoke.ABE_RIGHT, Monitor);
        var registration = new DockAutoHideRegistration(Window, PInvoke.ABE_RIGHT, Monitor, shell.Send);

        Assert.IsTrue(registration.TryRegister(taskbarConflict: false));
        Assert.IsTrue(shell.Registered);
        registration.Unregister();
        Assert.IsFalse(shell.Registered);
        Assert.IsNull(shell.Reservation);
    }

    private sealed class TestShell(uint edge, RECT? monitor)
    {
        internal nuint Owner { get; set; }

        internal bool Reject { get; set; }

        internal int Attempts { get; private set; }

        internal bool Registered { get; private set; }

        internal RECT? Reservation { get; private set; }

        internal nuint Send(uint message, ref APPBARDATA data)
        {
            Assert.AreEqual((uint)Marshal.SizeOf<APPBARDATA>(), data.cbSize);
            Assert.AreEqual(Window, data.hWnd);
            Assert.AreEqual(edge, data.uEdge);

            if (message == PInvoke.ABM_SETPOS)
            {
                Assert.IsTrue(Registered, "The pinned space must be kept until auto-hide succeeds.");
                Reservation = data.rc;
                return 1;
            }

            Assert.AreEqual(monitor.GetValueOrDefault(), data.rc);
            data.rc = default;
            if (message == (monitor.HasValue ? PInvoke.ABM_GETAUTOHIDEBAREX : PInvoke.ABM_GETAUTOHIDEBAR))
            {
                return Owner;
            }

            Assert.AreEqual(monitor.HasValue ? PInvoke.ABM_SETAUTOHIDEBAREX : PInvoke.ABM_SETAUTOHIDEBAR, message);
            if (data.lParam == 0)
            {
                Registered = false;
                return 1;
            }

            Attempts++;
            Registered = !Reject && Owner == 0;
            return Registered ? 1u : 0u;
        }
    }
}
