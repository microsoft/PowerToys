// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.CommandLine;
using System.Globalization;
using System.IO;

using FancyZonesCLI.CommandLine;
using FancyZonesCLI.Properties;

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
            Assert.IsFalse(usage.Contains(Resources.usage_options, StringComparison.Ordinal));
            StringAssert.Contains(usage, Resources.usage_syntax);
            StringAssert.Contains(usage, Resources.usage_commands);
            StringAssert.Contains(usage, Resources.usage_examples);
            StringAssert.Contains(usage, "get-hotkeys");
            StringAssert.Contains(usage, "FancyZonesCLI --help");
            StringAssert.Contains(usage, "FancyZonesCLI --version");

            string doubleBlankLine = Environment.NewLine + Environment.NewLine + Environment.NewLine;
            Assert.IsFalse(usage.Contains(doubleBlankLine, StringComparison.Ordinal));

            string[] lines = usage.Split(Environment.NewLine);
            int usageIndex = Array.FindIndex(lines, line => string.Equals(line, Resources.usage_syntax, StringComparison.Ordinal));
            int commandsIndex = Array.FindIndex(lines, line => string.Equals(line, Resources.usage_commands, StringComparison.Ordinal));
            Assert.IsTrue(usageIndex >= 0);
            Assert.AreEqual(usageIndex + 2, commandsIndex);
            Assert.AreEqual(string.Empty, lines[usageIndex + 1]);
        }

        [TestMethod]
        public void PrintUsage_OmitsOptionsSectionWhenOnlyHiddenOptionsExist()
        {
            var root = FancyZonesCliCommandFactory.CreateRootCommand();
            root.Options.Add(new Option<bool>("--internal-flag") { Hidden = true, Description = "Internal" });
            using var writer = new StringWriter(CultureInfo.InvariantCulture);

            FancyZonesCliUsage.PrintUsage(root, writer);

            string usage = writer.ToString();
            Assert.IsFalse(usage.Contains(Resources.usage_options, StringComparison.Ordinal));
            Assert.IsFalse(usage.Contains("--internal-flag", StringComparison.Ordinal));
        }

        [TestMethod]
        public void PrintUsage_IncludesVisibleCustomOptionsSection()
        {
            var root = FancyZonesCliCommandFactory.CreateRootCommand();
            root.Options.Add(new Option<bool>("--verbose", "-v") { Description = "Enable verbose logging" });
            using var writer = new StringWriter(CultureInfo.InvariantCulture);

            FancyZonesCliUsage.PrintUsage(root, writer);

            string usage = writer.ToString();
            StringAssert.Contains(usage, Resources.usage_options);
            StringAssert.Contains(usage, "--verbose");
            StringAssert.Contains(usage, "Enable verbose logging");
        }
    }
}
