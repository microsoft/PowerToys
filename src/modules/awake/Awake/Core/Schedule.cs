// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Microsoft.PowerToys.Settings.UI.Library;

namespace Awake.Core;

/// <summary>
/// Knows when the computer has to be awake every week.
/// </summary>
internal static class Schedule
{
    private const uint MinutesPerDay = 24 * 60;

    /// <summary>
    /// Gets the scheduled time that has begun, or else the next one. The one users have skipped counts only on request.
    /// </summary>
    internal static (DateTimeOffset Start, DateTimeOffset End)? GetNext(AwakeProperties settings, DateTimeOffset now, bool withSkipped = false)
    {
        DateTime today = now.ToLocalTime().Date;
        (uint startMinute, uint endMinute) = (settings.ScheduleStart % MinutesPerDay, settings.ScheduleEnd % MinutesPerDay);

        // What began yesterday may go on after midnight.
        for (DateTime day = today.AddDays(-1); settings.UseSchedule && day <= today.AddDays(7); day = day.AddDays(1))
        {
            DateTimeOffset start = day.AddMinutes(startMinute), end = day.AddDays(endMinute > startMinute ? 0 : 1).AddMinutes(endMinute);

            // What users have skipped ends at another time in another time zone, so this goes by the start.
            if (end > now && (withSkipped || !(start < settings.ScheduleSkippedUntil)) && settings.ScheduleDays.HasFlag((AwakeDays)(1 << (int)day.DayOfWeek)))
            {
                return (start, end);
            }
        }

        return null;
    }

    /// <summary>
    /// Gets when the scheduled time ends that has begun, or null.
    /// </summary>
    internal static DateTimeOffset? GetEnd(AwakeProperties settings, DateTimeOffset now, bool withSkipped = false) =>
        GetNext(settings, now, withSkipped) is (DateTimeOffset start, DateTimeOffset end) && start <= now ? end : null;
}
