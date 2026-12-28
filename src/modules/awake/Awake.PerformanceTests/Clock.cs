// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Wall-clock helpers. All timestamps are <see cref="Stopwatch"/> ticks (QueryPerformanceCounter).
    /// </summary>
    internal static class Clock
    {
        internal static long Now => Stopwatch.GetTimestamp();

        internal static double MillisecondsBetween(long start, long end)
        {
            return (end - start) * 1000.0 / Stopwatch.Frequency;
        }

        internal static double MillisecondsSince(long start)
        {
            return MillisecondsBetween(start, Stopwatch.GetTimestamp());
        }

        /// <summary>
        /// Lets a fraction of a millisecond pass, which no timer of the system can do. The thread
        /// stays on its processor and asks the system for nothing meanwhile, so it is in nobody's way.
        /// </summary>
        internal static void Spin(double milliseconds)
        {
            long until = Stopwatch.GetTimestamp() + (long)(milliseconds * Stopwatch.Frequency / 1000.0);
            while (Stopwatch.GetTimestamp() < until)
            {
                Thread.SpinWait(4);
            }
        }
    }
}
