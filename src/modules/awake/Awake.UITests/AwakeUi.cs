// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Awake.UITests;

internal sealed class AwakeUi(TestContext context)
{
    internal const string ProcessName = "PowerToys.Awake";

    // The flyout is a DesktopFlyouts flyout; the library registers its host window class with a
    // per-process suffix. The host is visible only while the flyout is open.
    internal const string FlyoutWindowClassPrefix = "DesktopFlyoutHostClass.";
    internal const string ExitEvent = @"Local\PowerToysAwakeExitEvent-c0d5e305-35fc-4fb5-83ec-f6070cfaf7fe";

    private static readonly string[] ChevronNames = ["hidden icon", "Notification Chevron", "NotificationChevron"];

    private (int X, int Y, bool Pinned)? lastIconClick;

    internal static string SettingsPath => Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, "Awake", "settings.json");

    internal Session Settings => Session.FromProcess("PowerToys.Settings");

    internal static void SeedSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, new JsonObject
        {
            ["name"] = "Awake",
            ["version"] = "1.0",
            ["properties"] = new JsonObject
            {
                ["mode"] = 0,
                ["keepDisplayOn"] = false,
                ["intervalHours"] = 0,
                ["intervalMinutes"] = 1,
                ["expirationDateTime"] = DateTimeOffset.Now.AddDays(1).ToString("O", CultureInfo.InvariantCulture),
                ["customTrayTimes"] = new JsonObject(),
            },
        }.ToJsonString());
    }

    internal static IDisposable PreserveSettings()
    {
        StopProcesses();
        return SettingsConfigHelper.PreserveModuleSettings("Awake");
    }

    internal static void RestoreSettings(IDisposable? snapshot)
    {
        var failures = new List<Exception>();
        try
        {
            StopProcesses();
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        try
        {
            snapshot?.Dispose();
        }
        catch (Exception failure)
        {
            failures.Add(failure);
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Could not completely restore the Awake test settings.", failures);
        }
    }

    internal static void StopProcesses()
    {
        foreach (var name in new[] { "PowerToys.Settings", "PowerToys", ProcessName })
        {
            Assert.IsTrue(WindowControl.TryKillProcessTreeByNameAndWait(name, 15_000), $"Could not stop {name} before restoring Awake state.");
        }
    }

    internal void Step(string message) => context.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] {message}");

    internal void WaitForPassiveBaseline()
    {
        Step("Waiting for unrelated startup power requests to clear before testing passive Awake.");
        WaitForPowerState(false, false, timeoutMS: 180_000);
    }

    internal void Navigate()
    {
        Step("Navigating to Awake settings.");
        if (!Settings.Has(By.AccessibilityId("AwakeNavItem"), 500))
        {
            Settings.Find<NavigationViewItem>(By.AccessibilityId("SystemToolsNavItem")).Invoke(msPostAction: 0);
        }

        Settings.Find<NavigationViewItem>(By.AccessibilityId("AwakeNavItem")).Invoke(msPostAction: 0);
        Assert.IsTrue(Settings.Has(By.AccessibilityId("AwakeEnableSettingsCard"), 15_000), "Awake settings did not appear.");
    }

    internal ToggleSwitch EnableToggle() => Settings.Find<ToggleSwitch>(By.Name("Awake"));

    internal void Enable(bool enabled)
    {
        Step($"Setting Awake enabled={enabled} through Settings IPC.");
        SetToggle(EnableToggle(), enabled);
        WaitForProcess(enabled);
    }

    /// <summary>Reads the activation shortcut shown on the Awake settings page.</summary>
    internal Key[] ReadActivationShortcut()
    {
        var shortcut = Settings.Find<Button>(By.AccessibilityId("EditButton")).HelpText;
        Assert.IsFalse(string.IsNullOrWhiteSpace(shortcut), "The activation shortcut is not accessible.");
        var keys = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.ToUpperInvariant() switch
            {
                "WIN" or "WINDOWS" => Key.LWin,
                "CTRL" or "CONTROL" => Key.Ctrl,
                "SHIFT" => Key.Shift,
                "ALT" => Key.Alt,
                _ => Enum.Parse<Key>(part, ignoreCase: true),
            }).ToArray();
        Assert.IsTrue(keys.Length >= 2, $"Invalid shortcut: '{shortcut}'.");
        return keys;
    }

    /// <summary>Selects <paramref name="cardId"/> in the flyout and presses Start.</summary>
    internal void StartFromFlyout(string cardId)
    {
        Step($"Starting '{cardId}' from the flyout.");
        var flyout = OpenFlyout();
        InvokeInFlyout(flyout, cardId);
        InvokeInFlyout(flyout, "StartButton");
    }

    internal void StopFromFlyout()
    {
        Step("Stopping the session from the flyout.");
        InvokeInFlyout(OpenFlyout(), "StopButton");
        WaitForSettings(properties => properties["mode"]!.GetValue<int>() == 0, "passive mode");
    }

    internal void SetDisplayFromFlyout(bool enabled)
    {
        Step($"Setting keep screen on={enabled} from the flyout.");
        var flyout = OpenFlyout();
        if (IsToggledOn(flyout, "KeepDisplayOnToggle") != enabled)
        {
            InvokeInFlyout(flyout, "KeepDisplayOnToggle");
        }

        WaitForSettings(properties => properties["keepDisplayOn"]!.GetValue<bool>() == enabled, $"keepDisplayOn={enabled}");
    }

    /// <summary>Opens the flyout's Custom page and returns the flyout session.</summary>
    internal Session OpenCustomPage()
    {
        Step("Opening the flyout's Custom page.");
        var flyout = OpenFlyout();
        InvokeInFlyout(flyout, "CardCustomNav");
        Assert.IsTrue(flyout.Has(By.AccessibilityId("CustomApplyButton"), 5_000), "The Custom page did not open.");
        return flyout;
    }

    internal void SetCustomDuration(Session flyout, int hours, int minutes)
    {
        Step($"Entering a custom duration of {hours} h {minutes} min.");
        InvokeInFlyout(flyout, "CustomDurationSegment");
        var hoursBox = flyout.Find<TextBox>(By.Name("Hours"));
        var minutesBox = flyout.Find<TextBox>(By.Name("Minutes"));
        hoursBox.SetText(hours.ToString(CultureInfo.InvariantCulture));
        minutesBox.Focus();
        minutesBox.SetText(minutes.ToString(CultureInfo.InvariantCulture));

        // NumberBox commits its value when it loses focus.
        hoursBox.Focus();
        Assert.IsTrue(flyout.Find<Button>(By.AccessibilityId("CustomApplyButton")).IsEnabled, "Apply must be available for a duration above zero.");
    }

    /// <summary>
    /// Opens the date or time picker <paramref name="hostId"/> (or the card that contains it) in
    /// <paramref name="session"/> and selects <paramref name="expectedValue"/> in its <paramref name="partId"/> column.
    /// </summary>
    internal void SetPickerPart(Session session, string hostId, string partId, string expectedValue)
    {
        Step($"Opening {hostId} and selecting {partId}={expectedValue}.");
        var host = session.Find<Element>(By.AccessibilityId(hostId));
        var tree = WinappCli.InvokeJson("ui", "inspect", host.Selector, session.TargetFlag, session.TargetValue, "--json", "-d", "8");
        var button = Nodes(tree).Single(node => node.TryGetProperty("automationId", out var id) && id.GetString() == "FlyoutButton");
        session.Find<Button>(By.Slug(button.GetProperty("selector").GetString()!)).Invoke(msPostAction: 0);
        var part = session.Find<Element>(By.AccessibilityId(partId));
        var choices = WinappCli.InvokeJson("ui", "inspect", part.Selector, session.TargetFlag, session.TargetValue, "--json", "-d", "2");
        var target = Nodes(choices).FirstOrDefault(node =>
            node.TryGetProperty("className", out var className) && className.GetString() == "LoopingSelectorItem" &&
            node.TryGetProperty("name", out var name) && new string(name.GetString()!.Where(char.IsDigit).ToArray()) == expectedValue);
        Assert.IsTrue(target.ValueKind == JsonValueKind.Object, $"{partId} did not expose {expectedValue}. Tree: {choices}");
        var item = session.Find<Element>(By.Slug(target.GetProperty("selector").GetString()!));
        item.Invoke(msPostAction: 0);
        Assert.IsTrue(item.WaitForProperty("IsSelected", "True", 10_000), $"{partId} did not select {expectedValue}.");
        session.Find<Button>(By.AccessibilityId("AcceptButton")).Invoke(msPostAction: 0);
        Assert.IsTrue(session.Find<Element>(By.AccessibilityId(hostId)).Displayed, $"{hostId} disappeared after accepting the picker.");
    }

    internal static void SetToggle(ToggleSwitch toggle, bool enabled)
    {
        if (toggle.IsOn != enabled)
        {
            toggle.Invoke(msPostAction: 0);
        }

        Assert.IsTrue(toggle.WaitForProperty("ToggleState", enabled ? "On" : "Off", 15_000), $"The switch did not become {enabled}.");
    }

    internal void WaitForProcess(bool expected)
    {
        Step($"Waiting for Awake process present={expected}.");
        var result = WaitHelper.WaitForStable(
            () =>
            {
                var processes = Process.GetProcessesByName(ProcessName);
                try
                {
                    return processes.Length;
                }
                finally
                {
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            },
            count => count == (expected ? 1 : 0),
            20_000,
            3);
        Assert.IsTrue(result.Succeeded, $"Expected {(expected ? "one" : "no")} Awake process; last count={result.LastObservation}.");
    }

    internal void WaitForSettings(Func<JsonObject, bool> predicate, string description, int timeoutMS = 20_000)
    {
        Step($"Waiting for persisted Awake {description}.");
        var result = WaitHelper.WaitForStable(
            ReadProperties,
            properties => properties is not null && predicate(properties),
            timeoutMS,
            2,
            shouldRetryException: exception => exception is IOException or System.Text.Json.JsonException);
        Assert.IsTrue(result.Succeeded, $"Awake did not persist {description}. Last state: {result.LastObservation}; error: {result.LastException?.Message}");
    }

    internal static JsonObject ReadProperties()
    {
        return ReadSettings()["properties"] as JsonObject
            ?? throw new InvalidDataException("Awake settings do not contain a properties object.");
    }

    internal static void UpdateProperties(Action<JsonObject> update)
    {
        var settings = ReadSettings();
        var properties = settings["properties"] as JsonObject
            ?? throw new InvalidDataException("Awake settings do not contain a properties object.");
        update(properties);
        File.WriteAllText(SettingsPath, settings.ToJsonString());
    }

    internal static IEnumerable<JsonElement> Nodes(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            yield return root;
            foreach (var property in root.EnumerateObject())
            {
                foreach (var node in Nodes(property.Value))
                {
                    yield return node;
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                foreach (var node in Nodes(item))
                {
                    yield return node;
                }
            }
        }
    }

    private static JsonObject ReadSettings()
    {
        using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonNode.Parse(stream) as JsonObject
            ?? throw new InvalidDataException("Awake settings are not a JSON object.");
    }

    internal static void WaitForPowerState(bool systemRequired, bool displayRequired, int timeoutMS = 20_000)
    {
        // Read the kernel's execution-state requests, not just the product's advertised tray state.
        var result = WaitHelper.WaitForStable(
            ReadPowerState,
            state => (state & 3) == ((systemRequired ? 1u : 0u) | (displayRequired ? 2u : 0u)),
            timeoutMS,
            3);
        Assert.IsTrue(result.Succeeded, $"Kernel execution state should be system={systemRequired}, display={displayRequired}; last flags=0x{result.LastObservation:X}.");
    }

    internal static uint ReadPowerState()
    {
        var status = CallNtPowerInformation(16, IntPtr.Zero, 0, out var state, sizeof(uint));
        if (status != 0)
        {
            throw new InvalidOperationException($"CallNtPowerInformation(SystemExecutionState) failed: NTSTATUS=0x{status:X8}.");
        }

        return state;
    }

    internal static string ReadPowerPlan()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/query")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Could not start powercfg.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.IsTrue(process.WaitForExit(20_000), "powercfg /query timed out.");
        Assert.AreEqual(0, process.ExitCode, $"powercfg /query failed: {error.GetAwaiter().GetResult()}");
        return output.GetAwaiter().GetResult();
    }

    internal Element TrayIcon(Func<string, bool>? matches = null)
    {
        Step("Finding Awake's real notification icon.");
        var explorer = Session.FromProcess("explorer");
        var screen = System.Windows.Forms.SystemInformation.PrimaryMonitorSize;
        MouseHelper.MoveTo(screen.Width / 4, screen.Height / 2);
        Stopwatch? lastChevronClick = null;
        var result = WaitHelper.WaitForStable(
            () => explorer.FindAll<Element>(By.Name("PowerToys Awake"), 0)
                .FirstOrDefault(item => item.ControlType == "Button" && item.Width > 0 && item.Height > 0 &&
                    item.Displayed && (matches?.Invoke(item.Name) ?? true)),
            icon => icon is not null && WindowsFinder.ListByApp("explorer").Any(window =>
                window.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" &&
                WindowControl.IsPointOwnedByWindow(new IntPtr(window.Hwnd), icon.X + (icon.Width / 2), icon.Y + (icon.Height / 2))),
            30_000,
            2,
            pollIntervalMS: 250,
            recover: _ =>
            {
                var overflow = WindowsFinder.ListByApp("explorer").FirstOrDefault(window =>
                    window.ClassName is "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" &&
                    !WindowHelper.IsWindowCloaked(new IntPtr(window.Hwnd)));
                if (overflow is not null)
                {
                    WindowControl.TryBringToForeground(new IntPtr(overflow.Hwnd));
                }
                else if (lastChevronClick is null || lastChevronClick.ElapsedMilliseconds > 3_000)
                {
                    var chevron = ChevronNames.SelectMany(name => explorer.FindAll<Element>(By.Name(name), 0))
                        .FirstOrDefault(item => item.ControlType == "Button" && item.Width > 0 && item.Height > 0 && item.Displayed);
                    if (chevron is not null)
                    {
                        MouseHelper.LeftClickAt(chevron.X + (chevron.Width / 2), chevron.Y + (chevron.Height / 2));
                        lastChevronClick = Stopwatch.StartNew();
                        MouseHelper.MoveTo(screen.Width / 4, screen.Height / 2);
                    }
                }
            },
            shouldRetryException: ShellMenu.IsTransientElementException);
        Assert.IsTrue(result.Succeeded, $"Awake's notification icon did not become visible with the expected state. {result.LastException?.Message}");
        return result.LastObservation!;
    }

    /// <summary>
    /// Opens Awake's tray flyout with a real click on its notification icon and returns a session bound
    /// to the flyout window. Both buttons open the flyout.
    /// </summary>
    internal Session OpenFlyout(bool rightClick = false)
    {
        Step($"Opening the Awake flyout with a {(rightClick ? "right" : "left")} click.");

        // Reuse a flyout that is already open. Dismissing shell menus first would deactivate it, and
        // it would then close under the returned session.
        Session? flyout = TryGetFlyout();
        if (flyout is null)
        {
            ShellMenu.Dismiss();
        }

        for (var attempt = 1; attempt <= 3 && flyout is null; attempt++)
        {
            ClickTrayIcon(rightClick, attempt);

            // A crashed previous process can leave a ghost icon that Shell removes on hover.
            // Re-resolve only when the flyout did not open; never toggle an already-open flyout.
            flyout = WindowsFinder.WaitForWindowByApp(ProcessName, IsFlyoutWindow, 5_000, pollIntervalMS: 100);
        }

        Assert.IsNotNull(flyout, "Awake did not open its tray flyout.");
        Assert.IsTrue(flyout.Has(By.AccessibilityId("Card30"), 10_000), "The Awake flyout content did not load.");
        return flyout;
    }

    /// <summary>
    /// Closes the open flyout from the tray. With the icon pinned to the taskbar this clicks the same
    /// icon again (it must close, not reopen). In the notification overflow the icon can't be clicked
    /// without first opening the overflow, and that outside click is what dismisses the flyout.
    /// </summary>
    internal void CloseFlyoutFromTray()
    {
        Assert.IsNotNull(TryGetFlyout(), "The Awake flyout is not open.");
        Assert.IsNotNull(lastIconClick, "The flyout was not opened from the tray icon.");
        var (x, y, pinned) = lastIconClick.Value;
        if (pinned)
        {
            Step($"Clicking the pinned tray icon at ({x}, {y}) again.");
            MouseHelper.MoveTo(x, y);
            MouseHelper.LeftClick();
        }
        else
        {
            Step("Awake's icon is in the notification overflow; reopening the overflow dismisses the flyout.");
            _ = TrayIcon();
        }
    }

    internal Session? TryGetFlyout() =>
        WindowsFinder.ListByApp(ProcessName).Any(IsFlyoutWindow)
            ? WindowsFinder.WaitForWindowByApp(ProcessName, IsFlyoutWindow, 1_000, pollIntervalMS: 100)
            : null;

    private static bool IsFlyoutWindow(WindowsFinder.WindowInfo window) =>
        window.ClassName.StartsWith(FlyoutWindowClassPrefix, StringComparison.Ordinal);

    internal void WaitForFlyout(bool open, int timeoutMS = 5_000)
    {
        var result = WaitHelper.WaitForStable(() => TryGetFlyout() is not null, isOpen => isOpen == open, timeoutMS, 2);
        Assert.IsTrue(result.Succeeded, $"The Awake flyout should be {(open ? "open" : "closed")}.");
    }

    /// <summary>Invokes a flyout control by AutomationId through UI Automation (no focus change).</summary>
    internal static void InvokeInFlyout(Session flyout, string automationId)
    {
        flyout.Find<Element>(By.AccessibilityId(automationId), 5_000).Invoke(msPostAction: 300);
    }

    internal static bool IsToggledOn(Session flyout, string automationId) =>
        string.Equals(flyout.Find<Element>(By.AccessibilityId(automationId), 5_000).GetProperty("ToggleState"), "On", StringComparison.OrdinalIgnoreCase);

    private void ClickTrayIcon(bool rightClick, int attempt)
    {
        var icon = TrayIcon();
        var x = icon.X + (icon.Width / 2);
        var y = icon.Y + (icon.Height / 2);
        var pinned = WindowsFinder.ListByApp("explorer").Any(window =>
            window.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" &&
            WindowControl.IsPointOwnedByWindow(new IntPtr(window.Hwnd), x, y));
        lastIconClick = (x, y, pinned);
        Step($"Clicking {(pinned ? "pinned" : "overflow")} tray icon '{icon.Name}' at ({icon.X}, {icon.Y}), attempt {attempt}.");
        MouseHelper.MoveTo(x, y);
        if (rightClick)
        {
            MouseHelper.RightClick();
        }
        else
        {
            MouseHelper.LeftClick();
        }
    }

    [DllImport("powrprof.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CallNtPowerInformation(int informationLevel, IntPtr input, uint inputSize, out uint output, uint outputSize);
}
