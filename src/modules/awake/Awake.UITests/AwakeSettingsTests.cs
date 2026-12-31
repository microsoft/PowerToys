// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Microsoft.PowerToys.Awake.UITests;

[TestClass]
[TestCategory("Awake")]
public sealed class AwakeSettingsTests : UITestBase
{
    private static readonly string[] DefaultTrayIntervals = ["30 minutes", "1 hour", "2 hours"];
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

    [ClassCleanup]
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
        ui.SelectMode(AwakeUi.Indefinite, 1);
        AwakeUi.WaitForPowerState(true, false);
        ui.Enable(false);
        Assert.IsFalse(ui.ModeCombo().IsEnabled, "Disabled Awake must disable mode configuration.");
        Assert.IsFalse(ui.DisplayToggle().IsEnabled, "Disabled Awake must disable display configuration.");
        AwakeUi.WaitForPowerState(false, false);
        ui.Enable(true);
        Assert.IsTrue(ui.ModeCombo().IsEnabled, "Enabling Awake must enable its mode selector.");
        AwakeUi.WaitForPowerState(true, false);
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void IndefiniteAndDisplayModesReleaseRequestsWithoutChangingPowerPlan()
    {
        var powerPlan = AwakeUi.ReadPowerPlan();
        Assert.IsFalse(ui.DisplayToggle().IsEnabled, "Passive mode must not allow keeping the screen on.");
        AwakeUi.WaitForPowerState(false, false);
        ui.SelectMode(AwakeUi.Indefinite, 1);
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("Indefinite", StringComparison.Ordinal) && name.Contains("Screen: Off", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplay(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.TrayIcon(name => name.Contains("Screen: On", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplay(false);
        AwakeUi.WaitForPowerState(true, false);
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
        Assert.IsFalse(ui.DisplayToggle().IsEnabled, "Returning to passive must disable display configuration.");
        Assert.AreEqual(powerPlan, AwakeUi.ReadPowerPlan(), "Awake must not alter the active power plan or its settings.");
    }

    [TestMethod]
    public void TimedModeEditsHoursAndMinutesAndHidesExpirationControls()
    {
        ui.SelectMode(AwakeUi.Timed, 2);
        var interval = ui.Settings.Find<Element>(By.AccessibilityId("AwakeIntervalSettingsCard"));
        var hours = interval.Find<TextBox>(By.Name("Hours"));
        var minutes = interval.Find<TextBox>(By.Name("Minutes"));
        ui.Step("Editing the interval to 1 hour and 2 minutes.");
        hours.SetText("1");
        minutes.Focus();
        minutes.SetText("2");
        hours.Focus();
        ui.WaitForSettings(properties => properties["intervalHours"]!.GetValue<int>() == 1 && properties["intervalMinutes"]!.GetValue<int>() == 2, "interval=1h 2m");
        AwakeUi.WaitForPowerState(true, false);
        Assert.IsFalse(ui.Settings.Has(By.AccessibilityId("AwakeExpirationSettingsExpanderDate"), 500), "Timed mode must hide expiration controls.");
        ui.SelectMode(AwakeUi.Passive, 0);
        Assert.IsFalse(ui.Settings.Has(By.AccessibilityId("AwakeIntervalSettingsCard"), 500), "Passive mode must hide interval controls.");
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void IntegratedTimerReturnsToPassiveWithoutStoppingAwake()
    {
        ui.SelectMode(AwakeUi.Timed, 2);
        var activeTime = Stopwatch.StartNew();
        AwakeUi.WaitForPowerState(true, false);

        // Some time after the start, to tell a timer that goes on from one that starts again.
        Thread.Sleep(15_000);
        ui.SetDisplay(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "timer completion returned to passive", 80_000);
        Assert.IsTrue(activeTime.Elapsed >= TimeSpan.FromSeconds(45), $"The one-minute integrated timer ended prematurely after {activeTime.Elapsed}.");
        Assert.IsTrue(activeTime.Elapsed < TimeSpan.FromSeconds(70), $"The display setting restarted the one-minute integrated timer: it took {activeTime.Elapsed}.");
        Assert.IsTrue(ui.ModeCombo().WaitForValue(AwakeUi.Passive, timeoutMS: 15_000), "The Settings mode selector did not reflect timer completion.");
        AwakeUi.WaitForPowerState(false, false);
        ui.WaitForProcess(true);
    }

    [TestMethod]
    public void IntervalGoesOnWhenAwakeIsStartedAgain()
    {
        ui.SelectMode(AwakeUi.Timed, 2);
        ui.Enable(false);
        AwakeUi.UpdateProperties(properties =>
        {
            properties["intervalHours"] = 1;
            properties["intervalMinutes"] = 0;
            properties["intervalStartDateTime"] = DateTimeOffset.Now.AddMinutes(-30).ToString("O", CultureInfo.InvariantCulture);
        });
        ui.Enable(true);
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("29:", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void ScheduleTurnsAwakeOnAndOff()
    {
        // Whole days, so that it is never too early or too late for this test.
        AwakeUi.UpdateProperties(properties =>
        {
            properties["scheduleStart"] = 0;
            properties["scheduleEnd"] = 0;
            properties["scheduleDays"] = 127;
        });
        AwakeUi.SetToggle(ui.Settings.Find<ToggleSwitch>(By.Name("Schedule")), true);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 3, "on by the schedule");
        AwakeUi.WaitForPowerState(true, false);

        var names = CultureInfo.CurrentUICulture.DateTimeFormat;
        var today = ui.Settings.Find<Button>(By.Name(names.GetDayName(DateTime.Today.DayOfWeek)));
        today.Invoke(msPostAction: 0);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "off without this day");
        AwakeUi.WaitForPowerState(false, false);
        today.Invoke(msPostAction: 0);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 3, "on with this day");

        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);

        // Another day does not change what was chosen for this one.
        var tomorrow = DateTime.Today.AddDays(1);
        ui.TrayIcon(name => name.Contains($"Off (Until {tomorrow:M}", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.Settings.Find<Button>(By.Name(names.GetDayName(tomorrow.DayOfWeek))).Invoke(msPostAction: 0);
        ui.TrayIcon(name => name.Contains($"Off (Until {tomorrow.AddDays(1):M}", StringComparison.Ordinal));
        ShellMenu.Dismiss();
    }

    [TestMethod]
    public void ChosenAppTurnsAwakeOnWhileItRuns()
    {
        using (var app = Process.Start("charmap.exe"))
        {
            try
            {
                app.WaitForInputIdle();
                ui.Settings.Find<Button>(By.AccessibilityId("AddAppButton")).Invoke(msPostAction: 0);
                ui.Settings.Find<Element>(By.AccessibilityId("NewApp")).Find<TextBox>(By.AccessibilityId("EditableText")).SetText("charmap");
                ui.Settings.Find<Button>(By.AccessibilityId("AddAppConfirmButton")).Invoke(msPostAction: 0);
                ui.WaitForSettings(properties => properties["apps"]!.AsArray().Count == 1 && properties["mode"]!.GetValue<int>() == 4, "on while charmap.exe runs");
                AwakeUi.WaitForPowerState(true, false);

                ui.SelectMode(AwakeUi.Passive, 0);
                AwakeUi.WaitForPowerState(false, false);
            }
            finally
            {
                app.Kill();
                app.WaitForExit();
            }
        }

        using (var app = Process.Start("charmap.exe"))
        {
            try
            {
                ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 4, "on again within a minute", 80_000);
            }
            finally
            {
                app.Kill();
            }
        }

        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "off without charmap.exe");
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void ClosingTheLidDoesNothingWhileAwakeIsOn()
    {
        const string Nothing = "0x00000000";
        var original = ReadLidActions();

        // Settings has switches for these only on a PC with a lid and a battery.
        AwakeUi.UpdateProperties(properties => properties["keepAwakeWithLidClosed"] = true);
        ui.SelectMode(AwakeUi.Indefinite, 1);
        WaitForLidActions((Nothing, Nothing));

        // Windows acts on a closed lid as soon as the PC is unplugged.
        AwakeUi.UpdateProperties(properties => properties["allowSleepOnBattery"] = true);
        WaitForLidActions((Nothing, original.OnBattery));

        ui.SelectMode(AwakeUi.Passive, 0);
        WaitForLidActions(original);

        static (string PluggedIn, string OnBattery) ReadLidActions()
        {
            // The last two numbers, in all languages.
            var numbers = Regex.Matches(AwakeUi.ReadPowerPlan("/qh SCHEME_CURRENT SUB_BUTTONS LIDACTION"), "0x[0-9a-f]{8}");
            return (numbers[^2].Value, numbers[^1].Value);
        }

        static void WaitForLidActions((string PluggedIn, string OnBattery) expected)
        {
            var result = WaitHelper.WaitForStable(ReadLidActions, actions => actions == expected, 10_000, 2);
            Assert.IsTrue(result.Succeeded, $"Closing the lid should do {expected}, but does {result.LastObservation}.");
        }
    }

    [TestMethod]
    public void AwakeCanBeOffAfterSigningIn()
    {
        ui.SelectMode(AwakeUi.Indefinite, 1);
        AwakeUi.SetToggle(ui.Settings.Find<ToggleSwitch>(By.Name("Turn off when Windows restarts")), true);
        ui.WaitForSettings(properties => properties["turnOffAtRestart"]?.GetValue<bool>() == true, "turn off at restart");

        ui.Enable(false);
        ui.Enable(true);
        AwakeUi.WaitForPowerState(true, false);

        ui.Enable(false);
        Registry.CurrentUser.DeleteSubKey(@"Software\Microsoft\PowerToys\AwakeSession");
        ui.Enable(true);
        ui.WaitForSettings(properties => properties["mode"]?.GetValue<int>() == 0, "off after signing in");
        AwakeUi.WaitForPowerState(false, false);

        ui.TrayCommand("Turn off when Windows restarts");
        ui.WaitForSettings(properties => properties["turnOffAtRestart"]?.GetValue<bool>() == false, "the last mode at restart, from the tray menu");
    }

    [TestMethod]
    public void ExpirableModeEditsDateAndTimeAndAppliesDisplaySetting()
    {
        ui.SelectMode(AwakeUi.Expirable, 3);
        Assert.IsTrue(ui.Settings.Has(By.AccessibilityId("AwakeExpirationSettingsExpanderDate"), 5_000), "Expirable mode must expose the end date picker.");
        Assert.IsTrue(ui.Settings.Has(By.AccessibilityId("AwakeExpirationSettingsExpanderTime"), 5_000), "Expirable mode must expose the end time picker.");
        var original = DateTimeOffset.Parse(AwakeUi.ReadProperties()["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        ui.SetPickerPart("AwakeExpirationSettingsExpanderDate", "YearLoopingSelector", (original.Year + 1).ToString(CultureInfo.InvariantCulture));
        ui.WaitForSettings(
            properties => DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture).Date == original.AddYears(1).Date,
            "edited expiration date");
        var expectedHour = (original.Hour + 1) % 24;
        ui.SetPickerPart("AwakeExpirationSettingsExpanderTime", "HourLoopingSelector", expectedHour.ToString(CultureInfo.InvariantCulture));
        ui.WaitForSettings(
            properties =>
            {
                var expiration = DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture);
                return expiration.Date == original.AddYears(1).Date && expiration.Hour == expectedHour && expiration.Minute == original.Minute;
            },
            "edited expiration time");
        Assert.IsFalse(ui.Settings.Has(By.AccessibilityId("AwakeIntervalSettingsCard"), 500), "Expirable mode must hide duration controls.");
        ui.WaitForSettings(properties => DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture) > DateTimeOffset.Now, "future expiration");
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("Until", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.SetDisplay(true);
        AwakeUi.WaitForPowerState(true, true);
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void FlyoutChangesTheMode()
    {
        var flyout = ui.OpenFlyout();
        flyout.Find<RadioButton>(By.Name("1 hour")).MouseClick();
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 1, "an hour from the flyout");
        AwakeUi.WaitForPowerState(true, false);
        Assert.IsTrue(flyout.Has<RadioButton>(By.Name("1 hour: Awake, Until"), 5_000), "The chosen interval does not say when it ends.");
        var turnOffScreen = flyout.Find<Button>(By.Name("Turn off screen now"));
        Assert.IsTrue(turnOffScreen.WaitForProperty("IsEnabled", "true", 5_000), "The screen cannot be turned off while Awake is on.");

        flyout.Find<CheckBox>(By.Name("Screen on")).MouseClick();
        AwakeUi.WaitForPowerState(true, true);
        flyout.Find<CheckBox>(By.Name("Screen on")).MouseClick();
        AwakeUi.WaitForPowerState(true, false);

        flyout.Find<Button>(By.Name("Stop")).MouseClick();
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "off from the flyout");
        Assert.IsTrue(turnOffScreen.WaitForProperty("IsEnabled", "false", 5_000), "The screen can be turned off while Awake is off.");
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void FlyoutOffersAnyDuration()
    {
        var flyout = ui.OpenFlyout();
        flyout.Find<RadioButton>(By.Name("Custom duration")).MouseClick();
        flyout.Find<Button>(By.Name("1 hour, "));
        KeyboardHelper.SendKeySequence(Key.Num0, Key.Num1, Key.Num0, Key.Num5, Key.Enter);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 1 && properties["intervalMinutes"]!.GetValue<int>() == 5, "1:05 from the flyout");

        flyout.Find<Button>(By.Name("Stop")).MouseClick();
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void FlyoutOffersAnyTimeOfDay()
    {
        var flyout = ui.OpenFlyout();
        flyout.Find<RadioButton>(By.Name("Until a time of day")).MouseClick();
        flyout.Find<Button>(By.Name(", Until "));

        // Half past six in the morning, no matter whether the clock has 12 or 24 hours.
        KeyboardHelper.SendKeySequence(Key.Num0, Key.Num6, Key.Num3, Key.Num0, Key.A, Key.Enter);
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 3 &&
                DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture).LocalDateTime.TimeOfDay == new TimeSpan(6, 30, 0),
            "6:30 from the flyout");

        flyout.Find<Button>(By.Name("Stop")).MouseClick();
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void FlyoutKeepsAwakeWhileAnAppRuns()
    {
        using var app = Process.Start("charmap.exe");
        try
        {
            app.WaitForInputIdle();
            var flyout = ui.OpenFlyout();
            flyout.Find<RadioButton>(By.Name("While an app runs")).MouseClick();
            flyout.Find<Button>(By.Name("Character Map")).MouseClick();
            AwakeUi.WaitForPowerState(true, false);
        }
        finally
        {
            app.Kill();
        }

        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void ShortcutDoesWhatALeftClickDoes()
    {
        KeyboardHelper.SendKeys(Key.LWin, Key.Ctrl, Key.Shift, Key.A);
        AwakeUi.WaitForFlyout(true);
        KeyboardHelper.SendKeys(Key.Enter);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 1, "on from the keyboard");
        AwakeUi.WaitForPowerState(true, false);

        KeyboardHelper.SendKeys(Key.LWin, Key.Ctrl, Key.Shift, Key.A);
        AwakeUi.WaitForFlyout(false);

        Key[] shortcut = [Key.LWin, Key.Ctrl, Key.Shift, Key.K];
        ui.Settings.Find<Element>(By.AccessibilityId("AwakeActivationShortcutSettingsCard")).Find<Button>(By.AccessibilityId("EditButton")).Invoke(msPostAction: 0);
        var save = ui.Settings.Find<Button>(By.AccessibilityId("PrimaryButton"));
        WaitForSettingsInFront();
        KeyboardHelper.SendKeys(shortcut);
        Assert.IsTrue(save.WaitForProperty("IsEnabled", "true", 5_000), "Settings does not accept the shortcut.");
        save.Invoke(msPostAction: 0);
        Assert.IsTrue(save.WaitForGone(5_000), "The shortcut dialog did not close.");
        ui.WaitForSettings(properties => properties["activationShortcut"]?["code"]?.GetValue<int>() == (int)Key.K, "activation shortcut");

        AwakeUi.SetToggle(ui.Settings.Find<ToggleSwitch>(By.Name("Turn on or off with a left-click")), true);
        ui.WaitForSettings(properties => properties["toggleOnLeftClick"]?.GetValue<bool>() == true, "toggle on left click");
        KeyboardHelper.SendKeys(shortcut);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "off from the shortcut");
        AwakeUi.WaitForPowerState(false, false);
        AwakeUi.WaitForFlyout(false);
    }

    [TestMethod]
    public void TrayMenuExposesIntegratedActions()
    {
        var menu = ui.OpenTrayMenu();
        var names = ShellMenu.ReadMenuNames(menu);
        foreach (var caption in new[] { AwakeUi.TrayTimed, AwakeUi.TrayExpiration, AwakeUi.Indefinite, AwakeUi.TrayPassive, "Keep screen on", "Turn off screen now" })
        {
            CollectionAssert.Contains(names.ToArray(), caption, $"Awake's integrated tray menu is missing '{caption}'.");
        }

        CollectionAssert.DoesNotContain(names.ToArray(), "Exit", "Runner-owned Awake must not offer standalone Exit.");
    }

    [TestMethod]
    public void CommandLineChangesTheMode()
    {
        AwakeUi.RunCommand("2h");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 2, "two hours from the command line");
        AwakeUi.WaitForPowerState(true, false);

        AwakeUi.RunCommand("off");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "off from the command line");
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void TrayIconCanBeHidden()
    {
        ui.SelectMode(AwakeUi.Indefinite, 1);
        ui.TrayIcon();
        var toggle = ui.Settings.Find<ToggleSwitch>(By.Name("Show system tray icon"));
        AwakeUi.SetToggle(toggle, false);
        ui.WaitForSettings(properties => properties["showTrayIcon"]?.GetValue<bool>() == false, "hidden tray icon");
        Assert.IsNull(ui.FindTrayIcon(5_000), "Awake's notification icon is still there.");
        AwakeUi.WaitForPowerState(true, false);

        AwakeUi.SetToggle(toggle, true);
        ui.TrayIcon();
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void LeftClickCanTurnAwakeOnAndOff()
    {
        AwakeUi.SetToggle(ui.Settings.Find<ToggleSwitch>(By.Name("Turn on or off with a left-click")), true);
        ui.WaitForSettings(properties => properties["toggleOnLeftClick"]?.GetValue<bool>() == true, "toggle on left click");

        foreach (var isOn in (bool[])[true, false])
        {
            var icon = ui.TrayIcon();
            MouseHelper.LeftClickAt(icon.X + (icon.Width / 2), icon.Y + (icon.Height / 2));
            ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == (isOn ? 1 : 0), $"left click, on={isOn}");
            AwakeUi.WaitForPowerState(isOn, false);
        }

        ui.OpenTrayMenu();
        ShellMenu.Dismiss();
    }

    [TestMethod]
    public void TraySettingsOpensTheAwakePage()
    {
        ui.Settings.Find<NavigationViewItem>(By.AccessibilityId("DashboardNavItem")).Invoke(msPostAction: 0);
        var left = WaitHelper.WaitForStable(() => ui.Settings.Has(By.AccessibilityId("AwakeEnableSettingsCard"), 0), isOpen => !isOpen, 10_000, 2);
        Assert.IsTrue(left.Succeeded, "Settings did not leave the Awake page.");
        ui.TrayCommand("Settings");
        Assert.IsTrue(ui.Settings.Has(By.AccessibilityId("AwakeEnableSettingsCard"), 15_000), "The tray menu did not open the Awake page.");
    }

    [TestMethod]
    public void TrayOffersTheNextHoursAsExpiration()
    {
        var end = DateTime.Today.AddHours(DateTime.Now.Hour + 3);
        var caption = end.ToString("t", CultureInfo.CurrentCulture);
        var submenu = ui.OpenTraySubmenu(AwakeUi.TrayExpiration, caption);
        Assert.HasCount(12, ShellMenu.ReadMenuNames(submenu));
        AwakeUi.ClickMenuItem(submenu, caption);
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 3 &&
                DateTimeOffset.Parse(properties["expirationDateTime"]!.GetValue<string>(), CultureInfo.InvariantCulture).LocalDateTime == end,
            $"tray expiration={caption}");
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayIcon(name => name.Contains("Until", StringComparison.Ordinal));
        ShellMenu.Dismiss();
        ui.TrayCommand(AwakeUi.TrayPassive);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "tray passive mode");
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void TrayOffersTheIntervalsFromSettings()
    {
        ui.Step("Adding an interval of 15 minutes.");
        ui.Settings.Find<Button>(By.AccessibilityId("AddTrayTimeButton")).Invoke(msPostAction: 0);
        ui.Settings.Find<TextBox>(By.Name("Minutes")).SetText("15");
        ui.Settings.Find<TextBox>(By.Name("Hours")).Focus();
        ui.Settings.Find<Button>(By.AccessibilityId("AddTrayTimeConfirmButton")).Invoke(msPostAction: 0);
        ui.WaitForSettings(properties => properties["customTrayTimes"]!["15 minutes"]?.GetValue<int>() == 900, "tray interval of 15 minutes");
        var submenu = ui.OpenTraySubmenu(AwakeUi.TrayTimed, "15 minutes");
        CollectionAssert.AreEqual(DefaultTrayIntervals.Prepend("15 minutes").ToArray(), ShellMenu.ReadMenuNames(submenu).ToArray());
        AwakeUi.ClickMenuItem(submenu, "15 minutes");
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalMinutes"]!.GetValue<int>() == 15, "tray interval=15 minutes");
        AwakeUi.WaitForPowerState(true, false);
        ui.SelectMode(AwakeUi.Passive, 0);
        AwakeUi.WaitForPowerState(false, false);
    }

