// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class PathSuggestionTests
{
    private static readonly string[] ExpectedEntries = ["alpha.txt", "beta.log", "gamma"];

    private string _directory = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"CmdPalPathSuggestions.{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_directory, "gamma"));
        File.WriteAllText(Path.Combine(_directory, "alpha.txt"), string.Empty);
        File.WriteAllText(Path.Combine(_directory, "beta.log"), string.Empty);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task GetSuggestionsForPath_ReturnsDirectoryEntries()
    {
        var suggestions = await StaHelperService.RunOnStaAsync(() => RunListPage.GetSuggestionsForPath(_directory + Path.DirectorySeparatorChar));

        Assert.IsNotNull(suggestions);
        var names = suggestions
            .Select(s => Path.GetFileName(s.TrimEnd(Path.DirectorySeparatorChar)))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        CollectionAssert.AreEqual(ExpectedEntries, names, StringComparer.OrdinalIgnoreCase);
    }

    [TestMethod]
    public async Task GetSuggestionsForPath_MissingDirectory_ReturnsEmpty()
    {
        var missing = Path.Combine(_directory, "does-not-exist") + Path.DirectorySeparatorChar;

        var suggestions = await StaHelperService.RunOnStaAsync(() => RunListPage.GetSuggestionsForPath(missing));

        Assert.IsNotNull(suggestions);
        Assert.AreEqual(0, suggestions.Length);
    }
}
