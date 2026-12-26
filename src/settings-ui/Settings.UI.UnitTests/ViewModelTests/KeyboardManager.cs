// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Threading;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class KeyboardManager
    {
        public const string Module = KeyboardManagerSettings.ModuleName;

        [TestInitialize]
        public void Setup()
        {
        }

        [TestCleanup]
        public void CleanUp()
        {
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnEmptyListWhenBothArgumentsAreEmptyLists()
        {
            // arrange
            var firstList = new List<KeysDataModel>();
            var secondList = new List<AppSpecificKeysDataModel>();

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(firstList, secondList);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();

            Assert.AreEqual(expectedResult.Count, result.Count);
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnEmptyListWhenBothArgumentsAreNull()
        {
            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(null, null);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();

            Assert.AreEqual(expectedResult.Count, result.Count);
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnListWithOneAppSpecificEntryWhenFirstArgumentIsNullAndSecondArgumentHasOneEntry()
        {
            // arrange
            var secondList = new List<AppSpecificKeysDataModel>();
            var entry = new AppSpecificKeysDataModel();
            entry.OriginalKeys = "17;65";
            entry.NewRemapKeys = "17;86";
            entry.TargetApp = "msedge";
            secondList.Add(entry);

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(null, secondList);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();
            var expectedEntry = new AppSpecificKeysDataModel();
            expectedEntry.OriginalKeys = entry.OriginalKeys;
            expectedEntry.NewRemapKeys = entry.NewRemapKeys;
            expectedEntry.TargetApp = entry.TargetApp;
            expectedResult.Add(expectedEntry);

            Assert.AreEqual(expectedResult.Count, result.Count);
            Assert.IsTrue(expectedResult[0].Compare(result[0]));
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnListWithOneAllAppsEntryWhenFirstArgumentHasOneEntryAndSecondArgumentIsNull()
        {
            // arrange
            var firstList = new List<KeysDataModel>();
            var entry = new KeysDataModel();
            entry.OriginalKeys = "17;65";
            entry.NewRemapKeys = "17;86";
            firstList.Add(entry);

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(firstList, null);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();
            var expectedEntry = new AppSpecificKeysDataModel();
            expectedEntry.OriginalKeys = entry.OriginalKeys;
            expectedEntry.NewRemapKeys = entry.NewRemapKeys;
            expectedEntry.TargetApp = "All apps";
            expectedResult.Add(expectedEntry);

            Assert.AreEqual(expectedResult.Count, result.Count);
            Assert.IsTrue(expectedResult[0].Compare(result[0]));
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnListWithOneAllAppsEntryWhenFirstArgumentHasOneEntryAndSecondArgumentIsEmpty()
        {
            // arrange
            var firstList = new List<KeysDataModel>();
            var entry = new KeysDataModel();
            entry.OriginalKeys = "17;65";
            entry.NewRemapKeys = "17;86";
            firstList.Add(entry);
            var secondList = new List<AppSpecificKeysDataModel>();

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(firstList, secondList);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();
            var expectedEntry = new AppSpecificKeysDataModel();
            expectedEntry.OriginalKeys = entry.OriginalKeys;
            expectedEntry.NewRemapKeys = entry.NewRemapKeys;
            expectedEntry.TargetApp = "All apps";
            expectedResult.Add(expectedEntry);
            var x = expectedResult[0].Equals(result[0]);
            Assert.AreEqual(expectedResult.Count, result.Count);
            Assert.IsTrue(expectedResult[0].Compare(result[0]));
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnListWithOneAppSpecificEntryWhenFirstArgumentIsEmptyAndSecondArgumentHasOneEntry()
        {
            // arrange
            var firstList = new List<KeysDataModel>();
            var secondList = new List<AppSpecificKeysDataModel>();
            var entry = new AppSpecificKeysDataModel();
            entry.OriginalKeys = "17;65";
            entry.NewRemapKeys = "17;86";
            entry.TargetApp = "msedge";
            secondList.Add(entry);

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(firstList, secondList);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();
            var expectedEntry = new AppSpecificKeysDataModel();
            expectedEntry.OriginalKeys = entry.OriginalKeys;
            expectedEntry.NewRemapKeys = entry.NewRemapKeys;
            expectedEntry.TargetApp = entry.TargetApp;
            expectedResult.Add(expectedEntry);

            Assert.AreEqual(expectedResult.Count, result.Count);
            Assert.IsTrue(expectedResult[0].Compare(result[0]));
        }

        [TestMethod]
        public void CombineShortcutListsShouldReturnListWithOneAllAppsEntryAndOneAppSpecificEntryWhenFirstArgumentHasOneEntryAndSecondArgumentHasOneEntry()
        {
            // arrange
            var firstList = new List<KeysDataModel>();
            var firstListEntry = new KeysDataModel();
            firstListEntry.OriginalKeys = "17;65";
            firstListEntry.NewRemapKeys = "17;86";
            firstList.Add(firstListEntry);
            var secondList = new List<AppSpecificKeysDataModel>();
            var secondListEntry = new AppSpecificKeysDataModel();
            secondListEntry.OriginalKeys = "17;66";
            secondListEntry.NewRemapKeys = "17;87";
            secondListEntry.TargetApp = "msedge";
            secondList.Add(secondListEntry);

            // act
            var result = KeyboardManagerViewModel.CombineShortcutLists(firstList, secondList);

            // Assert
            var expectedResult = new List<AppSpecificKeysDataModel>();
            var expectedFirstEntry = new AppSpecificKeysDataModel();
            expectedFirstEntry.OriginalKeys = firstListEntry.OriginalKeys;
            expectedFirstEntry.NewRemapKeys = firstListEntry.NewRemapKeys;
            expectedFirstEntry.TargetApp = "All apps";
            expectedResult.Add(expectedFirstEntry);
            var expectedSecondEntry = new AppSpecificKeysDataModel();
            expectedSecondEntry.OriginalKeys = secondListEntry.OriginalKeys;
            expectedSecondEntry.NewRemapKeys = secondListEntry.NewRemapKeys;
            expectedSecondEntry.TargetApp = secondListEntry.TargetApp;
            expectedResult.Add(expectedSecondEntry);

            Assert.AreEqual(expectedResult.Count, result.Count);
            Assert.IsTrue(expectedResult[0].Compare(result[0]));
            Assert.IsTrue(expectedResult[1].Compare(result[1]));
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldSignalExistingEventAndReturnTrue()
        {
            string eventName = $@"Local\PowerToys_KbmViewModel_Test_{Guid.NewGuid():N}";
            using var waitHandle = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);

            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(eventName);

            Assert.IsTrue(signaled);
            Assert.IsTrue(waitHandle.WaitOne(0));
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenEventDoesNotExist()
        {
            string eventName = $@"Local\PowerToys_KbmViewModel_Test_{Guid.NewGuid():N}";

            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(eventName);

            Assert.IsFalse(signaled);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenEventNameIsNullOrEmpty(string eventName)
        {
            Assert.IsFalse(KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(eventName));
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenNameIsOccupiedByDifferentKernelObject()
        {
            string objectName = $@"Local\PowerToys_KbmViewModel_Test_{Guid.NewGuid():N}";
            using var mutex = new Mutex(false, objectName);

            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(objectName);

            Assert.IsFalse(signaled);
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenOpeningEventThrowsUnauthorizedAccessException()
        {
            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(
                @"Local\PowerToys_KbmViewModel_Test_Unauthorized",
                static _ => throw new UnauthorizedAccessException());

            Assert.IsFalse(signaled);
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenOpeningEventThrowsWaitHandleCannotBeOpenedException()
        {
            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(
                @"Local\PowerToys_KbmViewModel_Test_CannotBeOpened",
                static _ => throw new WaitHandleCannotBeOpenedException());

            Assert.IsFalse(signaled);
        }

        [TestMethod]
        public void TrySignalOpenNewEditorEvent_ShouldReturnFalseWhenOpeningEventThrowsIOException()
        {
            bool signaled = KeyboardManagerViewModel.TrySignalOpenNewEditorEvent(
                @"Local\PowerToys_KbmViewModel_Test_IOException",
                static _ => throw new IOException());

            Assert.IsFalse(signaled);
        }

        [TestMethod]
        public void EditorShortcut_ResetRestoresDefaultAndNotifies()
        {
            var settingsUtils = new SettingsUtils(new MockFileSystem());
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var ipcMessages = new List<string>();

            using var viewModel = new KeyboardManagerViewModel(
                settingsUtils,
                generalSettingsRepository.Object,
                msg =>
                {
                    ipcMessages.Add(msg);
                    return 0;
                },
                _ => 0);

            viewModel.EditorShortcut = new HotkeySettings(false, true, true, false, 0x4B); // Ctrl+Alt+K
            ipcMessages.Clear();

            var changedProperties = new List<string>();
            viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            viewModel.EditorShortcut = null;

            var expected = viewModel.Settings.Properties.DefaultEditorShortcut;
            Assert.IsNotNull(viewModel.EditorShortcut);
            Assert.AreEqual(expected.Win, viewModel.EditorShortcut.Win);
            Assert.AreEqual(expected.Ctrl, viewModel.EditorShortcut.Ctrl);
            Assert.AreEqual(expected.Alt, viewModel.EditorShortcut.Alt);
            Assert.AreEqual(expected.Shift, viewModel.EditorShortcut.Shift);
            Assert.AreEqual(expected.Code, viewModel.EditorShortcut.Code);
            CollectionAssert.Contains(changedProperties, nameof(KeyboardManagerViewModel.EditorShortcut));
            CollectionAssert.AllItemsAreNotNull(viewModel.GetAllHotkeySettings()[KeyboardManagerSettings.ModuleName]);
            Assert.IsTrue(ipcMessages.Count > 0);

            // Resetting when already at the default must still notify so ShortcutControl receives the value back.
            changedProperties.Clear();
            viewModel.EditorShortcut = null;

            CollectionAssert.Contains(changedProperties, nameof(KeyboardManagerViewModel.EditorShortcut));
            Assert.AreEqual(expected.Code, viewModel.EditorShortcut.Code);
        }

        [TestMethod]
        public void EditorShortcut_ClearAssignsEmptyHotkey()
        {
            var settingsUtils = new SettingsUtils(new MockFileSystem());
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(repository => repository.SettingsConfig).Returns(new GeneralSettings());
            var ipcMessages = new List<string>();

            using var viewModel = new KeyboardManagerViewModel(
                settingsUtils,
                generalSettingsRepository.Object,
                msg =>
                {
                    ipcMessages.Add(msg);
                    return 0;
                },
                _ => 0);

            var changedProperties = new List<string>();
            viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            viewModel.EditorShortcut = new HotkeySettings();

            Assert.IsNotNull(viewModel.EditorShortcut);
            Assert.IsTrue(viewModel.EditorShortcut.IsEmpty());
            Assert.AreEqual(0, viewModel.EditorShortcut.Code);
            CollectionAssert.Contains(changedProperties, nameof(KeyboardManagerViewModel.EditorShortcut));
            Assert.IsTrue(ipcMessages.Count > 0);
        }
    }
}
