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
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.PowerToys.TextExpander.Editor.UnitTests.RepositoryFiles;

namespace ViewModelTests
{
    /// <summary>
    /// What the pages' code relies on in their markup: wiring, bindings, accessibility and the
    /// resources they load. Wording, spacing and styling are left to the markup itself.
    /// </summary>
    [TestClass]
    public class TextExpanderPageMarkup
    {
        private const string EditorApp = @"src\modules\textexpander\TextExpander.Editor\TextExpanderEditorXAML\App.xaml.cs";
        private const string EditorAppMarkup = @"src\modules\textexpander\TextExpander.Editor\TextExpanderEditorXAML\App.xaml";
        private const string ReplacementEditor = @"src\modules\textexpander\TextExpander.Editor\Helpers\TextExpanderReplacementEditor.cs";
        private static readonly string[] MenuHandlers = { "EditSnippet_Click", "DuplicateSnippet_Click", "DeleteSnippet_Click" };
        private static readonly string[] MenuOrder = { "TextExpander_EditSnippet", "TextExpander_DuplicateSnippet", null, "TextExpander_DeleteSnippet" };
        private static readonly string[] RowShortcutKeys = { "Delete", "D" };
        private static readonly string[] RowShortcutModifiers = { null, "Control" };
        private static readonly string[] RowShortcutHandlers = { "DeleteShortcut_Invoked", "DuplicateShortcut_Invoked" };
        private static readonly string[] ErrorBarHandlers = { "ReloadSnippets_Click", "UseSnippetsFile_Click" };
        private static readonly string[] SnippetFolderButtons = { "Button_TextExpander_OpenSnippetFile", "Button_TextExpander_ReloadSnippets", "Button_TextExpander_MoveSnippets", "Button_TextExpander_UseSnippetsFile" };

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
            "TextExpander_SnippetFolder_Unavailable",
            "TextExpander_SnippetFile_MovedButSettingsFailed",
            "TextExpander_SnippetFile_MovedBackedUpButSettingsFailed",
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
            "TextExpander_SnippetFile_CantSaveText",
            "TextExpander_StarterSignature_Text",
            "TextExpander_SnippetFolder_SettingsCommittedAfterError",
            "TextExpander_SnippetFolder_SettingsStateUncertain",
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
        public void ARowIsOneStopThatAClickOrEnterEditsAndEditComesFirstInMoreOptions()
        {
            // Keyboard Manager's list: the arrow keys move row by row, and a click or Enter on a row edits it. No pencil,
            // so Edit is offered once on the row and once in its menu (E05).
            XElement list = SnippetList();
            Assert.AreEqual("True", (string)list.Attribute("IsItemClickEnabled"));
            Assert.AreEqual("SnippetList_ItemClick", (string)list.Attribute("ItemClick"));
            Assert.AreEqual("None", (string)list.Attribute("SelectionMode"));
            Assert.IsFalse(RowTemplate().DescendantsAndSelf().Any(element => element.Attribute("ActionIcon") != null));

            XElement menu = RowTemplate().Descendants().Single(element => element.Name.LocalName == "MenuFlyout");
            CollectionAssert.AreEqual(MenuOrder, menu.Elements().Select(item => (string)item.Attribute(Uid)).ToArray(), "Edit, Duplicate, a separator, then Delete.");
            Assert.AreEqual("Button_TextExpander_MoreOptions", (string)WithUid(RowTemplate(), "TextExpander_MoreOptions").Attribute("AutomationProperties.AutomationId"));
        }

        [TestMethod]
        public void TheTitleBarHoldsTheSearchWhichCtrlFReaches()
        {
            XElement page = Xml(EditorPage).Root;
            XElement search = WithName(WithName(page, "AppTitleBar"), "SnippetSearchBox");
            Assert.AreEqual("TextExpander_SnippetSearch", (string)search.Attribute("AutomationProperties.AutomationId"));
            XElement shortcut = search.Descendants().Single(element => element.Name.LocalName == "KeyboardAccelerator");
            Assert.AreEqual("F", (string)shortcut.Attribute("Key"));
            Assert.AreEqual("Control", (string)shortcut.Attribute("Modifiers"));
            Assert.AreEqual("SearchShortcut_Invoked", (string)shortcut.Attribute("Invoked"));

            // One way to clear a search besides the box's own: Clear search where nothing matches (E03, E04).
            Assert.AreEqual(1, page.Descendants().Count(element => (string)element.Attribute(Uid) == "TextExpander_ClearSearch"));
            Assert.AreEqual("{x:Bind ViewModel.HasNoMatchingSnippets, Mode=OneWay}", (string)WithUid(page, "TextExpander_ClearSearch").Parent.Attribute("Visibility"));

            // New snippet's icon and text are its content, so its name comes from the text.
            XElement add = page.Descendants().Single(element => (string)element.Attribute("AutomationProperties.AutomationId") == "Button_TextExpander_AddSnippet");
            Assert.AreEqual("{x:Bind AddSnippetLabel}", (string)add.Attribute("AutomationProperties.LabeledBy"));
            Assert.AreEqual("TextExpander_AddSnippetButton", (string)WithName(add, "AddSnippetLabel").Attribute(Uid));

            // The caption buttons follow the theme (E01), and the dialog is named for what it does (E09).
            string app = Text(EditorApp);
            StringAssert.Contains(app, "_window.ExtendsContentIntoTitleBar = true;");
            StringAssert.Contains(app, "_window.SetTitleBar(page.AppTitleBar);");
            StringAssert.Contains(app, "TitleBarTheme.UseDefaultAppMode");
            StringAssert.Contains(Text(EditorPageDialog), "id.HasValue ? \"TextExpander_SnippetDialog_EditTitle\" : \"TextExpander_SnippetDialog_NewTitle\"");
        }

