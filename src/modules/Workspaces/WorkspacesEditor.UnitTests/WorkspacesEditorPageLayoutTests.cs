// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using WorkspacesEditor.Views;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class WorkspacesEditorPageLayoutTests
    {
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void AppTemplate_UsesSingleColumnRowWithSiblingInclusionButtonAndSpacer()
        {
            XDocument doc = ReadXaml();
            XElement appTemplate = doc.Descendants()
                .Single(e => e.Name.LocalName == "DataTemplate" && (string)e.Attribute(XamlNs + "Key") == "appTemplate");

            XElement rowGrid = appTemplate.Elements().Single(e => e.Name.LocalName == "Grid");
            Assert.AreEqual("AppRowGrid", (string)rowGrid.Attribute(XamlNs + "Name"));
            Assert.IsFalse(
                rowGrid.Elements().Any(e => e.Name.LocalName == "Grid.ColumnDefinitions"),
                "AppRowGrid must remain single-column so SettingsExpander always spans the full row width.");

            XElement expander = rowGrid.Elements().Single(e => e.Name.LocalName == "SettingsExpander");
            Assert.AreEqual("Stretch", (string)expander.Attribute("HorizontalAlignment"));
            Assert.AreEqual("{x:Bind IsIncluded, Mode=OneWay}", (string)expander.Attribute("IsEnabled"));
            Assert.IsFalse(
                expander.Descendants().Any(e => (string)e.Attribute("AutomationProperties.AutomationId") == "AppMoreOptionsButton"),
                "App rows should use the direct Remove / Add back button instead of a three-dots menu.");

            XElement spacer = expander.Elements()
                .Single(e => e.Name.LocalName == "Border" && (string)e.Attribute(XamlNs + "Name") == "ToggleApplicationInclusionSpacer");
            Assert.AreEqual("False", (string)spacer.Attribute("IsHitTestVisible"));

            XElement descriptionText = expander.Descendants()
                .Single(e => e.Name.LocalName == "SettingsExpander.Description")
                .Elements().Single(e => e.Name.LocalName == "TextBlock");
            Assert.AreEqual("{x:Bind IsIncluded, Mode=OneWay, Converter={StaticResource BoolToOpacity}}", (string)descriptionText.Attribute("Opacity"));

            XElement headerIcon = expander.Descendants()
                .Single(e => e.Name.LocalName == "SettingsExpander.HeaderIcon")
                .Elements().Single(e => e.Name.LocalName == "ImageIcon");
            Assert.AreEqual("{x:Bind IsIncluded, Mode=OneWay, Converter={StaticResource BoolToOpacity}}", (string)headerIcon.Attribute("Opacity"));

            // Button must be a direct sibling declared before SettingsExpander with Canvas.ZIndex="1" so it stays
            // adjacent to the header in Tab/screen-reader order, renders/hit-tests over the header, and stays enabled when excluded.
            XElement[] children = rowGrid.Elements().ToArray();
            XElement button = children
                .Single(e => e.Name.LocalName == "Button" && (string)e.Attribute(XamlNs + "Name") == "ToggleApplicationInclusionButton");
            Assert.IsTrue(
                Array.IndexOf(children, button) < Array.IndexOf(children, expander),
                "ToggleApplicationInclusionButton must precede SettingsExpander so expanded settings do not precede it in navigation order.");
            Assert.AreEqual("1", (string)button.Attribute("Canvas.ZIndex"));
            Assert.IsNull(button.Attribute("Grid.Column"));
            Assert.AreEqual("Right", (string)button.Attribute("HorizontalAlignment"));
            Assert.AreEqual("Top", (string)button.Attribute("VerticalAlignment"));
            Assert.AreEqual("ToggleApplicationInclusionButton", (string)button.Attribute("AutomationProperties.AutomationId"));
            Assert.AreEqual("{x:Bind DeleteButtonContent, Mode=OneWay}", (string)button.Attribute("Content"));
            Assert.IsFalse(
                expander.Descendants().Any(e => (string)e.Attribute(XamlNs + "Name") == "ToggleApplicationInclusionButton"),
                "ToggleApplicationInclusionButton must not live inside SettingsExpander.");
        }

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void Application_DeleteButtonContent_SwitchesBetweenRemoveAndAddBack()
        {
            var project = TestHelpers.CreateProject("Test", 0, 0, "Notepad");
            var app = project.Applications[0];
            app.IsIncluded = true;

            Assert.AreEqual("Remove", app.DeleteButtonContent);
            Assert.AreEqual("Remove Notepad", app.DeleteButtonAccessibleName);

            app.IsIncluded = false;

            Assert.AreEqual("Add back", app.DeleteButtonContent);
            Assert.AreEqual("Add back Notepad", app.DeleteButtonAccessibleName);
        }

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void ShouldUpdateDimension_HandlesNaNAndSubPixelThreshold()
        {
            Assert.IsTrue(WorkspacesEditorPage.ShouldUpdateDimension(double.NaN, 112));
            Assert.IsTrue(WorkspacesEditorPage.ShouldUpdateDimension(112, 125));
            Assert.IsFalse(WorkspacesEditorPage.ShouldUpdateDimension(112, 112.4));
            Assert.IsFalse(WorkspacesEditorPage.ShouldUpdateDimension(double.NaN, 0));
            Assert.IsFalse(WorkspacesEditorPage.ShouldUpdateDimension(112, -5));
        }

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void TryCalculateToggleApplicationInclusionMargin_KeepsRightEdgeStableWhenButtonWidens()
        {
            var initialMargin = new Thickness(0, 18, 52, 0);

            // Remove button (112px) inside 1500px row with 38px chevron gutter -> origin X = 1350, Y = 29
            bool changedRemove = WorkspacesEditorPage.TryCalculateToggleApplicationInclusionMargin(
                rowGridWidth: 1500,
                spacerOrigin: new Point(1350, 29),
                spacerWidth: 112,
                currentMargin: initialMargin,
                out Thickness removeMargin);

            Assert.IsTrue(changedRemove);
            Assert.AreEqual(0, removeMargin.Left);
            Assert.AreEqual(29, removeMargin.Top);
            Assert.AreEqual(38, removeMargin.Right);
            Assert.AreEqual(0, removeMargin.Bottom);

            // Widening to Add back (125px) shifts spacer origin left by 13px (1337) while keeping right gutter 38px unchanged -> no margin churn
            bool changedAddBack = WorkspacesEditorPage.TryCalculateToggleApplicationInclusionMargin(
                rowGridWidth: 1500,
                spacerOrigin: new Point(1337, 29),
                spacerWidth: 125,
                currentMargin: removeMargin,
                out Thickness addBackMargin);

            Assert.IsFalse(changedAddBack);
            Assert.AreEqual(removeMargin, addBackMargin);
        }

        [TestMethod]
        [TestCategory("Editor.Layout")]
        public void TryCalculateToggleApplicationInclusionMargin_RejectsUnmeasuredAndClampsNegativeCoordinates()
        {
            var existing = new Thickness(0, 18, 52, 0);

            Assert.IsFalse(WorkspacesEditorPage.TryCalculateToggleApplicationInclusionMargin(0, new Point(100, 20), 80, existing, out _));
            Assert.IsFalse(WorkspacesEditorPage.TryCalculateToggleApplicationInclusionMargin(1000, new Point(100, 20), 0, existing, out _));

            bool clamped = WorkspacesEditorPage.TryCalculateToggleApplicationInclusionMargin(
                rowGridWidth: 100,
                spacerOrigin: new Point(80, -4),
                spacerWidth: 40,
                currentMargin: existing,
                out Thickness clampedMargin);

            Assert.IsTrue(clamped);
            Assert.AreEqual(0, clampedMargin.Top);
            Assert.AreEqual(0, clampedMargin.Right);
        }

        private static XDocument ReadXaml() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", "WorkspacesEditorPage.xaml"));
    }
}
