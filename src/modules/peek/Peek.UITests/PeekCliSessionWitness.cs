// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Peek.UITests;

public partial class PeekFilePreviewTests
{
    private string? cliWitnessDirectory;

    private sealed record CliPreview(Process Process, Session Window, string Path, string? ImageFixture);

    private async Task RunCliSessionWitnessAsync()
    {
        // Reuse the folder case's Runner/lifecycle; the three CLI processes are the
        // actual concurrent-entry boundary, not three more format-conformance tests.
        CloseTestWindows();
        cliWitnessDirectory = Path.Combine(Path.GetTempPath(), "PowerToys.Peek.Cli", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cliWitnessDirectory);
        var png = Path.Combine(cliWitnessDirectory, "8.png");
        var jpeg = Path.Combine(cliWitnessDirectory, "2.jpg");
        var unsupported = Path.Combine(cliWitnessDirectory, "owned-binary.peekunsupported");
        File.Copy(Path.GetFullPath(@".\TestAssets\8.png"), png);
        File.Copy(Path.GetFullPath(@".\TestAssets\2.jpg"), jpeg);
        FileSystemAssert.AreFilesEqual(Path.GetFullPath(@".\TestAssets\8.png"), png);
        FileSystemAssert.AreFilesEqual(Path.GetFullPath(@".\TestAssets\2.jpg"), jpeg);
        File.WriteAllBytes(unsupported, Enumerable.Range(0, 4097).Select(value => (byte)(value % 256)).ToArray());
        File.SetLastWriteTime(unsupported, new DateTime(2020, 2, 3, 4, 5, 6, DateTimeKind.Local));
        var expectedFile = new FileInfo(unsupported);
        var storage = await StorageFile.GetFileFromPathAsync(unsupported);
        var expectedType = storage.DisplayType;
        var logs = SnapshotCliLogs();
        var previews = new List<CliPreview>();
        var started = new List<Process>();
        try
        {
            foreach (var (path, image) in new[] { (png, (string?)"8"), (jpeg, (string?)"2"), (unsupported, (string?)null) })
            {
                var executable = Path.Combine(
                    Path.GetDirectoryName(SessionHelper.GetExecutablePath(PowerToysModule.PowerToysSettings))!,
                    PeekProcessName + ".exe");
                var start = new ProcessStartInfo(executable)
                {
                    WorkingDirectory = Path.GetDirectoryName(executable)!,
                    UseShellExecute = false,
                };
                start.ArgumentList.Add(path);
                var process = Process.Start(start);
                Assert.IsNotNull(process, "Direct file-path activation must create an owned Peek process.");
                started.Add(process);
                _ = process.SafeHandle;
                var window = WindowsFinder.WaitForWindowByApp(
                    process.Id.ToString(CultureInfo.InvariantCulture),
                    candidate => WindowTitleMatches(candidate.Title, path),
                    PeekWindowTimeoutMS);
                Assert.IsNotNull(window, $"CLI did not present its exact document: {path}");
                previews.Add(new CliPreview(process, window, path, image));
                Assert.AreEqual(previews.Count, previews.Select(preview => preview.Process.Id).Distinct().Count());
                Assert.AreEqual(previews.Count, previews.Select(preview => preview.Window.WindowHandle).Distinct().Count());
                foreach (var preview in previews)
                {
                    Assert.IsFalse(preview.Process.HasExited, "Every earlier CLI instance must remain alive.");
                    Assert.AreEqual(preview.Process.Id, preview.Window.ProcessId);
                    EnsurePeekWindowForeground(preview.Window);
                    EnsurePeekReady(preview.Window);
                    var native = WindowsFinder.ListByApp(preview.Process.Id.ToString(CultureInfo.InvariantCulture))
                        .Single(candidate => candidate.Hwnd == preview.Window.WindowHandle);
                    Assert.IsTrue(WindowTitleMatches(native.Title, preview.Path), "An earlier CLI window must not switch to a later file.");
                    if (preview.ImageFixture is not null)
                    {
                        AssertImageContent(preview.Window, preview.ImageFixture);
                    }
                    else
                    {
                        AssertUnsupportedCliContent(preview.Window, expectedFile, expectedType);
                    }
                }

                TestContext.WriteLine($"CLI concurrent step={previews.Count}: " +
                    string.Join("; ", previews.Select(preview => $"pid={preview.Process.Id}, hwnd={preview.Window.WindowHandle}, file={preview.Path}")));
            }

            foreach (var preview in previews)
            {
                var target = $"'{Path.GetFileName(preview.Path)}' (PID {preview.Process.Id}, HWND {preview.Window.WindowHandle})";
                Assert.IsFalse(preview.Process.HasExited, $"CLI-owned Peek {target} exited before being closed.");
                TestContext.WriteLine($"Closing CLI-owned Peek {target} with Alt+F4.");

                // Use the normal system close gesture on the foreground window, not a
                // background WM_CLOSE followed by a check that it merely became invisible.
                EnsurePeekWindowForeground(preview.Window);
                var foreground = WindowControl.GetForegroundWindowInfo();
                Assert.IsTrue(
                    foreground.Hwnd.ToInt64() == preview.Window.WindowHandle && foreground.ProcessId == preview.Process.Id,
                    $"Only the owned CLI window may receive the close gesture: {target}.");
                var closeTimer = Stopwatch.StartNew();
                KeyboardHelper.SendChord(Key.Alt, Key.F4);
                if (!preview.Process.WaitForExit(5_000))
                {
                    // The assertion has already failed. Observe natural shutdown before test
                    // cleanup can close or kill this process; never turn a late exit into a pass.
                    const int diagnosticGraceSeconds = 15;
                    var failure = $"CLI-owned Peek {target} did not exit within five seconds of Alt+F4.";
                    TestContext.WriteLine($"{failure} Observing for up to {diagnosticGraceSeconds} more seconds without sending input or terminating it.");
                    var testCancellation = TestContext.CancellationTokenSource.Token;
                    using var grace = CancellationTokenSource.CreateLinkedTokenSource(testCancellation);
                    grace.CancelAfter(TimeSpan.FromSeconds(diagnosticGraceSeconds));
                    try
                    {
                        await preview.Process.WaitForExitAsync(grace.Token);
                    }
                    catch (OperationCanceledException) when (grace.IsCancellationRequested)
                    {
                        // Report the native state at the end of observation below.
                    }

                    var nativeWindow = preview.Process.HasExited
                        ? default
                        : WindowControl.EnumerateProcessWindows(new[] { preview.Process.Id })
                            .FirstOrDefault(window => window.Hwnd.ToInt64() == preview.Window.WindowHandle);
                    var exited = preview.Process.HasExited;
                    var elapsed = closeTimer.ElapsedMilliseconds;
                    var windowState = nativeWindow.Hwnd == IntPtr.Zero ? "not enumerated" : (nativeWindow.IsVisible ? "visible" : "hidden");
                    var endReason = testCancellation.IsCancellationRequested ? "test cancellation" : "diagnostic grace expired";
                    var observation = exited
                        ? $"Natural exit observed {elapsed} ms after starting Alt+F4; exit code {preview.Process.ExitCode}."
                        : $"Process still alive at {elapsed} ms ({endReason}); original HWND: {windowState}.";

                    TestContext.WriteLine(observation);
                    Assert.Fail($"{failure} {observation}");
                }

                Assert.AreEqual(0, preview.Process.ExitCode, $"Normal CLI window closure must not crash Peek {target}.");
            }

            AssertNoFatalCliLogs(logs);
        }
        finally
        {
            // On failure, leave windows for the normal capture-before-cleanup path.
            foreach (var process in started)
            {
                process.Dispose();
            }
        }
    }

