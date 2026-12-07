// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

using JsonSerializer = System.Text.Json.JsonSerializer;

namespace ViewModelTests
{
    [TestClass]
    public class General
    {
        public const string GeneralSettingsFileName = "Test\\GeneralSettings";

        private Mock<SettingsUtils> mockGeneralSettingsUtils;

        [TestInitialize]
        public void SetUpStubSettingUtils()
        {
            mockGeneralSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
        }

        private sealed class TestGeneralViewModel : GeneralViewModel
        {
            public TestGeneralViewModel(
                Microsoft.PowerToys.Settings.UI.Library.Interfaces.ISettingsRepository<GeneralSettings> settingsRepository,
                string runAsAdminText,
                string runAsUserText,
                bool isElevated,
                bool isAdmin,
                Func<string, int> ipcMSGCallBackFunc,
                Func<string, int> ipcMSGRestartAsAdminMSGCallBackFunc,
                Action checkForUpdatesAction,
                string configFileSubfolder = "")
                : base(settingsRepository, runAsAdminText, runAsUserText, isElevated, isAdmin, ipcMSGCallBackFunc, ipcMSGRestartAsAdminMSGCallBackFunc, checkForUpdatesAction, configFileSubfolder)
            {
            }

            protected override Microsoft.UI.Dispatching.DispatcherQueue GetDispatcherQueue()
            {
                return null;
            }
        }

