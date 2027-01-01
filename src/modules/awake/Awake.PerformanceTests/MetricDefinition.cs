// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Describes one kind of measurement. Lower is better for every metric the harness reports.
    /// </summary>
    internal sealed class MetricDefinition
    {
        internal MetricDefinition(string id, string title, string unit, int decimals)
        {
            Id = id;
            Title = title;
            Unit = unit;
            Decimals = decimals;
        }

        internal string Id { get; }

        internal string Title { get; }

        internal string Unit { get; }

        internal int Decimals { get; }
    }
}
