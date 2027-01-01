// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

using Awake.Core;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

// The 4th of January 2027 is a Monday.
[TestClass]
public class ScheduleTests
{
    [TestMethod]
    [DataRow("2027-01-04 08:59", "2027-01-04 09:00", "2027-01-04 17:00", DisplayName = "Before the start")]
    [DataRow("2027-01-04 09:00", "2027-01-04 09:00", "2027-01-04 17:00", DisplayName = "At the start")]
    [DataRow("2027-01-04 16:59", "2027-01-04 09:00", "2027-01-04 17:00", DisplayName = "Before the end")]
    [DataRow("2027-01-04 17:00", "2027-01-05 09:00", "2027-01-05 17:00", DisplayName = "At the end")]
    [DataRow("2027-01-08 17:00", "2027-01-11 09:00", "2027-01-11 17:00", DisplayName = "Before the weekend")]
    public void ByDefault_ItIsForWorkHours(string now, string start, string end) =>
        AssertNext(new() { UseSchedule = true }, now, start, end);

    [TestMethod]
    [DataRow("2027-01-04 21:59", "2027-01-04 22:00", "2027-01-05 06:00", DisplayName = "Before the start")]
    [DataRow("2027-01-05 05:59", "2027-01-04 22:00", "2027-01-05 06:00", DisplayName = "After midnight")]
    [DataRow("2027-01-09 05:59", "2027-01-08 22:00", "2027-01-09 06:00", DisplayName = "On the day after the last one")]
    [DataRow("2027-01-09 06:00", "2027-01-11 22:00", "2027-01-12 06:00", DisplayName = "At the end")]
    public void AnEndBeforeTheStart_IsOnTheNextDay(string now, string start, string end) =>
        AssertNext(new() { UseSchedule = true, ScheduleStart = 22 * 60, ScheduleEnd = 6 * 60 }, now, start, end);

    [TestMethod]
    [DataRow(0u)]
    [DataRow(1440u)]
    public void AnEnd_CanBeMidnight(uint end) =>
        AssertNext(new() { UseSchedule = true, ScheduleEnd = end }, "2027-01-04 12:00", "2027-01-04 09:00", "2027-01-05 00:00");

    [TestMethod]
    [DataRow("2027-01-04 12:00", "2027-01-04 00:00", "2027-01-05 00:00", DisplayName = "On that day")]
    [DataRow("2027-01-05 00:00", "2027-01-11 00:00", "2027-01-12 00:00", DisplayName = "On the other days")]
    public void TheSameStartAndEnd_AreAWholeDay(string now, string start, string end) =>
        AssertNext(new() { UseSchedule = true, ScheduleStart = 0, ScheduleEnd = 0, ScheduleDays = AwakeDays.MONDAY }, now, start, end);

    [TestMethod]
    [DataRow("2027-01-04 17:00", DisplayName = "In the same time zone")]
    [DataRow("2027-01-04 16:00", DisplayName = "Further west since then")]
    [DataRow("2027-01-04 18:00", DisplayName = "Further east since then")]
    public void WhatUsersSkip_DoesNotCount(string skippedUntil) =>
        AssertNext(new() { UseSchedule = true, ScheduleSkippedUntil = Parse(skippedUntil) }, "2027-01-04 12:00", "2027-01-05 09:00", "2027-01-05 17:00");

    [TestMethod]
    [DataRow(false, null)]
    [DataRow(true, "2027-01-04 17:00")]
    public void WhatUsersSkip_CountsOnRequest(bool withSkipped, string? end) =>
        Assert.AreEqual(
            end == null ? null : Parse(end),
            Schedule.GetEnd(new() { UseSchedule = true, ScheduleSkippedUntil = Parse("2027-01-04 17:00") }, Parse("2027-01-04 12:00"), withSkipped));

    [TestMethod]
    public void AfterAWholeDayThatUsersSkip_TheNextOneCounts() =>
        AssertNext(new() { UseSchedule = true, ScheduleStart = 0, ScheduleEnd = 0, ScheduleSkippedUntil = Parse("2027-01-05 00:00") }, "2027-01-04 12:00", "2027-01-05 00:00", "2027-01-06 00:00");

    [TestMethod]
    [DataRow(false, AwakeDays.MONDAY)]
    [DataRow(true, AwakeDays.NONE)]
    public void ThereMayBeNothingToDo(bool useSchedule, AwakeDays days) =>
        Assert.IsNull(Schedule.GetNext(new() { UseSchedule = useSchedule, ScheduleDays = days }, Parse("2027-01-04 12:00")));

    private static void AssertNext(AwakeProperties settings, string now, string start, string end) =>
        Assert.AreEqual((Parse(start), Parse(end)), Schedule.GetNext(settings, Parse(now)));

    private static DateTimeOffset Parse(string time) => DateTime.Parse(time, CultureInfo.InvariantCulture);
}
