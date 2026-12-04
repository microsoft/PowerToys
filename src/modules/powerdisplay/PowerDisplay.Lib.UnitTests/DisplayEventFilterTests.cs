// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public class DisplayEventFilterTests
{
    [TestMethod]
    public void ShouldRescan_DisplayChange()
    {
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmDisplayChange, 0));
        Assert.AreEqual("WM_DISPLAYCHANGE", DisplayEventFilter.Describe(DisplayEventFilter.WmDisplayChange, 0));
    }

    [TestMethod]
    public void ShouldRescan_DeviceArrivalRemoveAndDevNodesChanged()
    {
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDeviceArrival));
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDeviceRemoveComplete));
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDevNodesChanged));
        Assert.IsFalse(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmDeviceChange, 0x0008));
        Assert.AreEqual(
            "WM_DEVICECHANGE (DBT_DEVICEARRIVAL)",
            DisplayEventFilter.Describe(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDeviceArrival));
        Assert.AreEqual(
            "WM_DEVICECHANGE (DBT_DEVICEREMOVECOMPLETE)",
            DisplayEventFilter.Describe(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDeviceRemoveComplete));
        Assert.AreEqual(
            "WM_DEVICECHANGE (DBT_DEVNODES_CHANGED)",
            DisplayEventFilter.Describe(DisplayEventFilter.WmDeviceChange, DisplayEventFilter.DbtDevNodesChanged));
    }

    [TestMethod]
    public void ShouldRescan_SessionConnectAndUnlockOnly()
    {
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmWtsSessionChange, DisplayEventFilter.WtsConsoleConnect));
        Assert.IsTrue(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmWtsSessionChange, DisplayEventFilter.WtsSessionUnlock));
        Assert.IsFalse(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmWtsSessionChange, 0x2)); // WTS_CONSOLE_DISCONNECT
        Assert.IsFalse(DisplayEventFilter.ShouldRescan(DisplayEventFilter.WmWtsSessionChange, 0x7)); // WTS_SESSION_LOCK
        Assert.AreEqual(
            "WM_WTSSESSION_CHANGE (WTS_CONSOLE_CONNECT)",
            DisplayEventFilter.Describe(DisplayEventFilter.WmWtsSessionChange, DisplayEventFilter.WtsConsoleConnect));
        Assert.AreEqual(
            "WM_WTSSESSION_CHANGE (WTS_SESSION_UNLOCK)",
            DisplayEventFilter.Describe(DisplayEventFilter.WmWtsSessionChange, DisplayEventFilter.WtsSessionUnlock));
    }

    [TestMethod]
    public void ShouldRescan_UnknownMessage_IsFalse()
    {
        Assert.IsFalse(DisplayEventFilter.ShouldRescan(0x0001, 0));
        StringAssert.Contains(DisplayEventFilter.Describe(0x0001, 0x2), "message=0x1");
    }
}
