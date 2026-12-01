// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.DSC.Commands;
using PowerToys.DSC.DSCResources;
using PowerToys.DSC.Models;
using PowerToys.DSC.Models.FunctionData;
using PowerToys.DSC.Models.KeyboardManager;
using PowerToys.DSC.Models.ResourceObjects;

namespace PowerToys.DSC.UnitTests.ProfileResourceTests;

[TestClass]
public sealed class ProfileResourceKeyboardManagerTest : BaseDscTest
{
    private const string DefaultProfileFileName = "default.json";
    private const string WorkProfileFileName = "work.json";
    private const string DeviceProfilesFileName = "deviceProfiles.json";

    private static readonly SettingsUtils _settingsUtils = SettingsUtils.Default;

    private static readonly JsonSerializerOptions _profileSerializerOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Dictionary<string, string> _originalFiles = [];
    private Func<bool> _originalIsProcessElevated;

    private static string Module => nameof(ModuleType.KeyboardManager);

    [TestInitialize]
    public void TestInitialize()
    {
        // Set rejects elevated writes and the CI agent runs elevated, so
        // treat the test process as non-elevated while the tests run
        _originalIsProcessElevated = ProfileFunctionData.IsProcessElevated;
        ProfileFunctionData.IsProcessElevated = () => false;

        // Save the actual settings and profile files, then reset to defaults
        foreach (var fileName in new[] { "settings.json", DefaultProfileFileName, WorkProfileFileName, DeviceProfilesFileName })
        {
            var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName);
            _originalFiles[fileName] = File.Exists(path) ? File.ReadAllText(path) : null;
        }