        [TestMethod]
        public void TheSnippetHeadingIsAboveTheCardWithoutACountOrHeaderDivider()
        {
            XDocument page = Xml(EditorPage);
            XElement heading = WithName(page, "SnippetsHeading");
            XElement card = WithName(page, "SnippetsCard");

            Assert.AreSame(card.Parent, heading.Parent);
            Assert.AreEqual("1", (string)heading.Attribute("Grid.Row"));
            Assert.AreEqual("2", (string)card.Attribute("Grid.Row"));
            Assert.IsFalse(card.Elements().Any(element => element.Name.LocalName == "Rectangle"));
            Assert.IsFalse(page.Descendants().Any(element => ((string)element.Attribute("Text"))?.Contains("SnippetCountText", StringComparison.Ordinal) == true));
            Assert.AreEqual("{x:Bind SnippetsHeading}", (string)WithName(card, "SnippetList").Attribute("AutomationProperties.LabeledBy"));
        }

        [TestMethod]
        public void SnippetRowsCenterTheirTriggerDescriptionPreviewAndMenu()
        {
            XDocument page = Xml(EditorPage);
            foreach (string key in new[] { "TriggerKeycapStyle", "RowChipStyle" })
            {
                XElement style = page.Descendants().Single(element => (string)element.Attribute(XName.Get("Key", Name.NamespaceName)) == key);
                Assert.AreEqual("Center", (string)style.Elements().Single(element => (string)element.Attribute("Property") == "VerticalAlignment").Attribute("Value"));
            }

            XElement list = WithName(page, "SnippetList");
            XElement lead = list.Descendants().Single(element => (string)element.Attribute("Segments") == "{x:Bind LeadSegments, Mode=OneWay}");
            XElement menu = WithUid(list, "TextExpander_MoreOptions");
            Assert.AreEqual("Center", (string)lead.Attribute("VerticalAlignment"));
            Assert.AreEqual("Center", (string)menu.Attribute("VerticalAlignment"));
            Assert.IsNull(lead.Attribute("Margin"));
            Assert.IsNull(menu.Attribute("Margin"));
            Assert.IsNull(menu.Parent.Attribute("RowSpacing"), "Hidden warnings must not leave space beneath the centered row.");
        }

        [TestMethod]
        public void SnippetFieldsMatchHeightsAndInsertVariableUsesACompactHyperlink()
        {
            XElement dialog = WithName(Xml(EditorPage), "SnippetDialog");
            XElement trigger = WithName(dialog, "TriggerBox");
            XElement replacement = WithName(dialog, "ReplacementBox");
            XElement insert = WithName(dialog, "InsertVariableButton");
            Assert.AreSame(trigger.Parent.Parent, replacement.Parent);
            Assert.AreSame(replacement.Parent, insert.Parent.Parent);
            Assert.AreEqual((string)replacement.Attribute("Grid.Row"), (string)trigger.Parent.Attribute("Grid.Row"));
            Assert.AreEqual((string)replacement.Attribute("Margin"), (string)trigger.Parent.Attribute("Margin"));
            Assert.AreEqual((string)replacement.Attribute("MinHeight"), (string)trigger.Attribute("MinHeight"));
            Assert.AreEqual((string)replacement.Attribute("MaxHeight"), (string)trigger.Attribute("MaxHeight"));
            Assert.AreEqual("HyperlinkButton", insert.Name.LocalName);
            Assert.AreEqual("0", (string)insert.Attribute("Padding"));
            Assert.AreEqual("0", (string)insert.Attribute("MinHeight"));
            Assert.AreEqual("InsertVariableButton_Click", (string)insert.Attribute("Click"));
            WithName(insert, "VariableFlyout");
            StringAssert.Contains(Member(Text(EditorPageFlyouts), "private void InsertVariableButton_Click("), "FlyoutBase.ShowAttachedFlyout(InsertVariableButton)");
        }

        [TestMethod]
        public void SnippetsWarnAgainstSavingSensitiveInfoWhereTheyAreWrittenAndInGoodToKnow()
        {
            // W1: a caption right under the Replacement box, which Narrator reads with the box's own help.
            XDocument page = Xml(EditorPage);
            XElement caption = WithName(page, "SensitiveInfoWarning");
            Assert.AreEqual("TextExpander_Dialog_SensitiveInfo", (string)caption.Attribute(Uid));
            Assert.AreEqual("ReplacementBox", (string)caption.Parent.Parent.ElementsBeforeSelf().Last().Attribute(Name));
            StringAssert.Contains(Text(EditorPageCode), "AutomationProperties.SetHelpText(ReplacementBox, $\"{AutomationProperties.GetHelpText(ReplacementBox)} {SensitiveInfoWarning.Text}\".Trim());");

            // W5b: the first bullet of Good to know, in its long form.
            XElement bullet = WithUid(page, "TextExpander_PrivacyNotice_SensitiveInfo");
            Assert.IsNull(bullet.Attribute("Grid.Row"));
            Dictionary<string, string> text = Xml(EditorResources).Root.Elements("data").ToDictionary(data => (string)data.Attribute("name"), data => (string)data.Element("value"));
            StringAssert.Contains(text["TextExpander_PrivacyNotice_SensitiveInfo.Text"], "Social Security numbers");
            StringAssert.Contains(text["TextExpander_Dialog_SensitiveInfo.Text"], "aren't encrypted");
        }

