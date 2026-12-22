// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WorkspacesLauncherUI.UnitTests
{
    [TestClass]
    public sealed class StatusWindowLayoutTests
    {
        [TestMethod]
        public void StatusPage_AllLaunchStatesHaveTooltipAnd20DipFootprint()
        {
            var doc = ReadXaml("StatusPage.xaml");

            var tooltipBorder = doc.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                ((string)e.Attribute("ToolTipService.ToolTip"))?.Contains("StateDescription", StringComparison.Ordinal) == true);
            Assert.AreEqual("20", (string)tooltipBorder.Attribute("MinWidth"));
            Assert.AreEqual("20", (string)tooltipBorder.Attribute("MinHeight"));
            Assert.AreEqual("Transparent", (string)tooltipBorder.Attribute("Background"));

            var skippedCase = doc.Descendants().Single(e => e.Name.LocalName == "Case" && (string)e.Attribute("Value") == "5");
            var skippedText = skippedCase.Descendants().Single(e => e.Name.LocalName == "TextBlock");
            Assert.AreEqual("{ThemeResource TextFillColorSecondaryBrush}", (string)skippedText.Attribute("Foreground"));

            var failedCase = doc.Descendants().Single(e => e.Name.LocalName == "Case" && (string)e.Attribute("Value") == "3");
            var failedIcon = failedCase.Descendants().Single(e => e.Name.LocalName == "FontIcon");
            Assert.AreEqual("20", (string)failedIcon.Attribute("Width"));
            Assert.AreEqual("20", (string)failedIcon.Attribute("Height"));
            Assert.AreEqual("20", (string)failedIcon.Attribute("FontSize"));
            Assert.AreEqual("", (string)failedIcon.Attribute("Glyph"));
            Assert.AreEqual("Content", (string)failedIcon.Attribute("AutomationProperties.AccessibilityView"));

            var launchedCase = doc.Descendants().Single(e => e.Name.LocalName == "Case" && (string)e.Attribute("Value") == "2");
            var launchedIcon = launchedCase.Descendants().Single(e => e.Name.LocalName == "FontIcon");
            Assert.AreEqual("20", (string)launchedIcon.Attribute("Width"));
            Assert.AreEqual("20", (string)launchedIcon.Attribute("Height"));
            Assert.AreEqual("20", (string)launchedIcon.Attribute("FontSize"));
            Assert.AreEqual("", (string)launchedIcon.Attribute("Glyph"));
            Assert.AreEqual("Content", (string)launchedIcon.Attribute("AutomationProperties.AccessibilityView"));
        }

        [TestMethod]
        public void StatusWindow_DefaultDimensionsAndChromeMeetContracts()
        {
            Assert.AreEqual(360, StatusWindow.DefaultWindowWidthDip);
            Assert.AreEqual(340, StatusWindow.DefaultWindowHeightDip);
            Assert.IsGreaterThan(200, StatusWindow.DefaultWindowWidthDip);
            Assert.IsGreaterThan(100, StatusWindow.DefaultWindowHeightDip);

            var doc = ReadXaml("StatusWindow.xaml");
            Assert.IsTrue(doc.Descendants().Any(e => e.Name.LocalName == "MicaBackdrop"));
            Assert.IsTrue(doc.Descendants().Any(e => e.Name.LocalName == "TitleBar"));
        }

        private static XDocument ReadXaml(string fileName) =>
            XDocument.Load(Path.Combine(AppContext.BaseDirectory, "TestResources", fileName));
    }
}
