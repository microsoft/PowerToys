// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.DSC.Commands;
using PowerToys.DSC.DSCResources;
using PowerToys.DSC.Models.FunctionData;
using PowerToys.DSC.Models.ResourceObjects;

namespace PowerToys.DSC.UnitTests.SettingsResourceTests;

/// <summary>
/// File Locksmith stores its settings in file-locksmith-settings.json. The
/// tests use an in-memory file system so they never touch the settings of
/// the machine running them.
/// </summary>
[TestClass]
public sealed class SettingsResourceFileLocksmithModuleTest : BaseDscTest
{
    private const string ModuleFileName = "file-locksmith-settings.json";

    private SettingsUtils _originalSettingsUtils;
    private MockFileSystem _fileSystem;
    private SettingsUtils _settingsUtils;

    private static string Module => nameof(ModuleType.FileLocksmith);

    private static List<string> DiffSettings => [SettingsResourceObject<FileLocksmithSettings>.SettingsJsonPropertyName];

    private string ModuleFilePath => new SettingPath(_fileSystem.Directory, _fileSystem.Path).GetSettingsPath(FileLocksmithSettings.ModuleName, ModuleFileName);

    [TestInitialize]
    public void TestInitialize()
    {
        _originalSettingsUtils = FileLocksmithSettingsFunctionData.SettingsUtils;
        _fileSystem = new MockFileSystem();
        _settingsUtils = new SettingsUtils(_fileSystem);
        FileLocksmithSettingsFunctionData.SettingsUtils = _settingsUtils;
    }

    [TestCleanup]
    public void TestCleanup()
    {
        FileLocksmithSettingsFunctionData.SettingsUtils = _originalSettingsUtils;
    }

    [TestMethod]
    public void Get_ReadsTheModuleSettingsFile()
    {
        // Arrange: a stale settings.json disagrees with the module file
        WriteModuleFile(extendedContextMenuOnly: true, confirmOnlyForOthers: true);
        WriteStaleSettingsJson(extendedContextMenuOnly: false, confirmOnlyForOthers: false);

        // Act
        var result = ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module);
        var state = result.OutputState<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(state.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.IsTrue(state.Settings.Properties.ConfirmOnlyForOthers.Value);
    }

    [TestMethod]
    public void Export_ReadsTheModuleSettingsFile()
    {
        // Arrange
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: true);

        // Act
        var result = ExecuteDscCommand<ExportCommand>("--resource", SettingsResource.ResourceName, "--module", Module);
        var state = result.OutputState<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsFalse(state.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.IsTrue(state.Settings.Properties.ConfirmOnlyForOthers.Value);
    }

    [TestMethod]
    public void TestWithDiff_ModuleFileDiffersFromDesiredState()
    {
        // Arrange: the module file skips the confirmation, a stale settings.json does not
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: true);
        WriteStaleSettingsJson(extendedContextMenuOnly: false, confirmOnlyForOthers: false);

