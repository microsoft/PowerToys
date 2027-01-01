// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShortcutGuide.Helpers;

namespace ShortcutGuide.UnitTests.HelpersTests;

[TestClass]
public sealed class PowerToysShortcutsPopulatorTests
{
    [TestMethod]
    [DataRow("", DisplayName = "Missing property")]
    [DataRow("null", DisplayName = "Explicit null")]
    [DataRow("""{ "win": false, "ctrl": false, "alt": false, "shift": false, "code": 0, "key": "" }""", DisplayName = "Cleared shortcut")]
    public void SingleLineShortcut_Unassigned_AddsNoManifestEntry(string shortcutJson)
    {
        var shortcut = DeserializeSingleLineShortcut(shortcutJson);

        Assert.AreEqual(string.Empty, PowerToysShortcutsPopulator.AssignedHotkeySettingsToYaml(shortcut, "Advanced Paste", "Paste as single line"));
    }

    [TestMethod]
    public void SingleLineShortcut_Null_AddsNoManifestEntry()
    {
        Assert.AreEqual(string.Empty, PowerToysShortcutsPopulator.AssignedHotkeySettingsToYaml(null, "Advanced Paste", "Paste as single line"));
    }

    [TestMethod]
    public void SingleLineShortcut_Assigned_AddsLocalizedManifestEntry()
    {
        var shortcut = DeserializeSingleLineShortcut("""{ "win": true, "ctrl": false, "alt": false, "shift": true, "code": 76, "key": "L" }""");

        var yaml = PowerToysShortcutsPopulator.AssignedHotkeySettingsToYaml(shortcut, "Advanced Paste", "Paste as single line");

        var expected = string.Join(
            System.Environment.NewLine,
            "      - Name: Advanced Paste",
            "        Shortcut: ",
            "        - Win: True",
            "          Ctrl: False",
            "          Alt: False",
            "          Shift: True",
            "          Keys:",
            "            - 76",
            "        Description: Paste as single line",
            string.Empty);
        Assert.AreEqual(expected, yaml);
    }

    private static HotkeySettings DeserializeSingleLineShortcut(string shortcutJson)
    {
        var property = shortcutJson.Length == 0 ? string.Empty : $"\"paste-as-single-line-hotkey\": {shortcutJson}";
        var json = $$"""{ "name": "AdvancedPaste", "version": "1", "properties": { {{property}} } }""";
        var settings = JsonSerializer.Deserialize(json, SettingsSerializationContext.Default.AdvancedPasteSettings);
        Assert.IsNotNull(settings);
        return settings.Properties.PasteAsSingleLineShortcut;
    }
}
