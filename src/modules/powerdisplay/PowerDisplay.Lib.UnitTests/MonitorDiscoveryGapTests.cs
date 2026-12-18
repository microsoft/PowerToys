// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Drivers;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Services;
using Monitor = PowerDisplay.Common.Models.Monitor;

namespace PowerDisplay.UnitTests;

[TestClass]
public class MonitorDiscoveryGapTests
{
    [TestMethod]
    public void FindUnresolvedIds_ReturnsMissingActiveDisplays()
    {
        var inventory = new[]
        {
            Display(@"\\?\DISPLAY#ACM1234#4&uid256"),
            Display(@"\\?\DISPLAY#AUS2468#4&uid260"),
        };
        var discovered = new[] { CreateMonitor(@"\\?\DISPLAY#ACM1234#4&uid256") };

        var unresolved = MonitorDiscoveryGap.FindUnresolvedIds(inventory, discovered);

        var expectedMissing = new[] { @"\\?\DISPLAY#AUS2468#4&uid260" };
        CollectionAssert.AreEqual(expectedMissing, unresolved.ToArray());
    }

    [TestMethod]
    public void FindUnresolvedIds_IgnoresBlacklistedDisplays()
    {
        var inventory = new[]
        {
            Display(@"\\?\DISPLAY#ACM1234#4&uid256"),
            Display(@"\\?\DISPLAY#AUS2468#4&uid260"),
        };

        var unresolved = MonitorDiscoveryGap.FindUnresolvedIds(
            inventory,
            Array.Empty<Monitor>(),
            id => id.Contains("AUS2468", StringComparison.OrdinalIgnoreCase));

        var expectedUnblocked = new[] { @"\\?\DISPLAY#ACM1234#4&uid256" };
        CollectionAssert.AreEqual(expectedUnblocked, unresolved.ToArray());
    }

    [TestMethod]
    public void FindUnresolvedIds_ReturnsEmptyWhenAllMatched()
    {
        var path = @"\\?\DISPLAY#ACM1234#4&uid256#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
        var inventory = new[] { Display(path) };
        var discovered = new[] { CreateMonitor(MonitorIdentity.FromDevicePath(path)) };

        var unresolved = MonitorDiscoveryGap.FindUnresolvedIds(inventory, discovered);

        Assert.AreEqual(0, unresolved.Count);
    }

    [TestMethod]
    public void FindUnresolvedIds_DeduplicatesInventoryIds()
    {
        var inventory = new[]
        {
            Display(@"\\?\DISPLAY#ACM1234#4&uid256"),
            Display(@"\\?\DISPLAY#ACM1234#4&uid256#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
        };

        var unresolved = MonitorDiscoveryGap.FindUnresolvedIds(inventory, Array.Empty<Monitor>());

        var expectedDeduped = new[] { @"\\?\DISPLAY#ACM1234#4&uid256" };
        CollectionAssert.AreEqual(expectedDeduped, unresolved.ToArray());
    }

    [TestMethod]
    public void FindUnresolvedIds_ThrowsOnNullArguments()
    {
        Assert.ThrowsException<ArgumentNullException>(() =>
            MonitorDiscoveryGap.FindUnresolvedIds(null!, Array.Empty<Monitor>()));
        Assert.ThrowsException<ArgumentNullException>(() =>
            MonitorDiscoveryGap.FindUnresolvedIds(Array.Empty<MonitorDisplayInfo>(), null!));
    }

    private static MonitorDisplayInfo Display(string devicePath)
    {
        return new MonitorDisplayInfo
        {
            DevicePath = devicePath,
            GdiDeviceName = @"\\.\DISPLAY1",
            FriendlyName = "Test",
            MonitorNumber = 1,
            RefreshRate = 60,
        };
    }

    private static Monitor CreateMonitor(string id)
    {
        return new Monitor
        {
            Id = id,
            Name = id,
        };
    }
}
