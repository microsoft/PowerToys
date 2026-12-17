// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesEditor.Controls;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class MainPageAndWindowAccessibilityTests
    {
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        [TestMethod]
        [TestCategory("Editor.Accessibility")]
        public void WorkspaceCard_AutomationPeer_ImplementsInvokeProvider()
        {
            Assert.AreEqual(typeof(SettingsCard), typeof(WorkspaceCard).BaseType);

            MethodInfo peerMethod = typeof(WorkspaceCard).GetMethod(
                "OnCreateAutomationPeer",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(peerMethod);
            Assert.AreEqual(typeof(WorkspaceCard), peerMethod.DeclaringType);

            Type peerType = typeof(WorkspaceCard).GetNestedType("WorkspaceCardAutomationPeer", BindingFlags.NonPublic);
            Assert.IsNotNull(peerType);
            Assert.AreEqual(typeof(SettingsCardAutomationPeer), peerType.BaseType);
            Assert.IsTrue(typeof(IInvokeProvider).IsAssignableFrom(peerType));
        }

        [TestMethod]
        [TestCategory("Editor.Accessibility")]
        public void MainPage_WorkspaceCardTemplate_UsesUniqueNameAutomationIdCardInvokedAndMoreMenu()
        {
            XDocument doc = ReadXml("MainPage.xaml");
            Assert.AreEqual("Main", (string)doc.Root?.Attribute("AutomationProperties.LandmarkType"));

            XElement emptyState = doc.Descendants().Single(e => (string)e.Attribute(XamlNs + "Name") == "EmptyStateText");
            Assert.IsNull(emptyState.Attribute("Grid.Row"));

            XElement card = doc.Descendants().Single(e => e.Name.LocalName == "WorkspaceCard");
            Assert.AreEqual("{x:Bind Name, Mode=OneWay}", (string)card.Attribute("AutomationProperties.AutomationId"));
            Assert.AreEqual("{x:Bind Name, Mode=OneWay}", (string)card.Attribute("AutomationProperties.Name"));
            Assert.AreEqual("WorkspaceCardClicked", (string)card.Attribute("CardInvoked"));
            Assert.AreEqual("True", (string)card.Attribute("IsClickEnabled"));
            Assert.IsFalse(doc.Descendants().Any(e => (string)e.Attribute("AutomationProperties.AutomationId") == "WorkspaceItem"));

            XElement launchButton = card.Descendants().Single(e => (string)e.Attribute(XamlNs + "Uid") == "LaunchBtn");
            Assert.AreEqual("{x:Bind}", (string)launchButton.Attribute("Tag"));

            XElement moreButton = card.Descendants().Single(e => (string)e.Attribute("AutomationProperties.AutomationId") == "MoreButton");
            XElement editItem = moreButton.Descendants().Single(e => (string)e.Attribute("AutomationProperties.AutomationId") == "EditWorkspaceMenuItem");
            XElement deleteItem = moreButton.Descendants().Single(e => (string)e.Attribute("AutomationProperties.AutomationId") == "DeleteWorkspaceMenuItem");
            Assert.AreEqual("EditMenuItem_Click", (string)editItem.Attribute("Click"));
            Assert.AreEqual("{x:Bind}", (string)editItem.Attribute("Tag"));
            Assert.AreEqual("DeleteMenuItem_Click", (string)deleteItem.Attribute("Click"));
            Assert.AreEqual("{x:Bind}", (string)deleteItem.Attribute("Tag"));
        }

        [TestMethod]
        [TestCategory("Editor.Accessibility")]
        public void MainWindow_SearchBox_HasLiveFilterContractCtrlFAcceleratorAndSearchTextBoxStyle()
        {
            XDocument doc = ReadXml("MainWindow.xaml");

            XElement titleBar = doc.Descendants().Single(e => (string)e.Attribute(XamlNs + "Name") == "AppTitleBar");
            Assert.AreEqual("AppTitleBar_Loaded", (string)titleBar.Attribute("Loaded"));

            XElement searchBox = doc.Descendants().Single(e => (string)e.Attribute(XamlNs + "Name") == "SearchBox");
            Assert.AreEqual("Search", (string)searchBox.Attribute("AutomationProperties.LandmarkType"));
            Assert.AreEqual("SearchBox_TextChanged", (string)searchBox.Attribute("TextChanged"));
            Assert.AreEqual("SearchBox_QuerySubmitted", (string)searchBox.Attribute("QuerySubmitted"));
            Assert.AreEqual("SearchBox_PreviewKeyDown", (string)searchBox.Attribute("PreviewKeyDown"));
            Assert.IsNull(searchBox.Attribute("SuggestionChosen"));
            Assert.IsNull(searchBox.Attribute("TextMemberPath"));
            Assert.IsFalse(searchBox.Descendants().Any(e => e.Name.LocalName == "AutoSuggestBox.ItemTemplate"));

            XElement style = searchBox.Descendants().Single(e => e.Name.LocalName == "Style");
            Assert.AreEqual("{StaticResource AutoSuggestBoxTextBoxStyle}", (string)style.Attribute("BasedOn"));
            XElement setter = style.Descendants().Single(e => e.Name.LocalName == "Setter");
            Assert.AreEqual("AutomationProperties.AutomationId", (string)setter.Attribute("Property"));
            Assert.AreEqual("SearchTextBox", (string)setter.Attribute("Value"));

            XElement accelerator = searchBox.Descendants().Single(e => e.Name.LocalName == "KeyboardAccelerator");
            Assert.AreEqual("F", (string)accelerator.Attribute("Key"));
            Assert.AreEqual("Control", (string)accelerator.Attribute("Modifiers"));
            Assert.AreEqual("SearchBox_FindInvoked", (string)accelerator.Attribute("Invoked"));
        }

        [TestMethod]
        [TestCategory("Editor.Accessibility")]
        public void WorkspacesEditorPage_HasMainLandmarkAndMonitorHeaderHeadingLevel()
        {
            XDocument doc = ReadXml("WorkspacesEditorPage.xaml");
            Assert.AreEqual("Main", (string)doc.Root?.Attribute("AutomationProperties.LandmarkType"));

            XElement headerTemplate = doc.Descendants().Single(e =>
                e.Name.LocalName == "DataTemplate" &&
                (string)e.Attribute(XamlNs + "Key") == "headerTemplate");
            XElement monitorHeading = headerTemplate.Descendants().Single(e => e.Name.LocalName == "TextBlock");
            Assert.AreEqual("Level2", (string)monitorHeading.Attribute("AutomationProperties.HeadingLevel"));
        }

        [TestMethod]
        [TestCategory("Editor.Accessibility")]
        public void Resources_HasValidSearchBoxAutomationNameAndConsistentDeleteWording()
        {
            XDocument resw = ReadXml("Resources.resw");

            Assert.AreEqual("Search workspaces", GetReswValue(resw, "SearchBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"));
            Assert.AreEqual("Delete", GetReswValue(resw, "Delete"));
            Assert.AreEqual("Delete", GetReswValue(resw, "DeleteFlyoutItem.Text"));
            Assert.AreEqual("Remove", GetReswValue(resw, "RemoveFlyoutItem.Text"));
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
