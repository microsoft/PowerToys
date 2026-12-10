// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.PowerToys.TextExpander;
using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.PowerToys.TextExpander.Editor.UnitTests.RepositoryFiles;

namespace ViewModelTests
{
    /// <summary>
    /// Structural invariants that the editor's markup and resources must uphold: row menu Tag bindings,
    /// MRT English resource completeness, and shared icon deployment.
    /// </summary>
    [TestClass]
    public class TextExpanderPageMarkup
    {
        private const string EditorApp = @"src\modules\textexpander\TextExpander.Editor\TextExpanderEditorXAML\App.xaml.cs";
        private static readonly string[] MenuHandlers = { "EditSnippet_Click", "DuplicateSnippet_Click", "DeleteSnippet_Click" };

        // A string the code loads by a name written out in full.
        private static readonly Regex LoadedByName = new(@"\b(?:GetString|resource|_getResourceString)\(\s*""(?<name>[^""]+)""\s*\)");

        // Loaded by name or set through x:Uid, so nothing but this test notices one going missing.
        private static readonly string[] EditorKeys =
        {
            "TextExpander_SnippetFile_SyncHeading",
            "TextExpander_SnippetFile_SyncStepMove",
            "TextExpander_SnippetFile_SyncStepUse",
            "TextExpander_SnippetFile_SyncHeadingOneDrive",
            "TextExpander_SnippetFile_SyncStepOneDrive",
            "TextExpander_SnippetFile_OpenButton.Content",
            "TextExpander_SnippetFolder_ReloadButton.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
            "TextExpander_SnippetFile_FileType",
            "TextExpander_SnippetFile_ChooseDifferent",
            "TextExpander_SnippetFile_NotSnippets",
            "TextExpander_SnippetFile_Conflict_Title",
            "TextExpander_SnippetFile_Conflict_Message",
            "TextExpander_SnippetFile_Conflict_Use",
            "TextExpander_SnippetFile_Conflict_Replace",
            "TextExpander_EditorTitle",
            "TextExpander_SnippetDialog_NewTitle",
            "TextExpander_SnippetDialog_EditTitle",
            "TextExpander_Row_Inserts",
            "TextExpander_Row_AsksThenInserts",
            "TextExpander_Row_NeverExpandsSpoken",
            "TextExpander_Row_TypedAsWrittenSpoken",
            "TextExpander_Row_NearMiss",
            "TextExpander_Row_NearMissUnknown",
            "TextExpander_NearMiss",
            "TextExpander_NearMissUnknown",
            "TextExpander_NearMiss_Use",
            "TextExpander_Variable_ClipboardHistory",
            "TextExpander_Variable_ClipboardPickCopy",
            "TextExpander_Variable_ClipboardPickCopy_Name",
            "TextExpander_Variable_ClipboardPickCopy_Help",
            "TextExpander_ClipboardFlyout_CopyPick",
            "TextExpander_ClipboardHistory_Off",
            "TextExpander_ClipboardHistory_OffByPolicy",
            "TextExpander_OpenSnippetsErrorDialog_Title",
            "TextExpander_SnippetFile_OpenMissing",
            "TextExpander_SnippetFolder_WaitingForFile",
            "TextExpander_SnippetFile_OpenFailed",
            "TextExpander_SnippetError_NotJson",
            "TextExpander_SnippetError_NoList",
            "TextExpander_SnippetFile_NewerVersion",
            "TextExpander_StarterSignature_Text",
            "TextExpander_Variable_Prompt",
            "TextExpander_Variable_Prompt_Help",
            "TextExpander_Variable_Cursor_OnlyOne.Text",
            "TextExpander_PromptFlyout.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "TextExpander_PromptFlyout_Question.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "TextExpander_PromptFlyout_QuestionRequired",
            "TextExpander_PromptFlyout_InvalidQuestion",
            "TextExpander_PromptFlyout_Add",
            "TextExpander_PromptFlyout_Update",
            "TextExpander_Dialog_ReplacementBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
        };

        private static readonly string[] SettingsKeys = { "TextExpander.SecondaryLinksHeader", "TextExpander_RequireWordBoundary.Header", "TextExpander_RequireWordBoundary.Description" };

        [TestMethod]
        public void EverythingClickableInARowCarriesItsSnippetInItsTag()
        {
            XElement row = RowTemplate();

            // A row's menu isn't in the list's tree, so its items find the row's snippet in Tag, which x:Bind keeps
            // current as the list reuses its rows. The row itself comes with the list's ItemClick.
            var clickable = row.DescendantsAndSelf().Where(element => element.Attribute("Click") != null).ToList();
            CollectionAssert.AreEquivalent(MenuHandlers, clickable.Select(element => (string)element.Attribute("Click")).ToArray());
            foreach (XElement element in clickable)
            {
                Assert.AreEqual("{x:Bind}", (string)element.Attribute("Tag"), $"{element.Name.LocalName} ({(string)element.Attribute("Click")})");
            }

            // {Binding} reads DataContext, which a menu doesn't get from its row.
            Assert.IsFalse(row.DescendantsAndSelf().Attributes().Any(attribute => attribute.Value.Contains("{Binding", StringComparison.Ordinal)));
        }

