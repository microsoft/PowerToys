// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

/// <summary>
/// The text of the tray tooltip, and the arithmetic behind the intervals of the tray menu.
/// </summary>
[TestClass]
public class TrayTextTests
{
    [TestMethod]
    public void Indefinite_NamesTheModeAndTheDisplay()
    {
        Assert.AreEqual("PowerToys Awake\nIndefinite\nScreen: On", TrayText.Indefinite("Indefinite", "Screen", "On", 0));
    }

    [TestMethod]
    public void Indefinite_WhenBoundToProcess_NamesTheProcess()
    {
        Assert.AreEqual("PowerToys Awake\nIndefinite\nScreen: Off\nPID: 4242", TrayText.Indefinite("Indefinite", "Screen", "Off", 4242));
    }

    [TestMethod]
    public void Passive_SaysThatAwakeIsOff()
    {
        Assert.AreEqual("PowerToys Awake\nOff", TrayText.Passive("Off"));
    }

    [TestMethod]
    public void Expirable_ShowsTheDayAndTheTime()
    {
        DateTimeOffset expireAt = new(2026, 12, 27, 2, 28, 56, TimeSpan.FromHours(1));

        string text = TrayText.Expirable("Until", expireAt, CultureInfo.InvariantCulture, "Screen", "On");

        Assert.AreEqual("PowerToys Awake\nUntil December 27, 02:28\nScreen: On", text);
    }

    [TestMethod]
    public void Expirable_UsesTheFormatsOfTheCulture()
    {
        DateTimeOffset expireAt = new(2026, 12, 27, 14, 28, 56, TimeSpan.FromHours(1));
        CultureInfo culture = CultureInfo.GetCultureInfo("de-DE");

        string text = TrayText.Expirable("Until", expireAt, culture, "Screen", "On");

        // As the tooltip always was put together.
        string expected = string.Create(culture, $"PowerToys Awake\nUntil {expireAt:M}, {expireAt:t}\nScreen: On");

        Assert.AreEqual(expected, text);
    }

    [TestMethod]
    public void Timed_NamesTheModeAndTheDisplay()
    {
        Assert.AreEqual("PowerToys Awake\nInterval\nScreen: On", TrayText.Timed("Interval", "Screen", "On"));
    }

    [TestMethod]
    public void TimedRemaining_ShowsTheTimeThatIsLeft()
    {
        Assert.AreEqual("PowerToys Awake\n1:02:05 remaining\nScreen: On", TrayText.TimedRemaining(3725, "remaining", "Screen", "On"));
        Assert.AreEqual("PowerToys Awake\n9:59 remaining\nScreen: Off", TrayText.TimedRemaining(599, "remaining", "Screen", "Off"));
    }

    [TestMethod]
    [DataRow(0L, "0:00")]
    [DataRow(1L, "0:01")]
    [DataRow(59L, "0:59")]
    [DataRow(60L, "1:00")]
    [DataRow(599L, "9:59")]
    [DataRow(600L, "10:00")]
    [DataRow(3599L, "59:59")]
    [DataRow(3600L, "1:00:00")]
    [DataRow(3661L, "1:01:01")]
    [DataRow(86399L, "23:59:59")]
    [DataRow(86400L, "24:00:00")]
    [DataRow(360000L, "100:00:00")]
    [DataRow(4294967295L, "1193046:28:15")]
    [DataRow(-5L, "0:00")]
    public void FormatRemaining_FormatsAsHoursMinutesAndSeconds(long seconds, string expected)
    {
        Assert.AreEqual(expected, TrayText.FormatRemaining(seconds));
    }

    [TestMethod]
    public void FormatRemaining_MatchesTheFormatAwakeAlwaysUsed()
    {
        Random random = new(20261227);

        for (int i = 0; i < 20000; i++)
        {
            long seconds = i < 8000 ? i : random.NextInt64(0, uint.MaxValue + 1L);

            Assert.AreEqual(ToHumanReadableString(TimeSpan.FromSeconds(seconds)), TrayText.FormatRemaining(seconds));
        }
    }

    [TestMethod]
    [DataRow(1800u, 0u, 30u)]
    [DataRow(3600u, 1u, 0u)]
    [DataRow(7200u, 2u, 0u)]
    [DataRow(5400u, 1u, 30u)]
    [DataRow(60u, 0u, 1u)]
    [DataRow(0u, 0u, 0u)]
    [DataRow(86400u, 24u, 0u)]
    [DataRow(360060u, 100u, 1u)]
    public void ToIntervalHoursAndMinutes_SplitsWholeMinutes(uint seconds, uint expectedHours, uint expectedMinutes)
    {
        TrayText.ToIntervalHoursAndMinutes(seconds, out uint hours, out uint minutes);

        Assert.AreEqual(expectedHours, hours);
        Assert.AreEqual(expectedMinutes, minutes);
    }

    [TestMethod]
    [DataRow(1u, 0u, 1u)]
    [DataRow(59u, 0u, 1u)]
    [DataRow(61u, 0u, 2u)]
    [DataRow(90u, 0u, 2u)]
    [DataRow(3601u, 1u, 1u)]
    public void ToIntervalHoursAndMinutes_RoundsAStartedMinuteUp(uint seconds, uint expectedHours, uint expectedMinutes)
    {
        TrayText.ToIntervalHoursAndMinutes(seconds, out uint hours, out uint minutes);

        Assert.AreEqual(expectedHours, hours);
        Assert.AreEqual(expectedMinutes, minutes);
    }

    [TestMethod]
    public void ToIntervalHoursAndMinutes_NeverYieldsLessThanTheTimeAskedFor()
    {
        Random random = new(20261227);

        for (int i = 0; i < 20000; i++)
        {
            uint seconds = i < 8000 ? (uint)i : (uint)random.NextInt64(0, uint.MaxValue + 1L);

            TrayText.ToIntervalHoursAndMinutes(seconds, out uint hours, out uint minutes);

            long stored = (hours * 3600L) + (minutes * 60L);

            Assert.IsGreaterThanOrEqualTo(seconds, stored);
            Assert.IsLessThan(seconds + 60L, stored);
            Assert.IsLessThanOrEqualTo(60u, minutes);
        }
    }

    // The extension method Awake formatted the remaining time with before TrayText did.
    private static string ToHumanReadableString(TimeSpan timeSpan)
    {
        return timeSpan.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)timeSpan.TotalHours}:{timeSpan.Minutes:D2}:{timeSpan.Seconds:D2}")
            : string.Create(CultureInfo.InvariantCulture, $"{timeSpan.Minutes}:{timeSpan.Seconds:D2}");
    }
}
