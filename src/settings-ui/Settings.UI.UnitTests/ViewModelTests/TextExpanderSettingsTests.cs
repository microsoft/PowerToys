// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

extern alias PowerToysSettings;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Settings.UI.Library.Attributes;
using GpoRuleConfigured = PowerToysSettings::PowerToys.GPOWrapper.GpoRuleConfigured;

namespace ViewModelTests;

[TestClass]
public sealed class TextExpanderSettingsTests
{
    [TestMethod]
    public void ManageSnippetsWorksWhileExpansionIsDisabled()
    {
        int launches = 0;
        TextExpanderViewModel model = Create(launch: () => launches++);
        Assert.IsFalse(model.IsEnabled);
        Assert.IsTrue(model.CanLaunchEditor);
        model.LaunchEditor();
        Assert.AreEqual(1, launches);
    }

    [TestMethod]
    public void DisabledPolicyPreventsEditorLaunchAndEnablement()
    {
        int launches = 0;
        TextExpanderViewModel model = Create(launch: () => launches++, policy: GpoRuleConfigured.Disabled);
        model.IsEnabled = true;
        model.LaunchEditor();
        Assert.IsFalse(model.IsEnabled);
        Assert.IsTrue(model.IsEnabledGpoConfigured);
        Assert.IsFalse(model.CanLaunchEditor);
        Assert.AreEqual(0, launches);
    }

    [TestMethod]
    public void ElevatedSettingsDoesNotLaunchAnElevatedSnippetEditor()
    {
        int launches = 0;
        TextExpanderViewModel model = Create(launch: () => launches++, isElevated: true);
        model.LaunchEditor();
        Assert.IsFalse(model.CanLaunchEditor);
        Assert.AreEqual(0, launches);
    }

    [TestMethod]
    public void FailedLaunchIsVisibleAndCanBeRetried()
    {
        int attempts = 0;
        TextExpanderViewModel model = Create(launch: () =>
        {
            if (++attempts == 1)
            {
                throw new Win32Exception("Test launch failure.");
            }
        });
        model.LaunchEditor();
        Assert.IsTrue(model.HasEditorLaunchError);
        model.LaunchEditor();
        Assert.IsFalse(model.HasEditorLaunchError);
        Assert.AreEqual(2, attempts);
    }

    [TestMethod]
    public void SettingsPageDoesNotExposeSnippetManagementState()
    {
        Assert.IsNull(typeof(TextExpanderViewModel).GetProperty("Snippets"));
        Assert.IsNull(typeof(TextExpanderViewModel).GetProperty("SnippetFileSummary"));
        Assert.IsNull(typeof(TextExpanderViewModel).GetMethod("ApplyFolderChange"));
    }

