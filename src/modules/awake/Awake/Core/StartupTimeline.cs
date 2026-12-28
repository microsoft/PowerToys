// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Text;

using Awake.Core.Native;

namespace Awake.Core
{
    /// <summary>
    /// Keeps the time of Awake's own startup.
    /// </summary>
    /// <remarks>
    /// Marking a phase reads the performance counter and stores a number. Once Awake is up, the
    /// times are written to the log as a single line, which says how long the process took to
    /// get to Awake's code and how long each phase took after that. A slow start on somebody's
    /// machine can then be read out of their log, and a change that makes starting slower shows
    /// up in the numbers.
    /// </remarks>
    internal static unsafe class StartupTimeline
    {
        private static readonly long[] _marks = new long[(int)StartupPhase.Count];

        internal static void Mark(StartupPhase phase)
        {
            _marks[(int)phase] = Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Describes the startup in one line of text.
        /// </summary>
        internal static string Describe()
        {
            long now = Stopwatch.GetTimestamp();
            double ticksPerMillisecond = Stopwatch.Frequency / 1000.0;

            // The time the process has existed, minus the time since a phase was reached, is the
            // time at which that phase was reached, counted from the creation of the process.
            long creationTime;
            long exitTime;
            long kernelTime;
            long userTime;
            long currentTime;
            double sinceCreation = -1;
            if (Bridge.GetProcessTimes(Bridge.GetCurrentProcess(), &creationTime, &exitTime, &kernelTime, &userTime) != 0)
            {
                Bridge.GetSystemTimePreciseAsFileTime(&currentTime);
                sinceCreation = (currentTime - creationTime) / 10000.0;
            }

            StringBuilder text = new("Startup took ", 320);
            long main = _marks[(int)StartupPhase.Main];
            long ready = _marks[(int)StartupPhase.Ready];
            double mainAt = sinceCreation < 0 ? 0 : sinceCreation - ((now - main) / ticksPerMillisecond);

            AppendMilliseconds(text, mainAt + ((ready - main) / ticksPerMillisecond));
            text.Append(" ms from process creation until ready: ");

            if (sinceCreation >= 0)
            {
                text.Append("runtime ");
                AppendMilliseconds(text, mainAt);
                text.Append(", ");
            }

            long previous = main;
            for (int i = (int)StartupPhase.Main + 1; i < (int)StartupPhase.Count; i++)
            {
                long mark = _marks[i];
                if (mark == 0)
                {
                    continue;
                }

                text.Append(GetName((StartupPhase)i)).Append(' ');
                AppendMilliseconds(text, (mark - previous) / ticksPerMillisecond);
                text.Append(i == (int)StartupPhase.Ready ? "." : ", ");
                previous = mark;
            }

            return text.ToString();
        }

        private static string GetName(StartupPhase phase)
        {
            return phase switch
            {
                StartupPhase.Arguments => "arguments",
                StartupPhase.Checks => "checks",
                StartupPhase.Configuration => "configuration",
                StartupPhase.KeepAwake => "keep-awake",
                StartupPhase.Window => "window",
                StartupPhase.TrayIcon => "tray icon",
                StartupPhase.Ready => "waits",
                _ => "main",
            };
        }

        // One decimal, with a period, whatever the regional settings are.
        private static void AppendMilliseconds(StringBuilder text, double milliseconds)
        {
            long tenths = (long)((milliseconds * 10) + 0.5);
            if (tenths < 0)
            {
                tenths = 0;
            }

            text.Append(tenths / 10).Append('.').Append((char)('0' + (int)(tenths % 10)));
        }
    }
}
