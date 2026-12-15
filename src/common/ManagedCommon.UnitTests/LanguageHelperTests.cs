// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests
{
    [TestClass]
    public sealed class LanguageHelperTests
    {
        private string _tempDir;

        [TestInitialize]
        public void TestInitialize()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ManagedCommon.LanguageHelperTests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void LoadLanguage_WhenFileIsAlreadyOpenForSharedRead_ReturnsConfiguredLanguage()
        {
            string file = Path.Combine(_tempDir, LanguageHelper.SettingsFile);
            File.WriteAllText(file, "{\"language\":\"de-DE\"}");

            using var concurrentReader = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            Assert.AreEqual("de-DE", LanguageHelper.LoadLanguage(file));
        }

        [TestMethod]
        public void LoadLanguage_WhenFileIsOpenForSharedWrite_DoesNotFailWithSharingViolation()
        {
            string file = Path.Combine(_tempDir, LanguageHelper.SettingsFile);
            File.WriteAllText(file, "{\"language\":\"de-DE\"}");

            using var concurrentWriter = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

            Assert.AreEqual("de-DE", LanguageHelper.LoadLanguage(file));
        }

        [TestMethod]
        [DataRow("{\"language\":\"en-US\"}", "en-US")]
        [DataRow("{\"language\":\"\"}", "")]
        [DataRow("{}", "")]
        [DataRow("null", "")]
        [DataRow("{invalid json", "")]
        public void LoadLanguage_ParsesValidAndInvalidContent_ReturnsExpectedTag(string content, string expected)
        {
            string file = Path.Combine(_tempDir, LanguageHelper.SettingsFile);
            File.WriteAllText(file, content);

            Assert.AreEqual(expected, LanguageHelper.LoadLanguage(file));
        }

        [TestMethod]
        public void LoadLanguage_WhenFileDoesNotExist_ReturnsEmptyString()
        {
            string missingFile = Path.Combine(_tempDir, "missing-language.json");

            Assert.AreEqual(string.Empty, LanguageHelper.LoadLanguage(missingFile));
        }
    }
}
