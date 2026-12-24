// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    // Not routine coverage until the candidate passes on an approved live desktop.
    // Set only in the explicitly scoped test process; default suite behavior is unchanged.
    private const string PinSessionWitnessEnvironmentVariable = "POWERTOYS_PEEK_PIN_SESSION_WITNESS";
    private const int PinSessionStableSamples = 4;
    private string? pinSessionWitnessDirectory;

    private (string First, string Second) PreparePinSessionWitnessImages(string first, string second)
    {
        pinSessionWitnessDirectory = Path.Combine(Path.GetTempPath(), "PowerToys.Peek.PinSession", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pinSessionWitnessDirectory);
        var firstCopy = Path.Combine(pinSessionWitnessDirectory, Path.GetFileName(first));
        var secondCopy = Path.Combine(pinSessionWitnessDirectory, Path.GetFileName(second));
        File.Copy(first, firstCopy);
        File.Copy(second, secondCopy);
        FileSystemAssert.AreFilesEqual(first, firstCopy);
        FileSystemAssert.AreFilesEqual(second, secondCopy);

        using var firstImage = Image.FromFile(firstCopy);
        using var secondImage = Image.FromFile(secondCopy);
        Assert.AreNotEqual(firstImage.Size, secondImage.Size, "Pin-session fixtures must have genuinely different source dimensions.");
        TestContext.WriteLine(
            $"OPT-IN pin-session fixtures: {firstCopy}={firstImage.Width}x{firstImage.Height}; " +
            $"{secondCopy}={secondImage.Width}x{secondImage.Height}. Original bytes preserved.");
        return (firstCopy, secondCopy);
    }

    private void RunPinSessionWitness(
        Session original,
        Session current,
        string firstPath,
        string secondPath,
        WindowBounds pinnedBounds,
        Process resident)
    {
        // The original method's move/pin/close/reopen-on-another-image assertion ran
        // unchanged before this extension. No other baseline method is retired.
        Assert.IsFalse(resident.HasExited, "The original resident captured before the baseline close must still be alive.");
        var residentStart = resident.StartTime;
        ObservePinSession(original, current, secondPath, pinned: true, "baseline different-file reopen", b => BoundsMatch(pinnedBounds, b));
        AssertPinSessionSelection(secondPath);

        current = SwitchPinSession(original, current, Key.Right, firstPath, pinned: true, b => BoundsMatch(pinnedBounds, b));
        current = SwitchPinSession(original, current, Key.Left, secondPath, pinned: true, b => BoundsMatch(pinnedBounds, b));
        current = SwitchPinSession(original, current, Key.Right, firstPath, pinned: true, b => BoundsMatch(pinnedBounds, b));

        // Relative to the initial preview, this is the legacy same-file test's
        // +150/+75 placement, without launching another initial preview.
        var reopenPinnedBounds = MoveWindowBy(current, 50, 25);
        ObservePinSession(original, current, firstPath, pinned: true, "pinned move before same-file close", b => BoundsMatch(reopenPinnedBounds, b));
        current = CloseAndReopenPinSession(original, current, firstPath, pinned: true, b => BoundsMatch(reopenPinnedBounds, b));

        // Unpin is an actual title-bar action, not an injected policy boolean.
        SetPinSessionState(original, current, firstPath, pinned: false);
        var beforeSwitch = MoveWindowBy(current, 50, 25);
        var switchMonitor = MonitorInfo.GetFromWindow(new IntPtr(current.WindowHandle));
        current = SwitchPinSession(
            original,
            current,
            Key.Right,
            secondPath,
            pinned: false,
            b => SizeDiffers(beforeSwitch, b) && ResizedAroundCenter(beforeSwitch, b, switchMonitor));
        var secondSize = GetWindowBounds(current);
        current = SwitchPinSession(
            original,
            current,
            Key.Left,
            firstPath,
            pinned: false,
            b => SizeDiffers(secondSize, b) && ResizedAroundCenter(secondSize, b, switchMonitor));

        // Move deliberately away from default centering so a missing placement
        // reset cannot pass merely because the preview was already centered.
        var monitor = MonitorInfo.GetFromWindow(new IntPtr(current.WindowHandle));
        var beforeReopen = MovePinSessionAwayFromCenter(current, monitor);
        var defaultCenter = ((monitor.Left + monitor.Right) / 2, (monitor.Top + monitor.Bottom) / 2);
        Assert.IsTrue(
            Math.Abs(beforeReopen.Center.X - defaultCenter.Item1) > 50 ||
            Math.Abs(beforeReopen.Center.Y - defaultCenter.Item2) > 50,
            "The reset witness requires a visibly off-center pre-close position.");
        current = CloseAndReopenPinSession(
            original,
            current,
            firstPath,
            pinned: false,
            b => Math.Abs(b.Center.X - defaultCenter.Item1) <= 5 &&
                 Math.Abs(b.Center.Y - defaultCenter.Item2) <= 5 &&
                 Math.Abs(b.Width - beforeReopen.Width) <= 10 &&
                 Math.Abs(b.Height - beforeReopen.Height) <= 10);
        Assert.IsFalse(resident.HasExited, "The captured resident process must survive the entire pin/unpin journey.");
        Assert.AreEqual(residentStart, resident.StartTime, "PID reuse must not masquerade as resident continuity.");
        TestContext.WriteLine(
            $"OPT-IN pin-session complete: original pid={original.ProcessId}, hwnd={original.WindowHandle}; " +
            $"final pid={current.ProcessId}, hwnd={current.WindowHandle}. Live result is candidate-only.");
    }

    private Session SwitchPinSession(
        Session original,
        Session current,
        Key key,
        string expectedPath,
        bool pinned,
        Func<WindowBounds, bool> expectedBounds)
    {
        EnsurePeekWindowForeground(current);
        Assert.AreEqual(
            current.WindowHandle,
            WindowControl.GetForegroundWindowHandle().ToInt64(),
            "The exact resident HWND must own the physical navigation input.");
        KeyboardHelper.SendKeys(key);
        var next = WaitForPeekWindow(expectedPath, PeekWindowTimeoutMS);
        Assert.IsNotNull(next, $"One {key} input did not switch to {expectedPath}; no retry/reset may hide a missed transition.");
        ObservePinSession(original, next, expectedPath, pinned, $"same-window {key}", expectedBounds);
        AssertPinSessionSelection(expectedPath);
        return next;
    }

    private Session CloseAndReopenPinSession(
        Session original,
        Session current,
        string expectedPath,
        bool pinned,
        Func<WindowBounds, bool> expectedBounds)
    {
        AssertPinSessionSelection(expectedPath);
        EnsurePeekWindowForeground(current);
        KeyboardHelper.SendKeys(Key.Esc);
        var hidden = WaitHelper.WaitForStable(
            () => WindowControl.EnumerateProcessWindows([original.ProcessId])
                .SingleOrDefault(w => w.Hwnd.ToInt64() == original.WindowHandle),
            w => w.Hwnd.ToInt64() == original.WindowHandle && w.ProcessId == original.ProcessId && !w.IsVisible,
            PeekWindowTimeoutMS,
            PinSessionStableSamples);
        Assert.IsTrue(
            hidden.Succeeded,
            $"Escape must hide, not destroy, the exact resident HWND; last={hidden.LastObservation}.");
        using var resident = Process.GetProcessById(original.ProcessId);
        Assert.IsFalse(resident.HasExited, "Normal close must leave the original resident PID alive.");

        var explorer = new IntPtr(explorerWindowHandle);
        Assert.IsTrue(WindowControl.WaitForForeground(explorer, ExplorerOpenTimeoutMS), "The original owned Explorer must own the reopen chord.");
        AssertPinSessionSelection(expectedPath); // Observe only; never repair the selection here.
        var activationMonitor = MonitorInfo.GetFromWindow(explorer);
        TestContext.WriteLine($"Pin-session reopen foreground monitor: {activationMonitor}.");
        Assert.AreEqual(
            MonitorInfo.GetFromWindow(new IntPtr(original.WindowHandle)).DeviceName,
            activationMonitor.DeviceName,
            "This single-monitor journey requires Explorer and Peek on the same monitor.");
        KeyboardHelper.SendKeys(Key.Ctrl, Key.Space);
        var reopened = WaitForPeekWindow(expectedPath, PeekWindowTimeoutMS);
        Assert.IsNotNull(reopened, "Normal Explorer activation did not reopen the resident preview; no process restart is allowed.");
        ObservePinSession(original, reopened, expectedPath, pinned, "normal close/reset/reopen", expectedBounds);
        AssertPinSessionSelection(expectedPath);
        return reopened;
    }

    private void SetPinSessionState(Session original, Session current, string path, bool pinned)
    {
        // A button is not a TogglePattern. Its visible en-US tooltip describes
        // the next action: Unpin means currently pinned, Pin means unpinned.
        ObservePinSession(original, current, path, !pinned, "before explicit pin action");
        EnsurePeekWindowForeground(current);
        current.Find<Button>(By.AccessibilityId("PinButton"), 5_000).Invoke(msPostAction: 0);
        ObservePinSession(original, current, path, pinned, "after explicit pin action");
    }

    private void ObservePinSession(
        Session original,
        Session current,
        string expectedPath,
        bool pinned,
        string stage,
        Func<WindowBounds, bool>? expectedBounds = null)
    {
        Assert.AreEqual(original.ProcessId, current.ProcessId, $"Resident PID changed: {stage}.");
        Assert.AreEqual(original.WindowHandle, current.WindowHandle, $"Resident HWND changed: {stage}.");
        EnsurePeekReady(current);
        var expectedHelp = pinned ? "Unpin the window" : "Pin the window to the current size";
        EnsurePeekWindowForeground(current);
        var pin = current.Find<Button>(By.AccessibilityId("PinButton"), 5_000);
        var pointer = MouseHelper.GetMousePosition();
        var tooltipScope = Session.FromProcess(current.ProcessId.ToString(CultureInfo.InvariantCulture));
        WaitHelper.StableWaitResult<PinSessionObservation> stable;
        try
        {
            // WinUI's Button does not expose ToolTipService.ToolTip as HelpText.
            // Dismiss any prior tooltip, then physically hover the actual button.
            // Read only the original process's visible ToolTip, never infer state
            // from having clicked Pin or from unchanged placement.
            var beforeHover = GetWindowBounds(current);
            WinappCli.InvokeAssertSuccess("ui", "hover", "--at", $"{beforeHover.Left + 32},{beforeHover.Top + 80}", "-w", current.WindowHandleArg, "--dwell-time", "100", "--json");
            var dismissed = WaitHelper.WaitForStable(
                () => tooltipScope.FindAll<Element>(By.Name("pin the window"), 0).Count(element => element.ControlType == "ToolTip"),
                count => count == 0,
                5_000,
                2);
            Assert.IsTrue(dismissed.Succeeded, "A stale tooltip must disappear before observing Pin state.");
            var hoverX = pin.X + (pin.Width / 2);
            var hoverY = pin.Y + (pin.Height / 2);
            Assert.IsTrue(
                hoverX > beforeHover.Left && hoverX < beforeHover.Left + beforeHover.Width &&
                hoverY > beforeHover.Top && hoverY < beforeHover.Top + beforeHover.Height,
                "The actual Pin button must be inside the resident native window before hover.");
            TestContext.WriteLine($"Pin hover {stage}: button=({pin.X},{pin.Y},{pin.Width},{pin.Height}), native={beforeHover}.");

            // Use the same real pointer driver that reveals the shipped tooltip
            // in the independent CLI observation, including its hover dwell.
            WinappCli.InvokeAssertSuccess("ui", "hover", "PinButton", "-w", current.WindowHandleArg, "--dwell-time", "1000", "--json");
            stable = WaitHelper.WaitForStable(
                () =>
                {
                    var native = WindowControl.EnumerateProcessWindows([original.ProcessId])
                        .SingleOrDefault(w => w.Hwnd.ToInt64() == original.WindowHandle);
                    var tooltips = tooltipScope.FindAll<Element>(By.Name("pin the window"), 0)
                        .Where(element => element.ControlType == "ToolTip").ToList();
                    var help = tooltips.Count == 1 ? tooltips[0].Name : null;
                    var bounds = GetWindowBounds(current);
                    return new PinSessionObservation(
                        native,
                        bounds,
                        help,
                        WindowControl.GetForegroundWindowHandle().ToInt64(),
                        WindowHelper.IsWindowCloaked(new IntPtr(current.WindowHandle)));
                },
                observation => observation is not null &&
                    observation.Window.IsVisible && !observation.Cloaked &&
                    observation.Window.ProcessId == original.ProcessId &&
                    WindowTitleMatches(observation.Window.Title, expectedPath) &&
                    string.Equals(observation.PinTooltip, expectedHelp, StringComparison.Ordinal) &&
                    observation.Foreground == original.WindowHandle &&
                    (expectedBounds?.Invoke(observation.Bounds) ?? true),
                PeekWindowTimeoutMS,
                PinSessionStableSamples);
            if (!stable.Succeeded)
            {
                TestContext.WriteLine($"Pin hover failure before restoring pointer: cursor={MouseHelper.GetMousePosition()}, process UIA={tooltipScope.Inspect(depth: 12)}");
            }
        }
        finally
        {
            MouseHelper.MoveTo(pointer.X, pointer.Y);
        }

        TestContext.WriteLine($"Pin-session {stage}: expected={expectedPath}, pinned={pinned}, last={stable.LastObservation}.");
        var failureMessage = $"Pin-session state did not stabilize: {stage}; expected visible ToolTip='{expectedHelp}', last={stable.LastObservation}. " +
            "Missing/localized tooltip is not accepted as pin-state evidence; use the documented en-US desktop.";
        Assert.IsTrue(stable.Succeeded, failureMessage);
    }

    private void AssertPinSessionSelection(string expectedPath)
    {
        var selection = WaitHelper.WaitForStable(
            () => ExplorerShell.TryGetSelection(new IntPtr(explorerWindowHandle)),
            s => s is not null && s.SelectedPaths.SetEquals([expectedPath]) &&
                string.Equals(s.FocusedPath, expectedPath, StringComparison.OrdinalIgnoreCase),
            ExplorerOpenTimeoutMS,
            PinSessionStableSamples);
        Assert.IsTrue(
            selection.Succeeded,
            $"Actual Shell selection/focus must follow {expectedPath}; last={selection.LastObservation}. No corrective write is allowed.");
    }

    private static WindowBounds MovePinSessionAwayFromCenter(Session current, MonitorInfo.Monitor monitor)
    {
        var bounds = GetWindowBounds(current);
        var targetLeft = monitor.WorkLeft + Math.Max(0, (monitor.WorkWidth - bounds.Width) / 6);
        var targetTop = monitor.WorkTop + Math.Max(0, (monitor.WorkHeight - bounds.Height) / 6);
        return MoveWindowBy(current, targetLeft - bounds.Left, targetTop - bounds.Top);
    }

    private static bool BoundsMatch(WindowBounds expected, WindowBounds actual) =>
        Math.Abs(expected.Left - actual.Left) <= 5 && Math.Abs(expected.Top - actual.Top) <= 5 &&
        Math.Abs(expected.Width - actual.Width) <= 10 && Math.Abs(expected.Height - actual.Height) <= 10;

    private static bool SizeDiffers(WindowBounds before, WindowBounds after) =>
        Math.Abs(before.Width - after.Width) > 10 || Math.Abs(before.Height - after.Height) > 10;

    private static bool ResizedAroundCenter(WindowBounds before, WindowBounds after, MonitorInfo.Monitor monitor) =>
        Math.Abs(after.Left - Math.Max(monitor.WorkLeft, Math.Min(before.Center.X - (after.Width / 2), monitor.WorkRight - after.Width))) <= 5 &&
        Math.Abs(after.Top - Math.Max(monitor.WorkTop, Math.Min(before.Center.Y - (after.Height / 2), monitor.WorkBottom - after.Height))) <= 5;

    private sealed record PinSessionObservation(
        WindowControl.ProcessWindow Window,
        WindowBounds Bounds,
        string? PinTooltip,
        long Foreground,
        bool Cloaked);
}
