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
    public sealed class WorkspacesEditorPageLayoutTests
    {
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        private static readonly string[] ExpectedMenuItemIds = ["RemoveApplicationMenuItem", "AddBackApplicationMenuItem"];

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void AppTemplate_HostsRemoveAndAddBackInExpanderMoreOptionsMenu()
        {
            XDocument doc = ReadXaml();
            XElement appTemplate = doc.Descendants()
                .Single(e => e.Name.LocalName == "DataTemplate" && (string)e.Attribute(XamlNs + "Key") == "appTemplate");

            XElement rowGrid = appTemplate.Elements().Single(e => e.Name.LocalName == "Grid");
            Assert.IsFalse(
                rowGrid.Elements().Any(e => e.Name.LocalName == "Grid.ColumnDefinitions"),
                "The app row must stay single-column so the expander spans the full row width.");

            XElement expander = rowGrid.Elements().Single(e => e.Name.LocalName == "SettingsExpander");
            Assert.AreEqual("Stretch", (string)expander.Attribute("HorizontalAlignment"));
            Assert.IsNull(
                expander.Attribute("IsEnabled"),
                "Disabling the expander would also disable the more options button, making Add back unreachable.");

            XElement button = expander.Elements()
                .Single(e => e.Name.LocalName == "Button" && (string)e.Attribute("AutomationProperties.AutomationId") == "AppMoreOptionsButton");
            Assert.AreEqual("{StaticResource SubtleButtonStyle}", (string)button.Attribute("Style"));

            XElement[] menuItems = button.Descendants().Where(e => e.Name.LocalName == "MenuFlyoutItem").ToArray();
            CollectionAssert.AreEquivalent(
                ExpectedMenuItemIds,
                menuItems.Select(e => (string)e.Attribute("AutomationProperties.AutomationId")).ToArray());
            Assert.IsTrue(menuItems.All(e => (string)e.Attribute("Click") == "DeleteButtonClicked"));
        }

        private static XDocument ReadXaml() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", "WorkspacesEditorPage.xaml"));
    }
}
