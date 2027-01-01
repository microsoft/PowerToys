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
    public class Hosts
    {
        [TestMethod]
        public void SettingsWithoutActivationShortcutLoadWithEmptyShortcut()
        {
            const string existingSettings = "{\"properties\":{\"LaunchAdministrator\":{\"value\":false}},\"name\":\"Hosts\",\"version\":\"1.0\"}";

            var settings = JsonSerializer.Deserialize<HostsSettings>(existingSettings);

            Assert.IsNotNull(settings.Properties.ActivationShortcut);
            Assert.IsTrue(settings.Properties.ActivationShortcut.IsEmpty());
            Assert.IsFalse(settings.Properties.LaunchAdministrator);
        }

        [TestMethod]
        public void ActivationShortcutChangeIsSavedAndSentToRunner()
        {
            var settings = new HostsSettings();
            var saved = new List<string>();
            var ipcMessages = new List<string>();
            using var viewModel = CreateViewModel(settings, saved, ipcMessages);

            viewModel.ActivationShortcut = new HotkeySettings(true, true, false, true, 0x48); // Win+Ctrl+Shift+H

            Assert.AreEqual(1, saved.Count);
            Assert.AreEqual(1, ipcMessages.Count);
            using var document = JsonDocument.Parse(ipcMessages[0]);
            var shortcut = document.RootElement.GetProperty("powertoys").GetProperty(HostsSettings.ModuleName).GetProperty("properties").GetProperty("ActivationShortcut");
            Assert.IsTrue(shortcut.GetProperty("win").GetBoolean());
            Assert.IsTrue(shortcut.GetProperty("ctrl").GetBoolean());
            Assert.IsTrue(shortcut.GetProperty("shift").GetBoolean());
            Assert.IsFalse(shortcut.GetProperty("alt").GetBoolean());
            Assert.AreEqual(0x48, shortcut.GetProperty("code").GetInt32());
            CollectionAssert.AreEqual(new[] { viewModel.ActivationShortcut }, viewModel.GetAllHotkeySettings()[HostsSettings.ModuleName]);
        }

        [TestMethod]
        public void ClearingActivationShortcutStoresEmptyShortcut()
        {
            var settings = new HostsSettings();
            settings.Properties.ActivationShortcut = new HotkeySettings(true, true, false, true, 0x48);
            var ipcMessages = new List<string>();
            using var viewModel = CreateViewModel(settings, new List<string>(), ipcMessages);

            viewModel.ActivationShortcut = null;

            Assert.IsNotNull(settings.Properties.ActivationShortcut);
            Assert.IsTrue(settings.Properties.ActivationShortcut.IsEmpty());
            Assert.AreEqual(1, ipcMessages.Count);
        }

        [TestMethod]
        public void LaunchAdministratorChangeIsSentToRunner()
        {
            var settings = new HostsSettings();
            var ipcMessages = new List<string>();
            using var viewModel = CreateViewModel(settings, new List<string>(), ipcMessages);

            viewModel.LaunchAdministrator = false;

            // The runner needs this value to decide whether the activation shortcut launches elevated.
            Assert.AreEqual(1, ipcMessages.Count);
            using var document = JsonDocument.Parse(ipcMessages[0]);
            var launchAdministrator = document.RootElement.GetProperty("powertoys").GetProperty(HostsSettings.ModuleName).GetProperty("properties").GetProperty("LaunchAdministrator");
            Assert.IsFalse(launchAdministrator.GetProperty("value").GetBoolean());
        }

        private static HostsViewModel CreateViewModel(HostsSettings settings, List<string> saved, List<string> ipcMessages)
        {
            var settingsUtils = new Mock<SettingsUtils>(new FileSystem(), null);
            settingsUtils
                .Setup(x => x.SaveSettings(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string>((json, module, file) => saved.Add(json));

            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.Setup(x => x.SettingsConfig).Returns(new GeneralSettings());

            var hostsSettingsRepository = new Mock<ISettingsRepository<HostsSettings>>();
            hostsSettingsRepository.Setup(x => x.SettingsConfig).Returns(settings);

            return new HostsViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                hostsSettingsRepository.Object,
                msg =>
                {
                    ipcMessages.Add(msg);
                    return 0;
                },
                false);
        }
    }
}
