// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    /// <summary>
    /// How a process came to rest after starting.
    /// </summary>
    internal struct SettleResult
    {
        /// <summary>Milliseconds after launch at which the process last did measurable work.</summary>
        public double SettledMs;

        public bool Settled;

        /// <summary>Counters read once the process was quiet.</summary>
        public CounterSample Counters;
    }
}
