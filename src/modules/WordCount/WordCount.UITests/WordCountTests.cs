// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WordCount.Platform;

namespace WordCount.UITests
{
    [TestClass]
    [TestCategory("Interactive")]
    [DoNotParallelize]
    public sealed class WordCountTests
    {
        private const string ClipboardMarker = "PowerToys Word Count test clipboard";
        private const string ClipboardHtml = "<b>PowerToys Word Count test clipboard</b>";
        private const string Selection = "These selected words don't need OCR.";

        [TestMethod]
        public void Clipboard_RoundTrip_PreservesTextAndHtml()
        {
            RunOnStaThread(() => WithPreservedClipboard(platform =>
            {
                SetTestClipboard();
                using var snapshot = platform.CaptureClipboard();
                Clipboard.SetText("PowerToys Word Count temporary test copy");
                platform.RestoreClipboard(snapshot);
                AssertTestClipboard();
            }));
        }

        [TestMethod]
        public void Worker_CopiesSelectedText_ShowsCount_AndRestoresClipboard()
        {
            RunOnStaThread(() => WithPreservedClipboard(platform =>
            {
                var executable = GetWorkerExecutablePath();
                SetTestClipboard();
                using var form = new Form { Text = "Word Count test selection", Width = 480, Height = 160 };
                using var textBox = new TextBox { Multiline = true, Dock = DockStyle.Fill, Text = Selection };
                form.Controls.Add(textBox);
                Exception? failure = null;
                Process? worker = null;
                form.Shown += async (_, _) => await RunWorkerAsync();
                async Task RunWorkerAsync()
                {
                    try
                    {
                        FocusTestWindow(form);
                        textBox.Focus();
                        textBox.SelectAll();
                        await Task.Delay(200);
                        Assert.AreEqual(form.Handle, GetForegroundWindow(), "No keys are sent unless the test owns focus.");
                        AssertTestClipboard();
                        worker = Process.Start(new ProcessStartInfo
                        {
                            FileName = executable,
                            WorkingDirectory = Path.GetDirectoryName(executable)!,
                            UseShellExecute = false,
                        });
                        Assert.IsNotNull(worker);

                        AutomationElement? window = null;
                        for (var attempt = 0; attempt < 200; attempt++)
                        {
                            await Task.Delay(50);
                            if (worker.HasExited)
                            {
                                Assert.Fail($"Word Count exited before displaying a result (exit code {worker.ExitCode}).");
                            }

                            window = AutomationElement.RootElement.FindFirst(
                                TreeScope.Children,
                                new PropertyCondition(AutomationElement.ProcessIdProperty, worker.Id));
                            if (window is not null &&
                                window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "6 words")) is not null)
                            {
                                break;
                            }
                        }

                        Assert.IsNotNull(window, "Word Count did not show a result.");
                        Assert.IsNotNull(
                            window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "6 words")),
                            "The result did not contain the expected count.");
                        AssertTestClipboard();
                        ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
                        Assert.IsTrue(worker.WaitForExit(5_000), "Word Count should exit after its result is dismissed.");
                        Assert.AreEqual(0, worker.ExitCode);
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                    }
                    finally
                    {
                        if (worker is not null)
                        {
                            if (!worker.HasExited)
                            {
                                using var terminate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PowerToys_WordCount_Terminate");
                                terminate.Set();
                                if (!worker.WaitForExit(3_000))
                                {
                                    worker.Kill();
                                    worker.WaitForExit();
                                }
                            }

                            worker.Dispose();
                        }

                        form.Close();
                    }
                }

                Application.Run(form);
                if (failure is not null)
                {
                    ExceptionDispatchInfo.Capture(failure).Throw();
                }
            }));
        }

        private static void SetTestClipboard()
        {
            var data = new DataObject();
            data.SetText(ClipboardMarker, TextDataFormat.UnicodeText);
            data.SetText(ClipboardHtml, TextDataFormat.Html);
            Clipboard.SetDataObject(data, true);
        }

        private static string GetWorkerExecutablePath()
        {
            const string relativePath = @"WinUI3Apps\PowerToys.WordCount.exe";
            var explicitRoot = Environment.GetEnvironmentVariable("POWERTOYS_INSTALL_DIR");
            if (!string.IsNullOrEmpty(explicitRoot))
            {
                var explicitPath = Path.Combine(explicitRoot, relativePath);
                Assert.IsTrue(File.Exists(explicitPath), "The configured PowerToys build must include Word Count.");
                return explicitPath;
            }

            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
            {
                var candidate = Path.Combine(Environment.GetFolderPath(folder), "PowerToys", relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new FileNotFoundException("Build WordCount.csproj or install the build under test before running the interactive test.");
        }

        private static void AssertTestClipboard()
        {
            Assert.AreEqual(ClipboardMarker, Clipboard.GetText());
            Assert.AreEqual(ClipboardHtml, Clipboard.GetText(TextDataFormat.Html));
        }

        private static void WithPreservedClipboard(Action<WindowsSelectionPlatform> action)
        {
            var platform = new WindowsSelectionPlatform();
            var originalVersion = platform.ClipboardVersion;
            using var original = platform.CaptureClipboard();
            Assert.AreEqual(originalVersion, platform.ClipboardVersion, "Clipboard changed during test setup.");
            try
            {
                action(platform);
            }
            finally
            {
                var text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
                if (text is ClipboardMarker or Selection or "PowerToys Word Count temporary test copy")
                {
                    platform.RestoreClipboard(original);
                }
            }
        }

        private static void RunOnStaThread(Action action)
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure is not null)
            {
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        private static void FocusTestWindow(Form form)
        {
            var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var currentThread = GetCurrentThreadId();
            var attached = foregroundThread != currentThread && AttachThreadInput(currentThread, foregroundThread, true);
            try
            {
                _ = SetForegroundWindow(form.Handle);
            }
            finally
            {
                if (attached)
                {
                    _ = AttachThreadInput(currentThread, foregroundThread, false);
                }
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachThreadInput(uint thread, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);
    }
}
