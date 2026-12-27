// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.UnitTests.Mocks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace ViewModelTests
{
    [TestClass]
    public class NewPlusViewModelTests
    {
        [TestMethod]
        public async Task NotifyBuiltInNewRegistryUpdateErrorAsync_WhenCallbackIsNull_CompletesWithoutThrowing()
        {
            var viewModel = CreateViewModel();

            await viewModel.NotifyBuiltInNewRegistryUpdateErrorAsync();
        }

        [TestMethod]
        public async Task NotifyBuiltInNewRegistryUpdateErrorAsync_InvokesConfiguredCallback()
        {
            var invoked = false;
            var viewModel = CreateViewModel(() =>
            {
                invoked = true;
                return Task.CompletedTask;
            });

            await viewModel.NotifyBuiltInNewRegistryUpdateErrorAsync();

            Assert.IsTrue(invoked);
        }

        [TestMethod]
        public async Task NotifyBuiltInNewRegistryUpdateErrorAsync_WhenCallbackThrows_SwallowsException()
        {
            var invoked = false;
            var viewModel = CreateViewModel(() =>
            {
                invoked = true;
                return Task.FromException(new InvalidOperationException("Dialog already open."));
            });

            await viewModel.NotifyBuiltInNewRegistryUpdateErrorAsync();

            Assert.IsTrue(invoked);
        }

        private static NewPlusViewModel CreateViewModel(Func<Task> showBuiltInNewRegistryUpdateErrorAsync = null)
        {
            var settingsUtils = ISettingsUtilsMocks.GetStubSettingsUtils<NewPlusSettings>();
            var generalSettingsRepository = new Mock<ISettingsRepository<GeneralSettings>>();
            generalSettingsRepository.SetupGet(x => x.SettingsConfig).Returns(new GeneralSettings());

            return new NewPlusViewModel(
                settingsUtils.Object,
                generalSettingsRepository.Object,
                _ => 0,
                showBuiltInNewRegistryUpdateErrorAsync);
        }
    }
}
