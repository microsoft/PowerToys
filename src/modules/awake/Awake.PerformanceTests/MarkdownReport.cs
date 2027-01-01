// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Renders one or more runs as Markdown. With several runs the first is the baseline and every
    /// other run is compared against it.
    /// </summary>
    internal static class MarkdownReport
    {
        /// <summary>Differences with a higher p-value than this are reported as "no measurable change".</summary>
        private const double SignificanceLevel = 0.01;

        private static readonly string[] _headline =
        {
            "startup-runner-passive|" + Metrics.ReadyMs + "|Start under PowerToys (mode Off): icon in the tray",
            "startup-runner-passive|" + Metrics.StartupCpuMs + "|Start under PowerToys (mode Off): CPU time",
            "startup-runner-passive|" + Metrics.StartupReadKb + "|Start under PowerToys (mode Off): file data read",
            "startup-runner-indefinite|" + Metrics.AwakeMs + "|Start under PowerToys (keep awake): machine protected",
            "startup-cli|" + Metrics.AwakeMs + "|Start from the command line: machine protected",
            "steady-passive|" + Metrics.PrivateBytesMb + "|Memory while idle: private bytes",
            "steady-passive|" + Metrics.WorkingSetMb + "|Memory while idle: working set",
            "steady-passive|" + Metrics.Threads + "|Threads while idle",
            "steady-passive|" + Metrics.ApplicationFilesMb + "|Binaries loaded from the install folder",
            "steady-timed|" + Metrics.IdleCpuMsPerMinute + "|CPU time per minute during a timed keep-awake",
            "steady-timed|" + Metrics.IdleSwitchesPerMinute + "|Wake-ups per minute during a timed keep-awake",
            "latency-settings|" + Metrics.ActivateMs + "|Settings change until the machine is protected",
            "latency-settings-new|" + Metrics.ActivateMs + "|Settings change with new file content until the machine is protected",
            "latency-tray-command|" + Metrics.ActivateMs + "|Tray menu choice until the machine is protected",
            "latency-tray-menu|" + Metrics.MenuMs + "|Tray icon click until the menu is shown",
            "latency-tray-menu-first|" + Metrics.MenuMs + "|First tray icon click after start until the menu is shown",
            "startup-runner-passive|" + Metrics.ExitEventMs + "|Start under PowerToys: from when a request to exit is heard",
            "startup-runner-passive|" + Metrics.ExitMs + "|Exit when PowerToys asks",
            "cli-help|" + Metrics.TotalMs + "|--help, start to finish",
        };

        internal static string Render(IReadOnlyList<BenchmarkRun> runs)
        {
            StringBuilder text = new StringBuilder();
            BenchmarkRun baseline = runs[0];
            bool comparing = runs.Count > 1;

            text.AppendLine(comparing ? "# PowerToys Awake performance comparison" : "# PowerToys Awake performance report");
            text.AppendLine();
            text.AppendLine("Produced by `Awake.PerformanceTests` (see `src/modules/awake/Awake.PerformanceTests/README.md` for the method).");
            text.AppendLine("Every number is the median of the samples of one metric; lower is better for all of them.");
            if (comparing)
            {
                text.AppendLine("The first build listed is the baseline. \"Change\" compares medians; it reads \"no measurable change\" when a");
                text.AppendLine("Mann-Whitney U test cannot tell the two sets of samples apart (p >= " + SignificanceLevel.ToString("0.00", CultureInfo.InvariantCulture) + "), and \"too few samples\" when");
                text.AppendLine("there are not enough of them for that test to tell anything. Values that were the same in every sample are");
                text.AppendLine("compared as they are.");
            }

            text.AppendLine();
            AppendBuilds(text, runs);
            AppendEnvironment(text, runs);

            if (comparing)
            {
                AppendHeadline(text, runs);
            }

            foreach (KeyValuePair<string, string> entry in ScenarioRunner.Catalog)
            {
                AppendScenario(text, runs, entry.Key);
            }

            AppendFailures(text, runs);
            return text.ToString();
        }

        private static void AppendBuilds(StringBuilder text, IReadOnlyList<BenchmarkRun> runs)
        {
            string[] rows = { "target", "target runtime", "target file version", "target size", "target contents", "measured", "cold start" };
            text.AppendLine("## Builds measured");
            text.AppendLine();
            text.Append("| |");
            foreach (BenchmarkRun run in runs)
            {
                text.Append(' ').Append(run.Label).Append(" |");
            }

            text.AppendLine();
            text.Append("|---|");
            foreach (BenchmarkRun unused in runs)
            {
                text.Append("---|");
            }

            text.AppendLine();
            foreach (string row in rows)
            {
                bool any = row == "measured";
                foreach (BenchmarkRun run in runs)
                {
                    any |= run.GetEnvironment(row) is not null;
                }

                if (!any)
                {
                    // Results of a harness that did not note this yet.
                    continue;
                }

                text.Append("| ").Append(Capitalize(row)).Append(" |");
                foreach (BenchmarkRun run in runs)
                {
                    string value = row == "measured" ? run.Timestamp.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture) : run.GetEnvironment(row) ?? string.Empty;
                    text.Append(' ').Append(Escape(value)).Append(" |");
                }

                text.AppendLine();
            }

            text.AppendLine();
        }

        private static void AppendEnvironment(StringBuilder text, IReadOnlyList<BenchmarkRun> runs)
        {
            string[] rows = { "os", "cpu", "logical processors", "memory", "virtual machine", "antivirus real-time protection", "elevated", "rounds", "iterations", "idle observation" };
            text.AppendLine("## Test machine");
            text.AppendLine();
            text.AppendLine("| | |");
            text.AppendLine("|---|---|");
            foreach (string row in rows)
            {
                string value = runs[0].GetEnvironment(row) ?? string.Empty;
                bool same = true;
                bool any = false;
                foreach (BenchmarkRun run in runs)
                {
                    same &= (run.GetEnvironment(row) ?? string.Empty) == value;
                    any |= run.GetEnvironment(row) is not null;
                }

                if (!any)
                {
                    // Not every way of measuring has something to say here.
                    continue;
                }

                if (!same)
                {
                    List<string> values = new List<string>();
                    foreach (BenchmarkRun run in runs)
                    {
                        values.Add(run.Label + ": " + (run.GetEnvironment(row) ?? "?"));
                    }

                    value = "**differs** (" + string.Join("; ", values) + ")";
                }

                text.Append("| ").Append(Capitalize(row)).Append(" | ").Append(Escape(value)).AppendLine(" |");
            }

            text.AppendLine();
        }

        private static void AppendHeadline(StringBuilder text, IReadOnlyList<BenchmarkRun> runs)
        {
            text.AppendLine("## Headline");
            text.AppendLine();
            AppendTableHeader(text, runs, "What");
            foreach (string line in _headline)
            {
                string[] parts = line.Split('|');
                AppendMetricRow(text, runs, parts[0], parts[1], parts[2]);
            }

            text.AppendLine();
        }

        private static void AppendScenario(StringBuilder text, IReadOnlyList<BenchmarkRun> runs, string scenarioId)
        {
            ScenarioResult? first = null;
            foreach (BenchmarkRun run in runs)
            {
                first ??= run.FindScenario(scenarioId);
            }

            if (first is null)
            {
                return;
            }

            text.Append("## ").Append(first.Title).Append(" (`").Append(scenarioId).AppendLine("`)");
            text.AppendLine();
            text.AppendLine(first.Description);
            text.AppendLine();

            // The union of the metrics all runs recorded, in the order they were first seen.
            List<string> metricIds = new List<string>();
            foreach (BenchmarkRun run in runs)
            {
                ScenarioResult? scenario = run.FindScenario(scenarioId);
                if (scenario is null)
                {
                    continue;
                }

                foreach (MetricSeries series in scenario.Metrics)
                {
                    if (!metricIds.Contains(series.Id))
                    {
                        metricIds.Add(series.Id);
                    }
                }
            }

            if (runs.Count > 1)
            {
                AppendTableHeader(text, runs, "Metric");
                foreach (string metricId in metricIds)
                {
                    AppendMetricRow(text, runs, scenarioId, metricId, null);
                }
            }
            else
            {
                text.AppendLine("| Metric | Median | Mean | Min | p95 | Max | Std dev | n |");
                text.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
                foreach (string metricId in metricIds)
                {
                    MetricDefinition definition = Metrics.Get(metricId);
                    Summary? summary = Summary.Of(first.Find(metricId)!.Samples);
                    if (summary is null)
                    {
                        continue;
                    }

                    text.Append("| ").Append(definition.Title).Append(" (").Append(definition.Unit).Append(") | ")
                        .Append(Format(summary.Median, definition)).Append(" | ")
                        .Append(Format(summary.Mean, definition)).Append(" | ")
                        .Append(Format(summary.Minimum, definition)).Append(" | ")
                        .Append(Format(summary.Percentile95, definition)).Append(" | ")
                        .Append(Format(summary.Maximum, definition)).Append(" | ")
                        .Append(Format(summary.StandardDeviation, definition)).Append(" | ")
                        .Append(summary.Count.ToString(CultureInfo.InvariantCulture)).AppendLine(" |");
                }
            }

            text.AppendLine();
            AppendFacts(text, runs, scenarioId);
        }

        private static void AppendTableHeader(StringBuilder text, IReadOnlyList<BenchmarkRun> runs, string firstColumn)
        {
            text.Append("| ").Append(firstColumn).Append(" |");
            foreach (BenchmarkRun run in runs)
            {
                text.Append(' ').Append(run.Label).Append(" |");
            }

            for (int i = 1; i < runs.Count; i++)
            {
                text.Append(" Change (").Append(runs[i].Label).Append(") |");
            }

            text.AppendLine();
            text.Append("|---|");
            for (int i = 0; i < (runs.Count * 2) - 1; i++)
            {
                text.Append("---:|");
            }

            text.AppendLine();
        }

        private static void AppendMetricRow(StringBuilder text, IReadOnlyList<BenchmarkRun> runs, string scenarioId, string metricId, string? title)
        {
            MetricDefinition definition = Metrics.Get(metricId);
            MetricSeries?[] series = new MetricSeries?[runs.Count];
            bool any = false;
            for (int i = 0; i < runs.Count; i++)
            {
                series[i] = runs[i].FindScenario(scenarioId)?.Find(metricId);
                any |= series[i] is not null;
            }

            if (!any)
            {
                return;
            }

            text.Append("| ").Append(title ?? definition.Title);
            if (title is null && definition.Unit.Length > 0)
            {
                text.Append(" (").Append(definition.Unit).Append(')');
            }

            text.Append(" |");
            foreach (MetricSeries? one in series)
            {
                Summary? summary = one is null ? null : Summary.Of(one.Samples);
                text.Append(' ').Append(summary is null ? "n/a" : Format(summary.Median, definition) + (title is null ? string.Empty : " " + definition.Unit)).Append(" |");
            }

            for (int i = 1; i < runs.Count; i++)
            {
                text.Append(' ').Append(DescribeChange(series[0], series[i]));

                // Builds that were not measured equally often did not see the same machine.
                int before = series[0]?.Samples.Count ?? 0;
                int after = series[i]?.Samples.Count ?? 0;
                if (before > 0 && after > 0 && before != after)
                {
                    text.Append(" (").Append(after.ToString(CultureInfo.InvariantCulture)).Append(after == 1 ? " sample against " : " samples against ").Append(before.ToString(CultureInfo.InvariantCulture)).Append(')');
                }

                text.Append(" |");
            }

            text.AppendLine();
        }

        private static string DescribeChange(MetricSeries? baseline, MetricSeries? candidate)
        {
            Summary? before = baseline is null ? null : Summary.Of(baseline.Samples);
            Summary? after = candidate is null ? null : Summary.Of(candidate.Samples);
            if (before is null || after is null)
            {
                return "n/a";
            }

            if (before.Median == after.Median)
            {
                return "same";
            }

            // A value that came out the same in every sample, on both sides, is not a matter of
            // chance: thread counts, files mapped. Everything else has to pass the test.
            bool constant = before.Count >= 2 && after.Count >= 2 && before.Minimum == before.Maximum && after.Minimum == after.Maximum;
            if (!constant)
            {
                if (!MannWhitney.CanTell(before.Count, after.Count, SignificanceLevel))
                {
                    return "too few samples";
                }

                if (MannWhitney.PValue(baseline!.Samples, candidate!.Samples) >= SignificanceLevel)
                {
                    return "no measurable change";
                }
            }

            // There is no saying how many times lower nothing is.
            if (before.Median > 0 && after.Median == 0)
            {
                return "**down to 0** (-100%)";
            }

            if (before.Median <= 0 || after.Median <= 0)
            {
                return (after.Median - before.Median).ToString("+0.##;-0.##", CultureInfo.InvariantCulture);
            }

            double percent = (after.Median - before.Median) / before.Median * 100.0;
            if (after.Median < before.Median)
            {
                double factor = before.Median / after.Median;
                return "**" + FormatFactor(factor) + "x lower** (" + percent.ToString("0.#", CultureInfo.InvariantCulture) + "%)";
            }

            return FormatFactor(after.Median / before.Median) + "x higher (+" + percent.ToString("0.#", CultureInfo.InvariantCulture) + "%)";
        }

        private static void AppendFacts(StringBuilder text, IReadOnlyList<BenchmarkRun> runs, string scenarioId)
        {
            List<string> names = new List<string>();
            foreach (BenchmarkRun run in runs)
            {
                ScenarioResult? scenario = run.FindScenario(scenarioId);
                if (scenario is null)
                {
                    continue;
                }

                foreach (KeyValuePair<string, string> fact in scenario.Facts)
                {
                    if (!names.Contains(fact.Key))
                    {
                        names.Add(fact.Key);
                    }
                }
            }

            foreach (string name in names)
            {
                if (name == "output")
                {
                    // Long text: shown once, and only compared through its hash.
                    continue;
                }

                text.Append("- ").Append(Capitalize(name)).Append(": ");
                List<string> values = new List<string>();
                foreach (BenchmarkRun run in runs)
                {
                    string? value = null;
                    ScenarioResult? scenario = run.FindScenario(scenarioId);
                    if (scenario is not null)
                    {
                        foreach (KeyValuePair<string, string> fact in scenario.Facts)
                        {
                            if (fact.Key == name)
                            {
                                value = fact.Value;
                            }
                        }
                    }

                    values.Add((runs.Count > 1 ? run.Label + ": " : string.Empty) + "`" + (value ?? "n/a") + "`");
                }

                text.AppendLine(string.Join("; ", values));
            }

            if (names.Count > 0)
            {
                text.AppendLine();
            }
        }

        private static void AppendFailures(StringBuilder text, IReadOnlyList<BenchmarkRun> runs)
        {
            bool header = false;
            foreach (BenchmarkRun run in runs)
            {
                foreach (ScenarioResult scenario in run.Scenarios)
                {
                    foreach (string failure in scenario.Failures)
                    {
                        if (!header)
                        {
                            text.AppendLine("## Failures");
                            text.AppendLine();
                            text.AppendLine("These measurements could not be taken; the affected scenarios have fewer samples than requested.");
                            text.AppendLine();
                            header = true;
                        }

                        text.Append("- ").Append(run.Label).Append(", `").Append(scenario.Id).Append("`: ").AppendLine(failure);
                    }
                }
            }
        }

        private static string Format(double value, MetricDefinition definition)
        {
            return value.ToString("N" + definition.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static string FormatFactor(double factor)
        {
            return factor >= 10 ? factor.ToString("0", CultureInfo.InvariantCulture) : factor.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string Capitalize(string value)
        {
            return value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value.Substring(1);
        }

        private static string Escape(string value)
        {
            return value.Replace("|", "\\|", StringComparison.Ordinal);
        }
    }
}
