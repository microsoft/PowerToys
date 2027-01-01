// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class Awake
    {
        [TestMethod]
        public void AnIntervalBeginsWhenItIsChosenOrChanged()
        {
            var settings = new AwakeSettings();
            var viewModel = new AwakeViewModel { ModuleSettings = settings };

            viewModel.Mode = AwakeMode.TIMED;
            Assert.IsNotNull(settings.Properties.IntervalStartDateTime);

            settings.Properties.IntervalStartDateTime = null;
            viewModel.KeepDisplayOn = true;
            Assert.IsNull(settings.Properties.IntervalStartDateTime);

            viewModel.IntervalHours = 2;
            Assert.IsNotNull(settings.Properties.IntervalStartDateTime);

            settings.Properties.IntervalStartDateTime = null;
            viewModel.IntervalMinutes = 30;
            Assert.IsNotNull(settings.Properties.IntervalStartDateTime);

            viewModel.Mode = AwakeMode.INDEFINITE;
            Assert.IsNull(settings.Properties.IntervalStartDateTime);
        }
    }
}