        [TestMethod]
        public void EmptyStatusDoesNotReserveSpaceAboveSnippetRows()
        {
            Assert.AreEqual("Collapsed", (string)WithName(Xml(EditorPage), "SnippetStatus").Attribute("Visibility"));
        }

        [TestMethod]
        public void SnippetChangesAnnounceWithoutShowingASuccessBanner()
        {
            string announce = Member(Text(EditorPageCode), "private void AnnounceSnippetChange(");
            StringAssert.Contains(announce, "Announce(SnippetList, message, \"textExpanderSnippetChanged\")");
            Assert.IsFalse(announce.Contains("SetSnippetStatus(", StringComparison.Ordinal));
        }

        [TestMethod]
        public void PromptWindowUsesOneAttachedFlyoutWithItsLifecycleAndAssertiveError()
        {
            XElement flyout = WithName(Xml(EditorPage), "PromptFlyout");
            Assert.AreEqual("Flyout", flyout.Name.LocalName);
            Assert.AreEqual("FlyoutBase.AttachedFlyout", flyout.Parent.Name.LocalName);
            Assert.AreEqual("PromptFlyout_Opened", (string)flyout.Attribute("Opened"));
            Assert.AreEqual("PromptFlyout_Closing", (string)flyout.Attribute("Closing"));
            Assert.AreEqual("PromptFlyout_Closed", (string)flyout.Attribute("Closed"));
            Assert.AreEqual("BottomEdgeAlignedLeft", (string)flyout.Attribute("Placement"), "The page places it at a point against the token; this is only the fallback.");
            Assert.AreEqual("True", (string)flyout.Attribute("ShouldConstrainToRootBounds"));
            Assert.AreEqual("PromptFlyoutContent_PreviewKeyDown", (string)WithName(flyout, "PromptFlyoutContent").Attribute("PreviewKeyDown"));
            Assert.AreEqual("Level2", (string)WithUid(flyout, "TextExpander_PromptFlyout_Title").Attribute("AutomationProperties.HeadingLevel"));

            XElement error = WithName(flyout, "PromptQuestionError");
            Assert.AreEqual("Assertive", (string)error.Attribute("AutomationProperties.LiveSetting"));
            Assert.AreEqual("Collapsed", (string)error.Attribute("Visibility"));
        }

        [TestMethod]
        public void PromptWindowCommitsDirectlyWithoutPreviewMockupOrTransientDraft()
        {
            XElement flyout = WithName(Xml(EditorPage), "PromptFlyout");
            XElement required = WithName(flyout, "PromptRequired");
            Assert.AreEqual("ToggleSwitch", required.Name.LocalName);
            Assert.AreEqual("True", (string)required.Attribute("IsOn"), "A new question is required by default.");

            XElement add = WithName(flyout, "PromptAddButton");
            Assert.AreEqual("PromptAdd_Click", (string)add.Attribute("Click"));
            Assert.AreEqual("{StaticResource AccentButtonStyle}", (string)add.Attribute("Style"));
            Assert.AreEqual("PromptCancel_Click", (string)WithUid(flyout, "TextExpander_PromptFlyout_Cancel").Attribute("Click"));

            // Opaque, as a teaching tip is: acrylic let the Save button behind it show through.
            Assert.IsTrue(flyout.Descendants().Any(setter => (string)setter.Attribute("Property") == "Background" && (string)setter.Attribute("Value") == "{ThemeResource TeachingTipBackgroundBrush}"));

            // No decorative preview mockup or custom backdrop brush remains in the flyout.
            Assert.IsFalse(flyout.Descendants().Any(element => (string)element.Attribute(Name) == "PromptPreview"));
            Assert.IsFalse(Xml(EditorAppMarkup).Descendants().Any(element => (string)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "PromptPreviewBackdropBrush"));

            // Commits directly on Add/Update like ClipboardFlyout without transient-draft plumbing, and an error
            // waits until adding is refused.
            string code = Text(EditorPageFlyouts);
            string commit = Member(code, "private bool TryCommitPromptEdit(");
            StringAssert.Contains(commit, "_replacementEditor.InsertVariableAt(");
            StringAssert.Contains(commit, "_replacementEditor.ReplaceVariable(");
            Assert.IsFalse(Text(ReplacementEditor).Contains("TransientEdit", StringComparison.Ordinal));
            StringAssert.Contains(Member(code, "private void PromptQuestionBox_TextChanged("), "if (PromptQuestionError.Visibility == Visibility.Visible)");
        }

        [TestMethod]
        public void PromptWindowSaysUpdateForAnExistingQuestion()
        {
            string code = Text(EditorPageFlyouts);
            string begin = Member(code, "private void BeginPromptEdit(");
            StringAssert.Contains(begin, "session.IsNew ? \"TextExpander_PromptFlyout_Add\" : \"TextExpander_PromptFlyout_Update\"");

            string configure = Member(code, "private void ConfigurePromptVariable_Click(");
            StringAssert.Contains(configure, "TextExpanderPromptEditSession.BeginNew(_replacementEditor.Text, start, end)");
        }

