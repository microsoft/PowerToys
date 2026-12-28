// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Summary of a set of samples. The median is the headline number: startup times have a long
    /// right tail (antivirus, scheduling), which drags the mean but not the median.
    /// </summary>
    internal sealed class Summary
    {
        private Summary()
        {
        }

        internal int Count { get; private set; }

        internal double Median { get; private set; }

        internal double Mean { get; private set; }

        internal double Minimum { get; private set; }

        internal double Maximum { get; private set; }

        internal double Percentile95 { get; private set; }

        internal double StandardDeviation { get; private set; }

        internal static Summary? Of(IReadOnlyList<double> samples)
        {
            if (samples.Count == 0)
            {
                return null;
            }

            double[] sorted = new double[samples.Count];
            for (int i = 0; i < sorted.Length; i++)
            {
                sorted[i] = samples[i];
            }

            Array.Sort(sorted);

            double sum = 0;
            foreach (double value in sorted)
            {
                sum += value;
            }

            double mean = sum / sorted.Length;
            double squares = 0;
            foreach (double value in sorted)
            {
                squares += (value - mean) * (value - mean);
            }

            return new Summary
            {
                Count = sorted.Length,
                Median = ValueAt(sorted, 0.5),
                Mean = mean,
                Minimum = sorted[0],
                Maximum = sorted[sorted.Length - 1],
                Percentile95 = ValueAt(sorted, 0.95),
                StandardDeviation = sorted.Length > 1 ? Math.Sqrt(squares / (sorted.Length - 1)) : 0,
            };
        }

        /// <summary>Linear interpolation between closest ranks.</summary>
        private static double ValueAt(double[] sorted, double fraction)
        {
            double position = fraction * (sorted.Length - 1);
            int lower = (int)Math.Floor(position);
            int upper = Math.Min(lower + 1, sorted.Length - 1);
            return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
        }
    }
}
