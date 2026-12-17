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
        public void ChromeUsesMicaTitleBarAndPaddedBodyWithoutOuterMarginSeam()
        {
            var root = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            Assert.IsTrue(root.Descendants().Any(element => element.Name.LocalName == "MicaBackdrop"));

            var rootGrid = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "Root");
            Assert.IsNull(rootGrid.Attribute("Margin"));
            Assert.IsNull(rootGrid.Attribute("Background"));

            var titleBar = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "AppTitleBar");
            Assert.IsTrue(titleBar.Descendants().Any(element =>
                element.Name.LocalName == "ImageIconSource" &&
                ((string)element.Attribute("ImageSource"))?.EndsWith("Workspaces.ico", StringComparison.OrdinalIgnoreCase) == true));

            var bodyGrid = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "BodyGrid");
            Assert.IsFalse(string.IsNullOrWhiteSpace((string)bodyGrid.Attribute("Padding")));
        }

        [TestMethod]
        public void DetailsExpanderAndActionButtonsStretchCleanly()
        {
            var root = ReadXaml();
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

            var expander = root.Descendants().Single(element => (string)element.Attribute("AutomationProperties.AutomationId") == "SignatureWarningDetails");
            Assert.AreEqual("Stretch", (string)expander.Attribute("HorizontalAlignment"));
            Assert.AreEqual("Stretch", (string)expander.Attribute("HorizontalContentAlignment"));
            Assert.AreEqual("Top", (string)expander.Attribute("VerticalContentAlignment"));

            var actions = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "WarningActions");
            Assert.AreEqual("Stretch", (string)actions.Attribute("HorizontalAlignment"));
            Assert.AreEqual("12", (string)actions.Attribute("ColumnSpacing"));

            var skip = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "SkipButton");
            var run = root.Descendants().Single(element => (string)element.Attribute(xaml + "Name") == "RunAnywayButton");
            Assert.IsNull(skip.Attribute("Margin"));
            Assert.AreEqual("Stretch", (string)skip.Attribute("HorizontalAlignment"));
            Assert.AreEqual("Stretch", (string)run.Attribute("HorizontalAlignment"));
            Assert.AreEqual("120", (string)skip.Attribute("MinWidth"));
            Assert.AreEqual("120", (string)run.Attribute("MinWidth"));
        }

        private static XDocument ReadXaml() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", "SignatureWarningWindow.xaml"));
    }
}
