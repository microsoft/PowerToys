// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class EditorXamlContractTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        private static readonly string[] ExpectedSortItemUids = ["SortLastLaunchedItem", "SortCreatedItem", "SortNameItem"];

        [TestMethod]
        public void MainPage_SortControl_IsLabeledComboBoxWithExpectedItems()
        {
            var doc = ReadXml("MainPage.xaml");
            var resw = ReadXml("Resources.resw");

            var sortCombo = doc.Descendants().Single(e =>
                e.Name.LocalName == "ComboBox" &&
                (string)e.Attribute("AutomationProperties.AutomationId") == "WorkspaceSortComboBox");
            var items = sortCombo.Elements().Where(e => e.Name.LocalName == "ComboBoxItem").ToList();
            Assert.AreEqual(3, items.Count);
            CollectionAssert.AreEqual(
                ExpectedSortItemUids,
                items.Select(i => (string)i.Attribute(Xaml + "Uid")).ToArray());

            Assert.AreEqual("Last launched", GetReswValue(resw, "SortLastLaunchedItem.Content"));
            Assert.AreEqual("Created", GetReswValue(resw, "SortCreatedItem.Content"));
            Assert.AreEqual("Name", GetReswValue(resw, "SortNameItem.Content"));
            Assert.AreEqual("Sort by", GetReswValue(resw, "SortByLabel.Text"));
        }

        [TestMethod]
        public void AccentButtons_DoNotHardcodeTextOnAccentForeground()
        {
            var editorDoc = ReadXml("WorkspacesEditorPage.xaml");
            var saveButton = editorDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "SaveButton");
            Assert.IsFalse(saveButton.Descendants().Any(e =>
                ((string)e.Attribute("Foreground"))?.Contains("TextOnAccentFillColorPrimaryBrush", StringComparison.Ordinal) == true));

            var mainDoc = ReadXml("MainPage.xaml");
            var createButton = mainDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "NewProjectButton");
            Assert.IsFalse(createButton.Descendants().Any(e =>
                ((string)e.Attribute("Foreground"))?.Contains("TextOnAccentFillColorPrimaryBrush", StringComparison.Ordinal) == true));
        }

        [TestMethod]
        public void EditorPage_EditNameTextBox_StretchesWithVisibleHeaderAndPlaceholder()
        {
            var doc = ReadXml("WorkspacesEditorPage.xaml");
            var resw = ReadXml("Resources.resw");

            var editName = doc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "EditNameTextBox");
            Assert.AreEqual("EditNameTextBox", (string)editName.Attribute("AutomationProperties.AutomationId"));
            Assert.AreEqual("Stretch", (string)editName.Attribute("HorizontalAlignment"));
            Assert.IsNull(editName.Attribute("Width"));

            Assert.AreEqual("Workspace name", GetReswValue(resw, "EditNameTextBox.Header"));
            Assert.AreEqual("Workspace name", GetReswValue(resw, "EditNameTextBox.PlaceholderText"));
            Assert.AreEqual("Workspace name", GetReswValue(resw, "EditNameTextBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"));
        }

        [TestMethod]
        public void EditorPage_MissingAppWarningIcon_HasTooltipAndAccessibleName()
        {
            var doc = ReadXml("WorkspacesEditorPage.xaml");
            var resw = ReadXml("Resources.resw");

            var warningIcon = doc.Descendants().Single(e =>
                e.Name.LocalName == "FontIcon" &&
                (string)e.Attribute("Glyph") == "");
            Assert.AreEqual("Content", (string)warningIcon.Attribute("AutomationProperties.AccessibilityView"));
            StringAssert.Contains((string)warningIcon.Attribute("AutomationProperties.Name"), "NotFoundTooltip");
            StringAssert.Contains((string)warningIcon.Attribute("ToolTipService.ToolTip"), "NotFoundTooltip");
            Assert.AreEqual("The application cannot be found", GetReswValue(resw, "NotFoundTooltip"));
        }

        [TestMethod]
        public void EditorPage_LayoutAlignmentAndPinnedPreviewContractsHold()
        {
            var editorDoc = ReadXml("WorkspacesEditorPage.xaml");
            var windowDoc = ReadXml("MainWindow.xaml");

            var notifications = windowDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "WorkspaceNotifications");
            Assert.AreEqual("1000", (string)notifications.Attribute("MaxWidth"));

            var missingMonitorBar = editorDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Uid") == "WorkspaceMissingMonitor");
            Assert.AreEqual("1000", (string)missingMonitorBar.Attribute("MaxWidth"));

            var cliCard = editorDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Uid") == "CliArgsTextBox");
            Assert.AreEqual("Vertical", (string)cliCard.Attribute("ContentAlignment"));
            Assert.AreEqual("Stretch", (string)cliCard.Attribute("HorizontalContentAlignment"));

            var toggleBtn = editorDoc.Descendants().Single(e => (string)e.Attribute("AutomationProperties.AutomationId") == "ToggleApplicationInclusionButton");
            Assert.AreEqual("112", (string)toggleBtn.Attribute("MinWidth"));
            Assert.AreEqual("Stretch", (string)toggleBtn.Attribute("HorizontalAlignment"));

            var previewImage = editorDoc.Descendants().Single(e => (string)e.Attribute("AutomationProperties.AutomationId") == "WorkspacePreviewImage");
            var appList = editorDoc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "CapturedAppList");
            Assert.IsFalse(previewImage.Ancestors().Any(a => a.Name.LocalName == "ScrollViewer"), "Preview card must be pinned outside the app list ScrollViewer.");
            Assert.IsTrue(appList.Ancestors().Any(a => a.Name.LocalName == "ScrollViewer"), "CapturedAppList must scroll inside its own ScrollViewer.");
        }

        [TestMethod]
        public void SnapshotWindow_UsesCompactHeightAndPreservesButtons()
        {
            var doc = ReadXml("SnapshotWindow.xaml");
            var window = doc.Root;
            Assert.IsNotNull(window);
            Assert.IsTrue(int.Parse((string)window.Attribute("Height"), System.Globalization.CultureInfo.InvariantCulture) < 180);
            Assert.IsNotNull(doc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "SnapshotButton"));
            Assert.IsNotNull(doc.Descendants().Single(e => (string)e.Attribute(Xaml + "Name") == "CancelButton"));
        }

        private static XDocument ReadXml(string fileName) =>
            XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", fileName));

        private static string GetReswValue(XDocument resw, string key) =>
            resw.Descendants("data")
                .Single(e => (string)e.Attribute("name") == key)
                .Element("value")
                ?.Value;
    }
}
