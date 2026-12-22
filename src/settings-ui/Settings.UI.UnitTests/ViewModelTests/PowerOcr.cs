// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.Services;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Globalization;

namespace ViewModelTests
{
    [TestClass]
    public class PowerOcr
    {
        private static readonly string[] LanguageTags = { "en-US", "fr-CA", "ja-JP" };

        [TestMethod]
        public void PreferredLanguageIsReselectedWhenNativeNameDiffersFromDisplayName()
        {
            var languages = LanguageTags
                .Select(tag => new Language(tag))
                .OrderBy(language => language.NativeName)
                .ToList();
            var powerOcrSettings = new PowerOcrSettings();

            using var viewModel = CreateViewModel(powerOcrSettings);
            viewModel.UpdateLanguages(languages);
            int fallbackIndex = viewModel.LanguageIndex;

            // Pick a language that is not the fallback and whose localized name differs from its native name.
            int preferredIndex = Enumerable.Range(0, languages.Count)
                .FirstOrDefault(
                    i => i != fallbackIndex && !languages[i].NativeName.Equals(languages[i].DisplayName, StringComparison.OrdinalIgnoreCase),
                    -1);
            if (preferredIndex < 0)
            {
                Assert.Inconclusive("No test language has a native name that differs from its display name.");
            }

            viewModel.LanguageIndex = preferredIndex;
            Assert.AreEqual(languages[preferredIndex].NativeName, powerOcrSettings.Properties.PreferredLanguage);

            // Reopening the dropdown refreshes the same view model.
            viewModel.UpdateLanguages(languages);
            Assert.AreEqual(preferredIndex, viewModel.LanguageIndex);

            // Reopening the Settings page creates a new view model over the persisted settings.
            using var reopenedViewModel = CreateViewModel(powerOcrSettings);
            reopenedViewModel.UpdateLanguages(languages);
            Assert.AreEqual(preferredIndex, reopenedViewModel.LanguageIndex);
            Assert.AreEqual(languages[preferredIndex].NativeName, powerOcrSettings.Properties.PreferredLanguage);
        }

