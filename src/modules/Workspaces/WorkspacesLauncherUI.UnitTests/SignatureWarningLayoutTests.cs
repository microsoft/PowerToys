// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WorkspacesLauncherUI.UnitTests
{
    [TestClass]
    public sealed class SignatureWarningLayoutTests
    {
        [DataTestMethod]
        [DataRow("SignatureWarningApp", "DisplayAppName")]
        [DataRow("SignatureWarningPath", "DisplayPath")]
        [DataRow("SignatureWarningArguments", "DisplayArguments")]
        [DataRow("SignatureWarningStatus", "DisplayStatus")]
        public void WarningAndAutomationUseEscapedRatherThanRawValues(string automationId, string property)
        {
            var field = ReadXaml().Descendants().Single(element => (string)element.Attribute("AutomationProperties.AutomationId") == automationId);
            StringAssert.Contains((string)field.Attribute("Text"), property);
            StringAssert.Contains((string)field.Attribute("AutomationProperties.Name"), property);
            Assert.AreEqual("Wrap", (string)field.Attribute("TextWrapping"));
            if (automationId != "SignatureWarningApp")
            {
                Assert.AreEqual("LeftToRight", (string)field.Attribute("FlowDirection"));
            }
        }

        [TestMethod]
        public void SafeChoiceIsEnabledAndRunRequiresExplicitClick()
        {
            var root = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var run = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "RunAnywayButton");
            var skip = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "SkipButton");
            Assert.AreEqual("False", (string)run.Attribute("IsEnabled"));
            Assert.AreEqual("RunAnyway_Click", (string)run.Attribute("Click"));
            Assert.AreEqual("Skip_Click", (string)skip.Attribute("Click"));
            Assert.IsNull(skip.Attribute("IsEnabled"));
            Assert.IsTrue(root.Descendants().Any(element => element.Name.LocalName == "ScrollViewer"));
            Assert.IsFalse(root.Descendants().Any(element => element.Name.LocalName == "TextBox"));
        }

        [TestMethod]
        public void RootContainerProvidesControlViewAutomationPeerAndSafeKeyboardContract()
        {
            var doc = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var rootPanel = doc.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "Root");

            Assert.AreEqual("SignatureWarningRootPanel", rootPanel.Name.LocalName);
            Assert.AreEqual("WorkspacesElevationWarning", (string)rootPanel.Attribute("AutomationProperties.AutomationId"));
            Assert.AreEqual("{Binding Title}", (string)rootPanel.Attribute("AutomationProperties.Name"));
            Assert.AreEqual("{Binding Explanation}", (string)rootPanel.Attribute("AutomationProperties.HelpText"));
            Assert.AreEqual("True", (string)rootPanel.Attribute("AutomationProperties.IsDialog"));
            Assert.AreEqual("Root_KeyDown", (string)rootPanel.Attribute("KeyDown"));

            Assert.IsFalse(doc.Descendants().Any(element =>
                element.Name.LocalName == "KeyboardAccelerator" &&
                (string)element.Attribute("Key") == "Enter"));

            var scrollViewer = doc.Descendants().Single(element => element.Name.LocalName == "ScrollViewer");
            Assert.AreEqual("True", (string)scrollViewer.Attribute("IsTabStop"));

            Assert.AreEqual(typeof(Grid), typeof(SignatureWarningRootPanel).BaseType);
            MethodInfo peerOverride = typeof(SignatureWarningRootPanel).GetMethod(
                "OnCreateAutomationPeer",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(peerOverride);
            Assert.AreEqual(typeof(SignatureWarningRootPanel), peerOverride.DeclaringType);
        }

        [TestMethod]
        public void DialogChromeUsesContentDialogBrushesWithoutOuterMarginSeam()
        {
            var root = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            Assert.IsFalse(root.Descendants().Any(element => element.Name.LocalName == "MicaBackdrop"));
            Assert.IsFalse(root.Descendants().Any(element => element.Name.LocalName == "TitleBar"));

            var rootPanel = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "Root");
            Assert.IsNull(rootPanel.Attribute("Margin"));
            Assert.AreEqual("{ThemeResource ContentDialogBackground}", (string)rootPanel.Attribute("Background"));

            var contentBorder = rootPanel.Elements().Single(element => element.Name.LocalName == "Border");
            Assert.AreEqual("{ThemeResource ContentDialogTopOverlay}", (string)contentBorder.Attribute("Background"));
            Assert.AreEqual("{ThemeResource ContentDialogSeparatorBorderBrush}", (string)contentBorder.Attribute("BorderBrush"));
            Assert.AreEqual("{ThemeResource ContentDialogSeparatorThickness}", (string)contentBorder.Attribute("BorderThickness"));

            var contentPanel = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "ContentPanel");
            Assert.AreEqual("{ThemeResource ContentDialogPadding}", (string)contentPanel.Attribute("Padding"));
        }

        [TestMethod]
        public void FlattenedDetailsAndActionButtonsMatchDialogLayout()
        {
            var root = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

            Assert.IsFalse(root.Descendants().Any(element => element.Name.LocalName == "Expander"));
            Assert.IsTrue(root.Descendants().Any(element => (string)element.Attribute("AutomationProperties.AutomationId") == "SignatureWarningArguments"));
            Assert.IsTrue(root.Descendants().Any(element => (string)element.Attribute("AutomationProperties.AutomationId") == "SignatureWarningStatus"));
            Assert.IsTrue(root.Descendants().Any(element => (string)element.Attribute("AutomationProperties.AutomationId") == "CopySignatureDetails"));

            var actions = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "WarningActions");
            Assert.AreEqual("{ThemeResource ContentDialogPadding}", (string)actions.Attribute("Padding"));
            Assert.AreEqual("Enabled", (string)actions.Attribute("XYFocusKeyboardNavigation"));

            var columns = actions.Element(actions.Name.Namespace + "Grid.ColumnDefinitions").Elements().ToList();
            Assert.AreEqual(3, columns.Count);
            Assert.AreEqual("{ThemeResource ContentDialogButtonSpacing}", (string)columns[1].Attribute("Width"));

            var skip = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "SkipButton");
            var run = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "RunAnywayButton");
            Assert.AreEqual("Stretch", (string)skip.Attribute("HorizontalAlignment"));
            Assert.AreEqual("Stretch", (string)run.Attribute("HorizontalAlignment"));
            Assert.AreEqual("2", (string)skip.Attribute("Grid.Column"));
            Assert.AreEqual("{StaticResource AccentButtonStyle}", (string)skip.Attribute("Style"));
        }

        private static XDocument ReadXaml() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", "SignatureWarningWindow.xaml"));
    }
}
