// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class Awake
    {
        [TestMethod]
        public void NewSettingsRefreshTheEndDateAndTime()
        {
            var viewModel = new AwakeViewModel { ModuleSettings = new AwakeSettings() };
            var refreshed = new List<string>();
            viewModel.PropertyChanged += (sender, e) => refreshed.Add(e.PropertyName);

            var settings = new AwakeSettings();
            settings.Properties.ExpirationDateTime = new DateTimeOffset(2027, 1, 31, 18, 0, 0, TimeSpan.Zero);
            viewModel.ModuleSettings = settings;

            Assert.AreEqual(new TimeSpan(18, 0, 0), viewModel.ExpirationTime);
            CollectionAssert.IsSubsetOf(new[] { nameof(viewModel.ExpirationDateTime), nameof(viewModel.ExpirationTime) }, refreshed);
        }

        [TestMethod]
        public void TheTimePickerKeepsTheSecondsOfAnEnd()
        {
            var settings = new AwakeSettings();
            settings.Properties.ExpirationDateTime = new DateTimeOffset(2027, 1, 31, 18, 0, 45, TimeSpan.Zero);
            var viewModel = new AwakeViewModel { ModuleSettings = settings };

            // It shows no seconds, and writes back what it shows.
            viewModel.ExpirationTime = new TimeSpan(18, 0, 0);
            Assert.AreEqual(45, settings.Properties.ExpirationDateTime.Second);

            viewModel.ExpirationTime = new TimeSpan(18, 1, 0);
            Assert.AreEqual(new TimeSpan(18, 1, 0), settings.Properties.ExpirationDateTime.TimeOfDay);
        }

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
