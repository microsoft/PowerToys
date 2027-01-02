// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CommonLibTest
{
    [TestClass]
    public class MouseHighlighterSettingsTests
    {
        // Settings written before keystrokes existed.
        private const string LegacySettingsJson = """
            {
              "name": "MouseHighlighter",
              "version": "1.2",
              "properties": {
                "activation_shortcut": { "win": true, "ctrl": true, "alt": false, "shift": false, "code": 74, "key": "J" },
                "left_button_click_color": { "value": "#80112233" },
                "ripple_mode": { "value": false },
                "spotlight_mode": { "value": true }
              }
            }
            """;

        [TestMethod]
        public void Defaults_ShouldUseRecommendedClickColors()
        {
            var settings = new MouseHighlighterSettings();

            Assert.AreEqual("#a6BFFF00", settings.Properties.LeftButtonClickColor.Value);
            Assert.AreEqual("#a600BFFF", settings.Properties.RightButtonClickColor.Value);
        }

        [TestMethod]
        public void UpdatingFromMouseHighlighter_ShouldKeepSettingsAndNotShowKeystrokes()
        {
            var settings = JsonSerializer.Deserialize(LegacySettingsJson, SettingsSerializationContext.Default.MouseHighlighterSettings);

            Assert.IsFalse(settings.UpgradeSettingsConfiguration());
            Assert.AreEqual(74, settings.Properties.ActivationShortcut.Code);
            Assert.AreEqual("#80112233", settings.Properties.LeftButtonClickColor.Value);
            Assert.IsTrue(settings.Properties.SpotlightMode.Value);

            Assert.IsTrue(settings.Properties.ShowMouse.Value);
            Assert.IsFalse(settings.Properties.ShowKeystrokes.Value);
            Assert.IsTrue(settings.Properties.KeystrokeSwitchMonitorHotkey.IsEmpty());
            Assert.IsTrue(settings.Properties.KeystrokeSwitchDisplayModeHotkey.IsEmpty());
        }

        [TestMethod]
        public void HotkeyAccessors_ShouldMatchTheModuleHotkeyIds()
        {
            // The HotkeyId enum in MouseHighlighter\dllmain.cpp uses this order, and the shortcut conflict UI
            // indexes GetAllHotkeyAccessors() with those IDs.
            string[] expected =
            [
                "MouseUtils_MouseHighlighter_ActivationShortcut",
                "MouseUtils_InputHighlighter_SwitchMonitorHotkey",
                "MouseUtils_InputHighlighter_SwitchDisplayModeHotkey",
            ];

            var accessors = new MouseHighlighterSettings().GetAllHotkeyAccessors();

            CollectionAssert.AreEqual(expected, accessors.Select(accessor => accessor.LocalizationHeaderKey).ToArray());
        }
    }
}
