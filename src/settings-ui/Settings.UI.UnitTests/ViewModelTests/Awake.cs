// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.SerializationContext;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class Awake
    {
        private static readonly string[] DefaultTrayTimes = ["30 minutes", "1 hour", "2 hours"];

        [TestMethod]
        public void NewSettingsRefreshTheEndDateAndTime()
        {
            var viewModel = CreateViewModel(new AwakeSettings());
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
            var viewModel = CreateViewModel(settings);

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
            var viewModel = CreateViewModel(settings);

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

        [TestMethod]
        public void AnIntervalIsNeverEmpty()
        {
            var settings = new AwakeSettings();
            var viewModel = CreateViewModel(settings);

            viewModel.Mode = AwakeMode.TIMED;
            Assert.AreEqual(1u, viewModel.IntervalMinutes);

            viewModel.IntervalHours = 1;
            viewModel.IntervalMinutes = 0;
            Assert.AreEqual(0u, viewModel.IntervalMinutes);

            viewModel.IntervalHours = 0;
            Assert.AreEqual(1u, viewModel.IntervalMinutes);
        }

        [TestMethod]
        public void AnEndIsNeverInThePast()
        {
            var viewModel = CreateViewModel(new AwakeSettings());
            DateTime tomorrow = DateTime.Today.AddDays(1);

            viewModel.ExpirationDateTime = DateTime.Today;
            Assert.IsTrue(viewModel.ExpirationDateTime > DateTimeOffset.Now);

            viewModel.ExpirationDateTime = tomorrow.AddTicks(-1);
            viewModel.ExpirationTime = TimeSpan.Zero;
            Assert.AreEqual(tomorrow, viewModel.ExpirationDateTime.DateTime);
        }

        [TestMethod]
        public void TheScheduleIsSaved()
        {
            var settings = new AwakeSettings();
            var viewModel = CreateViewModel(settings);
            string[] weekend = ["Saturday", "Sunday"];
            CollectionAssert.AreEquivalent(weekend, viewModel.ScheduleDays.Where(day => !day.IsOn).Select(day => day.Name).ToArray());

            viewModel.UseSchedule = true;
            viewModel.ScheduleStart = new TimeSpan(22, 30, 0);
            viewModel.ScheduleEnd = new TimeSpan(6, 0, 0);
            foreach (AwakeScheduleDay day in viewModel.ScheduleDays)
            {
                day.IsOn = day.Name == "Sunday";
            }

            AwakeProperties saved = ((AwakeSettings)settings.Clone()).Properties;
            Assert.AreEqual((true, 1350u, 360u, AwakeDays.SUNDAY), (saved.UseSchedule, saved.ScheduleStart, saved.ScheduleEnd, saved.ScheduleDays));
        }

        [TestMethod]
        public void TheDaysAreInTheOrderOfTheRegion_AndInTheLanguageOfThePage()
        {
            CultureInfo region = CultureInfo.CurrentCulture;

            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

                AwakeScheduleDay first = CreateViewModel(new AwakeSettings()).ScheduleDays[0];
                Assert.AreEqual(("Monday", "Mon"), (first.Name, first.ShortName));
            }
            finally
            {
                CultureInfo.CurrentCulture = region;
            }
        }

        [TestMethod]
        public void NewSettingsRefreshTheDays()
        {
            var viewModel = CreateViewModel(new AwakeSettings());
            var refreshed = new List<string>();
            foreach (AwakeScheduleDay day in viewModel.ScheduleDays)
            {
                day.PropertyChanged += (sender, e) => refreshed.Add(day.Name);
            }

            viewModel.ModuleSettings = new AwakeSettings { Properties = { ScheduleDays = AwakeDays.SATURDAY } };

            Assert.HasCount(7, refreshed);
            Assert.AreEqual("Saturday", viewModel.ScheduleDays.Single(day => day.IsOn).Name);
        }

        [TestMethod]
        [DataRow("Blender")]
        [DataRow("blender.EXE")]
        [DataRow(" \"C:\\Program Files\\Blender\\blender.exe\" ")]
        public void AnAppIsKnownByItsFile(string name)
        {
            var settings = new AwakeSettings { Properties = { Apps = ["robocopy.exe"] } };
            var viewModel = CreateViewModel(settings);

            viewModel.AddApp(name);
            viewModel.AddApp("blender");
            viewModel.AddApp(" ");
            Assert.HasCount(2, viewModel.Apps);
            Assert.AreEqual("blender.exe", settings.Properties.Apps[0], ignoreCase: true);

            viewModel.RemoveApp("robocopy.exe");
            Assert.HasCount(1, ((AwakeSettings)settings.Clone()).Properties.Apps);
        }

        [TestMethod]
        [DataRow(true, true)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        public void APolicyCanForbidToKeepTheScreenOn(bool isIndefiniteModeAllowed, bool isKeepScreenOnAllowed)
        {
            var settings = new AwakeSettings { Properties = { Mode = AwakeMode.TIMED, KeepDisplayOn = true } };
            var viewModel = new AwakeViewModel(name => name, CultureInfo.InvariantCulture) { IsEnabled = true, IsIndefiniteModeAllowed = isIndefiniteModeAllowed, IsKeepScreenOnAllowed = isKeepScreenOnAllowed, ModuleSettings = settings };

            Assert.AreEqual(isKeepScreenOnAllowed, viewModel.KeepDisplayOn);
            Assert.AreEqual(isKeepScreenOnAllowed, viewModel.IsScreenConfigurationPossibleEnabled);
            Assert.AreEqual(!isIndefiniteModeAllowed || !isKeepScreenOnAllowed, viewModel.AreSomeSettingsManaged);
            Assert.IsTrue(settings.Properties.KeepDisplayOn);
        }

        [TestMethod]
        public void TheShortcutCanBeChangedAndTakenAway()
        {
            var settings = new AwakeSettings();
            var viewModel = CreateViewModel(settings);
            Assert.AreEqual("Win + Ctrl + Shift + A", viewModel.ActivationShortcut.ToString());

            viewModel.ActivationShortcut = new HotkeySettings(true, true, false, true, 0x4B);
            Assert.AreEqual(0x4B, settings.Properties.ActivationShortcut.Code);
            Assert.AreSame(settings.Properties.ActivationShortcut, viewModel.GetAllHotkeySettings()[AwakeSettings.ModuleName].Single());
            Assert.AreEqual(0x4B, ((AwakeSettings)settings.Clone()).Properties.ActivationShortcut.Code);

            viewModel.ActivationShortcut = new HotkeySettings();
            Assert.IsTrue(settings.Properties.ActivationShortcut.IsEmpty());

            // The Reset button passes nothing.
            viewModel.ActivationShortcut = null;
            Assert.AreEqual(0x41, settings.Properties.ActivationShortcut.Code);
        }

        [TestMethod]
        public void NewSettingsKeepTheConflictOfTheShortcut()
        {
            using var viewModel = new ViewModelWithConflict { ModuleSettings = new AwakeSettings() };
            Assert.IsTrue(viewModel.ActivationShortcut.HasConflict);

            viewModel.ModuleSettings = new AwakeSettings();
            Assert.IsTrue(viewModel.ActivationShortcut.HasConflict);
        }

        [TestMethod]
        public void TheConflictWindowCanChangeTheShortcut()
        {
            // It would send settings without a name for types that are missing here, and those end the runner.
            Assert.IsNotNull(SourceGenerationContextContext.Default.GetTypeInfo(typeof(AwakeSettings)));
        }

        [TestMethod]
        public void TheWarningAboutTheLidGoesWhenThePCMaySleepOnBatteryPower()
        {
            var viewModel = CreateViewModel(new AwakeSettings());
            viewModel.KeepAwakeWithLidClosed = true;
            int changes = 0;
            viewModel.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(viewModel.CanOverheat) ? 1 : 0;
            Assert.IsFalse(viewModel.CanOverheat);

            viewModel.IsEnabled = true;
            Assert.IsTrue(viewModel.CanOverheat);

            viewModel.LetSleepOnBattery();
            Assert.IsTrue(viewModel.AllowSleepOnBattery);
            Assert.IsFalse(viewModel.CanOverheat);
            Assert.AreEqual(2, changes);
        }

        [TestMethod]
        public void TrayTimes_StartWithTheOnesAwakeOffers()
        {
            var settings = new AwakeSettings();
            var viewModel = CreateViewModel(settings);
            CollectionAssert.AreEqual(DefaultTrayTimes, viewModel.TrayTimeNames.ToArray());
            Assert.IsEmpty(settings.Properties.CustomTrayTimes);

            viewModel.AddTrayTime(1, 1);
            viewModel.AddTrayTime(0, 0);
            viewModel.RemoveTrayTime("2 hours");

            string[] expectedNames = ["30 minutes", "1 hour", "1 hour 1 minute"];
            uint[] expectedSeconds = [1800, 3600, 3660];
            CollectionAssert.AreEqual(expectedNames, viewModel.TrayTimeNames.ToArray());
            CollectionAssert.AreEqual(expectedNames, settings.Properties.CustomTrayTimes.Keys);
            CollectionAssert.AreEqual(expectedSeconds, settings.Properties.CustomTrayTimes.Values);
        }

        [TestMethod]
        public void TrayTimes_AreTheOnesAwakeOffersWhenNoneIsLeft()
        {
            var settings = new AwakeSettings { Properties = { CustomTrayTimes = { ["Lunch"] = 2700 } } };
            var viewModel = CreateViewModel(settings);
            Assert.AreEqual("Lunch", viewModel.TrayTimeNames.Single());

            viewModel.RemoveTrayTime("Lunch");
            CollectionAssert.AreEqual(DefaultTrayTimes, viewModel.TrayTimeNames.ToArray());
            Assert.IsEmpty(settings.Properties.CustomTrayTimes);
        }

        // "Awake_Hours" is "{0} hours" here.
        private static AwakeViewModel CreateViewModel(AwakeSettings settings) =>
            new(name => name.Replace("Awake_", "{0} ").ToLowerInvariant(), CultureInfo.GetCultureInfo("en-US")) { ModuleSettings = settings };

        // The runner numbers the shortcuts of a module.
        private sealed class ViewModelWithConflict() : AwakeViewModel(name => name, CultureInfo.InvariantCulture)
        {
            protected override bool GetHotkeyConflictStatus(string key) => key == "awake_0";
        }
    }
}
