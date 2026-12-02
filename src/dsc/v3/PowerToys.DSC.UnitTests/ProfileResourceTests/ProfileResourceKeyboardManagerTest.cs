// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using PowerToys.DSC.UnitTests.Models;

namespace PowerToys.DSC.UnitTests.ProfileResourceTests;

[TestClass]
public sealed class ProfileResourceKeyboardManagerTest : BaseDscTest
{
    private const string DefaultProfileFileName = "default.json";
    private const string WorkProfileFileName = "work.json";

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
        foreach (var fileName in new[] { "settings.json", DefaultProfileFileName, WorkProfileFileName })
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

    // Remappings that send a sequence of keys are written by hand and this
    // resource does not model them: changing an ordinary remapping must keep
    // the stored list exactly as it was, entries the engine skips included.
    [TestMethod]
    public void Set_KeepsTheStoredSequenceRemapsUnchanged()
    {
        // Arrange: A -> B, and a hand-written list (one valid entry, one the engine skips)
        const string sequences = "[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"},{\"originalKeys\":\"113\",\"newRemapKeys\":\"27;0x1A\",\"note\":\"typo\"}]";
        WriteProfileText(DefaultProfileFileName, "{\"remapKeys\":{\"inProcess\":[{\"originalKeys\":\"65\",\"newRemapKeys\":\"66\"}],\"inProcessSequence\":" + sequences + "},\"remapKeysToText\":{\"inProcess\":[]},\"remapShortcuts\":{\"global\":[],\"appSpecific\":[]},\"remapShortcutsToText\":{\"global\":[],\"appSpecific\":[]}}");
        var input = CreateInputResourceObject(new KbmProfileModel { Keys = [new() { From = "A", To = "C" }] });

        // Act: A -> C
        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(result.Success);
        var stored = ReadProfileNode(DefaultProfileFileName);
        Assert.AreEqual("67", stored["remapKeys"]["inProcess"][0]["newRemapKeys"].GetValue<string>());
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(sequences), stored["remapKeys"]["inProcessSequence"]), stored.ToJsonString());
    }

    // A value of another type is not this resource's to judge: it is kept as it is.
    [TestMethod]
    public void Set_KeepsAStoredSequenceValueOfAnyType()
    {
        WriteProfileText(DefaultProfileFileName, "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":\"not a list\"}}");
        var input = CreateInputResourceObject(new KbmProfileModel { Keys = [new() { From = "A", To = "C" }] });

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success);
        Assert.AreEqual("not a list", ReadProfileNode(DefaultProfileFileName)["remapKeys"]["inProcessSequence"].GetValue<string>());
    }

    // No list before, no list after: nothing is added.
    [TestMethod]
    public void Set_WithoutStoredSequenceRemaps_AddsNone()
    {
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(ReadProfileNode(DefaultProfileFileName)["remapKeys"].AsObject().ContainsKey("inProcessSequence"));
    }

    // A profile file that cannot be opened right now must not be replaced
    // without its list: the operation fails and the file stays as it was.
    [TestMethod]
    public void Set_WhenTheProfileCannotBeRead_FailsAndLeavesTheFile()
    {
        const string original = "{\"remapKeys\":{\"inProcess\":[],\"inProcessSequence\":[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"}]}}";
        WriteProfileText(DefaultProfileFileName, original);
        var input = CreateInputResourceObject(new KbmProfileModel { Keys = [new() { From = "A", To = "C" }] });
        var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, DefaultProfileFileName);

        DscExecuteResult result;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);
        }

        Assert.IsFalse(result.Success);
        Assert.AreEqual(original, File.ReadAllText(path));

        // The file is intact, only in use: the one error line says that it
        // could not be read, and does not advise to correct or delete it
        var messages = result.Messages();
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.StartsWith(messages[0].Message, GetResourceString("ProfileUnreadableError", DefaultProfileFileName + ": "));
        Assert.IsFalse(messages[0].Message.Contains("delete", StringComparison.OrdinalIgnoreCase), messages[0].Message);
    }

    // Key sequences are written into the profile by hand, so a slip in the
    // file is to be expected. The first profile is cut off in the middle;
    // the second has a number where an ordinary remapping needs a string,
    // which the engine skips while it still loads the sequences. No verb
    // may replace such a file: reading it used to store an empty profile
    // in its place, for get, test and export as well.
    private const string CutOffProfile = "{\"remapKeys\":{\"inProcess\":[{\"originalKeys\":\"65\",\"newRemapKeys\":\"66\"}],\"inProcessSequence\":[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"}";

    private const string WrongTypeProfile = "{\"remapKeys\":{\"inProcess\":[{\"originalKeys\":65,\"newRemapKeys\":\"66\"}],\"inProcessSequence\":[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"}]},\"remapKeysToText\":{\"inProcess\":[]},\"remapShortcuts\":{\"global\":[],\"appSpecific\":[]},\"remapShortcutsToText\":{\"global\":[],\"appSpecific\":[]}}";

    [DataTestMethod]
    [DataRow(CutOffProfile)]
    [DataRow(WrongTypeProfile)]
    public void Get_WhenTheProfileCannotBeParsed_FailsAndLeavesTheFile(string stored)
    {
        WriteProfileText(DefaultProfileFileName, stored);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        AssertProfileWasLeftAndReportedAsUnreadable(result, stored);
    }

    [DataTestMethod]
    [DataRow(CutOffProfile)]
    [DataRow(WrongTypeProfile)]
    public void Export_WhenTheProfileCannotBeParsed_FailsAndLeavesTheFile(string stored)
    {
        WriteProfileText(DefaultProfileFileName, stored);

        var result = ExecuteDscCommand<ExportCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        AssertProfileWasLeftAndReportedAsUnreadable(result, stored);
    }

    [DataTestMethod]
    [DataRow(CutOffProfile)]
    [DataRow(WrongTypeProfile)]
    public void Test_WhenTheProfileCannotBeParsed_FailsAndLeavesTheFile(string stored)
    {
        WriteProfileText(DefaultProfileFileName, stored);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        AssertProfileWasLeftAndReportedAsUnreadable(result, stored);
    }

    // Set does not put the desired state in the place of a profile it could
    // not read: the key sequences in it could not be carried over.
    [DataTestMethod]
    [DataRow(CutOffProfile)]
    [DataRow(WrongTypeProfile)]
    public void Set_WhenTheProfileCannotBeParsed_FailsAndLeavesTheFile(string stored)
    {
        WriteProfileText(DefaultProfileFileName, stored);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        AssertProfileWasLeftAndReportedAsUnreadable(result, stored);
    }

    // Reading the state of a profile that does not exist reports an empty
    // profile and does not create the file.
    [TestMethod]
    public void Get_WhenTheProfileDoesNotExist_DoesNotCreateIt()
    {
        var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, DefaultProfileFileName);
        File.Delete(path);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);
        var state = result.OutputState<ProfileResourceObject>();

        Assert.IsTrue(result.Success);
        Assert.IsFalse(File.Exists(path));
        AssertProfilesAreEqual(new KbmProfileModel(), state.Profile);
    }

    // A profile file that holds nothing (no bytes, only NUL characters as
    // a write that was cut short leaves them, or only white space) has
    // nothing in it that could be lost: it is read as an empty profile,
    // like a missing one, and reading it still does not change it.
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    public void Get_WhenTheProfileHoldsNothing_ReportsAnEmptyProfileAndLeavesTheFile(string kind)
    {
        var stored = ContentThatHoldsNothing(kind);
        WriteProfileText(DefaultProfileFileName, stored);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        Assert.IsTrue(result.Success, result.Error);
        AssertProfilesAreEqual(new KbmProfileModel(), result.OutputState<ProfileResourceObject>().Profile);
        Assert.AreEqual(stored, ReadProfileText(DefaultProfileFileName));
    }

    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    public void Test_WhenTheProfileHoldsNothing_ReportsADifferenceAndLeavesTheFile(string kind)
    {
        var stored = ContentThatHoldsNothing(kind);
        WriteProfileText(DefaultProfileFileName, stored);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success, result.Error);
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();
        Assert.IsFalse(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string> { ProfileResourceObject.ProfileJsonPropertyName }, diff);
        Assert.AreEqual(stored, ReadProfileText(DefaultProfileFileName));
    }

    // Set writes the desired state over a profile file that holds nothing,
    // so that applying a configuration ends in the desired state without
    // the file having to be deleted by hand first.
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    public void Set_WhenTheProfileHoldsNothing_WritesTheDesiredState(string kind)
    {
        WriteProfileText(DefaultProfileFileName, ContentThatHoldsNothing(kind));
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual("20", GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys[0].OriginalKeys);
    }

    // NUL characters after the JSON text (the same kind of damage) are
    // ignored by get and test; Set reads the stored sequences the same way,
    // so it does not refuse a file the other verbs accept, and keeps the list.
    [TestMethod]
    public void Set_WhenTheProfileEndsInNulCharacters_KeepsTheStoredSequenceRemaps()
    {
        const string sequences = "[{\"originalKeys\":\"112\",\"newRemapKeys\":\"65;66\"}]";
        WriteProfileText(DefaultProfileFileName, "{\"remapKeys\":{\"inProcess\":[{\"originalKeys\":\"65\",\"newRemapKeys\":\"66\"}],\"inProcessSequence\":" + sequences + "},\"remapKeysToText\":{\"inProcess\":[]},\"remapShortcuts\":{\"global\":[],\"appSpecific\":[]},\"remapShortcutsToText\":{\"global\":[],\"appSpecific\":[]}}" + new string('\0', 16));
        var input = CreateInputResourceObject(new KbmProfileModel { Keys = [new() { From = "A", To = "C" }] });

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success, result.Error);
        var stored = ReadProfileNode(DefaultProfileFileName);
        Assert.AreEqual("67", stored["remapKeys"]["inProcess"][0]["newRemapKeys"].GetValue<string>());
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(sequences), stored["remapKeys"]["inProcessSequence"]), stored.ToJsonString());
    }

    // Reading the state reads the module's settings.json (for the name of
    // the active profile) without writing it: a missing one is not created.
    [TestMethod]
    public void Get_WhenTheModuleSettingsDoNotExist_DoesNotCreateThem()
    {
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        File.Delete(settingsPath);
        SaveProfile(KbmProfileConverter.ToProfile(CreateSampleProfileModel()), DefaultProfileFileName);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        Assert.IsFalse(File.Exists(settingsPath), "settings.json was created by a read");
        Assert.IsTrue(result.Success, result.Error);
        AssertProfilesAreEqual(KbmProfileConverter.Canonicalize(CreateSampleProfileModel()), result.OutputState<ProfileResourceObject>().Profile);
    }

    // A settings.json that holds something and cannot be parsed is not
    // replaced by defaults (the name of the active profile is in it): the
    // verb fails with the one error line and the file stays as it was.
    [TestMethod]
    public void Get_WhenTheModuleSettingsCannotBeParsed_FailsAndLeavesThem()
    {
        const string stored = "{\"properties\":{\"activeConfiguration\":{\"value\":\"work\"}";
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        File.WriteAllText(settingsPath, stored);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        Assert.AreEqual(stored, File.ReadAllText(settingsPath));
        Assert.IsFalse(result.Success);
        Assert.AreEqual(string.Empty, result.Output);
        var messages = result.Messages();
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);
        StringAssert.StartsWith(messages[0].Message, GetResourceString("ProfileUnreadableError", SettingsUtils.DefaultFileName + ": "));

        // settings.json is not a profile: deleting it would not "start from
        // an empty profile", so that advice is not given here
        Assert.IsFalse(messages[0].Message.Contains("delete", StringComparison.OrdinalIgnoreCase), messages[0].Message);
    }

    // Applying a configuration again must leave a settings.json the engine
    // can use, also when the profile is in the desired state already and is
    // not written: without that file the engine cannot resolve the active
    // profile and loads no remapping. The file is written when it is
    // missing, holds nothing, or holds the JSON value null.
    [DataTestMethod]
    [DataRow("missing")]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    [DataRow("jsonNull")]
    public void Set_WhenTheProfileIsInTheDesiredState_StillWritesModuleSettingsTheEngineCannotUse(string kind)
    {
        var profile = CreateSampleProfileModel();
        SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);
        var profileBefore = ReadProfileText(DefaultProfileFileName);
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        if (kind == "missing")
        {
            File.Delete(settingsPath);
        }
        else
        {
            File.WriteAllText(settingsPath, kind == "jsonNull" ? "null" : ContentThatHoldsNothing(kind));
        }

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", CreateInputResourceObject(profile));

        Assert.IsTrue(result.Success, result.Error);
        var (_, diff) = result.OutputStateAndDiff<ProfileResourceObject>();
        CollectionAssert.AreEqual(new List<string>(), diff);
        Assert.IsTrue(File.Exists(settingsPath), "settings.json was not written");
        Assert.IsNotNull(JsonNode.Parse(File.ReadAllText(settingsPath))?["properties"], "settings.json was not written with defaults");
        Assert.AreEqual(profileBefore, ReadProfileText(DefaultProfileFileName), "the profile was in the desired state and is not rewritten");
    }

    // The same state is left alone by test: only set writes. But test says
    // "not in the desired state" (without a difference in the profile), so
    // that a caller that runs set only after a failed test gets the file.
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("jsonNull")]
    public void Test_WhenTheModuleSettingsHoldNothing_LeavesThemAndIsNotInDesiredState(string kind)
    {
        var profile = CreateSampleProfileModel();
        SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        var stored = kind == "jsonNull" ? "null" : ContentThatHoldsNothing(kind);
        File.WriteAllText(settingsPath, stored);

        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", CreateInputResourceObject(profile));

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(stored, File.ReadAllText(settingsPath));
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();
        Assert.IsFalse(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string>(), diff);
    }

    // A profile file that holds nothing and an empty desired profile: the
    // profiles are equal, but set would write the file, so test says "not
    // in the desired state" and leaves the file.
    [TestMethod]
    public void Test_WhenTheProfileHoldsNothingAndTheDesiredProfileIsEmpty_IsNotInDesiredState()
    {
        WriteProfileText(DefaultProfileFileName, string.Empty);

        var result = ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", CreateInputResourceObject(new KbmProfileModel()));

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(string.Empty, ReadProfileText(DefaultProfileFileName));
        var (state, diff) = result.OutputStateAndDiff<ProfileResourceObject>();
        Assert.IsFalse(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string>(), diff);
    }

    // A profile file that holds nothing is read as an empty profile, but it
    // is not a file the engine can load. Set writes it also when the
    // desired profile is empty, i.e. when the comparison finds no difference.
    [DataTestMethod]
    [DataRow("empty")]
    [DataRow("nulls")]
    [DataRow("whitespace")]
    public void Set_WhenTheProfileHoldsNothingAndTheDesiredProfileIsEmpty_WritesAnEmptyProfile(string kind)
    {
        WriteProfileText(DefaultProfileFileName, ContentThatHoldsNothing(kind));
        var input = CreateInputResourceObject(new KbmProfileModel());

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success, result.Error);
        var (_, diff) = result.OutputStateAndDiff<ProfileResourceObject>();
        CollectionAssert.AreEqual(new List<string>(), diff);
        var stored = JsonNode.Parse(ReadProfileText(DefaultProfileFileName));
        Assert.IsNotNull(stored?["remapKeys"], "the profile file was not written");
    }

    // Set writes a settings.json that holds nothing like a missing one, so
    // that the engine can resolve the active profile afterwards.
    [TestMethod]
    public void Set_WhenTheModuleSettingsHoldNothing_WritesThemAndTheProfile()
    {
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        File.WriteAllText(settingsPath, string.Empty);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsNotNull(JsonNode.Parse(File.ReadAllText(settingsPath))["properties"]);
        Assert.AreEqual("20", GetProfile(DefaultProfileFileName).RemapKeys.InProcessRemapKeys[0].OriginalKeys);
    }

    // A -> B and two hand-written key sequences (the second is one the engine skips)
    private const string ProfileWithTwoSequences = "{\"remapKeys\":{\"inProcess\":[{\"originalKeys\":\"65\",\"newRemapKeys\":\"66\"}],\"inProcessSequence\":[{\"originalKeys\":\"112\",\"newRemapKeys\":\"83;69\"},{\"originalKeys\":\"113\",\"newRemapKeys\":\"27;0x1A\",\"note\":\"private-note-fixture\"}]},\"remapKeysToText\":{\"inProcess\":[]},\"remapShortcuts\":{\"global\":[],\"appSpecific\":[]},\"remapShortcutsToText\":{\"global\":[],\"appSpecific\":[]}}";

    // This resource does not show, compare or change the key sequences a
    // profile holds. Each verb that reads the profile says so in one
    // warning line that gives their number and nothing of what they hold.
    [DataTestMethod]
    [DataRow("get")]
    [DataRow("export")]
    [DataRow("test")]
    [DataRow("set")]
    public void EachVerb_WhenTheProfileHoldsKeySequences_WarnsOnceWithTheirNumber(string verb)
    {
        WriteProfileText(DefaultProfileFileName, ProfileWithTwoSequences);

        var result = ExecuteVerb(verb, CreateInputResourceObject(CreateSampleProfileModel()));

        Assert.IsTrue(result.Success, result.Error);
        var warnings = result.Messages().Where(message => message.Level == DscMessageLevel.Warning).ToList();
        Assert.AreEqual(1, warnings.Count, result.Error);
        Assert.AreEqual(GetResourceString("ProfileSequenceRemapsWarning", "2"), warnings[0].Message);
        foreach (var content in new[] { "112", "83;69", "0x1A", "private-note-fixture" })
        {
            Assert.IsFalse(result.Error.Contains(content, StringComparison.Ordinal), result.Error);
        }
    }

    // No key sequences (no list, an empty one, or a value that is not a
    // list): no such line.
    [DataTestMethod]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[]}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":[]}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":null}}""")]
    [DataRow(/*lang=json,strict*/ """{"remapKeys":{"inProcess":[],"inProcessSequence":"not a list"}}""")]
    public void Get_WhenTheProfileHoldsNoKeySequences_DoesNotWarn(string stored)
    {
        WriteProfileText(DefaultProfileFileName, stored);

        var result = ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(0, result.Messages().Count, result.Error);
    }

    // Set must not report success when the profile was not written: the
    // file is in use (someone holds it open and lets others only read), or
    // it is read-only. One error line, no new state, and the file as it was.
    [DataTestMethod]
    [DataRow("inUse")]
    [DataRow("readOnly")]
    public void Set_WhenTheProfileCannotBeWritten_FailsAndLeavesTheFile(string kind)
    {
        WriteProfileText(DefaultProfileFileName, ProfileWithTwoSequences);
        var path = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, DefaultProfileFileName);
        var input = CreateInputResourceObject(CreateSampleProfileModel());

        var result = ExecuteWhileFileCannotBeWritten(path, kind, () => ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input));

        Assert.AreEqual(ProfileWithTwoSequences, File.ReadAllText(path));
        AssertWriteFailureWasReported(result);
    }

    // The same for the module's settings.json where set has to write it
    // (here: it holds nothing). It is written before the profile, so the
    // profile is left as it was too, also when it differs from the desired
    // one; and when the profile is in the desired state already, set still
    // does not report success.
    [DataTestMethod]
    [DataRow("inUse", false)]
    [DataRow("readOnly", false)]
    [DataRow("inUse", true)]
    [DataRow("readOnly", true)]
    public void Set_WhenTheModuleSettingsCannotBeWritten_FailsAndLeavesTheFiles(string kind, bool profileInDesiredState)
    {
        var profile = CreateSampleProfileModel();
        if (profileInDesiredState)
        {
            SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);
        }

        var profileBefore = ReadProfileText(DefaultProfileFileName);
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        File.WriteAllText(settingsPath, string.Empty);
        var input = CreateInputResourceObject(profile);

        var result = ExecuteWhileFileCannotBeWritten(settingsPath, kind, () => ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input));

        Assert.AreEqual(string.Empty, File.ReadAllText(settingsPath));
        Assert.AreEqual(profileBefore, ReadProfileText(DefaultProfileFileName));
        AssertWriteFailureWasReported(result);
    }

    // From an elevated process set writes nothing, and says so in one error
    // line instead of ending in an exception: when the profile differs, and
    // when only the module's settings.json (missing here) would be written.
    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Set_FromAnElevatedProcess_FailsWithOneErrorLineAndWritesNothing(bool profileInDesiredState)
    {
        var profile = CreateSampleProfileModel();
        if (profileInDesiredState)
        {
            SaveProfile(KbmProfileConverter.ToProfile(profile), DefaultProfileFileName);
        }

        var profileBefore = ReadProfileText(DefaultProfileFileName);
        var settingsPath = _settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName);
        File.Delete(settingsPath);
        ProfileFunctionData.IsProcessElevated = () => true;

        var result = ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", CreateInputResourceObject(profile));

        Assert.IsFalse(File.Exists(settingsPath), "settings.json was written from an elevated process");
        Assert.AreEqual(profileBefore, ReadProfileText(DefaultProfileFileName));
        AssertWriteFailureWasReported(result);
    }

    private DscExecuteResult ExecuteVerb(string verb, string input)
    {
        return verb switch
        {
            "get" => ExecuteDscCommand<GetCommand>("--resource", ProfileResource.ResourceName, "--module", Module),
            "export" => ExecuteDscCommand<ExportCommand>("--resource", ProfileResource.ResourceName, "--module", Module),
            "test" => ExecuteDscCommand<TestCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input),
            "set" => ExecuteDscCommand<SetCommand>("--resource", ProfileResource.ResourceName, "--module", Module, "--input", input),
            _ => throw new ArgumentOutOfRangeException(nameof(verb), verb, "Unknown verb"),
        };
    }

    // Runs the command while the file can be read but not written: "inUse"
    // holds it open and lets others only read (the write ends in a sharing
    // violation), "readOnly" sets the read-only attribute (access denied).
    // The file is an ordinary one again afterwards, whatever happens.
    private static DscExecuteResult ExecuteWhileFileCannotBeWritten(string path, string kind, Func<DscExecuteResult> execute)
    {
        if (kind == "inUse")
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return execute();
            }
        }

        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            return execute();
        }
        finally
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        }
    }

    private void AssertWriteFailureWasReported(DscExecuteResult result)
    {
        Assert.IsFalse(result.Success, "set reported success although a file was not written");
        Assert.AreEqual(string.Empty, result.Output);

        var errors = result.Messages().Where(message => message.Level == DscMessageLevel.Error).ToList();
        Assert.AreEqual(1, errors.Count, result.Error);
        StringAssert.StartsWith(errors[0].Message, GetResourceString("ProfileWriteFailedError", string.Empty));
    }

    private static string ContentThatHoldsNothing(string kind)
    {
        return kind switch
        {
            "empty" => string.Empty,
            "nulls" => new string('\0', 4096),
            "whitespace" => " \r\n\t",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of content"),
        };
    }

    private static string ReadProfileText(string fileName)
    {
        return File.ReadAllText(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName));
    }

    private void AssertProfileWasLeftAndReportedAsUnreadable(DscExecuteResult result, string stored)
    {
        // The file first: it is what must not be lost
        Assert.AreEqual(stored, File.ReadAllText(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, DefaultProfileFileName)));
        Assert.IsFalse(result.Success);
        Assert.AreEqual(string.Empty, result.Output);

        var messages = result.Messages();
        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(DscMessageLevel.Error, messages[0].Level);

        // The file holds something that is not a profile: this is the
        // message that says to correct or delete it
        StringAssert.StartsWith(messages[0].Message, GetResourceString("ProfileUnparsableError", DefaultProfileFileName + ": "));
    }

    private static void WriteProfileText(string fileName, string json)
    {
        File.WriteAllText(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName), json);
    }

    private static JsonNode ReadProfileNode(string fileName)
    {
        return JsonNode.Parse(File.ReadAllText(_settingsUtils.GetSettingsFilePath(KeyboardManagerSettings.ModuleName, fileName)));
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
