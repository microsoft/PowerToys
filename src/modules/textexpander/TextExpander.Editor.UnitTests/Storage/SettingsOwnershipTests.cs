// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.Editor.UnitTests;

[TestClass]
public sealed class SettingsOwnershipTests
{
    [TestMethod]
    public void UpdatingOptionsPreservesTheEditorsCurrentFolder()
    {
        var store = new MockSettingsStore();
        store.WriteExistingSettings(EditorSettings.For(@"C:\Snippets").ToJsonString());
        TextExpanderSettings updated = store.UpdateOptions(properties => properties.CaseSensitive = false);
        Assert.AreEqual(@"C:\Snippets", updated.Properties.SnippetsPath);
        Assert.IsFalse(updated.Properties.CaseSensitive);
        Assert.IsFalse(store.GetSettingsOrDefaultReadOnly().Properties.CaseSensitive);
    }

    [TestMethod]
    public void ReadingAndUpdatingCompatibleSettingsPreservesOtherOptions()
    {
        const string json = """
            {
                "properties": {
                    "snippets_path": "C:\\Snippets",
                    "injection_backend": "type",
                    "clipboard_threshold_chars": 18,
                    "case_sensitive": false,
                    "require_word_boundary": true,
                    "treat_remaps_as_typing": false,
                    "word_boundary_keeps_space": false
                }
            }
            """;
        var store = new MockSettingsStore();
        store.WriteExistingSettings(json);
        string path = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
        TextExpanderSettings initial = store.GetSettingsOrDefaultReadOnly();
        Assert.IsTrue(initial.Properties.RequireWordBoundary);
        Assert.AreEqual(json, store.FileSystem.File.ReadAllText(path));

        TextExpanderSettings updated = store.UpdateOptions(properties => properties.RequireWordBoundary = false);
        Assert.AreEqual(@"C:\Snippets", updated.Properties.SnippetsPath);
        Assert.AreEqual("type", updated.Properties.InjectionBackend);
        Assert.AreEqual(18, updated.Properties.ClipboardThresholdChars);
        Assert.IsFalse(updated.Properties.CaseSensitive);
        Assert.IsFalse(updated.Properties.TreatRemapsAsTyping);
        Assert.IsFalse(updated.Properties.WordBoundaryKeepsSpace);

        using JsonDocument document = JsonDocument.Parse(store.FileSystem.File.ReadAllText(path));
        JsonElement properties = document.RootElement.GetProperty("properties");
        Assert.AreEqual(@"C:\Snippets", properties.GetProperty("snippets_path").GetString());
        Assert.AreEqual("type", properties.GetProperty("injection_backend").GetString());
        Assert.AreEqual(18, properties.GetProperty("clipboard_threshold_chars").GetInt32());
        Assert.IsFalse(properties.GetProperty("require_word_boundary").GetBoolean());
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("""{"properties":null}""")]
    [DataRow("""{"properties":{"snippets_path":{"value":"C:\\Snippets"}}}""")]
    [DataRow("""{"properties":{"injection_backend":{"value":"type"}}}""")]
    [DataRow("""{"properties":{"clipboard_threshold_chars":{"value":18}}}""")]
    [DataRow("""{"properties":{"case_sensitive":{"value":false}}}""")]
    [DataRow("""{"properties":{"clipboard_threshold_chars":{}}}""")]
    [DataRow("""{"properties":{"snippets_path":"\ud800"}}""")]
    public void UpdatingOptionsRejectsInvalidSettingsWithoutOverwritingThem(string json)
    {
        var store = new MockSettingsStore();
        store.WriteExistingSettings(json);
        Assert.Throws<JsonException>(
            () => store.UpdateOptions(properties => properties.CaseSensitive = false));
        Assert.AreEqual(json, store.FileSystem.File.ReadAllText(store.GetSettingsFilePath(TextExpanderSettings.ModuleName)));
    }

    [TestMethod]
    public void NullStringPropertiesCoalesceToDefaults()
    {
        var store = new MockSettingsStore();
        store.WriteExistingSettings("""{"properties":{"snippets_path":null,"injection_backend":null}}""");
        TextExpanderSettings settings = store.GetSettingsOrDefaultReadOnly();
        Assert.AreEqual(string.Empty, settings.Properties.SnippetsPath);
        Assert.AreEqual("auto", settings.Properties.InjectionBackend);
    }

    [TestMethod]
    public void PublishingAnEditorFolderPreservesNewerEngineOptions()
    {
        var store = new MockSettingsStore();
        var latestSettings = new TextExpanderSettings();
        latestSettings.Properties.CaseSensitive = false;
        store.WriteExistingSettings(latestSettings.ToJsonString());
        TextExpanderSettings updated = store.UpdateSnippetsPath(@"C:\NewSnippetFolder");
        TextExpanderSettings actual = store.GetSettingsOrDefaultReadOnly();
        Assert.AreEqual(@"C:\NewSnippetFolder", actual.Properties.SnippetsPath);
        Assert.IsFalse(actual.Properties.CaseSensitive);
        Assert.AreEqual(updated.ToJsonString(), actual.ToJsonString());
    }

    [TestMethod]
    public void FailedSettingsUpdateCleansUpStagingFileAndPreservesOriginal()
    {
        var store = new MockSettingsStore();
        store.WriteExistingSettings(EditorSettings.For(@"C:\Snippets").ToJsonString());
        string path = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
        byte[] original = store.FileSystem.File.ReadAllBytes(path);
        store.FailPublication = true;

        Assert.Throws<IOException>(() => store.UpdateSnippetsPath(@"C:\Other"));

        StringAssert.Contains(store.StagedContents, "Other");
        CollectionAssert.AreEqual(original, store.FileSystem.File.ReadAllBytes(path));
        Assert.AreEqual(0, store.FileSystem.Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EditorInitializationPreservesWordBoundaryKeepsSpaceWithoutWritingSettings(bool isElevated)
    {
        using var folder = new TempFolder();
        string snippetsFile = Path.Combine(folder.Path, SnippetPathResolution.DefaultFileName);
        File.WriteAllText(snippetsFile, SnippetJson.Of("!test=Test"));
        TextExpanderSettings saved = EditorSettings.For(snippetsFile);
        saved.Properties.WordBoundaryKeepsSpace = false;
        saved.Properties.CaseSensitive = false;
        string initialJson = saved.ToJsonString();
        var store = new MockSettingsStore();
        store.WriteExistingSettings(initialJson);
        string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);

        using var editor = new TextExpanderViewModel(store, isElevated, key => key);

        TextExpanderSettings actual = store.GetSettingsOrDefaultReadOnly();
        Assert.AreEqual(0, store.PublishCount, "Opening the editor must not rewrite settings.json.");
        Assert.AreEqual(initialJson, store.FileSystem.File.ReadAllText(settingsPath));
        Assert.IsFalse(actual.Properties.WordBoundaryKeepsSpace);
        Assert.IsFalse(actual.Properties.CaseSensitive);
        Assert.IsFalse(editor.CaseSensitive);
        Assert.AreEqual(snippetsFile, actual.Properties.SnippetsPath);
    }
}
