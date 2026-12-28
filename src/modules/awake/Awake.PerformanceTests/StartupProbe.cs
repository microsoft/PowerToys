// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Threading;

namespace Awake.PerformanceTests
{
    internal static class StartupProbe
    {
        // A harness that asks without pause is in the way of what it measures: looking through the
        // windows on the desktop holds up whoever is creating one, and every question about the
        // tray icon lands on the thread of the shell that has to add it. So each question is asked
        // only as often as its answer is worth.

        /// <summary>How often the exit event and the execution state are looked at.</summary>
        private const double PollIntervalMs = 0.1;

        /// <summary>How often the windows on the desktop are looked through for the target's.</summary>
        private const double WindowProbeIntervalMs = 0.5;

        /// <summary>How long the shell is left alone after it was asked about the tray icon.</summary>
        private const double TrayProbeIntervalMs = 1;

        /// <summary>
        /// Polls until the target has a tray window, a registered tray icon and its exit event and,
        /// when <paramref name="expectedState"/> is not 0, until the kernel honors that execution state.
        /// </summary>
        internal static StartupTimes WaitUntilReady(TargetProcess target, string windowClass, uint iconId, uint expectedState, int timeoutMs)
        {
            StartupTimes times = default;
            long start = target.LaunchTimestamp;
            long nextWindowProbe = 0;
            long nextTrayProbe = 0;
            bool hasWindow = false;
            bool hasTray = false;
            bool isAwake = expectedState == 0;
            int idleSpins = 0;

            // An event that was there before the launch belongs to someone else and says nothing
            // about the target.
            bool hasExitEvent = target.ExitEventExistedBefore;
            times.ExitEventMs = double.NaN;

            while (true)
            {
                if (!hasExitEvent && TargetProcess.ExitEventExists())
                {
                    times.ExitEventMs = Clock.MillisecondsSince(start);
                    hasExitEvent = true;
                }

                if (!isAwake && (TargetProcess.ReadSystemExecutionState() & expectedState) == expectedState)
                {
                    times.AwakeMs = Clock.MillisecondsSince(start);
                    isAwake = true;
                }

                if (!hasWindow && Clock.Now >= nextWindowProbe)
                {
                    times.Window = target.FindWindow(windowClass);
                    if (times.Window != 0)
                    {
                        times.WindowMs = Clock.MillisecondsSince(start);
                        hasWindow = true;
                    }
                    else
                    {
                        nextWindowProbe = Clock.Now + (long)(WindowProbeIntervalMs * Stopwatch.Frequency / 1000.0);
                    }
                }

                if (hasWindow && !hasTray && Clock.Now >= nextTrayProbe)
                {
                    if (TargetProcess.IsTrayIconRegistered(times.Window, iconId))
                    {
                        times.TrayMs = Clock.MillisecondsSince(start);
                        hasTray = true;
                    }
                    else
                    {
                        // Counted from the answer, so that the shell has the time in between to itself.
                        nextTrayProbe = Clock.Now + (long)(TrayProbeIntervalMs * Stopwatch.Frequency / 1000.0);
                    }
                }

                if (hasWindow && hasTray && isAwake && hasExitEvent)
                {
                    times.Succeeded = true;
                    return times;
                }

                double elapsed = Clock.MillisecondsSince(start);
                if (elapsed > timeoutMs)
                {
                    times.Failure = "not ready after " + timeoutMs + " ms (window=" + hasWindow + ", tray=" + hasTray + ", awake=" + isAwake + ", exit event=" + hasExitEvent + ")";
                    return times;
                }

                if ((++idleSpins & 0xFF) == 0 && target.HasExited)
                {
                    times.Failure = "exited during startup with code " + target.ExitCode;
                    return times;
                }

                // Look ten thousand times a second for the first seconds (startup is short and
                // resolution matters), then stop keeping a core busy for a target that is clearly stuck.
                if (elapsed < 5000)
                {
                    Clock.Spin(PollIntervalMs);
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        }

        /// <summary>
        /// Waits until the target stops consuming CPU and reports when it last did.
        /// </summary>
        /// <param name="target">The process to watch.</param>
        /// <param name="sleeper">The timer to pace sampling with.</param>
        /// <param name="quietMs">How long the process must stay idle to count as settled.</param>
        /// <param name="timeoutMs">When to give up, measured from launch.</param>
        internal static unsafe SettleResult WaitUntilQuiet(TargetProcess target, PreciseSleeper sleeper, double quietMs, double timeoutMs)
        {
            // Less than this many cycles in a 10 ms sample is "nothing": an idle process gets exactly 0.
            const ulong ActiveThresholdCycles = 30_000;
            const double SampleMs = 10;

            SettleResult result = default;
            ulong lastCycles;
            _ = Native.QueryProcessCycleTime(target.Handle, &lastCycles);
            long lastActive = Clock.Now;

            while (true)
            {
                sleeper.Sleep(SampleMs);
                ulong cycles;
                long now = Clock.Now;
                if (!Native.QueryProcessCycleTime(target.Handle, &cycles) || target.HasExited)
                {
                    break;
                }

                if (cycles - lastCycles > ActiveThresholdCycles)
                {
                    lastActive = now;
                }

                lastCycles = cycles;
                if (Clock.MillisecondsBetween(lastActive, now) >= quietMs)
                {
                    result.Settled = true;
                    break;
                }

                if (Clock.MillisecondsBetween(target.LaunchTimestamp, now) > timeoutMs)
                {
                    break;
                }
            }

            result.SettledMs = Clock.MillisecondsBetween(target.LaunchTimestamp, lastActive);
            result.Counters = CounterSample.Capture(target.Handle);
            return result;
        }
    }
}