        [TestMethod]
        public void PromptWindowPartsHaveAutomationIds()
        {
            // F040: UI tests and screen reader scripts find these by AutomationId, which Add and Cancel lacked.
            XElement flyout = WithName(Xml(EditorPage), "PromptFlyout");
            var ids = new Dictionary<string, string>
            {
                ["PromptFlyoutScroller"] = "TextExpander_PromptFlyout",
                ["PromptQuestionBox"] = "TextExpander_PromptQuestion",
                ["PromptRequired"] = "Toggle_TextExpander_PromptRequired",
                ["PromptAddButton"] = "Button_TextExpander_PromptAdd",
            };
            foreach ((string name, string id) in ids)
            {
                Assert.AreEqual(id, (string)WithName(flyout, name).Attribute("AutomationProperties.AutomationId"), name);
            }

            Assert.AreEqual("Button_TextExpander_PromptCancel", (string)WithUid(flyout, "TextExpander_PromptFlyout_Cancel").Attribute("AutomationProperties.AutomationId"));
        }

        [TestMethod]
        public void PromptWindowIsPlacedAgainstTheTokenWithinTheWindow()
        {
            // Uses standard WinUI Flyout placement constrained to the root bounds (just like ClipboardFlyout),
            // without reflecting private ContentDialog template parts.
            string code = EditorPageSources();
            string show = Member(code, "private void ShowPromptFlyout(");
            StringAssert.Contains(show, "_replacementEditor.BoundsForRange(session.ReplaceStart, session.ReplaceEnd)");
            StringAssert.Contains(show, "FlyoutPlacementMode.BottomEdgeAlignedLeft");
            Assert.IsFalse(code.Contains("TextExpanderPromptPlacement", StringComparison.Ordinal));
            Assert.IsFalse(code.Contains("DialogSpace", StringComparison.Ordinal));
            StringAssert.Contains(Member(Text(ReplacementEditor), "public Rect? BoundsForRange("), "view.Padding.Top - view.VerticalOffset");
        }

        [TestMethod]
        public void BoundarySettingIsBoundToTheGlobalOption()
        {
            XElement toggle = WithUid(Xml(SettingsPage), "TextExpander_RequireWordBoundary").Descendants().Single(element => element.Name.LocalName == "ToggleSwitch");
            Assert.AreEqual("{x:Bind ViewModel.RequireWordBoundary, Mode=TwoWay}", (string)toggle.Attribute("IsOn"));
            Assert.AreEqual("Toggle_TextExpander_RequireWordBoundary", (string)toggle.Attribute("AutomationProperties.AutomationId"));
        }

        [TestMethod]
        public void TheSnippetFolderFlyoutSaysWhereSnippetsAreSavedAndClosesBeforeItsActions()
        {
            XElement button = WithName(Xml(EditorPage), "SnippetFolderButton");
            Assert.AreEqual("{x:Bind ViewModel.CanEditSnippets}", (string)button.Attribute("IsEnabled"));
            Assert.AreEqual("{x:Bind ViewModel.SnippetFolderLabel, Mode=OneWay}", (string)button.Attribute("AutomationProperties.Name"));
            Assert.AreEqual("{StaticResource SubtleDropDownButtonStyle}", (string)button.Attribute("Style"));
            Assert.IsNull(button.Attribute("Background"));
            Assert.IsNull(button.Attribute("BorderBrush"));

            XElement flyout = WithName(button, "SnippetFolderFlyout");
            Assert.IsTrue(flyout.Descendants().Any(element => (string)element.Attribute("Text") == "{x:Bind ViewModel.SnippetFolderLabel, Mode=OneWay}"));

            // FL4: within WinUI's 456 px for a flyout with its padding; the advice on other PCs has its own region, between
            // the file's own actions and the two that change the file.
            Assert.AreEqual("422", (string)flyout.Elements().Single().Attribute("Width"));
            XElement advice = WithName(flyout, "SnippetsSyncAdvice");
            Assert.IsTrue(advice.Descendants().Any(element => (string)element.Attribute("Text") == "{x:Bind ViewModel.SyncHeading, Mode=OneWay}"));
            WithName(advice, "SyncStepList");
            Assert.IsTrue(advice.ElementsBeforeSelf().Any(element => element.Descendants().Any(child => (string)child.Attribute("Click") == "ReloadSnippets_Click")));
            Assert.IsTrue(advice.ElementsAfterSelf().Any(element => element.Descendants().Any(child => (string)child.Attribute("Click") == "UseSnippetsFile_Click")));

            // The path is one middle-trimmed line; the tooltip and screen readers get all of it.
            XElement path = WithName(flyout, "SnippetFolderPath");
            Assert.AreEqual("{x:Bind ViewModel.SnippetsFileDisplayPath, Mode=OneWay}", (string)path.Attribute("Text"));
            Assert.AreEqual("{x:Bind ViewModel.SnippetsFilePath, Mode=OneWay}", (string)path.Attribute("ToolTipService.ToolTip"));
            Assert.AreEqual("{x:Bind ViewModel.SnippetsFilePath, Mode=OneWay}", (string)path.Attribute("AutomationProperties.Name"));
            Assert.AreEqual("{x:Bind ViewModel.CanAddSnippets, Mode=OneWay}", (string)flyout.Descendants().Single(element => (string)element.Attribute("Click") == "MoveSnippets_Click").Attribute("IsEnabled"), "Only a loaded file can be moved.");
            CollectionAssert.AreEqual(
                SnippetFolderButtons,
                flyout.Descendants().Where(element => element.Name.LocalName == "Button").Select(element => (string)element.Attribute("AutomationProperties.AutomationId")).ToArray());
            Assert.AreEqual("OpenSnippetsFile_Click", (string)WithUid(flyout, "TextExpander_SnippetFile_OpenButton").Attribute("Click"));

            // The steps are a numbered list for screen readers too ("1 of 2"), each with its button's name bold.
            string code = Text(EditorPageStorage);
            string steps = Member(code, "private void ShowSyncAdvice(");
            StringAssert.Contains(steps, "AutomationProperties.SetAutomationControlType(text, AutomationControlType.ListItem);");
            StringAssert.Contains(steps, "AutomationProperties.SetPositionInSet(text, i + 1);");
            StringAssert.Contains(steps, "AutomationProperties.SetSizeOfSet(text, steps.Count);");
            StringAssert.Contains(steps, "FontWeight = FontWeights.SemiBold");

            // Move snippets to… saves through Windows' Save dialog, asking about a file that has snippets with Cancel the
            // default; Use a snippets file… opens one and offers another when it isn't a snippets file.
            string move = Member(code, "private async void MoveSnippets_Click(");
            StringAssert.Contains(move, "new FileSavePicker(");
            StringAssert.Contains(move, "ViewModel.SnippetsPickerFolder");
            StringAssert.Contains(move, "ViewModel.FileHasSnippets(path)");
            StringAssert.Contains(move, "ViewModel.MoveSnippetsTo(path, choice, out string status)");
            StringAssert.Contains(move, "if (status != null)", "Moving onto the database in use changes nothing, so it keeps the status bar.");
            StringAssert.Contains(Member(code, "private async Task<TextExpanderFileConflictChoice?> ConfirmFileHasSnippetsAsync("), "DefaultButton = ContentDialogButton.Close");
            string use = Member(code, "private async void UseSnippetsFile_Click(");
            StringAssert.Contains(use, "new FileOpenPicker(");
            StringAssert.Contains(use, "ViewModel.UseSnippetsFile(path)");
            StringAssert.Contains(use, "UseSnippetsOutcome.NotSnippetsFile");
            StringAssert.Contains(use, "TextExpander_SnippetFile_ChooseDifferent");
            StringAssert.Contains(use, "await ShowStorageErrorAsync(result.Error);", "Only a file that isn't a snippets file offers another; other errors show the error dialog.");

            // The picker, a text editor or a reload takes over from the flyout.
            foreach (string handler in new[] { "private async void MoveSnippets_Click(", "private async void UseSnippetsFile_Click(", "private async void OpenSnippetsFile_Click(", "private void ReloadSnippets_Click(" })
            {
                StringAssert.Contains(Member(code, handler), "SnippetFolderFlyout.Hide();", handler);
            }
        }