        // Act
        var result = ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(false, false));
        var (state, diff) = result.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsFalse(state.InDesiredState);
        CollectionAssert.AreEqual(DiffSettings, diff);
    }

    [TestMethod]
    public void TestWithoutDiff_ModuleFileMatchesDesiredState()
    {
        // Arrange
        WriteModuleFile(extendedContextMenuOnly: true, confirmOnlyForOthers: true);

        // Act
        var result = ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(true, true));
        var (state, diff) = result.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(state.InDesiredState);
        CollectionAssert.AreEqual(new List<string>(), diff);
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void Set_WritesTheModuleFileTheWindowReads(bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        // Arrange
        WriteModuleFile(!extendedContextMenuOnly, !confirmOnlyForOthers);

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(extendedContextMenuOnly, confirmOnlyForOthers));
        var (state, diff) = result.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(result.Success);
        CollectionAssert.AreEqual(DiffSettings, diff);
        Assert.AreEqual(extendedContextMenuOnly, state.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.AreEqual(confirmOnlyForOthers, state.Settings.Properties.ConfirmOnlyForOthers.Value);

        var windowSettings = ReadAsWindow();
        Assert.AreEqual(extendedContextMenuOnly, windowSettings.ExtendedContextMenuOnly);
        Assert.AreEqual(confirmOnlyForOthers, windowSettings.ConfirmOnlyForOthers);
        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName), "settings.json must not be written");
    }

    [TestMethod]
    public void Set_BothTrueThenBothFalse_RoundTripsThroughTheModuleFile()
    {
        // Arrange
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: false);

        // Act + Assert: on
        var setOn = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(true, true));
        Assert.IsTrue(setOn.Success);
        Assert.IsTrue(ReadAsWindow().ExtendedContextMenuOnly);
        Assert.IsTrue(ReadAsWindow().ConfirmOnlyForOthers);
        var getOn = ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module).OutputState<SettingsResourceObject<FileLocksmithSettings>>();
        Assert.IsTrue(getOn.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.IsTrue(getOn.Settings.Properties.ConfirmOnlyForOthers.Value);

        // Act + Assert: off
        var setOff = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(false, false));
        Assert.IsTrue(setOff.Success);
        Assert.IsFalse(ReadAsWindow().ExtendedContextMenuOnly);
        Assert.IsFalse(ReadAsWindow().ConfirmOnlyForOthers);
        var getOff = ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module).OutputState<SettingsResourceObject<FileLocksmithSettings>>();
        Assert.IsFalse(getOff.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.IsFalse(getOff.Settings.Properties.ConfirmOnlyForOthers.Value);
        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName), "settings.json must not be written");
    }

    [TestMethod]
    public void SetTwice_SecondSetHasNoDiffAndDoesNotWrite()
    {
        // Arrange
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: false);
        var input = CreateInput(true, true);

        // Act
        var firstResult = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);

        // Same values, other formatting: a write would replace it.
        const string sameValuesOtherFormatting = """{ "showInExtendedContextMenu": true, "confirmOnlyForOthers": true }""";
        _settingsUtils.SaveSettings(sameValuesOtherFormatting, FileLocksmithSettings.ModuleName, ModuleFileName);
        var secondResult = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);
        var (_, firstDiff) = firstResult.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>();
        var (_, secondDiff) = secondResult.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>();

        // Assert
        Assert.IsTrue(firstResult.Success);
        Assert.IsTrue(secondResult.Success);
        CollectionAssert.AreEqual(DiffSettings, firstDiff);
        CollectionAssert.AreEqual(new List<string>(), secondDiff);
        Assert.AreEqual(sameValuesOtherFormatting, _fileSystem.File.ReadAllText(ModuleFilePath));
    }

    [TestMethod]
    public void SetWithPartialInput_OmittedPropertyIsSetToFalse()
    {
        // Arrange: like every file-based module, the desired state is the whole settings object
        WriteModuleFile(extendedContextMenuOnly: true, confirmOnlyForOthers: true);
        const string input = """{"settings":{"properties":{"bool_show_extended_menu":{"value":true}}}}""";

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsTrue(ReadAsWindow().ExtendedContextMenuOnly);
        Assert.IsFalse(ReadAsWindow().ConfirmOnlyForOthers);
    }

    [TestMethod]
    [DataRow("""{"settings":{"properties":{"bool_show_extended_menu":{"value":true},"bool_confirm_only_for_others":{"value":true}},"name":"FileLocksmith","version":"1.0"}}""", true, true, DisplayName = "Old doc name and version")]
    [DataRow("""{"settings":{"properties":{"bool_show_extended_menu":{"value":true},"bool_confirm_only_for_others":null}}}""", true, false, DisplayName = "Null value")]
    public void SetWithInputTheFileDoesNotStore_ReachesTheDesiredStateAfterOneSet(string input, bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        // Arrange
        WriteModuleFile(!extendedContextMenuOnly, !confirmOnlyForOthers);

        // Act
        var firstSet = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);
        var test = ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);
        _fileSystem.File.SetLastWriteTime(ModuleFilePath, new DateTime(2020, 1, 1));
        var bytesBeforeSecondSet = _fileSystem.File.ReadAllBytes(ModuleFilePath);
        var secondSet = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", input);

        // Assert
        Assert.IsTrue(firstSet.Success);
        CollectionAssert.AreEqual(DiffSettings, firstSet.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>().Diff);
        Assert.AreEqual(extendedContextMenuOnly, ReadAsWindow().ExtendedContextMenuOnly);
        Assert.AreEqual(confirmOnlyForOthers, ReadAsWindow().ConfirmOnlyForOthers);

        Assert.IsTrue(test.Success);
        Assert.IsTrue(test.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>().State.InDesiredState);

        Assert.IsTrue(secondSet.Success);
        CollectionAssert.AreEqual(new List<string>(), secondSet.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>().Diff);
        CollectionAssert.AreEqual(bytesBeforeSecondSet, _fileSystem.File.ReadAllBytes(ModuleFilePath));
        Assert.AreEqual(new DateTime(2020, 1, 1), _fileSystem.File.GetLastWriteTime(ModuleFilePath));
    }

    [TestMethod]
    public void SetWithReadOnlyModuleFile_FailsAndLeavesTheFileUnchanged()
    {
        // Arrange
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: false);
        _fileSystem.File.SetAttributes(ModuleFilePath, FileAttributes.ReadOnly);
        var bytesBefore = _fileSystem.File.ReadAllBytes(ModuleFilePath);

        // Act
        var result = ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(true, true));

        // Assert: no state is reported as set
        Assert.IsFalse(result.Success);
        Assert.AreEqual(string.Empty, result.Output.Trim());
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Error));
        CollectionAssert.AreEqual(bytesBefore, _fileSystem.File.ReadAllBytes(ModuleFilePath));
        Assert.IsFalse(ReadAsWindow().ConfirmOnlyForOthers);
    }

    [TestMethod]
    public void GetAndTest_MissingModuleFile_ReportDefaultsAndDoNotCreateTheFile()
    {
        // Act
        var getResult = ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module);
        var testResult = ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(false, false));

        // Assert
        Assert.IsTrue(getResult.Success);
        var state = getResult.OutputState<SettingsResourceObject<FileLocksmithSettings>>();
        Assert.IsFalse(state.Settings.Properties.ExtendedContextMenuOnly.Value);
        Assert.IsFalse(state.Settings.Properties.ConfirmOnlyForOthers.Value);

        Assert.IsTrue(testResult.Success);
        Assert.IsTrue(testResult.OutputStateAndDiff<SettingsResourceObject<FileLocksmithSettings>>().State.InDesiredState);
        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName, ModuleFileName), "get and test must not create the module file");
    }

    [TestMethod]
    [DataRow("{", DisplayName = "Not JSON")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("", DisplayName = "Empty")]
    public void UnreadableModuleFile_GetTestExportAndSetFailAndLeaveTheFileUnchanged(string content)
    {
        // Arrange
        _settingsUtils.SaveSettings(content, FileLocksmithSettings.ModuleName, ModuleFileName);

        // Act
        var results = new[]
        {
            ExecuteDscCommand<GetCommand>("--resource", SettingsResource.ResourceName, "--module", Module),
            ExecuteDscCommand<TestCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(true, true)),
            ExecuteDscCommand<ExportCommand>("--resource", SettingsResource.ResourceName, "--module", Module),
            ExecuteDscCommand<SetCommand>("--resource", SettingsResource.ResourceName, "--module", Module, "--input", CreateInput(true, true)),
        };

        // Assert: no state is reported
        foreach (var result in results)
        {
            Assert.IsFalse(result.Success);
            Assert.AreEqual(string.Empty, result.Output.Trim());
            Assert.IsFalse(string.IsNullOrWhiteSpace(result.Error));
            StringAssert.Contains(result.Error, "no changes were made");
        }

        Assert.AreEqual(content, _fileSystem.File.ReadAllText(ModuleFilePath));
    }

    [TestMethod]
    public void Schema_IsUnchanged()
    {
        // Act
        var result = ExecuteDscCommand<SchemaCommand>("--resource", SettingsResource.ResourceName, "--module", Module);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.AreEqual(new SettingsFunctionData<FileLocksmithSettings>().Schema(), result.Output.Trim());
    }

    private static string CreateInput(bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        var settings = new FileLocksmithSettings();
        settings.Properties.ExtendedContextMenuOnly = new BoolProperty(extendedContextMenuOnly);
        settings.Properties.ConfirmOnlyForOthers = new BoolProperty(confirmOnlyForOthers);
        return JsonSerializer.Serialize(new SettingsResourceObject<FileLocksmithSettings> { Settings = settings });
    }

    // The read the File Locksmith window does when End task is clicked (MainViewModel.ReadConfirmOnlyForOthersAsync).
    private FileLocksmithLocalProperties ReadAsWindow() =>
        _settingsUtils.GetSettingsOrDefaultReadOnly<FileLocksmithLocalProperties>(FileLocksmithSettings.ModuleName, "file-locksmith-settings.json");

    private void WriteModuleFile(bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        var local = new FileLocksmithLocalProperties { ExtendedContextMenuOnly = extendedContextMenuOnly, ConfirmOnlyForOthers = confirmOnlyForOthers };
        _settingsUtils.SaveSettings(local.ToJsonString(), FileLocksmithSettings.ModuleName, ModuleFileName);
    }

    private void WriteStaleSettingsJson(bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        var settings = new FileLocksmithSettings();
        settings.Properties.ExtendedContextMenuOnly.Value = extendedContextMenuOnly;
        settings.Properties.ConfirmOnlyForOthers.Value = confirmOnlyForOthers;
        _settingsUtils.SaveSettings(settings.ToJsonString(), FileLocksmithSettings.ModuleName);
    }
}
