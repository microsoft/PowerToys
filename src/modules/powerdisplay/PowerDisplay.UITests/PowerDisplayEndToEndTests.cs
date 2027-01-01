// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerDisplay.UITests;

[TestClass]
[DoNotParallelize]
[TestCategory("PowerDisplay")]
public sealed partial class PowerDisplayEndToEndTests : UITestBase
{
    private const string ProcessName = "PowerToys.PowerDisplay";
    private const string FlyoutWindowTitle = "DesktopFlyoutHostWindow";
    private const string FlyoutWindowClassPrefix = "DesktopFlyoutHostClass.";
    private const string TerminateEvent = @"Local\PowerToysPowerDisplay-TerminateEvent-7b9c2e1f-8a5d-4c3e-9f6b-2a1d8c5e3b7a";
    private const string InitialSettings = """
        {
          "name": "PowerDisplay",
          "version": "1",
          "properties": {
            "activation_shortcut": { "win": true, "ctrl": true, "alt": false, "shift": true, "code": 80 },
            "restore_settings_on_startup": false,
            "show_system_tray_icon": true,
            "show_identify_monitors_button": true,
            "linked_levels_active": false,
            "monitors": []
          }
        }
        """;

    private static readonly List<IDisposable> Snapshots = [];
    private static VirtualMonitorFixture? virtualMonitors;
    private Key[] activationKeys = [];

    public PowerDisplayEndToEndTests()
        : base(PowerToysModule.PowerToysSettings, enableModules: ["PowerDisplay"])
    {
    }

    protected override bool ReuseScopeAcrossTests => true;

