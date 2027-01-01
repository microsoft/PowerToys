// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    internal sealed class RunOptions
    {
        internal string TargetExecutable { get; set; } = string.Empty;

        internal string Label { get; set; } = "awake";

        internal string OutputPath { get; set; } = string.Empty;

        /// <summary>Gets or sets the number of measured launches per startup scenario.</summary>
        internal int Iterations { get; set; } = 20;

        /// <summary>Gets or sets the number of unmeasured launches before each scenario.</summary>
        internal int WarmupIterations { get; set; } = 2;

        /// <summary>Gets or sets how long after launch the steady-state footprint is sampled.</summary>
        internal int SteadyDelaySeconds { get; set; } = 30;

        /// <summary>Gets or sets the length of one idle observation window.</summary>
        internal int IdleSeconds { get; set; } = 30;

        /// <summary>
        /// Gets or sets the number of launches per mode, each with one idle observation window. Six is
        /// what the comparison needs to tell two builds apart when one sample falls out of line.
        /// </summary>
        internal int IdleRuns { get; set; } = 6;

        /// <summary>Gets or sets the number of repetitions of each latency measurement.</summary>
        internal int LatencyIterations { get; set; } = 20;

        /// <summary>Gets or sets a value indicating whether file caches are emptied before every launch.</summary>
        internal bool Cold { get; set; }

        internal string WindowClass { get; set; } = "Awake.MessageWindow";

        internal uint TrayIconId { get; set; } = 1000;

        /// <summary>Gets the scenario IDs to run; empty means all.</summary>
        internal List<string> Only { get; } = new List<string>();

        /// <summary>
        /// Gets or sets what tells the turns of one comparison from those of any other. Empty
        /// when a build is measured by itself.
        /// </summary>
        internal string Comparison { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets which go at its comparison a turn belongs to: 1, and one more every time
        /// a comparison that was cut short is continued.
        /// </summary>
        internal int Go { get; set; } = 1;
    }
}