        [TestMethod]
        public void CursorMenuExplainsItsDisabledStateAndTracksTheReplacement()
        {
            XDocument page = Xml(EditorPage);
            XElement style = page.Descendants().Single(element => (string)element.Attribute(XName.Get("Key", Name.NamespaceName)) == "UnavailableCursorItemStyle");
            Assert.AreEqual("MenuFlyoutItem", (string)style.Attribute("TargetType"));
            XElement label = style.Descendants().Single(element => (string)element.Attribute("Text") == "{TemplateBinding Text}");
            Assert.AreEqual("{ThemeResource TextFillColorDisabledBrush}", (string)label.Attribute("Foreground"));
            WithUid(style, "TextExpander_Variable_Cursor_OnlyOne");

            string code = EditorPageSources();
            string update = Member(code, "private void UpdateCursorVariableMenu(");
            StringAssert.Contains(update, "TextExpanderTokenText.CanInsertVariable(replacement, variable.Token)");
            StringAssert.Contains(update, "item.IsEnabled = available;");
            StringAssert.Contains(update, "AutomationProperties.SetName(item, variable.Name);");
            StringAssert.Contains(update, "AutomationProperties.SetHelpText(item,");
            StringAssert.Contains(Member(code, "private void Validate("), "UpdateCursorVariableMenu(replacement);");
            StringAssert.Contains(Member(code, "private void RefreshVariableMenu("), "UpdateCursorVariableMenu(");

            string insert = Member(Text(ReplacementEditor), "public void InsertVariableAt(");
            Assert.IsTrue(insert.IndexOf("OnContentChanged();", StringComparison.Ordinal) < insert.IndexOf("TextExpanderTokenText.PlanInsert(", StringComparison.Ordinal), "Insertion checks the latest text, even after the menu opened.");
            StringAssert.Contains(insert, "is { } insertion", "An unavailable insertion plan cannot replace any user text.");
        }

