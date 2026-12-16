// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.HotkeyConflicts;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class ShortcutConflictViewModelTests
    {
        [TestMethod]
        public void Constructor_WhenDispatcherQueueIsNull_ThrowsArgumentNullException()
        {
            var settingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<GeneralSettings>();
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(x => x.SettingsConfig).Returns(new GeneralSettings());

            // Precondition: GlobalHotkeyConflictManager.Instance is null in unit tests, so
            // PageViewModelBase's constructor does not leave a lingering event subscription
            // when the derived constructor throws.
            var ex = Assert.ThrowsException<ArgumentNullException>(() =>
            {
                using var viewModel = new ShortcutConflictViewModel(
                    settingsUtils.Object,
                    generalSettingsRepository.Object,
                    _ => 0,
                    null);
            });

            Assert.AreEqual("dispatcherQueue", ex.ParamName);
        }

        [TestMethod]
        public void ApplyHotkeyUpdate_ResetRestoresColorPickerDefaultAndUpdatesModuleDataWithoutReentry()
        {
            var settings = new ColorPickerSettings();
            settings.Properties.ActivationShortcut = new HotkeySettings(false, true, true, false, 0x4B);
            var accessor = settings.GetAllHotkeyAccessors()[0];

            var moduleData = new ModuleHotkeyData
            {
                ModuleName = ColorPickerSettings.ModuleName,
                HotkeyID = 0,
                HotkeySettings = settings.Properties.ActivationShortcut,
            };

            int vmHandlerCalls = 0;
            PropertyChangedEventHandler vmHandler = (_, _) => vmHandlerCalls++;
            moduleData.PropertyChanged += vmHandler;

            var observedValues = new List<HotkeySettings>();
            moduleData.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ModuleHotkeyData.HotkeySettings))
                {
                    observedValues.Add(moduleData.HotkeySettings);
                }
            };

            // Simulate ShortcutControl setting HotkeySettings to null on Reset.
            moduleData.HotkeySettings = null;
            vmHandlerCalls = 0;
            observedValues.Clear();

            var resolved = ShortcutConflictViewModel.ApplyHotkeyUpdate(moduleData, accessor, vmHandler);

            var expected = settings.Properties.DefaultActivationShortcut;
            Assert.IsNotNull(resolved);
            Assert.AreEqual(expected.Win, resolved.Win);
            Assert.AreEqual(expected.Ctrl, resolved.Ctrl);
            Assert.AreEqual(expected.Alt, resolved.Alt);
            Assert.AreEqual(expected.Shift, resolved.Shift);
            Assert.AreEqual(expected.Code, resolved.Code);
            Assert.AreSame(resolved, moduleData.HotkeySettings);
            Assert.AreEqual(0, vmHandlerCalls);
            Assert.AreEqual(1, observedValues.Count);
            Assert.AreSame(resolved, observedValues[0]);

            // Resetting again when already at the default must still notify vmHandler (proving
            // the finally block re-subscribed it) and write the restored default back without reentry.
            moduleData.HotkeySettings = null;
            Assert.AreEqual(1, vmHandlerCalls);

            vmHandlerCalls = 0;
            observedValues.Clear();
            var resetAgain = ShortcutConflictViewModel.ApplyHotkeyUpdate(moduleData, accessor, vmHandler);

            Assert.IsNotNull(resetAgain);
            Assert.AreEqual(expected.Win, resetAgain.Win);
            Assert.AreEqual(expected.Ctrl, resetAgain.Ctrl);
            Assert.AreEqual(expected.Alt, resetAgain.Alt);
            Assert.AreEqual(expected.Shift, resetAgain.Shift);
            Assert.AreEqual(expected.Code, resetAgain.Code);
            Assert.AreSame(resetAgain, moduleData.HotkeySettings);
            Assert.AreEqual(0, vmHandlerCalls);
            Assert.AreEqual(1, observedValues.Count);
            Assert.AreSame(resetAgain, observedValues[0]);

            // A subsequent edit must still invoke vmHandler, confirming re-subscription persisted.
            moduleData.HotkeySettings = new HotkeySettings(false, true, true, false, 0x4C);
            Assert.AreEqual(1, vmHandlerCalls);
        }

        [TestMethod]
        public void ApplyHotkeyUpdate_ResetRestoresNonNullEmptyDefaultForQuickAccess()
        {
            var settings = new GeneralSettings
            {
                QuickAccessShortcut = new HotkeySettings(false, true, true, false, 0x51),
            };
            var accessor = settings.GetAllHotkeyAccessors()[0];

            var moduleData = new ModuleHotkeyData
            {
                ModuleName = "GeneralSettings",
                HotkeyID = 0,
                HotkeySettings = null,
            };

            var resolved = ShortcutConflictViewModel.ApplyHotkeyUpdate(moduleData, accessor, null);

            Assert.IsNotNull(resolved);
            Assert.IsTrue(resolved.IsEmpty());
            Assert.AreEqual(0, resolved.Code);
            Assert.IsNotNull(settings.QuickAccessShortcut);
            Assert.IsTrue(settings.QuickAccessShortcut.IsEmpty());
            Assert.AreSame(resolved, moduleData.HotkeySettings);
        }

        [TestMethod]
        public void ApplyHotkeyUpdate_ClearAssignsEmptyHotkeyWithoutRestoringDefault()
        {
            var settings = new ColorPickerSettings();
            var accessor = settings.GetAllHotkeyAccessors()[0];

            var moduleData = new ModuleHotkeyData
            {
                ModuleName = ColorPickerSettings.ModuleName,
                HotkeyID = 0,
                HotkeySettings = new HotkeySettings(),
            };

            var resolved = ShortcutConflictViewModel.ApplyHotkeyUpdate(moduleData, accessor, null);

            Assert.IsNotNull(resolved);
            Assert.IsTrue(resolved.IsEmpty());
            Assert.AreEqual(0, resolved.Code);
            Assert.IsTrue(settings.Properties.ActivationShortcut.IsEmpty());
            Assert.AreSame(resolved, moduleData.HotkeySettings);
        }
    }
}
