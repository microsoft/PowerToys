// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.Json;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ComboBox = Microsoft.PowerToys.UITest.ComboBox;
using TextBox = Microsoft.PowerToys.UITest.TextBox;

namespace Microsoft.GrabAndMove.UITests;

[TestClass]
[DoNotParallelize]
[TestCategory("GrabAndMove")]
public sealed class GrabAndMoveTests : UITestBase
{
    private const string ModuleName = "GrabAndMove";
    private const string ModuleProcess = "PowerToys.GrabAndMove";
    private const string OverlayClass = "GrabAndMove_Overlay";
    private const int DeltaX = 96;
    private const int DeltaY = 64;
    private const string BaselineSettings = """
        {
          "name": "GrabAndMove",
          "version": "1.0",
          "properties": {
            "modifierKey": { "value": 0 },
            "oppositeResizeModifier": { "value": 0 },
            "shouldAbsorbAlt": { "value": true },
            "showGeometry": { "value": false },
            "useAltResize": { "value": true },
            "doNotActivateOnGameMode": { "value": false },
            "excluded_apps": { "value": "" },
            "excluded_apps_for_modifier": { "value": "" }
          }
        }
        """;

    private static readonly string SettingsPath = Path.Combine(SettingsConfigHelper.PowerToysSettingsRoot, ModuleName, "settings.json");
    private static IDisposable? originalSettings;
    private static UmdfHidInput? hidInput;
    private static Point originalPointer;
    private TestWindow? fixture;

    public GrabAndMoveTests()
        : base(PowerToysModule.PowerToysSettings, enableModules: [ModuleName])
    {
    }

    protected override IReadOnlyList<string> StaleProcessNames => [.. base.StaleProcessNames, ModuleProcess];

    [ClassInitialize]
    public static void PreserveSettings(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Assert.IsFalse(ElevationHelper.IsCurrentProcessElevated(), "Run Grab And Move tests in a standard-user desktop.");
        var (x, y) = MouseHelper.GetMousePosition();
        originalPointer = new Point(x, y);
        hidInput = UmdfHidInput.Activate();
        context.WriteLine($"Real HID input: {hidInput.DevicePath}");
        StopProduct();
        originalSettings = SettingsConfigHelper.PreserveModuleSettings(ModuleName);
    }

    [ClassCleanup]
    public static void RestoreSettings(TestContext context)
    {
        try
        {
            StopProduct();
        }
        finally
        {
            try
            {
                originalSettings?.Dispose();
            }
            finally
            {
                originalSettings = null;
                bool restorePointer = hidInput is not null;
                try
                {
                    if (restorePointer)
                    {
                        ReleaseFixtureInput();
                        RecordPointerCleanup(context, "Before HID pointer restoration");
                        MouseHelper.MoveTo(originalPointer.X, originalPointer.Y);
                        var restored = WaitHelper.WaitForStable(
                            MouseHelper.GetMousePosition,
                            position => position == (originalPointer.X, originalPointer.Y),
                            timeoutMS: 5_000,
                            requiredConsecutiveMatches: 3);
                        RecordPointerCleanup(context, "After HID pointer restoration");
                        Assert.IsTrue(
                            restored.Succeeded,
                            $"The HID backend did not restore the pointer to {originalPointer}; observed={restored.LastObservation}; foreground={WindowControl.GetForegroundWindowInfo()}.");
                    }
                }
                finally
                {
                    try
                    {
                        hidInput?.Dispose();
                    }
                    finally
                    {
                        hidInput = null;
                    }
                }

                if (restorePointer)
                {
                    RecordPointerCleanup(context, "After HID disposal");
                    Assert.AreEqual(
                        (originalPointer.X, originalPointer.Y),
                        MouseHelper.GetMousePosition(),
                        "Disposing the HID scope must preserve the restored pointer position.");
                }
            }
        }
    }

