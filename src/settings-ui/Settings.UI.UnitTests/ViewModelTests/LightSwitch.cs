// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Models;
using Settings.UI.Library.Helpers;

namespace ViewModelTests;

[TestClass]
public class LightSwitch
{
    [TestMethod]
    [DataRow("FixedHours")]
    [DataRow("Off")]
    [DataRow("FollowNightLight")]
    public void ModuleSettingsRefreshUpdatesTimesAndClearsSunMarkersWithoutSaving(string nextMode)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(new LightSwitchSettings(), message =>
        {
            messages.Add(message);
            return 0;
        });
        var city = new SearchLocation("Hong Kong", "China", 22.3, 114.2);
        viewModel.SearchLocations.Add(city);
        var notifications = new HashSet<string>();
        viewModel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        var sunSettings = new LightSwitchSettings();
        sunSettings.Properties.ScheduleMode.Value = "SunsetToSunrise";
        sunSettings.Properties.Latitude.Value = "22.3";
        sunSettings.Properties.Longitude.Value = "114.2";
        sunSettings.Properties.LightTime.Value = 367;
        sunSettings.Properties.DarkTime.Value = 1105;
        sunSettings.Properties.SunriseOffset.Value = 15;
        sunSettings.Properties.SunsetOffset.Value = -20;
        string savedSunSettings = sunSettings.ToJsonString();

        viewModel.ModuleSettings = sunSettings;

