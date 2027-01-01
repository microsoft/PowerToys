// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class TimeWheelTests
{
    private static readonly TimeWheel Hours = TimeWheel.ForDuration[0];
    private static readonly TimeWheel Minutes = TimeWheel.ForDuration[1];

    [TestMethod]
    [DataRow("en-US", "4|5|6|7|8", "20|25|30|35|40", "|AM|PM||")]
    [DataRow("de-DE", "16|17|18|19|20", "20|25|30|35|40", null)]
    [DataRow("fr-CA", "16|17|18|19|20", "20|25|30|35|40", null)]
    [DataRow("ko-KR", "|\uC624\uC804|\uC624\uD6C4||", "4|5|6|7|8", "20|25|30|35|40")]
    public void ForTimeOfDay_FollowsTheClockOfTheUser(string culture, string first, string second, string? third) => WithCulture(culture, () =>
    {
        TimeSpan time = new(18, 30, 0);
        string[] wheels = [.. TimeWheel.GetForTimeOfDay().Select(wheel => wheel.GetRows(time, 5).Replace('\n', '|'))];

        CollectionAssert.AreEqual(third == null ? [first, second] : (string[])[first, second, third], wheels);
    });

    [TestMethod]
    public void ForTimeOfDay_StartsWithTwelveOnAClockWithTwelveHours() => WithCulture("en-US", () =>
        Assert.AreEqual("10\n11\n12\n1\n2", TimeWheel.GetForTimeOfDay()[0].GetRows(TimeSpan.Zero, 5)));

    [TestMethod]
    [DataRow(0, "||0 hours|1 hour|2 hours")]
    [DataRow(99, "97 hours|98 hours|99 hours||")]
    public void Hours_End(int hours, string expected) =>
        Assert.AreEqual(expected, Hours.GetRows(TimeSpan.FromHours(hours), 5).Replace('\n', '|'));

    [TestMethod]
    [DataRow(30, 1, 35)]
    [DataRow(30, -1, 25)]
    [DataRow(32, 1, 35)]
    [DataRow(32, -1, 30)]
    [DataRow(32, 0, 32)]
    [DataRow(55, 1, 0)]
    [DataRow(58, 1, 0)]
    [DataRow(0, -2, 50)]
    public void Minutes_TurnByFiveAndStartOver(int minutes, int rows, int expected) =>
        Assert.AreEqual(new TimeSpan(3, expected, 0), Minutes.Turn(new TimeSpan(3, minutes, 0), rows));

    [TestMethod]
    [DataRow("en-US", "6:30 PM", "18:30")]
    [DataRow("en-US", "630p", "18:30")]
    [DataRow("en-US", "08:30a", "08:30")]
    [DataRow("en-US", "1:30", "13:30")]
    [DataRow("en-US", "12:05 am", "00:05")]
    [DataRow("en-US", "1205", "12:05")]
    [DataRow("en-US", "x", "15:20")]
    [DataRow("de-DE", "18:30", "18:30")]
    [DataRow("de-DE", "1830", "18:30")]
    [DataRow("de-DE", "8:30", "08:30")]
    [DataRow("de-DE", "830", "08:30")]
    [DataRow("de-DE", "08:05", "08:05")]
    [DataRow("de-DE", "0:15", "00:15")]
    public void Type_SetsATimeOfDay(string culture, string typed, string expected) => WithCulture(culture, () =>
        Assert.AreEqual(expected, $"{Type(TimeWheel.GetForTimeOfDay(), new TimeSpan(15, 20, 0), typed):hh\\:mm}"));

    [TestMethod]
    [DataRow("2", 120)]
    [DataRow("2:30", 150)]
    [DataRow("2 30", 150)]
    [DataRow("0:45", 45)]
    [DataRow("0045", 45)]
    [DataRow("12", 720)]
    [DataRow("1230", 750)]
    [DataRow("1:5", 65)]
    [DataRow("1:75", 65)]
    public void Type_SetsADuration(string typed, int minutes) =>
        Assert.AreEqual(TimeSpan.FromMinutes(minutes), Type(TimeWheel.ForDuration, TimeSpan.FromHours(1), typed));

    private static TimeSpan Type(TimeWheel[] wheels, TimeSpan time, string text) =>
        text.Aggregate((Time: time, Index: 0, Typed: string.Empty), (now, character) => TimeWheel.Type(wheels, now.Time, now.Index, now.Typed, character)).Time;

    private static void WithCulture(string name, Action action)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(name, useUserOverride: false);

        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
