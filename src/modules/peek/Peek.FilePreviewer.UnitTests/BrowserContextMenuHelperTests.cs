// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Security;
using ManagedCommon;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.FilePreviewer.Previewers;
using Windows.Foundation;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class BrowserContextMenuHelperTests
    {
        [TestMethod]
        [DataRow("&Copy", "Copy")]
        [DataRow("Copy", "Copy")]
        [DataRow("コピー(&C)", "コピー(C)")]
        [DataRow("Cut && Paste", "Cut & Paste")]
        [DataRow("&Cut && &Paste", "Cut & Paste")]
        [DataRow("", "")]
        [DataRow(null, "")]
        [DataRow("Copy&", "Copy")]
        public void FormatMenuItemLabel_ShouldStripMnemonicsAndUnescapeAmpersands(string input, string expected)
        {
            Assert.AreEqual(expected, BrowserContextMenuHelper.FormatMenuItemLabel(input));
        }

        [TestMethod]
        [DataRow(100.0, 200.0, 1.0, 100.0, 200.0)]
        [DataRow(150.0, 300.0, 1.5, 100.0, 200.0)]
        [DataRow(200.0, 400.0, 2.0, 100.0, 200.0)]
        public void GetMenuPosition_ValidScale_ShouldConvertPhysicalPixelsToDips(
            double x,
            double y,
            double scale,
            double expectedX,
            double expectedY)
        {
            var result = BrowserContextMenuHelper.GetMenuPosition(new Point(x, y), scale);

            Assert.AreEqual(expectedX, result.X, 1e-6);
            Assert.AreEqual(expectedY, result.Y, 1e-6);
        }

        [TestMethod]
        [DataRow(0.0)]
        [DataRow(-1.0)]
        [DataRow(double.NaN)]
        [DataRow(double.PositiveInfinity)]
        [DataRow(double.NegativeInfinity)]
        public void GetMenuPosition_InvalidScale_ShouldFallbackToUnscaledPosition(double scale)
        {
            var location = new Point(120.0, 240.0);

            var result = BrowserContextMenuHelper.GetMenuPosition(location, scale);

            Assert.AreEqual(location.X, result.X, 1e-6);
            Assert.AreEqual(location.Y, result.Y, 1e-6);
        }

        [TestMethod]
        [DataRow(AppTheme.Dark, "dark")]
        [DataRow(AppTheme.Light, "light")]
        [DataRow((AppTheme)2, "light")]
        public void GetWebBrowserThemeName_ValidAndUnknownThemes_ShouldReturnExpectedThemeName(AppTheme appTheme, string expected)
        {
            Assert.AreEqual(expected, BrowserContextMenuHelper.GetWebBrowserThemeName(() => appTheme));
        }

        [TestMethod]
        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Simulates missing Personalize registry key unboxing NullReferenceException from ThemeHelpers.GetAppTheme().")]
        public void GetWebBrowserThemeName_WhenThemeLookupThrowsExpectedException_ShouldFallbackToLight()
        {
            Func<AppTheme>[] failingLookups =
            [
                () => throw new NullReferenceException(),
                () => throw new InvalidCastException(),
                () => throw new SecurityException(),
                () => throw new UnauthorizedAccessException(),
                () => throw new IOException(),
            ];

            foreach (var lookup in failingLookups)
            {
                Assert.AreEqual("light", BrowserContextMenuHelper.GetWebBrowserThemeName(lookup));
            }
        }

        [TestMethod]
        public void MarkdownPreviewTempFile_ShouldGenerateHtmlMatchingCurrentWebBrowserTheme()
        {
            string tempFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(tempFolder);

            try
            {
                string expectedBackground = BrowserContextMenuHelper.GetWebBrowserThemeName() == "dark"
                    ? "background-color:#1e1e1e"
                    : "background-color:#fff";

                string previewFilePath = MarkdownHelper.PreviewTempFile("# Heading", Path.Combine(tempFolder, "sample.md"), tempFolder);
                string html = File.ReadAllText(previewFilePath);

                StringAssert.Contains(html, expectedBackground);
            }
            finally
            {
                if (Directory.Exists(tempFolder))
                {
                    Directory.Delete(tempFolder, recursive: true);
                }
            }
        }
    }
}
