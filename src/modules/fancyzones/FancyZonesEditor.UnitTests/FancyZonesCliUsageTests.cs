// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.IO;

using FancyZonesCLI.CommandLine;

namespace UnitTestsFancyZonesEditor
{
    [TestClass]
    public sealed class FancyZonesCliUsageTests
    {
        [TestMethod]
        public void PrintUsage_OmitsEmptyOptionsSection()
        {
            using var writer = new StringWriter(CultureInfo.InvariantCulture);

            FancyZonesCliUsage.PrintUsage(writer);

            string usage = writer.ToString();
            Assert.IsFalse(usage.Contains("Options:", StringComparison.Ordinal));
            StringAssert.Contains(usage, "Usage:");
            StringAssert.Contains(usage, "Commands:");
            StringAssert.Contains(usage, "Examples:");
            StringAssert.Contains(usage, "get-hotkeys");
            StringAssert.Contains(usage, "FancyZonesCLI --help");
            StringAssert.Contains(usage, "FancyZonesCLI --version");

            string doubleBlankLine = Environment.NewLine + Environment.NewLine + Environment.NewLine;
            Assert.IsFalse(usage.Contains(doubleBlankLine, StringComparison.Ordinal));

            string[] lines = usage.Split(Environment.NewLine);
            int usageIndex = Array.FindIndex(lines, line => line.StartsWith("Usage:", StringComparison.Ordinal));
            int commandsIndex = Array.FindIndex(lines, line => string.Equals(line, "Commands:", StringComparison.Ordinal));
            Assert.IsTrue(usageIndex >= 0);
            Assert.AreEqual(usageIndex + 2, commandsIndex);
            Assert.AreEqual(string.Empty, lines[usageIndex + 1]);
        }
    }
}