    private void AssertUnsupportedCliContent(Session window, FileInfo file, string expectedType)
    {
        Assert.IsTrue(window.FindAll<TextBlock>(By.Name(file.Name)).Count(text => text.Name == file.Name) >= 2, "Both title and unsupported metadata must name the owned file.");
        AssertVisible(window.Find<TextBlock>(By.Name("File Type: " + expectedType)));
        var suffix = $"({file.Length.ToString("N0", CultureInfo.CurrentCulture)} bytes)";
        var size = window.Find<TextBlock>(By.Name("Size:"));
        Assert.IsTrue(size.Name.EndsWith(suffix, StringComparison.Ordinal), "Unsupported metadata must show the exact owned byte count.");
        AssertVisible(size);
        AssertVisible(window.Find<TextBlock>(By.Name("Date Modified: " + file.LastWriteTime.ToString(CultureInfo.CurrentCulture))));
        var icon = window.Find<Element>(By.AccessibilityId("FileIcon"));
        Assert.AreEqual("Image", icon.ControlType);
        AssertVisible(icon);
        var capture = Path.Combine(TestContext.TestResultsDirectory ?? Path.GetTempPath(), "Peek-cli-unsupported.png");
        Assert.IsTrue(
            window.WaitFor(
                () =>
                {
                    window.ScreenshotVisibleWindow(capture);
                    using var bitmap = new Bitmap(capture);
                    var bounds = WindowHelper.GetVisibleBounds(new IntPtr(window.WindowHandle));
                    var region = new Rectangle(icon.X - bounds.Left + 2, icon.Y - bounds.Top + 2, icon.Width - 4, icon.Height - 4);
                    return PeekCliIconCue.HasVisibleInk(bitmap, region);
                },
                timeoutMS: 5_000),
            "The generic-file icon must contain actual visible ink, not a blank Image peer.");
        TestContext.AddResultFile(capture);
        TestContext.WriteLine($"Unsupported CLI: exact name/type/date, bytes={file.Length}, visible nonblank icon; hwnd={window.WindowHandle}.");
    }

    private static Dictionary<string, long> SnapshotCliLogs()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "Peek", "Logs");
        return Directory.Exists(root)
            ? Directory.GetFiles(root, "*.log", SearchOption.AllDirectories).ToDictionary(path => path, path => new FileInfo(path).Length)
            : new Dictionary<string, long>();
    }

    private static void AssertNoFatalCliLogs(Dictionary<string, long> before)
    {
        foreach (var path in SnapshotCliLogs().Keys)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(before.GetValueOrDefault(path), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            var added = reader.ReadToEnd();
            Assert.IsFalse(
                added.Contains("[Fatal]", StringComparison.OrdinalIgnoreCase) || added.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase),
                "CLI activation produced a fatal/unhandled Peek log entry.");
        }
    }
}
