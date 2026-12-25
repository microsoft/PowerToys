// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Microsoft.LightSwitch.UITests;

internal sealed class TestHelper
{
    public const string ServiceProcess = "PowerToys.LightSwitchService";
    private readonly Session window;
    private readonly TestContext context;
    private Session ui;
    private LogCursor? scheduleUpdate;

    public TestHelper(Session window, TestContext context)
    {
        this.window = window;
        this.context = context;
        ui = window;
    }

    public static void AssertLanguagePrerequisites()
    {
        string? settingsLanguage = null;
        string path = Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, "language.json");
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var settings = JsonDocument.Parse(stream);
            if (settings.RootElement.TryGetProperty("language", out var language))
            {
                settingsLanguage = language.GetString();
            }
        }

        AssertLanguagePrerequisites(CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture, settingsLanguage);
    }

    internal static void AssertLanguagePrerequisites(CultureInfo uiCulture, CultureInfo formatCulture, string? settingsLanguage)
    {
        Assert.AreEqual("en", uiCulture.TwoLetterISOLanguageName, $"Light Switch UI tests require an English Windows display language; current UI culture is '{uiCulture.Name}'.");
        Assert.AreEqual("en", formatCulture.TwoLetterISOLanguageName, $"Light Switch UI tests require English regional formats shared by Settings and the test process; current format culture is '{formatCulture.Name}'.");
        Assert.IsTrue(
            string.IsNullOrEmpty(settingsLanguage) || settingsLanguage.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                settingsLanguage.StartsWith("en-", StringComparison.OrdinalIgnoreCase),
            $"Set the PowerToys Settings language to English or the system default before running Light Switch UI tests; language.json selects '{settingsLanguage}'.");
    }

    public void Navigate()
    {
        Step("Navigating to Light Switch settings");
        if (!window.Has(By.AccessibilityId("LightSwitchNavItem"), 500))
        {
            window.Find<NavigationViewItem>(By.AccessibilityId("SystemToolsNavItem")).Invoke(msPostAction: 0);
        }

        window.Find<NavigationViewItem>(By.AccessibilityId("LightSwitchNavItem"), 10_000).Invoke(msPostAction: 0);
        window.Find<ToggleSwitch>(By.AccessibilityId("Toggle_LightSwitch"), 10_000);
        ui = Session.FromProcess(window.ProcessId.ToString(CultureInfo.InvariantCulture), PowerToysModule.PowerToysSettings);
    }

    public void SetEnabled(bool enabled)
    {
        Step($"Setting module enabled={enabled} through Settings IPC");
        var toggle = ui.Find<ToggleSwitch>(By.AccessibilityId("Toggle_LightSwitch"));
        if (toggle.IsOn != enabled)
        {
            toggle.Invoke(msPostAction: 0);
        }

        VerifyEnabled(enabled);
    }

    public void VerifyEnabled(bool enabled)
    {
        var toggle = ui.Find<ToggleSwitch>(By.AccessibilityId("Toggle_LightSwitch"));
        Assert.IsTrue(toggle.WaitForProperty("ToggleState", enabled ? "On" : "Off", 10_000), "The enable switch did not reflect the requested state.");
        var service = WaitHelper.WaitForStable(
            ObserveService,
            pids => enabled ? pids!.Length == 1 : pids!.Length == 0,
            timeoutMS: 20_000,
            requiredConsecutiveMatches: 3,
            pollIntervalMS: 250);
        Assert.IsTrue(service.Succeeded, $"Settings enabled={enabled}, but service PIDs were [{string.Join(", ", service.LastObservation ?? [])}]. Check RunnerLogs for rejected Settings IPC.");
    }

    public Key[] ReadShortcut()
    {
        Step("Reading the configured activation shortcut");
        ui.Find(By.AccessibilityId("Shortcut_LightSwitch"));
        var buttons = ui.FindAll<Button>(By.AccessibilityId("EditButton"));
        Assert.HasCount(1, buttons, "The Light Switch page should contain exactly one shortcut editor.");
        string text = buttons[0].HelpText;
        Assert.IsFalse(string.IsNullOrWhiteSpace(text), "The shortcut HelpText must not be empty.");
        var keys = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.ToLowerInvariant() switch
            {
                "win" or "windows" => Key.LWin,
                "ctrl" or "control" => Key.Ctrl,
                "shift" => Key.Shift,
                "alt" => Key.Alt,
                _ => Enum.Parse<Key>(token, ignoreCase: true),
            }).ToArray();
        Assert.IsTrue(keys.Any(key => key is >= Key.A and <= Key.Z), $"Shortcut '{text}' must include a main key.");
        Step($"Shortcut from Settings: {text}");
        return keys;
    }

    public void SelectMode(string setting, string itemId, string caption)
    {
        Step($"Selecting schedule mode {setting}");
        var combo = ui.Find<ComboBox>(By.AccessibilityId("ModeSelection_LightSwitch"));
        if (combo.SelectedText != caption)
        {
            scheduleUpdate = new LogCursor();
            combo.Invoke(msPostAction: 0);
            ui.Find(By.AccessibilityId(itemId), 10_000).Invoke(msPostAction: 0);
        }

        Assert.IsTrue(combo.WaitForValue(caption, timeoutMS: 10_000), $"The mode selector must display '{caption}'.");
        WaitForSetting("scheduleMode", setting);
    }

    public TimelineState EnableSolarModeViaCliAndWaitForServiceCache(int expectedFixedLight, int expectedFixedDark)
    {
        Step("Enabling SunsetToSunrise through PowerToys.LightSwitch.Cli.exe");
        string cliPath = ResolveRunningCliPath();
        Assert.IsTrue(File.Exists(cliPath), $"Expected Light Switch CLI at '{cliPath}'.");

        var startInfo = new ProcessStartInfo
        {
            FileName = cliPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("schedule");
        startInfo.ArgumentList.Add("enable");
        startInfo.ArgumentList.Add("--mode");
        startInfo.ArgumentList.Add("sunset-to-sunrise");
        startInfo.ArgumentList.Add("--json");

        using var process = Process.Start(startInfo);
        Assert.IsNotNull(process, $"Failed to start '{cliPath}'.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        // The service schedule queue allows 55s and the CLI client allows 60s; wait past
        // the full command budget so the test captures the CLI's own result or timeout JSON.
        const int CliCommandTimeoutMs = 75_000;
        if (!process.WaitForExit(CliCommandTimeoutMs))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process exited before Kill ran.
            }

            Assert.Fail($"'{cliPath}' did not exit within {CliCommandTimeoutMs / 1000} seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        Assert.AreEqual(0, process.ExitCode, $"Light Switch CLI failed (exit {process.ExitCode}). stdout='{stdout}' stderr='{stderr}'");

        using var response = JsonDocument.Parse(stdout);
        Assert.IsTrue(response.RootElement.GetProperty("success").GetBoolean(), $"Light Switch CLI returned failure JSON: {stdout}");
        Assert.AreEqual(
            "SunsetToSunrise",
            response.RootElement.GetProperty("state").GetProperty("scheduleMode").GetString(),
            $"Light Switch CLI did not report SunsetToSunrise: {stdout}");

        Step("Waiting for LightSwitchService to replace lightTime/darkTime with calculated solar times while preserving fixed times");
        var persisted = WaitHelper.WaitForStable(
            () => (
                Mode: ReadSetting<string>("scheduleMode"),
                Light: ReadSetting<int>("lightTime"),
                Dark: ReadSetting<int>("darkTime"),
                FixedLight: ReadSetting<int>("fixedLightTime"),
                FixedDark: ReadSetting<int>("fixedDarkTime")),
            state => state.Mode == "SunsetToSunrise" &&
                     state.Light is >= 0 and < 1440 &&
                     state.Dark is >= 0 and < 1440 &&
                     state.Light != state.Dark &&
                     (state.Light != expectedFixedLight || state.Dark != expectedFixedDark) &&
                     state.FixedLight == expectedFixedLight &&
                     state.FixedDark == expectedFixedDark,
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 2,
            pollIntervalMS: 200,
            shouldRetryException: IsSettingsWriteInProgress);
        Assert.IsTrue(
            persisted.Succeeded,
            $"LightSwitchService did not persist solar cache distinct from fixed times ({expectedFixedLight}/{expectedFixedDark}); last={persisted.LastObservation}; error={persisted.LastException?.Message}.");

        var combo = ui.Find<ComboBox>(By.AccessibilityId("ModeSelection_LightSwitch"));
        Assert.IsTrue(
            combo.WaitForValue("Sunset to sunrise", timeoutMS: 15_000),
            "Settings UI did not reload Sunset to sunrise after the Light Switch CLI update.");

        int solarLight = persisted.LastObservation.Light + ReadSetting<int>("sunrise_offset");
        int solarDark = persisted.LastObservation.Dark + ReadSetting<int>("sunset_offset");
        return WaitForTimeline(solarLight, solarDark);
    }

    internal static string ResolveCliPath(string runningProcessPath)
    {
        Assert.IsFalse(string.IsNullOrWhiteSpace(runningProcessPath), "Cannot resolve Light Switch CLI without the running process path.");
        string? subDirectory = Path.GetDirectoryName(runningProcessPath);
        string? installRoot = subDirectory is null ? null : Path.GetDirectoryName(subDirectory);
        Assert.IsFalse(string.IsNullOrWhiteSpace(installRoot), $"Cannot resolve PowerToys root from '{runningProcessPath}'.");
        return Path.Combine(installRoot, "PowerToys.LightSwitch.Cli.exe");
    }

    private string ResolveRunningCliPath()
    {
        using var settingsProcess = Process.GetProcessById(window.ProcessId);
        return ResolveCliPath(settingsProcess.MainModule?.FileName ?? string.Empty);
    }

    public void SetThemeTargets(bool system, bool apps)
    {
        SetCheck("ChangeSystemCheckbox_LightSwitch", system);
        WaitForSetting("changeSystem", system);
        SetCheck("ChangeAppsCheckbox_LightSwitch", apps);
        WaitForSetting("changeApps", apps);
    }

    public void SendShortcut(bool expectThemeChange = true)
    {
        var keys = ReadShortcut();
        RequireForeground();
        var logs = new LogCursor();
        Step($"Sending one theme-toggle chord: {string.Join(" + ", keys)}");
        KeyboardHelper.SendKeys(keys);
        var received = WaitHelper.WaitForStable(
            () => logs.ReadNew(),
            text => text!.Contains("[Light Switch] Hotkey triggered: Toggle Theme", StringComparison.Ordinal),
            timeoutMS: 20_000,
            pollIntervalMS: 250);
        Assert.IsTrue(received.Succeeded, $"The Runner did not acknowledge the single shortcut. Foreground: {WindowControl.GetForegroundWindowInfo()}. New LightSwitch logs:\n{received.LastObservation}");

        if (!expectThemeChange)
        {
            // The service owns the queued toggle. Confirm it processed the no-target request
            // before checking that the theme stayed unchanged; never resend the chord.
            var completed = WaitHelper.WaitForStable(
                () => logs.ReadNew(),
                text => text!.Contains("[LightSwitchService] Toggle failed: No theme targets are enabled in Light Switch settings.", StringComparison.Ordinal),
                timeoutMS: 120_000,
                pollIntervalMS: 250);
            Assert.IsTrue(completed.Succeeded, $"The service did not reject the no-target shortcut. New LightSwitch logs:\n{completed.LastObservation}");
        }
    }

    public void WaitForTheme(ThemeState expected, int timeoutMS = 30_000)
    {
        Step($"Waiting for HKCU theme state {expected}");
        var result = WaitHelper.WaitForStable(
            TestState.ReadTheme,
            theme => theme == expected,
            timeoutMS: timeoutMS,
            requiredConsecutiveMatches: 3,
            pollIntervalMS: 250);
        Assert.IsTrue(result.Succeeded, $"Expected HKCU theme {expected}, observed {result.LastObservation}.");
    }

    public void AssertThemeUnchanged(ThemeState expected)
    {
        Step($"Verifying both themes remain {expected} throughout five seconds after the service rejected the no-target shortcut");
        var watch = Stopwatch.StartNew();
        do
        {
            Assert.AreEqual(expected, TestState.ReadTheme(), "A theme changed with both target checkboxes unchecked.");
            Assert.HasCount(1, ObserveService(), "The negative hotkey check requires the LightSwitch service to remain alive.");
            Thread.Sleep(100);
        }
        while (watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    public void ChangeTime(string pickerId)
    {
        Step($"Opening {pickerId}");
        scheduleUpdate = new LogCursor();
        RequireForeground();
        FindDescendant<Button>(pickerId, "Button").Invoke(msPostAction: 0);
        var flyout = WindowsFinder.WaitForPopupContaining(
            window.ProcessId,
            By.AccessibilityId("MinuteLoopingSelector"),
            timeoutMS: 10_000);
        Assert.IsNotNull(flyout, $"The {pickerId} time picker did not expose its popup window.");
        var minute = flyout.Find(By.AccessibilityId("MinuteLoopingSelector"), 10_000);
        Step($"Moving the minute selection in {pickerId}");
        Assert.IsTrue(
            WindowControl.WaitForForeground(new IntPtr(flyout.WindowHandle), 5_000, 2),
            $"The {pickerId} time picker could not gain foreground. Current foreground: {WindowControl.GetForegroundWindowInfo()}.");
        minute.Click(msPostAction: 0);
        KeyboardHelper.SendKeys(Key.Up);
        flyout.Find<Button>(By.AccessibilityId("AcceptButton"), 10_000).Invoke(msPostAction: 0);
        var closed = WaitHelper.WaitForStable(
            () => WindowControl.EnumerateProcessWindows([window.ProcessId])
                .Any(candidate => candidate.Hwnd.ToInt64() == flyout.WindowHandle && candidate.IsVisible),
            visible => !visible,
            timeoutMS: 10_000,
            requiredConsecutiveMatches: 2,
            pollIntervalMS: 100);
        Assert.IsTrue(closed.Succeeded, "The time picker flyout did not close after accepting.");
    }

    public int WaitForChangedTime(string name, int previous)
    {
        var changed = WaitHelper.WaitForStable(
            () => ReadSetting<int>(name),
            value => value != previous && value is >= 0 and < 1440,
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 2,
            shouldRetryException: IsSettingsWriteInProgress);
        Assert.IsTrue(changed.Succeeded, $"{name} was not persisted after the UI edit; before={previous}, last={changed.LastObservation}.");
        return changed.LastObservation;
    }

    public void SetNumber(string id, int value)
    {
        Step($"Setting {id} to {value} through its UIA range-value pattern");
        scheduleUpdate = new LogCursor();
        var number = ui.Find(By.AccessibilityId(id));
        WinappCli.InvokeAssertSuccess("ui", "set-value", number.Selector, value.ToString(CultureInfo.InvariantCulture), ui.TargetFlag, ui.TargetValue);
    }

    public TimelineState WaitForTimeline(int start, int end)
    {
        var timeline = ui.Find(By.AccessibilityId("Timeline_LightSwitch"), 10_000);
        var result = WaitHelper.WaitForStable(
            () => timeline.HelpText,
            text => TryReadTimeline(text, out var state) && state.Start == start && state.End == end,
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 2,
            pollIntervalMS: 200);
        Assert.IsTrue(result.Succeeded, $"Timeline must show Start={start}, End={end} minutes; last HelpText='{result.LastObservation}'.");
        Assert.IsTrue(TryReadTimeline(result.LastObservation, out var actual));
        return actual;
    }

    public TimelineState WaitForPersistedTimeline()
    {
        WaitForSettingsChangeNotification();
        int light = ReadSetting<int>("lightTime");
        int dark = ReadSetting<int>("darkTime");
        Assert.IsTrue(light is >= 0 and < 1440 && dark is >= 0 and < 1440 && light != dark, $"Sun times must be distinct valid minutes: {light}/{dark}.");
        return WaitForTimeline(light + ReadSetting<int>("sunrise_offset"), dark + ReadSetting<int>("sunset_offset"));
    }

    public void WaitForScheduledTheme()
    {
        WaitForSettingsChangeNotification();
        string mode = ReadSetting<string>("scheduleMode");
        Assert.IsTrue(mode is "FixedHours" or "SunsetToSunrise", "This check requires an active time schedule.");
        int light = ReadSetting<int>("lightTime") + (mode == "SunsetToSunrise" ? ReadSetting<int>("sunrise_offset") : 0);
        int dark = ReadSetting<int>("darkTime") + (mode == "SunsetToSunrise" ? ReadSetting<int>("sunset_offset") : 0);
        Step($"Waiting for native scheduler to apply boundaries {light}/{dark} to both HKCU themes");
        var result = WaitHelper.WaitForStable(
            () =>
            {
                int now = (DateTime.Now.Hour * 60) + DateTime.Now.Minute;
                bool isLight = light < dark ? now >= light && now < dark : now >= light || now < dark;
                return (Actual: TestState.ReadTheme(), Expected: new ThemeState(isLight ? 1 : 0, isLight ? 1 : 0));
            },
            state => state.Actual == state.Expected,
            timeoutMS: 30_000,
            requiredConsecutiveMatches: 3,
            pollIntervalMS: 500);
        Assert.IsTrue(result.Succeeded, $"Native schedule did not reach the expected HKCU theme state: {result.LastObservation}.");
    }

    public void OpenLocation()
    {
        Step("Opening the location dialog");
        RequireForeground();
        ui.Find<Button>(By.AccessibilityId("SetLocationButton_LightSwitch")).Invoke(msPostAction: 0);
        var ready = WaitHelper.WaitForStable(
            () =>
            {
                var consent = TryGetLocationConsentPrompt();
                if (consent is not null)
                {
                    return (Consent: consent, DialogOpen: false);
                }

                return (Consent: consent, DialogOpen: ui.Has(By.AccessibilityId("LatitudeBox_LightSwitch"), 0));
            },
            state => state.Consent is not null || state.DialogOpen,
            timeoutMS: 30_000,
            pollIntervalMS: 250);
        Assert.IsTrue(ready.Succeeded, $"The location dialog did not appear. Foreground: {WindowControl.GetForegroundWindowInfo()}.");
        Assert.IsNull(
            ready.LastObservation.Consent,
            $"Opening the location dialog should not trigger Windows location consent before Find location is invoked. Foreground: {ready.LastObservation.Consent}.");

        ui.Find(By.AccessibilityId("LatitudeBox_LightSwitch"), 20_000);
        ui.Find(By.AccessibilityId("LongitudeBox_LightSwitch"));
    }

    public void DetectLocation()
    {
        Step("Requesting the real Windows geolocation provider");

        // Windows requires foreground ownership when requesting location consent.
        RequireForeground();
        var sync = ui.Find<Button>(By.AccessibilityId("SyncLocationButton_LightSwitch"));
        Assert.IsTrue(
            sync.GetProperty("IsEnabled").Equals("true", StringComparison.OrdinalIgnoreCase),
            "SyncLocationButton_LightSwitch should start enabled when the location dialog opens.");

        sync.Invoke(msPostAction: 0);
        var initial = WaitHelper.WaitForStable(
            () =>
            {
                var consent = TryGetLocationConsentPrompt();
                if (consent is not null)
                {
                    return (Consent: consent, Ready: string.Empty, Error: string.Empty, Times: false);
                }

                return (Consent: consent, Ready: sync.GetProperty("IsEnabled"), Error: ReadLocationError(), Times: HasSunTimes());
            },
            state => state.Consent is not null || IsGeolocationCompleted(state.Ready, state.Error, state.Times),
            timeoutMS: 30_000,
            pollIntervalMS: 250);
        Assert.IsTrue(initial.Succeeded, $"Geolocation did not complete or prompt for consent within 30s: {initial.LastObservation}. Foreground: {WindowControl.GetForegroundWindowInfo()}.");

        (string Ready, string Error, bool Times) outcome;
        if (initial.LastObservation.Consent is { } prompt)
        {
            GrantLocationConsent(prompt);
            var afterConsent = WaitHelper.WaitForStable(
                () => (Ready: sync.GetProperty("IsEnabled"), Error: ReadLocationError(), Times: HasSunTimes()),
                state => IsGeolocationCompleted(state.Ready, state.Error, state.Times),
                timeoutMS: 30_000,
                pollIntervalMS: 250);
            Assert.IsTrue(afterConsent.Succeeded, $"Geolocation did not complete within 30s after granting consent: {afterConsent.LastObservation}.");
            outcome = afterConsent.LastObservation;
        }
        else
        {
            outcome = (initial.LastObservation.Ready, initial.LastObservation.Error, initial.LastObservation.Times);
        }

        if (IsLocationServicesUnavailableError(outcome.Error))
        {
            // Settings reports unavailability when Windows has no location provider or access is disabled (for example ARM64 CI VMs).
            // Manual coordinates are not a substitute, so report the prerequisite instead of passing or failing.
            Assert.Inconclusive($"Geolocation prerequisite unavailable: {outcome.Error}. Enable Windows location services and provide a location source.");
        }

        Assert.AreEqual(string.Empty, outcome.Error, $"Windows geolocation did not supply a position: {outcome.Error}. This is not a successful location-sync test.");
        Assert.IsTrue(outcome.Times, "A successful geolocation request must expose both sunrise and sunset.");
    }

    internal static bool IsLocationServicesUnavailableError(string? error) =>
        !string.IsNullOrEmpty(error) &&
        error.Contains("Location services unavailable", StringComparison.OrdinalIgnoreCase);

    public SunTimes WaitForSunTimes()
    {
        Step("Reading both calculated sun times from the location dialog");
        var ready = WaitHelper.WaitForStable(HasSunTimes, value => value, timeoutMS: 15_000, requiredConsecutiveMatches: 2, pollIntervalMS: 200);
        Assert.IsTrue(ready.Succeeded, $"The location dialog must show nonblank sunrise and sunset. Error: {ReadLocationError()}");
        string sunrise = ui.Find(By.AccessibilityId("SunriseText_LightSwitch")).GetValue();
        string sunset = ui.Find(By.AccessibilityId("SunsetText_LightSwitch")).GetValue();
        Assert.IsTrue(DateTime.TryParse(sunrise, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var light), $"Cannot parse sunrise '{sunrise}' with '{CultureInfo.CurrentCulture.Name}'; Settings and the test process must use the same English regional formats.");
        Assert.IsTrue(DateTime.TryParse(sunset, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var dark), $"Cannot parse sunset '{sunset}' with '{CultureInfo.CurrentCulture.Name}'; Settings and the test process must use the same English regional formats.");
        return new SunTimes((light.Hour * 60) + light.Minute, (dark.Hour * 60) + dark.Minute);
    }

    public void SaveLocation()
    {
        Step("Saving the location dialog through Settings IPC");
        scheduleUpdate = new LogCursor();
        var save = ui.Find<Button>(By.AccessibilityId("PrimaryButton"));
        Assert.AreEqual("true", save.GetProperty("IsEnabled").ToLowerInvariant(), "Valid calculated coordinates must enable Save.");
        save.Invoke(msPostAction: 0);
        Assert.IsTrue(save.WaitForGone(10_000), "The location dialog did not close after saving.");
    }

    public void AssertSavedSunTimes(SunTimes times)
    {
        WaitForSetting("lightTime", times.Sunrise);
        WaitForSetting("darkTime", times.Sunset);
        WaitForTimeline(times.Sunrise, times.Sunset);
    }

    public void WaitForSetting<T>(string name, T expected)
    {
        Step($"Waiting for Runner-persisted {name}={expected}");
        var result = WaitHelper.WaitForStable(
            () => ReadSetting<T>(name),
            value => EqualityComparer<T>.Default.Equals(value, expected),
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 2,
            pollIntervalMS: 200,
            shouldRetryException: IsSettingsWriteInProgress);
        Assert.IsTrue(result.Succeeded, $"Settings IPC did not persist {name}={expected}; last={result.LastObservation}; read error={result.LastException?.Message}.");
    }

    public static T ReadSetting<T>(string name)
    {
        using var stream = new FileStream(TestState.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("properties").GetProperty(name).GetProperty("value").Deserialize<T>()!;
    }

    public static void StopProcesses() =>
        StopProcesses(process => WindowControl.TryKillProcessTreeByNameAndWait(process, 15_000));

    internal static void StopProcesses(Func<string, bool> stopProcess)
    {
        var failed = new List<string>();
        foreach (string process in new[] { "PowerToys", "PowerToys.Settings", ServiceProcess })
        {
            if (!stopProcess(process))
            {
                failed.Add(process);
            }
        }

        Assert.HasCount(0, failed, $"Could not stop test-owned processes before restoring settings/themes: {string.Join(", ", failed)}.");
    }

    public void SaveFailureState()
    {
        string directory = context.TestResultsDirectory ?? throw new InvalidOperationException("A results directory is required for failure evidence.");
        string prefix = Path.Combine(directory, $"LightSwitch-{context.TestName}");
        var result = WinappCli.Invoke("ui", "inspect", ui.TargetFlag, ui.TargetValue, "--json", "-d", "14");
        File.WriteAllText(prefix + "-uia.json", result.StdOut + Environment.NewLine + result.StdErr);
        context.AddResultFile(prefix + "-uia.json");
        File.Copy(TestState.SettingsPath, prefix + "-settings.json", overwrite: true);
        context.AddResultFile(prefix + "-settings.json");
        File.WriteAllText(prefix + "-state.txt", $"Theme: {TestState.ReadTheme()}\nService PIDs: {string.Join(", ", ObserveService())}\nForeground: {WindowControl.GetForegroundWindowInfo()}");
        context.AddResultFile(prefix + "-state.txt");

        const string ConsentPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
        const string PolicyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors";
        var locationState = new
        {
            MachineConsent = Registry.GetValue($@"HKEY_LOCAL_MACHINE\{ConsentPath}", "Value", null),
            UserConsent = Registry.GetValue($@"HKEY_CURRENT_USER\{ConsentPath}", "Value", null),
            DesktopConsent = Registry.GetValue($@"HKEY_CURRENT_USER\{ConsentPath}\NonPackaged", "Value", null),
            ServiceEnabled = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\lfsvc\Service\Configuration", "Status", null),
            ServiceStart = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\lfsvc", "Start", null),
            PolicyDisableLocation = Registry.GetValue(PolicyPath, "DisableLocation", null),
            PolicyDisableProvider = Registry.GetValue(PolicyPath, "DisableWindowsLocationProvider", null),
        };
        File.WriteAllText(prefix + "-location.json", JsonSerializer.Serialize(locationState));
        context.AddResultFile(prefix + "-location.json");
    }

    private void SetCheck(string id, bool expected)
    {
        Step($"Setting {id}={expected}");
        var check = ui.Find<CheckBox>(By.AccessibilityId(id));
        string state = check.GetProperty("ToggleState");
        Assert.IsTrue(state is "On" or "Off", $"Cannot determine checkbox state for {id}: '{state}'.");
        if ((state == "On") != expected)
        {
            check.Invoke(msPostAction: 0);
        }

        Assert.IsTrue(check.WaitForProperty("ToggleState", expected ? "On" : "Off", 10_000), $"{id} did not reach the requested state.");
    }

    private void RequireForeground()
    {
        Step("Establishing Settings foreground ownership");
        Assert.IsTrue(
            WindowControl.WaitForForeground(new IntPtr(window.WindowHandle), 10_000, requiredConsecutiveMatches: 3),
            $"Settings must own foreground for this interaction. Observed {WindowControl.GetForegroundWindowInfo()}.");
    }

    private T FindDescendant<T>(string parentId, string type)
        where T : Element, new()
    {
        var parent = ui.Find(By.AccessibilityId(parentId));

        // Element.Find currently searches the entire session, not the parent's subtree.
        var tree = WinappCli.InvokeJson("ui", "inspect", parent.Selector, ui.TargetFlag, ui.TargetValue, "--json", "-d", "8");
        var selectors = new List<string>();
        CollectSelectors(tree, type, selectors);
        Assert.HasCount(1, selectors, $"Expected one {type} below {parentId}; inspect={tree}.");
        return ui.Find<T>(By.Slug(selectors[0]));
    }

    private static void CollectSelectors(JsonElement node, string type, List<string> selectors, string? name = null)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("type", out var controlType) && controlType.GetString() == type &&
                (name is null || (node.TryGetProperty("name", out var controlName) && controlName.GetString() == name)) &&
                node.TryGetProperty("selector", out var selector))
            {
                selectors.Add(selector.GetString()!);
            }

            foreach (var property in node.EnumerateObject())
            {
                CollectSelectors(property.Value, type, selectors, name);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in node.EnumerateArray())
            {
                CollectSelectors(child, type, selectors, name);
            }
        }
    }

    private void WaitForSettingsChangeNotification()
    {
        Assert.IsNotNull(scheduleUpdate, "A real Settings edit must precede the native scheduling check.");
        Step("Waiting for the LightSwitch service's debounced settings change notification");

        // This marker confirms notification only. The subsequent theme checks
        // wait for the worker to apply the changed schedule.
        var result = WaitHelper.WaitForStable(
            () => scheduleUpdate.ReadNew(),
            text => text!.Contains("[LightSwitchSettings] Settings file stabilized, notifying worker.", StringComparison.Ordinal),
            timeoutMS: 20_000,
            pollIntervalMS: 250);
        Assert.IsTrue(result.Succeeded, $"The service did not notify its worker about the changed schedule. New logs:\n{result.LastObservation}");
        Assert.HasCount(1, ObserveService(), "The native scheduler must remain alive after the settings change notification.");
    }

    private bool HasSunTimes()
    {
        foreach (string id in new[] { "SunriseText_LightSwitch", "SunsetText_LightSwitch" })
        {
            var elements = ui.FindAll<Element>(By.AccessibilityId(id), 0);
            if (elements.Count != 1 || !elements[0].Displayed || string.IsNullOrWhiteSpace(elements[0].GetValue()))
            {
                return false;
            }
        }

        return true;
    }

    private string ReadLocationError()
    {
        var errors = ui.FindAll<Element>(By.AccessibilityId("LocationErrorText"), 0);
        return errors.Count == 1 && errors[0].Displayed ? errors[0].GetValue() : string.Empty;
    }

    private static WindowControl.ForegroundWindowInfo? TryGetLocationConsentPrompt()
    {
        // PickerHost's UWP dialog can own foreground without appearing in EnumWindows.
        var foreground = WindowControl.GetForegroundWindowInfo();
        if (foreground.ProcessName.Equals("PickerHost", StringComparison.OrdinalIgnoreCase) &&
            foreground.ClassName == "Shell_SystemDialog" &&
            foreground.Title == "Let Windows and apps access your location?")
        {
            return foreground;
        }

        return null;
    }

    private void GrantLocationConsent(WindowControl.ForegroundWindowInfo prompt)
    {
        Step("Granting the Windows location consent requested by PowerToys Settings");
        string handle = prompt.Hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);
        WinappCli.InvokeAssertSuccess("ui", "wait-for", "Yes", "-w", handle, "-t", "5000");
        var tree = WinappCli.InvokeJson("ui", "inspect", "-w", handle, "--json", "-d", "8");
        var accept = new List<string>();
        CollectSelectors(tree, "Button", accept, name: "Yes");
        Assert.HasCount(1, accept, "Expected exactly one Yes button in the Windows location consent window.");
        WinappCli.InvokeAssertSuccess("ui", "invoke", accept[0], "-w", handle);
    }

    private static bool IsGeolocationCompleted(string ready, string error, bool times) =>
        ready.Equals("true", StringComparison.OrdinalIgnoreCase) && (times || error.Length > 0);

    private static bool TryReadTimeline(string? helpText, out TimelineState state)
    {
        state = default;
        if (string.IsNullOrWhiteSpace(helpText))
        {
            return false;
        }

        var parts = helpText.Split(';').Select(part => part.Split('=', 2)).Where(part => part.Length == 2)
            .ToDictionary(part => part[0], part => part[1], StringComparer.Ordinal);
        if (parts.TryGetValue("Start", out var start) && parts.TryGetValue("End", out var end) &&
            TimeSpan.TryParse(start, CultureInfo.InvariantCulture, out var light) &&
            TimeSpan.TryParse(end, CultureInfo.InvariantCulture, out var dark))
        {
            state = new TimelineState((int)light.TotalMinutes, (int)dark.TotalMinutes);
            return true;
        }

        return false;
    }

    private static int[] ObserveService()
    {
        var processes = Process.GetProcessesByName(ServiceProcess);
        try
        {
            return processes.Select(process => process.Id).ToArray();
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static bool IsSettingsWriteInProgress(Exception exception) => exception is IOException or JsonException;

    private void Step(string message) => context.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] {message}");

    internal readonly record struct TimelineState(int Start, int End);

    internal readonly record struct SunTimes(int Sunrise, int Sunset);

    private sealed class LogCursor
    {
        private readonly Dictionary<string, long> offsets = LogFiles().ToDictionary(path => path, path => new FileInfo(path).Length, StringComparer.OrdinalIgnoreCase);

        public string ReadNew()
        {
            var text = new System.Text.StringBuilder();
            foreach (string path in LogFiles())
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (offsets.TryGetValue(path, out long offset) && offset <= stream.Length)
                {
                    stream.Position = offset;
                }

                using var reader = new StreamReader(stream);
                text.AppendLine(reader.ReadToEnd());
            }

            return text.ToString();
        }

        private static IEnumerable<string> LogFiles()
        {
            string root = Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, "LightSwitch");
            return Directory.Exists(root) ? Directory.EnumerateFiles(root, "*.log", SearchOption.AllDirectories) : [];
        }
    }
}
