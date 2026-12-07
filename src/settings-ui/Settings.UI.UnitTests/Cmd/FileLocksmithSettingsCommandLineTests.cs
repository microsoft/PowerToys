// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Settings.UI.UnitTests.Cmd;

/// <summary>
/// PowerToys.Settings.exe set/get must use file-locksmith-settings.json, the
/// file the module, the File Locksmith window and the Settings page read.
/// </summary>
[TestClass]
public class FileLocksmithSettingsCommandLineTests
{
    private const string ModuleFileName = "file-locksmith-settings.json";

    private MockFileSystem _fileSystem;
    private SettingsUtils _settingsUtils;

    [TestInitialize]
    public void Setup()
    {
        _fileSystem = new MockFileSystem();
        _settingsUtils = new SettingsUtils(_fileSystem);
    }

    [TestMethod]
    public void Execute_SetsBothSettingsInTheModuleFileTheWindowReads()
    {
        WriteModuleFile(extendedContextMenuOnly: false, confirmOnlyForOthers: false);

        SetSettingCommandLineCommand.Execute("FileLocksmith.ConfirmOnlyForOthers", "true", _settingsUtils);
        Assert.IsTrue(ReadAsWindow().ConfirmOnlyForOthers);
        Assert.IsFalse(ReadAsWindow().ExtendedContextMenuOnly, "The other setting keeps its value");

        SetSettingCommandLineCommand.Execute("FileLocksmith.ExtendedContextMenuOnly", "true", _settingsUtils);
        Assert.IsTrue(ReadAsWindow().ConfirmOnlyForOthers);
        Assert.IsTrue(ReadAsWindow().ExtendedContextMenuOnly);

        SetSettingCommandLineCommand.Execute("FileLocksmith.ConfirmOnlyForOthers", "false", _settingsUtils);
        SetSettingCommandLineCommand.Execute("FileLocksmith.ExtendedContextMenuOnly", "false", _settingsUtils);
        Assert.IsFalse(ReadAsWindow().ConfirmOnlyForOthers);
        Assert.IsFalse(ReadAsWindow().ExtendedContextMenuOnly);

        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName), "settings.json must not be written");
    }

    [TestMethod]
    public void ExecuteAndThrowOnSaveFailure_SetsBothSettingsInTheModuleFile()
    {
        SetSettingCommandLineCommand.ExecuteAndThrowOnSaveFailure("FileLocksmith.ConfirmOnlyForOthers", "true", _settingsUtils);
        SetSettingCommandLineCommand.ExecuteAndThrowOnSaveFailure("FileLocksmith.ExtendedContextMenuOnly", "true", _settingsUtils);

        Assert.IsTrue(ReadAsWindow().ConfirmOnlyForOthers);
        Assert.IsTrue(ReadAsWindow().ExtendedContextMenuOnly);
        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName), "settings.json must not be written");
    }

    [TestMethod]
    public void GetSettingsConfigFor_ReadsTheModuleFileNotAStaleSettingsJson()
    {
        WriteModuleFile(extendedContextMenuOnly: true, confirmOnlyForOthers: true);
        var stale = new FileLocksmithSettings();
        _settingsUtils.SaveSettings(stale.ToJsonString(), FileLocksmithSettings.ModuleName);

        // The path PowerToys.Settings.exe get takes
        var settingsConfig = CommandLineUtils.GetSettingsConfigFor("FileLocksmith", _settingsUtils, CommandLineUtils.GetSettingsAssembly());

        Assert.IsTrue(((BoolProperty)CommandLineUtils.GetPropertyValue(nameof(FileLocksmithProperties.ExtendedContextMenuOnly), settingsConfig)).Value);
        Assert.IsTrue(((BoolProperty)CommandLineUtils.GetPropertyValue(nameof(FileLocksmithProperties.ConfirmOnlyForOthers), settingsConfig)).Value);
    }

    [TestMethod]
    public void GetSettingsConfigFor_MissingModuleFile_ReturnsDefaultsAndDoesNotCreateTheFile()
    {
        var settingsConfig = CommandLineUtils.GetSettingsConfigFor("FileLocksmith", _settingsUtils, CommandLineUtils.GetSettingsAssembly());

        Assert.IsFalse(((BoolProperty)CommandLineUtils.GetPropertyValue(nameof(FileLocksmithProperties.ExtendedContextMenuOnly), settingsConfig)).Value);
        Assert.IsFalse(((BoolProperty)CommandLineUtils.GetPropertyValue(nameof(FileLocksmithProperties.ConfirmOnlyForOthers), settingsConfig)).Value);

        // File Locksmith has no additional settings, so setAdditional only reads.
        using var additionalSettings = JsonDocument.Parse("{}");
        SetAdditionalSettingsCommandLineCommand.Execute("FileLocksmith", additionalSettings, _settingsUtils);

        Assert.IsFalse(_settingsUtils.SettingsExists(FileLocksmithSettings.ModuleName, ModuleFileName), "get and setAdditional must not create the module file");
    }

    [TestMethod]
    [DataRow("{", DisplayName = "Not JSON")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("", DisplayName = "Empty")]
    public void UnreadableModuleFile_GetAndSetThrowAndLeaveTheFileUnchanged(string content)
    {
        _settingsUtils.SaveSettings(content, FileLocksmithSettings.ModuleName, ModuleFileName);

        Assert.ThrowsException<InvalidOperationException>(() => CommandLineUtils.GetSettingsConfigFor("FileLocksmith", _settingsUtils, CommandLineUtils.GetSettingsAssembly()));
        Assert.ThrowsException<InvalidOperationException>(() => SetSettingCommandLineCommand.Execute("FileLocksmith.ConfirmOnlyForOthers", "true", _settingsUtils));

        Assert.AreEqual(content, _fileSystem.File.ReadAllText(_settingsUtils.GetSettingsFilePath(FileLocksmithSettings.ModuleName, ModuleFileName)));
    }

    [TestMethod]
    [DataRow("{", DisplayName = "Not JSON")]
    [DataRow("null", DisplayName = "JSON null")]
    [DataRow("", DisplayName = "Empty")]
    public void GetCommand_UnreadableModuleFile_StillReturnsTheOtherModules(string content)
    {
        _settingsUtils.SaveSettings(content, FileLocksmithSettings.ModuleName, ModuleFileName);

        // File Locksmith is added first, so the other module is read after the failure.
        var request = new Dictionary<string, List<string>>
        {
            ["FileLocksmith"] = new List<string> { nameof(FileLocksmithProperties.ExtendedContextMenuOnly), nameof(FileLocksmithProperties.ConfirmOnlyForOthers) },
            ["AlwaysOnTop"] = new List<string> { nameof(AlwaysOnTopProperties.FrameEnabled) },
        };

        var result = GetSettingCommandLineCommand.Execute(request, _settingsUtils);

        using var json = JsonDocument.Parse(result);
        var fileLocksmith = json.RootElement.GetProperty("FileLocksmith");
        Assert.AreEqual("Enabled", string.Join(",", fileLocksmith.EnumerateObject().Select(p => p.Name)), "Only Enabled, which comes from the general settings, is reported for a file that can't be read");

        // Other modules come from a shared repository instance, so check only that their values are there.
        var alwaysOnTop = json.RootElement.GetProperty("AlwaysOnTop");
        Assert.IsTrue(alwaysOnTop.TryGetProperty("Enabled", out _));
        Assert.IsTrue(alwaysOnTop.TryGetProperty(nameof(AlwaysOnTopProperties.FrameEnabled), out _), "The other module is still returned");

        Assert.AreEqual(content, _fileSystem.File.ReadAllText(_settingsUtils.GetSettingsFilePath(FileLocksmithSettings.ModuleName, ModuleFileName)));
    }

    [TestMethod]
    public void GetCommand_ReturnsBothValuesFromTheModuleFile()
    {
        WriteModuleFile(extendedContextMenuOnly: true, confirmOnlyForOthers: true);
        var request = new Dictionary<string, List<string>>
        {
            ["FileLocksmith"] = new List<string> { nameof(FileLocksmithProperties.ExtendedContextMenuOnly), nameof(FileLocksmithProperties.ConfirmOnlyForOthers) },
        };

        using var json = JsonDocument.Parse(GetSettingCommandLineCommand.Execute(request, _settingsUtils));
        var fileLocksmith = json.RootElement.GetProperty("FileLocksmith");

        Assert.AreEqual("True", fileLocksmith.GetProperty(nameof(FileLocksmithProperties.ExtendedContextMenuOnly)).GetString());
        Assert.AreEqual("True", fileLocksmith.GetProperty(nameof(FileLocksmithProperties.ConfirmOnlyForOthers)).GetString());
    }

    [TestMethod]
    public void ToLocal_MissingValuesMapToFalse()
    {
        var withoutProperties = new FileLocksmithSettings { Properties = null };
        var withoutValues = new FileLocksmithSettings();
        withoutValues.Properties.ExtendedContextMenuOnly = null;
        withoutValues.Properties.ConfirmOnlyForOthers = null;

        foreach (var settings in new[] { null, withoutProperties, withoutValues })
        {
            var local = FileLocksmithSettingsAdapter.ToLocal(settings);
            Assert.IsFalse(local.ExtendedContextMenuOnly);
            Assert.IsFalse(local.ConfirmOnlyForOthers);
        }
    }

    // The read the File Locksmith window does when End task is clicked (MainViewModel.ReadConfirmOnlyForOthersAsync).
    private FileLocksmithLocalProperties ReadAsWindow() =>
        _settingsUtils.GetSettingsOrDefaultReadOnly<FileLocksmithLocalProperties>(FileLocksmithSettings.ModuleName, "file-locksmith-settings.json");

    private void WriteModuleFile(bool extendedContextMenuOnly, bool confirmOnlyForOthers)
    {
        var local = new FileLocksmithLocalProperties { ExtendedContextMenuOnly = extendedContextMenuOnly, ConfirmOnlyForOthers = confirmOnlyForOthers };
        _settingsUtils.SaveSettings(local.ToJsonString(), FileLocksmithSettings.ModuleName, ModuleFileName);
    }
}
