// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Measures several builds side by side.
    /// </summary>
    /// <remarks>
    /// A machine is not the same from one half hour to the next: another program is busy, the
    /// processor is warmer, an update is being looked for. Builds that are measured one after the
    /// other have that counted as a difference between them. Here every scenario is run for each
    /// build in turn, and all of it several times over, so that whatever the machine does, it
    /// does to all of them.
    /// </remarks>
    internal static class Comparison
    {
        private const string PartsFolder = "parts";
        private const string ReportFile = "report.md";

        // In the folder of the parts: which comparison they are of, and how many goes it took.
        private const string ComparisonFile = "comparison.json";

        // What the measuring process returns when Awake runs already, and when it was told to stop.
        private const int ExitCodeAwakeRunning = 3;
        private const int ExitCodeCancelled = 4;

        internal static int Run(string[] args)
        {
            List<KeyValuePair<string, string>> builds = new List<KeyValuePair<string, string>>();
            List<string> shared = new List<string>();
            string? folder = null;
            int rounds = 0;
            bool resume = false;

            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--build":
                        builds.Add(ParseBuild(Program.NextValue(args, ref i), builds));
                        break;
                    case "--out":
                        folder = Program.NextValue(args, ref i);
                        break;
                    case "--rounds":
                        rounds = Program.NextNumber(args, ref i, 1);
                        break;
                    case "--continue":
                        resume = true;
                        break;
                    case "--target":
                    case "--label":
                        throw new ArgumentException("compare takes its builds as --build <label>=<path>.");
                    default:
                        // An option of run, or its value. Run says what is wrong with it.
                        shared.Add(args[i]);
                        break;
                }
            }

            if (builds.Count < 2)
            {
                throw new ArgumentException("compare needs at least two builds: --build <label>=<path>, the baseline first.");
            }

            if (folder is null)
            {
                throw new ArgumentException("compare needs --out <folder> for the results.");
            }

            // The measuring process starts in another folder than this one, so it is given the
            // paths as they are meant here.
            RunOptions? options = null;
            List<string> targets = new List<string>();
            foreach (KeyValuePair<string, string> build in builds)
            {
                List<string> arguments = new List<string> { "run", "--target", build.Value, "--label", build.Key };
                arguments.AddRange(shared);
                RunOptions parsed = Program.ParseRunOptions(arguments.ToArray());
                targets.Add(parsed.TargetExecutable);
                options ??= parsed;
            }

            // The plan of the turns comes out even over a certain number of rounds. That many
            // there are unless another number is asked for.
            int plan = builds.Count % 2 == 0 ? builds.Count : 2 * builds.Count;
            if (rounds == 0)
            {
                rounds = plan;
            }
            else if (rounds % plan != 0)
            {
                Console.WriteLine("Note: with " + builds.Count.ToString(CultureInfo.InvariantCulture) + " builds every build has every turn equally often when --rounds is a multiple of " + plan.ToString(CultureInfo.InvariantCulture) + ".");
            }

            // The numbers asked for are those of all rounds together.
            int iterations = PerRound(options!.Iterations, rounds);
            int idleRuns = PerRound(options.IdleRuns, rounds);
            int latencyIterations = PerRound(options.LatencyIterations, rounds);

            List<string> scenarios = new List<string>();
            foreach (KeyValuePair<string, string> entry in ScenarioRunner.Catalog)
            {
                if (options.Only.Count == 0 || options.Only.Contains(entry.Key))
                {
                    scenarios.Add(entry.Key);
                }
            }

            folder = Path.GetFullPath(folder);
            string partsFolder = Path.Combine(folder, PartsFolder);
            string report = Path.Combine(folder, ReportFile);
            Program.CreateFolder(folder);
            foreach (KeyValuePair<string, string> build in builds)
            {
                Program.CreateFolder(Path.Combine(partsFolder, build.Key));
            }

            // What tells the turns of this comparison from those of any other that was measured
            // into the folder, and which go at it this is.
            string marker = Path.Combine(partsFolder, ComparisonFile);
            string id = string.Empty;
            int go = 1;
            if (resume && TryReadMarker(marker, out id, out int goes))
            {
                go = goes + 1;
            }
            else
            {
                if (resume)
                {
                    Console.WriteLine("There is no comparison to continue in " + folder + "; this one starts at the beginning.");
                    resume = false;
                }

                id = Guid.NewGuid().ToString("N");
            }

            // Every turn of the comparison, in the order in which they are taken.
            List<Turn> turns = new List<Turn>();
            for (int round = 0; round < rounds; round++)
            {
                for (int scenario = 0; scenario < scenarios.Count; scenario++)
                {
                    foreach (int index in TurnOrder(builds.Count, round + scenario))
                    {
                        string label = builds[index].Key;
                        RunOptions part = new RunOptions
                        {
                            TargetExecutable = targets[index],
                            Label = label,
                            OutputPath = Path.Combine(partsFolder, label, (round + 1).ToString(CultureInfo.InvariantCulture) + "-" + scenarios[scenario] + ".json"),
                            Iterations = iterations,
                            WarmupIterations = options.WarmupIterations,
                            SteadyDelaySeconds = options.SteadyDelaySeconds,
                            IdleSeconds = options.IdleSeconds,
                            IdleRuns = idleRuns,
                            LatencyIterations = latencyIterations,
                            Cold = options.Cold,
                            Comparison = id,
                            Go = go,
                        };

                        part.Only.Add(scenarios[scenario]);
                        turns.Add(new Turn(round, index, part));
                    }
                }
            }

            // A comparison that was cut short is taken up where it stopped: what it has measured
            // is kept. Whether it fits this comparison is looked at before anything is measured.
            int kept = 0;
            if (resume)
            {
                BenchmarkRun?[] described = new BenchmarkRun?[builds.Count];
                foreach (Turn turn in turns)
                {
                    BenchmarkRun now = described[turn.Build] ??= Describe(turn.Options);
                    turn.Kept = MeasuredBefore(turn.Options, now);
                    kept += turn.Kept ? 1 : 0;
                }

                Console.WriteLine("Continuing: " + kept.ToString(CultureInfo.InvariantCulture) + " of " + turns.Count.ToString(CultureInfo.InvariantCulture) + " turns were measured before and are kept.");
            }

            if (kept < turns.Count)
            {
                WriteMarker(marker, id, go);
            }

            List<string>[] parts = new List<string>[builds.Count];
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = new List<string>();
            }

            int exitCode = 0;
            using EventWaitHandle abortEvent = Program.CreateAbortEvent(out string abortEventName);

            // Each measuring process puts the user's settings back when it is done. One that is
            // ended from outside does not, and the next would take what it left for the user's.
            AwakeSettingsFile settings = new AwakeSettingsFile();
            Program.SaveSettings(settings);
            try
            {
                foreach (Turn turn in turns)
                {
                    RunOptions part = turn.Options;
                    if (turn.Kept)
                    {
                        continue;
                    }

                    File.Delete(part.OutputPath);

                    Console.WriteLine("-- round " + (turn.Round + 1).ToString(CultureInfo.InvariantCulture) + " of " + rounds.ToString(CultureInfo.InvariantCulture) + ", " + part.Label);
                    PartOutput output = new PartOutput();
                    int code = Program.RunWorkerProcess(part, abortEventName, output.Write);
                    output.Finish();

                    bool written = File.Exists(part.OutputPath);
                    turn.Written = written;

                    if (code == ExitCodeAwakeRunning || code == ExitCodeCancelled || abortEvent.WaitOne(0))
                    {
                        exitCode = code == ExitCodeAwakeRunning ? ExitCodeAwakeRunning : ExitCodeCancelled;
                        break;
                    }
                    else if (code != 0)
                    {
                        if (!written)
                        {
                            Console.WriteLine("   The measuring process ended with exit code " + code.ToString(CultureInfo.InvariantCulture) + " and left no results.");
                        }

                        exitCode = 1;
                    }
                }
            }
            finally
            {
                if (!Program.PutBack(settings) && exitCode == 0)
                {
                    exitCode = 1;
                }
            }

            // What each build has to show, in the order of the turns: what was kept and what this
            // go wrote, also when it stopped before it came to a turn that was kept.
            foreach (Turn turn in turns)
            {
                if (turn.Kept || turn.Written)
                {
                    parts[turn.Build].Add(turn.Options.OutputPath);
                }
            }

            // Every build was to be measured this many times, a scenario at a time. Where that
            // did not happen the results say so: builds that were not measured equally often did
            // not see the same machine.
            int expected = rounds * scenarios.Count;
            List<BenchmarkRun>[] loaded = new List<BenchmarkRun>[builds.Count];
            int[] measuredRuns = new int[builds.Count];
            HashSet<string> goesMeasured = new HashSet<string>();
            for (int i = 0; i < builds.Count; i++)
            {
                loaded[i] = new List<BenchmarkRun>();
                foreach (string part in parts[i])
                {
                    try
                    {
                        BenchmarkRun measured = BenchmarkRun.Load(part);
                        if (measured.Label != builds[i].Key)
                        {
                            throw new InvalidDataException("it holds the results of '" + measured.Label + "'");
                        }

                        // A turn that was called off before its scenario leaves a file with nothing
                        // in it, and a scenario that went wrong may have no samples.
                        if (measured.Scenarios.Count > 0)
                        {
                            loaded[i].Add(measured);
                            measuredRuns[i] += HasSamples(measured) ? 1 : 0;
                            goesMeasured.Add(measured.GetEnvironment("go") ?? string.Empty);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or KeyNotFoundException or FormatException or InvalidOperationException)
                    {
                        Console.WriteLine("   " + part + " cannot be used and is left out: " + ex.Message);
                        exitCode = exitCode == 0 ? 1 : exitCode;
                    }
                }
            }

            List<BenchmarkRun?> pooled = new List<BenchmarkRun?>();
            bool anything = false;
            for (int i = 0; i < builds.Count; i++)
            {
                if (loaded[i].Count == 0)
                {
                    pooled.Add(null);
                    continue;
                }

                string order = rounds.ToString(CultureInfo.InvariantCulture) + "; in each, every scenario is run for each build in turn, in an order that changes from one to the next";
                if (goesMeasured.Count > 1)
                {
                    // The same for every build, as it is the comparison that was continued.
                    order += "; measured in " + goesMeasured.Count.ToString(CultureInfo.InvariantCulture) + " goes, the comparison having been cut short and continued";
                }

                if (measuredRuns[i] < expected)
                {
                    order += "; incomplete: " + measuredRuns[i].ToString(CultureInfo.InvariantCulture) + " of " + expected.ToString(CultureInfo.InvariantCulture) + " scenario runs were measured for this build" + (exitCode == ExitCodeCancelled ? ", the comparison was cancelled" : string.Empty);
                }

                BenchmarkRun run = BenchmarkRun.Pool(loaded[i]);
                run.SetEnvironment("rounds", order);
                run.SetEnvironment("iterations", "in each round " + run.GetEnvironment("iterations"));
                run.SetEnvironment("idle observation", "in each round " + run.GetEnvironment("idle observation"));
                pooled.Add(run);
                anything = true;

                // What went wrong in a turn counts whenever it was measured.
                foreach (ScenarioResult scenario in run.Scenarios)
                {
                    if (scenario.Failures.Count > 0 && exitCode == 0)
                    {
                        exitCode = 1;
                    }
                }
            }

            if (!anything)
            {
                // What an earlier comparison left in the folder stays as it is.
                Console.WriteLine("Nothing was measured.");
                return exitCode;
            }

            // From here on the report and the files of these builds are those of this comparison.
            List<BenchmarkRun> runs = new List<BenchmarkRun>();
            for (int i = 0; i < builds.Count; i++)
            {
                string file = Path.Combine(folder, builds[i].Key + ".json");
                if (pooled[i] is BenchmarkRun run)
                {
                    run.Save(file);
                    runs.Add(run);
                }
                else
                {
                    Console.WriteLine("Nothing was measured for " + builds[i].Key + ".");
                    File.Delete(file);
                }
            }

            if (pooled[0] is not null)
            {
                File.WriteAllText(report, MarkdownReport.Render(runs), new UTF8Encoding(false));
                Console.WriteLine("Results written to " + folder + ", one file for each build; the comparison is " + report);
            }
            else
            {
                File.Delete(report);
                Console.WriteLine("The baseline was not measured, so no comparison is written. What was measured is in " + folder + ".");
            }

            return exitCode;
        }

        private static KeyValuePair<string, string> ParseBuild(string value, List<KeyValuePair<string, string>> builds)
        {
            int separator = value.IndexOf('=');
            if (separator <= 0 || separator == value.Length - 1)
            {
                throw new ArgumentException("--build needs <label>=<path>, for example --build main=C:\\builds\\main.");
            }

            // The label names the result file and the folder of the parts.
            string label = value.Substring(0, separator);
            if (label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || label.Trim(' ', '.') != label)
            {
                throw new ArgumentException("The label '" + label + "' cannot be the name of a file.");
            }

            if (string.Equals(label, ComparisonFile, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The label '" + label + "' is the name of a file the comparison keeps for itself.");
            }

            foreach (KeyValuePair<string, string> build in builds)
            {
                if (string.Equals(build.Key, label, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Two builds are labelled '" + label + "'. To measure one build twice, which shows how far two measurements of the same thing are apart on this machine, give it two labels.");
                }
            }

            return new KeyValuePair<string, string>(label, value.Substring(separator + 1));
        }

        private static int PerRound(int total, int rounds)
        {
            return (total + rounds - 1) / rounds;
        }

        /// <summary>
        /// Says which build a turn measures and how.
        /// </summary>
        private static BenchmarkRun Describe(RunOptions part)
        {
            BenchmarkRun described = new BenchmarkRun { Label = part.Label };
            Program.DescribeMeasurement(described, part);
            return described;
        }

        /// <summary>
        /// Whether an earlier go at this comparison measured a turn.
        /// </summary>
        private static bool MeasuredBefore(RunOptions part, BenchmarkRun now)
        {
            BenchmarkRun measured;
            try
            {
                if (!File.Exists(part.OutputPath))
                {
                    return false;
                }

                measured = BenchmarkRun.Load(part.OutputPath);
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or KeyNotFoundException or FormatException or InvalidOperationException)
            {
                // Cut off while it was written, for one. The turn is measured again.
                return false;
            }

            // What another comparison left in the folder is not this one's. And a turn that left
            // no samples, because it was called off or went wrong from the start, gets another go.
            if (measured.GetEnvironment("comparison") != part.Comparison || !HasSamples(measured))
            {
                return false;
            }

            // The same build measured the same way, or the two do not belong in one comparison.
            string? differs = measured.Label != now.Label ? "label: " + measured.Label + "; now: " + now.Label : null;
            foreach (KeyValuePair<string, string> entry in now.Environment)
            {
                string? before = measured.GetEnvironment(entry.Key);
                if (differs is null && before != entry.Value)
                {
                    differs = entry.Key + ": " + (before ?? "nothing") + "; now: " + entry.Value;
                }
            }

            if (differs is not null)
            {
                throw new ArgumentException(part.OutputPath + " was not measured as this comparison is now (" + differs + "). To continue a comparison, give it the builds and the options it was started with, the builds as they were; to start another, leave out --continue.");
            }

            return true;
        }

        private static bool TryReadMarker(string path, out string id, out int goes)
        {
            id = string.Empty;
            goes = 0;
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                id = document.RootElement.GetProperty("id").GetString() ?? string.Empty;
                goes = document.RootElement.GetProperty("goes").GetInt32();
                return id.Length > 0 && goes > 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                return false;
            }
        }

        private static void WriteMarker(string path, string id, int goes)
        {
            using FileStream file = File.Create(path);
            using Utf8JsonWriter writer = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteString("id", id);
            writer.WriteNumber("goes", goes);
            writer.WriteEndObject();
        }

        private static bool HasSamples(BenchmarkRun run)
        {
            foreach (ScenarioResult scenario in run.Scenarios)
            {
                foreach (MetricSeries series in scenario.Metrics)
                {
                    if (series.Samples.Count > 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The order in which the builds take their turns.
        /// </summary>
        /// <remarks>
        /// The orders are the rows of a square that is balanced both for when a build has its
        /// turn and for which build it comes after: over as many steps as there are builds, or
        /// twice as many when their number is odd, every build has had every turn equally often
        /// and has come right after every other build equally often. The step goes on by one with
        /// every round and with every scenario.
        /// </remarks>
        private static int[] TurnOrder(int builds, int step)
        {
            // The first row goes 0, 1, n-1, 2, n-2 and so on. Every other row is the first with
            // the same number added to each build. For an odd number of builds the rows are
            // gone through a second time, backwards.
            int row = step % (builds % 2 == 0 ? builds : 2 * builds);
            int[] order = new int[builds];
            for (int turn = 0; turn < builds; turn++)
            {
                int first = turn % 2 == 1 ? (turn + 1) / 2 : (builds - (turn / 2)) % builds;
                order[turn] = (first + row) % builds;
            }

            if (row >= builds)
            {
                Array.Reverse(order);
            }

            return order;
        }

        /// <summary>
        /// One build's turn at one scenario in one round.
        /// </summary>
        private sealed class Turn
        {
            internal Turn(int round, int build, RunOptions options)
            {
                Round = round;
                Build = build;
                Options = options;
            }

            internal int Round { get; }

            internal int Build { get; }

            internal RunOptions Options { get; }

            /// <summary>Gets or sets a value indicating whether an earlier go measured it.</summary>
            internal bool Kept { get; set; }

            /// <summary>Gets or sets a value indicating whether this go left results for it.</summary>
            internal bool Written { get; set; }
        }

        /// <summary>
        /// Shows what one measuring process prints, without what every one of them prints alike.
        /// </summary>
        private sealed class PartOutput
        {
            private List<string>? _held = new List<string>();

            internal void Write(string line)
            {
                if (_held is null)
                {
                    if (!line.StartsWith("Results written to ", StringComparison.Ordinal))
                    {
                        Console.WriteLine(line);
                    }
                }
                else if (line.StartsWith("== ", StringComparison.Ordinal))
                {
                    // The description of the machine and the build comes before the first scenario.
                    _held = null;
                    Console.WriteLine(line);
                }
                else
                {
                    _held.Add(line);
                }
            }

            internal void Finish()
            {
                if (_held is not null)
                {
                    // No scenario was run; what was printed says why.
                    foreach (string line in _held)
                    {
                        Console.WriteLine(line);
                    }
                }
            }
        }
    }
}
