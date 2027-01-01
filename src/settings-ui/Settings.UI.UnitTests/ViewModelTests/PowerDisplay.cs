// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PowerDisplay.Models;
using PowerToys.Interop;

namespace ViewModelTests;

// SA1649: file is named PowerDisplay.cs to match the module naming convention used throughout
// ViewModelTests (FancyZones.cs, ColorPicker.cs, etc.).
[TestClass]
public class PowerDisplay
{
    [TestMethod]
    public void MouseWheelMode_DefaultsToDisabled()
    {
        using var viewModel = CreateViewModel(out _);

        Assert.AreEqual(
            (int)MouseWheelControlMode.Disabled,
            viewModel.MouseWheelControlModeIndex);
    }

    [TestMethod]
    public void MouseWheelMode_SetPrimaryDisplay_PersistsAndRoundTrips()
    {
        using var viewModel = CreateViewModel(out var settings);

        viewModel.MouseWheelControlModeIndex = (int)MouseWheelControlMode.PrimaryDisplay;

        Assert.AreEqual(
            MouseWheelControlMode.PrimaryDisplay,
            settings.Properties.MouseWheelControlMode);
        Assert.AreEqual(
            (int)MouseWheelControlMode.PrimaryDisplay,
            viewModel.MouseWheelControlModeIndex);
    }

    [TestMethod]
    public void MouseWheelMode_SetAllDisplays_PersistsAndRoundTrips()
    {
        using var viewModel = CreateViewModel(out var settings);

        viewModel.MouseWheelControlModeIndex = (int)MouseWheelControlMode.AllDisplays;

        Assert.AreEqual(
            MouseWheelControlMode.AllDisplays,
            settings.Properties.MouseWheelControlMode);
        Assert.AreEqual(
            (int)MouseWheelControlMode.AllDisplays,
            viewModel.MouseWheelControlModeIndex);
    }

    // The ComboBox in PowerDisplayPage.xaml binds SelectedIndex straight to the enum value, so the
    // declared item order (Off, Primary display, All displays) is load-bearing. Pin the numbering
    // here: inserting a new mode anywhere but at the end would silently remap existing settings.
    [TestMethod]
    public void MouseWheelMode_EnumValues_MatchComboBoxItemOrder()
    {
        Assert.AreEqual(0, (int)MouseWheelControlMode.Disabled);
        Assert.AreEqual(1, (int)MouseWheelControlMode.PrimaryDisplay);
        Assert.AreEqual(2, (int)MouseWheelControlMode.AllDisplays);
    }

    [TestMethod]
    public void MouseWheelMode_UnsupportedIndex_IsIgnored()
    {
        using var viewModel = CreateViewModel(out var settings);
        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.MouseWheelControlModeIndex = 99;

        Assert.AreEqual(
            MouseWheelControlMode.Disabled,
            settings.Properties.MouseWheelControlMode);
        CollectionAssert.Contains(
            changedProperties,
            nameof(PowerDisplayViewModel.MouseWheelControlModeIndex));
    }

    [TestMethod]
    [DataRow(nameof(MonitorInfo.EnableContrast))]
    [DataRow(nameof(MonitorInfo.EnableVolume))]
    [DataRow(nameof(MonitorInfo.EnableInputSource))]
    [DataRow(nameof(MonitorInfo.EnableRotation))]
    [DataRow(nameof(MonitorInfo.EnableRefreshRate))]
    [DataRow(nameof(MonitorInfo.EnableColorTemperature))]
    [DataRow(nameof(MonitorInfo.EnablePowerState))]
    [DataRow(nameof(MonitorInfo.IsHidden))]
    public void MonitorUserPreference_ChangesSaveAndSendOnce(string propertyName)
    {
        var monitor = CreateMonitor();
        var namedEvents = new List<string>();
        var operationOrder = new List<string>();
        using var viewModel = CreateViewModel(out _, out var settingsUtils, out var ipcMessages, monitor, namedEvents: namedEvents, operationOrder: operationOrder);
        var property = typeof(MonitorInfo).GetProperty(propertyName);
        var newValue = !(bool)property.GetValue(monitor);

        property.SetValue(monitor, newValue);

        settingsUtils.Verify(
            utils => utils.SaveSettings(It.IsAny<string>(), PowerDisplaySettings.ModuleName, SettingsUtils.DefaultFileName),
            Times.Once);
        Assert.AreEqual(1, ipcMessages.Count);
        Assert.AreEqual(1, namedEvents.Count);
        Assert.AreEqual("save,ipc,signal", string.Join(',', operationOrder));
        Assert.AreEqual(newValue, (bool)property.GetValue(GetSavedSettings(settingsUtils).Properties.Monitors.Single()));
    }