        [TestMethod]
        public void ExternalSettingsRefreshDoesNotSendCachedGeneralSettings()
        {
            var settings = new GeneralSettings();
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(x => x.SettingsConfig).Returns(settings);
            var messages = new List<string>();
            using var viewModel = new TestGeneralViewModel(
                repository.Object,
                string.Empty,
                string.Empty,
                false,
                false,
                message =>
                {
                    messages.Add(message);
                    return 0;
                },
                _ => 0,
                () => { });
            messages.Clear();
            var before = settings.ToJsonString();
            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

            viewModel.RefreshSettingsOnExternalChange();

            Assert.AreEqual(0, messages.Count, "External refresh must not send a full settings message back to Runner.");
            Assert.AreEqual(before, settings.ToJsonString());
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.EnableDataDiagnostics));
        }

        [TestMethod]
        public void BackupStatusRefreshNotifiesUiWithoutSendingCachedGeneralSettings()
        {
            var settings = new GeneralSettings();
            settings.Enabled.PowerLauncher = true;
            settings.Enabled.ColorPicker = false;
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(x => x.SettingsConfig).Returns(settings);
            var sentMessages = new List<string>();
            using var viewModel = new TestGeneralViewModel(
                repository.Object,
                string.Empty,
                string.Empty,
                false,
                false,
                msg =>
                {
                    sentMessages.Add(msg);
                    return 0;
                },
                _ => 0,
                () => { });
            var before = settings.ToJsonString();
            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
            sentMessages.Clear();

            viewModel.NotifyAllBackupAndRestoreProperties();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    nameof(GeneralViewModel.LastSettingsBackupDate),
                    nameof(GeneralViewModel.LastSettingsBackupSource),
                    nameof(GeneralViewModel.LastSettingsBackupFileName),
                    nameof(GeneralViewModel.CurrentSettingMatchText),
                    nameof(GeneralViewModel.SettingsBackupMessage),
                    nameof(GeneralViewModel.BackupRestoreMessageSeverity),
                    nameof(GeneralViewModel.SettingsBackupRestoreMessageVisible),
                },
                notifications);
            Assert.AreEqual(0, sentMessages.Count);
            Assert.AreEqual(before, settings.ToJsonString());
        }

        [TestMethod]
        public void ReadOnlyStatusChangesDoNotSendCachedGeneralSettings()
        {
            var settings = new GeneralSettings();
            settings.Enabled.PowerLauncher = true;
            settings.Enabled.ColorPicker = false;
            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(x => x.SettingsConfig).Returns(settings);
            var sentMessages = new List<string>();
            using var viewModel = new TestGeneralViewModel(
                repository.Object,
                string.Empty,
                string.Empty,
                false,
                false,
                msg =>
                {
                    sentMessages.Add(msg);
                    return 0;
                },
                _ => 0,
                () => { });
            var before = settings.ToJsonString();
            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
            sentMessages.Clear();

            viewModel.IsBugReportRunning = true;
            viewModel.HideBackupAndRestoreMessageArea();

            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.IsBugReportRunning));
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.SettingsBackupRestoreMessageVisible));
            Assert.AreEqual(0, sentMessages.Count);
            Assert.AreEqual(before, settings.ToJsonString());
        }

        [TestMethod]
        [DataRow("v0.18.2")]
        [DataRow("v0.19.2")]
        [DataRow("v0.20.1")]
        [DataRow("v0.21.1")]
        [DataRow("v0.22.0")]
        public void OriginalFilesModificationTest(string version)
        {
            var settingPathMock = new Mock<SettingPath>();
            var fileMock = BackCompatTestProperties.GetGeneralSettingsIOProvider(version);

            var mockGeneralSettingsUtils = new SettingsUtils(fileMock.Object, settingPathMock.Object);
            GeneralSettings originalGeneralSettings = mockGeneralSettingsUtils.GetSettingsOrDefault<GeneralSettings>();

            var generalSettingsRepository = new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(mockGeneralSettingsUtils);

            // Initialise View Model with test Config files
            // Arrange
            Func<string, int> sendMockIPCConfigMSG = msg => 0;
            Func<string, int> sendRestartAdminIPCMessage = msg => 0;
            Action checkForUpdates = () => { };
            var viewModel = new TestGeneralViewModel(
                settingsRepository: generalSettingsRepository,
                runAsAdminText: "GeneralSettings_RunningAsAdminText",
                runAsUserText: "GeneralSettings_RunningAsUserText",
                isElevated: false,
                isAdmin: false,
                ipcMSGCallBackFunc: sendMockIPCConfigMSG,
                ipcMSGRestartAsAdminMSGCallBackFunc: sendRestartAdminIPCMessage,
                checkForUpdatesAction: checkForUpdates,
                configFileSubfolder: string.Empty);

            // Verify that the old settings persisted
            Assert.AreEqual(originalGeneralSettings.AutoDownloadUpdates, viewModel.AutoDownloadUpdates);
            Assert.AreEqual(originalGeneralSettings.IncludePrereleaseUpdates, viewModel.IncludePrereleaseUpdates);
            Assert.AreEqual(originalGeneralSettings.PowertoysVersion, viewModel.PowerToysVersion);
            Assert.AreEqual(originalGeneralSettings.RunElevated, viewModel.RunElevated);
            Assert.AreEqual(originalGeneralSettings.Startup, viewModel.Startup);

            // Verify that the stub file was used
            var expectedCallCount = 2;  // once via the view model, and once by the test (GetSettings<T>)
            BackCompatTestProperties.VerifyGeneralSettingsIOProviderWasRead(fileMock, expectedCallCount);
        }

        [TestMethod]
        public void IncludePrereleaseUpdatesShouldSendUpdatedSettingWhenSuccessful()
        {
            bool sawExpectedIpcPayload = false;
            bool updateCheckRequested = false;
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.IsTrue(snd.GeneralSettings.IncludePrereleaseUpdates);
                sawExpectedIpcPayload = true;
                return 0;
            };

            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action checkForUpdates = () => updateCheckRequested = true;
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                checkForUpdates,
                GeneralSettingsFileName);

            Assert.IsFalse(viewModel.IncludePrereleaseUpdates);

            viewModel.IncludePrereleaseUpdates = true;

            Assert.IsTrue(sawExpectedIpcPayload);
            Assert.IsTrue(updateCheckRequested);
        }

        [TestMethod]
        public void IsElevatedShouldUpdateRunasAdminStatusAttrsWhenSuccessful()
        {
            // Arrange
            Func<string, int> sendMockIPCConfigMSG = msg => { return 0; };
            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);

            Assert.AreEqual(viewModel.RunningAsUserDefaultText, viewModel.RunningAsText);
            Assert.IsFalse(viewModel.IsElevated);

            // Act
            viewModel.IsElevated = true;

            // Assert
            Assert.AreEqual(viewModel.RunningAsAdminDefaultText, viewModel.RunningAsText);
            Assert.IsTrue(viewModel.IsElevated);
        }

        [TestMethod]
        public void StartupShouldEnableRunOnStartUpWhenSuccessful()
        {
            // Assert
            bool sawExpectedIpcPayload = false;
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.IsTrue(snd.GeneralSettings.Startup);
                sawExpectedIpcPayload = true;
                return 0;
            };

            // Arrange
            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);
            Assert.IsFalse(viewModel.Startup);

            // act
            viewModel.Startup = true;
            Assert.IsTrue(sawExpectedIpcPayload);
        }

        [TestMethod]
        public void RunElevatedShouldEnableAlwaysRunElevatedWhenSuccessful()
        {
            // Assert
            bool sawExpectedIpcPayload = false;
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.IsTrue(snd.GeneralSettings.RunElevated);
                sawExpectedIpcPayload = true;
                return 0;
            };

            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };

            // Arrange
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);

            Assert.IsFalse(viewModel.RunElevated);

            // act
            viewModel.RunElevated = true;
            Assert.IsTrue(sawExpectedIpcPayload);
        }

        [TestMethod]
        public void IsLightThemeRadioButtonCheckedShouldThemeToLightWhenSuccessful()
        {
            // Arrange
            GeneralViewModel viewModel = null;
            bool sawExpectedIpcPayload = false;

            // Assert
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.AreEqual("light", snd.GeneralSettings.Theme);
                sawExpectedIpcPayload = true;
                return 0;
            };

            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };
            viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);
            Assert.AreNotEqual(1, viewModel.ThemeIndex);

            // act
            viewModel.ThemeIndex = 1;
            Assert.IsTrue(sawExpectedIpcPayload);
        }

        [TestMethod]
        public void IsDarkThemeRadioButtonCheckedShouldThemeToDarkWhenSuccessful()
        {
            // Arrange
            bool sawExpectedIpcPayload = false;
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.AreEqual("dark", snd.GeneralSettings.Theme);
                sawExpectedIpcPayload = true;
                return 0;
            };

            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);
            Assert.AreNotEqual(0, viewModel.ThemeIndex);

            // act
            viewModel.ThemeIndex = 0;
            Assert.IsTrue(sawExpectedIpcPayload);
        }

        [TestMethod]
        public void IsShowSysTrayIconEnabledByDefaultShouldDisableWhenSuccessful()
        {
            // Arrange
            bool sawExpectedIpcPayload = false;
            Func<string, int> sendMockIPCConfigMSG = msg =>
            {
                if (string.IsNullOrWhiteSpace(msg))
                {
                    return 0;
                }

                OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
                if (snd?.GeneralSettings is null)
                {
                    return 0;
                }

                Assert.IsFalse(snd.GeneralSettings.ShowSysTrayIcon);
                sawExpectedIpcPayload = true;
                return 0;
            };

            Func<string, int> sendRestartAdminIPCMessage = msg => { return 0; };
            Action sendCheckForUpdatesIPCMessage = () => { };
            GeneralViewModel viewModel = new TestGeneralViewModel(
                settingsRepository: SettingsRepository<GeneralSettings>.GetInstance(mockGeneralSettingsUtils.Object),
                "GeneralSettings_RunningAsAdminText",
                "GeneralSettings_RunningAsUserText",
                false,
                false,
                sendMockIPCConfigMSG,
                sendRestartAdminIPCMessage,
                sendCheckForUpdatesIPCMessage,
                GeneralSettingsFileName);
            Assert.IsTrue(viewModel.ShowSysTrayIcon);

            // Act
            viewModel.ShowSysTrayIcon = false;
            Assert.IsTrue(sawExpectedIpcPayload);
        }

        [TestMethod]
        public void AllModulesAreEnabledByDefault()
        {
            // arrange
            EnabledModules modules = new EnabledModules();

            // Assert
            Assert.IsTrue(modules.FancyZones);
            Assert.IsTrue(modules.ImageResizer);
            Assert.IsTrue(modules.PowerPreview);
            Assert.IsFalse(modules.ShortcutGuide);
            Assert.IsTrue(modules.PowerRename);
            Assert.IsFalse(modules.PowerLauncher);
            Assert.IsTrue(modules.ColorPicker);
        }
    }
}
