// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.PowerRename.UITests;

public sealed partial class PowerRenameTests
{
    [TestMethod(DisplayName = "PowerRename.RegEx.InvalidExpression")]
    [TestCategory("PowerRename")]
    [DataRow(false)]
    [DataRow(true)]
    public void InvalidRegularExpressionClearsPreviewAndShowsValidation(bool useBoost)
    {
        const string validationId = "SearchValidationError";
        ConfigureModuleSettings(useBoostLib: useBoost, persistState: false, mruEnabled: false);
        var folder = CreateTestFolder();
        var first = CreateFile(folder, "CLIENT-A_invoice.txt");
        var second = CreateFile(folder, "CLIENT-B_receipt.txt");
        var window = LaunchPowerRename(first, second);
        var searchBox = window.Find<TextBox>(By.AccessibilityId(SearchBoxAutomationId));
        var originalHelpText = searchBox.HelpText;

        SetOptionCheckBox(window, RegularExpressionsAutomationId, true);
        SetSearchText(window, "^CLIENT-[AB]_");
        SetReplaceText(window, string.Empty);
        WaitForPreviewName(window, "invoice.txt");
        WaitForPreviewName(window, "receipt.txt");
        WaitForRenamedCount(window, 2);

        SetSearchText(window, "(");
        WaitForPreviewToDropName(window, "invoice.txt");
        WaitForPreviewToDropName(window, "receipt.txt");
        WaitForRenamedCount(window, 0);
        Assert.IsFalse(FindApplyButton(window).IsEnabled);
        Assert.IsTrue(
            window.WaitFor(
                () => window.FindAll<TextBlock>(By.AccessibilityId(validationId), timeoutMS: 500).Any(element => element.Displayed && !string.IsNullOrEmpty(element.Name)),
                timeoutMS: 5_000),
            "An incomplete regex should display a localized validation message.");
        Assert.AreEqual(
            window.Find<TextBlock>(By.AccessibilityId(validationId)).Name,
            searchBox.HelpText,
            "The editable Search box should expose the localized error as its accessible help text.");
        AssertEntries(folder, "CLIENT-A_invoice.txt", "CLIENT-B_receipt.txt");

        SetSearchText(window, "^CLIENT-[AB]_");
        WaitForRenamedCount(window, 2);
        Assert.IsTrue(
            window.WaitFor(
                () => !window.FindAll<TextBlock>(By.AccessibilityId(validationId), timeoutMS: 500).Any(element => element.Displayed),
                timeoutMS: 5_000),
            "Correcting the expression without changing regex mode should hide the validation message.");
        Assert.AreEqual(originalHelpText, searchBox.HelpText, "Correcting the expression should restore Search's original help text.");

        SetSearchText(window, "[");
        WaitForRenamedCount(window, 0);
        Assert.IsFalse(FindApplyButton(window).IsEnabled);
        Assert.IsTrue(
            window.WaitFor(
                () => window.FindAll<TextBlock>(By.AccessibilityId(validationId), timeoutMS: 500).Any(element => element.Displayed),
                timeoutMS: 5_000),
            "Another incomplete expression should show validation again.");
        SetOptionCheckBox(window, RegularExpressionsAutomationId, false);
        Assert.IsTrue(
            window.WaitFor(
                () => !window.FindAll<TextBlock>(By.AccessibilityId(validationId), timeoutMS: 500).Any(element => element.Displayed),
                timeoutMS: 5_000),
            "Disabling regex should hide the validation message.");
        Assert.AreEqual(originalHelpText, searchBox.HelpText, "Disabling regex should restore Search's original help text.");

        SetSearchText(window, "^CLIENT-[AB]_");
        SetOptionCheckBox(window, RegularExpressionsAutomationId, true);
        WaitForPreviewName(window, "invoice.txt");
        WaitForPreviewName(window, "receipt.txt");
        WaitForRenamedCount(window, 2);
        Assert.IsTrue(
            window.WaitFor(
                () => !window.FindAll<TextBlock>(By.AccessibilityId(validationId), timeoutMS: 500).Any(element => element.Displayed),
                timeoutMS: 5_000),
            "A corrected expression should hide the validation message.");
        ApplyRenameAndAssertEntries(window, folder, "invoice.txt", "receipt.txt");
    }
}
