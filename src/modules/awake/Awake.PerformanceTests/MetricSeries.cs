// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The samples of one metric in one scenario.
    /// </summary>
    internal sealed class MetricSeries
    {
        internal MetricSeries(string id)
        {
            Id = id;
        }

        internal string Id { get; }

        internal List<double> Samples { get; } = new List<double>();
    }
}
