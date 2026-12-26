// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.BackwardsCompatibility;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class ColorPicker
    {
        /// <summary>
        /// Test if the original settings files were modified.
        /// </summary>
        [TestMethod]
        [DataRow("v0.20.1", "settings.json")] // Color picker was introduced in .20
        [DataRow("v0.21.1", "settings.json")]
        [DataRow("v0.22.0", "settings.json")]
        public void OriginalFilesModificationTest(string version, string fileName)
        {
            // Arrange
            var mockIOProvider = BackCompatTestProperties.GetModuleIOProvider(version, ColorPickerSettings.ModuleName, fileName);
            var settingPathMock = new Mock<SettingPath>();

            var mockSettingsUtils = new SettingsUtils(mockIOProvider.Object, settingPathMock.Object);
            ColorPickerSettings originalSettings = mockSettingsUtils.GetSettingsOrDefault<ColorPickerSettings>(ColorPickerSettings.ModuleName);

            var mockGeneralIOProvider = BackCompatTestProperties.GetGeneralSettingsIOProvider(version);

            var mockGeneralSettingsUtils = new SettingsUtils(mockGeneralIOProvider.Object, settingPathMock.Object);
            GeneralSettings originalGeneralSettings = mockGeneralSettingsUtils.GetSettingsOrDefault<GeneralSettings>();
            var generalSettingsRepository = new BackCompatTestProperties.MockSettingsRepository<GeneralSettings>(mockGeneralSettingsUtils);
            var colorPickerSettingsRepository = new BackCompatTestProperties.MockSettingsRepository<ColorPickerSettings>(mockSettingsUtils);

            // Act
            // Initialise View Model with test Config files
            using (var viewModel = new ColorPickerViewModel(
                mockSettingsUtils,
                generalSettingsRepository,
                colorPickerSettingsRepository,
                ColorPickerIsEnabledByDefaultIPC))
            {
                // Assert
                // Verify that the old settings persisted
                Assert.AreEqual(originalGeneralSettings.Enabled.ColorPicker, viewModel.IsEnabled);
                Assert.AreEqual(originalSettings.Properties.ActivationShortcut.ToString(), viewModel.ActivationShortcut.ToString());
                Assert.AreEqual(originalSettings.Properties.ChangeCursor, viewModel.ChangeCursor);

                // Settings files from before the editor on-top option keep the editor on top.
                Assert.IsTrue(viewModel.EditorAlwaysOnTop);

                // Verify that the stub file was used
                var expectedCallCount = 2;  // once via the view model, and once by the test (GetSettings<T>)
                BackCompatTestProperties.VerifyModuleIOProviderWasRead(mockIOProvider, ColorPickerSettings.ModuleName, expectedCallCount);
                BackCompatTestProperties.VerifyGeneralSettingsIOProviderWasRead(mockGeneralIOProvider, expectedCallCount);
            }
        }

        [TestMethod]
        public void ColorPickerIsEnabledByDefault()
        {
            var mockSettingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ColorPickerSettings>();
            using (var viewModel = new ColorPickerViewModel(
                ISettingsUtilsMocks.GetStubSettingsUtils<ColorPickerSettings>().Object,
                SettingsRepository<GeneralSettings>.GetInstance(ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>().Object),
                SettingsRepository<ColorPickerSettings>.GetInstance(SettingsUtils.Default),
                ColorPickerIsEnabledByDefaultIPC))
            {
                Assert.IsTrue(viewModel.IsEnabled);
            }
        }

        [TestMethod]
        public void ColorFormatsPreviewNotifiesWhenFormatsAreReordered()
        {
            var settingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ColorPickerSettings>();
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var colorPickerSettingsRepository = new Mock<ISettingsRepository<ColorPickerSettings>>();
            colorPickerSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new ColorPickerSettings());

            using var viewModel = new ColorPickerViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                colorPickerSettingsRepository.Object,
                _ => 0);

            var preview = viewModel.ColorFormatsPreview;
            var expectedFirstName = viewModel.ColorFormats[1].Name;
            var selectedFormatName = viewModel.SelectedColorRepresentationValue;
            var collectionChanged = false;
            preview.CollectionChanged += (_, _) => collectionChanged = true;

            viewModel.ColorFormats.Move(1, 0);

            Assert.AreSame(preview, viewModel.ColorFormatsPreview);
            Assert.IsTrue(collectionChanged);
            Assert.AreEqual(expectedFirstName, preview[0].Key);
            Assert.AreEqual(selectedFormatName, viewModel.SelectedColorRepresentationValue);
            Assert.AreEqual(selectedFormatName, preview[viewModel.ColorFormatsPreviewIndex].Key);
        }

        [TestMethod]
        public void ColorFormatsPreviewRestoresSelectionAfterSynchronousCollectionFeedback()
        {
            using var viewModel = CreateIsolatedViewModel();
            var preview = viewModel.ColorFormatsPreview;
            var selected = viewModel.SelectedColorRepresentationValue;
            var feedbackCount = 0;
            preview.CollectionChanged += (_, _) =>
            {
                // Model the ComboBox clearing its selection while ItemsSource changes.
                feedbackCount++;
                viewModel.ColorFormatsPreviewIndex = -1;
                viewModel.SelectedColorRepresentationValue = null;
            };

            viewModel.ColorFormats.Move(1, 0);

            Assert.IsTrue(feedbackCount > 0);
            Assert.AreSame(preview, viewModel.ColorFormatsPreview);
            Assert.AreEqual(selected, viewModel.SelectedColorRepresentationValue);
            Assert.AreEqual(selected, preview[viewModel.ColorFormatsPreviewIndex].Key);
        }

        [TestMethod]
        public void ColorFormatsPreviewTracksRenamedSelectedFormat()
        {
            using var viewModel = CreateIsolatedViewModel();
            var preview = viewModel.ColorFormatsPreview;
            var selected = viewModel.ColorFormats[viewModel.ColorFormatsPreviewIndex];
            var oldName = selected.Name;
            selected.Name = "Renamed format";

            viewModel.UpdateColorFormat(oldName, selected);

            Assert.AreSame(preview, viewModel.ColorFormatsPreview);
            Assert.AreEqual(selected.Name, viewModel.SelectedColorRepresentationValue);
            Assert.AreEqual(selected.Name, preview[viewModel.ColorFormatsPreviewIndex].Key);
        }

        [TestMethod]
        public void ActivationShortcut_ResetRestoresDefaultAndNotifies()
        {
            var settings = new ColorPickerSettings();
            var ipcMessages = new List<string>();
            using var viewModel = CreateIsolatedViewModel(settings, msg =>
            {
                ipcMessages.Add(msg);
                return 0;
            });

            viewModel.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B); // Ctrl+Alt+K
            ipcMessages.Clear();

            var changedProperties = new List<string>();
            viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            viewModel.ActivationShortcut = null;

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.IsNotNull(viewModel.ActivationShortcut);
            Assert.AreEqual(expected.Win, viewModel.ActivationShortcut.Win);
            Assert.AreEqual(expected.Ctrl, viewModel.ActivationShortcut.Ctrl);
            Assert.AreEqual(expected.Alt, viewModel.ActivationShortcut.Alt);
            Assert.AreEqual(expected.Shift, viewModel.ActivationShortcut.Shift);
            Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
            CollectionAssert.Contains(changedProperties, nameof(ColorPickerViewModel.ActivationShortcut));
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[ColorPickerSettings.ModuleName]);
            Assert.AreEqual(1, ipcMessages.Count);

            // Resetting when already at the default must still notify so ShortcutControl receives the value back.
            changedProperties.Clear();
            viewModel.ActivationShortcut = null;

            CollectionAssert.Contains(changedProperties, nameof(ColorPickerViewModel.ActivationShortcut));
            Assert.AreEqual(expected.Code, viewModel.ActivationShortcut.Code);
        }

        [TestMethod]
        public void ActivationShortcut_ClearAssignsEmptyHotkey()
        {
            var settings = new ColorPickerSettings();
            var ipcMessages = new List<string>();
            using var viewModel = CreateIsolatedViewModel(settings, msg =>
            {
                ipcMessages.Add(msg);
                return 0;
            });

            var changedProperties = new List<string>();
            viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            viewModel.ActivationShortcut = new HotkeySettings();

            Assert.IsNotNull(viewModel.ActivationShortcut);
            Assert.IsTrue(viewModel.ActivationShortcut.IsEmpty());
            Assert.AreEqual(0, viewModel.ActivationShortcut.Code);
            CollectionAssert.Contains(changedProperties, nameof(ColorPickerViewModel.ActivationShortcut));
            Assert.AreEqual(1, ipcMessages.Count);
        }

        [TestMethod]
        public void InitializeWithSingleColorFormatDisablesDeleteAndReorder()
        {
            var settings = new ColorPickerSettings();
            settings.Properties.VisibleColorFormats.Clear();
            settings.Properties.VisibleColorFormats.Add("HEX", new KeyValuePair<bool, string>(true, "%Rex%Grx%Blx"));

            using var viewModel = CreateIsolatedViewModel(settings);

            Assert.HasCount(1, viewModel.ColorFormats);
            var onlyFormat = viewModel.ColorFormats[0];
            Assert.IsFalse(onlyFormat.CanBeDeleted);
            Assert.IsFalse(onlyFormat.CanMoveUp);
            Assert.IsFalse(onlyFormat.CanMoveDown);
            Assert.AreEqual(-1, viewModel.DeleteModel(onlyFormat));
            Assert.HasCount(1, viewModel.ColorFormats);
        }

        [TestMethod]
        public void DeleteModelUpdatesActionStatesAndBlocksDeletingLastFormat()
        {
            var settings = new ColorPickerSettings();
            settings.Properties.VisibleColorFormats.Clear();
            settings.Properties.VisibleColorFormats.Add("HEX", new KeyValuePair<bool, string>(true, "%Rex%Grx%Blx"));
            settings.Properties.VisibleColorFormats.Add("RGB", new KeyValuePair<bool, string>(true, "rgb(%Re, %Gr, %Bl)"));

            using var viewModel = CreateIsolatedViewModel(settings);

            Assert.HasCount(2, viewModel.ColorFormats);
            Assert.IsTrue(viewModel.ColorFormats[0].CanBeDeleted);
            Assert.IsFalse(viewModel.ColorFormats[0].CanMoveUp);
            Assert.IsTrue(viewModel.ColorFormats[0].CanMoveDown);
            Assert.IsTrue(viewModel.ColorFormats[1].CanBeDeleted);
            Assert.IsTrue(viewModel.ColorFormats[1].CanMoveUp);
            Assert.IsFalse(viewModel.ColorFormats[1].CanMoveDown);

            var deletedIndex = viewModel.DeleteModel(viewModel.ColorFormats[0]);

            Assert.AreEqual(0, deletedIndex);
            Assert.HasCount(1, viewModel.ColorFormats);
            var remainingFormat = viewModel.ColorFormats[0];
            Assert.AreEqual("RGB", remainingFormat.Name);
            Assert.IsFalse(remainingFormat.CanBeDeleted);
            Assert.IsFalse(remainingFormat.CanMoveUp);
            Assert.IsFalse(remainingFormat.CanMoveDown);

            var blockedDeleteIndex = viewModel.DeleteModel(remainingFormat);

            Assert.AreEqual(-1, blockedDeleteIndex);
            Assert.HasCount(1, viewModel.ColorFormats);
            Assert.AreSame(remainingFormat, viewModel.ColorFormats[0]);
            Assert.HasCount(1, settings.Properties.VisibleColorFormats);
        }

        [TestMethod]
        public void InitializeWithEmptyColorFormatsDoesNotThrow()
        {
            var settings = new ColorPickerSettings();
            settings.Properties.VisibleColorFormats.Clear();

            using var viewModel = CreateIsolatedViewModel(settings);

            Assert.IsEmpty(viewModel.ColorFormats);
            Assert.IsEmpty(viewModel.ColorFormatsPreview);
            Assert.AreEqual(-1, viewModel.ColorFormatsPreviewIndex);
            Assert.AreEqual(-1, viewModel.DeleteModel(null));

            viewModel.AddNewColorFormat("HEX", "%Rex%Grx%Blx", true);

            Assert.HasCount(1, viewModel.ColorFormats);
            Assert.IsFalse(viewModel.ColorFormats[0].CanBeDeleted);
            Assert.IsFalse(viewModel.ColorFormats[0].CanMoveUp);
            Assert.IsFalse(viewModel.ColorFormats[0].CanMoveDown);
            Assert.AreEqual(0, viewModel.ColorFormatsPreviewIndex);
        }

        [TestMethod]
        public void InitializeWithNullColorFormatsNormalizesAndPersistsAddedFormat()
        {
            const string json = """
                {
                  "properties": {
                    "visiblecolorformats": null
                  }
                }
                """;

            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.ColorPickerSettings);

            Assert.IsNotNull(settings);
            Assert.IsNotNull(settings.Properties.VisibleColorFormats);
            Assert.IsEmpty(settings.Properties.VisibleColorFormats);

            using var viewModel = CreateIsolatedViewModel(settings);

            Assert.IsEmpty(viewModel.ColorFormats);
            Assert.IsEmpty(viewModel.ColorFormatsPreview);
            Assert.AreEqual(-1, viewModel.ColorFormatsPreviewIndex);

            viewModel.AddNewColorFormat("HEX", "%Rex%Grx%Blx", true);

            Assert.HasCount(1, viewModel.ColorFormats);
            Assert.HasCount(1, settings.Properties.VisibleColorFormats);
            Assert.IsTrue(settings.Properties.VisibleColorFormats.TryGetValue("HEX", out var hexFormat));
            Assert.IsTrue(hexFormat.Key);
            Assert.AreEqual("%Rex%Grx%Blx", hexFormat.Value);

            var serialized = JsonSerializer.Serialize(settings, SettingsSerializationContext.Default.ColorPickerSettings);
            var roundTripped = JsonSerializer.Deserialize(serialized, SettingsSerializationContext.Default.ColorPickerSettings);

            Assert.IsNotNull(roundTripped);
            Assert.HasCount(1, roundTripped.Properties.VisibleColorFormats);
            Assert.IsTrue(roundTripped.Properties.VisibleColorFormats.TryGetValue("HEX", out var roundTrippedHex));
            Assert.IsTrue(roundTrippedHex.Key);
            Assert.AreEqual("%Rex%Grx%Blx", roundTrippedHex.Value);
        }

        private static ColorPickerViewModel CreateIsolatedViewModel(
            ColorPickerSettings colorPickerSettings = null,
            Func<string, int> ipcCallback = null)
        {
            var settingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<ColorPickerSettings>();
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var colorPickerSettingsRepository = new Mock<ISettingsRepository<ColorPickerSettings>>();
            colorPickerSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(colorPickerSettings ?? new ColorPickerSettings());

            return new ColorPickerViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                colorPickerSettingsRepository.Object,
                ipcCallback ?? (_ => 0));
        }

        private static int ColorPickerIsEnabledByDefaultIPC(string msg)
        {
            OutGoingGeneralSettings snd = JsonSerializer.Deserialize<OutGoingGeneralSettings>(msg);
            Assert.IsTrue(snd.GeneralSettings.Enabled.ColorPicker);
            return 0;
        }
    }
}
