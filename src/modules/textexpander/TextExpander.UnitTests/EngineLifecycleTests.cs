// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

/// <summary>
/// Starts the engine itself, with the command line PowerToys gives it, for a runner that closes, and checks that the engine
/// doesn't outlive the runner however early that happens. Each engine gets an instance and an exit event of its own, so an
/// engine already running on this machine is never touched. An engine is stopped while it's held up reading its settings,
/// or, when the tests run as administrator, at the error saying it can't run as one; neither has started watching the keyboard.
/// </summary>
[TestClass]
public sealed class EngineLifecycleTests
{
    // Well past the second or so an engine takes to start and exit, and short of the 15 s after which one ends itself.
    private const int TimeoutMs = 10_000;

    [TestMethod]
    public void AnEngineStartedForARunnerThatHasClosedExitsAtOnce()
    {
        // No process has this id: the runner closed before the engine it started got going.
        const int goneRunner = 0x7FFF_FFFC;
        using var engine = new TestEngine(goneRunner, holdSettings: false);

        Assert.IsTrue(engine.Process.WaitForExit(TimeoutMs), "An engine whose runner has closed must exit, not expand without it.");
        Assert.AreEqual(0, engine.Process.ExitCode, "The engine exits the ordinary way.");
    }

    [TestMethod]
    public void AnEngineWhoseRunnerClosesWhileItStartsExitsWithoutStarting()
    {
        // PowerToys closed while the engine was still starting, held up by a library on a drive slow to answer. Here the
        // settings come from a pipe this test holds, which answers only once the runner has closed.
        Process? runner = StartIdleProcess();
        try
        {
            using var engine = new TestEngine(runner.Id, holdSettings: true);
            Assert.IsTrue(engine.WaitUntilHeldUp(), "The engine didn't get as far as reading its settings.");

            // Nothing else holds on to the runner once it has closed, so its id is soon free for another process to take.
            runner.Kill(entireProcessTree: true);
            runner.WaitForExit();
            runner.Dispose();
            runner = null;

            // A moment to see the runner go, then the settings, which name an empty library.
            Thread.Sleep(1_000);
            engine.ReleaseSettings();

            Assert.IsTrue(engine.Process.WaitForExit(TimeoutMs), "An engine whose runner closed while it started must exit, not go on without it.");
            if (!Environment.IsPrivilegedProcess)
            {
                Assert.AreEqual(0, engine.Process.ExitCode, "The engine exits the ordinary way, before it starts expanding.");
            }
        }
        finally
        {
            runner?.Kill(entireProcessTree: true);
            runner?.Dispose();
        }
    }

    // A process that runs, doing nothing, for about a minute.
    private static Process StartIdleProcess()
        => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 60 127.0.0.1 > nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;

    /// <summary>An engine started as the runner starts it, with an instance, an exit event and files of its own.</summary>
    private sealed class TestEngine : IDisposable
    {
        private readonly string _folder;
        private readonly string _library;
        private readonly string _windowClass;
        private readonly NamedPipeServerStream? _settingsPipe;
        private readonly Task? _settingsRead;

        public TestEngine(int runnerId, bool holdSettings)
        {
            if (GPOWrapper.GetConfiguredTextExpanderEnabledValue() == GpoRuleConfigured.Disabled)
            {
                Assert.Inconclusive("A policy turns Text Expander off here, so its engine doesn't start.");
            }

            string engine = Path.Combine(AppContext.BaseDirectory, "PowerToys.TextExpander.exe");
            Assert.IsTrue(File.Exists(engine), $"The engine isn't next to the tests: {engine}.");

            string id = Guid.NewGuid().ToString("N");
            _folder = Directory.CreateTempSubdirectory("TextExpanderLifecycle-").FullName;
            _library = Path.Combine(_folder, "snippets.json");
            File.WriteAllText(_library, """{ "version": 1, "snippets": [] }""");

            string settings;
            if (holdSettings)
            {
                string pipe = "PowerToys.TextExpander.UnitTests." + id;
                _settingsPipe = new NamedPipeServerStream(pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                _settingsRead = _settingsPipe.WaitForConnectionAsync();
                settings = @"\\.\pipe\" + pipe;
            }
            else
            {
                settings = Path.Combine(_folder, "settings.json");
                File.WriteAllText(settings, SettingsJson());
            }

            // As the runner finds an engine's message window: the class plus the instance.
            string instance = "lifecycle-test-" + id;
            _windowClass = "PowerToys.TextExpander.MessageWindow." + instance;
            string arguments = string.Join(
                ' ',
                runnerId.ToString(CultureInfo.InvariantCulture),
                "--managed",
                "--instance:" + instance,
                HostLink.ExitEventSwitch + @"Local\PowerToys.TextExpander.UnitTests." + id,
                $"--settings:\"{settings}\"");
            Process = Process.Start(new ProcessStartInfo(engine, arguments) { UseShellExecute = false })!;
        }

        public Process Process { get; }

        /// <summary>
        /// Waits until the engine is held up: reading its settings, or, run as administrator, at the error saying it can't
        /// run as one, which follows its message window. An engine that has exited by itself by then has nothing to outlive.
        /// </summary>
        public bool WaitUntilHeldUp()
        {
            if (!Environment.IsPrivilegedProcess)
            {
                return _settingsRead?.Wait(TimeoutMs) ?? false;
            }

            var waited = Stopwatch.StartNew();
            while (Native.FindWindowW(_windowClass, null) == IntPtr.Zero && !Process.HasExited)
            {
                if (waited.ElapsedMilliseconds > TimeoutMs)
                {
                    return false;
                }

                Thread.Sleep(50);
            }

            return true;
        }

        /// <summary>Answers the engine's settings read, if it's waiting for one.</summary>
        public void ReleaseSettings()
        {
            if (_settingsPipe is not { IsConnected: true })
            {
                return;
            }

            try
            {
                _settingsPipe.Write(Encoding.UTF8.GetBytes(SettingsJson()));
                _settingsPipe.WaitForPipeDrain();
            }
            catch (IOException)
            {
                // The engine has already gone.
            }

            _settingsPipe.Dispose();
        }

        public void Dispose()
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit();
            }

            Process.Dispose();
            _settingsPipe?.Dispose();
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // Left in the temp folder, which Windows cleans up.
            }
        }

        private string SettingsJson() => $$"""{ "properties": { "snippets_path": "{{JsonEncodedText.Encode(_library)}}" } }""";
    }
}
