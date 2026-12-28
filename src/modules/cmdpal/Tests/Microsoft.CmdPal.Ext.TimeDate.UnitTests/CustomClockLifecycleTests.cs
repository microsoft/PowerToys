// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.CmdPal.Ext.TimeDate.Helpers;
using Microsoft.CmdPal.Ext.TimeDate.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Microsoft.CmdPal.Ext.TimeDate.UnitTests;

[TestClass]
public sealed class CustomClockLifecycleTests
{
    [TestMethod]
    public void RetainedTimeSearchRefreshesOnReturnWithoutChangingTheQuery()
    {
        var path = Path.Combine(Path.GetTempPath(), $"custom-clocks-{Guid.NewGuid()}.json");
        using var updates = new ClockUpdateService(enableTimer: false);
        var settings = new Settings();
        using var search = new TimeDateExtensionPage(settings, new CustomClockManager(path), updates);
        var detail = new CustomClockDetailPage(settings, new CustomClock { TimeZoneId = CustomClock.CurrentTimeZoneId });

        foreach (TimeDateSearchPage page in new TimeDateSearchPage[] { search, detail })
        {
            page.SearchText = "time";
            _ = page.GetItems();
            var notifications = 0;
            page.ItemsChanged += (_, _) => notifications++;

            var first = Guid.NewGuid();
            page.OnPresentationStarted(first, null);
            Assert.AreEqual(1, notifications);
            page.OnPresentationEnded(first);
            page.OnPresentationStarted(Guid.NewGuid(), null);

            Assert.AreEqual(2, notifications);
            Assert.AreEqual("time", page.SearchText);
        }
    }

    [TestMethod]
    [DataRow(unchecked((int)0x800706BA), 1)]
    [DataRow(unchecked((int)0x80010108), 1)]
    [DataRow(unchecked((int)0x80004005), 2)]
    public void ItemsChanged_SubscriberFailureDoesNotStopOtherViews(int hresult, int expectedFailures)
    {
        var path = Path.Combine(Path.GetTempPath(), $"custom-clocks-{Guid.NewGuid()}.json");
        using var updates = new ClockUpdateService(enableTimer: false);
        using var page = new CustomClockListPage(new CustomClockManager(path), new Settings(), updates);
        var visit = Guid.NewGuid();
        var failures = 0;
        var notifications = 0;
        TypedEventHandler<object, IItemsChangedEventArgs> broken = (_, _) =>
        {
            failures++;
            Marshal.ThrowExceptionForHR(hresult);
        };
        page.ItemsChanged += broken;
        page.ItemsChanged += (_, _) => notifications++;

        page.OnPresentationStarted(visit, null);
        page.SearchText = "a";
        page.SearchText = "b";
        page.ItemsChanged -= broken;
        page.SearchText = string.Empty;
        page.OnPresentationEnded(visit);

        Assert.AreEqual(expectedFailures, failures);
        Assert.AreEqual(3, notifications);
    }
}
