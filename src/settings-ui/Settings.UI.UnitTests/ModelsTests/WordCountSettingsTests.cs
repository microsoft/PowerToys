// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CommonLibTest
{
    [TestClass]
    public class WordCountSettingsTests
    {
        [TestMethod]
        public void DefaultsAreDisabledWithCtrlAltShiftC()
        {
            var settings = new WordCountSettings();

            Assert.IsFalse(new GeneralSettings().Enabled.WordCount);
            Assert.AreEqual("WordCount", settings.Name);
            Assert.AreEqual("1.0", settings.Version);
            AssertDefaultShortcut(settings.Properties.ActivationShortcut);
        }

        [TestMethod]
        public void SerializationUsesDirectActivationShortcutAndRoundTripsCustomValue()
        {
            var settings = new WordCountSettings();
            settings.Properties.ActivationShortcut = new HotkeySettings(true, false, false, true, 0x57);

            var json = settings.ToJsonString();
            using var document = JsonDocument.Parse(json);
            var properties = document.RootElement.GetProperty("properties");
            var shortcut = properties.GetProperty("ActivationShortcut");
            Assert.IsTrue(shortcut.GetProperty("win").GetBoolean());
            Assert.AreEqual(0x57, shortcut.GetProperty("code").GetInt32());
            Assert.IsFalse(shortcut.TryGetProperty("value", out _));
            Assert.IsFalse(properties.TryGetProperty("DefaultActivationShortcut", out _));

            var roundTrip = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.WordCountSettings);
            Assert.IsNotNull(roundTrip);
            Assert.IsTrue(roundTrip.Properties.ActivationShortcut.Win);
            Assert.IsFalse(roundTrip.Properties.ActivationShortcut.Ctrl);
            Assert.IsFalse(roundTrip.Properties.ActivationShortcut.Alt);
            Assert.IsTrue(roundTrip.Properties.ActivationShortcut.Shift);
            Assert.AreEqual(0x57, roundTrip.Properties.ActivationShortcut.Code);
        }

        [TestMethod]
        [DataRow("{\"properties\":{}}")]
        [DataRow("{\"properties\":{\"ActivationShortcut\":null}}")]
        public void MissingOrNullShortcutRestoresStableDefault(string json)
        {
            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.WordCountSettings);

            Assert.IsNotNull(settings);
            AssertDefaultShortcut(settings.Properties.ActivationShortcut);
            Assert.AreSame(settings.Properties.ActivationShortcut, settings.Properties.ActivationShortcut);
        }

        [TestMethod]
        public void HotkeyAccessorUpdatesShortcutAndResetsNullToDefault()
        {
            var settings = new WordCountSettings();
            var accessors = settings.GetAllHotkeyAccessors();
            Assert.HasCount(1, accessors);
            Assert.AreEqual(ModuleType.WordCount, settings.GetModuleType());
            Assert.AreEqual("WordCount_ActivationShortcut", accessors[0].LocalizationHeaderKey);
            var custom = new HotkeySettings(true, false, false, false, 0x57);

            accessors[0].Value = custom;
            Assert.AreSame(custom, settings.Properties.ActivationShortcut);
            accessors[0].Value = null;
            AssertDefaultShortcut(settings.Properties.ActivationShortcut);
        }

        [TestMethod]
        public void EnabledStateRoundTripsWithMatchingModuleKey()
        {
            var general = new GeneralSettings();
            ModuleHelper.SetIsModuleEnabled(general, ModuleType.WordCount, true);

            var roundTrip = JsonSerializer.Deserialize(general.ToJsonString(), SettingsSerializationContext.Default.GeneralSettings);

            Assert.IsNotNull(roundTrip);
            Assert.IsTrue(ModuleHelper.GetIsModuleEnabled(roundTrip, ModuleType.WordCount));
            Assert.AreEqual("WordCount", ModuleHelper.GetModuleKey(ModuleType.WordCount));
        }

        private static void AssertDefaultShortcut(HotkeySettings shortcut)
        {
            Assert.IsNotNull(shortcut);
            Assert.IsFalse(shortcut.Win);
            Assert.IsTrue(shortcut.Ctrl);
            Assert.IsTrue(shortcut.Alt);
            Assert.IsTrue(shortcut.Shift);
            Assert.AreEqual(0x43, shortcut.Code);
        }
    }
}
