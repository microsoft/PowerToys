// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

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

        [TestMethod]
        public void QuickAccessShortcut_ResetRestoresNonNullEmptyDefaultAndNotifies()
        {
            var settings = new GeneralSettings();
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

            viewModel.QuickAccessShortcut = new HotkeySettings(false, true, true, false, 0x51); // Ctrl+Alt+Q
            sentMessages.Clear();

            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

            // Reset (null) must restore a non-null empty default rather than storing null.
            viewModel.QuickAccessShortcut = null;

            Assert.IsNotNull(viewModel.QuickAccessShortcut);
            Assert.IsTrue(viewModel.QuickAccessShortcut.IsEmpty());
            Assert.AreEqual(0, viewModel.QuickAccessShortcut.Code);
            Assert.IsNotNull(settings.QuickAccessShortcut);
            Assert.IsTrue(settings.QuickAccessShortcut.IsEmpty());
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.QuickAccessShortcut));
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()["GeneralSettings"]);
            Assert.AreEqual(1, sentMessages.Count);

            var payload = JsonSerializer.Deserialize<OutGoingGeneralSettings>(sentMessages[0]);
            Assert.IsNotNull(payload?.GeneralSettings?.QuickAccessShortcut);
            Assert.IsTrue(payload.GeneralSettings.QuickAccessShortcut.IsEmpty());

            // Resetting when already empty must still notify so ShortcutControl receives a non-null object back.
            notifications.Clear();
            viewModel.QuickAccessShortcut = null;

            Assert.IsNotNull(viewModel.QuickAccessShortcut);
            Assert.IsTrue(viewModel.QuickAccessShortcut.IsEmpty());
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.QuickAccessShortcut));
        }

        [TestMethod]
        public void QuickAccessShortcut_ClearAssignsEmptyHotkey()
        {
            var settings = new GeneralSettings();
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

            viewModel.QuickAccessShortcut = new HotkeySettings(false, true, true, false, 0x51); // Ctrl+Alt+Q
            sentMessages.Clear();

            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

            viewModel.QuickAccessShortcut = new HotkeySettings();

            Assert.IsNotNull(viewModel.QuickAccessShortcut);
            Assert.IsTrue(viewModel.QuickAccessShortcut.IsEmpty());
            Assert.AreEqual(0, viewModel.QuickAccessShortcut.Code);
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.QuickAccessShortcut));
            Assert.AreEqual(1, sentMessages.Count);
        }

        [TestMethod]
        public void QuickAccessShortcut_NullInDeserializedSettingsFallsBackToNonNullDefault()
        {
            var settings = JsonSerializer.Deserialize<GeneralSettings>("{\"quick_access_shortcut\": null}");
            Assert.IsNotNull(settings);
            Assert.IsNotNull(settings.QuickAccessShortcut);
            Assert.IsTrue(settings.QuickAccessShortcut.IsEmpty());

            var repository = new Mock<ISettingsRepository<GeneralSettings>>();
            repository.SetupGet(x => x.SettingsConfig).Returns(settings);

            using var viewModel = new TestGeneralViewModel(
                repository.Object,
                string.Empty,
                string.Empty,
                false,
                false,
                _ => 0,
                _ => 0,
                () => { });

            Assert.IsNotNull(viewModel.QuickAccessShortcut);
            Assert.IsTrue(viewModel.QuickAccessShortcut.IsEmpty());
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()["GeneralSettings"]);
        }

        [TestMethod]
        public void GeneralPageConditionalInfoBarsBindIsTabStopToIsOpen()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PowerToys.slnx")))
            {
                dir = dir.Parent;
            }

            Assert.IsNotNull(dir, "Could not locate PowerToys repository root.");

            var xamlPath = Path.Combine(
                dir.FullName,
                @"src\settings-ui\Settings.UI\SettingsXAML\Views\GeneralPage.xaml");

            Assert.IsTrue(File.Exists(xamlPath), $"Could not find XAML file at {xamlPath}");

            var doc = XDocument.Load(xamlPath);
            XNamespace xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

            var infoBars = doc.Descendants()
                .Where(e => e.Name.LocalName == "InfoBar")
                .ToList();

            var languageRestartInfo = infoBars.SingleOrDefault(
                e => (string)e.Attribute(xamlNamespace + "Uid") == "LanguageRestartInfo");

            Assert.IsNotNull(languageRestartInfo, "LanguageRestartInfo InfoBar was not found in GeneralPage.xaml.");

            var normalizedLanguageIsOpen = NormalizeBindingExpression((string)languageRestartInfo.Attribute("IsOpen"));
            var normalizedLanguageIsTabStop = NormalizeBindingExpression((string)languageRestartInfo.Attribute("IsTabStop"));
            var expectedLanguageBinding = NormalizeBindingExpression("{x:Bind ViewModel.LanguageChanged, Mode=OneWay}");

            Assert.AreEqual(
                expectedLanguageBinding,
                normalizedLanguageIsOpen,
                "LanguageRestartInfo IsOpen must bind OneWay to ViewModel.LanguageChanged.");
            Assert.AreEqual(
                normalizedLanguageIsOpen,
                normalizedLanguageIsTabStop,
                "LanguageRestartInfo IsTabStop must match IsOpen so the closed InfoBar is not a hidden tab stop.");

            var conditionallyClosedInfoBars = infoBars
                .Where(e =>
                {
                    var isOpen = ((string)e.Attribute("IsOpen"))?.Trim();
                    var isClosable = ((string)e.Attribute("IsClosable"))?.Trim();
                    var visibility = ((string)e.Attribute("Visibility"))?.Trim();
                    var isAlwaysOpen = string.Equals(isOpen, "True", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(isClosable, "False", StringComparison.OrdinalIgnoreCase);
                    return !isAlwaysOpen
                        && !string.Equals(visibility, "Collapsed", StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            CollectionAssert.Contains(
                conditionallyClosedInfoBars,
                languageRestartInfo,
                "LanguageRestartInfo must be checked among GeneralPage.xaml InfoBars that can be closed.");

            foreach (var infoBar in conditionallyClosedInfoBars)
            {
                var uid = (string)infoBar.Attribute(xamlNamespace + "Uid") ?? "<unnamed>";
                var name = ((string)infoBar.Attribute(xamlNamespace + "Name") ?? (string)infoBar.Attribute("Name"))?.Trim();
                var isOpen = ((string)infoBar.Attribute("IsOpen"))?.Trim();
                var isClosable = ((string)infoBar.Attribute("IsClosable"))?.Trim();
                var isTabStop = ((string)infoBar.Attribute("IsTabStop"))?.Trim();

                Assert.IsFalse(
                    string.Equals(isTabStop, "True", StringComparison.OrdinalIgnoreCase),
                    $"InfoBar '{uid}' can be closed and must not hardcode IsTabStop=\"True\".");

                if (string.IsNullOrEmpty(isTabStop) || string.Equals(isTabStop, "False", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var normalizedIsTabStop = NormalizeBindingExpression(isTabStop);
                if (IsSelfIsOpenBinding(normalizedIsTabStop, name))
                {
                    continue;
                }

                Assert.IsTrue(
                    !string.IsNullOrEmpty(isOpen) && isOpen.StartsWith('{'),
                    $"InfoBar '{uid}' sets IsTabStop=\"{isTabStop}\" without binding IsOpen or binding IsTabStop directly to its own IsOpen property.");

                var isNonClosable = string.Equals(isClosable, "False", StringComparison.OrdinalIgnoreCase);
                if (!isNonClosable)
                {
                    var normalizedIsOpen = NormalizeBindingExpression(isOpen);
                    Assert.IsTrue(
                        normalizedIsOpen.Contains("Mode=TwoWay", StringComparison.Ordinal),
                        $"Closable InfoBar '{uid}' binds IsTabStop to its IsOpen source, so IsOpen must use Mode=TwoWay (or bind IsTabStop directly to IsOpen).");
                }

                Assert.AreEqual(
                    NormalizeBindingExpression(isOpen, treatTwoWayAsOneWay: true),
                    normalizedIsTabStop,
                    $"Conditional InfoBar '{uid}' must bind IsTabStop to the same expression as IsOpen.");
            }
        }

        [TestMethod]
        public void LanguagesIndexChangeTogglesLanguageChangedAndNotifies()
        {
            var settings = new GeneralSettings();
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

            Assert.IsTrue(viewModel.Languages.Count > 1, "Expected multiple languages to test LanguageChanged transitions.");
            Assert.IsFalse(viewModel.LanguageChanged);

            var initialIndex = viewModel.LanguagesIndex;
            var alternateIndex = (initialIndex + 1) % viewModel.Languages.Count;
            var notifications = new List<string>();
            viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
            sentMessages.Clear();

            viewModel.LanguagesIndex = alternateIndex;

            Assert.IsTrue(viewModel.LanguageChanged);
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.LanguageChanged));
            Assert.AreEqual(1, sentMessages.Count);

            notifications.Clear();
            sentMessages.Clear();

            viewModel.LanguagesIndex = initialIndex;

            Assert.IsFalse(viewModel.LanguageChanged);
            CollectionAssert.Contains(notifications, nameof(GeneralViewModel.LanguageChanged));
            Assert.AreEqual(1, sentMessages.Count);
        }

        private static bool IsSelfIsOpenBinding(string normalizedIsTabStop, string elementName)
        {
            if (string.Equals(
                normalizedIsTabStop,
                "{Binding Mode=OneWay, Path=IsOpen, RelativeSource={RelativeSource Mode=Self}}",
                StringComparison.Ordinal))
            {
                return true;
            }

            if (string.IsNullOrEmpty(elementName))
            {
                return false;
            }

            return string.Equals(
                    normalizedIsTabStop,
                    $"{{x:Bind Mode=OneWay, Path={elementName}.IsOpen}}",
                    StringComparison.Ordinal)
                || string.Equals(
                    normalizedIsTabStop,
                    $"{{Binding ElementName={elementName}, Mode=OneWay, Path=IsOpen}}",
                    StringComparison.Ordinal);
        }

        private static string NormalizeBindingExpression(string expression, bool treatTwoWayAsOneWay = false)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return string.Empty;
            }

            var trimmed = expression.Trim();
            if (!trimmed.StartsWith('{') || !trimmed.EndsWith('}'))
            {
                return trimmed;
            }

            var inner = trimmed.Substring(1, trimmed.Length - 2).Trim();
            var firstWhitespaceIndex = -1;
            for (var i = 0; i < inner.Length; i++)
            {
                if (char.IsWhiteSpace(inner[i]))
                {
                    firstWhitespaceIndex = i;
                    break;
                }
            }

            string extensionName;
            var rawArgs = new List<string>();
            if (firstWhitespaceIndex < 0)
            {
                extensionName = inner;
            }
            else
            {
                extensionName = inner.Substring(0, firstWhitespaceIndex).Trim();
                var argsText = inner.Substring(firstWhitespaceIndex + 1).Trim();
                rawArgs = SplitTopLevelArguments(argsText);
            }

            var normalizedArgs = new List<string>(rawArgs.Count + 1);
            var hasExplicitMode = false;

            for (var i = 0; i < rawArgs.Count; i++)
            {
                var rawArg = rawArgs[i];
                if (string.IsNullOrEmpty(rawArg))
                {
                    continue;
                }

                var equalsIndex = FindTopLevelEquals(rawArg);
                string key;
                string value;
                if (equalsIndex < 0)
                {
                    if (i == 0 && (string.Equals(extensionName, "x:Bind", StringComparison.Ordinal)
                        || string.Equals(extensionName, "Binding", StringComparison.Ordinal)))
                    {
                        key = "Path";
                        value = rawArg;
                    }
                    else if (i == 0 && string.Equals(extensionName, "RelativeSource", StringComparison.Ordinal))
                    {
                        key = "Mode";
                        value = rawArg;
                    }
                    else
                    {
                        normalizedArgs.Add(rawArg);
                        continue;
                    }
                }
                else
                {
                    key = rawArg.Substring(0, equalsIndex).Trim();
                    value = rawArg.Substring(equalsIndex + 1).Trim();
                    if (value.StartsWith('{') && value.EndsWith('}'))
                    {
                        value = NormalizeBindingExpression(value);
                    }
                }

                if (string.Equals(key, "Mode", StringComparison.Ordinal))
                {
                    hasExplicitMode = true;
                    if (treatTwoWayAsOneWay && string.Equals(value, "TwoWay", StringComparison.Ordinal))
                    {
                        value = "OneWay";
                    }
                }

                normalizedArgs.Add($"{key}={value}");
            }

            if (!hasExplicitMode)
            {
                if (string.Equals(extensionName, "Binding", StringComparison.Ordinal))
                {
                    normalizedArgs.Add("Mode=OneWay");
                }
                else if (string.Equals(extensionName, "x:Bind", StringComparison.Ordinal))
                {
                    normalizedArgs.Add("Mode=OneTime");
                }
            }

            if (normalizedArgs.Count == 0)
            {
                return "{" + extensionName + "}";
            }

            normalizedArgs.Sort(StringComparer.Ordinal);
            return "{" + extensionName + " " + string.Join(", ", normalizedArgs) + "}";
        }

        private static List<string> SplitTopLevelArguments(string argsText)
        {
            var args = new List<string>();
            var braceDepth = 0;
            var parenDepth = 0;
            var quoteChar = '\0';
            var start = 0;

            for (var i = 0; i < argsText.Length; i++)
            {
                var ch = argsText[i];
                if (quoteChar != '\0')
                {
                    if (ch == '\\' && i + 1 < argsText.Length)
                    {
                        i++;
                    }
                    else if (ch == quoteChar)
                    {
                        quoteChar = '\0';
                    }

                    continue;
                }

                if (ch == '\'' || ch == '"')
                {
                    quoteChar = ch;
                }
                else if (ch == '{')
                {
                    braceDepth++;
                }
                else if (ch == '}' && braceDepth > 0)
                {
                    braceDepth--;
                }
                else if (ch == '(')
                {
                    parenDepth++;
                }
                else if (ch == ')' && parenDepth > 0)
                {
                    parenDepth--;
                }
                else if (ch == ',' && braceDepth == 0 && parenDepth == 0)
                {
                    args.Add(argsText.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }

            args.Add(argsText.Substring(start).Trim());
            return args;
        }

        private static int FindTopLevelEquals(string argument)
        {
            var braceDepth = 0;
            var parenDepth = 0;
            var quoteChar = '\0';

            for (var i = 0; i < argument.Length; i++)
            {
                var ch = argument[i];
                if (quoteChar != '\0')
                {
                    if (ch == '\\' && i + 1 < argument.Length)
                    {
                        i++;
                    }
                    else if (ch == quoteChar)
                    {
                        quoteChar = '\0';
                    }

                    continue;
                }

                if (ch == '\'' || ch == '"')
                {
                    quoteChar = ch;
                }
                else if (ch == '{')
                {
                    braceDepth++;
                }
                else if (ch == '}' && braceDepth > 0)
                {
                    braceDepth--;
                }
                else if (ch == '(')
                {
                    parenDepth++;
                }
                else if (ch == ')' && parenDepth > 0)
                {
                    parenDepth--;
                }
                else if (ch == '=' && braceDepth == 0 && parenDepth == 0)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