    [TestMethod]
    public void FailedOptionsSaveIsVisibleAndCanBeRetried()
    {
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.SetupSequence(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()))
            .Throws(new IOException("Test save failure."))
            .Returns(new TextExpanderSettings());
        TextExpanderViewModel model = Create(() => { }, settingsStore: store);
        model.CaseSensitive = false;
        Assert.IsTrue(model.HasSettingsSaveError);
        model.CaseSensitive = false;
        Assert.IsFalse(model.HasSettingsSaveError);
    }

    [TestMethod]
    public void UnreadableLatestOptionsAreReportedInsteadOfOverwritten()
    {
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()))
            .Throws(new InvalidOperationException("The settings file could not be read consistently."));
        TextExpanderViewModel model = Create(() => { }, settingsStore: store);
        model.RequireWordBoundary = false;
        Assert.IsTrue(model.HasSettingsSaveError);
        Assert.IsTrue(model.RequireWordBoundary);
    }

    [TestMethod]
    public void UnreadableOptionsFileIsReportedAndLeftUnchanged()
    {
        byte[] unreadable = Encoding.UTF8.GetBytes("""{"properties":{"snippets_path":"C:\\Snippets","case_sensitive":{"unexpected":false}}}""");
        var fileSystem = new MockFileSystem();
        string path = new SettingsUtils(fileSystem).GetSettingsFilePath(TextExpanderSettings.ModuleName);
        fileSystem.AddFile(path, new MockFileData(unreadable));

        TextExpanderViewModel model = Create(() => { }, fileSystem: fileSystem);
        model.CaseSensitive = false;

        Assert.IsTrue(model.HasSettingsReadError);
        Assert.IsTrue(model.HasSettingsSaveError);
        Assert.IsTrue(model.CaseSensitive, "Defaults are shown while the file can't be read.");
        CollectionAssert.AreEqual(unreadable, fileSystem.File.ReadAllBytes(path));

        fileSystem.File.WriteAllText(path, "{\"properties\":{\"case_sensitive\":false}}");
        model.RefreshEnabledState();
        Assert.IsFalse(model.HasSettingsReadError);
        Assert.IsFalse(model.CaseSensitive);
    }

    [TestMethod]
    public void SuccessfulSaveAfterReadErrorClearsReadErrorAndRefreshesBindings()
    {
        var fileSystem = new MockFileSystem();
        string path = new SettingsUtils(fileSystem).GetSettingsFilePath(TextExpanderSettings.ModuleName);
        fileSystem.AddFile(path, new MockFileData("{"));

        TextExpanderViewModel model = Create(() => { }, fileSystem: fileSystem);
        Assert.IsTrue(model.HasSettingsReadError);

        fileSystem.File.WriteAllText(
            path,
            "{\"properties\":{\"require_word_boundary\":false,\"injection_backend\":\"clipboard\"}}");

        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.CaseSensitive = false;

        Assert.IsFalse(model.HasSettingsReadError);
        Assert.IsFalse(model.HasSettingsSaveError);
        Assert.IsFalse(model.CaseSensitive);
        Assert.IsFalse(model.RequireWordBoundary);
        Assert.AreEqual(1, model.InjectionBackendIndex);
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.HasSettingsReadError));
        CollectionAssert.Contains(changed, string.Empty);
    }

    [TestMethod]
    public void RefreshEnabledStateCatchesDirectJsonException()
    {
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
            TextExpanderSettings.ModuleName,
            SettingsUtils.DefaultFileName)).Throws(new JsonException("Corrupt JSON."));
        var repository = new Mock<ISettingsRepository<GeneralSettings>>();
        repository.SetupGet(instance => instance.SettingsConfig).Returns(new GeneralSettings());

        var model = new TextExpanderViewModel(store.Object, repository.Object, _ => 0, isElevated: false, () => { }, () => GpoRuleConfigured.NotConfigured);

        Assert.IsTrue(model.HasSettingsReadError);
        Assert.IsTrue(model.CaseSensitive);
    }

    [TestMethod]
    public void MissingOptionsFileShowsDefaultsWithoutAnError()
    {
        var fileSystem = new MockFileSystem();

        TextExpanderViewModel model = Create(() => { }, fileSystem: fileSystem);

        Assert.IsFalse(model.HasSettingsReadError);
        Assert.IsTrue(model.RequireWordBoundary);
        Assert.AreEqual((double)TextExpanderSettings.DefaultClipboardThresholdChars, model.ClipboardThresholdChars);
        Assert.IsFalse(fileSystem.File.Exists(new SettingsUtils(fileSystem).GetSettingsFilePath(TextExpanderSettings.ModuleName)));
    }

    [TestMethod]
    public void MinimumLengthToPasteAppliesOnlyToAutomatic()
    {
        var settings = new TextExpanderSettings();
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()))
            .Returns((Action<TextExpanderProperties> update) =>
            {
                update(settings.Properties);
                return settings;
            });
        TextExpanderViewModel model = Create(() => { }, settingsStore: store);
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.IsTrue(model.IsClipboardThresholdEnabled, "Automatic is the default.");

        model.InjectionBackendIndex = 1;
        Assert.AreEqual("clipboard", settings.Properties.InjectionBackend);
        Assert.IsFalse(model.IsClipboardThresholdEnabled, "Always paste ignores the length.");
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.IsClipboardThresholdEnabled));

        model.InjectionBackendIndex = 2;
        Assert.AreEqual("type", settings.Properties.InjectionBackend);
        Assert.IsFalse(model.IsClipboardThresholdEnabled, "Always type ignores the length.");

        changed.Clear();
        model.InjectionBackendIndex = 0;
        Assert.AreEqual("auto", settings.Properties.InjectionBackend);
        Assert.IsTrue(model.IsClipboardThresholdEnabled, "Automatic pastes or types by length.");
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.IsClipboardThresholdEnabled));
    }

    [TestMethod]
    [DataRow("clipboard", 1)]
    [DataRow("  Paste  ", 1)]
    [DataRow("type", 2)]
    [DataRow("TYPING", 2)]
    [DataRow("inject", 2)]
    [DataRow("Keyboard", 2)]
    [DataRow("auto", 0)]
    [DataRow("unknown", 0)]
    public void InjectionBackendIndexRecognizesAliasesAndCasing(string backend, int expectedIndex)
    {
        var settings = new TextExpanderSettings();
        settings.Properties.InjectionBackend = backend;
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
            TextExpanderSettings.ModuleName,
            SettingsUtils.DefaultFileName)).Returns(settings);
        var repository = new Mock<ISettingsRepository<GeneralSettings>>();
        repository.SetupGet(instance => instance.SettingsConfig).Returns(new GeneralSettings());

        var model = new TextExpanderViewModel(store.Object, repository.Object, _ => 0, isElevated: false, () => { }, () => GpoRuleConfigured.NotConfigured);

        Assert.AreEqual(expectedIndex, model.InjectionBackendIndex);
        Assert.AreEqual(expectedIndex == 0, model.IsClipboardThresholdEnabled);
    }

    [TestMethod]
    [DataRow("clipboard", 1, -1)]
    [DataRow("clipboard", 1, 3)]
    [DataRow("type", 2, -1)]
    [DataRow("type", 2, 3)]
    public void OutOfRangeInjectionBackendIndexDoesNotOverwriteConfiguredBackend(string backend, int expectedIndex, int invalidIndex)
    {
        var settings = new TextExpanderSettings();
        settings.Properties.InjectionBackend = backend;
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
            TextExpanderSettings.ModuleName,
            SettingsUtils.DefaultFileName)).Returns(settings);
        var repository = new Mock<ISettingsRepository<GeneralSettings>>();
        repository.SetupGet(instance => instance.SettingsConfig).Returns(new GeneralSettings());

        var model = new TextExpanderViewModel(store.Object, repository.Object, _ => 0, isElevated: false, () => { }, () => GpoRuleConfigured.NotConfigured);
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.InjectionBackendIndex = invalidIndex;

        Assert.AreEqual(expectedIndex, model.InjectionBackendIndex);
        Assert.AreEqual(backend, settings.Properties.InjectionBackend);
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.InjectionBackendIndex));
        store.Verify(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()), Times.Never);
    }

    [TestMethod]
    public void RefreshEnabledStateReloadsGroupPolicyDynamically()
    {
        GpoRuleConfigured policy = GpoRuleConfigured.NotConfigured;
        var general = new GeneralSettings();
        general.Enabled.TextExpander = false;
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        store.Setup(instance => instance.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
            TextExpanderSettings.ModuleName,
            SettingsUtils.DefaultFileName)).Returns(new TextExpanderSettings());
        var repository = new Mock<ISettingsRepository<GeneralSettings>>();
        repository.SetupGet(instance => instance.SettingsConfig).Returns(general);

        var model = new TextExpanderViewModel(store.Object, repository.Object, _ => 0, isElevated: false, () => { }, () => policy);
        Assert.IsFalse(model.IsEnabledGpoConfigured);
        Assert.IsTrue(model.CanLaunchEditor);
        Assert.IsFalse(model.IsEnabled);

        policy = GpoRuleConfigured.Disabled;
        model.RefreshEnabledState();
        Assert.IsTrue(model.IsEnabledGpoConfigured);
        Assert.IsFalse(model.CanLaunchEditor);
        Assert.IsFalse(model.IsEnabled);

        policy = GpoRuleConfigured.Enabled;
        model.RefreshEnabledState();
        Assert.IsTrue(model.IsEnabledGpoConfigured);
        Assert.IsTrue(model.CanLaunchEditor);
        Assert.IsTrue(model.IsEnabled);
    }

    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void ClipboardThresholdCharsIgnoresNonFiniteNumberBoxValues(double nonFiniteValue)
    {
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        TextExpanderViewModel model = Create(() => { }, settingsStore: store);
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.ClipboardThresholdChars = nonFiniteValue;

        Assert.AreEqual((double)TextExpanderSettings.DefaultClipboardThresholdChars, model.ClipboardThresholdChars);
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.ClipboardThresholdChars));
        store.Verify(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()), Times.Never);
    }

    [TestMethod]
    public void ClipboardThresholdCharsClampsOutOfRangeValuesAndAvoidsSilentWriteDuringRefresh()
    {
        var fileSystem = new MockFileSystem();
        string path = new SettingsUtils(fileSystem).GetSettingsFilePath(TextExpanderSettings.ModuleName);
        const string initialJson = "{\"properties\":{\"clipboard_threshold_chars\":5000}}";
        fileSystem.AddFile(path, new MockFileData(initialJson));

        TextExpanderViewModel model = Create(() => { }, fileSystem: fileSystem);
        Assert.AreEqual(1000.0, model.ClipboardThresholdChars);
        Assert.AreEqual(initialJson, fileSystem.File.ReadAllText(path));

        // Simulate NumberBox writing back a value during RefreshEnabledState binding updates.
        bool simulatedWriteBack = false;
        model.PropertyChanged += (_, _) =>
        {
            if (!simulatedWriteBack)
            {
                simulatedWriteBack = true;
                model.ClipboardThresholdChars = 50.0;
            }
        };

        model.RefreshEnabledState();
        Assert.IsTrue(simulatedWriteBack);
        Assert.AreEqual(initialJson, fileSystem.File.ReadAllText(path));

        // Clamped value equal to current boundary restores display without writing.
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.ClipboardThresholdChars = 2000.0;
        Assert.AreEqual(1000.0, model.ClipboardThresholdChars);
        CollectionAssert.Contains(changed, nameof(TextExpanderViewModel.ClipboardThresholdChars));
        Assert.AreEqual(initialJson, fileSystem.File.ReadAllText(path));

        // Changing below minimum clamps and persists 1.
        model.ClipboardThresholdChars = 0.0;
        Assert.AreEqual(1.0, model.ClipboardThresholdChars);
        TextExpanderSettings saved = new TextExpanderSettingsUtils(fileSystem)
            .GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);
        Assert.AreEqual(1, saved.Properties.ClipboardThresholdChars);
    }

    [TestMethod]
    public void TextExpanderPropertiesUseFlatJsonAndIgnoreSensitiveOrExtensionPropertiesForCmdConfigure()
    {
        Assert.IsNotNull(typeof(TextExpanderProperties).GetProperty(nameof(TextExpanderProperties.SnippetsPath))?.GetCustomAttribute<CmdConfigureIgnoreAttribute>());
        Assert.IsNotNull(typeof(TextExpanderProperties).GetProperty(nameof(TextExpanderProperties.AdditionalSettings))?.GetCustomAttribute<CmdConfigureIgnoreAttribute>());

        var settings = new TextExpanderSettings();
        using JsonDocument document = JsonDocument.Parse(settings.ToJsonString());
        JsonElement properties = document.RootElement.GetProperty("properties");

        Assert.AreEqual(JsonValueKind.String, properties.GetProperty("snippets_path").ValueKind);
        Assert.AreEqual(string.Empty, properties.GetProperty("snippets_path").GetString());
        Assert.AreEqual(JsonValueKind.String, properties.GetProperty("injection_backend").ValueKind);
        Assert.AreEqual("auto", properties.GetProperty("injection_backend").GetString());
        Assert.AreEqual(JsonValueKind.Number, properties.GetProperty("clipboard_threshold_chars").ValueKind);
        Assert.AreEqual(TextExpanderSettings.DefaultClipboardThresholdChars, properties.GetProperty("clipboard_threshold_chars").GetInt32());
        Assert.AreEqual(JsonValueKind.True, properties.GetProperty("treat_remaps_as_typing").ValueKind);
        Assert.AreEqual(JsonValueKind.True, properties.GetProperty("case_sensitive").ValueKind);
        Assert.AreEqual(JsonValueKind.True, properties.GetProperty("require_word_boundary").ValueKind);
        Assert.AreEqual(JsonValueKind.True, properties.GetProperty("word_boundary_keeps_space").ValueKind);
    }

    [TestMethod]
    public void UnchangedOptionSettersDoNotTriggerRedundantSave()
    {
        var store = new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        TextExpanderViewModel model = Create(() => { }, settingsStore: store);

        model.InjectionBackendIndex = model.InjectionBackendIndex;
        model.InjectionBackendIndex = -1;
        model.ClipboardThresholdChars = model.ClipboardThresholdChars;
        model.CaseSensitive = model.CaseSensitive;
        model.RequireWordBoundary = model.RequireWordBoundary;
        model.TreatRemapsAsTyping = model.TreatRemapsAsTyping;

        store.Verify(instance => instance.UpdateOptions(It.IsAny<Action<TextExpanderProperties>>()), Times.Never);
    }

    [TestMethod]
    public void ExternalEnableAndDisableRefreshEveryBinding()
    {
        var general = new GeneralSettings();
        TextExpanderViewModel model = Create(() => { }, general: general);
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Quick Access and the Dashboard change the shared general settings, then ShellPage refreshes the open page.
        foreach (bool enabled in new[] { true, false })
        {
            changed.Clear();
            general.Enabled.TextExpander = enabled;
            model.RefreshEnabledState();

            Assert.AreEqual(enabled, model.IsEnabled);
            Assert.IsTrue(model.CanLaunchEditor, "Manage snippets doesn't depend on expansion being on.");
            foreach (PropertyInfo property in typeof(TextExpanderViewModel).GetProperties())
            {
                Assert.IsTrue(changed.Exists(name => string.IsNullOrEmpty(name) || name == property.Name), $"{property.Name} is not refreshed.");
            }
        }
    }

    private static TextExpanderViewModel Create(
        Action launch,
        GpoRuleConfigured policy = GpoRuleConfigured.NotConfigured,
        bool isElevated = false,
        Mock<TextExpanderSettingsUtils> settingsStore = null,
        GeneralSettings general = null,
        IFileSystem fileSystem = null)
    {
        var utils = settingsStore ?? new Mock<TextExpanderSettingsUtils>(new FileSystem(), null);
        utils.Setup(instance => instance.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
            TextExpanderSettings.ModuleName,
            SettingsUtils.DefaultFileName)).Returns(new TextExpanderSettings());
        var repository = new Mock<ISettingsRepository<GeneralSettings>>();
        repository.SetupGet(instance => instance.SettingsConfig).Returns(general ?? new GeneralSettings());
        TextExpanderSettingsUtils store = fileSystem is null ? utils.Object : new TextExpanderSettingsUtils(fileSystem);
        return new TextExpanderViewModel(store, repository.Object, _ => 0, isElevated, launch, () => policy);
    }
}
