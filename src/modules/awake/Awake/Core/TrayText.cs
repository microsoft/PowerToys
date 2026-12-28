// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

namespace Awake.Core
{
    /// <summary>
    /// Puts together the text of the tray tooltip. The localized parts are passed in, which
    /// keeps this free of anything but text and lets unit tests pin the formats down.
    /// </summary>
    internal static class TrayText
    {
        internal static string Indefinite(string indefiniteText, string displayText, string screenStateText, uint processId)
        {
            string text = Constants.FullAppName + "\n" + indefiniteText + "\n" + displayText + ": " + screenStateText;
            return processId == 0 ? text : text + "\nPID: " + processId;
        }

        internal static string Passive(string offText)
        {
            return Constants.FullAppName + "\n" + offText;
        }

        internal static string Expirable(string untilText, DateTimeOffset expireAt, CultureInfo culture, string displayText, string screenStateText)
        {
            return Constants.FullAppName + "\n" + untilText + " " + expireAt.ToString("M", culture) + ", " + expireAt.ToString("t", culture) + "\n" + displayText + ": " + screenStateText;
        }

        internal static string Timed(string timedText, string displayText, string screenStateText)
        {
            return Constants.FullAppName + "\n" + timedText + "\n" + displayText + ": " + screenStateText;
        }

        internal static string TimedRemaining(long remainingSeconds, string remainingText, string displayText, string screenStateText)
        {
            return Constants.FullAppName + "\n" + FormatRemaining(remainingSeconds) + " " + remainingText + "\n" + displayText + ": " + screenStateText;
        }

        /// <summary>
        /// Formats a duration as H:MM:SS, or as M:SS when it is shorter than an hour.
        /// </summary>
        internal static string FormatRemaining(long totalSeconds)
        {
            if (totalSeconds < 0)
            {
                totalSeconds = 0;
            }

            long hours = totalSeconds / 3600;
            int minutes = (int)((totalSeconds / 60) % 60);
            int seconds = (int)(totalSeconds % 60);

            Span<char> buffer = stackalloc char[32];
            int position = buffer.Length;

            buffer[--position] = (char)('0' + (seconds % 10));
            buffer[--position] = (char)('0' + (seconds / 10));
            buffer[--position] = ':';
            buffer[--position] = (char)('0' + (minutes % 10));

            if (hours > 0)
            {
                buffer[--position] = (char)('0' + (minutes / 10));
                buffer[--position] = ':';

                do
                {
                    buffer[--position] = (char)('0' + (int)(hours % 10));
                    hours /= 10;
                }
                while (hours != 0);
            }
            else if (minutes >= 10)
            {
                buffer[--position] = (char)('0' + (minutes / 10));
            }

            return new string(buffer.Slice(position));
        }

        /// <summary>
        /// Splits a duration into the hours and minutes stored in the settings file, rounding a
        /// started minute up so that a timer never ends before the time asked for.
        /// </summary>
        internal static void ToIntervalHoursAndMinutes(uint seconds, out uint hours, out uint minutes)
        {
            TimeSpan timeSpan = TimeSpan.FromSeconds(seconds);

            hours = (uint)timeSpan.TotalHours;
            minutes = (uint)Math.Ceiling(timeSpan.TotalMinutes % 60);
        }
    }
}
