// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.PowerToys.Settings.UI.Library;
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
    }
}
