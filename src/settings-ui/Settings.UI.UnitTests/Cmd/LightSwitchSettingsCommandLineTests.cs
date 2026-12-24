// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO.Abstractions.TestingHelpers;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Settings.UI.UnitTests.Cmd;

[TestClass]
[DoNotParallelize]
public class LightSwitchSettingsCommandLineTests
{
    private SettingsUtils _settingsUtils;

    [TestInitialize]
    public void Setup()
    {
        _settingsUtils = new SettingsUtils(new MockFileSystem());
    }

    [TestCleanup]
    public void Cleanup()
    {
        SettingsRepository<LightSwitchSettings>.GetInstance(_settingsUtils).SettingsConfig = new LightSwitchSettings();
    }

    [TestMethod]
    [DataRow("Off")]
    [DataRow("FollowNightLight")]
    [DataRow("FixedHours")]
    [DataRow("SunsetToSunrise")]
    public void SetLightAndDarkTimeKeepsSavedManualTimesInSync(string initialMode)
    {
        var initial = new LightSwitchSettings();
        initial.Properties.ScheduleMode.Value = initialMode;
        initial.Properties.LightTime.Value = 450;
        initial.Properties.DarkTime.Value = 1185;
        initial.Properties.FixedLightTime = new IntProperty(450);
        initial.Properties.FixedDarkTime = new IntProperty(1185);
        Seed(initial);

        SetSettingCommandLineCommand.Execute("LightSwitch.LightTime", "510", _settingsUtils);
        var afterLight = ReadSaved();
        Assert.AreEqual(510, afterLight.Properties.LightTime.Value);
        Assert.AreEqual(510, afterLight.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, afterLight.Properties.FixedDarkTime?.Value);

        SetSettingCommandLineCommand.Execute("LightSwitch.DarkTime", "1230", _settingsUtils);
        var afterDark = ReadSaved();
        Assert.AreEqual(1230, afterDark.Properties.DarkTime.Value);
        Assert.AreEqual(510, afterDark.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1230, afterDark.Properties.FixedDarkTime?.Value);

        if (initialMode != "FixedHours")
        {
            SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
            var enabled = ReadSaved();
            Assert.AreEqual("FixedHours", enabled.Properties.ScheduleMode.Value);
            Assert.AreEqual(510, enabled.Properties.LightTime.Value);
            Assert.AreEqual(1230, enabled.Properties.DarkTime.Value);
            Assert.AreEqual(510, enabled.Properties.FixedLightTime?.Value);
            Assert.AreEqual(1230, enabled.Properties.FixedDarkTime?.Value);
        }
    }

    [TestMethod]
    public void SetOutOfRangeActiveTimeClearsStaleManualTimeSoFixedHoursFallsBackToDefault()
    {
        var initial = new LightSwitchSettings();
        initial.Properties.ScheduleMode.Value = "Off";
        initial.Properties.LightTime.Value = 450;
        initial.Properties.DarkTime.Value = 1185;
        initial.Properties.FixedLightTime = new IntProperty(450);
        initial.Properties.FixedDarkTime = new IntProperty(1185);
        Seed(initial);

        SetSettingCommandLineCommand.Execute("LightSwitch.LightTime", "-1", _settingsUtils);
        var afterInvalid = ReadSaved();
        Assert.AreEqual(-1, afterInvalid.Properties.LightTime.Value);
        Assert.IsNull(afterInvalid.Properties.FixedLightTime);
        Assert.AreEqual(1185, afterInvalid.Properties.FixedDarkTime?.Value);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
        var enabled = ReadSaved();
        Assert.AreEqual(LightSwitchProperties.DefaultLightTime, enabled.Properties.LightTime.Value);
        Assert.AreEqual(1185, enabled.Properties.DarkTime.Value);
    }

