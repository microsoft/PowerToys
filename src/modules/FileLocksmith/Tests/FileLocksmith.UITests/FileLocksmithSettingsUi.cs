// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.FileLocksmith.UITests;

/// <summary>
/// Drives the File Locksmith page of the Settings app and reads back what the module saved.
/// </summary>
internal static class FileLocksmithSettingsUi
{
    public static Session NavigateToFileLocksmithSettings()
    {
        var settings = Session.FromProcess(
            "PowerToys.Settings",
            PowerToysModule.PowerToysSettings,
            timeoutMS: 15_000);
        if (WaitForElementSearch(settings, By.AccessibilityId("FileLocksmithEnableFileLocksmith"), timeoutMS: 5_000))
        {
            return settings;
        }

        if (!WaitForElementSearch(settings, By.AccessibilityId("FileLocksmithNavItem"), timeoutMS: 5_000))
        {
            settings.Find<NavigationViewItem>(By.AccessibilityId("FileManagementNavItem")).Click(msPostAction: 500);
            Assert.IsTrue(
                WaitForElementSearch(settings, By.AccessibilityId("FileLocksmithNavItem"), timeoutMS: 5_000),
                "The File Management navigation group did not expose File Locksmith.");
        }

        settings.Find<NavigationViewItem>(By.AccessibilityId("FileLocksmithNavItem")).Click(msPostAction: 500);
        Assert.IsTrue(
            WaitForElementSearch(settings, By.AccessibilityId("FileLocksmithEnableFileLocksmith"), timeoutMS: 60_000),
            "The File Locksmith settings page did not become ready.");
        return settings;
    }

    /// <summary>
    /// Set a Settings switch through UI Automation instead of a mouse click, so a window in front of
    /// Settings (such as File Locksmith) cannot take the click.
    /// </summary>
    public static void SetToggle(ToggleSwitch toggle, bool on)
    {
        if (toggle.IsOn != on)
        {
            toggle.Invoke(msPostAction: 0);
        }

        var state = on ? "On" : "Off";
        Assert.IsTrue(
            toggle.WaitForProperty("ToggleState", state, timeoutMS: 5_000),
            $"The '{toggle.Name}' switch did not settle to {state}.");
    }

    /// <summary>
    /// Wait until <c>file-locksmith-settings.json</c> holds <paramref name="expected"/> for the setting
    /// that skips confirmation for processes you own. Settings only sends the change; the module
    /// writes the file when the Runner hands it over.
    /// </summary>
    public static void AssertSavedConfirmOnlyForOthers(bool expected)
    {
        var result = WaitHelper.WaitForStable<bool?>(
            ReadSavedConfirmOnlyForOthers,
            saved => saved == expected,
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 2,
            pollIntervalMS: 200,
            shouldRetryException: error => error is IOException or JsonException);
        string message =
            $"file-locksmith-settings.json did not save confirmOnlyForOthers={expected} after the Settings switch changed. " +
            $"Last value: {result.LastObservation?.ToString() ?? "none"}; last error: {result.LastException?.Message ?? "none"}.";
        Assert.IsTrue(result.Succeeded, message);
    }

    private static bool? ReadSavedConfirmOnlyForOthers()
    {
        // Share read/write/delete: File.ReadAllText (FileShare.Read) would make a module save that overlaps a poll fail.
        using var stream = new FileStream(
            FileLocksmithUi.SettingsFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return JsonNode.Parse(reader.ReadToEnd().Trim('\0'))?["confirmOnlyForOthers"]?.GetValue<bool>();
    }

    private static bool WaitForElementSearch(Session session, By by, int timeoutMS) =>
        session.WaitFor(
            () => session.Has(by, timeoutMS: 500),
            timeoutMS: timeoutMS,
            pollIntervalMS: 200);
}