    [TestMethod]
    public void TrayModesDisplayAndDefaultIntervalsUpdateSettingsLive()
    {
        ui.TrayCommand(AwakeUi.Indefinite);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 1, "tray indefinite mode");
        AwakeUi.WaitForPowerState(true, false);
        ui.TrayCommand("Keep screen on");
        ui.WaitForSettings(properties => properties["keepDisplayOn"]!.GetValue<bool>(), "tray display on");
        AwakeUi.WaitForPowerState(true, true);
        var submenu = ui.OpenTraySubmenu(AwakeUi.TrayTimed, "30 minutes");
        CollectionAssert.AreEquivalent(DefaultTrayIntervals, ShellMenu.ReadMenuNames(submenu).ToArray());
        AwakeUi.ClickMenuItem(submenu, "30 minutes");
        ui.WaitForSettings(
            properties => properties["mode"]!.GetValue<int>() == 2 && properties["intervalHours"]!.GetValue<int>() == 0 &&
                properties["intervalMinutes"]!.GetValue<int>() == 30,
            "tray interval=30 minutes");
        AwakeUi.WaitForPowerState(true, true);
        Assert.IsTrue(ShellMenu.ReadMenuNames(ui.OpenTrayMenu()).Any(name => name.EndsWith("remaining", StringComparison.Ordinal)), "Awake's tray menu does not show the time that is left.");
        ShellMenu.Dismiss();
        ui.TrayCommand(AwakeUi.TrayPassive);
        ui.WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "tray passive mode");
        AwakeUi.WaitForPowerState(false, false);
        ui.WaitForProcess(true);
    }

    private void WaitForSettingsInFront() =>
        Assert.IsTrue(
            WindowControl.WaitForForeground(new IntPtr(Session.WindowHandle), requiredConsecutiveMatches: 2),
            $"Settings should have the keyboard: {WindowControl.GetForegroundWindowInfo()}");
}