    [TestMethod]
    public void SetFixedTimesSyncsActiveTimesExceptInSunsetToSunrise()
    {
        var initial = new LightSwitchSettings();
        initial.Properties.ScheduleMode.Value = "FixedHours";
        initial.Properties.LightTime.Value = 450;
        initial.Properties.DarkTime.Value = 1185;
        Seed(initial);

        SetSettingCommandLineCommand.Execute("LightSwitch.FixedLightTime", "510", _settingsUtils);
        SetSettingCommandLineCommand.Execute("LightSwitch.FixedDarkTime", "1230", _settingsUtils);
        var fixedSaved = ReadSaved();
        Assert.AreEqual(510, fixedSaved.Properties.LightTime.Value);
        Assert.AreEqual(1230, fixedSaved.Properties.DarkTime.Value);
        Assert.AreEqual(510, fixedSaved.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1230, fixedSaved.Properties.FixedDarkTime?.Value);

        var sun = new LightSwitchSettings();
        sun.Properties.ScheduleMode.Value = "SunsetToSunrise";
        sun.Properties.LightTime.Value = 367;
        sun.Properties.DarkTime.Value = 1105;
        sun.Properties.FixedLightTime = new IntProperty(450);
        sun.Properties.FixedDarkTime = new IntProperty(1185);
        Seed(sun);

        SetSettingCommandLineCommand.Execute("LightSwitch.FixedLightTime", "520", _settingsUtils);
        var sunSaved = ReadSaved();
        Assert.AreEqual(367, sunSaved.Properties.LightTime.Value);
        Assert.AreEqual(1105, sunSaved.Properties.DarkTime.Value);
        Assert.AreEqual(520, sunSaved.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, sunSaved.Properties.FixedDarkTime?.Value);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
        var restored = ReadSaved();
        Assert.AreEqual(520, restored.Properties.LightTime.Value);
        Assert.AreEqual(1185, restored.Properties.DarkTime.Value);
    }

    [TestMethod]
    public void SetScheduleModeFollowsManualTimePreservationAndLegacySolarFallbackRules()
    {
        // Legacy FixedHours -> SunsetToSunrise (polar equal cache) -> FixedHours restores manual times.
        var legacyFixed = new LightSwitchSettings();
        legacyFixed.Properties.ScheduleMode.Value = "FixedHours";
        legacyFixed.Properties.LightTime.Value = 450;
        legacyFixed.Properties.DarkTime.Value = 1185;
        Seed(legacyFixed);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "SunsetToSunrise", _settingsUtils);
        var inSun = ReadSaved();
        Assert.AreEqual("SunsetToSunrise", inSun.Properties.ScheduleMode.Value);
        Assert.AreEqual(450, inSun.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, inSun.Properties.FixedDarkTime?.Value);

        // Simulate the native service caching identical polar sunrise/sunset minutes.
        inSun.Properties.LightTime.Value = 420;
        inSun.Properties.DarkTime.Value = 420;
        Seed(inSun);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
        var restored = ReadSaved();
        Assert.AreEqual(450, restored.Properties.LightTime.Value);
        Assert.AreEqual(1185, restored.Properties.DarkTime.Value);

