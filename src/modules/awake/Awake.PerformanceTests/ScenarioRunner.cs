// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The scenarios. Each one launches the target as a black box and observes it through the
    /// operating system; none of them needs anything from the build under test.
    /// </summary>
    internal sealed class ScenarioRunner
    {
        private const uint KeepAwakeWithDisplay = Native.ExecutionStateSystemRequired | Native.ExecutionStateDisplayRequired;
        private const int StartupTimeoutMs = 30_000;
        private const int ExitTimeoutMs = 10_000;
        private const double QuietMs = 500;
        private const double SettleTimeoutMs = 20_000;

        // How long the pointer rests on the tray icon before the icon is clicked. A hand takes
        // about that long between getting there and pressing the button, and the tooltip of the
        // icon, which Windows 11 shows three quarters of a second after the pointer came, is
        // not up yet when the click is over.
        private const int HoverMs = 300;

        // How long the button stays down in a click. A press and a release in the same instant
        // is something no hand does, and the notification area of Windows 11 takes some 35 ms
        // longer over it than over a click that lasts.
        private const int ClickHoldMs = 70;

        // How long the button stays down at most in the first click of a scenario, which is not
        // measured. It shows whether the notification area passes a click on at the press: then
        // the menu comes while the button is down, however slow the machine is at the moment.
        private const int FirstClickHoldMs = 1000;
        private const int MenuTimeoutMs = 3000;
        private const string PointerMovedMessage = "the pointer is not on the tray icon; it has to be left alone while this scenario runs";
        private const string NoMenuMessage = "no menu appeared within 3 s of the click. Windows 11 keeps the icon of a program it has not seen at this path among the hidden icons, where a click on the taskbar does not reach it: turn the icon on under Settings > Personalization > Taskbar > Other system tray icons and run the scenario again";

        // Command IDs of the tray menu (Awake.Core.Models.TrayCommands). They are the only knowledge of
        // Awake internals in the harness and are used by one scenario, which says so in its description.
        private const uint TrayCommandPassive = Native.WmUser + 0x3;
        private const uint TrayCommandIndefinite = Native.WmUser + 0x4;

        private readonly RunOptions _options;
        private readonly AwakeSettingsFile _settings;
        private readonly PreciseSleeper _sleeper;
        private readonly Action<string> _log;
        private readonly Func<bool> _abortRequested;
        private readonly string _runnerArguments;

        // Whether a click has shown that the notification area passes a click on when the button
        // goes down, as Windows 10 does, and not when it is let go.
        private bool _clickPassedOnAtPress;

        // The result of the scenario that is running.
        private ScenarioResult? _current;

        internal ScenarioRunner(RunOptions options, AwakeSettingsFile settings, PreciseSleeper sleeper, Action<string> log, Func<bool> abortRequested)
        {
            _options = options;
            _settings = settings;
            _sleeper = sleeper;
            _log = log;
            _abortRequested = abortRequested;

            // The harness stands in for the PowerToys runner, so it passes its own process ID.
            _runnerArguments = "--use-pt-config --pid " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        }

        internal static IReadOnlyList<KeyValuePair<string, string>> Catalog { get; } = new[]
        {
            new KeyValuePair<string, string>("startup-runner-passive", "Start from the PowerToys runner, mode Off"),
            new KeyValuePair<string, string>("startup-runner-indefinite", "Start from the PowerToys runner, keep awake indefinitely"),
            new KeyValuePair<string, string>("startup-cli", "Start from the command line, bound to a process"),
            new KeyValuePair<string, string>("steady-passive", "Steady state, mode Off"),
            new KeyValuePair<string, string>("steady-indefinite", "Steady state, keep awake indefinitely"),
            new KeyValuePair<string, string>("steady-timed", "Steady state, keep awake for an interval"),
            new KeyValuePair<string, string>("steady-expirable", "Steady state, keep awake until a date and time"),
            new KeyValuePair<string, string>("steady-control", "Control: the shell without Awake"),
            new KeyValuePair<string, string>("latency-settings", "Settings change to effect"),
            new KeyValuePair<string, string>("latency-settings-new", "Settings change to effect, with content the file never held"),
            new KeyValuePair<string, string>("latency-tray-command", "Tray menu command to effect"),
            new KeyValuePair<string, string>("latency-tray-menu", "Tray icon click to menu"),
            new KeyValuePair<string, string>("latency-tray-menu-first", "First tray icon click after start to menu"),
            new KeyValuePair<string, string>("latency-exit-pid", "Exit when the bound process ends"),
            new KeyValuePair<string, string>("cli-help", "Print the command-line help"),
            new KeyValuePair<string, string>("cli-invalid", "Reject an invalid command line"),
        };

        internal void RunAll(BenchmarkRun run)
        {
            foreach (KeyValuePair<string, string> entry in Catalog)
            {
                if (_options.Only.Count > 0 && !_options.Only.Contains(entry.Key))
                {
                    continue;
                }

                ThrowIfAborted();
                _log("== " + entry.Key + ": " + entry.Value);
                ScenarioResult result;
                _current = null;
                try
                {
                    result = entry.Key switch
                    {
                        "startup-runner-passive" => StartupRunnerPassive(entry.Key, entry.Value),
                        "startup-runner-indefinite" => StartupRunnerIndefinite(entry.Key, entry.Value),
                        "startup-cli" => StartupCommandLine(entry.Key, entry.Value),
                        "steady-passive" => Steady(entry.Key, entry.Value, AwakeSettingsFile.ModePassive),
                        "steady-indefinite" => Steady(entry.Key, entry.Value, AwakeSettingsFile.ModeIndefinite),
                        "steady-timed" => Steady(entry.Key, entry.Value, AwakeSettingsFile.ModeTimed),
                        "steady-expirable" => Steady(entry.Key, entry.Value, AwakeSettingsFile.ModeExpirable),
                        "steady-control" => SteadyControl(entry.Key, entry.Value),
                        "latency-settings" => LatencySettings(entry.Key, entry.Value, newContent: false),
                        "latency-settings-new" => LatencySettings(entry.Key, entry.Value, newContent: true),
                        "latency-tray-command" => LatencyTrayCommand(entry.Key, entry.Value),
                        "latency-tray-menu" => LatencyTrayMenu(entry.Key, entry.Value),
                        "latency-tray-menu-first" => LatencyTrayMenuFirst(entry.Key, entry.Value),
                        "latency-exit-pid" => LatencyExitBoundProcess(entry.Key, entry.Value),
                        "cli-help" => CommandLineOutput(entry.Key, entry.Value, "--help", "Runs the program with --help, output redirected to a pipe, and waits for it to exit."),
                        "cli-invalid" => CommandLineOutput(entry.Key, entry.Value, "--time-limit abc", "Runs the program with an unparsable --time-limit value and waits for it to exit."),
                        _ => throw new InvalidOperationException("Unknown scenario " + entry.Key),
                    };
                }
                catch (Exception ex) when (ex is not RunAbortedException)
                {
                    // What a scenario did not foresee ends the scenario and not the run. The processes
                    // it started are stopped and the pointer is put back on the way here; what it had
                    // measured until then is kept.
                    result = _current ?? new ScenarioResult(entry.Key, entry.Value, string.Empty);
                    result.Failures.Add("the scenario stopped: " + ex.GetType().Name + ": " + ex.Message);
                }

                foreach (string failure in result.Failures)
                {
                    _log("   FAILED: " + failure);
                }

                foreach (MetricSeries series in result.Metrics)
                {
                    Summary? summary = Summary.Of(series.Samples);
                    if (summary is not null)
                    {
                        MetricDefinition definition = Metrics.Get(series.Id);
                        string format = "F" + definition.Decimals.ToString(CultureInfo.InvariantCulture);
                        _log("   " + definition.Title.PadRight(52) + summary.Median.ToString(format, CultureInfo.InvariantCulture).PadLeft(10) + " " + definition.Unit + "  (n=" + summary.Count.ToString(CultureInfo.InvariantCulture) + ", min " + summary.Minimum.ToString(format, CultureInfo.InvariantCulture) + ", max " + summary.Maximum.ToString(format, CultureInfo.InvariantCulture) + ")");
                    }
                }

                run.Scenarios.Add(result);
            }
        }

        private ScenarioResult StartupRunnerPassive(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "The launch PowerToys performs at sign-in when Awake is enabled and set to Off, its default: PowerToys.Awake.exe --use-pt-config --pid <runner>. Measured from the call to CreateProcess.");
            Startup(result, _runnerArguments, 0, () => _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: false));
            return result;
        }

        private ScenarioResult StartupRunnerIndefinite(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "The same launch with the saved mode 'Keep awake indefinitely' and 'Keep screen on'. Adds the time until the kernel reports the system and display as required, which is when the machine is actually protected from sleeping.");
            Startup(result, _runnerArguments, KeepAwakeWithDisplay, () => _settings.Write(AwakeSettingsFile.ModeIndefinite, keepDisplayOn: true));
            return result;
        }

        private ScenarioResult StartupCommandLine(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "Standalone use from a script: PowerToys.Awake.exe --pid <process> --display-on keeps the machine awake for as long as that process lives. No PowerToys settings are involved.");
            string arguments = "--pid " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + " --display-on";
            Startup(result, arguments, KeepAwakeWithDisplay, () => { });
            return result;
        }

        /// <summary>
        /// Launches the target repeatedly and measures how it starts and how it stops.
        /// </summary>
        private void Startup(ScenarioResult result, string arguments, uint expectedState, Action prepare)
        {
            for (int iteration = -_options.WarmupIterations; iteration < _options.Iterations; iteration++)
            {
                ThrowIfAborted();
                prepare();
                if (!WaitForNoKeepAwake(result))
                {
                    return;
                }

                if (_options.Cold)
                {
                    StandbyList.Purge();
                }

                _sleeper.Sleep(250);
                using TargetProcess target = TargetProcess.Launch(_options.TargetExecutable, arguments);
                StartupTimes times = StartupProbe.WaitUntilReady(target, _options.WindowClass, _options.TrayIconId, expectedState, StartupTimeoutMs);
                if (!times.Succeeded)
                {
                    result.Failures.Add("launch " + iteration.ToString(CultureInfo.InvariantCulture) + ": " + times.Failure);
                    continue;
                }

                SettleResult settle = StartupProbe.WaitUntilQuiet(target, _sleeper, QuietMs, SettleTimeoutMs);
                SystemProcessInfo? system = SystemProcessInfo.Capture(target.ProcessId);

                long exitStart = Clock.Now;
                TargetProcess.SignalExitEvent();
                bool exited = target.WaitForExit(ExitTimeoutMs);
                double exitMs = Clock.MillisecondsSince(exitStart);
                if (!exited)
                {
                    result.Failures.Add("launch " + iteration.ToString(CultureInfo.InvariantCulture) + ": still running " + ExitTimeoutMs.ToString(CultureInfo.InvariantCulture) + " ms after the exit signal");
                    continue;
                }

                if (iteration < 0)
                {
                    continue;
                }

                result.Add(Metrics.WindowMs, times.WindowMs);
                result.Add(Metrics.TrayMs, times.TrayMs);
                if (expectedState != 0)
                {
                    result.Add(Metrics.AwakeMs, times.AwakeMs);
                }

                result.Add(Metrics.ReadyMs, Math.Max(times.TrayMs, times.AwakeMs));
                if (!double.IsNaN(times.ExitEventMs))
                {
                    result.Add(Metrics.ExitEventMs, times.ExitEventMs);
                }

                if (settle.Settled)
                {
                    result.Add(Metrics.SettledMs, settle.SettledMs);
                }

                result.Add(Metrics.StartupCpuMs, CpuClock.CyclesToMilliseconds(settle.Counters.Cycles));
                result.Add(Metrics.StartupPageFaults, settle.Counters.PageFaults);
                if (system is not null)
                {
                    result.Add(Metrics.StartupHardFaults, system.HardFaults);
                }

                result.Add(Metrics.StartupReadKb, settle.Counters.ReadBytes / 1024.0);
                result.Add(Metrics.StartupIoOperations, settle.Counters.ReadOperations + settle.Counters.WriteOperations + settle.Counters.OtherOperations);
                result.Add(Metrics.PeakWorkingSetMb, settle.Counters.PeakWorkingSet / 1048576.0);
                result.Add(Metrics.ExitMs, exitMs);

                result.SetFact("exit code after exit signal", target.ExitCode.ToString(CultureInfo.InvariantCulture));
                bool iconLeftBehind = Native.IsWindow(times.Window) || TargetProcess.IsTrayIconRegistered(times.Window, _options.TrayIconId);
                if (iconLeftBehind)
                {
                    result.SetFact("tray icon removed on exit", "no");
                }
                else if (result.Facts.Find(fact => fact.Key == "tray icon removed on exit").Key is null)
                {
                    result.SetFact("tray icon removed on exit", "yes");
                }
            }
        }

        /// <summary>
        /// Measures what a running instance costs while nothing happens: memory, threads, handles, and
        /// the CPU time and wake-ups it causes in itself and in the shell.
        /// </summary>
        private ScenarioResult Steady(string id, string title, int mode)
        {
            string description = mode switch
            {
                AwakeSettingsFile.ModePassive => "Awake running under the runner with mode Off: the state of most installations most of the time.",
                AwakeSettingsFile.ModeIndefinite => "Awake keeping the system and display awake with no end time.",
                AwakeSettingsFile.ModeTimed => "Awake keeping the system awake for one hour. The tray tooltip shows the time remaining.",
                _ => "Awake keeping the system awake until a date and time two hours ahead.",
            };

            ScenarioResult result = Begin(id, title, description + " Footprint is sampled " + _options.SteadyDelaySeconds.ToString(CultureInfo.InvariantCulture) + " s after launch, when the threads a runtime only needs for starting have retired; idle cost is then observed for " + _options.IdleSeconds.ToString(CultureInfo.InvariantCulture) + " s.");
            uint expectedState = mode == AwakeSettingsFile.ModePassive ? 0 : KeepAwakeWithDisplay;

            for (int run = 0; run < _options.IdleRuns; run++)
            {
                ThrowIfAborted();
                switch (mode)
                {
                    case AwakeSettingsFile.ModeTimed:
                        _settings.Write(mode, keepDisplayOn: true, intervalHours: 1, intervalMinutes: 0);
                        break;
                    case AwakeSettingsFile.ModeExpirable:
                        _settings.Write(mode, keepDisplayOn: true, expiration: DateTimeOffset.Now.AddHours(2));
                        break;
                    default:
                        _settings.Write(mode, keepDisplayOn: mode != AwakeSettingsFile.ModePassive);
                        break;
                }

                if (!WaitForNoKeepAwake(result))
                {
                    return result;
                }

                using TargetProcess target = TargetProcess.Launch(_options.TargetExecutable, _runnerArguments);
                StartupTimes times = StartupProbe.WaitUntilReady(target, _options.WindowClass, _options.TrayIconId, expectedState, StartupTimeoutMs);
                if (!times.Succeeded)
                {
                    result.Failures.Add("run " + run.ToString(CultureInfo.InvariantCulture) + ": " + times.Failure);
                    continue;
                }

                // Let the process reach its long-term state before looking at it.
                SleepInterruptibly((int)Math.Max(0, (_options.SteadyDelaySeconds * 1000) - Clock.MillisecondsSince(target.LaunchTimestamp)));

                CounterSample footprint = CounterSample.Capture(target.Handle);
                SystemProcessInfo? system = SystemProcessInfo.Capture(target.ProcessId);
                MappedFiles mapped = MappedFiles.Capture(target.Handle, Path.GetDirectoryName(_options.TargetExecutable)!);
                result.Add(Metrics.PrivateBytesMb, footprint.PrivateBytes / 1048576.0);
                result.Add(Metrics.WorkingSetMb, footprint.WorkingSet / 1048576.0);
                if (system is not null)
                {
                    result.Add(Metrics.PrivateWorkingSetMb, system.PrivateWorkingSet / 1048576.0);
                    result.Add(Metrics.Threads, system.ThreadCount);
                }

                result.Add(Metrics.Handles, footprint.Handles);
                result.Add(Metrics.UserObjects, footprint.UserObjects);
                result.Add(Metrics.GdiObjects, footprint.GdiObjects);
                result.Add(Metrics.MappedFiles, mapped.TotalCount);
                result.Add(Metrics.ApplicationFiles, mapped.ApplicationCount);
                result.Add(Metrics.ApplicationFilesMb, mapped.ApplicationBytes / 1048576.0);
                result.SetFact("application files mapped", string.Join(", ", mapped.ApplicationFiles));

                ObserveIdle(result, target);

                TargetProcess.SignalExitEvent();
                if (!target.WaitForExit(ExitTimeoutMs))
                {
                    result.Failures.Add("run " + run.ToString(CultureInfo.InvariantCulture) + ": did not exit after the exit signal");
                }
            }

            return result;
        }

        private ScenarioResult SteadyControl(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "Explorer's CPU time over the same windows with no Awake process at all. Subtract it from the 'Explorer CPU time' of the steady-state scenarios to see what Awake makes the shell do.");
            for (int run = 0; run < _options.IdleRuns; run++)
            {
                ThrowIfAborted();
                ObserveIdle(result, null);
            }

            return result;
        }

        private unsafe void ObserveIdle(ScenarioResult result, TargetProcess? target)
        {
            nint shell = OpenShellProcess();
            try
            {
                ContextSwitchCounter? switches = target is null ? null : new ContextSwitchCounter(target.ProcessId);
                switches?.Sample();
                CounterSample before = target is null ? default : CounterSample.Capture(target.Handle);
                ulong shellBefore = 0;
                if (shell != 0)
                {
                    _ = Native.QueryProcessCycleTime(shell, &shellBefore);
                }

                long start = Clock.Now;
                for (int second = 0; second < _options.IdleSeconds; second++)
                {
                    ThrowIfAborted();

                    // Plain sleeps on purpose: nothing here may raise the timer resolution or keep a core busy.
                    Thread.Sleep(1000);
                    switches?.Sample();
                }

                double minutes = Clock.MillisecondsSince(start) / 60_000.0;
                if (target is not null && switches is not null)
                {
                    CounterSample after = CounterSample.Capture(target.Handle);
                    result.Add(Metrics.IdleCpuMsPerMinute, CpuClock.CyclesToMilliseconds(after.Cycles - before.Cycles) / minutes);
                    result.Add(Metrics.IdleSwitchesPerMinute, switches.Total / minutes);
                    result.Add(Metrics.IdlePageFaultsPerMinute, (after.PageFaults - before.PageFaults) / minutes);
                }

                if (shell != 0)
                {
                    ulong shellAfter;
                    if (Native.QueryProcessCycleTime(shell, &shellAfter))
                    {
                        result.Add(Metrics.ShellCpuMsPerMinute, CpuClock.CyclesToMilliseconds(shellAfter - shellBefore) / minutes);
                    }
                }
            }
            finally
            {
                if (shell != 0)
                {
                    _ = Native.CloseHandle(shell);
                }
            }
        }

        /// <summary>
        /// Changes the saved mode the way the Settings app does (through the settings file) and measures
        /// how long the kernel takes to reflect it.
        /// </summary>
        private ScenarioResult LatencySettings(string id, string title, bool newContent)
        {
            string description = "Awake runs under the runner. The settings file is rewritten the way the runner does it when a value changes in the Settings app, switching between Off and 'Keep awake indefinitely'. Measured from just before the file is opened for writing until the kernel reports the new execution state. ";
            description += newContent
                ? "Every write also changes the date in the file, as picking a new interval or a new date does, so the file holds bytes it never held before. An antivirus program takes longer over those, and a program that opens the file right after the write waits for it: the difference to the scenario before is that wait."
                : "The file goes back and forth between two contents, as it does when somebody switches Awake on and off.";
            ScenarioResult result = Begin(id, title, description);
            _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: true);
            using TargetProcess? target = LaunchAndSettle(result, _runnerArguments, 0);
            if (target is null)
            {
                return result;
            }

            for (int iteration = -2; iteration < _options.LatencyIterations; iteration++)
            {
                ThrowIfAborted();
                long start = Clock.Now;
                _settings.Write(AwakeSettingsFile.ModeIndefinite, keepDisplayOn: true, expiration: newContent ? DateTimeOffset.Now : null);
                double activate = WaitForDisplayRequired(true, start);

                SleepInterruptibly(400);
                start = Clock.Now;
                _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: true, expiration: newContent ? DateTimeOffset.Now : null);
                double deactivate = WaitForDisplayRequired(false, start);
                SleepInterruptibly(400);

                if (activate < 0 || deactivate < 0)
                {
                    result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": the execution state did not change within 5 s");
                    continue;
                }

                if (iteration >= 0)
                {
                    result.Add(Metrics.ActivateMs, activate);
                    result.Add(Metrics.DeactivateMs, deactivate);
                }
            }

            StopTarget(result, target);
            return result;
        }

        /// <summary>
        /// Sends the tray menu's commands straight to the tray window and measures the effect.
        /// </summary>
        private ScenarioResult LatencyTrayCommand(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "Awake runs under the runner. The commands behind the tray menu items 'Keep awake indefinitely' and 'Off' are posted to the tray window, as if the user had picked them, and the time until the kernel reports the new execution state is measured. This scenario relies on the menu command IDs of Awake.");
            _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: true);
            using TargetProcess? target = LaunchAndSettle(result, _runnerArguments, 0);
            if (target is null)
            {
                return result;
            }

            nint window = target.FindWindow(_options.WindowClass);
            for (int iteration = -2; iteration < _options.LatencyIterations; iteration++)
            {
                ThrowIfAborted();
                long start = Clock.Now;
                _ = Native.PostMessageW(window, Native.WmCommand, TrayCommandIndefinite, 0);
                double activate = WaitForDisplayRequired(true, start);

                SleepInterruptibly(400);
                start = Clock.Now;
                _ = Native.PostMessageW(window, Native.WmCommand, TrayCommandPassive, 0);
                double deactivate = WaitForDisplayRequired(false, start);
                SleepInterruptibly(400);

                if (activate < 0 || deactivate < 0)
                {
                    result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": the execution state did not change within 5 s");
                    continue;
                }

                if (iteration >= 0)
                {
                    result.Add(Metrics.ActivateMs, activate);
                    result.Add(Metrics.DeactivateMs, deactivate);
                }
            }

            result.SetFact("mode saved to settings after 'Off'", _settings.ReadMode().ToString(CultureInfo.InvariantCulture));
            StopTarget(result, target);
            return result;
        }

        /// <summary>
        /// Clicks the tray icon and measures how long the context menu takes to appear.
        /// </summary>
        private ScenarioResult LatencyTrayMenu(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "Awake runs under the runner. The pointer is brought to the tray icon and rests there for 0.3 s; then the icon is clicked with the right mouse button, with real input: the button is pressed, held for about 70 ms and let go. Measured from the release of the button, which is when the notification area of Windows 11 tells a program about the click, until Windows reports a popup menu of Awake as displayed; that takes in what the shell does with the click. Where Windows passes the press on, so that a menu can be there before the button is let go, the time counts from the press. The menu is then dismissed and the icon clicked again, the pointer staying where it is.");
            _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: false);
            using TargetProcess? target = LaunchAndSettle(result, _runnerArguments, 0);
            if (target is null)
            {
                return result;
            }

            const int Unmeasured = 2;
            List<MenuTimes> clicks = new List<MenuTimes>();
            nint window = target.FindWindow(_options.WindowClass);
            Native.POINT pointerBefore = Pointer.Position;
            try
            {
                if (PointAtTrayIcon(result, window, out Native.RECT icon, out string place))
                {
                    for (int iteration = -Unmeasured; iteration < _options.LatencyIterations; iteration++)
                    {
                        ThrowIfAborted();
                        if (!Pointer.IsIn(icon))
                        {
                            result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": " + PointerMovedMessage);
                            break;
                        }

                        if (!ClickTrayIcon(target, iteration == -Unmeasured ? FirstClickHoldMs : ClickHoldMs, out MenuTimes times))
                        {
                            result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": " + NoMenuMessage);
                            break;
                        }

                        // A menu came, so what was clicked was the icon.
                        result.SetFact("tray icon clicked", place);
                        if (!DismissMenu(target, window))
                        {
                            result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": the menu could not be dismissed");
                            break;
                        }

                        clicks.Add(times);
                        SleepInterruptibly(300);
                        Pointer.Nudge(_sleeper);
                        SleepInterruptibly(HoverMs);
                    }
                }
            }
            finally
            {
                // Also when the scenario is stopped by something it did not foresee: the clicks
                // that were measured until then count.
                Pointer.MoveTo(pointerBefore);
                AddMenuTimes(result, clicks, Unmeasured);
            }

            StopTarget(result, target);
            return result;
        }

        /// <summary>
        /// Measures the first click on the tray icon in the life of a process, which pays for
        /// everything the menu needs that nothing before it needed.
        /// </summary>
        private ScenarioResult LatencyTrayMenuFirst(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "A new Awake under the runner for every sample. Once it has gone idle, the pointer is brought to the tray icon, rests there for 0.3 s, and the icon is clicked for the first time in the life of the process; measured as in the scenario before. Whatever a build puts off until the menu is needed, it pays for here, unless it does it while the pointer is on its way.");
            int iterations = Math.Max(3, _options.LatencyIterations / 2);
            List<MenuTimes> clicks = new List<MenuTimes>();
            int unmeasured = 0;
            Native.POINT pointerBefore = Pointer.Position;
            try
            {
                for (int iteration = -1; iteration < iterations; iteration++)
                {
                    ThrowIfAborted();
                    _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: false);

                    // While the process starts the pointer is where it was before the scenario,
                    // not where the icon is about to be: it comes to the icon afterwards.
                    Pointer.MoveTo(pointerBefore);
                    using TargetProcess? target = LaunchAndSettle(result, _runnerArguments, 0);
                    if (target is null)
                    {
                        break;
                    }

                    // The process that is not measured is clicked twice, the first time with the
                    // button held for long: that shows whether Windows passes a click on at the
                    // press or at the release.
                    nint window = target.FindWindow(_options.WindowClass);
                    bool clicked = PointAtTrayIcon(result, window, out Native.RECT icon, out string place);
                    if (clicked && !Pointer.IsIn(icon))
                    {
                        result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": " + PointerMovedMessage);
                        clicked = false;
                    }

                    if (clicked)
                    {
                        if (!ClickTrayIcon(target, iteration < 0 ? FirstClickHoldMs : ClickHoldMs, out MenuTimes first))
                        {
                            result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": " + NoMenuMessage);
                            clicked = false;
                        }
                        else if (!DismissMenu(target, window))
                        {
                            result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": the menu could not be dismissed");
                        }
                        else if (iteration >= 0)
                        {
                            clicks.Add(first);
                        }
                        else
                        {
                            clicks.Add(first);
                            unmeasured++;
                            SleepInterruptibly(300);
                            Pointer.Nudge(_sleeper);
                            SleepInterruptibly(HoverMs);
                            if (Pointer.IsIn(icon) && ClickTrayIcon(target, ClickHoldMs, out MenuTimes second) && DismissMenu(target, window))
                            {
                                clicks.Add(second);
                                unmeasured++;
                            }
                        }

                        if (clicked)
                        {
                            // A menu came, so what was clicked was the icon.
                            result.SetFact("tray icon clicked", place);
                        }
                    }

                    StopTarget(result, target);
                    if (!clicked)
                    {
                        break;
                    }
                }
            }
            finally
            {
                Pointer.MoveTo(pointerBefore);
                AddMenuTimes(result, clicks, unmeasured);
            }

            return result;
        }

        /// <summary>
        /// Measures how quickly Awake goes away when the process it is bound to ends.
        /// </summary>
        private ScenarioResult LatencyExitBoundProcess(string id, string title)
        {
            ScenarioResult result = Begin(id, title, "Awake is started with --pid for a helper process, which is then terminated. Measured from the termination until the Awake process has exited. This is what happens when PowerToys itself is closed or crashes.");
            string helper = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            int iterations = Math.Max(3, _options.LatencyIterations / 2);
            for (int iteration = -1; iteration < iterations; iteration++)
            {
                ThrowIfAborted();
                _settings.Write(AwakeSettingsFile.ModePassive, keepDisplayOn: false);

                // Created suspended and never resumed: it exists only to be waited on.
                using TargetProcess bound = TargetProcess.Launch(helper, string.Empty, 0, Native.CreateSuspended | Native.CreateNoWindow);
                string arguments = "--use-pt-config --pid " + bound.ProcessId.ToString(CultureInfo.InvariantCulture);
                using TargetProcess? target = LaunchAndSettle(result, arguments, 0);
                if (target is null)
                {
                    return result;
                }

                long start = Clock.Now;
                bound.Kill();
                bool exited = target.WaitForExit(ExitTimeoutMs);
                double exitMs = Clock.MillisecondsSince(start);
                if (!exited)
                {
                    result.Failures.Add("iteration " + iteration.ToString(CultureInfo.InvariantCulture) + ": still running " + ExitTimeoutMs.ToString(CultureInfo.InvariantCulture) + " ms after the bound process ended");
                    continue;
                }

                if (iteration >= 0)
                {
                    result.Add(Metrics.ExitBoundMs, exitMs);
                    result.SetFact("exit code", target.ExitCode.ToString(CultureInfo.InvariantCulture));
                }
            }

            return result;
        }

        /// <summary>
        /// Runs the target to completion with its output captured.
        /// </summary>
        private ScenarioResult CommandLineOutput(string id, string title, string arguments, string description)
        {
            ScenarioResult result = Begin(id, title, description + " Measured from the call to CreateProcess until the process has exited.");
            for (int iteration = -_options.WarmupIterations; iteration < _options.Iterations; iteration++)
            {
                ThrowIfAborted();
                using AnonymousPipeServerStream pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
                using TargetProcess target = TargetProcess.Launch(_options.TargetExecutable, arguments, pipe.ClientSafePipeHandle.DangerousGetHandle());
                pipe.DisposeLocalCopyOfClientHandle();

                using StreamReader reader = new StreamReader(pipe, Encoding.UTF8);
                Task<string> output = reader.ReadToEndAsync();
                bool exited = target.WaitForExit(StartupTimeoutMs);
                double totalMs = Clock.MillisecondsSince(target.LaunchTimestamp);
                if (!exited)
                {
                    result.Failures.Add("launch " + iteration.ToString(CultureInfo.InvariantCulture) + ": did not exit within " + StartupTimeoutMs.ToString(CultureInfo.InvariantCulture) + " ms");
                    target.Kill();
                    continue;
                }

                string text = output.Wait(5000) ? output.Result : string.Empty;
                if (iteration < 0)
                {
                    continue;
                }

                CounterSample counters = CounterSample.Capture(target.Handle);
                result.Add(Metrics.TotalMs, totalMs);
                result.Add(Metrics.CpuMs, CpuClock.CyclesToMilliseconds(counters.Cycles));
                result.Add(Metrics.PeakWorkingSetMb, counters.PeakWorkingSet / 1048576.0);
                result.SetFact("exit code", target.ExitCode.ToString(CultureInfo.InvariantCulture));
                result.SetFact("output sha256", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")))));
                result.SetFact("output", text.ReplaceLineEndings("\n").TrimEnd());
            }

            return result;
        }

        private TargetProcess? LaunchAndSettle(ScenarioResult result, string arguments, uint expectedState)
        {
            if (!WaitForNoKeepAwake(result))
            {
                return null;
            }

            TargetProcess target = TargetProcess.Launch(_options.TargetExecutable, arguments);
            try
            {
                StartupTimes times = StartupProbe.WaitUntilReady(target, _options.WindowClass, _options.TrayIconId, expectedState, StartupTimeoutMs);
                if (!times.Succeeded)
                {
                    result.Failures.Add("startup: " + times.Failure);
                    target.Dispose();
                    return null;
                }

                if (!StartupProbe.WaitUntilQuiet(target, _sleeper, QuietMs, SettleTimeoutMs).Settled && !target.HasExited)
                {
                    result.AddObservation("note", "the process was still busy " + (SettleTimeoutMs / 1000).ToString("0", CultureInfo.InvariantCulture) + " s after its start; the scenario went on regardless");
                }

                SleepInterruptibly(1000);
                return target;
            }
            catch
            {
                // A run that is called off here does not leave the process behind.
                target.Dispose();
                throw;
            }
        }

        private static void StopTarget(ScenarioResult result, TargetProcess target)
        {
            TargetProcess.SignalExitEvent();
            if (!target.WaitForExit(ExitTimeoutMs))
            {
                result.Failures.Add("did not exit after the exit signal");
            }
        }

        /// <summary>
        /// Brings the pointer to the tray icon and lets it rest there, as it does before a hand clicks.
        /// </summary>
        /// <param name="result">Where it is said when the shell does not know the icon.</param>
        /// <param name="window">The window the icon belongs to.</param>
        /// <param name="icon">Where the shell says the icon is. For an icon among the hidden ones
        /// that are not shown this is the button that shows them, and no menu comes of a click.</param>
        /// <param name="place">Where that is, in words.</param>
        private unsafe bool PointAtTrayIcon(ScenarioResult result, nint window, out Native.RECT icon, out string place)
        {
            Native.RECT area;
            if (!TargetProcess.TryGetTrayIconArea(window, _options.TrayIconId, &area))
            {
                result.Failures.Add("the shell does not say where the tray icon is");
                icon = default;
                place = string.Empty;
                return false;
            }

            Native.RECT taskbar = default;
            nint tray = Native.FindWindowW("Shell_TrayWnd", null);
            bool onTaskbar = tray != 0 && Native.GetWindowRect(tray, &taskbar) &&
                             area.Left >= taskbar.Left && area.Right <= taskbar.Right &&
                             area.Top >= taskbar.Top && area.Bottom <= taskbar.Bottom;
            icon = area;
            place = onTaskbar ? "on the taskbar" : "among the hidden icons";

            // Nothing is clicked unless the pointer is still there when the button goes down: a
            // hand on the mouse, or a display the pointer cannot be placed on, would have the
            // click land elsewhere. Whoever clicks looks first.
            Pointer.Approach((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2, _sleeper);
            SleepInterruptibly(HoverMs);
            return true;
        }

        /// <summary>
        /// Clicks with the right mouse button where the pointer is and waits for a menu of the target.
        /// </summary>
        /// <param name="target">The process whose menu is waited for.</param>
        /// <param name="holdMs">How long the button stays down, unless a menu comes before.</param>
        /// <param name="times">How long the menu took.</param>
        /// <returns>false when no menu came.</returns>
        private static bool ClickTrayIcon(TargetProcess target, int holdMs, out MenuTimes times)
        {
            // Windows reports the menu by itself. Looking for its window instead, as fast as
            // possible, slows down the very thing that is measured: whoever goes through the
            // windows on the desktop is in the way of whoever creates one.
            using MenuWatcher watcher = new MenuWatcher(target.ProcessId);
            long pressed = Clock.Now;
            Pointer.PressRightButton();
            long displayed = watcher.Wait(holdMs);
            long released = Clock.Now;
            Pointer.ReleaseRightButton();

            bool whileHeld = displayed != 0;
            if (!whileHeld)
            {
                displayed = watcher.Wait(MenuTimeoutMs);
            }

            if (displayed == 0)
            {
                times = default;
                return false;
            }

            times = new MenuTimes(Clock.MillisecondsBetween(pressed, displayed), whileHeld ? -1 : Clock.MillisecondsBetween(released, displayed));
            return true;
        }

        /// <summary>
        /// Records how long the menus of a scenario took, counted from the moment the target
        /// could know about each click.
        /// </summary>
        private void AddMenuTimes(ScenarioResult result, List<MenuTimes> clicks, int unmeasured)
        {
            // The notification area of Windows 11 passes a click on when the button is let go.
            // Windows 10 passes the press on, and a menu can be there while the button is down.
            // One menu that was settles it for every click of the run, also for those whose menu
            // took longer than the button was held; the first click of a scenario holds the
            // button long enough for that to show on any machine.
            foreach (MenuTimes click in clicks)
            {
                _clickPassedOnAtPress |= click.FromRelease < 0;
            }

            if (clicks.Count > unmeasured)
            {
                result.SetFact("click counted from", _clickPassedOnAtPress ? "the press of the button" : "the release of the button");
            }

            for (int i = unmeasured; i < clicks.Count; i++)
            {
                result.Add(Metrics.MenuMs, _clickPassedOnAtPress ? clicks[i].FromPress : clicks[i].FromRelease);
            }
        }

        private bool DismissMenu(TargetProcess target, nint window)
        {
            // WM_CANCELMODE makes the window's default procedure end the menu's modal loop.
            _ = Native.PostMessageW(window, Native.WmCancelMode, 0, 0);
            long start = Clock.Now;
            while (Clock.MillisecondsSince(start) < 3000)
            {
                if (target.FindVisibleMenu() == 0)
                {
                    return true;
                }

                _sleeper.Sleep(5);
            }

            return false;
        }

        /// <summary>
        /// Waits for the display-required bit to reach the given state.
        /// </summary>
        /// <returns>Milliseconds since <paramref name="start"/>, or -1 after 5 seconds.</returns>
        private static double WaitForDisplayRequired(bool required, long start)
        {
            while (Clock.MillisecondsSince(start) < 5000)
            {
                bool isRequired = (TargetProcess.ReadSystemExecutionState() & Native.ExecutionStateDisplayRequired) != 0;
                if (isRequired == required)
                {
                    return Clock.MillisecondsSince(start);
                }

                // Twenty thousand looks a second tell the builds apart and leave the kernel's
                // power manager free for the request that is being waited for.
                Clock.Spin(0.05);
            }

            return -1;
        }

        /// <summary>
        /// Makes sure nothing else on the machine is holding the display awake, because the harness
        /// recognizes Awake's effect by that bit of the system execution state.
        /// </summary>
        private bool WaitForNoKeepAwake(ScenarioResult result)
        {
            long start = Clock.Now;
            while ((TargetProcess.ReadSystemExecutionState() & Native.ExecutionStateDisplayRequired) != 0)
            {
                if (Clock.MillisecondsSince(start) > 15_000)
                {
                    result.Failures.Add("Another program is keeping the display awake (see 'powercfg /requests'); the scenario cannot observe Awake's effect.");
                    return false;
                }

                ThrowIfAborted();
                Thread.Sleep(50);
            }

            return true;
        }

        private static unsafe nint OpenShellProcess()
        {
            nint tray = Native.FindWindowW("Shell_TrayWnd", null);
            if (tray == 0)
            {
                return 0;
            }

            uint processId;
            _ = Native.GetWindowThreadProcessId(tray, &processId);
            return Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, processId);
        }

        private ScenarioResult Begin(string id, string title, string description)
        {
            _current = new ScenarioResult(id, title, description);
            return _current;
        }

        private void SleepInterruptibly(int milliseconds)
        {
            long start = Clock.Now;
            while (Clock.MillisecondsSince(start) < milliseconds)
            {
                ThrowIfAborted();
                Thread.Sleep((int)Math.Min(100, Math.Max(1, milliseconds - Clock.MillisecondsSince(start))));
            }
        }

        private void ThrowIfAborted()
        {
            if (_abortRequested())
            {
                throw new RunAbortedException();
            }
        }
    }
}