    private static string ModuleDirectory => Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, "PowerDisplay");

    private static string SettingsPath => Path.Combine(ModuleDirectory, "settings.json");

    [ClassInitialize]
    public static void PreserveState(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        StopProduct();
        AssertNoCrashMarkers();
        var probe = Environment.GetEnvironmentVariable("POWERTOYS_POWERDISPLAY_IDD_PROBE");
        virtualMonitors = string.IsNullOrWhiteSpace(probe) ? null : new VirtualMonitorFixture(probe);
        try
        {
            Snapshots.Add(SettingsConfigHelper.PreserveModuleSettings("PowerDisplay"));
            Snapshots.Add(SettingsConfigHelper.PreserveModuleSettings("LightSwitch"));
            Snapshots.Add(SettingsConfigHelper.PreserveFile(Path.Combine(ModuleDirectory, "profiles.json")));
            Snapshots.Add(SettingsConfigHelper.PreserveFile(Path.Combine(ModuleDirectory, "monitor_state.json")));
        }
        catch
        {
            RestoreSnapshots();
            throw;
        }
    }

    [ClassCleanup]
    public static void RestoreState()
    {
        try
        {
            StopProduct();
            AssertNoCrashMarkers();
            virtualMonitors?.Reset();
        }
        finally
        {
            RestoreSnapshots();
        }
    }

    protected override void PrepareTestState()
    {
        StopProduct();
        AssertNoCrashMarkers();
        Directory.CreateDirectory(ModuleDirectory);
        File.WriteAllText(SettingsPath, InitialSettings);
        LaunchRunnerThroughExplorer();
    }

    [TestInitialize]
    public void OpenSettingsPage()
    {
        virtualMonitors?.Reset();
        Step("Navigating to Power Display Settings");
        NavigateToModule();
        Assert.IsFalse(Session.IsElevated, "Settings must run as a standard user.");
        SetEnabled(true);
        Step("Reading the configured shortcut from Settings");
        var shortcut = Session.Find<Button>(By.AccessibilityId("EditButton")).HelpText;
        Assert.IsFalse(string.IsNullOrWhiteSpace(shortcut), "The activation shortcut is not accessible.");
        activationKeys = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.ToUpperInvariant() switch
            {
                "WIN" or "WINDOWS" => Key.LWin,
                "CTRL" or "CONTROL" => Key.Ctrl,
                "SHIFT" => Key.Shift,
                "ALT" => Key.Alt,
                _ => Enum.Parse<Key>(part, ignoreCase: true),
            }).ToArray();
        Assert.IsTrue(activationKeys.Length >= 2, $"Invalid shortcut: '{shortcut}'.");
    }

    [TestCleanup]
    public async Task CloseFlyoutAsync()
    {
        await CaptureFailureArtifactsBeforeCleanupAsync();
        virtualMonitors?.Reset();
        DismissFlyoutIfVisible();

        if (Session is not null)
        {
            NavigateToModule();
            SetEnabled(true);
        }

        ShellMenu.Dismiss();
    }

    [TestMethod]
    public void EnableStartsProcessAndShowsNotificationIcon()
    {
        Step("Disabling and re-enabling through the real Settings switch");
        SetEnabled(false);
        SetEnabled(true);
        var process = GetModuleProcesses().Single();
        using (process)
        {
            Assert.IsFalse(ElevationHelper.IsProcessElevated(process.Id), "Power Display must run without elevation.");
        }

        Step("Finding the actual Power Display icon in the Shell notification area");
        Assert.IsNotNull(PowerDisplayTray.FindIcon());
    }

    [TestMethod]
    public void ConfiguredShortcutOpensStableMonitorInventory()
    {
        var flyout = OpenFlyout();
        flyout = AssertStableInventory(flyout);
    }

    [TestMethod]
    public void NotificationIconOpensFlyoutAndEscapeHidesIt()
    {
        Step("Clicking the actual notification-area icon");
        var icon = PowerDisplayTray.FindIcon();
        MouseHelper.LeftClickAt(icon.X + (icon.Width / 2), icon.Y + (icon.Height / 2));
        PowerDisplayTray.ParkCursor();
        var flyout = WaitForFlyout();
        flyout = AssertStableInventory(flyout);
        CloseFlyout();
        AssertProcessState(true);
    }

    [TestMethod]
    public void RefreshRediscoversMonitorsAndReturnsToStableState()
    {
        var flyout = OpenFlyout();
        flyout = AssertStableInventory(flyout);
        Refresh(flyout);
    }

    [TestMethod]
    public void IdentifyShowsAnOverlayOnEveryConnectedDisplay()
    {
        var flyout = OpenFlyout();
        flyout = AssertStableInventory(flyout);
        var displays = MonitorInfo.GetAll();
        Assert.IsTrue(displays.Count > 0, "Windows must report at least one display.");
        var existingWindows = WindowsFinder.ListByApp(ProcessName).Select(window => window.Hwnd).ToHashSet();
        OpenDiscoveryMenu(flyout);
        Step($"Identifying all {displays.Count} Windows displays, including displays without DDC/CI");
        Session.FromProcess(ProcessName).Find<Element>(By.AccessibilityId("IdentifyButton")).Invoke(msPostAction: 0);

        // Overlays last only three seconds. Observe all HWNDs together before making any UIA calls.
        var overlays = WaitHelper.WaitForStable(
            () => WindowsFinder.ListByApp(ProcessName).Where(window => !existingWindows.Contains(window.Hwnd)).ToArray(),
            windows => windows is not null && windows.Length == displays.Count &&
                displays.All(display => windows.Count(window =>
                    MonitorInfo.GetFromWindow(new IntPtr(window.Hwnd)).DeviceName == display.DeviceName) == 1),
            2_500,
            pollIntervalMS: 50);
        Assert.IsTrue(overlays.Succeeded, $"Expected one identification overlay per display; observed {JsonSerializer.Serialize(overlays.LastObservation)}.");
        var path = EvidencePath("identify-desktop.png");
        flyout.Screenshot(path, captureScreen: true);
        TestContext.AddResultFile(path);
        Assert.IsTrue(
            WaitHelper.WaitForStable(
                () => WindowsFinder.ListByApp(ProcessName).Any(window => !existingWindows.Contains(window.Hwnd)),
                visible => !visible,
                10_000,
                2).Succeeded,
            "The identification overlays did not dismiss automatically.");
    }

    [TestMethod]
    public void FlyoutSettingsButtonNavigatesToPowerDisplay()
    {
        Step("Navigating away so the flyout must select the Power Display page");
        Session.Find<NavigationViewItem>(By.AccessibilityId("DashboardNavItem")).Click(msPostAction: 0);
        Assert.IsTrue(
            Session.WaitFor(() => !Session.Has(By.Name("Enable Power Display"), 0), timeoutMS: 10_000),
            "Dashboard navigation did not leave the Power Display settings page.");
        var flyout = OpenFlyout();
        Step("Opening Settings from the flyout");
        flyout.Find<Button>(By.AccessibilityId("SettingsBtn")).Invoke(msPostAction: 0);
        var settings = Session.FromProcess("PowerToys.Settings");
        Assert.IsTrue(
            settings.WaitForElement(By.Name("Enable Power Display"), 20_000),
            "The flyout did not open the Power Display settings page.");
        Assert.IsTrue(settings.Find<NavigationViewItem>(By.AccessibilityId("PowerDisplayNavItem")).Selected, "The wrong Settings page was selected.");
    }

    [TestMethod]
    public void BrightnessRoundTripsThroughMonitorRediscoveryWhenSupported()
    {
        var flyout = OpenFlyout();
        flyout = AssertStableInventory(flyout);
        var sliders = BrightnessSliders(flyout);
        if (sliders.Length == 0)
        {
            Step("HARDWARE NOT AVAILABLE: discovery exposed no brightness-capable monitor. Verified the stable inventory; a physical brightness write is not claimed.");
            return;
        }

        var slider = sliders.FirstOrDefault(control => control.IsEnabled);
        Assert.IsNotNull(slider, "Brightness controls must be enabled after discovery with linked levels disabled.");
        var monitorId = slider.AutomationId;
        Assert.IsTrue(
            ReadMonitors().Any(monitor => string.Equals(monitor.GetProperty("id").GetString(), monitorId, StringComparison.OrdinalIgnoreCase)),
            "The brightness slider did not identify a discovered monitor.");
        slider = FindMonitorBrightnessSlider(flyout, monitorId);
        var original = ReadBrightness(flyout, slider);
        var target = original <= 90 ? original + 5 : original - 5;
        try
        {
            Step($"Setting monitor '{monitorId}' brightness from {original} to {target}");
            slider.SetValue(target);
            Assert.IsTrue(WaitHelper.WaitForStable(() => ReadBrightness(flyout, slider), value => value == target, 10_000).Succeeded, "The slider did not accept the requested brightness.");
            AssertSavedBrightness(monitorId, target);
            flyout = Refresh(flyout);
            Assert.AreEqual(target, ReadBrightness(flyout, FindMonitorBrightnessSlider(flyout, monitorId)), "Rediscovery did not read the requested brightness back from the monitor.");
        }
        finally
        {
            Step($"Restoring monitor '{monitorId}' brightness to {original}");
            if (!FlyoutVisible())
            {
                flyout = OpenFlyout();
            }

            FindMonitorBrightnessSlider(flyout, monitorId).SetValue(original);
            AssertSavedBrightness(monitorId, original);
            flyout = Refresh(flyout);
            Assert.AreEqual(original, ReadBrightness(flyout, FindMonitorBrightnessSlider(flyout, monitorId)), "The original hardware brightness was not restored.");
        }
    }

    [TestMethod]
    public void DisableExitsProcessAndUnregistersActivationShortcut()
    {
        OpenFlyout();
        CloseFlyout();
        Step("Disabling Power Display through Settings");
        SetEnabled(false);
        Step("Sending the configured shortcut while Power Display is disabled");
        KeyboardHelper.SendKeys(activationKeys);
        var observation = Stopwatch.StartNew();
        while (observation.ElapsedMilliseconds < 3_000)
        {
            Assert.IsFalse(FlyoutVisible(), "A disabled Power Display reopened its flyout.");
            Assert.AreEqual(0, ModuleProcessCount(), "The activation shortcut restarted a disabled module.");
            Thread.Sleep(100);
        }
    }

    private static Slider[] BrightnessSliders(Session flyout) =>
        flyout.FindAll<Slider>(By.Name("Brightness"), 0)
            .Where(control => control.Name == "Brightness").OrderBy(control => control.Y).ToArray();

    private static Slider FindMonitorBrightnessSlider(Session flyout, string monitorId)
    {
        var matches = flyout.FindAll<Slider>(By.AccessibilityId(monitorId))
            .Where(slider => string.Equals(slider.AutomationId, monitorId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.AreEqual(1, matches.Length, $"Expected one brightness slider for exact monitor ID '{monitorId}'.");
        return matches[0];
    }

    private static double ReadBrightness(Session flyout, Slider slider)
    {
        // winapp get-value reads text, not RangeValuePattern, for WinUI sliders.
        var root = AutomationElement.FromHandle(new IntPtr(flyout.WindowHandle));
        var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, slider.AutomationId));
        Assert.IsNotNull(element, "The exact monitor brightness slider is missing from UIA.");
        Assert.IsTrue(element.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern), "The brightness slider did not expose RangeValuePattern.");
        return ((RangeValuePattern)pattern).Current.Value;
    }

    private static Process[] GetModuleProcesses() => Process.GetProcessesByName(ProcessName);

    private static int ModuleProcessCount()
    {
        var processes = GetModuleProcesses();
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
    }

    private static void AssertProcessState(bool expected)
    {
        var result = WaitHelper.WaitForStable(ModuleProcessCount, count => count == (expected ? 1 : 0), 20_000, 3, 200);
        Assert.IsTrue(result.Succeeded, $"Expected {(expected ? "one" : "no")} Power Display process, found {result.LastObservation}.");
    }

    private static bool IsFlyoutWindow(WindowsFinder.WindowInfo window) =>
        string.Equals(window.Title, FlyoutWindowTitle, StringComparison.Ordinal) ||
        window.ClassName.StartsWith(FlyoutWindowClassPrefix, StringComparison.Ordinal);

    private static bool FlyoutVisible() => WindowsFinder.ListByApp(ProcessName).Any(IsFlyoutWindow);

    private static JsonElement[] ReadMonitors()
    {
        using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("properties").GetProperty("monitors").EnumerateArray().Select(monitor => monitor.Clone()).ToArray();
    }

    private static JsonElement[] ReadLiveMonitors()
    {
        var connected = virtualMonitors?.Snapshot().Monitors.Where(monitor => monitor.Connected)
            .Select(monitor => monitor.Connector).ToHashSet();
        return PowerDisplayInventory.CurrentBatch(ReadMonitors()).Where(monitor =>
        {
            var id = monitor.GetProperty("id").GetString()!;
            return connected is null || !VirtualMonitorFixture.IsFixtureId(id) ||
                connected.Contains(VirtualMonitorFixture.ConnectorForId(id));
        }).ToArray();
    }

    private static void AssertSavedBrightness(string monitorId, double expected)
    {
        var result = WaitHelper.WaitForStable(
            () => ReadSavedBrightness(monitorId),
            brightness => brightness == expected,
            15_000,
            2,
            200,
            shouldRetryException: exception => exception is IOException or JsonException);
        Assert.IsTrue(result.Succeeded, $"Monitor '{monitorId}' did not finish applying brightness {expected}. Last state: {result.LastObservation}.");
    }

    private static double? ReadSavedBrightness(string monitorId)
    {
        var path = Path.Combine(ModuleDirectory, "monitor_state.json");
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var document = JsonDocument.Parse(stream);
        var monitor = document.RootElement.GetProperty("monitors").EnumerateObject()
            .FirstOrDefault(property => string.Equals(property.Name, monitorId, StringComparison.OrdinalIgnoreCase)).Value;
        return monitor.ValueKind == JsonValueKind.Object &&
            monitor.TryGetProperty("brightness", out var brightness) && brightness.ValueKind == JsonValueKind.Number
            ? brightness.GetDouble() : null;
    }

    private static void AssertNoCrashMarkers()
    {
        foreach (var name in new[] { "discovery.lock", "crash_detected.flag" })
        {
            Assert.IsFalse(File.Exists(Path.Combine(ModuleDirectory, name)), $"Power Display crash marker '{name}' exists; preserving it rather than bypassing quarantine.");
        }
    }

    private static void StopProduct()
    {
        var processes = GetModuleProcesses();
        try
        {
            if (processes.Length > 0)
            {
                var signaled = NamedEventHelper.WaitAndSignal(TerminateEvent, timeoutMS: 10_000);
                var failureMessage = signaled
                    ? "Power Display did not exit cooperatively; refusing to kill it during discovery."
                    : "Power Display's termination event was unavailable and its process did not exit; refusing to kill it during discovery.";
                foreach (var process in processes)
                {
                    Assert.IsTrue(process.WaitForExit(20_000), failureMessage);
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        foreach (var name in new[] { "PowerToys.Settings", "PowerToys" })
        {
            Assert.IsTrue(WindowControl.TryKillProcessTreeByNameAndWait(name), $"Could not stop {name}.");
        }
    }

    private static void RestoreSnapshots()
    {
        var failures = new List<Exception>();
        foreach (var snapshot in Enumerable.Reverse(Snapshots))
        {
            try
            {
                snapshot.Dispose();
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        Snapshots.Clear();
        if (failures.Count > 0)
        {
            throw new AggregateException("Could not restore Power Display test state.", failures);
        }
    }

    private void LaunchRunnerThroughExplorer()
    {
        Step("Launching Runner through Explorer without inheriting the test host's elevated token");
        var executable = SessionHelper.GetExecutablePath(PowerToysModule.Runner);
        var launcher = Path.Combine(Path.GetTempPath(), $"PowerDisplay.UITests-{Guid.NewGuid():N}.vbs");
        var script =
            $"Set shell = CreateObject(\"WScript.Shell\"){Environment.NewLine}" +
            $"shell.CurrentDirectory = \"{Path.GetDirectoryName(executable)!.Replace("\"", "\"\"")}\"{Environment.NewLine}" +
            $"shell.Run \"\"\"{executable.Replace("\"", "\"\"")}\"\" --open-settings\", 0, False{Environment.NewLine}";
        try
        {
            // Explorer supplies its user token; the hidden launcher cannot steal foreground.
            File.WriteAllText(launcher, script, Encoding.Unicode);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{launcher}\"",
                UseShellExecute = true,
            }) ?? throw new InvalidOperationException("Explorer did not accept the Power Display test launcher.");

            var startup = Stopwatch.StartNew();
            var window = WindowsFinder.WaitForWindowByApp(
                "PowerToys.Settings",
                candidate => candidate.Title.Contains("PowerToys", StringComparison.OrdinalIgnoreCase),
                timeoutMS: 150_000);
            Assert.IsNotNull(window, "The shell-launched Runner did not open Settings. Verify VBScript and the .vbs file association, and inspect Runner startup logs.");

            // Let the transient WinUI startup HWND settle before the base class binds its session,
            // and maximize Settings so a narrow restored placement cannot collapse NavigationView
            // and hide InputOutputNavItem from UI Automation.
            var processId = window.ProcessId.ToString(CultureInfo.InvariantCulture);
            var settings = Session.FromProcess(processId);
            var remainingMS = (int)Math.Max(0, 150_000 - startup.ElapsedMilliseconds);
            Assert.IsTrue(
                remainingMS > 0 && WaitHelper.WaitForStable(
                    () =>
                    {
                        var current = WindowsFinder.ListByApp(processId)
                            .FirstOrDefault(candidate => candidate.Title.Contains("PowerToys", StringComparison.OrdinalIgnoreCase));
                        var hwnd = current?.Hwnd ?? window.WindowHandle;
                        if (hwnd != 0)
                        {
                            var handle = new IntPtr(hwnd);
                            if (!WindowHelper.IsWindowMaximized(handle))
                            {
                                WindowHelper.MaximizeWindow(handle);
                            }
                        }

                        return settings.WaitForElement(By.AccessibilityId("InputOutputNavItem"), 1_000);
                    },
                    ready => ready,
                    remainingMS,
                    2).Succeeded,
                "Settings did not expose stable navigation before the startup deadline.");
        }
        finally
        {
            File.Delete(launcher);
        }
    }

    private void NavigateToModule()
    {
        if (!Session.Has(By.AccessibilityId("PowerDisplayNavItem"), 500))
        {
            Session.Find<NavigationViewItem>(By.AccessibilityId("InputOutputNavItem")).Click(msPostAction: 0);
        }

        Session.Find<NavigationViewItem>(By.AccessibilityId("PowerDisplayNavItem")).Click(msPostAction: 0);
        Assert.IsTrue(Session.WaitForElement(By.Name("Enable Power Display"), 20_000), "Power Display Settings did not load.");
    }

    private void SetEnabled(bool enabled)
    {
        var toggle = Session.Find<ToggleSwitch>(By.Name("Enable Power Display"));
        if (toggle.IsOn != enabled)
        {
            Step($"Invoking the Settings enable switch: {enabled}");
            toggle.Invoke(msPostAction: 0);
            if (enabled)
            {
                Step("Accepting Power Display's monitor-discovery warning through its Enable button");
                Assert.IsTrue(Session.WaitForElement(By.AccessibilityId("WarningBody"), 10_000), "Enabling Power Display did not show its safety confirmation.");
                var enable = Session.Find<Button>(By.AccessibilityId("PrimaryButton"));
                Assert.AreEqual("Enable", enable.Name, "The discovery warning exposed an unexpected confirmation action.");
                enable.Invoke(msPostAction: 0);
                Assert.IsTrue(enable.WaitForGone(10_000), "The monitor-discovery warning did not close.");
            }
        }

        Assert.IsTrue(toggle.WaitForProperty("ToggleState", enabled ? "On" : "Off", 10_000), "The Settings switch did not change.");
        AssertProcessState(enabled);
    }

    private Session OpenFlyout()
    {
        Step("Opening the flyout with the configured activation shortcut");
        ShellMenu.Dismiss();
        PowerDisplayTray.ParkCursor();
        for (var attempt = 0; attempt < 3 && !FlyoutVisible(); attempt++)
        {
            KeyboardHelper.SendKeys(activationKeys);
            if (WaitHelper.WaitForStable(FlyoutVisible, visible => visible, 5_000).Succeeded)
            {
                break;
            }
        }

        return WaitForFlyout();
    }

    private Session WaitForFlyout()
    {
        var flyout = WindowsFinder.WaitForWindowByApp(ProcessName, IsFlyoutWindow, 10_000);
        Assert.IsNotNull(flyout, "Power Display's flyout did not appear.");
        return flyout;
    }

    private void CloseFlyout()
    {
        Step("Dismissing the flyout with Escape");
        var flyout = WaitForFlyout();
        Assert.IsTrue(
            WindowControl.WaitForForeground(new IntPtr(flyout.WindowHandle), 10_000),
            $"Cannot send Escape to the flyout. Foreground: {WindowControl.GetForegroundWindowInfo()}.");

        // DesktopFlyout moves Win32 focus into its XAML island when its opening transition completes.
        // Retry Escape if an immediate press landed before the opening animation finished.
        var lastEscape = Stopwatch.StartNew();
        KeyboardHelper.SendKeys(Key.Esc);
        Assert.IsTrue(
            WaitHelper.WaitForStable(
                FlyoutVisible,
                visible => !visible,
                10_000,
                2,
                recover: _ =>
                {
                    if (lastEscape.ElapsedMilliseconds >= 500)
                    {
                        KeyboardHelper.SendKeys(Key.Esc);
                        lastEscape.Restart();
                    }
                }).Succeeded,
            "Escape did not hide the flyout.");
    }

    private static void DismissFlyoutIfVisible()
    {
        // Never send WM_CLOSE to DesktopFlyoutHostWindow: DesktopFlyouts' host WndProc lets
        // DefWindowProc destroy the HWND, breaking subsequent shows in the reused process scope.
        if (!FlyoutVisible())
        {
            return;
        }

        var flyout = WindowsFinder.ListByApp(ProcessName).FirstOrDefault(IsFlyoutWindow);
        if (flyout is not null && WindowControl.TryBringToForeground(new IntPtr(flyout.Hwnd)))
        {
            var lastEscape = Stopwatch.StartNew();
            KeyboardHelper.SendKeys(Key.Esc);
            if (WaitHelper.WaitForStable(
                FlyoutVisible,
                visible => !visible,
                3_000,
                2,
                recover: _ =>
                {
                    if (lastEscape.ElapsedMilliseconds >= 500)
                    {
                        KeyboardHelper.SendKeys(Key.Esc);
                        lastEscape.Restart();
                    }
                }).Succeeded)
            {
                return;
            }
        }

        // Fall back to shifting focus to Settings so DesktopFlyout light-dismisses cleanly.
        var settingsWindows = WindowsFinder.ListByApp("PowerToys.Settings");
        if (settingsWindows.Count > 0)
        {
            WindowControl.TryBringToForeground(new IntPtr(settingsWindows[0].Hwnd));
            WaitHelper.WaitForStable(FlyoutVisible, visible => !visible, 5_000, 2);
        }
    }

    private static bool ShouldRetryInventoryException(Exception exception) =>
        exception is IOException or JsonException or ElementNotAvailableException ||
        (exception is AssertFailedException && exception.Message.Contains("stale_element", StringComparison.OrdinalIgnoreCase));

    private Session AssertStableInventory(Session flyout)
    {
        Step("Waiting for discovery to finish and expose monitors or the informational empty state");
        var result = WaitHelper.WaitForStable(
            () =>
            {
                if (!FlyoutVisible())
                {
                    flyout = OpenFlyout();
                }

                if (flyout.Has(By.AccessibilityId("ScanningMonitorsTextBlock"), 0))
                {
                    return "scanning";
                }

                if (flyout.Has(By.AccessibilityId("NoMonitorsInfoBar"), 0))
                {
                    return "empty";
                }

                return ReadLiveMonitors().Length > 0 ? "monitors" : "unready";
            },
            state => state is "empty" or "monitors",
            60_000,
            2,
            200,
            shouldRetryException: ShouldRetryInventoryException);
        Assert.IsTrue(result.Succeeded, $"Discovery did not reach a stable state: {result.LastObservation}.");

        var monitors = ReadLiveMonitors();
        if (virtualMonitors is not null)
        {
            foreach (var expected in virtualMonitors.Snapshot().Monitors.Where(monitor => monitor.Connected && monitor.Mode == 0))
            {
                Assert.IsTrue(
                    monitors.Any(monitor =>
                        VirtualMonitorFixture.IsFixtureId(monitor.GetProperty("id").GetString()!) &&
                        VirtualMonitorFixture.ConnectorForId(monitor.GetProperty("id").GetString()!) == expected.Connector),
                    $"Connected brightness-capable fixture connector {expected.Connector} is missing from discovery.");
            }
        }

        if (result.LastObservation == "empty")
        {
            Assert.AreEqual(0, monitors.Length, "The flyout claims an empty inventory despite independently discovered live monitors.");
            Assert.AreEqual(0, BrightnessSliders(flyout).Length, "The empty flyout still exposes a brightness control.");
            Assert.IsTrue(flyout.Has(By.Name("No monitors detected")), "The empty state did not explain that no monitors were detected.");
        }
        else
        {
            Assert.IsTrue(monitors.Length > 0, "The flyout did not publish its discovered monitor inventory.");
            foreach (var monitor in monitors)
            {
                Assert.IsTrue(flyout.Has(By.Name(monitor.GetProperty("name").GetString()!)), $"A discovered monitor is missing: {monitor}.");
            }
        }

        Step($"Stable discovery: {result.LastObservation}; {monitors.Length} controllable monitors");
        var path = EvidencePath("monitor-inventory.json");
        File.WriteAllText(path, JsonSerializer.Serialize(monitors));
        TestContext.AddResultFile(path);
        return flyout;
    }

    private void OpenDiscoveryMenu(Session flyout)
    {
        Step("Opening the flyout's discovery menu");
        flyout.Find<Button>(By.AccessibilityId("RefreshMenuButton")).Invoke(msPostAction: 0);
    }

    private Session Refresh(Session flyout)
    {
        OpenDiscoveryMenu(flyout);
        var lastWrite = File.GetLastWriteTimeUtc(SettingsPath);
        Step("Invoking Refresh and waiting for a newly published discovery result");
        Session.FromProcess(ProcessName).Find<Element>(By.AccessibilityId("RefreshButton")).Invoke(msPostAction: 0);
        Assert.IsTrue(
            WaitHelper.WaitForStable(
                () => File.GetLastWriteTimeUtc(SettingsPath),
                write => write > lastWrite,
                60_000).Succeeded,
            "Refresh did not publish a new monitor inventory.");
        flyout = AssertStableInventory(flyout);
        AssertProcessState(true);
        return flyout;
    }

    private string EvidencePath(string name)
    {
        var directory = Path.Combine(TestContext.TestRunResultsDirectory!, TestContext.TestName!);
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, name);
    }

    private void Step(string message) => TestContext.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] {message}");
}