        // Legacy SunsetToSunrise (no fixed*) -> Off -> FixedHours falls back to defaults instead of solar cache.
        var legacySun = new LightSwitchSettings();
        legacySun.Properties.ScheduleMode.Value = "SunsetToSunrise";
        legacySun.Properties.LightTime.Value = 420;
        legacySun.Properties.DarkTime.Value = 420;
        Seed(legacySun);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "Off", _settingsUtils);
        var afterOff = ReadSaved();
        Assert.AreEqual(LightSwitchProperties.DefaultLightTime, afterOff.Properties.FixedLightTime?.Value);
        Assert.AreEqual(LightSwitchProperties.DefaultDarkTime, afterOff.Properties.FixedDarkTime?.Value);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
        var defaulted = ReadSaved();
        Assert.AreEqual(LightSwitchProperties.DefaultLightTime, defaulted.Properties.LightTime.Value);
        Assert.AreEqual(LightSwitchProperties.DefaultDarkTime, defaulted.Properties.DarkTime.Value);
    }

    [TestMethod]
    [DataRow("LightSwitch.DarkTime", LightSwitchProperties.DefaultLightTime, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    [DataRow("LightSwitch.LightTime", LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultDarkTime, LightSwitchProperties.DefaultLightTime)]
    public void LegacySolarConfigPreservesExplicitManualBoundaryWhenMissingBoundaryFallbackCollides(
        string settingName,
        int explicitMinutes,
        int expectedLightMinutes,
        int expectedDarkMinutes)
    {
        var legacySun = new LightSwitchSettings();
        legacySun.Properties.ScheduleMode.Value = "SunsetToSunrise";
        legacySun.Properties.LightTime.Value = 367;
        legacySun.Properties.DarkTime.Value = 1105;
        Seed(legacySun);

        SetSettingCommandLineCommand.Execute(settingName, explicitMinutes.ToString(CultureInfo.InvariantCulture), _settingsUtils);
        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);

        var enabled = ReadSaved();
        Assert.AreEqual("FixedHours", enabled.Properties.ScheduleMode.Value);
        Assert.AreEqual(expectedLightMinutes, enabled.Properties.LightTime.Value);
        Assert.AreEqual(expectedDarkMinutes, enabled.Properties.DarkTime.Value);
        Assert.AreEqual(expectedLightMinutes, enabled.Properties.FixedLightTime?.Value);
        Assert.AreEqual(expectedDarkMinutes, enabled.Properties.FixedDarkTime?.Value);
    }

    [TestMethod]
    [DataRow("LightSwitch.FixedLightTime", "-1")]
    [DataRow("LightSwitch.FixedLightTime", "1440")]
    [DataRow("LightSwitch.FixedDarkTime", "-1")]
    [DataRow("LightSwitch.FixedDarkTime", "1440")]
    public void SetOutOfRangeFixedTimeRejectsWriteWithoutSavingOrAdoptingSolarCache(string settingName, string invalidValue)
    {
        // Leave solar mode for Off so lightTime/darkTime still hold the solar cache.
        var initial = new LightSwitchSettings();
        initial.Properties.ScheduleMode.Value = "Off";
        initial.Properties.LightTime.Value = 367;
        initial.Properties.DarkTime.Value = 1105;
        initial.Properties.FixedLightTime = new IntProperty(450);
        initial.Properties.FixedDarkTime = new IntProperty(1185);
        Seed(initial);
        string beforeJson = ReadSaved().ToJsonString();

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            SetSettingCommandLineCommand.Execute(settingName, invalidValue, _settingsUtils));

        Assert.AreEqual(beforeJson, ReadSaved().ToJsonString());
        Assert.AreEqual(450, SettingsRepository<LightSwitchSettings>.GetInstance(_settingsUtils).SettingsConfig.Properties.FixedLightTime?.Value);
        Assert.AreEqual(1185, SettingsRepository<LightSwitchSettings>.GetInstance(_settingsUtils).SettingsConfig.Properties.FixedDarkTime?.Value);

        SetSettingCommandLineCommand.Execute("LightSwitch.ScheduleMode", "FixedHours", _settingsUtils);
        var enabled = ReadSaved();
        Assert.AreEqual(450, enabled.Properties.LightTime.Value);
        Assert.AreEqual(1185, enabled.Properties.DarkTime.Value);
    }

    private void Seed(LightSwitchSettings settings)
    {
        SettingsRepository<LightSwitchSettings>.GetInstance(_settingsUtils).SettingsConfig = settings;
        _settingsUtils.SaveSettings(settings.ToJsonString(), LightSwitchSettings.ModuleName);
    }

    private LightSwitchSettings ReadSaved() =>
        _settingsUtils.GetSettings<LightSwitchSettings>(LightSwitchSettings.ModuleName);
}
