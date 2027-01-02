// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.PowerRename.UITests;

public sealed partial class PowerRenameTests
{
    private const string Uppercase = "toggleButton_upperCase";
    private const string Lowercase = "toggleButton_lowerCase";
    private const string SentenceCase = "toggleButton_sentenceCase";
    private const string TitleCase = "toggleButton_titleCase";
    private const string CapitalizeEachWord = "toggleButton_capitalize";
    private static readonly string[] TextFormattingModes = { Uppercase, Lowercase, SentenceCase, TitleCase, CapitalizeEachWord };

    [TestMethod(DisplayName = "PowerRename.TextFormatting.MutuallyExclusive")]
    [TestCategory("PowerRename")]
    public void TextFormattingModesAreMutuallyExclusive()
    {
        // Checklist item 6 — only one casing mode can be active at a time.
        var folder = CreateTestFolder();
        var source = CreateFile(folder, "hello world.TXT");
        var window = LaunchPowerRename(source);

        foreach (var mode in TextFormattingModes)
        {
            SetToggleButton(window, mode, true);
            foreach (var other in TextFormattingModes.Where(candidate => candidate != mode))
            {
                Assert.IsFalse(
                    IsToggleButtonOn(window, other),
                    $"Selecting '{mode}' left '{other}' active; the casing modes must be mutually exclusive.");
            }
        }
    }

    [TestMethod(DisplayName = "PowerRename.TextFormatting.Rename")]
    [TestCategory("PowerRename")]
    [DataRow(SentenceCase, "Hello world.TXT")]
    public void TextFormattingRenamesUsingTheSelectedMode(string modeAutomationId, string expectedName)
    {
        // Checklist item 6 — each casing mode applied on its own with no search term.
        var folder = CreateTestFolder();
        var source = CreateFile(folder, "hello world.TXT");
        var window = LaunchPowerRename(source);

        SetToggleButton(window, modeAutomationId, true);
        WaitForPreviewName(window, expectedName);

        ApplyRenameAndAssertEntries(window, folder, expectedName);
    }
}