        [TestMethod]
        public void EveryTextThePagesShowHasAnEnglishResource()
        {
            Dictionary<string, string> editor = AssertResources(EditorPage, EditorResources, EditorKeys);
            AssertResources(SettingsPage, SettingsResources, SettingsKeys);

            // The code formats these with the settings file path, so they must keep their single slot.
            foreach (string key in new[] { "TextExpander_SnippetFolder_SettingsCommittedAfterError", "TextExpander_SnippetFolder_SettingsStateUncertain" })
            {
                StringAssert.Contains(editor[key], "{0}", key);
                Assert.IsFalse(editor[key].Contains("{1}", StringComparison.Ordinal), key);
            }

            StringAssert.Contains(editor["TextExpander_SnippetFile_MovedButSettingsFailed"], "{0}");
            StringAssert.Contains(editor["TextExpander_SnippetFile_MovedButSettingsFailed"], "{1}");
            StringAssert.Contains(editor["TextExpander_SnippetFile_MovedBackedUpButSettingsFailed"], "{0}");
            StringAssert.Contains(editor["TextExpander_SnippetFile_MovedBackedUpButSettingsFailed"], "{1}");
            StringAssert.Contains(editor["TextExpander_SnippetFile_MovedBackedUpButSettingsFailed"], "{2}");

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
        public void SnippetRevisionChangesInvalidateTheEditorAndCloseItsPromptWindow()
        {
            string code = Text(EditorPageCode);
            const string revisionBranch = "else if (e.PropertyName == nameof(TextExpanderViewModel.SnippetRevision)";
            int start = code.IndexOf(revisionBranch, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "The page must listen for snippet-source revision changes.");
            int end = code.IndexOf("};", start, StringComparison.Ordinal);
            Assert.IsTrue(end > start);
            string branch = code[start..end];

            StringAssert.Contains(branch, "_editingRevision != ViewModel.SnippetRevision");
            StringAssert.Contains(branch, "CancelPromptEdit();");
            StringAssert.Contains(branch, "CancelClipboardEdit();");
            StringAssert.Contains(branch, "Validate();");

            // Only an existing snippet's ID can name another entry after a reload. A new snippet (New snippet,
            // Duplicate or a starter) is checked against the reloaded file, so a sync, or a save's own conflict
            // reload, must not turn its Save off for good.
            StringAssert.Contains(Text(EditorPageDialog), "if (_isSnippetDialogOpen && _editingId.HasValue && _editingRevision != ViewModel.SnippetRevision)");
        }

        [TestMethod]
        public void AReloadClosesAnOpenRowMenu()
        {
            // An open More options menu would act on a row from before the reload, or on another row once the
            // list reuses its element.
            XElement menu = RowTemplate().Descendants().Single(element => element.Name.LocalName == "MenuFlyout");
            Assert.AreEqual("RowMenu_Opening", (string)menu.Attribute("Opening"));
            Assert.AreEqual("RowMenu_Closed", (string)menu.Attribute("Closed"));

            string code = Text(EditorPageCode);
            StringAssert.Contains(code, "_rowMenu = (MenuFlyout)sender;");
            StringAssert.Contains(code, "_rowMenu?.Hide();");
            StringAssert.Contains(Member(code, "private void RowMenu_Closed("), "_rowMenu = null;");
        }

        [TestMethod]
        public void TheKeyboardReachesARowsMenuAndItsShortcutsActOnTheFocusedRow()
        {
            // Tab doesn't stop on a row's More options button, so Shift+F10, the Menu key and a right-click open its
            // menu, and Delete and Ctrl+D do what its Delete and Duplicate do, Delete still asking first (F4).
            XElement list = SnippetList();
            Assert.AreEqual("SnippetList_ContextRequested", (string)list.Attribute("ContextRequested"));
            Assert.AreEqual("Hidden", (string)list.Attribute("KeyboardAcceleratorPlacementMode"), "No tooltip over the list.");
            XElement[] shortcuts = list.Elements().Single(element => element.Name.LocalName == "ListView.KeyboardAccelerators").Elements().ToArray();
            CollectionAssert.AreEqual(RowShortcutKeys, shortcuts.Select(shortcut => (string)shortcut.Attribute("Key")).ToArray());
            CollectionAssert.AreEqual(RowShortcutModifiers, shortcuts.Select(shortcut => (string)shortcut.Attribute("Modifiers")).ToArray());
            CollectionAssert.AreEqual(RowShortcutHandlers, shortcuts.Select(shortcut => (string)shortcut.Attribute("Invoked")).ToArray());
            Assert.IsTrue(shortcuts.All(shortcut => (string)shortcut.Attribute("ScopeOwner") == "{x:Bind SnippetList}"), "Only while the focus is in the list.");
            Assert.AreEqual("MoreOptionsButton", (string)WithUid(RowTemplate(), "TextExpander_MoreOptions").Attribute(Name));

            string code = Text(EditorPageCode);
            StringAssert.Contains(code, "FindName(\"MoreOptionsButton\")");
            StringAssert.Contains(Member(code, "private void SnippetList_ContextRequested("), "MoreOptionsButton(row.Container) is not { Flyout: FlyoutBase menu } button");
            StringAssert.Contains(Member(code, "private async void DeleteShortcut_Invoked("), "await DeleteSnippetAsync(row.Snippet);");
            StringAssert.Contains(Member(code, "private async void DuplicateShortcut_Invoked("), "await DuplicateSnippetAsync(row.Snippet);");
            StringAssert.Contains(Member(code, "private async Task DeleteSnippetAsync("), "await confirm.ShowAsync()");

            // The menu shows the keys beside what they do.
            Dictionary<string, string> values = Xml(EditorResources).Descendants("data").ToDictionary(element => (string)element.Attribute("name"), element => element.Element("value").Value);
            Assert.AreEqual("Delete", values["TextExpander_DeleteSnippet.KeyboardAcceleratorTextOverride"]);
            Assert.AreEqual("Ctrl+D", values["TextExpander_DuplicateSnippet.KeyboardAcceleratorTextOverride"]);
        }

        [TestMethod]
        public void TheFocusGoesToTheRowASaveOrADeleteLeaves()
        {
            // After a dialog the focus went back to the row it left, which the list may have reused for another snippet or
            // for none: a row with no name and no size (F3). Now it's the saved row, or the next one after a delete.
            string code = EditorPageSources();
            string focus = Member(code, "private void FocusRowWhenShown(");
            StringAssert.Contains(focus, "SnippetList.ScrollIntoView(snippet);");
            StringAssert.Contains(focus, "SnippetList.ContainerFromItem(snippet) is ListViewItem row");
            StringAssert.Contains(focus, "row.Focus(FocusState.Keyboard);");
            StringAssert.Contains(focus, "AddSnippetButton.Focus(FocusState.Keyboard);");
            StringAssert.Contains(Member(code, "private async Task ShowSnippetDialogAsync("), "if (row.Id == saved)");
            StringAssert.Contains(Member(code, "private async Task DeleteSnippetAsync("), "rows[Math.Clamp(place, 0, rows.Count - 1)]");
            Assert.AreEqual("AddSnippetButton", (string)Xml(EditorPage).Descendants().Single(element => (string)element.Attribute("AutomationProperties.AutomationId") == "Button_TextExpander_AddSnippet").Attribute(Name));
        }

        [TestMethod]
        public void ProblemsAndFileErrorsAreAnnouncedAndDescribeTheTrigger()
        {
            XDocument page = Xml(EditorPage);
            Assert.AreEqual("{x:Bind SnippetProblem, Mode=OneWay}", (string)WithName(page, "TriggerBox").Attribute("AutomationProperties.FullDescription"));
            Assert.AreEqual("{x:Bind SnippetProblem, Mode=OneWay}", (string)WithName(page, "SnippetProblemBar").Attribute("Message"));
            XElement errorBar = WithName(page, "SnippetErrorBar");
            Assert.AreEqual("{x:Bind ViewModel.SnippetErrorTitle, Mode=OneWay}", (string)errorBar.Attribute("Title"));
            Assert.AreEqual("{x:Bind ViewModel.SnippetError, Mode=OneWay}", (string)errorBar.Attribute("Message"));
            Assert.AreEqual("{x:Bind ViewModel.HasSnippetMessage, Mode=OneWay}", (string)errorBar.Attribute("IsOpen"));
            Assert.AreEqual("{x:Bind ViewModel.HasSnippetMessage, Mode=OneWay}", (string)errorBar.Attribute("Visibility"));

            // Retry, and for a snippets file that's missing or can't be reached, another file without waiting.
            XElement[] actions = errorBar.Descendants().Where(element => element.Name.LocalName == "Button").ToArray();
            CollectionAssert.AreEqual(ErrorBarHandlers, actions.Select(button => (string)button.Attribute("Click")).ToArray());
            Assert.AreEqual("{x:Bind ViewModel.IsSnippetsFileUnavailable, Mode=OneWay}", (string)actions[1].Attribute("Visibility"));
            Assert.IsTrue(errorBar.Descendants().Any(element => (string)element.Attribute("Text") == "{x:Bind ViewModel.SnippetsFileDisplayPath, Mode=OneWay}" && (string)element.Attribute("Visibility") == "{x:Bind ViewModel.IsSnippetsFileMissing, Mode=OneWay}"), "The bar names the file it can't find.");

            // An InfoBar announces itself as it opens only if it already has an automation peer, and never a new
            // message while it's open, so the first problem, a different one and a failed Retry weren't announced.
            string code = EditorPageSources();
            StringAssert.Contains(code, "FrameworkElementAutomationPeer.CreatePeerForElement(SnippetProblemBar);");
            StringAssert.Contains(code, "FrameworkElementAutomationPeer.CreatePeerForElement(SnippetErrorBar);");
            StringAssert.Contains(Member(code, "public string SnippetProblem"), "Announce(SnippetProblemBar, value,");
            string reload = Member(code, "private void ReloadSnippets_Click(");
            StringAssert.Contains(reload, "ViewModel.HasSnippetMessage");
            StringAssert.Contains(reload, "Announce(SnippetErrorBar, ViewModel.SnippetError,");
        }

        [TestMethod]
        public void TheSnippetDialogsContentFitsInsideItsFrame()
        {
            // The content was 2 pixels wider than the dialog leaves inside its border and padding, which cut off the right
            // edge of Insert variable, Replacement and the preview (F10).
            XElement dialog = WithName(Xml(EditorPage), "SnippetDialog");
            XElement maxWidth = dialog.Descendants().Single(element => (string)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ContentDialogMaxWidth");
            Assert.AreEqual(TextExpanderSnippetDialogSize.MaxWidth, double.Parse(maxWidth.Value, CultureInfo.InvariantCulture));
            Assert.AreEqual(758, TextExpanderSnippetDialogSize.MaxContentWidth);
            Assert.AreEqual(758, TextExpanderSnippetDialogSize.ContentWidth(1920));
            Assert.AreEqual(504, TextExpanderSnippetDialogSize.ContentWidth(600));
            Assert.AreEqual(320, TextExpanderSnippetDialogSize.ContentWidth(300));
            StringAssert.Contains(Member(Text(EditorPageDialog), "private void FitSnippetDialog("), "TextExpanderSnippetDialogSize.ContentWidth(XamlRoot.Size.Width)");

            // The trigger box wraps, so its placeholder isn't cut off with 200% text, nor a long trigger.
            Assert.AreEqual("Wrap", (string)WithName(dialog, "TriggerBox").Attribute("TextWrapping"));
        }

        [TestMethod]
        public void EnterOnThePromptWindowsCancelButtonCancels()
        {
            // The flyout took Enter from every control in it, so Enter on the button that closes it without
            // saving saved the question instead.
            string handler = Member(Text(EditorPageFlyouts), "private void PromptFlyoutContent_PreviewKeyDown(");
            StringAssert.Contains(handler, "VirtualKey.Enter && e.OriginalSource is not Button");
        }

        [TestMethod]
        public void ClosingTheWindowWithAnEditedSnippetAsksToDiscardItFirst()
        {
            // The snippet dialog covers only the window's content, so the title bar's close button and Alt+F4
            // closed the window and lost the draft without asking.
            string app = Text(EditorApp);
            StringAssert.Contains(app, "AppWindow.Closing +=");
            StringAssert.Contains(app, "page.AskToDiscardBeforeClosing()");

            string code = Text(EditorPageDialog);
            StringAssert.Contains(code, "args.Cancel = AskToDiscardChanges();");
            StringAssert.Contains(Member(code, "internal bool AskToDiscardBeforeClosing("), "_isSnippetDialogOpen && AskToDiscardChanges()");
            StringAssert.Contains(Member(code, "private void KeepEditing_Click("), "_closeWindowOnDiscard = false;");
            StringAssert.Contains(Member(code, "private void DiscardChanges_Click("), "App.EditorWindow?.Close();");
        }

        [TestMethod]
        public void DialogsAndPickersShareAReentrancyGuardAndBlockShortcutsWhileOpen()
        {
            string code = EditorPageSources();
            string gate = Member(code, "private async Task RunExclusiveDialogAsync(");
            StringAssert.Contains(gate, "_isDialogOrPickerOpen");
            StringAssert.Contains(gate, "_isDialogOrPickerOpen = true;");
            StringAssert.Contains(gate, "_isDialogOrPickerOpen = false;");

            foreach (string gatedFlow in new[]
            {
                "private async Task ShowSnippetDialogAsync(",
                "private async Task DeleteSnippetAsync(",
                "private async void MoveSnippets_Click(",
                "private async void UseSnippetsFile_Click(",
                "private async void OpenSnippetsFile_Click(",
            })
            {
                StringAssert.Contains(Member(code, gatedFlow), "RunExclusiveDialogAsync(", gatedFlow);
            }

            foreach (string guardedEntry in new[]
            {
                "private async void AddSnippet_Click(",
                "private async void SnippetList_ItemClick(",
                "private async void DeleteShortcut_Invoked(",
                "private async void DuplicateShortcut_Invoked(",
                "private void SearchShortcut_Invoked(",
            })
            {
                StringAssert.Contains(Member(code, guardedEntry), "_isDialogOrPickerOpen", guardedEntry);
            }
        }

        [TestMethod]
        public void EditorCopiesAndLoadsPowerToysTextExpanderIcon()
        {
            XDocument project = Xml(EditorProject);
            XElement iconContent = project.Descendants().Single(element => element.Name.LocalName == "Content" && (string)element.Attribute("Include") == @"..\TextExpander\app.ico");
            Assert.AreEqual("PowerToys.TextExpander.ico", iconContent.Elements().Single(element => element.Name.LocalName == "Link").Value);
            Assert.AreEqual("PreserveNewest", iconContent.Elements().Single(element => element.Name.LocalName == "CopyToOutputDirectory").Value);

            string app = Text(EditorApp);
            string page = EditorPageSources();
            StringAssert.Contains(app, "\"PowerToys.TextExpander.ico\"");
            StringAssert.Contains(page, "\"PowerToys.TextExpander.ico\"");
            Assert.IsFalse(app.Contains("\"app.ico\"", StringComparison.Ordinal));
            Assert.IsFalse(page.Contains("\"app.ico\"", StringComparison.Ordinal));
        }

        [TestMethod]
        public void PageLifecycleUnsubscribesXamlRootAndClearsClosedWindow()
        {
            string page = Text(EditorPageCode);
            StringAssert.Contains(page, "_xamlRoot.Changed += XamlRoot_Changed;");
            StringAssert.Contains(page, "_xamlRoot.Changed -= XamlRoot_Changed;");

            string app = Text(EditorApp);
            StringAssert.Contains(app, "EditorWindow = null;");
            StringAssert.Contains(app, "_window = null;");
        }

        private static XElement RowTemplate()
            => SnippetList().Descendants().Single(element => element.Name.LocalName == "DataTemplate").Elements().Single();

        /// <summary>Gets a member of the page's code, from <paramref name="signature"/> to its closing brace.</summary>
        private static string Member(string code, string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, signature);
            int end = code.IndexOf("\n        }", start, StringComparison.Ordinal);
            Assert.IsTrue(end > start, signature);
            return code[start..end];
        }

        /// <summary>Checks that every x:Uid on the page and each of the keys has English text, and returns that text by name.</summary>
        private static Dictionary<string, string> AssertResources(string page, string resources, string[] keys)
        {
            Dictionary<string, string> values = Xml(resources).Descendants("data")
                .ToDictionary(element => (string)element.Attribute("name"), element => element.Element("value").Value);
            foreach (string uid in Xml(page).Descendants().Attributes(Uid).Select(attribute => attribute.Value))
            {
                Assert.IsTrue(values.Keys.Any(name => name.StartsWith(uid + ".", StringComparison.Ordinal)), $"x:Uid {uid} has no resources.");
            }

            foreach (string key in keys)
            {
                Assert.IsTrue(values.ContainsKey(key), key);
            }

            return values;
        }
    }
}
