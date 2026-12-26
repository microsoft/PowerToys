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
    public class AdvancedPasteSettingsTests
    {
        // The Advanced Paste module interface (AdvancedPasteModuleInterface/dllmain.cpp) assigns hotkey IDs in
        // this order, and the shortcut conflict UI indexes GetAllHotkeyAccessors() with those IDs.
        private static readonly string[] ExpectedHotkeySlots =
        [
            "PasteAsPlainText_Shortcut",
            "AdvancedPasteUI_Shortcut",
            "PasteAsMarkdown_Shortcut",
            "PasteAsJson_Shortcut",
            "PasteAsSingleLine_Shortcut",
            "ImageToText",
            "FixSpellingAndGrammar",
            "PasteAsTxtFile",
            "PasteAsPngFile",
            "PasteAsJpgFile",
            "PasteAsHtmlFile",
            "TranscodeToMp3",
            "TranscodeToMp4",
        ];

        private static readonly string[] ExpectedPasteAsFileChildren =
        [
            "paste-as-txt-file",
            "paste-as-png-file",
            "paste-as-jpg-file",
            "paste-as-html-file",
        ];

        private const string Shortcut = """{ "win": true, "ctrl": true, "alt": true, "shift": false, "code": 72, "key": "H" }""";

        // Settings written before "Paste as .jpg file" existed have no paste-as-jpg-file entry.
        private const string LegacySettingsJson = $$"""
            {
              "name": "AdvancedPaste",
              "version": "1",
              "properties": {
                "additional-actions": {
                  "image-to-text": { "isShown": true },
                  "fix-spelling-and-grammar": { "isShown": true },
                  "paste-as-file": {
                    "isShown": true,
                    "paste-as-txt-file": { "isShown": true },
                    "paste-as-png-file": { "isShown": true },
                    "paste-as-html-file": { "isShown": true, "shortcut": {{Shortcut}} }
                  },
                  "transcode": {
                    "isShown": true,
                    "transcode-to-mp3": { "isShown": true },
                    "transcode-to-mp4": { "isShown": true }
                  }
                }
              }
            }
            """;

        [TestMethod]
        public void LegacySettingsWithoutJpgKeepHotkeySlotsAligned()
        {
            var settings = JsonSerializer.Deserialize(LegacySettingsJson, SettingsSerializationContext.Default.AdvancedPasteSettings);
            Assert.IsNotNull(settings);

            var accessors = settings.GetAllHotkeyAccessors();

            CollectionAssert.AreEqual(ExpectedHotkeySlots, accessors.Select(accessor => accessor.LocalizationHeaderKey).ToArray());
            Assert.AreEqual(0, settings.Properties.PasteAsSingleLineShortcut.Code);

            // The native module reserves an empty slot for the missing JPEG action, so the HTML shortcut
            // must still be found right after it.
            var jpgSlot = accessors[System.Array.IndexOf(ExpectedHotkeySlots, "PasteAsJpgFile")];
            Assert.AreEqual(0, jpgSlot.Value.Code);
            var htmlSlot = accessors[System.Array.IndexOf(ExpectedHotkeySlots, "PasteAsHtmlFile")];
            Assert.AreEqual(72, htmlSlot.Value.Code);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void OnlyCustomShortcutHeadersAreLiteral(bool coachingEnabled)
        {
            var settings = new AdvancedPasteSettings();
            var grammar = settings.Properties.AdditionalActions.FixSpellingAndGrammar;
            grammar.CoachingEnabled = coachingEnabled;
            grammar.CoachingShortcut = new HotkeySettings { Ctrl = true, Code = 72 };
            settings.Properties.CustomActions.Value.Add(new AdvancedPasteCustomAction { Name = "My shortcut" });

            var accessors = settings.GetAllHotkeyAccessors();
            var expected = ExpectedHotkeySlots.ToList();
            if (coachingEnabled)
            {
                expected.Insert(expected.IndexOf("FixSpellingAndGrammar") + 1, "FixSpellingAndGrammarCoaching");
            }

            CollectionAssert.AreEqual(expected.ToArray(), accessors[..^1].Select(accessor => accessor.LocalizationHeaderKey).ToArray());
            Assert.IsFalse(accessors[..^1].Any(accessor => accessor.IsHeaderLiteral));
            Assert.IsTrue(accessors[^1].IsHeaderLiteral);
            Assert.AreEqual("My shortcut", accessors[^1].LocalizationHeaderKey);
        }

        [TestMethod]
        public void SingleLineShortcutRoundTripsThroughSettingsSerialization()
        {
            var settings = new AdvancedPasteSettings();
            settings.Properties.PasteAsSingleLineShortcut = new HotkeySettings { Win = true, Shift = true, Code = 76 };

            var json = JsonSerializer.Serialize(settings, SettingsSerializationContext.Default.AdvancedPasteSettings);
            using var document = JsonDocument.Parse(json);
            var shortcut = document.RootElement.GetProperty("properties").GetProperty("paste-as-single-line-hotkey");
            Assert.AreEqual(76, shortcut.GetProperty("code").GetInt32());

            var restored = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.AdvancedPasteSettings);
            Assert.IsNotNull(restored);
            Assert.AreEqual(settings.Properties.PasteAsSingleLineShortcut, restored.Properties.PasteAsSingleLineShortcut);
        }

        [TestMethod]
        [DataRow("", 0, DisplayName = "Missing property")]
        [DataRow("null", 0, DisplayName = "Explicit null")]
        [DataRow("""{ "win": false, "ctrl": false, "alt": false, "shift": false, "code": 0, "key": "" }""", 0, DisplayName = "Cleared shortcut")]
        [DataRow("""{ "win": true, "ctrl": false, "alt": false, "shift": true, "code": 76, "key": "L" }""", 76, DisplayName = "Assigned shortcut")]
        public void SingleLineShortcutIsNeverNullAfterDeserialization(string shortcutJson, int expectedCode)
        {
            var property = shortcutJson.Length == 0 ? string.Empty : $"\"paste-as-single-line-hotkey\": {shortcutJson}";
            var json = $$"""{ "name": "AdvancedPaste", "version": "1", "properties": { {{property}} } }""";

            var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.AdvancedPasteSettings);
            Assert.IsNotNull(settings);

            var shortcut = settings.Properties.PasteAsSingleLineShortcut;
            Assert.IsNotNull(shortcut);
            Assert.AreEqual(expectedCode, shortcut.Code);
            Assert.AreEqual(expectedCode != 0, shortcut.IsValid());
            Assert.IsNotNull(shortcut.GetKeysList());

            using var document = JsonDocument.Parse(JsonSerializer.Serialize(settings, SettingsSerializationContext.Default.AdvancedPasteSettings));
            var written = document.RootElement.GetProperty("properties").GetProperty("paste-as-single-line-hotkey");
            Assert.AreEqual(JsonValueKind.Object, written.ValueKind);
            Assert.AreEqual(expectedCode, written.GetProperty("code").GetInt32());
        }

        [TestMethod]
        public void LegacySettingsWithoutJpgQualityUseDefaultQuality()
        {
            var settings = JsonSerializer.Deserialize(LegacySettingsJson, SettingsSerializationContext.Default.AdvancedPasteSettings);
            Assert.IsNotNull(settings);

            Assert.AreEqual(AdvancedPasteProperties.DefaultPasteAsJpgQuality, settings.Properties.PasteAsJpgQuality.Value);
        }

        [TestMethod]
        public void SerializedSettingsKeepPasteAsFileChildrenInSlotOrder()
        {
            var json = JsonSerializer.Serialize(new AdvancedPasteSettings(), SettingsSerializationContext.Default.AdvancedPasteSettings);

            using var document = JsonDocument.Parse(json);
            var pasteAsFile = document.RootElement.GetProperty("properties").GetProperty("additional-actions").GetProperty("paste-as-file");
            var children = pasteAsFile.EnumerateObject().Select(property => property.Name).Where(name => name != "isShown").ToArray();

            CollectionAssert.AreEqual(ExpectedPasteAsFileChildren, children);
        }
    }
}