    [TestMethod]
    public void MonitorRuntimeAndDerivedProperties_DoNotSaveOrSend()
    {
        var monitor = CreateMonitor();
        var namedEvents = new List<string>();
        using var viewModel = CreateViewModel(out _, out var settingsUtils, out var ipcMessages, monitor, namedEvents: namedEvents);

        monitor.Name = "Updated monitor";
        monitor.CurrentBrightness = 75;
        monitor.ColorTemperatureVcp = 0x08;
        monitor.SupportsColorTemperature = false;
        monitor.CapabilitiesRaw = "(vcp(10))";
        monitor.ReplaceVcpCodesFormatted([]);

        settingsUtils.Verify(
            utils => utils.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
        Assert.AreEqual(0, ipcMessages.Count);
        Assert.AreEqual(0, namedEvents.Count);
    }

    [TestMethod]
    public void ReloadMonitors_ChangedUserPreferencesDoNotSaveOrSend()
    {
        var monitor = CreateMonitor();
        Action reloadMonitors = null;
        var namedEvents = new List<string>();
        using var viewModel = CreateViewModel(
            out _,
            out var settingsUtils,
            out var ipcMessages,
            monitor,
            (_, callback) => reloadMonitors = callback,
            namedEvents);
        var updatedSettings = new PowerDisplaySettings();
        var updatedMonitor = CreateMonitor();
        updatedMonitor.EnableColorTemperature = true;
        updatedMonitor.EnableInputSource = true;
        updatedMonitor.CapabilitiesRaw = "(vcp(10 14(05 08) 60(11)))";
        updatedSettings.Properties.Monitors.Add(updatedMonitor);
        settingsUtils.Setup(utils => utils.GetSettingsOrDefault<PowerDisplaySettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(updatedSettings);

        reloadMonitors();

        Assert.AreSame(monitor, viewModel.Monitors.Single());
        Assert.IsTrue(monitor.EnableColorTemperature);
        Assert.IsTrue(monitor.EnableInputSource);
        Assert.AreEqual(updatedMonitor.CapabilitiesRaw, monitor.CapabilitiesRaw);
        settingsUtils.Verify(
            utils => utils.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
        Assert.AreEqual(0, ipcMessages.Count);
        Assert.AreEqual(0, namedEvents.Count);
    }

    [TestMethod]
    public void FollowBuiltInDisplayBrightness_Toggle_SavesAndSignalsOnce()
    {
        var namedEvents = new List<string>();
        var operationOrder = new List<string>();
        using var viewModel = CreateViewModel(out var settings, out var settingsUtils, out var ipcMessages, namedEvents: namedEvents, operationOrder: operationOrder);

        Assert.IsFalse(viewModel.FollowBuiltInDisplayBrightness);

        viewModel.FollowBuiltInDisplayBrightness = true;

        Assert.IsTrue(settings.Properties.FollowBuiltInDisplayBrightness);
        Assert.IsTrue(GetSavedSettings(settingsUtils).Properties.FollowBuiltInDisplayBrightness);
        Assert.AreEqual(1, ipcMessages.Count);

        // The running PowerDisplay instance reloads the flag only on this named event, after the save.
        CollectionAssert.AreEqual(new[] { Constants.SettingsUpdatedPowerDisplayEvent() }, namedEvents);
        Assert.AreEqual("save,ipc,signal", string.Join(',', operationOrder));

        // Setting the same value again is a no-op: no extra save, IPC message or signal.
        viewModel.FollowBuiltInDisplayBrightness = true;
        settingsUtils.Verify(
            utils => utils.SaveSettings(It.IsAny<string>(), PowerDisplaySettings.ModuleName, SettingsUtils.DefaultFileName),
            Times.Once);
        Assert.AreEqual(1, ipcMessages.Count);
        Assert.AreEqual(1, namedEvents.Count);
        Assert.AreEqual("save,ipc,signal", string.Join(',', operationOrder));
    }

    [TestMethod]
    public void SettingsSave_SharedFlyoutSettings_PreservesExclusions()
    {
        using var viewModel = CreateViewModel(out var settings, out var settingsUtils, out var ipcMessages);
        settings.Properties.ExcludedFromSyncMonitorIds.Add("MON1");
        settings.Properties.LinkedLevelsActive = true;
        settingsUtils.Setup(utils => utils.GetSettingsOrDefault<PowerDisplaySettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(settings);

        viewModel.MouseWheelControlModeIndex = (int)MouseWheelControlMode.PrimaryDisplay;

        var saved = GetSavedSettings(settingsUtils);
        Assert.IsTrue(saved.Properties.LinkedLevelsActive);
        Assert.AreEqual("MON1", settings.Properties.ExcludedFromSyncMonitorIds.Single());
        Assert.AreEqual("MON1", saved.Properties.ExcludedFromSyncMonitorIds.Single());
        Assert.AreEqual(1, ipcMessages.Count);
    }

    [TestMethod]
    public void ReloadMonitors_SharedSettingsPreservesLegacyEntriesAndVisibleBindings()
    {
        var monitor = CreateMonitor();
        Action reloadMonitors = null;
        using var viewModel = CreateViewModel(
            out var settings,
            out var settingsUtils,
            out var ipcMessages,
            monitor,
            (_, callback) => reloadMonitors = callback);
        var monitors = viewModel.Monitors;
        var legacy = new MonitorInfo { Id = "LegacyMonitor" };
        settings.Properties.Monitors.Add(legacy);
        settingsUtils.Setup(utils => utils.GetSettingsOrDefault<PowerDisplaySettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(settings);

        reloadMonitors();

        Assert.AreSame(monitors, viewModel.Monitors);
        Assert.AreSame(monitor, viewModel.Monitors.Single());
        Assert.AreEqual(2, settings.Properties.Monitors.Count);
        Assert.IsTrue(settings.Properties.Monitors.Contains(legacy));
        settingsUtils.Verify(
            utils => utils.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
        Assert.AreEqual(0, ipcMessages.Count);

        monitor.EnableContrast = true;

        var saved = GetSavedSettings(settingsUtils);
        Assert.AreEqual(2, saved.Properties.Monitors.Count);
        Assert.IsTrue(saved.Properties.Monitors.Any(item => item.Id == legacy.Id));
        Assert.IsTrue(saved.Properties.Monitors.Single(item => item.Id == monitor.Id).EnableContrast);
        Assert.AreEqual(1, ipcMessages.Count);
    }

    [TestMethod]
    public void CustomVcpMappings_AddUpdateDeletePreserveSettingsCollectionAndSaveEachChangeOnce()
    {
        using var viewModel = CreateViewModel(out var settings, out var settingsUtils, out var ipcMessages);
        var persistedMappings = settings.Properties.CustomVcpMappings;
        var first = new CustomVcpValueMapping { VcpCode = 0x60, Value = 0x11, CustomName = "HDMI" };
        var replacement = new CustomVcpValueMapping { VcpCode = 0x60, Value = 0x12, CustomName = "DisplayPort" };

        viewModel.AddCustomVcpMapping(first);

        Assert.AreSame(persistedMappings, settings.Properties.CustomVcpMappings);
        Assert.AreEqual(first.CustomName, GetSavedSettings(settingsUtils).Properties.CustomVcpMappings.Single().CustomName);
        Assert.AreEqual(1, ipcMessages.Count);
        settingsUtils.Invocations.Clear();
        ipcMessages.Clear();

        viewModel.UpdateCustomVcpMapping(first, replacement);

        Assert.AreSame(persistedMappings, settings.Properties.CustomVcpMappings);
        Assert.AreEqual(replacement.CustomName, GetSavedSettings(settingsUtils).Properties.CustomVcpMappings.Single().CustomName);
        Assert.AreEqual(1, ipcMessages.Count);
        settingsUtils.Invocations.Clear();
        ipcMessages.Clear();

        viewModel.DeleteCustomVcpMapping(replacement);

        Assert.AreSame(persistedMappings, settings.Properties.CustomVcpMappings);
        Assert.AreEqual(0, GetSavedSettings(settingsUtils).Properties.CustomVcpMappings.Count);
        Assert.AreEqual(0, viewModel.CustomVcpMappings.Count);
        Assert.AreEqual(1, ipcMessages.Count);
    }

    [TestMethod]
    public void CanAddProfile_IsFalseWhenNoMonitorsDetected()
    {
        using var viewModel = CreateViewModel(out _, out _, out _, enabled: true);

        Assert.IsTrue(viewModel.CanUseProfiles);
        Assert.IsFalse(viewModel.HasMonitors);
        Assert.IsFalse(viewModel.CanAddProfile);
    }

    [TestMethod]
    public void CanAddProfile_RequiresEnabledModuleAndMonitors()
    {
        using var disabledViewModel = CreateViewModel(out _, out _, out _, CreateMonitor(), enabled: false);

        Assert.IsTrue(disabledViewModel.HasMonitors);
        Assert.IsFalse(disabledViewModel.CanUseProfiles);
        Assert.IsFalse(disabledViewModel.CanAddProfile);

        var generalSettings = new GeneralSettings();
        using var viewModel = CreateViewModel(
            out _,
            out _,
            out _,
            CreateMonitor(),
            enabled: true,
            generalSettings: generalSettings);
        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        Assert.IsTrue(viewModel.HasMonitors);
        Assert.IsTrue(viewModel.CanUseProfiles);
        Assert.IsTrue(viewModel.CanAddProfile);

        viewModel.IsEnabled = false;

        Assert.IsFalse(viewModel.CanUseProfiles);
        Assert.IsFalse(viewModel.CanAddProfile);
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.CanAddProfile));

        changedProperties.Clear();
        generalSettings.Enabled.PowerDisplay = true;
        viewModel.RefreshEnabledState();

        Assert.IsTrue(viewModel.CanUseProfiles);
        Assert.IsTrue(viewModel.CanAddProfile);
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.CanAddProfile));
    }

    [TestMethod]
    public void CanAddProfile_UpdatesAndNotifiesWhenMonitorsReloaded()
    {
        Action reloadMonitors = null;
        using var viewModel = CreateViewModel(
            out _,
            out var settingsUtils,
            out _,
            waitForEventLoop: (_, callback) => reloadMonitors = callback,
            enabled: true);
        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        Assert.IsFalse(viewModel.HasMonitors);
        Assert.IsFalse(viewModel.CanAddProfile);

        var settingsWithMonitor = new PowerDisplaySettings();
        settingsWithMonitor.Properties.Monitors.Add(CreateMonitor());
        settingsUtils.Setup(utils => utils.GetSettingsOrDefault<PowerDisplaySettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(settingsWithMonitor);

        reloadMonitors();

        Assert.IsTrue(viewModel.HasMonitors);
        Assert.IsTrue(viewModel.CanAddProfile);
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.HasMonitors));
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.CanAddProfile));

