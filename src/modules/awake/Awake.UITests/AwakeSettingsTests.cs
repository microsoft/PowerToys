// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Awake.UITests;

[TestClass]
[TestCategory("Awake")]
public sealed class AwakeSettingsTests : UITestBase
{
    private static IDisposable? snapshot;
    private AwakeUi ui = null!;

    public AwakeSettingsTests()
        : base(PowerToysModule.PowerToysSettings, enableModules: ["Awake"])
    {
    }

    protected override IReadOnlyList<string> StaleProcessNames => ["PowerToys.Settings", "PowerToys", AwakeUi.ProcessName];

    protected override void PrepareTestState() => AwakeUi.SeedSettings();

    [ClassInitialize]
    public static void PrepareSettings(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        snapshot = AwakeUi.PreserveSettings();
    }

    [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
    public static void RestoreSettings() => AwakeUi.RestoreSettings(snapshot);

    [TestInitialize]
    public void NavigateToAwake()
    {
        ui = new AwakeUi(TestContext);
        ui.Navigate();
        ui.WaitForProcess(true);
        ui.WaitForPassiveBaseline();
    }

    [TestCleanup]
    public async Task DismissMenus()
    {
        await CaptureFailureArtifactsBeforeCleanupAsync();
        ShellMenu.Dismiss();
        if (NamedEventHelper.Exists(AwakeUi.ExitEvent))
        {
            Assert.IsTrue(NamedEventHelper.TrySignal(AwakeUi.ExitEvent), "Could not gracefully stop Awake during cleanup.");
            ui.WaitForProcess(false);
        }
    }

    [TestMethod]
    public void EnableDisableControlsTheRuntime()
    {
        Assert.IsTrue(ui.Settings.Has(By.AccessibilityId("AwakeFlyoutInfoBar"), 5_000), "The Awake page must point to the flyout.");
        Assert.IsFalse(ui.Settings.Has(By.Name("Mode"), 500), "Keep-awake modes are configured from the flyout, not Settings.");

        ui.StartFromFlyout("CardForever");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 1, "indefinite mode");
        AwakeUi.WaitForPowerState(true, false);
        ui.Enable(false);
        AwakeUi.WaitForPowerState(false, false);

        // The session is persisted, so turning Awake back on resumes it.
        ui.Enable(true);
        AwakeUi.WaitForPowerState(true, false);
        ui.StopFromFlyout();
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void IndefiniteAndDisplayModesReleaseRequestsWithoutChangingPowerPlan()
    {
        var powerPlan = AwakeUi.ReadPowerPlan();
        AwakeUi.WaitForPowerState(false, false);
        ui.StartFromFlyout("CardForever");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 1, "indefinite mode");
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("Indefinite", StringComparison.Ordinal) && name.Contains("Screen: Off", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplayFromFlyout(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.TrayIcon(name => name.Contains("Screen: On", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplayFromFlyout(false);
        AwakeUi.WaitForPowerState(true, false);
        ui.StopFromFlyout();
        AwakeUi.WaitForPowerState(false, false);
        Assert.AreEqual(powerPlan, AwakeUi.ReadPowerPlan(), "Awake must not alter the active power plan or its settings.");
    }

    [TestMethod]
    public void CustomDurationStartsTimedSession()
    {
        var flyout = ui.OpenCustomPage();
        ui.SetCustomDuration(flyout, hours: 1, minutes: 2);
        Assert.IsFalse(flyout.Has(By.AccessibilityId("ExpirationDatePicker"), 500), "The duration tab must not show the end date.");
        AwakeUi.InvokeInFlyout(flyout, "CustomApplyButton");
        AwakeUi.InvokeInFlyout(flyout, "StartButton");
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 1 &&
                properties["intervalMinutes"]!.GetValue<int>() == 2,
            "custom interval=1h 2m");
        AwakeUi.WaitForPowerState(true, false);
        Assert.IsTrue(AwakeUi.IsToggledOn(ui.OpenFlyout(), "CardCustom"), "The running custom duration must be the selected card.");
        ui.StopFromFlyout();
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void IntegratedTimerReturnsToPassiveWithoutStoppingAwake()
    {
        var flyout = ui.OpenCustomPage();
        ui.SetCustomDuration(flyout, hours: 0, minutes: 1);
        AwakeUi.InvokeInFlyout(flyout, "CustomApplyButton");
        AwakeUi.InvokeInFlyout(flyout, "StartButton");
        var activeTime = Stopwatch.StartNew();
        ui.SetDisplayFromFlyout(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "timer completion returned to passive", 80_000);
        Assert.IsTrue(activeTime.Elapsed >= TimeSpan.FromSeconds(45), $"The one-minute integrated timer ended prematurely after {activeTime.Elapsed}.");
        AwakeUi.WaitForPowerState(false, false);
        ui.WaitForProcess(true);
        Assert.IsTrue(ui.OpenFlyout().Has(By.AccessibilityId("StartButton"), 5_000), "The flyout must show Awake as off once the timer ends.");
    }

    [TestMethod]
    public void CustomEndDateStartsExpirableSessionAndAppliesDisplaySetting()
    {
        var flyout = ui.OpenCustomPage();
        AwakeUi.InvokeInFlyout(flyout, "CustomUntilSegment");
        Assert.IsTrue(flyout.Has(By.AccessibilityId("ExpirationDatePicker"), 5_000), "The end date tab must expose the date picker.");
        Assert.IsTrue(flyout.Has(By.AccessibilityId("ExpirationTimePicker"), 5_000), "The end date tab must expose the time picker.");
        var nextYear = DateTime.Now.Year + 1;
        ui.SetPickerPart(flyout, "ExpirationDatePicker", "YearLoopingSelector", nextYear.ToString(CultureInfo.InvariantCulture));
        AwakeUi.InvokeInFlyout(flyout, "CustomApplyButton");
        AwakeUi.InvokeInFlyout(flyout, "StartButton");
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 3 &&
                DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture).Year == nextYear,
            "expirable mode ending next year");
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("Until", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplayFromFlyout(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.StopFromFlyout();
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void ActivationShortcutTogglesFlyout()
    {
        var keys = ui.ReadActivationShortcut();
        ShellMenu.Dismiss();
        ui.WaitForFlyout(open: false);

        ui.Step($"Pressing the activation shortcut ({string.Join('+', keys)}).");
        KeyboardHelper.SendKeys(keys);
        ui.WaitForFlyout(open: true, timeoutMS: 10_000);
        Assert.IsTrue(ui.TryGetFlyout()!.Has(By.AccessibilityId("Card30"), 10_000), "The shortcut must open the flyout with its content.");

        ui.Step("Pressing the activation shortcut again closes the flyout.");
        KeyboardHelper.SendKeys(keys);
        ui.WaitForFlyout(open: false);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TrayLeftAndRightClickOpenFlyoutWithIntegratedActions(bool rightClick)
    {
        var flyout = ui.OpenFlyout(rightClick);
        foreach (var id in new[] { "Card30", "Card60", "Card120", "CardForever", "CardCustom", "CardWhileApp", "KeepDisplayOnToggle", "AllowDisplayOffWhileLockedToggle", "StartButton", "OpenSettingsButton" })
        {
            Assert.IsTrue(flyout.Has(By.AccessibilityId(id), 2_000), $"Awake's flyout is missing '{id}'.");
        }

        Assert.IsFalse(flyout.Has(By.AccessibilityId("ExitButton"), 500), "Runner-owned Awake must not offer standalone Exit.");
        Assert.IsFalse(
            flyout.Find<Element>(By.AccessibilityId("AllowDisplayOffWhileLockedToggle")).IsEnabled,
            "The lock-screen option only applies while the screen is kept on.");

        ui.CloseFlyoutFromTray();
        ui.WaitForFlyout(open: false);
    }

    [TestMethod]
    public void FlyoutModesDisplayAndPresetsUpdateSettingsLive()
    {
        var flyout = ui.OpenFlyout();
        AwakeUi.InvokeInFlyout(flyout, "CardForever");
        AwakeUi.InvokeInFlyout(flyout, "StartButton");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 1, "flyout indefinite mode");
        AwakeUi.WaitForPowerState(true, false);

        flyout = ui.OpenFlyout();
        if (!AwakeUi.IsToggledOn(flyout, "KeepDisplayOnToggle"))
        {
            AwakeUi.InvokeInFlyout(flyout, "KeepDisplayOnToggle");
        }

        ui.WaitForSettings(properties => properties["keepDisplayOn"]!.GetValue<bool>(), "flyout display on");
        AwakeUi.WaitForPowerState(true, true);
        Assert.IsTrue(flyout.Find<Element>(By.AccessibilityId("AllowDisplayOffWhileLockedToggle")).IsEnabled, "The lock-screen option must be available while the screen is kept on.");

        // Picking a preset while a session runs switches the running session.
        AwakeUi.InvokeInFlyout(flyout, "Card30");
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 0 &&
                properties["intervalMinutes"]!.GetValue<int>() == 30,
            "flyout interval=30 minutes");
        AwakeUi.WaitForPowerState(true, true);
        Assert.IsTrue(AwakeUi.IsToggledOn(ui.OpenFlyout(), "Card30"), "The running 30-minute session must be the selected card.");

        AwakeUi.InvokeInFlyout(ui.OpenFlyout(), "StopButton");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "flyout passive mode");
        AwakeUi.WaitForPowerState(false, false);
        ui.WaitForProcess(true);
    }
}
