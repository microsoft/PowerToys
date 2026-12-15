// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

using AdvancedPaste.Core;
using AdvancedPaste.Helpers;
using AdvancedPaste.Services;
using ManagedCommon;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AdvancedPaste.UnitTests
{
    [TestClass]
    public sealed class AssemblyVersionTests
    {
        [DataTestMethod]
        [DataRow(typeof(ClipboardItemHelper))]
        [DataRow(typeof(AdvancedPastePolicy))]
        [DataRow(typeof(HeadlessTransformService))]
        public void AssemblyInformationalAndFileVersion_MatchPowerToysVersion(Type sampleType)
        {
            var assembly = sampleType.Assembly;
            var powerToysAssembly = typeof(Logger).Assembly;

            var actualInformationalVersion = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var expectedInformationalVersion = powerToysAssembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

            Assert.IsFalse(string.IsNullOrWhiteSpace(actualInformationalVersion));
            Assert.AreEqual(expectedInformationalVersion, actualInformationalVersion);

            var actualFileVersion = FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion;
            var expectedFileVersion = FileVersionInfo.GetVersionInfo(powerToysAssembly.Location).FileVersion;

            Assert.IsFalse(string.IsNullOrWhiteSpace(actualFileVersion));
            Assert.AreEqual(expectedFileVersion, actualFileVersion);
        }

        [TestMethod]
        public void ModuleInterfaceResourceTemplate_DefinesPowerToysVersionInfo()
        {
            var baseRcPath = Path.Combine(AppContext.BaseDirectory, "AdvancedPaste.base.rc");
            Assert.IsTrue(File.Exists(baseRcPath), $"Expected '{baseRcPath}' to be copied to test output.");

            var content = File.ReadAllText(baseRcPath);

            StringAssert.Contains(content, "#include \"../../../../common/version/version.h\"");
            StringAssert.Contains(content, "1 VERSIONINFO");
            StringAssert.Contains(content, "FILEVERSION FILE_VERSION");
            StringAssert.Contains(content, "PRODUCTVERSION PRODUCT_VERSION");
            StringAssert.Contains(content, "VALUE \"FileVersion\", FILE_VERSION_STRING");
            StringAssert.Contains(content, "VALUE \"ProductVersion\", PRODUCT_VERSION_STRING");
        }
    }
}
