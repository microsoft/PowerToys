// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CommonLibTest
{
    [TestClass]
    public class PeekSettingsTests
    {
        [TestMethod]
        public void DefaultSettingsOpenPeekWithSpaceAlone()
        {
            // A new install has the Space toggle on, but ActivationShortcut still holds Ctrl+Space.
            var properties = new PeekProperties();
            Assert.IsTrue(properties.EnableSpaceToActivate.Value);
            Assert.IsTrue(properties.ActivationShortcut.Ctrl);

            AssertIsSpaceAlone(properties.GetEffectiveActivationShortcut());
        }

        [TestMethod]
        public void SavedSettingsWithSpaceToggleOnOpenPeekWithSpaceAlone()
        {
            const string json = """
                {
                  "name": "Peek",
                  "version": "0.0.2",
                  "properties": {
                    "ActivationShortcut": { "win": false, "ctrl": true, "alt": false, "shift": false, "code": 32, "key": "Space" },
                    "EnableSpaceToActivate": { "value": true }
                  }
                }
                """;

            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.PeekSettings);

            Assert.IsNotNull(settings);
            AssertIsSpaceAlone(settings.Properties.GetEffectiveActivationShortcut());
        }

        [TestMethod]
        public void SpaceToggleOffUsesActivationShortcut()
        {
            var shortcut = new HotkeySettings(false, true, false, true, 0x50);
            var properties = new PeekProperties
            {
                ActivationShortcut = shortcut,
                EnableSpaceToActivate = new BoolProperty(false),
            };

            Assert.AreSame(shortcut, properties.GetEffectiveActivationShortcut());
        }

        private static void AssertIsSpaceAlone(HotkeySettings shortcut)
        {
            Assert.IsFalse(shortcut.Win);
            Assert.IsFalse(shortcut.Ctrl);
            Assert.IsFalse(shortcut.Alt);
            Assert.IsFalse(shortcut.Shift);
            Assert.AreEqual(0x20, shortcut.Code);
        }
    }
}