        _settingsUtils.SaveSettings(new KeyboardManagerSettings().ToJsonString(), KeyboardManagerSettings.ModuleName);
        _settingsUtils.SaveSettings(JsonSerializer.Serialize(new KeyboardManagerProfile()), KeyboardManagerSettings.ModuleName, DefaultProfileFileName);
    }

    [TestCleanup]
    public void TestCleanup()
    {
        ProfileFunctionData.IsProcessElevated = _originalIsProcessElevated;

        foreach (var (fileName, content) in _originalFiles)
        {
            var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName);
            if (content != null)
            {
                File.WriteAllText(path, content);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [TestMethod]
    public void Get_Success()
    {
        // Arrange
        var profile = CreateSampleProfileModel();
        SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);

        // Act
        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);
        var state = result.OutputState<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(result.Success);
        AssertProfilesAreEqual(KbmProfileConverter.Canonicalize(profile), state.Profile);
    }

    [TestMethod]
    public void Export_Success()
    {
        // Arrange
        var profile = CreateSampleProfileModel();
        SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);

        // Act
        var result = ExecuteDscCommand<ExportCommand>("--resource", ProfileResource.ResourceName, "--module", Module);
        var state = result.OutputState<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(result.Success);
        AssertProfilesAreEqual(KbmProfileConverter.Canonicalize(profile), state.Profile);
    }

    [TestMethod]
    public void SetWithDiff_Success()
    {
        // Arrange
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(result.Success);
        CollectionAssert.AreEqual(new List<string> { ProfileResourceObject.ProfileJsonPropertyName }, diff);
        AssertProfilesAreEqual(KbmProfileConverter.Canonicalize(CreateSampleProfileModel()), state.Profile);

        // The stored profile uses the exact editor encoding
        var stored = GetProfile(DefaultProfileFileName);
        Assert.AreEqual("20", stored.RemapKeys.InProcessRemapKeys[0].OriginalKeys);
        Assert.AreEqual("27", stored.RemapKeys.InProcessRemapKeys[0].NewRemapKeys);
        Assert.AreEqual("17;16;65", stored.RemapShortcuts.GlobalRemapShortcuts[0].OriginalKeys);
        Assert.AreEqual("17;86", stored.RemapShortcuts.GlobalRemapShortcuts[0].NewRemapKeys);
    }

    [TestMethod]
    public void SetTwice_SecondSetHasNoDiff()
    {
        // Arrange
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var firstResult = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var secondResult = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var (_, firstDiff) = firstResult.OutputStateAndDiff<ProfileResourceObject>();
        var (_, secondDiff) = secondResult.OutputStateAndDiff<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(firstResult.Success);
        Assert.IsTrue(secondResult.Success);
        CollectionAssert.AreEqual(new List<string> { ProfileResourceObject.ProfileJsonPropertyName }, firstDiff);
        CollectionAssert.AreEqual(new List<string>(), secondDiff);
    }

    [TestMethod]
    public void TestWithDiff_Success()
    {
        // Arrange
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsFalse(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string> { ProfileResourceObject.ProfileJsonPropertyName }, diff);

        // Test must not modify the profile
        Assert.AreEqual(0, GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    [TestMethod]
    public void TestWithoutDiff_Success()
    {
        // Arrange
        var profile = CreateSampleProfileModel();
        SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);
        var input = CreateInputResourceObject(profile);

        // Act
        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string>(), diff);
    }

    [TestMethod]
    public void Set_InvalidProfile_FailsAndLeavesFileUntouched()
    {
        // Arrange
        var input = /*lang=json,strict*/ """{"profile":{"keys":[{"from":"CapsLok","to":"Esc"}]}}""";

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var messages = result.Messages();

        // Assert
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.Contains(messages[0].Message, "Invalid key name 'CapsLok'");
        Assert.AreEqual(0, GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{}""", "'profile' is required")]
    [DataRow(/*lang=json,strict*/ """{"profile":null}""", "'profile' is required")]
    [DataRow(/*lang=json,strict*/ """{"profile":[]}""", "'profile' must be an object")]
    [DataRow(/*lang=json,strict*/ """{"profile":{"keys":null}}""", "'profile.keys' must be an array")]
    [DataRow(/*lang=json,strict*/ """{"profile":{"shortcuts":[null]}}""", "'profile.shortcuts[0]' must be an object")]
    public void Set_MalformedInput_FailsAndLeavesFileUntouched(string input, string expectedError)
    {
        // Arrange: a stored remapping that a bad input must not erase
        SaveProfile(KbmProfileConverter.ToProfile(CreateSampleProfileModel()), DefaultProfileFileName);

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var messages = result.Messages();

        // Assert
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.Contains(messages[0].Message, expectedError);
        Assert.AreEqual(1, GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    [TestMethod]
    public void Export_MalformedStoredEntry_EmitsWarning()
    {
        // Arrange: a stored profile with one good and one unparsable key entry
        var stored = KbmProfileConverter.ToProfile(CreateSampleProfileModel());
        stored.RemapKeys.InProcessRemapKeys.Add(new KeysDataModel { OriginalKeys = "abc", NewRemapKeys = "27" });
        SaveProfile(stored, DefaultProfileFileName);

        // Act
        var result = ExecuteDscCommand<ExportCommand>("--resource", ProfileResource.ResourceName, "--module", Module);
        var state = result.OutputState<ProfileResourceObject>();
        var messages = result.Messages();

        // Assert: the good entries are exported and the skipped one is reported
        Assert.IsTrue(result.Success);
        AssertProfilesAreEqual(KbmProfileConverter.Canonicalize(CreateSampleProfileModel()), state.Profile);
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Warning, messages[0].Level);
        StringAssert.Contains(messages[0].Message, "Skipping unparsable key remap entry 'abc'");
    }

    [TestMethod]
    public void Set_RespectsActiveConfiguration()
    {
        // Arrange
        var settings = new KeyboardManagerSettings();
        settings.Properties.ActiveConfiguration.Value = Path.GetFileNameWithoutExtension(WorkProfileFileName);
        _settingsUtils.SaveSettings(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(_settingsUtils.SettingsExists(KeyboardManagerSettings.ModuleName, WorkProfileFileName));
        Assert.AreEqual("20", GetProfile(WorkProfileFileName).RemapKeys.InProcessRemapKeys[0].OriginalKeys);
        Assert.AreEqual(0, GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    // The active profile can change between the pretest and the write (device
    // auto-switch, the cycle hotkey). The write must go to the profile that
    // was read and compared, not to whichever profile is active by then.
    [TestMethod]
    public void Set_WritesTheProfileResolvedForThePretest_WhenTheActiveProfileChangesInBetween()
    {
        // Arrange: "default" is active; both profiles are empty
        SaveProfile(new KeyboardManagerProfile(), WorkProfileFileName);
        var data = new ProfileFunctionData(CreateInputResourceObject(CreateSampleProfileModel()), () => false);
        data.GetState();
        Assert.IsFalse(data.TestState());

        // The active profile changes to "work" before the write
        var settings = new KeyboardManagerSettings();
        settings.Properties.ActiveConfiguration.Value = Path.GetFileNameWithoutExtension(WorkProfileFileName);
        _settingsUtils.SaveSettings(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);

        // Act
        data.SetState();

        // Assert: the compared profile was written, the other one is untouched
        Assert.AreEqual("20", GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys[0].OriginalKeys);
        Assert.AreEqual(0, GetProfile(WorkProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    // "deviceProfiles" is Keyboard Manager's keyboard assignment store, not
    // a profile. With it as the active configuration (a hand edit or a
    // restored file), a set must fail instead of writing a profile over it.
    [TestMethod]
    public void Set_ReservedActiveConfiguration_FailsAndLeavesTheStoreUntouched()
    {
        // Arrange
        const string Assignments = /*lang=json,strict*/ """{"autoSwitchEnabled":true,"map":[]}""";
        var storePath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, DeviceProfilesFileName);
        File.WriteAllText(storePath, Assignments);
        var settings = new KeyboardManagerSettings();
        settings.Properties.ActiveConfiguration.Value = Path.GetFileNameWithoutExtension(DeviceProfilesFileName);
        _settingsUtils.SaveSettings(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        var messages = result.Messages();

        // Assert
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.Contains(messages[0].Message, "'deviceProfiles'");
        Assert.AreEqual(Assignments, File.ReadAllText(storePath));
        Assert.AreEqual(0, GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys.Count);
    }

    [TestMethod]
    public void Get_ReservedActiveConfiguration_Fails()
    {
        // Arrange
        var settings = new KeyboardManagerSettings();
        settings.Properties.ActiveConfiguration.Value = "settings";
        _settingsUtils.SaveSettings(settings.ToJsonString(), KeyboardManagerSettings.ModuleName);

        // Act
        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);
        var messages = result.Messages();

        // Assert
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.Contains(messages[0].Message, "'settings'");
    }

    [TestMethod]
    public void Set_SignalsSettingsChangedEvent()
    {
        // Arrange
        using var settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ProfileFunctionData.SettingsEventName);
        settingsEvent.Reset();
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(settingsEvent.WaitOne(TimeSpan.FromSeconds(5)), "The Keyboard Manager settings event was not signaled");
    }

    /// <summary>
    /// Creates the sample friendly profile used by the tests.
    /// </summary>
    private static KbmProfileModel CreateSampleProfileModel()
    {
        return new KbmProfileModel
        {
            Keys = [new() { From = "CapsLock", To = "Esc" }],
            Shortcuts =
            [
                new() { From = "Ctrl+Shift+A", To = "Ctrl+V" },
                new() { From = "Win+O, K", ToText = "chord" },
                new() { From = "Ctrl+Alt+N", To = "Ctrl+S", TargetApp = "notepad.exe", ExactMatch = true },
            ],
        };
    }

    private static string CreateInputResourceObject(KbmProfileModel profile)
    {
        return JsonSerializer.Serialize(new ProfileResourceObject { Profile = profile });
    }

    private static KeyboardManagerProfile GetProfile(string fileName)
    {
        return _settingsUtils.GetSettingsOrDefault<KeyboardManagerProfile>(KeyboardManagerSettings.ModuleName, fileName);
    }

    private static void SaveProfile(KeyboardManagerProfile profile, string fileName)
    {
        _settingsUtils.SaveSettings(JsonSerializer.Serialize(profile, _profileSerializerOptions), KeyboardManagerSettings.ModuleName, fileName);
    }

    private static void AssertProfilesAreEqual(KbmProfileModel expected, KbmProfileModel actual)
    {
        var expectedJson = JsonSerializer.SerializeToNode(expected);
        var actualJson = JsonSerializer.SerializeToNode(actual);
        Assert.IsTrue(JsonNode.DeepEquals(expectedJson, actualJson), $"{expectedJson} != {actualJson}");
    }
}
