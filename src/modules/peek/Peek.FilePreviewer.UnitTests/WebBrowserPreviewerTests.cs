// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using ManagedCommon;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.Common.Models;
using Peek.FilePreviewer.Previewers;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class WebBrowserPreviewerTests
    {
        [TestMethod]
        public void IsItemSupported_MarkdownExtension_ShouldReturnTrue()
        {
            var item = new FileItem(@"C:\some\file.md", "file.md");

            Assert.IsTrue(WebBrowserPreviewer.IsItemSupported(item));
        }

        [TestMethod]
        public void IsItemSupported_UnrecognizedExtension_ShouldReturnFalse()
        {
            var item = new FileItem(@"C:\some\file.zzzzunknown", "file.zzzzunknown");

            Assert.IsFalse(WebBrowserPreviewer.IsItemSupported(item));
        }

        [TestMethod]
        public void IsFallbackCandidate_UnrecognizedExtension_ShouldReturnTrue()
        {
            var item = new FileItem(@"C:\some\file.zzzzunknown", "file.zzzzunknown");

            Assert.IsTrue(WebBrowserPreviewer.IsFallbackCandidate(item));
        }

        // IsItemSupported should short-circuit the fallback for extensions Peek already recognizes.
        [TestMethod]
        public void IsFallbackCandidate_AlreadySupportedExtension_ShouldReturnFalse()
        {
            var item = new FileItem(@"C:\some\file.md", "file.md");

            Assert.IsFalse(WebBrowserPreviewer.IsFallbackCandidate(item));
        }

        [TestMethod]
        public void IsFallbackCandidate_FolderItem_ShouldReturnFalse()
        {
            var item = new FolderItem(@"C:\some\folder", "folder", "folder");

            Assert.IsFalse(WebBrowserPreviewer.IsFallbackCandidate(item));
        }

        [TestMethod]
        public void IsFallbackCandidate_MissingFile_ShouldReturnTrue()
        {
            string missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".zzzzunknown");
            var item = new FileItem(missingPath, Path.GetFileName(missingPath));

            Assert.IsTrue(WebBrowserPreviewer.IsFallbackCandidate(item));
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
                    () => appTheme);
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
                    () => appTheme);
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