        [TestMethod]
        public void DefaultCaptureModeIsSavedOnceAndNotSentToRunner()
        {
            var saved = new List<(string Json, string Module)>();
            var ipcMessages = new List<string>();
            var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            settingsUtils
                .Setup(x => x.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string>((json, module, file) => saved.Add((json, module)));

            using var viewModel = CreateViewModel(
                new PowerOcrSettings(),
                settingsUtils,
                msg =>
                {
                    ipcMessages.Add(msg);
                    return 0;
                });

            viewModel.DefaultCaptureMode = 1;
            viewModel.DefaultCaptureMode = 2;
            viewModel.DefaultCaptureMode = 2;
            viewModel.DefaultCaptureMode = 7;

            Assert.AreEqual(2, saved.Count);
            int[] expectedModes = { 1, 2 };
            for (int i = 0; i < saved.Count; i++)
            {
                Assert.AreEqual(PowerOcrSettings.ModuleName, saved[i].Module);
                using var document = JsonDocument.Parse(saved[i].Json);
                Assert.AreEqual(expectedModes[i], document.RootElement.GetProperty("properties").GetProperty("DefaultCaptureMode").GetInt32());
            }

            // Text Extractor reads the mode from settings.json, so Runner never needs it.
            Assert.AreEqual(0, ipcMessages.Count);
            Assert.AreEqual(2, viewModel.DefaultCaptureMode);
        }

        [TestMethod]
        public void ReloadedCaptureModeRefreshesWithoutSavingOrSendingToRunner()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = new PowerOcrSettings();
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            // UpdateLanguages() always clears this list, so any call from the reload path shows up here.
            int languageListChanges = 0;
            viewModel.AvailableLanguages.CollectionChanged += (s, e) => languageListChanges++;

            current = CreateSettings(PowerOcrCaptureMode.Table);
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreEqual(2, viewModel.DefaultCaptureMode);
            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.DefaultCaptureMode));
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.LanguageIndex));
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.AvailableLanguages));
            Assert.AreEqual(0, languageListChanges);
            Assert.AreEqual(0, saved.Count);
            Assert.AreEqual(0, ipcMessages.Count);
        }

        [TestMethod]
        public void ShortcutEditAfterRepositoryReloadKeepsReloadedMode()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = new PowerOcrSettings();
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);

            current = CreateSettings(PowerOcrCaptureMode.Table);
            repository.Raise(r => r.SettingsChanged += null, current);
            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4F); // Ctrl+Alt+O

            Assert.AreEqual(1, saved.Count);
            var savedProperties = JsonNode.Parse(saved[0])["properties"];
            Assert.AreEqual(2, savedProperties["DefaultCaptureMode"].GetValue<int>());
            var savedShortcut = savedProperties["ActivationShortcut"];
            Assert.IsFalse(savedShortcut["win"].GetValue<bool>());
            Assert.IsTrue(savedShortcut["ctrl"].GetValue<bool>());
            Assert.IsTrue(savedShortcut["alt"].GetValue<bool>());
            Assert.IsFalse(savedShortcut["shift"].GetValue<bool>());
            Assert.AreEqual(0x4F, savedShortcut["code"].GetValue<int>());

            // The shortcut still goes to Runner, so that message must carry the reloaded mode as well.
            Assert.AreEqual(1, ipcMessages.Count);
            Assert.AreEqual(2, JsonNode.Parse(ipcMessages[0])["powertoys"][PowerOcrSettings.ModuleName]["properties"]["DefaultCaptureMode"].GetValue<int>());
        }

        [TestMethod]
        public void EditBeforeReloadReachesUiUsesLatestRepositorySettings()
        {
            var saved = new List<string>();
            var current = new PowerOcrSettings();
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), powerOcrSettingsRepository: repository);

            // The repository already holds the reloaded file, but SettingsChanged has not reached the page yet.
            current = CreateSettings(PowerOcrCaptureMode.Table);
            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4F);

            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(2, JsonNode.Parse(saved[0])["properties"]["DefaultCaptureMode"].GetValue<int>());
        }

        [TestMethod]
        public void OwnSaveEchoDoesNotSaveOrNotifyAgain()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = new PowerOcrSettings();
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);

            viewModel.DefaultCaptureMode = 1;
            Assert.AreEqual(1, saved.Count);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            // The watcher reloads our own save as a new instance with the same values.
            current = JsonSerializer.Deserialize(saved[0], SettingsSerializationContext.Default.PowerOcrSettings);
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(0, ipcMessages.Count);
            Assert.AreEqual(1, viewModel.DefaultCaptureMode);
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.DefaultCaptureMode));
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.LanguageIndex));
        }

        [TestMethod]
        public void ReloadWithSameShortcutKeepsConflictState()
        {
            // No conflict manager runs in unit tests, so nothing here sends a conflicts request.
            Assert.IsNull(GlobalHotkeyConflictManager.Instance);
            var current = new PowerOcrSettings();
            current.Properties.ActivationShortcut.HasConflict = true;
            current.Properties.ActivationShortcut.IsSystemConflict = true;
            current.Properties.ActivationShortcut.ConflictDescription = "x";
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, powerOcrSettingsRepository: repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            // Every reload builds a new shortcut object, here with the same keys.
            current = new PowerOcrSettings();
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreSame(current.Properties.ActivationShortcut, viewModel.ActivationShortcut);
            Assert.IsTrue(viewModel.ActivationShortcut.HasConflict);
            Assert.IsTrue(viewModel.ActivationShortcut.IsSystemConflict);
            Assert.AreEqual("x", viewModel.ActivationShortcut.ConflictDescription);
            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.ActivationShortcut));
        }

        [TestMethod]
        public void ReloadWithNullShortcutKeepsShownShortcut()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = new PowerOcrSettings();
            var shown = current.Properties.ActivationShortcut;
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            // A hand-edited "ActivationShortcut": null in settings.json.
            current = new PowerOcrSettings();
            current.Properties.ActivationShortcut = null;
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreSame(shown, viewModel.ActivationShortcut);
            Assert.AreSame(shown, current.Properties.ActivationShortcut);
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[PowerOcrSettings.ModuleName]);
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            Assert.AreEqual(0, saved.Count);
            Assert.AreEqual(0, ipcMessages.Count);
        }

        [TestMethod]
        public void ReloadWithNullPropertiesKeepsShownSettings()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = CreateSettings(PowerOcrCaptureMode.Table);
            var shown = current.Properties.ActivationShortcut;
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            // A hand-edited or DSC "properties": null in settings.json.
            current = new PowerOcrSettings { Properties = null };
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreEqual(2, viewModel.DefaultCaptureMode);
            Assert.AreSame(shown, viewModel.ActivationShortcut);
            Assert.IsNotNull(current.Properties);
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[PowerOcrSettings.ModuleName]);
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.DefaultCaptureMode));
            CollectionAssert.DoesNotContain(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            Assert.AreEqual(0, saved.Count);
            Assert.AreEqual(0, ipcMessages.Count);
        }

        [TestMethod]
        public void ReloadWithDifferentShortcutRebindsWithoutCarryingConflictState()
        {
            // No conflict manager runs in unit tests, so RequestAllConflicts() is not observed here.
            Assert.IsNull(GlobalHotkeyConflictManager.Instance);
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var current = new PowerOcrSettings();
            current.Properties.ActivationShortcut.HasConflict = true;
            current.Properties.ActivationShortcut.IsSystemConflict = true;
            current.Properties.ActivationShortcut.ConflictDescription = "x";
            var repository = CreateRepository(() => current);
            using var viewModel = CreateViewModel(null, RecordSaves(saved), RecordIpc(ipcMessages), repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            current = new PowerOcrSettings();
            current.Properties.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4F); // Ctrl+Alt+O
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreSame(current.Properties.ActivationShortcut, viewModel.ActivationShortcut);
            Assert.IsFalse(viewModel.ActivationShortcut.HasConflict);
            Assert.IsFalse(viewModel.ActivationShortcut.IsSystemConflict);
            Assert.IsNull(viewModel.ActivationShortcut.ConflictDescription);
            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            Assert.AreEqual(0, saved.Count);
            Assert.AreEqual(0, ipcMessages.Count);
        }

        [TestMethod]
        public void DisposeStopsListeningForSettingsChanges()
        {
            var current = new PowerOcrSettings();
            var repository = CreateRepository(() => current);
            var viewModel = CreateViewModel(null, powerOcrSettingsRepository: repository);
            var changed = new List<string>();
            viewModel.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            viewModel.Dispose();
            current = CreateSettings(PowerOcrCaptureMode.Table);
            repository.Raise(r => r.SettingsChanged += null, current);

            Assert.AreEqual(0, changed.Count);
            repository.VerifyRemove(r => r.SettingsChanged -= It.IsAny<Action<PowerOcrSettings>>(), Times.Once());
        }

        [TestMethod]
        public void ActivationShortcut_ResetRestoresDefaultAndNotifies()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            var settings = new PowerOcrSettings();
            using var viewModel = CreateViewModel(settings, RecordSaves(saved), RecordIpc(ipcMessages));

            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4F); // Ctrl+Alt+O
            saved.Clear();
            ipcMessages.Clear();

            var changed = new List<string>();
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            viewModel.ActivationShortcut = null;

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.IsNotNull(viewModel.ActivationShortcut);
            Assert.AreEqual(expected.Win, viewModel.ActivationShortcut.Win);
            Assert.AreEqual(expected.Ctrl, viewModel.ActivationShortcut.Ctrl);
            Assert.AreEqual(expected.Alt, viewModel.ActivationShortcut.Alt);
            Assert.AreEqual(expected.Shift, viewModel.ActivationShortcut.Shift);
            Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[PowerOcrSettings.ModuleName]);
            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(1, ipcMessages.Count);
            Assert.AreEqual(expected.Code, JsonNode.Parse(saved[0])["properties"]["ActivationShortcut"]["code"].GetValue<int>());

            // Resetting when already at the default must still notify so ShortcutControl receives the value back.
            changed.Clear();
            viewModel.ActivationShortcut = null;

            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
        }

        [TestMethod]
        public void ActivationShortcut_ClearAssignsEmptyHotkey()
        {
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            using var viewModel = CreateViewModel(new PowerOcrSettings(), RecordSaves(saved), RecordIpc(ipcMessages));

            var changed = new List<string>();
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            viewModel.ActivationShortcut = new HotkeySettings();

            Assert.IsNotNull(viewModel.ActivationShortcut);
            Assert.IsTrue(viewModel.ActivationShortcut.IsEmpty());
            Assert.AreEqual(0, viewModel.ActivationShortcut.Code);
            CollectionAssert.Contains(changed, nameof(PowerOcrViewModel.ActivationShortcut));
            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(1, ipcMessages.Count);
            Assert.AreEqual(0, JsonNode.Parse(saved[0])["properties"]["ActivationShortcut"]["code"].GetValue<int>());
        }

        private static PowerOcrViewModel CreateViewModel(
            PowerOcrSettings powerOcrSettings,
            Mock<SettingsUtils> settingsUtils = null,
            Func<string, int> ipcCallback = null,
            Mock<ISettingsRepository<PowerOcrSettings>> powerOcrSettingsRepository = null)
        {
            settingsUtils ??= new Mock<SettingsUtils>(new FileSystem(), null);
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            powerOcrSettingsRepository ??= CreateRepository(() => powerOcrSettings);

            // No dispatcher: settings reloads are applied inline, because unit tests have no UI thread.
            return new PowerOcrViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                powerOcrSettingsRepository.Object,
                ipcCallback ?? (_ => 0),
                null);
        }

        // SettingsConfig returns whatever current returns, so a test can swap in the instance a reload creates.
        private static Mock<ISettingsRepository<PowerOcrSettings>> CreateRepository(Func<PowerOcrSettings> current)
        {
            var repository = new Mock<ISettingsRepository<PowerOcrSettings>>();
            repository.SetupGet(r => r.SettingsConfig).Returns(current);
            return repository;
        }

        private static PowerOcrSettings CreateSettings(PowerOcrCaptureMode mode)
        {
            var settings = new PowerOcrSettings();
            settings.Properties.DefaultCaptureMode = mode;
            return settings;
        }

        private static Mock<SettingsUtils> RecordSaves(List<string> saved)
        {
            var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            settingsUtils
                .Setup(x => x.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string>((json, module, file) => saved.Add(json));
            return settingsUtils;
        }

        private static Func<string, int> RecordIpc(List<string> messages)
        {
            return message =>
            {
                messages.Add(message);
                return 0;
            };
        }
    }
}
