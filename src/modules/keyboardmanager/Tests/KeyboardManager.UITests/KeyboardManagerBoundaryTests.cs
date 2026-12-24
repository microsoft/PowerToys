// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.KeyboardManager.UITests;

/// <summary>
/// Two integration boundaries: editor commit to real input, and app routing across foreground lifetime.
/// Decision matrices belong to the production-shared headless suites, not additional desktop rows.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class KeyboardManagerBoundaryTests : KeyboardManagerTestBase
{
    private const int Control = 0xA2;
    private const int Alt = 0xA4;
    private static KeyboardInputFixtureLock? fixtureLock;

    protected override bool ReuseScopeAcrossTests => true;

    [ClassInitialize]
    public static void InitializeClass(TestContext context)
    {
        _ = context;
        fixtureLock = KeyboardInputFixtureLock.Acquire();
    }

    [ClassCleanup]
    public static void CleanupClass()
    {
        fixtureLock?.Dispose();
        fixtureLock = null;
    }

    [TestCleanup]
    public Task CleanupTest() => CleanupKeyboardManagerTestAsync();

    [TestMethod(DisplayName = "KeyboardManager.Boundary.EditorCommitToRealHook")]
    [TestCategory("Keyboard Manager")]
    public void EditorSaveReloadReachesRealHook()
    {
        var editor = OpenEditor();
        editor.Find<Button>(By.AccessibilityId("NewRemappingBtn")).Invoke(msPostAction: 0);
        var dialog = Session.FromProcess(KeyboardManagerTestConstants.EditorProcessName);
        Assert.IsTrue(dialog.WaitForElement(By.AccessibilityId("TriggerKeyToggleBtn"), timeoutMS: 10_000));
        Record(dialog, "TriggerKeyToggleBtn", Key.A);
        Record(dialog, "ActionKeyToggleBtn", (Key)Control, Key.V);
        var save = dialog.Find<Button>(By.AccessibilityId("PrimaryButton"));
        Assert.IsTrue(save.IsEnabled, "A complete key-to-shortcut draft did not enable Save.");
        save.Invoke(msPostAction: 0);
        Assert.IsTrue(
            editor.WaitFor(
                () => HasSavedPasteMapping() &&
                    (KeyboardManagerSettings.ReadEditorSettings()["ShortcutSettingsDictionary"] as JsonObject)?.Count == 1,
                timeoutMS: 10_000),
            "The real dialog did not commit the mapping to both stores.");
        var metadata = KeyboardManagerSettings.ReadEditorSettings();
        var profile = KeyboardManagerSettings.ReadProfile();
        Assert.IsTrue(CloseEditor());
        editor = OpenEditor();
        Assert.AreEqual(1, editor.FindAll<Button>(By.AccessibilityId("MappingMenuButton")).Count(row => row.Displayed));
        Assert.IsTrue(JsonNode.DeepEquals(profile, KeyboardManagerSettings.ReadProfile()), "Reopen changed the native mapping.");
        Assert.IsTrue(JsonNode.DeepEquals(metadata, KeyboardManagerSettings.ReadEditorSettings()), "Reopen changed the mapping UUID or metadata.");
        Assert.IsTrue(CloseEditor(), "Recording/editor capture must be gone before exercising the real engine hook.");

        // The entire clipboard is an owned, disposable resource in the isolated UI-test guest.
        // This suite must never run on a borrowed user desktop.
        const string replacement = "keyboard-boundary";
        using var input = new NotepadInputWindow();
        using var recorder = new KeyboardEventRecorder();
        AssertCompatibleIntegrity(input);
        Assert.IsTrue(ClipboardHelper.SetText(replacement), "The owned clipboard fixture was unavailable.");
        try
        {
            Assert.IsTrue(input.FocusInput());
            KeyboardHelper.SendKey(Key.A);
            Assert.IsTrue(
                recorder.WaitForSequence(
                    KeyboardManagerTestConstants.SingleKeyInjectedFlag,
                    5_000,
                    new ExpectedKeyboardEvent(Control, true),
                    new ExpectedKeyboardEvent((int)Key.V, true),
                    new ExpectedKeyboardEvent((int)Key.V, false),
                    new ExpectedKeyboardEvent(Control, false)),
                $"The installed hook did not emit/release the saved chord: {recorder.DescribeGeneratedEvents()}");
            Assert.IsTrue(input.WaitForText(replacement, 5_000), "Real paste did not replace the source key.");
            KeyboardHelper.SendKey(Key.C);
            Assert.IsTrue(input.WaitForText(replacement + "c", 5_000), "Ordinary typing remained modified after the remap.");
        }
        finally
        {
            Assert.IsTrue(WaitFor(ClipboardHelper.Clear, 3_000), "The owned disposable clipboard could not be cleared.");
        }
    }

    [TestMethod(DisplayName = "KeyboardManager.Boundary.ForegroundLifetimeAndScope")]
    [TestCategory("Keyboard Manager")]
    public void ScopedShortcutSurvivesActualForegroundChangeAndClosure()
    {
        using var input = new NotepadInputWindow();
        using var other = new CalculatorInputWindow();
        using var recorder = new KeyboardEventRecorder();
        AssertCompatibleIntegrity(input);
        Assert.IsTrue(input.FocusInput());
        string targetApp = WindowControl.GetForegroundWindowInfo().ProcessName;
        Assert.IsFalse(string.IsNullOrWhiteSpace(targetApp));
        var profile = KeyboardManagerSettings.BuildProfile(
            shortcutRemaps: new[]
            {
                new ShortcutRemap(new[] { Control, (int)Key.U }, new[] { (int)Key.F12 }),
                new ShortcutRemap(new[] { Control, (int)Key.U }, new[] { (int)Key.B }, targetApp),
                new ShortcutRemap(new[] { Control, (int)Key.Q }, new[] { Alt, (int)Key.Tab }, targetApp),
                new ShortcutRemap(new[] { Control, (int)Key.W }, new[] { Alt, (int)Key.F4 }, targetApp),
            });
        KeyboardManagerSettings.ApplyProfile(profile);
        Assert.IsTrue(input.FocusInput());
        Assert.IsTrue(
            WaitFor(
                () =>
                {
                    recorder.Clear();
                    KeyboardHelper.SendKey((Key)KeyboardManagerTestConstants.LoadProbeSourceKey);
                    return recorder.WaitForSequence(
                        KeyboardManagerTestConstants.SingleKeyInjectedFlag,
                        1_000,
                        new ExpectedKeyboardEvent(KeyboardManagerTestConstants.LoadProbeTargetKey, true),
                        new ExpectedKeyboardEvent(KeyboardManagerTestConstants.LoadProbeTargetKey, false));
                },
                timeoutMS: 10_000),
            "The engine did not consume the owned profile before scope testing.");

        recorder.Clear();
        SendControlChord(Key.U);
        Assert.IsTrue(input.WaitForText("b", 5_000), "The real matching process did not receive its scoped target.");
        Assert.IsTrue(other.FocusInput());
        recorder.Clear();
        SendControlChord(Key.U);
        AssertTarget(recorder, (int)Key.F12);
        Assert.IsFalse(recorder.Snapshot().Any(item => item.ExtraInfo == KeyboardManagerTestConstants.ShortcutInjectedFlag && item.VirtualKey == (int)Key.B));

        // Establish a deterministic two-owned-window MRU pair before the remapped task switch.
        Assert.IsTrue(other.FocusInput());
        Assert.IsTrue(input.FocusInput());
        recorder.Clear();
        SendControlChord(Key.Q);
        AssertChordReleased(recorder, Key.Tab);
        Assert.IsTrue(WindowControl.WaitForForeground(other.Handle, 5_000, requiredConsecutiveMatches: 2), "Alt+Tab did not reach the other owned fixture.");

        Assert.IsTrue(input.FocusInput());
        recorder.Clear();
        SendControlChord(Key.W);
        AssertChordReleased(recorder, Key.F4);
        Assert.IsTrue(
            WaitFor(() => !input.IsOpen, timeoutMS: 10_000),
            "The scoped close action did not close the exact owned document.");
        Assert.IsTrue(other.FocusInput());
        recorder.Clear();
        SendControlChord(Key.U);
        AssertTarget(recorder, (int)Key.F12);
        Assert.IsFalse(KeyboardHelper.IsKeyDown((Key)Alt), "The departed application stranded target Alt.");
        Assert.IsFalse(KeyboardHelper.IsKeyDown((Key)Control), "The departed application stranded source Ctrl.");
    }

    private static bool WaitFor(Func<bool> observation, int timeoutMS)
    {
        var elapsed = Stopwatch.StartNew();
        do
        {
            if (observation())
            {
                return true;
            }

            Thread.Sleep(100);
        }
        while (elapsed.ElapsedMilliseconds < timeoutMS);

        return false;
    }

    private static bool HasSavedPasteMapping() =>
        (KeyboardManagerSettings.ReadProfile()["remapKeys"]?["inProcess"] as JsonArray)?.Any(
            row => row?["originalKeys"]?.GetValue<string>() == "65" &&
                row?["newRemapKeys"]?.GetValue<string>() == $"{Control};{(int)Key.V}") == true;

    private void AssertCompatibleIntegrity(IKeyboardInputWindow input)
    {
        Assert.IsTrue(input.FocusInput());
        var foreground = WindowControl.GetForegroundWindowInfo();
        var target = KeyboardProcessToken.Read(foreground.ProcessId);
        var engines = Process.GetProcessesByName("PowerToys.KeyboardManagerEngine");
        KeyboardProcessToken engineToken;
        try
        {
            Assert.AreEqual(1, engines.Length, "The isolated fixture must have one owned Keyboard Manager engine.");
            engineToken = KeyboardProcessToken.Read(engines[0].Id);
        }
        finally
        {
            foreach (var engine in engines)
            {
                engine.Dispose();
            }
        }

        TestContext.WriteLine($"Real tokens: engine IL=0x{engineToken.IntegrityRid:X}, UIAccess={engineToken.UiAccess}; fixture IL=0x{target.IntegrityRid:X}, UIAccess={target.UiAccess}.");
        Assert.IsTrue(
            engineToken.IntegrityRid >= target.IntegrityRid || engineToken.UiAccess,
            "This witness requires compatible real engine/foreground integrity; it does not prove a separately authorized elevated matrix.");
    }

    private static void Record(Session dialog, string id, params Key[] keys)
    {
        var toggle = dialog.Find<Element>(By.AccessibilityId(id));
        toggle.Invoke(msPostAction: 0);
        Assert.IsTrue(toggle.WaitForProperty("ToggleState", "On", 3_000));
        try
        {
            foreach (var key in keys)
            {
                KeyboardHelper.PressKey(key);
            }
        }
        finally
        {
            foreach (var key in keys.Reverse())
            {
                KeyboardHelper.ReleaseKey(key);
            }
        }

        toggle = dialog.Find<Element>(By.AccessibilityId(id));
        if (toggle.GetProperty("ToggleState") == "On")
        {
            toggle.Invoke(msPostAction: 0);
        }

        Assert.IsTrue(toggle.WaitForProperty("ToggleState", "Off", 3_000));
    }

    private static void SendControlChord(Key action)
    {
        try
        {
            KeyboardHelper.PressKey((Key)Control);
            KeyboardHelper.PressKey(action);
        }
        finally
        {
            KeyboardHelper.ReleaseKey(action);
            KeyboardHelper.ReleaseKey((Key)Control);
        }
    }

    private static void AssertTarget(KeyboardEventRecorder recorder, int key) =>
        Assert.IsTrue(
            recorder.WaitForSequence(
                KeyboardManagerTestConstants.ShortcutInjectedFlag,
                5_000,
                new ExpectedKeyboardEvent(key, true),
                new ExpectedKeyboardEvent(key, false)),
            $"The real foreground route emitted the wrong target: {recorder.DescribeGeneratedEvents()}");

    private static void AssertChordReleased(KeyboardEventRecorder recorder, Key action) =>
        Assert.IsTrue(
            recorder.WaitForSequence(
                KeyboardManagerTestConstants.ShortcutInjectedFlag,
                5_000,
                new ExpectedKeyboardEvent(Alt, true),
                new ExpectedKeyboardEvent((int)action, true),
                new ExpectedKeyboardEvent((int)action, false),
                new ExpectedKeyboardEvent(Alt, false)),
            $"The foreground-changing chord did not release: {recorder.DescribeGeneratedEvents()}");
}