    protected override void PrepareTestState()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, BaselineSettings);
    }

    [TestInitialize]
    public void OpenSettingsAndFixture()
    {
        Step("Navigating to Grab And Move settings");
        if (!Session.Has(By.AccessibilityId("GrabAndMoveNavItem"), 500))
        {
            Find<NavigationViewItem>(By.AccessibilityId("WindowingAndLayoutsNavItem")).Click(msPostAction: 0);
        }

        Find<NavigationViewItem>(By.AccessibilityId("GrabAndMoveNavItem")).Click(msPostAction: 0);
        Assert.IsTrue(EnableToggle().IsOn, "Grab And Move must start enabled.");
        WaitForModule(expected: true);

        Step("Opening a standard-user resizable window with an inert client area");
        fixture = new TestWindow();
        FocusFixture();
    }

    [TestMethod]
    public void AltLeftDragMovesWindowToExpectedPosition()
    {
        DragAndAssert(Key.Alt, resize: false, retryUnclaimedMove: true);
    }

    [TestMethod]
    public void AltRightDragResizesWindowToExpectedDimensions()
    {
        DragAndAssert(Key.Alt, resize: true);
    }

    [TestMethod]
    public void AltF4ChordClosesForegroundAndReleasesAlt()
    {
        var processId = ModuleProcessId();
        FocusFixture();
        Assert.AreEqual(fixture!.Handle, WindowControl.GetForegroundWindowHandle(), "The fixture must own foreground before Alt+F4.");

        Step("Sending HID Alt+F4 to the foreground fixture");
        KeyboardHelper.PressKey(Key.Alt);
        try
        {
            // The swallowed Alt keydown does not have to show up in async key state.
            // Give that hook time to absorb Alt before F4 is reported.
            Thread.Sleep(200);
            KeyboardHelper.PressKey(Key.F4);
            KeyboardHelper.ReleaseKey(Key.F4);
            KeyboardHelper.ReleaseKey(Key.Alt);
        }
        finally
        {
            KeyboardHelper.ReleaseKey(Key.F4);
            KeyboardHelper.ReleaseKey(Key.Alt);
        }

        var closed = WaitHelper.WaitForStable(() => fixture!.IsClosed, isClosed => isClosed, 5_000, requiredConsecutiveMatches: 3);
        Assert.IsTrue(closed.Succeeded, $"Alt+F4 did not close the fixture. {ForegroundDiagnostic()}");
        Assert.AreEqual(processId, ModuleProcessId(), "Alt+F4 must leave PowerToys.GrabAndMove running as the same process.");

        var altReleased = WaitHelper.WaitForStable(
            () => KeyboardHelper.IsKeyDown(Key.Alt),
            held => !held,
            5_000,
            requiredConsecutiveMatches: 3);
        Assert.IsTrue(altReleased.Succeeded, "Alt stayed down after the Alt+F4 chord.");

        Step("Opening a second fixture to confirm Alt is clear and grab still moves a window");
        fixture!.Dispose();
        fixture = new TestWindow();
        FocusFixture();
        var second = fixture!;
        var beforeEsc = second.KeyDownCount;
        KeyboardHelper.SendKey(Key.Esc);
        var esc = WaitHelper.WaitForStable(
            () => second.KeyDownCount > beforeEsc && second.LastKeyCode == System.Windows.Forms.Keys.Escape,
            seen => seen,
            5_000,
            requiredConsecutiveMatches: 2);
        Assert.IsTrue(esc.Succeeded, $"The second fixture did not observe Esc; count={second.KeyDownCount}, key={second.LastKeyCode}, alt={second.LastKeyHadAlt}.");
        Assert.IsFalse(second.LastKeyHadAlt, "Esc arrived with Alt held.");
        DragAndAssert(Key.Alt, resize: false);
    }

    [TestMethod]
    [DataRow(0, false, false)]
    [DataRow(0, false, true)]
    [DataRow(0, true, false)]
    [DataRow(0, true, true)]
    [DataRow(1, false, false)]
    [DataRow(1, false, true)]
    [DataRow(1, true, false)]
    [DataRow(1, true, true)]
    public void SelectedModifierResizesOppositeCornerWithoutMovingAnchor(int selection, bool rightButton, bool resizeModifierFirst)
    {
        SelectOppositeResizeModifier(selection);
        DragAndAssert(Key.Alt, resize: rightButton, oppositeEdgeResize: true, resizeModifierFirst: resizeModifierFirst, resizeModifier: selection == 0 ? Key.Ctrl : Key.Shift);
    }

    [TestMethod]
    [DataRow(0, 1)]
    [DataRow(0, 9)]
    [DataRow(1, 1)]
    [DataRow(1, 9)]
    public void ReleasingResizeModifierDoesNotChangePendingOrActiveResizeMode(int selection, int releaseModifierAtStep)
    {
        SelectOppositeResizeModifier(selection);
        DragAndAssert(Key.Alt, resize: false, oppositeEdgeResize: true, releaseModifierAtStep: releaseModifierAtStep, resizeModifier: selection == 0 ? Key.Ctrl : Key.Shift);
    }

    [TestMethod]
    public void ChangingOppositeResizeModifierHotReloadsAndDisabledPreservesOrdinaryGestures()
    {
        var processId = ModuleProcessId();
        DragAndAssert(Key.Alt, resize: false, oppositeEdgeResize: true);
        SelectOppositeResizeModifier(1);
        WaitForUnacknowledgedReload();
        DragAndAssert(Key.Alt, resize: false, oppositeEdgeResize: true, resizeModifier: Key.Shift);
        DragAndAssert(Key.Alt, resize: true, oppositeEdgeResize: true, resizeModifier: Key.Shift);
        DragAndAssert(Key.Alt, resize: false, expectedChange: false, oppositeEdgeResize: true);

        SelectOppositeResizeModifier(2);
        WaitForUnacknowledgedReload();
        foreach (var key in new[] { Key.Ctrl, Key.Shift })
        {
            DragAndAssert(Key.Alt, resize: false, expectedChange: false, oppositeEdgeResize: true, resizeModifier: key);
            DragAndAssert(Key.Alt, resize: true, expectedChange: false, oppositeEdgeResize: true, resizeModifier: key);
        }

        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);
        Assert.AreEqual(processId, ModuleProcessId(), "Changing the opposite-edge modifier must not restart the module.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void GeometryOverlayAppearsOnlyDuringGesture(bool resize)
    {
        Assert.IsFalse(IsGeometryVisible(), "Geometry must be hidden before a gesture.");
        DragAndAssert(Key.Alt, resize, duringDrag: () => AssertGeometryVisible(expected: false));

        Step("Enabling Show window geometry through Settings");
        SetToggle(Find<ToggleSwitch>(By.Name("Show window geometry")), true);
        WaitForSetting("showGeometry", true);
        DragAndAssert(Key.Alt, resize, duringDrag: () =>
        {
            AssertGeometryVisible(expected: true);
            var path = Path.Combine(TestContext.TestRunResultsDirectory!, $"geometry-{resize}.png");
            var screen = System.Windows.Forms.SystemInformation.PrimaryMonitorSize;
            using var image = new Bitmap(screen.Width, screen.Height);
            using (var graphics = Graphics.FromImage(image))
            {
                graphics.CopyFromScreen(Point.Empty, Point.Empty, screen);
            }

            image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            TestContext.AddResultFile(path);
        });
        AssertGeometryVisible(expected: false);
    }

    [TestMethod]
    public void ModifierSelectionWorksWhileFixtureOwnsForeground()
    {
        var processId = ModuleProcessId();
        for (var iteration = 0; iteration < 2; iteration++)
        {
            FocusFixture();
            Assert.AreEqual(fixture!.Handle, WindowControl.GetForegroundWindowHandle(), "The fixture must own foreground before UIA selection.");
            var cursor = MouseHelper.GetMousePosition();
            SelectModifier(iteration % 2 == 0);
            Assert.AreEqual(cursor, MouseHelper.GetMousePosition(), "Coordinate-free modifier selection moved the cursor.");
            Assert.AreEqual(processId, ModuleProcessId(), "Changing the modifier restarted the module.");
        }
    }

    [TestMethod]
    public void ChangingModifierToWinUpdatesMoveAndResizeWithoutRestart()
    {
        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);
        var processId = ModuleProcessId();

        Step("Changing the activation modifier from Alt to Windows key through Settings");
        SelectModifier(useWindowsKey: true);

        DragAndAssert(Key.LWin, resize: false);
        DragAndAssert(Key.LWin, resize: true);
        DragAndAssert(Key.LWin, resize: false, oppositeEdgeResize: true);
        DragAndAssert(Key.LWin, resize: true, oppositeEdgeResize: true, resizeModifierFirst: true);
        DragAndAssert(Key.Alt, resize: false, expectedChange: false);
        DragAndAssert(Key.Alt, resize: true, expectedChange: false);
        Assert.AreEqual(processId, ModuleProcessId(), "Changing the modifier must hot-reload without restarting the module.");
    }

    [TestMethod]
    public void ExcludedApplicationCannotBeMovedOrResized()
    {
        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);
        var processId = ModuleProcessId();
        var executable = Path.GetFileName(Environment.ProcessPath)
            ?? throw new InvalidOperationException("The fixture executable name is unavailable.");

        Step($"Excluding the fixture application '{executable}' through Settings");
        var excluded = Find<TextBox>(By.AccessibilityId("TextBox_GrabAndMove_ExcludedApps"));
        excluded.SetText(executable);
        WaitForSetting("excluded_apps", executable);
        WaitForUnacknowledgedReload();
        DragAndAssert(Key.Alt, resize: false, expectedChange: false);
        DragAndAssert(Key.Alt, resize: true, expectedChange: false);
        DragAndAssert(Key.Alt, resize: false, expectedChange: false, oppositeEdgeResize: true);
        DragAndAssert(Key.Alt, resize: true, expectedChange: false, oppositeEdgeResize: true);

        Step("Removing the application exclusion and verifying the same window works again");
        excluded.SetText(string.Empty);
        WaitForSetting("excluded_apps", string.Empty);
        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);
        Assert.AreEqual(processId, ModuleProcessId(), "Exclusion changes must apply without restarting the module.");
    }

    [TestMethod]
    public void DisablingModuleStopsModifierMoveAndResize()
    {
        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);

        Step("Disabling Grab And Move through Settings and awaiting process exit");
        SetToggle(EnableToggle(), false);
        WaitForModule(expected: false);
        DragAndAssert(Key.Alt, resize: false, expectedChange: false);
        DragAndAssert(Key.Alt, resize: true, expectedChange: false);

        Step("Re-enabling Grab And Move through Settings");
        SetToggle(EnableToggle(), true);
        WaitForModule(expected: true);
        DragAndAssert(Key.Alt, resize: false);
        DragAndAssert(Key.Alt, resize: true);
    }

    [TestCleanup]
    public async Task CloseFixture()
    {
        await CaptureFailureArtifactsBeforeCleanupAsync();
        try
        {
            ReleaseFixtureInput();
        }
        finally
        {
            fixture?.Dispose();
            fixture = null;
        }
    }

    private static void ReleaseFixtureInput()
    {
        MouseHelper.LeftUp();
        MouseHelper.RightUp();
        KeyboardHelper.ReleaseKey(Key.Alt);
        KeyboardHelper.ReleaseKey(Key.LWin);
        KeyboardHelper.ReleaseKey(Key.Shift);
        KeyboardHelper.ReleaseKey(Key.Ctrl);
    }

    private static void RecordPointerCleanup(TestContext context, string phase)
    {
        using var process = Process.GetCurrentProcess();
        var pointer = MouseHelper.GetMousePosition();
        var state = $"{DateTime.UtcNow:O} {phase}: expected={originalPointer}; actual={pointer}; HID active={hidInput is not null}; " +
            $"session={process.SessionId}; elevated={ElevationHelper.IsCurrentProcessElevated()}; foreground={WindowControl.GetForegroundWindowInfo()}";
        context.WriteLine(state);
        var path = Path.Combine(context.TestResultsDirectory ?? Path.GetTempPath(), "GrabAndMove-pointer-cleanup.txt");
        bool attach = !File.Exists(path);
        File.AppendAllText(path, state + Environment.NewLine);
        if (attach)
        {
            context.AddResultFile(path);
        }
    }

    private static void StopProduct()
    {
        foreach (var name in new[] { "PowerToys", "PowerToys.Settings", ModuleProcess })
        {
            if (!WindowControl.TryKillProcessTreeByNameAndWait(name, 10_000))
            {
                throw new InvalidOperationException($"Could not stop '{name}' before restoring module settings.");
            }
        }
    }

    private static int ModuleProcessId()
    {
        var processes = Process.GetProcessesByName(ModuleProcess);
        try
        {
            Assert.HasCount(1, processes, $"Expected exactly one {ModuleProcess} process.");
            return processes[0].Id;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static void WaitForModule(bool expected)
    {
        var result = WaitHelper.WaitForStable(
            () =>
            {
                var processes = Process.GetProcessesByName(ModuleProcess);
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
            timeoutMS: 15_000,
            requiredConsecutiveMatches: 3);
        Assert.IsTrue(result.Succeeded, $"Expected {ModuleProcess} running={expected}; last process count={result.LastObservation}. Check Runner Settings IPC logs.");
    }

    private bool IsGeometryVisible()
    {
        var bounds = fixture!.Bounds;
        return WindowControl.EnumerateProcessWindows([ModuleProcessId()]).Any(window =>
            window.ClassName == OverlayClass && window.IsVisible &&
            window.Width < bounds.Width && window.Height < bounds.Height);
    }

    private void AssertGeometryVisible(bool expected)
    {
        var result = WaitHelper.WaitForStable(IsGeometryVisible, visible => visible == expected, 5_000, requiredConsecutiveMatches: 3);
        Assert.IsTrue(result.Succeeded, $"Expected geometry overlay visible={expected}; last visible={result.LastObservation}.");
    }

    private static void SetToggle(ToggleSwitch toggle, bool enabled)
    {
        if (toggle.IsOn != enabled)
        {
            toggle.Invoke(msPostAction: 0);
        }

        Assert.IsTrue(toggle.WaitForProperty("ToggleState", enabled ? "On" : "Off", 5_000), $"The Settings switch did not become {enabled}.");
    }

    private static void WaitForSetting<T>(string property, T expected)
    {
        var result = WaitHelper.WaitForStable(
            () =>
            {
                using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var settings = JsonDocument.Parse(stream);
                return settings.RootElement.GetProperty("properties").GetProperty(property).GetProperty("value").Deserialize<T>();
            },
            value => EqualityComparer<T>.Default.Equals(expected, value),
            10_000,
            requiredConsecutiveMatches: 3,
            shouldRetryException: error => error is IOException or JsonException);
        Assert.IsTrue(result.Succeeded, $"Runner did not persist {property}={expected}; last value={result.LastObservation}, error={result.LastException}.");
    }

    private static void WaitForUnacknowledgedReload()
    {
        // Persistence precedes delivery of the reload event, which has no acknowledgement.
        // Negative assertions need this bounded settle so old settings cannot produce a false pass.
        Thread.Sleep(3_000);
    }

    private static string ForegroundDiagnostic()
    {
        var foreground = WindowControl.GetForegroundWindowInfo();
        return $"Foreground HWND={foreground.Hwnd}, process='{foreground.ProcessName}', title='{foreground.Title}'.";
    }

    private void SelectModifier(bool useWindowsKey)
    {
        SelectModifierOption("Activation modifier key", useWindowsKey ? "Windows key" : "Alt", "modifierKey", useWindowsKey ? 1 : 0);
    }

    private void SelectOppositeResizeModifier(int selection)
    {
        var text = selection switch
        {
            0 => "Ctrl",
            1 => "Shift",
            _ => "Disabled",
        };
        SelectModifierOption("Opposite-edge resize modifier", text, "oppositeResizeModifier", selection);
    }

    private void SelectModifierOption(string name, string text, string property, int value)
    {
        var modifier = Find<ComboBox>(By.Name(name));
        Step($"Selecting '{text}' through UIA while foreground is {WindowControl.GetForegroundWindowInfo()}");
        modifier.Invoke(msPostAction: 0);

        // WinUI exposes the dropdown in a process-owned popup, not the Settings HWND's tree.
        var settings = Microsoft.PowerToys.UITest.Session.FromProcess(
            Session.ProcessId.ToString(CultureInfo.InvariantCulture),
            attributeAs: PowerToysModule.PowerToysSettings);
        var option = WaitHelper.WaitForStable(
            () => settings.FindAll<Element>(By.Name(text), 0)
                .Where(element => element.Name == text && element.ControlType == "ListItem")
                .DistinctBy(element => element.Selector).ToArray(),
            items => items is { Length: 1 },
            30_000,
            requiredConsecutiveMatches: 2,
            shouldRetryException: ShellMenu.IsTransientElementException);
        if (!option.Succeeded)
        {
            Assert.Fail($"Settings did not expose exactly one modifier option named '{text}': {settings.Inspect(depth: 12)}");
        }

        option.LastObservation![0].Invoke(msPostAction: 0);

        // Each fresh sample needs two CLI round trips, including on constrained CPUs.
        var selected = WaitHelper.WaitForStable(
            () => Session.Find<ComboBox>(By.Name(name), 500).SelectedText,
            selectedText => string.Equals(selectedText, text, StringComparison.Ordinal),
            30_000,
            requiredConsecutiveMatches: 3,
            shouldRetryException: ShellMenu.IsTransientElementException);
        Assert.IsTrue(selected.Succeeded, $"The modifier UI did not select '{text}'; last selection='{selected.LastObservation}', stable samples={selected.ConsecutiveMatches}/3, error={selected.LastException}.");
        WaitForSetting(property, value);
    }

    private ToggleSwitch EnableToggle() => Find<ToggleSwitch>(By.Name("Grab And Move"));

    private void FocusFixture()
    {
        Assert.IsNotNull(fixture);
        Step($"Focusing fixture HWND={fixture.Handle}");
        fixture.Focus();
    }

    private void DragAndAssert(
        Key modifier,
        bool resize,
        bool expectedChange = true,
        Action? duringDrag = null,
        bool retryUnclaimedMove = false,
        bool oppositeEdgeResize = false,
        bool resizeModifierFirst = false,
        int releaseModifierAtStep = 0,
        Key resizeModifier = Key.Ctrl)
    {
        Assert.IsNotNull(fixture);
        FocusFixture();
        var before = fixture.Bounds;
        var client = fixture.ClientBounds;

        // Repeated shrinking can put the fractional start in the title bar.
        // A passed-through gesture there would move the window without Grab And Move.
        var start = oppositeEdgeResize
            ? new Point(
                Math.Max(before.Left + (before.Width / 8), client.Left + 1),
                Math.Max(before.Top + (before.Height / 8), client.Top + 1))
            : resize
                ? new Point(before.Right - 60, before.Bottom - 60)
                : new Point(before.Left + (before.Width / 2), before.Top + (before.Height / 2));
        Assert.IsTrue(client.Contains(start), $"The gesture must start in the inert client area; start={start}, client={client}, window={before}.");
        var expected = expectedChange
            ? oppositeEdgeResize
                ? new Rectangle(before.X, before.Y, before.Width - DeltaX, before.Height - DeltaY)
                : resize
                    ? new Rectangle(before.X, before.Y, before.Width + DeltaX, before.Height + DeltaY)
                    : new Rectangle(before.X + DeltaX, before.Y + DeltaY, before.Width, before.Height)
            : before;
        Step($"{modifier}+{(oppositeEdgeResize ? $"{resizeModifier}+" : string.Empty)}{(resize ? "right" : "left")} drag from {start}; before={before}, expected={expected}");
        MouseHelper.MoveTo(start.X, start.Y);
        var cursor = WaitHelper.WaitForStable(
            MouseHelper.GetMousePosition,
            position => position == (start.X, start.Y) &&
                        WindowControl.IsPointOwnedByWindow(fixture.Handle, start.X, start.Y),
            5_000,
            requiredConsecutiveMatches: 3);
        Assert.IsTrue(cursor.Succeeded, $"The gesture cursor did not settle over fixture {fixture.Handle} at {start}: {cursor.LastObservation}.");
        var clicksBeforeDrag = fixture.ClientClickCount;
        bool boundsChanged;
        try
        {
            if (oppositeEdgeResize && resizeModifierFirst)
            {
                SetResizeModifierState(resizeModifier, pressed: true);
            }

            KeyboardHelper.PressKey(modifier);
            if (oppositeEdgeResize && !resizeModifierFirst)
            {
                SetResizeModifierState(resizeModifier, pressed: true);
            }

            if (resize)
            {
                MouseHelper.RightDown();
            }
            else
            {
                MouseHelper.LeftDown();
            }

            for (var step = 1; step <= 16; step++)
            {
                if (oppositeEdgeResize && step == releaseModifierAtStep)
                {
                    SetResizeModifierState(resizeModifier, pressed: false);
                }

                MouseHelper.MoveTo(start.X + (DeltaX * step / 16), start.Y + (DeltaY * step / 16));
                Thread.Sleep(30);
            }

            var endpoint = WaitHelper.WaitForStable(
                MouseHelper.GetMousePosition,
                position => position == (start.X + DeltaX, start.Y + DeltaY),
                5_000,
                requiredConsecutiveMatches: 3);
            Assert.IsTrue(endpoint.Succeeded, $"The gesture cursor did not reach its endpoint: {endpoint.LastObservation}.");

            boundsChanged = fixture.Bounds != before;
            duringDrag?.Invoke();
        }
        finally
        {
            if (resize)
            {
                MouseHelper.RightUp();
            }
            else
            {
                MouseHelper.LeftUp();
            }

            KeyboardHelper.ReleaseKey(modifier);
            if (oppositeEdgeResize)
            {
                SetResizeModifierState(resizeModifier, pressed: false);
            }
        }

        if (expectedChange)
        {
            var result = WaitHelper.WaitForStable(
                () => fixture.Bounds,
                bounds =>
                {
                    boundsChanged |= bounds != before;
                    return bounds == expected;
                },
                5_000,
                requiredConsecutiveMatches: 3);
            if (!result.Succeeded && retryUnclaimedMove && !boundsChanged && fixture.ClientClickCount > clicksBeforeDrag)
            {
                // The fixture received the button press and never moved: the module did not capture this gesture.
                Step("The first drag reached the fixture as a client click without moving it; re-establishing focus and retrying once.");
                DragAndAssert(modifier, resize);
                return;
            }

            Assert.IsTrue(result.Succeeded, $"Expected exact physical bounds {expected}; last bounds={result.LastObservation}. {ForegroundDiagnostic()}");
        }
        else
        {
            var observation = Stopwatch.StartNew();
            do
            {
                Assert.AreEqual(expected, fixture.Bounds, "A blocked modifier gesture changed the fixture geometry.");
                Thread.Sleep(100);
            }
            while (observation.ElapsedMilliseconds < 2_000);
        }
    }

    private static void SetResizeModifierState(Key key, bool pressed)
    {
        if (pressed)
        {
            KeyboardHelper.PressKey(key);
        }
        else
        {
            KeyboardHelper.ReleaseKey(key);
        }

        // HID keyboard and mouse reports are delivered independently. Submitting a
        // keyboard report doesn't mean its key state is visible to the mouse hook yet.
        var observed = WaitHelper.WaitForStable(
            () => KeyboardHelper.IsKeyDown(key),
            down => down == pressed,
            5_000,
            requiredConsecutiveMatches: 3);
        Assert.IsTrue(observed.Succeeded, $"The resize modifier {key} did not become pressed={pressed}; last observed={observed.LastObservation}.");
    }

    private void Step(string message) => TestContext.WriteLine($"[{DateTime.UtcNow:HH:mm:ss.fff}] {message}");
}
