// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    private const string ColdUnpinWitnessEnvironmentVariable = "POWERTOYS_PEEK_COLD_UNPIN_WITNESS";

    private void AssertColdPeekReplacement(Session previous, Process original, DateTime originalStart, Session replacement, string stage)
    {
        Assert.IsTrue(original.HasExited, $"The original Peek process must really exit: {stage}.");
        Assert.AreNotEqual(previous.ProcessId, replacement.ProcessId, $"Cold Peek must have a fresh PID: {stage}.");
        using var fresh = Process.GetProcessById(replacement.ProcessId);
        Assert.IsTrue(fresh.StartTime > originalStart, $"Cold Peek must have a later process generation: {stage}.");
        TestContext.WriteLine(
            $"Cold Peek {stage}: previous pid={previous.ProcessId}, start={originalStart:O}, hwnd={previous.WindowHandle}; " +
            $"fresh pid={replacement.ProcessId}, start={fresh.StartTime:O}, hwnd={replacement.WindowHandle}.");
    }

    private void RunColdUnpinSwitchFromFreshPng(Session freshPng, string secondFilePath)
    {
        // Reuse only the genuinely fresh, default-position PNG from the preceding
        // cold reopen. All original switch-case actions and assertions follow.
        using var original = Process.GetProcessById(freshPng.ProcessId);
        _ = original.SafeHandle;
        var originalStart = original.StartTime;
        var movedBounds = MoveWindowBy(freshPng, 200, 100);
        var movedCenter = movedBounds.Center;

        ClickPinButton(freshPng);
        ClickPinButton(freshPng);
        CloseTestWindows(preservePeekProcess: false);

        var unpinnedWindow = OpenPeekWindow(secondFilePath);
        AssertColdPeekReplacement(freshPng, original, originalStart, unpinnedWindow, "PNG to JPEG");
        var unpinnedBounds = GetWindowBounds(unpinnedWindow);
        var unpinnedCenter = unpinnedBounds.Center;

        var sizeChanged = Math.Abs(movedBounds.Width - unpinnedBounds.Width) > 10 ||
                          Math.Abs(movedBounds.Height - unpinnedBounds.Height) > 10;
        var centerChanged = Math.Abs(movedCenter.X - unpinnedCenter.X) > 50 ||
                            Math.Abs(movedCenter.Y - unpinnedCenter.Y) > 50;

        Assert.IsTrue(sizeChanged, "Window size should be different for different file types.");
        Assert.IsTrue(centerChanged, "Window center should move to its default position when unpinned.");
        TestContext.WriteLine($"Cold switch bounds: moved={movedBounds}; fresh JPEG={unpinnedBounds}.");
    }
}
