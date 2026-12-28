// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Everything one invocation of the harness measured for one build of Awake.
    /// </summary>
    internal sealed class BenchmarkRun
    {
        internal const int SchemaVersion = 1;

        // What need not be the same for every part of a comparison that was measured in more
        // than one go.
        private static readonly string[] _factsOfEachPart = { "os", "cpu", "logical processors", "memory", "virtual machine", "antivirus real-time protection", "elevated", "go" };

        internal string Label { get; set; } = string.Empty;

        internal DateTimeOffset Timestamp { get; set; }

        /// <summary>Gets facts about the machine and the build that was measured.</summary>
        internal List<KeyValuePair<string, string>> Environment { get; } = new List<KeyValuePair<string, string>>();

        internal List<ScenarioResult> Scenarios { get; } = new List<ScenarioResult>();

        internal ScenarioResult? FindScenario(string id)
        {
            foreach (ScenarioResult scenario in Scenarios)
            {
                if (scenario.Id == id)
                {
                    return scenario;
                }
            }

            return null;
        }

        internal string? GetEnvironment(string name)
        {
            foreach (KeyValuePair<string, string> entry in Environment)
            {
                if (entry.Key == name)
                {
                    return entry.Value;
                }
            }

            return null;
        }

        internal void SetEnvironment(string name, string value)
        {
            for (int i = 0; i < Environment.Count; i++)
            {
                if (Environment[i].Key == name)
                {
                    Environment[i] = new KeyValuePair<string, string>(name, value);
                    return;
                }
            }

            Environment.Add(new KeyValuePair<string, string>(name, value));
        }

        /// <summary>
        /// Puts what several invocations measured for one build together: the samples of a metric
        /// one after the other, what went wrong likewise, and an observation that was not the same
        /// every time with all that was observed. The build is described as the first invocation
        /// found it, and so is the machine, except where a later one found it different: then
        /// with all that was found.
        /// </summary>
        internal static BenchmarkRun Pool(IReadOnlyList<BenchmarkRun> parts)
        {
            BenchmarkRun pooled = new BenchmarkRun { Label = parts[0].Label, Timestamp = parts[0].Timestamp };
            pooled.Environment.AddRange(parts[0].Environment);
            foreach (string name in _factsOfEachPart)
            {
                List<string> found = new List<string>();
                foreach (BenchmarkRun part in parts)
                {
                    string? value = part.GetEnvironment(name);
                    if (value is not null && !found.Contains(value))
                    {
                        found.Add(value);
                    }
                }

                if (found.Count > 1)
                {
                    pooled.SetEnvironment(name, string.Join(" | ", found));
                }
            }

            foreach (BenchmarkRun part in parts)
            {
                foreach (ScenarioResult scenario in part.Scenarios)
                {
                    ScenarioResult? into = pooled.FindScenario(scenario.Id);
                    if (into is null)
                    {
                        into = new ScenarioResult(scenario.Id, scenario.Title, scenario.Description);
                        pooled.Scenarios.Add(into);
                    }
                    else if (into.Description.Length == 0)
                    {
                        // A scenario that stopped before it could say what it does.
                        into.Description = scenario.Description;
                    }

                    foreach (MetricSeries series in scenario.Metrics)
                    {
                        foreach (double sample in series.Samples)
                        {
                            into.Add(series.Id, sample);
                        }
                    }

                    foreach (KeyValuePair<string, string> fact in scenario.Facts)
                    {
                        into.AddObservation(fact.Key, fact.Value);
                    }

                    into.Failures.AddRange(scenario.Failures);
                }
            }

            return pooled;
        }

        internal void Save(string path)
        {
            using FileStream file = File.Create(path);
            using Utf8JsonWriter writer = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteNumber("schema", SchemaVersion);
            writer.WriteString("label", Label);
            writer.WriteString("timestamp", Timestamp);
            writer.WriteStartObject("environment");
            foreach (KeyValuePair<string, string> entry in Environment)
            {
                writer.WriteString(entry.Key, entry.Value);
            }

            writer.WriteEndObject();
            writer.WriteStartArray("scenarios");
            foreach (ScenarioResult scenario in Scenarios)
            {
                writer.WriteStartObject();
                writer.WriteString("id", scenario.Id);
                writer.WriteString("title", scenario.Title);
                writer.WriteString("description", scenario.Description);
                writer.WriteStartObject("metrics");
                foreach (MetricSeries series in scenario.Metrics)
                {
                    writer.WriteStartArray(series.Id);
                    foreach (double sample in series.Samples)
                    {
                        writer.WriteRawValue(sample.ToString("0.####", CultureInfo.InvariantCulture));
                    }

                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
                writer.WriteStartObject("facts");
                foreach (KeyValuePair<string, string> fact in scenario.Facts)
                {
                    writer.WriteString(fact.Key, fact.Value);
                }

                writer.WriteEndObject();
                writer.WriteStartArray("failures");
                foreach (string failure in scenario.Failures)
                {
                    writer.WriteStringValue(failure);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        internal static BenchmarkRun Load(string path)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            int schema = root.GetProperty("schema").GetInt32();
            if (schema != SchemaVersion)
            {
                throw new InvalidDataException(path + " has result schema " + schema + "; this build reads schema " + SchemaVersion + ".");
            }

            BenchmarkRun run = new BenchmarkRun
            {
                Label = root.GetProperty("label").GetString() ?? string.Empty,
                Timestamp = root.GetProperty("timestamp").GetDateTimeOffset(),
            };

            foreach (JsonProperty entry in root.GetProperty("environment").EnumerateObject())
            {
                run.Environment.Add(new KeyValuePair<string, string>(entry.Name, entry.Value.GetString() ?? string.Empty));
            }

            foreach (JsonElement element in root.GetProperty("scenarios").EnumerateArray())
            {
                ScenarioResult scenario = new ScenarioResult(
                    element.GetProperty("id").GetString() ?? string.Empty,
                    element.GetProperty("title").GetString() ?? string.Empty,
                    element.GetProperty("description").GetString() ?? string.Empty);

                foreach (JsonProperty metric in element.GetProperty("metrics").EnumerateObject())
                {
                    foreach (JsonElement sample in metric.Value.EnumerateArray())
                    {
                        scenario.Add(metric.Name, sample.GetDouble());
                    }
                }

                foreach (JsonProperty fact in element.GetProperty("facts").EnumerateObject())
                {
                    scenario.Facts.Add(new KeyValuePair<string, string>(fact.Name, fact.Value.GetString() ?? string.Empty));
                }

                foreach (JsonElement failure in element.GetProperty("failures").EnumerateArray())
                {
                    scenario.Failures.Add(failure.GetString() ?? string.Empty);
                }

                run.Scenarios.Add(scenario);
            }

            return run;
        }
    }
}
