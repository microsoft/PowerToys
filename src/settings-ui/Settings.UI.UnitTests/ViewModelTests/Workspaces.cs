// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class Workspaces
    {
        private InMemorySettingsRepository<GeneralSettings> _generalSettingsRepository;
        private InMemorySettingsRepository<WorkspacesSettings> _moduleSettingsRepository;
        private List<string> _sentMessages;

        [TestInitialize]
        public void Initialize()
        {
            _generalSettingsRepository = new InMemorySettingsRepository<GeneralSettings>(new GeneralSettings());
            _moduleSettingsRepository = new InMemorySettingsRepository<WorkspacesSettings>(new WorkspacesSettings());
            _sentMessages = new List<string>();
        }

        [TestMethod]
        public void IsEnabledTogglesGeneralSettingsAndSendsIpc()
        {
            var viewModel = CreateViewModel();
            if (viewModel.IsEnabledGpoConfigured)
            {
                Assert.Inconclusive("Workspaces enabled state is controlled by host GPO.");
            }

            _generalSettingsRepository.SettingsConfig.Enabled.Workspaces = false;
            viewModel.RefreshEnabledState();
            Assert.IsFalse(viewModel.IsEnabled);

            viewModel.IsEnabled = true;

            Assert.IsTrue(viewModel.IsEnabled);
            Assert.IsTrue(_generalSettingsRepository.SettingsConfig.Enabled.Workspaces);
            Assert.AreEqual(1, _sentMessages.Count);
            var enabledPayload = JsonSerializer.Deserialize<OutGoingGeneralSettings>(_sentMessages[0]);
            Assert.IsTrue(enabledPayload.GeneralSettings.Enabled.Workspaces);

            viewModel.IsEnabled = false;

            Assert.IsFalse(viewModel.IsEnabled);
            Assert.IsFalse(_generalSettingsRepository.SettingsConfig.Enabled.Workspaces);
            Assert.AreEqual(2, _sentMessages.Count);
            var disabledPayload = JsonSerializer.Deserialize<OutGoingGeneralSettings>(_sentMessages[1]);
            Assert.IsFalse(disabledPayload.GeneralSettings.Enabled.Workspaces);
        }

        [TestMethod]
        public void LaunchEditorCommandSendsLaunchEditorActionIpc()
        {
            var viewModel = CreateViewModel();

            viewModel.LaunchEditorEventHandler.Execute(null);

            Assert.AreEqual(1, _sentMessages.Count);
            var json = JsonNode.Parse(_sentMessages[0]);
            Assert.AreEqual("LaunchEditor", json["action"]?["Workspaces"]?["action_name"]?.GetValue<string>());
        }

        [TestMethod]
        public void HotkeyPersistsSendsIpcAndResetsNullToDefault()
        {
            var customFileSystem = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
            var isolatedSettingsUtils = new SettingsUtils(customFileSystem);
            var viewModel = new WorkspacesViewModel(
                isolatedSettingsUtils,
                _generalSettingsRepository,
                _moduleSettingsRepository,
                msg =>
                {
                    _sentMessages.Add(msg);
                    return 0;
                });

            var replacement = new HotkeySettings(true, true, false, true, 0x4B);
            viewModel.Hotkey = replacement;

            Assert.AreEqual(replacement, viewModel.Hotkey);
            Assert.AreEqual(replacement, _moduleSettingsRepository.SettingsConfig.Properties.Hotkey.Value);
            CollectionAssert.AreEqual(new[] { replacement }, viewModel.GetAllHotkeySettings()[WorkspacesSettings.ModuleName]);
            Assert.AreEqual(1, _sentMessages.Count);
            var ipcJson = JsonNode.Parse(_sentMessages[0]);
            Assert.AreEqual(0x4B, ipcJson["powertoys"]?[WorkspacesSettings.ModuleName]?["properties"]?["hotkey"]?["value"]?["code"]?.GetValue<int>());

            var saved = isolatedSettingsUtils.GetSettingsOrDefault<WorkspacesSettings>(WorkspacesSettings.ModuleName);
            Assert.AreEqual(replacement, saved.Properties.Hotkey.Value);

            viewModel.Hotkey = null;

            Assert.AreEqual(WorkspacesProperties.DefaultHotkeyValue, viewModel.Hotkey);
            Assert.AreEqual(WorkspacesProperties.DefaultHotkeyValue, _moduleSettingsRepository.SettingsConfig.Properties.Hotkey.Value);
            Assert.AreEqual(2, _sentMessages.Count);
        }

        [TestMethod]
        public void SettingSameEnabledOrHotkeyValueDoesNotSendDuplicateIpc()
        {
            var viewModel = CreateViewModel();
            if (viewModel.IsEnabledGpoConfigured)
            {
                Assert.Inconclusive("Workspaces enabled state is controlled by host GPO.");
            }

            var changed = new List<string>();
            viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            bool currentEnabled = viewModel.IsEnabled;
            HotkeySettings currentHotkey = viewModel.Hotkey;

            viewModel.IsEnabled = currentEnabled;
            viewModel.Hotkey = currentHotkey;

            Assert.AreEqual(0, _sentMessages.Count);
            Assert.AreEqual(0, changed.Count);

            viewModel.IsEnabled = !currentEnabled;
            CollectionAssert.Contains(changed, nameof(WorkspacesViewModel.IsEnabled));
            Assert.AreEqual(1, _sentMessages.Count);
        }

        [TestMethod]
        public void ConstructorRejectsNullDependencies()
        {
            var isolatedSettingsUtils = new SettingsUtils(new System.IO.Abstractions.TestingHelpers.MockFileSystem());
            Assert.ThrowsExactly<ArgumentNullException>(() => new WorkspacesViewModel(null, _generalSettingsRepository, _moduleSettingsRepository, _ => 0));
            Assert.ThrowsExactly<ArgumentNullException>(() => new WorkspacesViewModel(isolatedSettingsUtils, null, _moduleSettingsRepository, _ => 0));
            Assert.ThrowsExactly<ArgumentNullException>(() => new WorkspacesViewModel(isolatedSettingsUtils, _generalSettingsRepository, null, _ => 0));
        }

        private WorkspacesViewModel CreateViewModel()
        {
            var customFileSystem = new System.IO.Abstractions.TestingHelpers.MockFileSystem();
            var isolatedSettingsUtils = new SettingsUtils(customFileSystem);
            return new WorkspacesViewModel(
                isolatedSettingsUtils,
                _generalSettingsRepository,
                _moduleSettingsRepository,
                msg =>
                {
                    _sentMessages.Add(msg);
                    return 0;
                });
        }

        private sealed class InMemorySettingsRepository<T> : ISettingsRepository<T>
            where T : ISettingsConfig, new()
        {
            public InMemorySettingsRepository(T config)
            {
                SettingsConfig = config;
            }

            public event Action<T> SettingsChanged
            {
                add { }
                remove { }
            }

            public T SettingsConfig { get; set; }

            public bool ReloadSettings() => true;
        }
    }
}