        changedProperties.Clear();
        settingsUtils.Setup(utils => utils.GetSettingsOrDefault<PowerDisplaySettings>(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(new PowerDisplaySettings());

        reloadMonitors();

        Assert.IsFalse(viewModel.HasMonitors);
        Assert.IsFalse(viewModel.CanAddProfile);
        Assert.IsTrue(viewModel.CanUseProfiles);
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.HasMonitors));
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.CanAddProfile));
    }

    [TestMethod]
    public void ActivationShortcut_ResetRestoresDefaultAndSignalsModule()
    {
        var namedEvents = new List<string>();
        using var viewModel = CreateViewModel(out var settings, out var settingsUtils, out var ipcMessages, namedEvents: namedEvents);

        viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x50); // Ctrl+Alt+P
        settingsUtils.Invocations.Clear();
        ipcMessages.Clear();
        namedEvents.Clear();

        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.ActivationShortcut = null;

        var expected = settings.Properties.DefaultActivationShortcut;
        Assert.IsNotNull(viewModel.ActivationShortcut);
        Assert.AreEqual(expected.Win, viewModel.ActivationShortcut.Win);
        Assert.AreEqual(expected.Ctrl, viewModel.ActivationShortcut.Ctrl);
        Assert.AreEqual(expected.Alt, viewModel.ActivationShortcut.Alt);
        Assert.AreEqual(expected.Shift, viewModel.ActivationShortcut.Shift);
        Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
        var firstRead = viewModel.ActivationShortcut;
        var secondRead = viewModel.ActivationShortcut;
        Assert.AreSame(firstRead, secondRead);
        Assert.AreSame(firstRead, viewModel.GetAllHotkeySettings()[PowerDisplaySettings.ModuleName].Single());
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.ActivationShortcut));
        Assert.AreEqual(1, ipcMessages.Count);
        Assert.AreEqual(1, namedEvents.Count);

        var saved = GetSavedSettings(settingsUtils);
        Assert.AreEqual(expected.Code, saved.Properties.ActivationShortcut.Code);
        Assert.AreEqual(expected.Win, saved.Properties.ActivationShortcut.Win);
        Assert.AreEqual(expected.Ctrl, saved.Properties.ActivationShortcut.Ctrl);
        Assert.AreEqual(expected.Alt, saved.Properties.ActivationShortcut.Alt);
        Assert.AreEqual(expected.Shift, saved.Properties.ActivationShortcut.Shift);

        // Resetting when already at the default must still notify so ShortcutControl receives the value back.
        changedProperties.Clear();
        viewModel.ActivationShortcut = null;

        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.ActivationShortcut));
        Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
    }

    [TestMethod]
    public void ActivationShortcut_ClearAssignsEmptyHotkey()
    {
        var namedEvents = new List<string>();
        using var viewModel = CreateViewModel(out _, out var settingsUtils, out var ipcMessages, namedEvents: namedEvents);

        var changedProperties = new List<string>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.ActivationShortcut = new HotkeySettings();

        Assert.IsNotNull(viewModel.ActivationShortcut);
        Assert.IsTrue(viewModel.ActivationShortcut.IsEmpty());
        Assert.AreEqual(0, viewModel.ActivationShortcut.Code);
        CollectionAssert.Contains(changedProperties, nameof(PowerDisplayViewModel.ActivationShortcut));
        Assert.AreEqual(1, ipcMessages.Count);
        Assert.AreEqual(1, namedEvents.Count);
        Assert.IsTrue(GetSavedSettings(settingsUtils).Properties.ActivationShortcut.IsEmpty());
    }

    private static MonitorInfo CreateMonitor()
    {
        return new MonitorInfo
        {
            Id = @"\\?\DISPLAY#TEST001#1",
            SupportsColorTemperature = true,
            ColorTemperatureVcp = 0x05,
            VcpCodesFormatted = new List<VcpCodeDisplayInfo>
            {
                new()
                {
                    Code = "0x14",
                    ValueList = new()
                    {
                        new() { Value = "0x05", Name = "6500 K" },
                        new() { Value = "0x08", Name = "9300 K" },
                    },
                },
            },
        };
    }

    private static PowerDisplaySettings GetSavedSettings(Mock<SettingsUtils> settingsUtils)
    {
        var save = settingsUtils.Invocations.Single(invocation => invocation.Method.Name == nameof(SettingsUtils.SaveSettings));
        return JsonSerializer.Deserialize((string)save.Arguments[0], SettingsSerializationContext.Default.PowerDisplaySettings);
    }

    private static PowerDisplayViewModel CreateViewModel(out PowerDisplaySettings settings)
        => CreateViewModel(out settings, out _, out _);

    private static PowerDisplayViewModel CreateViewModel(
        out PowerDisplaySettings settings,
        out Mock<SettingsUtils> settingsUtils,
        out List<string> ipcMessages,
        MonitorInfo monitor = null,
        Action<string, Action> waitForEventLoop = null,
        List<string> namedEvents = null,
        List<string> operationOrder = null,
        bool enabled = false,
        GeneralSettings generalSettings = null)
    {
        var powerDisplaySettingsUtils =
            ISettingsUtilsMocks.GetStubSettingsUtils<PowerDisplaySettings>();
        var generalSettingsUtils =
            ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
        if (generalSettings != null)
        {
            generalSettingsUtils
                .Setup(utils => utils.GetSettingsOrDefault<GeneralSettings>(It.IsAny<string>(), It.IsAny<string>()))
                .Returns(generalSettings);
        }

        var generalRepository = new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(
            generalSettingsUtils.Object);
        generalRepository.SettingsConfig.Enabled.PowerDisplay = enabled;

        settings = powerDisplaySettingsUtils.Object.GetSettingsOrDefault<PowerDisplaySettings>(
            PowerDisplaySettings.ModuleName);
        if (monitor != null)
        {
            settings.Properties.Monitors.Add(monitor);
        }

        settingsUtils = powerDisplaySettingsUtils;
        var messages = new List<string>();
        ipcMessages = messages;
        var events = namedEvents ?? new List<string>();
        var operations = operationOrder ?? new List<string>();
        powerDisplaySettingsUtils.Setup(utils => utils.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string, string>((_, _, _) => operations.Add("save"));

        return new PowerDisplayViewModel(
            powerDisplaySettingsUtils.Object,
            generalRepository,
            new BackCompatTestProperties.MockSettingsRepository<PowerDisplaySettings>(
                powerDisplaySettingsUtils.Object),
            message =>
            {
                messages.Add(message);
                operations.Add("ipc");
                return 0;
            },
            waitForEventLoop ?? ((_, _) => { }),
            eventName =>
            {
                events.Add(eventName);
                operations.Add("signal");
            });
    }
}
