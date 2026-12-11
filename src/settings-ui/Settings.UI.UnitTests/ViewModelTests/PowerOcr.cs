// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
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
            Func<string, int> ipcCallback = null)
        {
            settingsUtils ??= new Mock<SettingsUtils>(new FileSystem(), null);
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var powerOcrSettingsRepository = new Mock<ISettingsRepository<PowerOcrSettings>>();
            powerOcrSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(powerOcrSettings);

            return new PowerOcrViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                powerOcrSettingsRepository.Object,
                ipcCallback ?? (_ => 0));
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
