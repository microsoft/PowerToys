// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text.Json;

using Awake.Core.Models;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class SettingsTests
{
    [TestMethod]
    public void Settings_SurviveBeingSavedAndRead()
    {
        AwakeProperties saved = new()
        {
            KeepDisplayOn = true,
            AllowDisplayOffWhileLocked = false,
            Mode = AwakeMode.TIMED,
            EndAction = AwakeEndAction.SHUT_DOWN,
            AllowSleepOnBattery = true,
            KeepAwakeWithLidClosed = true,
            TurnOffAtRestart = true,
            ShowTrayIcon = false,
            ToggleOnLeftClick = true,
            IntervalHours = 2,
            IntervalMinutes = 15,
            IntervalStartDateTime = new DateTimeOffset(2027, 1, 30, 9, 0, 0, TimeSpan.FromHours(1)),
            ExpirationDateTime = new DateTimeOffset(2027, 1, 31, 18, 0, 0, TimeSpan.FromHours(1)),
            UseSchedule = true,
            ScheduleStart = 480,
            ScheduleEnd = 960,
            ScheduleDays = AwakeDays.SATURDAY | AwakeDays.SUNDAY,
            ScheduleSkippedUntil = new DateTimeOffset(2027, 1, 30, 16, 0, 0, TimeSpan.FromHours(1)),
            Apps = ["blender.exe"],
            CustomTrayTimes = { ["Lunch"] = 2700 },
        };

        string content = JsonSerializer.Serialize(new AwakeSettings { Properties = saved }, AwakeJsonContext.Default.AwakeSettings);
        AwakeProperties read = Read(content);

        Assert.AreEqual(saved.KeepDisplayOn, read.KeepDisplayOn);
        Assert.AreEqual(saved.AllowDisplayOffWhileLocked, read.AllowDisplayOffWhileLocked);
        Assert.AreEqual(saved.Mode, read.Mode);
        Assert.AreEqual(saved.EndAction, read.EndAction);
        Assert.AreEqual(saved.AllowSleepOnBattery, read.AllowSleepOnBattery);
        Assert.AreEqual(saved.KeepAwakeWithLidClosed, read.KeepAwakeWithLidClosed);
        Assert.AreEqual(saved.TurnOffAtRestart, read.TurnOffAtRestart);
        Assert.AreEqual(saved.ShowTrayIcon, read.ShowTrayIcon);
        Assert.AreEqual(saved.ToggleOnLeftClick, read.ToggleOnLeftClick);
        Assert.AreEqual(saved.IntervalHours, read.IntervalHours);
        Assert.AreEqual(saved.IntervalMinutes, read.IntervalMinutes);
        Assert.AreEqual(saved.IntervalStartDateTime, read.IntervalStartDateTime);
        Assert.AreEqual(saved.ExpirationDateTime, read.ExpirationDateTime);
        Assert.AreEqual(saved.UseSchedule, read.UseSchedule);
        Assert.AreEqual(saved.ScheduleStart, read.ScheduleStart);
        Assert.AreEqual(saved.ScheduleEnd, read.ScheduleEnd);
        Assert.AreEqual(saved.ScheduleDays, read.ScheduleDays);
        Assert.AreEqual(saved.ScheduleSkippedUntil, read.ScheduleSkippedUntil);
        CollectionAssert.AreEqual(saved.Apps, read.Apps);
        Assert.AreEqual(2700u, read.CustomTrayTimes["Lunch"]);
    }

    [TestMethod]
    public void Settings_OfAnotherVersion_KeepTheDefaultsForWhatIsMissing()
    {
        AwakeProperties read = Read("""{"properties":{"mode":1,"somethingNew":{"a":[1]}},"name":"Awake","version":"1.0"}""");

        Assert.AreEqual(AwakeMode.INDEFINITE, read.Mode);
        Assert.IsTrue(read.AllowDisplayOffWhileLocked);
        Assert.AreEqual(AwakeEndAction.NONE, read.EndAction);
        Assert.IsFalse(read.AllowSleepOnBattery);
        Assert.IsFalse(read.KeepAwakeWithLidClosed);
        Assert.IsFalse(read.TurnOffAtRestart);
        Assert.IsTrue(read.ShowTrayIcon);
        Assert.IsFalse(read.ToggleOnLeftClick);
        Assert.IsNull(read.IntervalStartDateTime);
        Assert.IsFalse(read.UseSchedule);
        Assert.IsNull(read.ScheduleSkippedUntil);
        Assert.IsEmpty(read.Apps);
        Assert.IsEmpty(read.CustomTrayTimes);
    }

    [TestMethod]
    public void Settings_ThatOnlyOthersUse_StayInTheFile()
    {
        string content = """{"name":"Awake","properties":{"mode":0,"activationShortcut":{"win":true,"code":75},"somethingNew":[1]}}""";
        AwakeSettings settings = JsonSerializer.Deserialize(content, AwakeJsonContext.Default.AwakeSettings)!;
        settings.Properties.Mode = AwakeMode.INDEFINITE;

        using JsonDocument saved = JsonDocument.Parse(JsonSerializer.Serialize(settings, AwakeJsonContext.Default.AwakeSettings));
        JsonElement properties = saved.RootElement.GetProperty("properties");

        Assert.AreEqual(1, properties.GetProperty("mode").GetInt32());
        Assert.AreEqual(75, properties.GetProperty("activationShortcut").GetProperty("code").GetInt32());
        Assert.AreEqual(1, properties.GetProperty("somethingNew").GetArrayLength());
    }

    [TestMethod]
    public void Settings_WithNullForLists_HaveEmptyOnes()
    {
        AwakeProperties read = Read("""{"properties":{"mode":1,"customTrayTimes":null,"apps":null}}""");

        Assert.AreEqual(AwakeMode.INDEFINITE, read.Mode);
        Assert.IsEmpty(read.CustomTrayTimes);
        Assert.IsEmpty(read.Apps);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{\"properties\":{\"mode\":1")]
    public void Settings_ThatAreHalfWrittenOrDamaged_AreNotUsed(string content)
    {
        Assert.ThrowsExactly<JsonException>(() => Read(content));
    }

    private static AwakeProperties Read(string content) => JsonSerializer.Deserialize(content, AwakeJsonContext.Default.AwakeSettings)!.Properties;
}
