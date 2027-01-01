// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;

using Awake.Core;
using Awake.Core.Models;
using Awake.Core.Native.User32;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class FlyoutPagesTests
{
    [TestMethod]
    public void MainPage_ItemsLieSideBySide() => AssertItemsLieSideBySide([.. FlyoutPages.GetMainPage()]);

    [TestMethod]
    public void MainPage_ShortTextsTakeOneLine()
    {
        using Style style = new(1);
        Assert.AreEqual(FlyoutPages.GetHeight() - 16, FlyoutPages.GetHeight(style));
    }

    [TestMethod]
    public void DurationPage_ItemsLieSideBySide() => AssertItemsLieSideBySide([.. GetDurationPage(1)]);

    [TestMethod]
    public void TimeOfDayPage_ItemsLieSideBySide() => AssertItemsLieSideBySide([.. FlyoutPages.GetTimeOfDayPage(TimeWheel.GetForTimeOfDay(), TimeSpan.Zero, FlyoutPages.GetHeight())]);

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(1, true)]
    public void DurationPage_StartsOnlyWhatTakesTime(int minutes, bool expected) =>
        Assert.AreEqual(expected, GetDurationPage(minutes).Single(item => item.Look == FlyoutLook.AccentButton).IsEnabled);

    [TestMethod]
    [DataRow(1)]
    [DataRow(50)]
    public void AppsPage_ItemsLieSideBySide(int count) => AssertItemsLieSideBySide([.. FlyoutPages.GetAppsPage(GetApps(count), 0, FlyoutPages.GetHeight())]);

    [TestMethod]
    public void AppsPage_OffersMoreWhenNotAllFit()
    {
        int count = FlyoutPages.GetAppsPerPage(FlyoutPages.GetHeight());

        Assert.AreEqual((count, "App 0", false), Show(count, 0));
        Assert.AreEqual((count, "App 0", true), Show(count + 2, 0));
        Assert.AreEqual((2, $"App {count}", true), Show(count + 2, count));

        static (int Count, string First, bool HasMore) Show(int count, int first)
        {
            FlyoutItem[] items = [.. FlyoutPages.GetAppsPage(GetApps(count), first, FlyoutPages.GetHeight())];
            FlyoutItem[] apps = [.. items.Where(item => item.Command >= FlyoutPages.FirstApp)];
            return (apps.Length, apps[0].Text, items.Any(item => item.Command == FlyoutPages.ShowMoreApps));
        }
    }

    [TestMethod]
    [DataRow(1, 400)]
    [DataRow(0.5, 288)]
    [DataRow(0, 70)]
    [DataRow(-0.1, 70)]
    public void GetLight_GoesWithTheTime(double share, float expected) => Assert.AreEqual(expected, FlyoutPages.GetLight(share));

    [TestMethod]
    public void DescribeEnd_NamesTheDayUnlessItIsToday()
    {
        DateTime end = DateTime.Today.AddHours(18);

        Assert.AreEqual($"Until {end:t}", FlyoutPages.DescribeEnd(end, AwakeEndAction.NONE));
        Assert.AreEqual($"Until {end.AddDays(6):ddd} {end:t}", FlyoutPages.DescribeEnd(end.AddDays(6), AwakeEndAction.NONE));
        Assert.AreEqual($"Until {end.AddDays(7):M}, {end:t}", FlyoutPages.DescribeEnd(end.AddDays(7), AwakeEndAction.NONE));
    }

    [TestMethod]
    [DataRow("30 minutes", "30", "minutes")]
    [DataRow("2\u00A0hours", "2", "hours")]
    [DataRow("30min", "30", "min")]
    [DataRow("1 hour 30 minutes", "", "1 hour 30 minutes")]
    [DataRow("Long meeting", "", "Long meeting")]
    public void SplitNumber_KnowsANumberWithItsUnit(string text, string number, string unit) =>
        Assert.AreEqual((number, unit), FlyoutPages.SplitNumber(text));

    private static IEnumerable<FlyoutItem> GetDurationPage(int minutes) => FlyoutPages.GetDurationPage(TimeWheel.ForDuration, TimeSpan.FromMinutes(minutes), FlyoutPages.GetHeight());

    private static RunningApp[] GetApps(int count) => [.. Enumerable.Range(0, count).Select(index => new RunningApp(0, $"App {index}", string.Empty, string.Empty, 0, 0))];

    // The first page decides how large the flyout is.
    private static void AssertItemsLieSideBySide(FlyoutItem[] items)
    {
        int height = FlyoutPages.GetMainPage().Max(item => item.Area.Bottom);

        foreach (FlyoutItem item in items)
        {
            Assert.IsTrue(item.Area.Left >= 0 && item.Area.Right <= FlyoutPages.Width && item.Area.Bottom <= height, $"{item.Text} does not fit.");
            Assert.IsFalse(items.Any(other => other != item && Overlap(other.Area, item.Area)), $"{item.Text} overlaps with something else.");
        }

        static bool Overlap(Rect one, Rect other) => one.Left < other.Right && other.Left < one.Right && one.Top < other.Bottom && other.Top < one.Bottom;
    }
}
