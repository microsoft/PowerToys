// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Converts CPU cycle counts (QueryProcessCycleTime) to milliseconds of CPU time.
    /// GetProcessTimes is sampled at the clock tick (15.6 ms), far too coarse for a process that
    /// starts in a few milliseconds; cycle time is charged at every context switch.
    /// </summary>
    internal static unsafe class CpuClock
    {
        private static double _cyclesPerMillisecond;

        /// <summary>
        /// Gets the number of cycles that the cycle counter advances per millisecond of CPU time.
        /// </summary>
        internal static double CyclesPerMillisecond
        {
            get
            {
                if (_cyclesPerMillisecond == 0)
                {
                    _cyclesPerMillisecond = Calibrate();
                }

                return _cyclesPerMillisecond;
            }
        }

        internal static double CyclesToMilliseconds(ulong cycles)
        {
            return cycles / CyclesPerMillisecond;
        }

        private static double Calibrate()
        {
            // Spin this thread and compare its cycle count with wall time. Being preempted only ever
            // lowers the ratio, so the highest of a few short runs is the best estimate.
            double best = 0;
            nint thread = Native.GetCurrentThread();
            for (int run = 0; run < 5; run++)
            {
                ulong startCycles;
                ulong endCycles;
                if (!Native.QueryThreadCycleTime(thread, &startCycles))
                {
                    break;
                }

                long start = Clock.Now;
                while (Clock.MillisecondsSince(start) < 20)
                {
                    Thread.SpinWait(100);
                }

                _ = Native.QueryThreadCycleTime(thread, &endCycles);
                double elapsed = Clock.MillisecondsSince(start);
                best = Math.Max(best, (endCycles - startCycles) / elapsed);
            }

            // Fall back to a nominal 3 GHz if the counter is unavailable; results are then approximate.
            return best > 0 ? best : 3_000_000.0;
        }
    }
}