        [TestMethod]
        public void EveryTextThePagesShowHasAnEnglishResource()
        {
            string editorXamlRoot = Path.Combine(Path.GetDirectoryName(FullPath(EditorProject)), "TextExpanderEditorXAML");
            string[] editorXamlFiles = Directory.EnumerateFiles(editorXamlRoot, "*.xaml", SearchOption.AllDirectories).ToArray();
            Assert.IsTrue(editorXamlFiles.Length > 0);

            Dictionary<string, string> editor = AssertResources(editorXamlFiles, EditorResources, EditorKeys);
            AssertResources(new[] { FullPath(SettingsPage) }, SettingsResources, SettingsKeys);

            StringAssert.Contains(editor["TextExpander_SnippetError_NotJson"], "{0}", "The line with the mistake.");

            // The example the empty list offers is the starter file's own signature.
            Assert.AreEqual(
                SnippetFile.Read(Encoding.UTF8.GetBytes(TextExpanderStarter.Content)).Snippets.Single(snippet => snippet.Trigger == "!mysig").Replacement,
                editor["TextExpander_StarterSignature_Text"].ReplaceLineEndings("\n"));
        }

        /// <summary>
        /// MRT names a string that Resources.resw holds as NAME.Text, for x:Uid, NAME/Text, and GetString throws for a
        /// name it doesn't have, which nothing catches in an event handler: asking for
        /// TextExpander_Variable_Cursor_OnlyOne.Text closed the editor whenever a replacement had a cursor marker.
        /// </summary>
        [TestMethod]
        public void EveryStringTheCodeLoadsByNameIsInTheResources()
        {
            HashSet<string> names = Xml(EditorResources).Descendants("data").Select(data => (string)data.Attribute("name")).ToHashSet(StringComparer.Ordinal);
            string editor = Path.GetDirectoryName(FullPath(EditorProject));
            var loaded = Directory.EnumerateFiles(editor, "*.cs", SearchOption.AllDirectories)
                .Where(file => !Path.GetRelativePath(editor, file).StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .SelectMany(file => LoadedByName.Matches(File.ReadAllText(file)).Select(call => (Source: Path.GetFileName(file), Name: call.Groups["name"].Value)))
                .ToList();

            Assert.IsTrue(loaded.Count >= 50, loaded.Count.ToString(CultureInfo.InvariantCulture));
            foreach ((string source, string name) in loaded)
            {
                Assert.IsFalse(name.Contains('.', StringComparison.Ordinal), $"{source} loads {name}, which MRT names {name.Replace('.', '/')}.");
                Assert.IsTrue(names.Contains(name.Replace('/', '.')), $"{source} loads {name}, which Resources.resw doesn't have.");
            }
        }

        [TestMethod]
        public void EditorCopiesAndLoadsPowerToysTextExpanderIcon()
        {
            XDocument coreProject = Xml(CoreProject);
            XElement copyTask = coreProject.Descendants().Single(element => element.Name.LocalName == "Copy" && (string)element.Attribute("SourceFiles") == @"..\TextExpander\app.ico");
            Assert.AreEqual(@"$(OutDir)PowerToys.TextExpander.ico", (string)copyTask.Attribute("DestinationFiles"));
            Assert.AreEqual("true", (string)copyTask.Attribute("SkipUnchangedFiles"));

            // Neither executable project may copy app.ico into the shared WinUI3Apps folder concurrently.
            Assert.IsFalse(Xml(EngineProject).Descendants().Any(element => element.Name.LocalName == "Content" && ((string)element.Attribute("Include") ?? string.Empty).EndsWith("app.ico", StringComparison.OrdinalIgnoreCase)));
            Assert.IsFalse(Xml(EditorProject).Descendants().Any(element => element.Name.LocalName == "Content" && ((string)element.Attribute("Include") ?? string.Empty).EndsWith("app.ico", StringComparison.OrdinalIgnoreCase)));

            string app = Text(EditorApp);
            string page = Text(EditorPage + ".cs");
            StringAssert.Contains(app, "\"PowerToys.TextExpander.ico\"");
            StringAssert.Contains(page, "\"PowerToys.TextExpander.ico\"");
            Assert.IsFalse(app.Contains("\"app.ico\"", StringComparison.Ordinal));
            Assert.IsFalse(page.Contains("\"app.ico\"", StringComparison.Ordinal));
        }

        private static XElement RowTemplate()
            => SnippetList().Descendants().Single(element => element.Name.LocalName == "DataTemplate").Elements().Single();

        /// <summary>Checks that every x:Uid in the XAML files and each of the keys has English text, and returns that text by name.</summary>
        private static Dictionary<string, string> AssertResources(string[] xamlFiles, string resources, string[] keys)
        {
            Dictionary<string, string> values = Xml(resources).Descendants("data")
                .ToDictionary(element => (string)element.Attribute("name"), element => element.Element("value").Value);
            foreach (string xamlFile in xamlFiles)
            {
                foreach (string uid in XDocument.Load(xamlFile).Descendants().Attributes(Uid).Select(attribute => attribute.Value))
                {
                    Assert.IsTrue(values.Keys.Any(name => name.StartsWith(uid + ".", StringComparison.Ordinal)), $"x:Uid {uid} in {Path.GetFileName(xamlFile)} has no resources.");
                }
            }

            foreach (string key in keys)
            {
                Assert.IsTrue(values.ContainsKey(key), key);
            }

            return values;
        }
    }
}
