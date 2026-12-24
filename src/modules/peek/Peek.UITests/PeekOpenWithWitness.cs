// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    private string? openWithWitnessDirectory;

    private void RunOpenWithRoutesWitness()
    {
        openWithWitnessDirectory = Path.Combine(Path.GetTempPath(), "PowerToys.Peek.OpenWith", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(openWithWitnessDirectory);
        var source = Path.GetFullPath(@".\TestAssets\7.zip");
        var buttonArchive = Path.Combine(openWithWitnessDirectory, "Button-" + Guid.NewGuid().ToString("N") + ".zip");
        var enterArchive = Path.Combine(openWithWitnessDirectory, "Enter-" + Guid.NewGuid().ToString("N") + ".zip");
        File.Copy(source, buttonArchive);
        File.Copy(source, enterArchive);
        FileSystemAssert.AreFilesEqual(source, buttonArchive);
        FileSystemAssert.AreFilesEqual(source, enterArchive);

        var firstPeek = OpenPeekWindow(buttonArchive);
        var fixture = WindowsFinder.ListByApp("explorer").Single(window => window.Hwnd == explorerWindowHandle);
        var fixtureSession = WindowsFinder.WaitForWindowByApp("explorer", window => window.Hwnd == fixture.Hwnd, 5_000);
        Assert.IsNotNull(fixtureSession, "The original source Explorer HWND must still be available.");
        using var runner = CaptureOpenWithRunner();
        using var firstProcess = Process.GetProcessById(firstPeek.ProcessId);
        using var fixtureProcess = Process.GetProcessById(fixture.ProcessId);
        _ = runner.SafeHandle;
        _ = firstProcess.SafeHandle;
        _ = fixtureProcess.SafeHandle;
        var runnerStart = runner.StartTime;
        var fixtureProcessStart = fixtureProcess.StartTime;
        AssertArchiveNotOpen(buttonArchive);
        firstPeek.Find<Button>(By.AccessibilityId("LaunchAppButton"), 5_000).Invoke();
        var buttonDestination = WaitForOpenWithArchive(buttonArchive, "button");

        // Keep Runner and the source Explorer. Only the owned Peek is reset, so Enter
        // still starts with a genuinely fresh preview, not the first route's live control.
        Assert.IsTrue(
            WindowControl.TryCloseByApp(PeekProcessName, window => window.Hwnd == firstPeek.WindowHandle && window.ProcessId == firstPeek.ProcessId),
            "The first owned Peek window did not close normally.");
        Assert.IsTrue(StopPeekProcess(), "The first Peek generation did not stop before the independent Enter route.");
        Assert.IsTrue(firstProcess.HasExited, "Enter must not reuse the first Peek process.");
        Assert.IsFalse(runner.HasExited, "The original Runner must survive between both routes.");
        Assert.AreEqual(openWithWitnessDirectory, ExplorerShell.TryGetFolderPath(new IntPtr(fixture.Hwnd)), true, "The source Explorer must remain on its owned fixture folder.");

        SetExplorerSelection(fixtureSession, [enterArchive], enterArchive);
        var secondPeek = SendPeekHotkeyWithRetry(enterArchive);
        EnsurePeekReady(secondPeek);
        Assert.AreNotEqual(firstPeek.ProcessId, secondPeek.ProcessId, "Enter requires a fresh Peek generation.");
        AssertArchiveNotOpen(enterArchive);
        EnsurePeekWindowForeground(secondPeek);
        secondPeek.Find<Button>(By.AccessibilityId("LaunchAppButton"), 5_000).Focus();
        Assert.AreEqual(secondPeek.WindowHandle, WindowControl.GetForegroundWindowHandle().ToInt64(), "The exact second Peek must receive physical Enter.");
        KeyboardHelper.SendKeys(Key.Enter);
        var enterDestination = WaitForOpenWithArchive(enterArchive, "physical Enter");

        Assert.IsFalse(runner.HasExited, "Both routes must reuse one Runner, not repeat test-scope startup.");
        Assert.AreEqual(runnerStart, runner.StartTime, "Runner PID reuse must not hide a restart.");
        Assert.IsFalse(fixtureProcess.HasExited, "The original source Explorer process must survive both routes.");
        Assert.AreEqual(fixtureProcessStart, fixtureProcess.StartTime, "The source Explorer process must not be replaced.");
        Assert.AreEqual(openWithWitnessDirectory, ExplorerShell.TryGetFolderPath(new IntPtr(fixture.Hwnd)), true, "Both routes must reuse the exact source Explorer HWND/folder.");
        TestContext.WriteLine(
            $"Open-with complete: Runner pid={runner.Id}, start={runnerStart:O}; source Explorer hwnd={fixture.Hwnd}, pid={fixture.ProcessId}; " +
            $"button Peek={firstPeek.ProcessId}, destination={buttonDestination.Hwnd}, archive={buttonArchive}; " +
            $"Enter Peek={secondPeek.ProcessId}, destination={enterDestination.Hwnd}, archive={enterArchive}. One source Explorer launch, two independent inputs.");
    }

    private static Process CaptureOpenWithRunner()
    {
        var expected = SessionHelper.GetExecutablePath(PowerToysModule.Runner);
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(expected));
        Process? captured = null;
        try
        {
            captured = processes.Single(process =>
                process.SessionId == Process.GetCurrentProcess().SessionId &&
                string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase));
            return captured;
        }
        finally
        {
            foreach (var process in processes.Where(process => process != captured))
            {
                process.Dispose();
            }
        }
    }

    private static void AssertArchiveNotOpen(string archivePath)
    {
        Assert.IsFalse(
            WindowsFinder.ListByApp("explorer").Any(window =>
                string.Equals(ExplorerShell.TryGetFolderPath(new IntPtr(window.Hwnd)), archivePath, StringComparison.OrdinalIgnoreCase)),
            $"The exact archive must not already be open before its input route: {archivePath}");
    }

    private WindowsFinder.WindowInfo WaitForOpenWithArchive(string archivePath, string route)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        WindowsFinder.WindowInfo? previous = null;
        var stable = 0;
        while (DateTime.UtcNow < deadline)
        {
            var matches = WindowsFinder.ListByApp("explorer").Where(window =>
                IsExplorerFileWindow(window) &&
                TitleMatchesName(window.Title, Path.GetFileNameWithoutExtension(archivePath)) &&
                string.Equals(ExplorerShell.TryGetFolderPath(new IntPtr(window.Hwnd)), archivePath, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1)
            {
                var destination = matches[0];
                stable = previous?.Hwnd == destination.Hwnd && previous?.ProcessId == destination.ProcessId ? stable + 1 : 1;
                previous = destination;
                if (stable >= ExplorerSelectionStableSamples)
                {
                    TestContext.WriteLine($"Open-with {route} exact destination: hwnd={destination.Hwnd}, pid={destination.ProcessId}, title='{destination.Title}', ShellFolder='{archivePath}', stable={stable}.");
                    return destination;
                }
            }
            else
            {
                previous = null;
                stable = 0;
            }

            Thread.Sleep(250);
        }

        Assert.Fail($"The default program did not open the exact ZIP archive after {route}: {archivePath}");
        return null!;
    }
}
