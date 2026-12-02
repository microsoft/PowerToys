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

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class WebBrowserThemeHelperTests
    {
        [TestMethod]
        [DataRow(AppTheme.Dark, "dark")]
        [DataRow(AppTheme.Light, "light")]
        [DataRow((AppTheme)2, "light")]
        public void GetWebBrowserThemeName_ValidAndUnknownThemes_ShouldReturnExpectedThemeName(AppTheme appTheme, string expected)
        {
            Assert.AreEqual(expected, WebBrowserThemeHelper.GetWebBrowserThemeName(() => appTheme));
        }

        [TestMethod]
        [DataRow(0x00000000u, AppTheme.Light, "dark")]
        [DataRow(0x00202020u, AppTheme.Light, "dark")]
        [DataRow(0x003B322Du, AppTheme.Light, "dark")]
        [DataRow(0x000000FEu, AppTheme.Light, "dark")]
        [DataRow(0x000000FFu, AppTheme.Dark, "light")]
        [DataRow(0x00EFFAFFu, AppTheme.Dark, "light")]
        [DataRow(0x00FFFFFFu, AppTheme.Dark, "light")]
        public void GetWebBrowserThemeName_WhenHighContrastIsEnabled_ShouldUseWindowColorBrightness(
            uint windowColorRef,
            AppTheme appTheme,
            string expected)
        {
            string result = WebBrowserThemeHelper.GetWebBrowserThemeName(() => windowColorRef, () => appTheme);

            Assert.AreEqual(expected, result);
        }

        [TestMethod]
        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Simulates missing Personalize registry key unboxing NullReferenceException from ThemeHelpers.GetAppTheme().")]
        public void GetWebBrowserThemeName_WhenThemeLookupThrowsExpectedException_ShouldFallbackToLight()
        {
            (string Name, Func<AppTheme> Lookup)[] failingLookups =
            [
                (nameof(NullReferenceException), () => throw new NullReferenceException()),
                (nameof(InvalidCastException), () => throw new InvalidCastException()),
                (nameof(SecurityException), () => throw new SecurityException()),
                (nameof(UnauthorizedAccessException), () => throw new UnauthorizedAccessException()),
                (nameof(IOException), () => throw new IOException()),
            ];

            foreach (var (name, lookup) in failingLookups)
            {
                Assert.AreEqual("light", WebBrowserThemeHelper.GetWebBrowserThemeName(lookup), $"Expected fallback to light for {name}.");
            }
        }

        [TestMethod]
        public void GetWebBrowserThemeName_WhenThemeLookupThrowsUnexpectedException_ShouldPropagate()
        {
            Assert.ThrowsException<InvalidOperationException>(
                () => WebBrowserThemeHelper.GetWebBrowserThemeName(() => throw new InvalidOperationException("unexpected")));
        }

        [TestMethod]
        public void GetWebBrowserThemeName_WhenProviderIsNull_ShouldThrowArgumentNullException()
        {
            Assert.ThrowsException<ArgumentNullException>(() => WebBrowserThemeHelper.GetWebBrowserThemeName(null));
            Assert.ThrowsException<ArgumentNullException>(() => WebBrowserThemeHelper.GetWebBrowserThemeName(null, () => AppTheme.Light));
            Assert.ThrowsException<ArgumentNullException>(() => WebBrowserThemeHelper.GetWebBrowserThemeName(() => null, null));
        }

        [TestMethod]
        [DataRow(AppTheme.Dark, "background-color:#1e1e1e")]
        [DataRow(AppTheme.Light, "background-color:#fff")]
        public void MarkdownPreviewTempFile_ShouldGenerateHtmlMatchingResolvedTheme(AppTheme appTheme, string expectedBackground)
        {
            string tempFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(tempFolder);

            try
            {
                string previewFilePath = MarkdownHelper.PreviewTempFile(
                    "# Heading",
                    Path.Combine(tempFolder, "sample.md"),
                    tempFolder,
                    () => WebBrowserThemeHelper.GetWebBrowserThemeName(() => appTheme));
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

        [TestMethod]
        [DataRow(AppTheme.Dark, "var theme = (\"dark\" == \"dark\")")]
        [DataRow(AppTheme.Light, "var theme = (\"light\" == \"dark\")")]
        public void MonacoPreviewTempFile_ShouldGenerateHtmlMatchingResolvedTheme(AppTheme appTheme, string expectedThemeExpression)
        {
            string tempFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(tempFolder);

            try
            {
                string previewFilePath = MonacoHelper.PreviewTempFile(
                    "Console.WriteLine(\"hello\");",
                    ".cs",
                    tempFolder,
                    tryFormat: false,
                    wrapText: false,
                    stickyScroll: false,
                    fontSize: 12,
                    minimap: false,
                    () => WebBrowserThemeHelper.GetWebBrowserThemeName(() => appTheme));
                string html = File.ReadAllText(previewFilePath);

                StringAssert.Contains(html, expectedThemeExpression);
                Assert.IsFalse(html.Contains("[[PT_THEME]]", StringComparison.Ordinal));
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
