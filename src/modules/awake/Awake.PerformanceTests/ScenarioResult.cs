// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    internal sealed class ScenarioResult
    {
        // What was observed under a name, each different observation once.
        private readonly Dictionary<string, List<string>> _observations = new Dictionary<string, List<string>>();

        internal ScenarioResult(string id, string title, string description)
        {
            Id = id;
            Title = title;
            Description = description;
        }

        internal string Id { get; }

        internal string Title { get; }

        internal string Description { get; set; }

        internal List<MetricSeries> Metrics { get; } = new List<MetricSeries>();

        /// <summary>Gets observations that are not numbers, such as an exit code or a help text.</summary>
        internal List<KeyValuePair<string, string>> Facts { get; } = new List<KeyValuePair<string, string>>();

        /// <summary>Gets what went wrong; a scenario with failures has incomplete data.</summary>
        internal List<string> Failures { get; } = new List<string>();

        internal void Add(string metricId, double value)
        {
            MetricSeries? series = Find(metricId);
            if (series is null)
            {
                series = new MetricSeries(metricId);
                Metrics.Add(series);
            }

            series.Samples.Add(value);
        }

        internal MetricSeries? Find(string metricId)
        {
            foreach (MetricSeries series in Metrics)
            {
                if (series.Id == metricId)
                {
                    return series;
                }
            }

            return null;
        }

        /// <summary>
        /// Adds an observation that may have been made before. One that is the same as before is
        /// kept once; another one is put beside what was observed before.
        /// </summary>
        internal void AddObservation(string name, string value)
        {
            if (!_observations.TryGetValue(name, out List<string>? values))
            {
                values = new List<string>();
                _observations.Add(name, values);
            }

            if (!values.Contains(value))
            {
                values.Add(value);
                SetFact(name, string.Join(" | ", values));
            }
        }

        internal void SetFact(string name, string value)
        {
            for (int i = 0; i < Facts.Count; i++)
            {
                if (Facts[i].Key == name)
                {
                    Facts[i] = new KeyValuePair<string, string>(name, value);
                    return;
                }
            }

            Facts.Add(new KeyValuePair<string, string>(name, value));
        }
    }
}