        Assert.AreEqual(savedSunSettings, sunSettings.ToJsonString());
        Assert.AreEqual(TimeSpan.FromMinutes(367), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(1105), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(382), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(1085), viewModel.DarkTimeTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(367), viewModel.SunriseTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(1105), viewModel.SunsetTimeSpan);
        Assert.AreEqual(-367, viewModel.SunriseOffsetMin);
        Assert.AreEqual(717, viewModel.SunriseOffsetMax);
        Assert.AreEqual(-722, viewModel.SunsetOffsetMin);
        Assert.AreEqual(334, viewModel.SunsetOffsetMax);
        Assert.AreSame(city, viewModel.SelectedCity);
        Assert.AreEqual(city.City, viewModel.SyncButtonInformation);
        AssertTimeBindingsNotified(notifications);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.SyncButtonInformation)));

        notifications.Clear();
        var nextSettings = (LightSwitchSettings)sunSettings.Clone();
        nextSettings.Properties.ScheduleMode.Value = nextMode;
        nextSettings.Properties.LightTime.Value = 503;
        nextSettings.Properties.DarkTime.Value = 1259;
        string savedNextSettings = nextSettings.ToJsonString();

        viewModel.ModuleSettings = nextSettings;

        Assert.AreEqual(savedNextSettings, nextSettings.ToJsonString());
        Assert.AreEqual(TimeSpan.FromMinutes(503), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(1259), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(503), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(1259), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        AssertTimeBindingsNotified(notifications);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    public void InitialSunScheduleDisplayCalculatesTodayWithoutChangingSavedTimes()
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "SunsetToSunrise";
        settings.Properties.Latitude.Value = "22.3";
        settings.Properties.Longitude.Value = "114.2";
        settings.Properties.LightTime.Value = 503;
        settings.Properties.DarkTime.Value = 1259;
        settings.Properties.SunriseOffset.Value = 15;
        settings.Properties.SunsetOffset.Value = -20;
        string savedSettings = settings.ToJsonString();
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.SearchLocations.Add(new SearchLocation("Hong Kong", "China", 22.3, 114.2));
        var today = DateTime.Now;
        var expected = SunCalc.CalculateSunriseSunset(22.3, 114.2, today.Year, today.Month, today.Day);
        int expectedLightMinutes = (expected.SunriseHour * 60) + expected.SunriseMinute;
        int expectedDarkMinutes = (expected.SunsetHour * 60) + expected.SunsetMinute;

        viewModel.InitializeScheduleMode();
        viewModel.ScheduleMode = viewModel.ScheduleMode;

        Assert.AreEqual(savedSettings, settings.ToJsonString());
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(expectedLightMinutes), viewModel.SunriseTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(expectedDarkMinutes), viewModel.SunsetTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedLightMinutes + 15), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedDarkMinutes - 20), viewModel.DarkTimeTimeSpan);
        Assert.AreEqual(-expectedLightMinutes, viewModel.SunriseOffsetMin);
        Assert.AreEqual(1439 - expectedDarkMinutes, viewModel.SunsetOffsetMax);
        Assert.AreEqual(TimeSpan.FromMinutes(503), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(1259), viewModel.DarkTimePickerValue);
        Assert.AreEqual("Hong Kong", viewModel.SyncButtonInformation);
        Assert.AreEqual(0, messages.Count);

        var fixedSettings = (LightSwitchSettings)settings.Clone();
        fixedSettings.Properties.ScheduleMode.Value = "FixedHours";
        viewModel.ModuleSettings = fixedSettings;
        viewModel.InitializeScheduleMode();

        Assert.AreEqual(503, fixedSettings.Properties.LightTime.Value);
        Assert.AreEqual(1259, fixedSettings.Properties.DarkTime.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(503), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(1259), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    public void ModuleSettingsRefreshIgnoresTwoWayControlFeedback()
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(new LightSwitchSettings(), message =>
        {
            messages.Add(message);
            return 0;
        });
        var profile = new PowerDisplayProfile("Night", new List<ProfileMonitorSetting>()) { Id = 7 };
        viewModel.AvailableProfiles.Add(profile);
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "SunsetToSunrise";
        settings.Properties.LightTime.Value = 367;
        settings.Properties.DarkTime.Value = 1105;
        settings.Properties.SunriseOffset.Value = 15;
        settings.Properties.EnableDarkModeProfile.Value = true;
        settings.Properties.DarkModeProfileId.Value = profile.Id;
        string savedSettings = settings.ToJsonString();
        bool replayControlValues = true;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (!replayControlValues)
            {
                return;
            }

            // Bound controls can report a clamped/previous value while receiving
            // new bounds, time values, mode or profile selection.
            switch (e.PropertyName)
            {
                case nameof(viewModel.SunriseOffsetMax):
                    viewModel.SunriseOffset = 0;
                    break;
                case nameof(viewModel.LightTimePickerValue):
                    viewModel.LightTimePickerValue = TimeSpan.FromHours(8);
                    break;
                case nameof(viewModel.DarkTimePickerValue):
                    viewModel.DarkTimePickerValue = TimeSpan.FromHours(20);
                    break;
                case nameof(viewModel.ScheduleMode):
                    viewModel.ScheduleMode = "FixedHours";
                    break;
                case nameof(viewModel.EnableDarkModeProfile):
                    viewModel.EnableDarkModeProfile = false;
                    break;
                case nameof(viewModel.SelectedDarkModeProfile):
                    viewModel.SelectedDarkModeProfile = null;
                    break;
            }
        };

        viewModel.ModuleSettings = settings;

        Assert.AreEqual(savedSettings, settings.ToJsonString());
        Assert.AreSame(profile, viewModel.SelectedDarkModeProfile);
        Assert.AreEqual(0, messages.Count);

        replayControlValues = false;
        viewModel.SunriseOffset = 16;
        Assert.AreEqual(16, settings.Properties.SunriseOffset.Value);
    }

    [TestMethod]
    [DataRow("SunsetToSunrise", "SunsetToSunrise", 599, 1200, -600, 0)]
    [DataRow("SunsetToSunrise", "SunsetToSunrise", 600, 1199, 599, 0)]
    [DataRow("SunsetToSunrise", "SunsetToSunrise", 601, 1200, 0, -599)]
    [DataRow("SunsetToSunrise", "SunsetToSunrise", 600, 1201, 0, 239)]
    [DataRow("SunsetToSunrise", "FixedHours", 599, 1201, -600, 239)]
    [DataRow("SunsetToSunrise", "Off", 599, 1201, -600, 239)]
    [DataRow("SunsetToSunrise", "FollowNightLight", 599, 1201, -600, 239)]
    [DataRow("FixedHours", "SunsetToSunrise", 599, 1201, -600, 239)]
    [DataRow("Off", "SunsetToSunrise", 599, 1201, -600, 239)]
    [DataRow("FollowNightLight", "SunsetToSunrise", 599, 1201, -600, 239)]
    public void ModuleSettingsRefreshKeepsStoredOffsetsVisibleAcrossTimeAndModeChanges(
        string initialMode, string nextMode, int lightMinutes, int darkMinutes, int sunriseOffset, int sunsetOffset)
    {
        var settings = CreateSunSettings(600, 1200, sunriseOffset, sunsetOffset);
        settings.Properties.ScheduleMode.Value = initialMode;
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, _) =>
        {
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };
        var nextSettings = (LightSwitchSettings)settings.Clone();
        nextSettings.Properties.ScheduleMode.Value = nextMode;
        nextSettings.Properties.LightTime.Value = lightMinutes;
        nextSettings.Properties.DarkTime.Value = darkMinutes;
        string savedSettings = nextSettings.ToJsonString();

        viewModel.ModuleSettings = nextSettings;

        Assert.AreEqual(sunriseOffset, controls.SunriseValue);
        Assert.AreEqual(sunsetOffset, controls.SunsetValue);
        Assert.AreEqual(savedSettings, nextSettings.ToJsonString());
        Assert.AreEqual(0, pageSaves);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    public void ModuleSettingsRefreshReplacesClampedOldControlValuesWithStoredOffsets()
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(CreateSunSettings(600, 1200, -600, 239), message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);
        var settings = CreateSunSettings(100, 1200, 1000, -1000);
        string savedSettings = settings.ToJsonString();
        viewModel.PropertyChanged += (_, _) => Assert.IsTrue(viewModel.IsRefreshingModuleSettings);

        // The new bounds first clamp the controls' old values. Those callbacks
        // must not replace the new snapshot before its offset values are bound.
        viewModel.ModuleSettings = settings;

        Assert.AreEqual(1000, controls.SunriseValue);
        Assert.AreEqual(-1000, controls.SunsetValue);
        Assert.AreEqual(savedSettings, settings.ToJsonString());
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    [DataRow(599, 1200, -600, 0, 1439, 1200)]
    [DataRow(600, 1201, 0, 239, 600, 0)]
    [DataRow(600, 1201, 0, 240, 600, 1)]
    [DataRow(600, 1200, -30, 30, 570, 1230)]
    [DataRow(600, 1200, int.MaxValue, int.MinValue, 727, 1072)]
    public void ModuleSettingsRefreshDisplaysNormalizedSolarBoundariesWithoutSaving(
        int lightMinutes, int darkMinutes, int sunriseOffset, int sunsetOffset, int expectedLightMinutes, int expectedDarkMinutes)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(new LightSwitchSettings(), message =>
        {
            messages.Add(message);
            return 0;
        });
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, _) =>
        {
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };
        var settings = CreateSunSettings(lightMinutes, darkMinutes, sunriseOffset, sunsetOffset);
        string savedSettings = settings.ToJsonString();

        viewModel.ModuleSettings = settings;

        Assert.AreEqual(TimeSpan.FromMinutes(expectedLightMinutes), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedDarkMinutes), viewModel.DarkTimeTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(lightMinutes), viewModel.SunriseTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(darkMinutes), viewModel.SunsetTimeSpan);
        Assert.AreEqual(sunriseOffset, viewModel.SunriseOffset);
        Assert.AreEqual(sunsetOffset, viewModel.SunsetOffset);
        Assert.AreEqual(savedSettings, settings.ToJsonString());
        Assert.AreEqual(0, pageSaves);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    public void InitialSunSchedulePreviewKeepsOffsetsOutsideTodaysRangeVisibleWithoutSaving()
    {
        var today = DateTime.Now;
        double longitude = (((TimeZoneInfo.Local.GetUtcOffset(today).TotalHours * 15) + 540) % 360) - 180;
        var sunTimes = SunCalc.CalculateSunriseSunset(1, longitude, today.Year, today.Month, today.Day);
        int lightMinutes = (sunTimes.SunriseHour * 60) + sunTimes.SunriseMinute;
        int darkMinutes = (sunTimes.SunsetHour * 60) + sunTimes.SunsetMinute;
        var settings = CreateSunSettings(lightMinutes + 1, darkMinutes - 1, -lightMinutes - 1, 1440 - darkMinutes);
        settings.Properties.Latitude.Value = "1";
        settings.Properties.Longitude.Value = longitude.ToString(CultureInfo.InvariantCulture);
        string savedSettings = settings.ToJsonString();
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        using var controls = new OffsetControlFeedback(viewModel);
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, _) =>
        {
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };

        viewModel.InitializeScheduleMode();

        Assert.AreEqual(-lightMinutes - 1, controls.SunriseValue);
        Assert.AreEqual(1440 - darkMinutes, controls.SunsetValue);
        Assert.AreEqual(TimeSpan.FromMinutes(1439), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.Zero, viewModel.DarkTimeTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(lightMinutes), viewModel.SunriseTimeSpan);
        Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(darkMinutes), viewModel.SunsetTimeSpan);
        Assert.AreEqual(savedSettings, settings.ToJsonString());
        Assert.AreEqual(0, pageSaves);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    [DataRow(true, -601, -600)]
    [DataRow(true, 600, 599)]
    [DataRow(false, -600, -599)]
    [DataRow(false, 240, 239)]
    public void EditingStoredOffsetsBackIntoRangeUpdatesTheControlsOwnBounds(bool sunrise, int storedOffset, int editedOffset)
    {
        var settings = CreateSunSettings(600, 1200, sunrise ? storedOffset : 0, sunrise ? 0 : storedOffset);
        using var viewModel = CreateViewModel(settings, _ => 0);
        viewModel.RefreshModuleSettings();

        // The first XAML binding must also accept an already out-of-range value.
        Assert.IsTrue(viewModel.SunriseOffset >= viewModel.SunriseOffsetMin && viewModel.SunriseOffset <= viewModel.SunriseOffsetMax);
        Assert.IsTrue(viewModel.SunsetOffset >= viewModel.SunsetOffsetMin && viewModel.SunsetOffset <= viewModel.SunsetOffsetMax);
        using var controls = new OffsetControlFeedback(viewModel);

        controls.EditOffset(sunrise, editedOffset);
        Assert.AreEqual(editedOffset, sunrise ? viewModel.SunriseOffset : viewModel.SunsetOffset);

        // Once the user corrects the offset, the NumberBox must enforce the
        // normal range again instead of retaining the old extended boundary.
        controls.EditOffset(sunrise, storedOffset);

        Assert.AreEqual(editedOffset, sunrise ? controls.SunriseValue : controls.SunsetValue);
        Assert.AreEqual(editedOffset, sunrise ? viewModel.SunriseOffset : viewModel.SunsetOffset);
    }

    [TestMethod]
    [DataRow(-61)]
    [DataRow(-1)]
    [DataRow(1440)]
    [DataRow(int.MinValue)]
    [DataRow(int.MaxValue)]
    public void InvalidStoredTimesRefreshAsUnsetPickersWithoutChangingTheSettings(int minutes)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(new LightSwitchSettings(), message =>
        {
            messages.Add(message);
            return 0;
        });
        var notifications = new HashSet<string>();
        viewModel.PropertyChanged += (_, e) =>
        {
            notifications.Add(e.PropertyName);
            if (e.PropertyName == nameof(viewModel.LightTimePickerValue))
            {
                Assert.AreEqual(TimeSpan.FromTicks(-1), viewModel.LightTimePickerValue);
                viewModel.LightTimePickerValue = viewModel.LightTimePickerValue;
            }
            else if (e.PropertyName == nameof(viewModel.DarkTimePickerValue))
            {
                Assert.AreEqual(TimeSpan.FromTicks(-1), viewModel.DarkTimePickerValue);
                viewModel.DarkTimePickerValue = viewModel.DarkTimePickerValue;
            }
        };
        var settings = CreateSunSettings(minutes, minutes, 0, 0);
        string original = settings.ToJsonString();

        viewModel.ModuleSettings = settings;

        Assert.IsTrue(notifications.Contains(nameof(viewModel.LightTimePickerValue)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.DarkTimePickerValue)));
        Assert.AreEqual(original, settings.ToJsonString());
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    [DataRow(-61, -61)]
    [DataRow(-61, 1080)]
    [DataRow(360, -61)]
    public void ApplyingLocationWithMissingSunTimesPreservesRawValuesAndUsesSafePickers(int lightMinutes, int darkMinutes)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(CreateSunSettings(360, 1080, 15, -20), message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.PropertyChanged += (_, e) =>
        {
            // Replay the generated TwoWay feedback while refreshing both pickers.
            if (e.PropertyName == nameof(viewModel.LightTimePickerValue))
            {
                viewModel.LightTimePickerValue = viewModel.LightTimePickerValue;
            }
            else if (e.PropertyName == nameof(viewModel.DarkTimePickerValue))
            {
                viewModel.DarkTimePickerValue = viewModel.DarkTimePickerValue;
            }
        };

        viewModel.ApplyLocation(85, 0, lightMinutes, darkMinutes);

        Assert.AreEqual(lightMinutes, viewModel.LightTime);
        Assert.AreEqual(darkMinutes, viewModel.DarkTime);
        Assert.AreEqual(lightMinutes < 0 ? TimeSpan.FromTicks(-1) : TimeSpan.FromMinutes(lightMinutes), viewModel.LightTimePickerValue);
        Assert.AreEqual(darkMinutes < 0 ? TimeSpan.FromTicks(-1) : TimeSpan.FromMinutes(darkMinutes), viewModel.DarkTimePickerValue);
        Assert.AreEqual(15, viewModel.SunriseOffset);
        Assert.AreEqual(-20, viewModel.SunsetOffset);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    public void UnsetAndInvalidPickerFeedbackDoesNotWriteMidnightOrNotifyASave()
    {
        using var viewModel = CreateViewModel(CreateSunSettings(-61, 1080, 0, 0), _ => 0);
        int notifications = 0;
        viewModel.PropertyChanged += (_, _) => ++notifications;

        foreach (var invalid in new[]
        {
            TimeSpan.FromTicks(-1),
            TimeSpan.FromMinutes(-61),
            TimeSpan.FromDays(1),
            TimeSpan.FromHours(25),
            TimeSpan.MinValue,
            TimeSpan.MaxValue,
        })
        {
            viewModel.LightTimePickerValue = invalid;
            viewModel.DarkTimePickerValue = invalid;
        }

        Assert.AreEqual(-61, viewModel.LightTime);
        Assert.AreEqual(1080, viewModel.DarkTime);
        Assert.AreEqual(0, notifications, "Rejected picker feedback must not trigger the page's settings-save handler.");
    }

    [TestMethod]
    [DataRow(0, 1439)]
    [DataRow(437, 1259)]
    public void ValidPickerEditsIncludeMidnightAndTheLastMinuteOfTheDay(int lightMinutes, int darkMinutes)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "FixedHours";
        using var viewModel = CreateViewModel(settings, _ => 0);
        var notifications = new HashSet<string>();
        viewModel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        viewModel.LightTimePickerValue = TimeSpan.FromMinutes(lightMinutes);
        viewModel.DarkTimePickerValue = TimeSpan.FromMinutes(darkMinutes);

        Assert.AreEqual(lightMinutes, settings.Properties.LightTime.Value);
        Assert.AreEqual(darkMinutes, settings.Properties.DarkTime.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(lightMinutes), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(darkMinutes), viewModel.DarkTimePickerValue);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.LightTime)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.DarkTime)));
    }

    [TestMethod]
    public void ApplyingLocationPreservesValidOffsetsAndPublishesOneCompleteSnapshot()
    {
        var settings = CreateSunSettings(60, 180, 30, 0);
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);
        int notifications = 0;
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, _) =>
        {
            ++notifications;

            // The page suppresses persistence while a complete source snapshot is
            // being published to bindings; the location operation saves once later.
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }

            Assert.AreEqual("22.3", viewModel.Latitude);
            Assert.AreEqual("114.2", viewModel.Longitude);
            Assert.AreEqual(480, viewModel.LightTime);
            Assert.AreEqual(1080, viewModel.DarkTime);
            Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(480), viewModel.SunriseTimeSpan);
            Assert.AreEqual<TimeSpan?>(TimeSpan.FromMinutes(1080), viewModel.SunsetTimeSpan);
        };

        viewModel.ApplyLocation(22.3, 114.2, 480, 1080);

        Assert.IsTrue(notifications > 0);
        Assert.AreEqual(0, pageSaves);
        Assert.AreEqual(30, viewModel.SunriseOffset);
        Assert.AreEqual(30, controls.SunriseValue);
        Assert.AreEqual(0, viewModel.SunsetOffset);
        AssertCompleteSavedSettings(viewModel, messages);

        viewModel.ApplyLocation(22.3, 114.2, 480, 1080);
        Assert.AreEqual(1, messages.Count, "An unchanged location must not send another settings save.");
    }

    [TestMethod]
    [DataRow(-500, 0, 60, 120, -60, 0)]
    [DataRow(500, 100, 600, 660, 159, 100)]
    [DataRow(0, 100, 480, 1400, 0, 39)]
    public void ApplyingLocationClampsOffsetsAgainstTheCompleteFinalRange(
        int oldSunriseOffset, int oldSunsetOffset, int lightMinutes, int darkMinutes, int expectedSunriseOffset, int expectedSunsetOffset)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(CreateSunSettings(600, 1200, oldSunriseOffset, oldSunsetOffset), message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);

        viewModel.ApplyLocation(22.3, 114.2, lightMinutes, darkMinutes);

        Assert.AreEqual(expectedSunriseOffset, viewModel.SunriseOffset);
        Assert.AreEqual(expectedSunsetOffset, viewModel.SunsetOffset);
        Assert.AreEqual(expectedSunriseOffset, controls.SunriseValue);
        Assert.AreEqual(expectedSunsetOffset, controls.SunsetValue);
        Assert.IsTrue(viewModel.SunriseOffset >= viewModel.SunriseOffsetMin && viewModel.SunriseOffset <= viewModel.SunriseOffsetMax);
        Assert.IsTrue(viewModel.SunsetOffset >= viewModel.SunsetOffsetMin && viewModel.SunsetOffset <= viewModel.SunsetOffsetMax);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ManualAndSelectedCityLocationsUseTheSameAtomicApplication(bool selectCity)
    {
        var messages = new List<string>();
        using var viewModel = CreateViewModel(CreateSunSettings(60, 180, 30, 0), message =>
        {
            messages.Add(message);
            return 0;
        });

        // Keep solar noon near local noon in every test machine's time zone.
        // Near the equator the new sunrise stays later than the old 03:00 sunset.
        var today = DateTime.Now;
        double longitude = (((TimeZoneInfo.Local.GetUtcOffset(today).TotalHours * 15) + 540) % 360) - 180;
        var city = new SearchLocation("Test city", "Test country", 1, longitude);
        viewModel.SearchLocations.Add(city);
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);
        var expected = SunCalc.CalculateSunriseSunset(city.Latitude, city.Longitude, today.Year, today.Month, today.Day);
        int lightMinutes = (expected.SunriseHour * 60) + expected.SunriseMinute;
        int darkMinutes = (expected.SunsetHour * 60) + expected.SunsetMinute;
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, _) =>
        {
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }

            Assert.AreEqual(lightMinutes, viewModel.LightTime);
            Assert.AreEqual(darkMinutes, viewModel.DarkTime);
        };

        if (selectCity)
        {
            viewModel.SelectedCity = city;
        }
        else
        {
            // This is the same entry point used by LocationDialog_PrimaryButtonClick.
            viewModel.UpdateSunTimes(city.Latitude, city.Longitude);
        }

        Assert.AreEqual(0, pageSaves);
        Assert.AreSame(city, viewModel.SelectedCity);
        Assert.AreEqual(city.Latitude.ToString(CultureInfo.InvariantCulture), viewModel.Latitude);
        Assert.AreEqual(city.Longitude.ToString(CultureInfo.InvariantCulture), viewModel.Longitude);
        Assert.AreEqual(30, viewModel.SunriseOffset);
        Assert.AreEqual(30, controls.SunriseValue);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    public void SuppressedProfileSelectionChange_DoesNotPersistTemporaryZero()
    {
        var settings = new LightSwitchSettings();
        settings.Properties.DarkModeProfileId.Value = 7;
        var messages = new List<string>();
        var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        var selected = new PowerDisplayProfile(
            "Night",
            new List<ProfileMonitorSetting>
            {
                new ProfileMonitorSetting("MON1", 50, null, null, null),
            })
        {
            Id = 7,
        };

        viewModel.SelectedDarkModeProfile = selected;
        SetSuppression(viewModel, true);
        viewModel.SelectedDarkModeProfile = null;

        Assert.AreEqual(7, settings.Properties.DarkModeProfileId.Value);
        Assert.AreEqual(0, messages.Count);
    }

    [TestMethod]
    public void ToggleThemeActivationShortcut_ResetRestoresDefaultAndNotifies()
    {
        var settings = new LightSwitchSettings();
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });

        var customShortcut = new HotkeySettings(false, true, true, false, 0x4C); // Ctrl+Alt+L
        viewModel.ToggleThemeActivationShortcut = customShortcut;
        messages.Clear();

        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        // Reset (null) restores the module default shortcut (Win+Ctrl+Shift+D).
        viewModel.ToggleThemeActivationShortcut = null;

        var expected = LightSwitchProperties.DefaultToggleThemeHotkey;
        Assert.IsNotNull(viewModel.ToggleThemeActivationShortcut);
        Assert.AreEqual(expected.Win, viewModel.ToggleThemeActivationShortcut.Win);
        Assert.AreEqual(expected.Ctrl, viewModel.ToggleThemeActivationShortcut.Ctrl);
        Assert.AreEqual(expected.Alt, viewModel.ToggleThemeActivationShortcut.Alt);
        Assert.AreEqual(expected.Shift, viewModel.ToggleThemeActivationShortcut.Shift);
        Assert.AreEqual(expected.Code, viewModel.ToggleThemeActivationShortcut.Code);
        CollectionAssert.Contains(changedProperties, nameof(LightSwitchViewModel.ToggleThemeActivationShortcut));
        CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[LightSwitchSettings.ModuleName]);
        AssertCompleteSavedSettings(viewModel, messages);

        // Resetting when already at the default must still notify so ShortcutControl receives the value back.
        changedProperties.Clear();
        viewModel.ToggleThemeActivationShortcut = null;

        CollectionAssert.Contains(changedProperties, nameof(LightSwitchViewModel.ToggleThemeActivationShortcut));
        Assert.AreEqual(expected.Code, viewModel.ToggleThemeActivationShortcut.Code);
    }

    [TestMethod]
    public void ToggleThemeActivationShortcut_ClearAssignsEmptyHotkey()
    {
        var settings = new LightSwitchSettings();
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });

        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.ToggleThemeActivationShortcut = new HotkeySettings();

        Assert.IsNotNull(viewModel.ToggleThemeActivationShortcut);
        Assert.IsTrue(viewModel.ToggleThemeActivationShortcut.IsEmpty());
        Assert.AreEqual(0, viewModel.ToggleThemeActivationShortcut.Code);
        CollectionAssert.Contains(changedProperties, nameof(LightSwitchViewModel.ToggleThemeActivationShortcut));
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow("Off", 450, 1185)]
    [DataRow("FollowNightLight", 450, 1185)]
    [DataRow("Off", 0, 1439)]
    [DataRow("FollowNightLight", 1200, 360)]
    public void ScheduleModeRoundTripToFixedHoursPreservesCustomTimesAndSaves(string intermediateMode, int lightMinutes, int darkMinutes)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "FixedHours";
        settings.Properties.LightTime.Value = lightMinutes;
        settings.Properties.DarkTime.Value = darkMinutes;
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        var notifications = new HashSet<string>();
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, e) =>
        {
            notifications.Add(e.PropertyName);
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };

        viewModel.ScheduleMode = intermediateMode;

        Assert.AreEqual(intermediateMode, viewModel.ScheduleMode);
        Assert.AreEqual(lightMinutes, viewModel.LightTime);
        Assert.AreEqual(darkMinutes, viewModel.DarkTime);
        Assert.AreEqual(lightMinutes, settings.Properties.LightTime.Value);
        Assert.AreEqual(darkMinutes, settings.Properties.DarkTime.Value);
        Assert.AreEqual(lightMinutes, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(darkMinutes, settings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(0, pageSaves);
        AssertCompleteSavedSettings(viewModel, messages);

        messages.Clear();
        notifications.Clear();

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(lightMinutes, viewModel.LightTime);
        Assert.AreEqual(darkMinutes, viewModel.DarkTime);
        Assert.AreEqual(lightMinutes, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(darkMinutes, settings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(lightMinutes), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(darkMinutes), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(lightMinutes), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(darkMinutes), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ScheduleMode)));
        AssertTimeBindingsNotified(notifications);
        Assert.AreEqual(0, pageSaves);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow("22.3", "114.2", 450, 1185, 367, 1105, null)]
    [DataRow("85", "0", 450, 1185, 420, 420, null)]
    [DataRow("85", "0", 1200, 360, 1380, 1380, "Off")]
    [DataRow("22.3", "114.2", 0, 1439, 367, 1105, "FollowNightLight")]
    public void ScheduleModeRoundTripThroughSunsetToSunriseRestoresManualFixedHours(
        string latitude,
        string longitude,
        int manualLightMinutes,
        int manualDarkMinutes,
        int serviceCachedLightMinutes,
        int serviceCachedDarkMinutes,
        string intermediateModeAfterSun)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "FixedHours";
        settings.Properties.Latitude.Value = latitude;
        settings.Properties.Longitude.Value = longitude;
        settings.Properties.SunriseOffset.Value = 15;
        settings.Properties.SunsetOffset.Value = -20;
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        viewModel.LightTimePickerValue = TimeSpan.FromMinutes(manualLightMinutes);
        viewModel.DarkTimePickerValue = TimeSpan.FromMinutes(manualDarkMinutes);
        Assert.AreEqual(manualLightMinutes, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(manualDarkMinutes, settings.Properties.FixedDarkTime?.Value);
        messages.Clear();

        var notifications = new HashSet<string>();
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, e) =>
        {
            notifications.Add(e.PropertyName);
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };

        viewModel.ScheduleMode = "SunsetToSunrise";

        Assert.AreEqual("SunsetToSunrise", viewModel.ScheduleMode);
        Assert.AreEqual(manualLightMinutes, viewModel.ModuleSettings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(manualDarkMinutes, viewModel.ModuleSettings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(0, pageSaves);
        AssertCompleteSavedSettings(viewModel, messages);

        // Simulate the native service rewriting lightTime/darkTime with its daily solar cache
        // (including equal polar minutes when neither sunrise nor sunset occurs) and reloading.
        var serviceUpdated = (LightSwitchSettings)viewModel.ModuleSettings.Clone();
        serviceUpdated.Properties.LightTime.Value = serviceCachedLightMinutes;
        serviceUpdated.Properties.DarkTime.Value = serviceCachedDarkMinutes;
        viewModel.ModuleSettings = serviceUpdated;

        Assert.AreEqual(serviceCachedLightMinutes, viewModel.LightTime);
        Assert.AreEqual(serviceCachedDarkMinutes, viewModel.DarkTime);
        Assert.AreEqual(manualLightMinutes, viewModel.ModuleSettings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(manualDarkMinutes, viewModel.ModuleSettings.Properties.FixedDarkTime?.Value);

        if (intermediateModeAfterSun is not null)
        {
            messages.Clear();
            viewModel.ScheduleMode = intermediateModeAfterSun;
            Assert.AreEqual(intermediateModeAfterSun, viewModel.ScheduleMode);
            Assert.AreEqual(manualLightMinutes, viewModel.ModuleSettings.Properties.FixedLightTime?.Value);
            Assert.AreEqual(manualDarkMinutes, viewModel.ModuleSettings.Properties.FixedDarkTime?.Value);
            AssertCompleteSavedSettings(viewModel, messages);
        }

        messages.Clear();
        notifications.Clear();

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(manualLightMinutes, viewModel.LightTime);
        Assert.AreEqual(manualDarkMinutes, viewModel.DarkTime);
        Assert.AreEqual(manualLightMinutes, viewModel.ModuleSettings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(manualDarkMinutes, viewModel.ModuleSettings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(manualLightMinutes), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(manualDarkMinutes), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(manualLightMinutes), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(manualDarkMinutes), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ScheduleMode)));
        AssertTimeBindingsNotified(notifications);
        Assert.AreEqual(0, pageSaves);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    public void LegacyFixedHoursWithoutSeparateFieldsSurvivesRoundTripThroughSunsetToSunrise()
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "FixedHours";
        settings.Properties.LightTime.Value = 450;
        settings.Properties.DarkTime.Value = 1185;
        settings.Properties.Latitude.Value = "22.3";
        settings.Properties.Longitude.Value = "114.2";
        Assert.IsNull(settings.Properties.FixedLightTime);
        Assert.IsNull(settings.Properties.FixedDarkTime);

        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        viewModel.ScheduleMode = "SunsetToSunrise";
        Assert.AreEqual(450, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, settings.Properties.FixedDarkTime?.Value);
        AssertCompleteSavedSettings(viewModel, messages);

        messages.Clear();
        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual(450, viewModel.LightTime);
        Assert.AreEqual(1185, viewModel.DarkTime);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow(367, 1105, null)]
    [DataRow(420, 420, null)]
    [DataRow(-61, -61, null)]
    [DataRow(367, 1105, "Off")]
    [DataRow(420, 420, "FollowNightLight")]
    public void SwitchingFromLegacySunsetToSunriseToFixedHoursUsesDefaultsInsteadOfSolarCache(
        int cachedLightMinutes,
        int cachedDarkMinutes,
        string intermediateMode)
    {
        var settings = CreateSunSettings(cachedLightMinutes, cachedDarkMinutes, 15, -20);
        settings.Properties.Latitude.Value = "22.3";
        settings.Properties.Longitude.Value = "114.2";
        Assert.IsNull(settings.Properties.FixedLightTime);
        Assert.IsNull(settings.Properties.FixedDarkTime);
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();
        using var controls = new OffsetControlFeedback(viewModel);

        var notifications = new HashSet<string>();
        int pageSaves = 0;
        viewModel.PropertyChanged += (_, e) =>
        {
            notifications.Add(e.PropertyName);
            if (!viewModel.IsRefreshingModuleSettings)
            {
                ++pageSaves;
            }
        };

        if (intermediateMode is not null)
        {
            viewModel.ScheduleMode = intermediateMode;
            Assert.AreEqual(LightSwitchScheduleHelper.UnsetFixedTime, settings.Properties.FixedLightTime?.Value);
            Assert.AreEqual(LightSwitchScheduleHelper.UnsetFixedTime, settings.Properties.FixedDarkTime?.Value);
            AssertCompleteSavedSettings(viewModel, messages);
            messages.Clear();
            notifications.Clear();
        }

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(LightSwitchProperties.DefaultLightTime, viewModel.LightTime);
        Assert.AreEqual(LightSwitchProperties.DefaultDarkTime, viewModel.DarkTime);
        Assert.AreEqual(LightSwitchProperties.DefaultLightTime, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(LightSwitchProperties.DefaultDarkTime, settings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(LightSwitchProperties.DefaultLightTime), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(LightSwitchProperties.DefaultDarkTime), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(LightSwitchProperties.DefaultLightTime), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(LightSwitchProperties.DefaultDarkTime), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        Assert.AreEqual(15, viewModel.SunriseOffset);
        Assert.AreEqual(-20, viewModel.SunsetOffset);
        Assert.AreEqual(15, controls.SunriseValue);
        Assert.AreEqual(-20, controls.SunsetValue);
        AssertTimeBindingsNotified(notifications);
        Assert.AreEqual(0, pageSaves);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow("Off", -61, -61, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime)]
    [DataRow("Off", -1, 1440, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime)]
    [DataRow("FollowNightLight", int.MinValue, int.MaxValue, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime)]
    [DataRow("Off", 420, 420, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime)]
    [DataRow("Off", -61, 1185, LightSwitchProperties.DefaultLightTime, 1185)]
    [DataRow("FollowNightLight", 450, 1440, 450, LightSwitchProperties.DefaultDarkTime)]
    [DataRow("Off", -61, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    [DataRow("Off", LightSwitchProperties.DefaultDarkTime, 1440, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    [DataRow("Off", 360, 1080, 360, 1080)]
    public void EnteringFixedHoursFromNonSolarModeResolvesLegacyTimesSafely(
        string initialMode,
        int initialLightMinutes,
        int initialDarkMinutes,
        int expectedLightMinutes,
        int expectedDarkMinutes)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = initialMode;
        settings.Properties.LightTime.Value = initialLightMinutes;
        settings.Properties.DarkTime.Value = initialDarkMinutes;
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(expectedLightMinutes, viewModel.LightTime);
        Assert.AreEqual(expectedDarkMinutes, viewModel.DarkTime);
        Assert.AreEqual(expectedLightMinutes, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(expectedDarkMinutes, settings.Properties.FixedDarkTime?.Value);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedLightMinutes), viewModel.LightTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedDarkMinutes), viewModel.DarkTimePickerValue);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedLightMinutes), viewModel.LightTimeTimeSpan);
        Assert.AreEqual(TimeSpan.FromMinutes(expectedDarkMinutes), viewModel.DarkTimeTimeSpan);
        Assert.IsNull(viewModel.SunriseTimeSpan);
        Assert.IsNull(viewModel.SunsetTimeSpan);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow(-1, 1185, LightSwitchProperties.DefaultLightTime, 1185)]
    [DataRow(450, 1440, 450, LightSwitchProperties.DefaultDarkTime)]
    [DataRow(-1, LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    [DataRow(LightSwitchProperties.DefaultDarkTime, 1440, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    public void EnteringFixedHoursWithOutOfRangeStoredFixedTimeFallsBackWithoutAdoptingSolarCache(
        int storedFixedLight,
        int storedFixedDark,
        int expectedLightMinutes,
        int expectedDarkMinutes)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "Off";
        settings.Properties.LightTime.Value = 367;
        settings.Properties.DarkTime.Value = 1105;
        settings.Properties.FixedLightTime = new IntProperty(storedFixedLight);
        settings.Properties.FixedDarkTime = new IntProperty(storedFixedDark);
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(expectedLightMinutes, viewModel.LightTime);
        Assert.AreEqual(expectedDarkMinutes, viewModel.DarkTime);
        Assert.AreEqual(expectedLightMinutes, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(expectedDarkMinutes, settings.Properties.FixedDarkTime?.Value);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("Off")]
    [DataRow("FollowNightLight")]
    public void LegacySunsetToSunriseWithoutLocationPreservesValidManualTimes(string intermediateMode)
    {
        var settings = CreateSunSettings(450, 1185, 15, -20);
        settings.Properties.Latitude.Value = "0.0";
        settings.Properties.Longitude.Value = "0.0";
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        if (intermediateMode is not null)
        {
            viewModel.ScheduleMode = intermediateMode;
            AssertCompleteSavedSettings(viewModel, messages);
            messages.Clear();
        }

        viewModel.ScheduleMode = "FixedHours";

        Assert.AreEqual("FixedHours", viewModel.ScheduleMode);
        Assert.AreEqual(450, viewModel.LightTime);
        Assert.AreEqual(1185, viewModel.DarkTime);
        Assert.AreEqual(450, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, settings.Properties.FixedDarkTime?.Value);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow("FixedHours")]
    [DataRow("Off")]
    [DataRow("FollowNightLight")]
    public void ApplyingLocationOutsideSunsetToSunriseSavesCoordinatesWithoutOverwritingActiveOrManualTimes(string mode)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = mode;
        settings.Properties.LightTime.Value = 450;
        settings.Properties.DarkTime.Value = 1185;
        settings.Properties.FixedLightTime = new IntProperty(450);
        settings.Properties.FixedDarkTime = new IntProperty(1185);
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        // Simulate LocationDialog Save firing after CLI switched away from SunsetToSunrise.
        viewModel.ApplyLocation(22.3, 114.2, 367, 1105);

        Assert.AreEqual("22.3", viewModel.Latitude);
        Assert.AreEqual("114.2", viewModel.Longitude);
        Assert.AreEqual(450, viewModel.LightTime);
        Assert.AreEqual(1185, viewModel.DarkTime);
        Assert.AreEqual(450, settings.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, settings.Properties.FixedDarkTime?.Value);
        AssertCompleteSavedSettings(viewModel, messages);

        if (mode == "FixedHours")
        {
            messages.Clear();
            viewModel.ScheduleMode = "Off";
            Assert.AreEqual(450, settings.Properties.FixedLightTime?.Value);
            Assert.AreEqual(1185, settings.Properties.FixedDarkTime?.Value);
            AssertCompleteSavedSettings(viewModel, messages);
        }
    }

    [TestMethod]
    public void LightSwitchSettingsCloneAndSerializationPreserveFixedTimesIndependently()
    {
        var settings = new LightSwitchSettings();
        Assert.IsFalse(settings.ToJsonString().Contains("fixedLightTime", StringComparison.Ordinal));
        Assert.IsFalse(settings.ToJsonString().Contains("fixedDarkTime", StringComparison.Ordinal));

        settings.Properties.FixedLightTime = new IntProperty(450);
        settings.Properties.FixedDarkTime = new IntProperty(1185);
        var cloned = (LightSwitchSettings)settings.Clone();
        cloned.Properties.FixedLightTime.Value = 500;
        cloned.Properties.FixedDarkTime.Value = 1100;

        Assert.AreEqual(450, settings.Properties.FixedLightTime.Value);
        Assert.AreEqual(1185, settings.Properties.FixedDarkTime.Value);
        var roundTripped = JsonSerializer.Deserialize<LightSwitchSettings>(settings.ToJsonString());
        Assert.IsNotNull(roundTripped);
        Assert.AreEqual(450, roundTripped.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, roundTripped.Properties.FixedDarkTime?.Value);
    }

    [TestMethod]
    public void SwitchingToSunsetToSunriseWithValidCoordinatesSavesEvenWhenSunTimesAreUnchanged()
    {
        var today = DateTime.Now;
        var expected = SunCalc.CalculateSunriseSunset(22.3, 114.2, today.Year, today.Month, today.Day);
        int lightMinutes = (expected.SunriseHour * 60) + expected.SunriseMinute;
        int darkMinutes = (expected.SunsetHour * 60) + expected.SunsetMinute;

        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "Off";
        settings.Properties.Latitude.Value = "22.3";
        settings.Properties.Longitude.Value = "114.2";
        settings.Properties.LightTime.Value = lightMinutes;
        settings.Properties.DarkTime.Value = darkMinutes;
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        viewModel.ScheduleMode = "SunsetToSunrise";

        Assert.AreEqual("SunsetToSunrise", viewModel.ScheduleMode);
        Assert.AreEqual(lightMinutes, viewModel.LightTime);
        Assert.AreEqual(darkMinutes, viewModel.DarkTime);
        Assert.IsFalse(viewModel.ShowLocationWarning);
        Assert.IsTrue(viewModel.ShowTimeline);
        AssertCompleteSavedSettings(viewModel, messages);
    }

    [TestMethod]
    [DataRow("SunsetToSunrise", "0.0", "0.0", true, false)]
    [DataRow("SunsetToSunrise", "0", "0", true, false)]
    [DataRow("SunsetToSunrise", "", "", true, false)]
    [DataRow("SunsetToSunrise", "95", "0", true, false)]
    [DataRow("SunsetToSunrise", "47.6062", "-122.3321", false, true)]
    [DataRow("SunsetToSunrise", "51.5", "0.0", false, true)]
    [DataRow("SunsetToSunrise", "0.0", "-78.5", false, true)]
    [DataRow("FixedHours", "0.0", "0.0", false, true)]
    [DataRow("FixedHours", "47.6062", "-122.3321", false, true)]
    [DataRow("FollowNightLight", "0.0", "0.0", false, false)]
    [DataRow("FollowNightLight", "47.6062", "-122.3321", false, false)]
    [DataRow("Off", "0.0", "0.0", false, false)]
    [DataRow("Off", "47.6062", "-122.3321", false, false)]
    public void LocationWarningAndTimelineVisibilityTrackScheduleModeAndCoordinates(
        string scheduleMode,
        string latitude,
        string longitude,
        bool expectedWarning,
        bool expectedTimeline)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = scheduleMode;
        settings.Properties.Latitude.Value = latitude;
        settings.Properties.Longitude.Value = longitude;
        using var viewModel = CreateViewModel(settings, _ => 0);
        viewModel.RefreshModuleSettings();

        Assert.AreEqual(expectedWarning, viewModel.ShowLocationWarning);
        Assert.AreEqual(expectedTimeline, viewModel.ShowTimeline);
    }

    [TestMethod]
    [DataRow("FixedHours", true)]
    [DataRow("FollowNightLight", false)]
    [DataRow("Off", false)]
    public void SwitchingAwayFromSunsetToSunriseHidesLocationWarningAndReturningReShowsIt(string otherMode, bool expectedTimelineInOtherMode)
    {
        var settings = new LightSwitchSettings();
        var messages = new List<string>();
        using var viewModel = CreateViewModel(settings, message =>
        {
            messages.Add(message);
            return 0;
        });
        viewModel.RefreshModuleSettings();

        var notifications = new HashSet<string>();
        viewModel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        Assert.IsFalse(viewModel.ShowLocationWarning);
        Assert.IsFalse(viewModel.ShowTimeline);

        viewModel.ScheduleMode = "SunsetToSunrise";

        Assert.IsTrue(viewModel.ShowLocationWarning);
        Assert.IsFalse(viewModel.ShowTimeline);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowLocationWarning)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowTimeline)));
        AssertCompleteSavedSettings(viewModel, messages);

        notifications.Clear();
        messages.Clear();

        viewModel.ScheduleMode = otherMode;

        Assert.IsFalse(viewModel.ShowLocationWarning);
        Assert.AreEqual(expectedTimelineInOtherMode, viewModel.ShowTimeline);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowLocationWarning)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowTimeline)));
        AssertCompleteSavedSettings(viewModel, messages);

        notifications.Clear();
        messages.Clear();

        viewModel.ScheduleMode = "SunsetToSunrise";

        Assert.IsTrue(viewModel.ShowLocationWarning);
        Assert.IsFalse(viewModel.ShowTimeline);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowLocationWarning)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowTimeline)));
        AssertCompleteSavedSettings(viewModel, messages);

        notifications.Clear();
        messages.Clear();

        viewModel.ApplyLocation(47.6062, -122.3321, 420, 1140);

        Assert.IsFalse(viewModel.ShowLocationWarning);
        Assert.IsTrue(viewModel.ShowTimeline);
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowLocationWarning)));
        Assert.IsTrue(notifications.Contains(nameof(viewModel.ShowTimeline)));
        AssertCompleteSavedSettings(viewModel, messages);
    }

    private static LightSwitchSettings CreateSunSettings(int lightMinutes, int darkMinutes, int sunriseOffset, int sunsetOffset)
    {
        var settings = new LightSwitchSettings();
        settings.Properties.ScheduleMode.Value = "SunsetToSunrise";
        settings.Properties.LightTime.Value = lightMinutes;
        settings.Properties.DarkTime.Value = darkMinutes;
        settings.Properties.SunriseOffset.Value = sunriseOffset;
        settings.Properties.SunsetOffset.Value = sunsetOffset;
        return settings;
    }

    private static void AssertCompleteSavedSettings(LightSwitchViewModel viewModel, List<string> messages)
    {
        Assert.AreEqual(1, messages.Count);
        using var document = JsonDocument.Parse(messages[0]);
        var saved = JsonSerializer.Deserialize<LightSwitchSettings>(document.RootElement.GetProperty("powertoys").GetProperty("LightSwitch"));
        Assert.IsNotNull(saved);
        Assert.AreEqual(viewModel.ModuleSettings.ToJsonString(), saved.ToJsonString());
    }

    // Models the generated x:Bind maximum/minimum/value assignments and synchronous
    // NumberBox coercion callbacks while executing the production ViewModel unchanged.
    private sealed class OffsetControlFeedback : IDisposable
    {
        private readonly LightSwitchViewModel viewModel;
        private readonly OffsetControl sunrise;
        private readonly OffsetControl sunset;

        public OffsetControlFeedback(LightSwitchViewModel viewModel)
        {
            this.viewModel = viewModel;
            sunrise = new OffsetControl(viewModel.SunriseOffsetMin, viewModel.SunriseOffsetMax, viewModel.SunriseOffset, value => viewModel.SunriseOffset = value);
            sunset = new OffsetControl(viewModel.SunsetOffsetMin, viewModel.SunsetOffsetMax, viewModel.SunsetOffset, value => viewModel.SunsetOffset = value);
            viewModel.PropertyChanged += OnPropertyChanged;
        }

        public int SunriseValue => sunrise.Value;

        public int SunsetValue => sunset.Value;

        public void EditOffset(bool editSunrise, int value) => (editSunrise ? sunrise : sunset).SetValue(value);

        public void Dispose() => viewModel.PropertyChanged -= OnPropertyChanged;

        private void OnPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            switch (args.PropertyName)
            {
                case nameof(viewModel.SunriseOffsetMin):
                    sunrise.SetMinimum(viewModel.SunriseOffsetMin);
                    break;
                case nameof(viewModel.SunriseOffsetMax):
                    sunrise.SetMaximum(viewModel.SunriseOffsetMax);
                    break;
                case nameof(viewModel.SunriseOffset):
                    sunrise.SetValue(viewModel.SunriseOffset);
                    break;
                case nameof(viewModel.SunsetOffsetMin):
                    sunset.SetMinimum(viewModel.SunsetOffsetMin);
                    break;
                case nameof(viewModel.SunsetOffsetMax):
                    sunset.SetMaximum(viewModel.SunsetOffsetMax);
                    break;
                case nameof(viewModel.SunsetOffset):
                    sunset.SetValue(viewModel.SunsetOffset);
                    break;
            }
        }

        private sealed class OffsetControl(int initialMinimum, int initialMaximum, int initialValue, Action<int> writeBack)
        {
            private int minimum = initialMinimum;
            private int maximum = initialMaximum;

            public int Value { get; private set; } = initialValue;

            public void SetMinimum(int value)
            {
                minimum = value;
                maximum = Math.Max(maximum, minimum);
                SetValue(Value);
            }

            public void SetMaximum(int value)
            {
                maximum = value;
                minimum = Math.Min(minimum, maximum);
                SetValue(Value);
            }

            public void SetValue(int value)
            {
                int previous = Value;
                Value = Math.Clamp(value, minimum, maximum);
                if (Value != previous)
                {
                    writeBack(Value);
                }
            }
        }
    }

    private static LightSwitchViewModel CreateViewModel(
        LightSwitchSettings settings,
        System.Func<string, int> sendConfigMessage)
    {
        var generalSettingsRepository =
            new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(
                ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>().Object);

        return new LightSwitchViewModel(
            generalSettingsRepository,
            settings,
            sendConfigMessage);
    }

    private static void AssertTimeBindingsNotified(HashSet<string> notifications)
    {
        string[] boundProperties =
        [
            nameof(LightSwitchViewModel.LightTimePickerValue),
            nameof(LightSwitchViewModel.DarkTimePickerValue),
            nameof(LightSwitchViewModel.LightTimeTimeSpan),
            nameof(LightSwitchViewModel.DarkTimeTimeSpan),
            nameof(LightSwitchViewModel.SunriseTimeSpan),
            nameof(LightSwitchViewModel.SunsetTimeSpan),
            nameof(LightSwitchViewModel.SunriseOffsetMin),
            nameof(LightSwitchViewModel.SunriseOffsetMax),
            nameof(LightSwitchViewModel.SunsetOffsetMin),
            nameof(LightSwitchViewModel.SunsetOffsetMax),
        ];
        foreach (string property in boundProperties)
        {
            Assert.IsTrue(notifications.Contains(property), $"Missing change notification for {property}.");
        }
    }

    private static void SetSuppression(LightSwitchViewModel viewModel, bool value)
    {
        var field = typeof(LightSwitchViewModel).GetField(
            "_suppressProfileSelectionPersistence",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field);
        field.SetValue(viewModel, value);
    }
}
