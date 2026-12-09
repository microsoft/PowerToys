// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Reflection;

using AdvancedPaste.Helpers;
using ManagedCommon;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AdvancedPaste.UnitTests
{
    [TestClass]
    public sealed class AssemblyVersionTests
    {
        [TestMethod]
        public void AssemblyInformationalVersion_MatchesPowerToysVersion()
        {
            var advancedPasteVersion = typeof(ClipboardItemHelper).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var powerToysVersion = typeof(Logger).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

            Assert.IsFalse(string.IsNullOrWhiteSpace(advancedPasteVersion));
            Assert.AreEqual(powerToysVersion, advancedPasteVersion);
        }
    }
}
