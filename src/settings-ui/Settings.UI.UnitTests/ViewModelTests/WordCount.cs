// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.IO.Abstractions;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class WordCount
    {
        private GeneralSettings general;
        private WordCountSettings settings;
        private Mock<SettingsUtils> settingsUtils;
        private List<string> messages;

        [TestInitialize]
        public void Initialize()
        {
            general = new GeneralSettings();
            settings = new WordCountSettings();
            settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            messages = new List<string>();
        }

        private WordCountViewModel CreateViewModel()
        {
            var generalRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalRepository.SetupGet(x => x.SettingsConfig).Returns(general);
            var moduleRepository = new Mock<ISettingsRepository<WordCountSettings>>();
            moduleRepository.SetupGet(x => x.SettingsConfig).Returns(settings);
            return new WordCountViewModel(settingsUtils.Object, generalRepository.Object, moduleRepository.Object, message =>
            {
                messages.Add(message);
                return 0;
            });
        }

        [TestMethod]
        public void EnableSendsGeneralSettingsAndDoesNotResendUnchangedValue()
        {
            using var viewModel = CreateViewModel();
            Assert.IsFalse(viewModel.IsEnabled);

            viewModel.IsEnabled = true;
            viewModel.IsEnabled = true;

            Assert.IsTrue(general.Enabled.WordCount);
            Assert.HasCount(1, messages);
            var outgoing = JsonSerializer.Deserialize<OutGoingGeneralSettings>(messages[0]);
            Assert.IsTrue(outgoing.GeneralSettings.Enabled.WordCount);
        }

        [TestMethod]
        public void ShortcutChangePersistsAndSendsMatchingModuleEnvelope()
        {
            using var viewModel = CreateViewModel();
            var custom = new HotkeySettings(true, false, false, true, 0x57);

            viewModel.ActivationShortcut = custom;

            Assert.AreSame(custom, settings.Properties.ActivationShortcut);
            Assert.AreSame(custom, viewModel.GetAllHotkeySettings()["WordCount"][0]);
            settingsUtils.Verify(
                x => x.SaveSettings(
                    It.Is<string>(json => json.Contains("\"ActivationShortcut\"")),
                    "WordCount",
                    It.IsAny<string>()),
                Times.Once);
            Assert.HasCount(1, messages);
            using var document = JsonDocument.Parse(messages[0]);
            var shortcut = document.RootElement.GetProperty("powertoys").GetProperty("WordCount").GetProperty("properties").GetProperty("ActivationShortcut");
            Assert.AreEqual(0x57, shortcut.GetProperty("code").GetInt32());
        }

        [TestMethod]
        public void NullShortcutRestoresDefaultAndRemainsAvailableForConflictDetection()
        {
            using var viewModel = CreateViewModel();
            viewModel.ActivationShortcut = new HotkeySettings(true, false, false, false, 0x57);

            viewModel.ActivationShortcut = null;

            Assert.IsFalse(viewModel.ActivationShortcut.Win);
            Assert.IsTrue(viewModel.ActivationShortcut.Ctrl);
            Assert.IsTrue(viewModel.ActivationShortcut.Alt);
            Assert.IsTrue(viewModel.ActivationShortcut.Shift);
            Assert.AreEqual(0x43, viewModel.ActivationShortcut.Code);
            Assert.AreSame(viewModel.ActivationShortcut, viewModel.GetAllHotkeySettings()["WordCount"][0]);
        }

        [TestMethod]
        public void RefreshReadsExternalEnabledStateWithoutSendingSettings()
        {
            using var viewModel = CreateViewModel();
            general.Enabled.WordCount = true;

            viewModel.RefreshEnabledState();

            Assert.IsTrue(viewModel.IsEnabled);
            Assert.IsEmpty(messages);
        }
    }
}
