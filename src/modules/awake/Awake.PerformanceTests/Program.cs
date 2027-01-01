// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

using Microsoft.Win32;

namespace Awake.PerformanceTests
{
    internal static class Program
    {
        private const string WorkerSwitch = "--worker";
        private const string AbortEventSwitch = "--abort-event";
        private const string FrontEndSwitch = "--front-end";
        private const string ComparisonSwitch = "--comparison";
        private const string GoSwitch = "--go";
        private const string LeftBehindMessage = "A run before this one was cut short and left its settings in the Awake settings file. The settings of before that run are put back when this one is done.";

        // How long a measuring process waits for an Awake that is just going away.
        private const int AwakeGoneTimeoutMs = 3000;

        private static readonly char[] _quoteTriggers = { ' ', '\t', '"' };

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0 || args[0] is "-h" or "--help" or "-?" or "help")
                {
                    PrintUsage();
                    return args.Length == 0 ? 2 : 0;
                }

                switch (args[0])
                {
                    case "run":
                        return Array.IndexOf(args, WorkerSwitch) >= 0 ? RunWorker(args) : RunDetached(args);
                    case "compare":
                        return Comparison.Run(args);
                    case "report":
                        return Report(args);
                    case "list":
                        foreach (KeyValuePair<string, string> scenario in ScenarioRunner.Catalog)
                        {
                            Console.WriteLine(scenario.Key.PadRight(28) + scenario.Value);
                        }

                        return 0;
                    default:
                        Console.Error.WriteLine("Unknown command '" + args[0] + "'.");
                        PrintUsage();
                        return 2;
                }
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file of the results that cannot be read, written or replaced.
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Measures the performance of a build of PowerToys Awake from the outside.");
            Console.WriteLine();
            Console.WriteLine("  Awake.PerformanceTests run --target <PowerToys.Awake.exe or its folder> [options]");
            Console.WriteLine("      --label <name>            Name of this build in reports (default: awake)");
            Console.WriteLine("      --out <file.json>         Where to write the results (default: <label>.json)");
            Console.WriteLine("      --iterations <n>          Measured launches per startup scenario (default: 20)");
            Console.WriteLine("      --warmup <n>              Unmeasured launches before each scenario (default: 2)");
            Console.WriteLine("      --steady-delay <n>        Seconds after launch before the steady state is sampled (default: 30)");
            Console.WriteLine("      --idle-seconds <n>        Length of one idle observation (default: 30)");
            Console.WriteLine("      --idle-runs <n>           Idle observations per mode (default: 6)");
            Console.WriteLine("      --latency-iterations <n>  Repetitions of each latency measurement (default: 20)");
            Console.WriteLine("      --scenario <id>           Run only this scenario; repeatable (see 'list')");
            Console.WriteLine("      --cold                    Empty the file cache before every launch (needs elevation)");
            Console.WriteLine("      --quick                   A fast smoke run: 3 iterations, 5 s idle windows");
            Console.WriteLine();
            Console.WriteLine("  Awake.PerformanceTests compare --build <label>=<path> --build <label>=<path> [...] --out <folder> [options]");
            Console.WriteLine("      Measures several builds side by side, the first being the baseline: every scenario for each");
            Console.WriteLine("      build in turn, and all of it several times over, so that all of them see the same machine.");
            Console.WriteLine("      Writes <label>.json for every build and report.md to the folder.");
            Console.WriteLine("      --rounds <n>              How many times over (default: once for every build, twice for an odd number of");
            Console.WriteLine("                                builds); the numbers of run are for all rounds together");
            Console.WriteLine("      --continue                Take up a comparison that was cut short: what the folder holds of it is kept");
            Console.WriteLine("      The options of run, except --target, --label and --out, apply to every build.");
            Console.WriteLine();
            Console.WriteLine("  Awake.PerformanceTests report <baseline.json> [<other.json> ...] [--out <file.md>]");
            Console.WriteLine("      Renders results as Markdown. With several files, compares each against the first.");
            Console.WriteLine();
            Console.WriteLine("  Awake.PerformanceTests list");
            Console.WriteLine("      Lists the scenarios.");
            Console.WriteLine();
            Console.WriteLine("Close PowerToys before a run: Awake allows one instance per session, and the run");
            Console.WriteLine("rewrites the Awake settings file while it measures (the file is restored afterwards).");
        }

        /// <summary>
        /// Starts the measuring process without a console and relays its output. The PowerToys runner
        /// has no console either, and a console in the parent changes what Awake does when it starts
        /// (it attaches to it), so measuring from a console process would not measure the real thing.
        /// </summary>
        private static int RunDetached(string[] args)
        {
            RunOptions options = ParseRunOptions(args);

            // That the results have nowhere to go is better heard now than after the measuring.
            CreateFolder(Path.GetDirectoryName(options.OutputPath));
            using EventWaitHandle abortEvent = CreateAbortEvent(out string abortEventName);
            AwakeSettingsFile settings = new AwakeSettingsFile();
            SaveSettings(settings);
            int exitCode = 1;
            bool putBack;
            try
            {
                exitCode = RunWorkerProcess(options, abortEventName, Console.WriteLine);
            }
            finally
            {
                putBack = PutBack(settings);
            }

            return exitCode == 0 && !putBack ? 1 : exitCode;
        }

        /// <summary>
        /// Has the user's settings remembered, and says so when what is in the file is not the
        /// user's but what a run that was cut short left there.
        /// </summary>
        internal static void SaveSettings(AwakeSettingsFile settings)
        {
            if (settings.Save())
            {
                Console.WriteLine(LeftBehindMessage);
            }
        }

        /// <summary>
        /// Puts the user's settings back from the process the user started. The measuring process
        /// does that itself, unless it is ended from outside.
        /// </summary>
        /// <returns>false when the file could not be put back.</returns>
        internal static bool PutBack(AwakeSettingsFile settings)
        {
            string? failure = settings.Restore();
            if (failure is not null)
            {
                Console.Error.WriteLine("The Awake settings file could not be put back as it was: " + failure);
            }

            return failure is null;
        }

        /// <summary>
        /// Makes a folder that results go to, unless it is there already.
        /// </summary>
        internal static void CreateFolder(string? folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            try
            {
                _ = Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                throw new ArgumentException("The folder " + folder + " cannot be used for the results: " + ex.Message);
            }
        }

        /// <summary>
        /// Creates the event that tells a measuring process to stop, and has Ctrl+C set it.
        /// </summary>
        internal static EventWaitHandle CreateAbortEvent(out string name)
        {
            name = "Local\\AwakePerformanceTests-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            EventWaitHandle abortEvent = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            Console.CancelKeyPress += (_, e) =>
            {
                // Let the worker stop the target and put the user's settings back.
                e.Cancel = true;
                abortEvent.Set();
            };

            return abortEvent;
        }

        /// <summary>
        /// Runs the measuring process for a run and hands on what it prints.
        /// </summary>
        /// <returns>The exit code of the measuring process.</returns>
        internal static int RunWorkerProcess(RunOptions options, string abortEventName, Action<string> output)
        {
            // The measuring process starts in the folder of this program, not in the one the
            // paths were typed in, so it is told everything as it was understood here.
            List<string> args = new List<string>
            {
                "run",
                "--target", options.TargetExecutable,
                "--label", options.Label,
                "--out", options.OutputPath,
                "--iterations", options.Iterations.ToString(CultureInfo.InvariantCulture),
                "--warmup", options.WarmupIterations.ToString(CultureInfo.InvariantCulture),
                "--steady-delay", options.SteadyDelaySeconds.ToString(CultureInfo.InvariantCulture),
                "--idle-seconds", options.IdleSeconds.ToString(CultureInfo.InvariantCulture),
                "--idle-runs", options.IdleRuns.ToString(CultureInfo.InvariantCulture),
                "--latency-iterations", options.LatencyIterations.ToString(CultureInfo.InvariantCulture),
            };

            foreach (string scenario in options.Only)
            {
                args.Add("--scenario");
                args.Add(scenario);
            }

            if (options.Cold)
            {
                args.Add("--cold");
            }

            args.Add(WorkerSwitch);
            args.Add(AbortEventSwitch);
            args.Add(abortEventName);
            args.Add(FrontEndSwitch);
            args.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (options.Comparison.Length > 0)
            {
                args.Add(ComparisonSwitch);
                args.Add(options.Comparison);
                args.Add(GoSwitch);
                args.Add(options.Go.ToString(CultureInfo.InvariantCulture));
            }

            StringBuilder arguments = new StringBuilder();
            foreach (string arg in args)
            {
                if (arguments.Length > 0)
                {
                    arguments.Append(' ');
                }

                AppendArgument(arguments, arg);
            }

            using AnonymousPipeServerStream pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            using TargetProcess worker = TargetProcess.Launch(Environment.ProcessPath!, arguments.ToString(), pipe.ClientSafePipeHandle.DangerousGetHandle(), Native.DetachedProcess);
            pipe.DisposeLocalCopyOfClientHandle();

            using (StreamReader reader = new StreamReader(pipe, Encoding.UTF8))
            {
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    output(line);
                }
            }

            _ = worker.WaitForExit(30_000);
            return (int)worker.ExitCode;
        }

        private static int RunWorker(string[] args)
        {
            // There is no console here; stdout is the pipe to the process the user started.
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });

            // Where the shell says the tray icon is and where the pointer is sent have to be the
            // same pixels, also on a display that is scaled.
            _ = Native.SetProcessDpiAwarenessContext(Native.DpiAwarenessPerMonitorV2);
            RunOptions options = ParseRunOptions(args);

            // The process the user started. Once it is gone, by its console window being closed
            // for one, nobody waits for the results and nobody can call the run off any more.
            // Printing does not tell: what is written to a pipe nobody reads is dropped silently.
            // Its event is there for as long as it is, so an event that cannot be opened means
            // that it went before this process had a look, and nothing is measured for nobody.
            EventWaitHandle? abortEvent = null;
            nint frontEnd = 0;
            int abortIndex = Array.IndexOf(args, AbortEventSwitch);
            int frontEndIndex = Array.IndexOf(args, FrontEndSwitch);
            if (abortIndex >= 0 && abortIndex + 1 < args.Length && !EventWaitHandle.TryOpenExisting(args[abortIndex + 1], out abortEvent))
            {
                return 4;
            }

            if (frontEndIndex >= 0 && frontEndIndex + 1 < args.Length && uint.TryParse(args[frontEndIndex + 1], NumberStyles.None, CultureInfo.InvariantCulture, out uint frontEndId))
            {
                frontEnd = Native.OpenProcess(Native.Synchronize, false, frontEndId);
                if (frontEnd == 0)
                {
                    abortEvent?.Dispose();
                    return 4;
                }
            }

            // An Awake that a measuring process before this one started may be on its way out.
            long waitingSince = Clock.Now;
            while (IsAwakeRunning(options))
            {
                if (Clock.MillisecondsSince(waitingSince) > AwakeGoneTimeoutMs)
                {
                    Console.WriteLine("Awake is already running in this session. Close PowerToys (or the standalone Awake) and run again.");
                    return 3;
                }

                Thread.Sleep(50);
            }

            BenchmarkRun run = new BenchmarkRun { Label = options.Label, Timestamp = DateTimeOffset.Now };
            DescribeEnvironment(run, options);
            foreach (KeyValuePair<string, string> entry in run.Environment)
            {
                Console.WriteLine((entry.Key + ":").PadRight(34) + entry.Value);
            }

            // The process the user started has said so already if a run before left its settings.
            AwakeSettingsFile settings = new AwakeSettingsFile();
            _ = settings.Save();
            int exitCode = 0;
            string? stopped = null;
            string? notRestored;
            try
            {
                using PreciseSleeper sleeper = new PreciseSleeper();
                ScenarioRunner runner = new ScenarioRunner(
                    options,
                    settings,
                    sleeper,
                    Console.WriteLine,
                    () => (abortEvent is not null && abortEvent.WaitOne(0)) || (frontEnd != 0 && Native.WaitForSingleObject(frontEnd, 0) == Native.WaitObject0));
                runner.RunAll(run);
            }
            catch (RunAbortedException)
            {
                exitCode = 4;
            }
            catch (Exception ex)
            {
                // Whatever it was: the settings are put back and what was measured is written.
                // An exception that nothing catches ends the process before either.
                stopped = ex.ToString();
                exitCode = 1;
            }
            finally
            {
                notRestored = settings.Restore();
                abortEvent?.Dispose();
                if (frontEnd != 0)
                {
                    _ = Native.CloseHandle(frontEnd);
                }
            }

            if (notRestored is not null && exitCode == 0)
            {
                exitCode = 1;
            }

            string? notWritten = null;
            try
            {
                run.Save(options.OutputPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notWritten = ex.Message;
                exitCode = exitCode == 0 ? 1 : exitCode;
            }

            try
            {
                if (exitCode == 4)
                {
                    Console.WriteLine("Cancelled. Results so far are still written.");
                }

                if (stopped is not null)
                {
                    Console.WriteLine("The run stopped: " + stopped);
                }

                if (notRestored is not null)
                {
                    Console.WriteLine("The Awake settings file could not be put back as it was: " + notRestored);
                }

                Console.WriteLine(notWritten is null ? "Results written to " + options.OutputPath : "The results could not be written to " + options.OutputPath + ": " + notWritten);
            }
            catch (IOException)
            {
                // The process that would show it is gone.
            }

            foreach (ScenarioResult scenario in run.Scenarios)
            {
                if (scenario.Failures.Count > 0 && exitCode == 0)
                {
                    exitCode = 1;
                }
            }

            return exitCode;
        }

        private static int Report(string[] args)
        {
            List<BenchmarkRun> runs = new List<BenchmarkRun>();
            string? output = null;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--out")
                {
                    output = NextValue(args, ref i);
                }
                else
                {
                    try
                    {
                        runs.Add(BenchmarkRun.Load(args[i]));
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidDataException or KeyNotFoundException or FormatException or InvalidOperationException)
                    {
                        Console.Error.WriteLine(args[i] + " is not a result file of this harness: " + ex.Message);
                        return 1;
                    }
                }
            }

            if (runs.Count == 0)
            {
                throw new ArgumentException("report needs at least one result file.");
            }

            string markdown = MarkdownReport.Render(runs);
            if (output is null)
            {
                Console.Write(markdown);
            }
            else
            {
                File.WriteAllText(output, markdown, new UTF8Encoding(false));
                Console.WriteLine("Report written to " + output);
            }

            return 0;
        }

        internal static RunOptions ParseRunOptions(string[] args)
        {
            RunOptions options = new RunOptions();
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--target":
                        options.TargetExecutable = NextValue(args, ref i);
                        break;
                    case "--label":
                        options.Label = NextValue(args, ref i);
                        break;
                    case "--out":
                        options.OutputPath = NextValue(args, ref i);
                        break;
                    case "--iterations":
                        options.Iterations = NextNumber(args, ref i, 1);
                        break;
                    case "--warmup":
                        options.WarmupIterations = NextNumber(args, ref i, 0);
                        break;
                    case "--steady-delay":
                        options.SteadyDelaySeconds = NextNumber(args, ref i, 1);
                        break;
                    case "--idle-seconds":
                        options.IdleSeconds = NextNumber(args, ref i, 1);
                        break;
                    case "--idle-runs":
                        options.IdleRuns = NextNumber(args, ref i, 1);
                        break;
                    case "--latency-iterations":
                        options.LatencyIterations = NextNumber(args, ref i, 1);
                        break;
                    case "--scenario":
                        options.Only.Add(NextValue(args, ref i));
                        break;
                    case "--cold":
                        options.Cold = true;
                        break;
                    case "--quick":
                        options.Iterations = 3;
                        options.WarmupIterations = 1;
                        options.SteadyDelaySeconds = 5;
                        options.IdleSeconds = 5;
                        options.IdleRuns = 1;
                        options.LatencyIterations = 3;
                        break;
                    case WorkerSwitch:
                        break;
                    case AbortEventSwitch:
                    case FrontEndSwitch:
                        i++;
                        break;
                    case ComparisonSwitch:
                        options.Comparison = NextValue(args, ref i);
                        break;
                    case GoSwitch:
                        options.Go = NextNumber(args, ref i, 1);
                        break;
                    default:
                        throw new ArgumentException("Unknown option '" + args[i] + "'. Run without arguments for help.");
                }
            }

            if (options.TargetExecutable.Length == 0)
            {
                throw new ArgumentException("--target is required: the path of PowerToys.Awake.exe or of the folder that contains it.");
            }

            string target = Path.GetFullPath(options.TargetExecutable);
            if (Directory.Exists(target))
            {
                target = Path.Combine(target, "PowerToys.Awake.exe");
            }

            if (!File.Exists(target))
            {
                throw new ArgumentException("There is no file " + target + ".");
            }

            options.TargetExecutable = target;
            foreach (string scenario in options.Only)
            {
                bool known = false;
                foreach (KeyValuePair<string, string> entry in ScenarioRunner.Catalog)
                {
                    known |= entry.Key == scenario;
                }

                if (!known)
                {
                    throw new ArgumentException("Unknown scenario '" + scenario + "'. Use 'list' to see the scenarios.");
                }
            }

            if (options.OutputPath.Length == 0)
            {
                options.OutputPath = options.Label + ".json";
            }

            options.OutputPath = Path.GetFullPath(options.OutputPath);
            if (Directory.Exists(options.OutputPath))
            {
                throw new ArgumentException(options.OutputPath + " is a folder; --out names the file the results are written to.");
            }

            return options;
        }

        internal static string NextValue(string[] args, ref int index)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException("Option " + args[index] + " needs a value.");
            }

            return args[++index];
        }

        internal static int NextNumber(string[] args, ref int index, int minimum)
        {
            string option = args[index];
            string value = NextValue(args, ref index);
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < minimum)
            {
                throw new ArgumentException("Option " + option + " needs a whole number of at least " + minimum.ToString(CultureInfo.InvariantCulture) + ".");
            }

            return number;
        }

        // Writes an argument the way the C runtime reads a command line: in quotation marks when
        // it has a blank in it, with the backslashes doubled that stand before a quotation mark.
        private static void AppendArgument(StringBuilder commandLine, string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(_quoteTriggers) < 0)
            {
                commandLine.Append(argument);
                return;
            }

            commandLine.Append('"');
            int backslashes = 0;
            foreach (char character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                }
                else
                {
                    if (character == '"')
                    {
                        commandLine.Append('\\', backslashes + 1);
                    }

                    backslashes = 0;
                }

                commandLine.Append(character);
            }

            commandLine.Append('\\', backslashes).Append('"');
        }

        private static bool IsAwakeRunning(RunOptions options)
        {
            nint mutex = Native.OpenMutexW(Native.Synchronize, false, "Awake");
            if (mutex != 0)
            {
                _ = Native.CloseHandle(mutex);
                return true;
            }

            return Native.FindWindowW(options.WindowClass, null) != 0;
        }

        /// <summary>
        /// Says which build is measured and how. Results for which all of it is the same can
        /// be put together.
        /// </summary>
        internal static void DescribeMeasurement(BenchmarkRun run, RunOptions options)
        {
            FileInfo target = new FileInfo(options.TargetExecutable);
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(target.FullName);
            byte[] executable = File.ReadAllBytes(target.FullName);

            // The launcher of the .NET runtime looks for hostfxr.dll, and says so in the text it
            // carries. A program compiled ahead of time has no use for it, also when it was built
            // in the output folder of the solution and lies beside the runtime of the others.
            bool launcher = executable.AsSpan().IndexOf(MemoryMarshal.AsBytes("hostfxr.dll".AsSpan())) >= 0;
            bool ownRuntime = File.Exists(Path.Combine(target.DirectoryName!, "coreclr.dll"));

            Add(run, "target", target.FullName);
            Add(run, "target runtime", !launcher ? "Native AOT" : ownRuntime ? ".NET runtime with JIT (self-contained)" : ".NET runtime with JIT");
            Add(run, "target file version", version.FileVersion ?? "unknown");
            Add(run, "target size", (target.Length / 1024.0).ToString("N0", CultureInfo.InvariantCulture) + " KB (" + target.Name + ")");
            Add(run, "target contents", DescribeContents(executable, target.Name, launcher ? Path.ChangeExtension(target.FullName, ".dll") : null));
            Add(run, "cold start", options.Cold ? "yes (standby list emptied before every launch)" : "no (files in the cache)");
            Add(run, "iterations", options.Iterations.ToString(CultureInfo.InvariantCulture) + " measured launches after " + options.WarmupIterations.ToString(CultureInfo.InvariantCulture) + " warm-up; " + options.LatencyIterations.ToString(CultureInfo.InvariantCulture) + " per latency");
            Add(run, "idle observation", options.IdleRuns.ToString(CultureInfo.InvariantCulture) + " x " + options.IdleSeconds.ToString(CultureInfo.InvariantCulture) + " s per mode, starting " + options.SteadyDelaySeconds.ToString(CultureInfo.InvariantCulture) + " s after launch");
        }

        /// <summary>
        /// Tells one build of the program from another at the same place: a few digits of the
        /// SHA-256 of the file that is started and, where the code is in an assembly beside it,
        /// of that assembly.
        /// </summary>
        private static string DescribeContents(byte[] executable, string name, string? managedAssembly)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(executable);
            string files = name;
            if (managedAssembly is not null && File.Exists(managedAssembly))
            {
                hash.AppendData(File.ReadAllBytes(managedAssembly));
                files += " and " + Path.GetFileName(managedAssembly);
            }

            return "SHA-256 " + Convert.ToHexString(hash.GetHashAndReset(), 0, 8).ToLowerInvariant() + " of " + files;
        }

        private static void DescribeEnvironment(BenchmarkRun run, RunOptions options)
        {
            DescribeMeasurement(run, options);
            if (options.Comparison.Length > 0)
            {
                Add(run, "comparison", options.Comparison);
                Add(run, "go", options.Go.ToString(CultureInfo.InvariantCulture));
            }

            Add(run, "os", DescribeOperatingSystem());
            Add(run, "cpu", (Registry.GetValue("HKEY_LOCAL_MACHINE\\HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString", null) as string ?? "unknown").Trim());
            Add(run, "logical processors", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture));
            Add(run, "memory", (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0).ToString("N1", CultureInfo.InvariantCulture) + " GB");
            Add(run, "virtual machine", X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx & (1 << 31)) != 0 ? "yes" : "no");
            Add(run, "antivirus real-time protection", DescribeRealTimeProtection());
            Add(run, "elevated", Environment.IsPrivilegedProcess ? "yes" : "no");
            Add(run, "cpu cycles per millisecond", CpuClock.CyclesPerMillisecond.ToString("N0", CultureInfo.InvariantCulture));
        }

        private static void Add(BenchmarkRun run, string name, string value)
        {
            run.Environment.Add(new KeyValuePair<string, string>(name, value));
        }

        private static string DescribeOperatingSystem()
        {
            const string Key = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
            Version version = Environment.OSVersion.Version;
            string display = Registry.GetValue(Key, "DisplayVersion", null) as string ?? string.Empty;
            string edition = Registry.GetValue(Key, "EditionID", null) as string ?? string.Empty;
            object? revision = Registry.GetValue(Key, "UBR", null);
            string name = version.Build >= 22000 ? "Windows 11" : "Windows 10";
            return (name + " " + edition + " " + display).Trim() + " (build " + version.Build.ToString(CultureInfo.InvariantCulture) + "." + Convert.ToString(revision ?? 0, CultureInfo.InvariantCulture) + ")";
        }

        private static string DescribeRealTimeProtection()
        {
            try
            {
                object? disabled = Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows Defender\\Real-Time Protection", "DisableRealtimeMonitoring", 0);
                return disabled is int value && value != 0 ? "off" : "on (Microsoft Defender)";
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return "unknown";
            }
        }
    }
}
