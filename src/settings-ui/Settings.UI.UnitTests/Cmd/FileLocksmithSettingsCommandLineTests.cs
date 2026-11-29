// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO.Abstractions.TestingHelpers;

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

    private SettingsUtils _settingsUtils;

    [TestInitialize]
    public void Setup()
    {
        _settingsUtils = new SettingsUtils(new MockFileSystem());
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
