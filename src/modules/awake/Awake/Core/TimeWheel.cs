// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;

using Awake.Properties;

namespace Awake.Core;

/// <summary>
/// A wheel to set one part of a time, such as the minutes. The unit is what one of that part takes, and the
/// count how many there are of it.
/// </summary>
internal sealed record TimeWheel(TimeSpan Unit, int Count, Func<TimeSpan, string> Write, int Step = 1, bool IsEndless = true)
{
    /// <summary>
    /// Gets the wheels for a duration.
    /// </summary>
    internal static TimeWheel[] ForDuration { get; } =
    [
        new(TimeSpan.FromHours(1), 100, time => Manager.Format((int)time.TotalHours == 1 ? Resources.AWAKE_HOUR : Resources.AWAKE_HOURS, (int)time.TotalHours), IsEndless: false),
        new(TimeSpan.FromMinutes(1), 60, time => Manager.Format(time.Minutes == 1 ? Resources.AWAKE_MINUTE : Resources.AWAKE_MINUTES, time.Minutes), Step: 5),
    ];

    /// <summary>
    /// Gets the wheels for a time of day. They are what the clock of the user shows, in the same order.
    /// </summary>
    internal static TimeWheel[] GetForTimeOfDay()
    {
        string pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        string hour = ((string[])["HH", "hh", "H", "h"]).First(pattern.Contains);

        TimeWheel hours = new(TimeSpan.FromHours(1), hour[0] == 'h' ? 12 : 24, WriteAs(hour.Length == 1 ? "%" + hour : hour));
        TimeWheel minutes = new(TimeSpan.FromMinutes(1), 60, WriteAs("mm"), Step: 5);
        TimeWheel halves = new(TimeSpan.FromHours(12), 2, WriteAs("tt"), IsEndless: false);

        return hour[0] == 'H' ? [hours, minutes] : pattern.StartsWith('t') ? [halves, hours, minutes] : [hours, minutes, halves];

        static Func<TimeSpan, string> WriteAs(string format) => time => (DateTime.Today + time).ToString(format, CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Gets what the wheel shows, with a line for each row and the current one in the middle.
    /// </summary>
    internal string GetRows(TimeSpan time, int count) =>
        string.Join('\n', Enumerable.Range(-count / 2, count).Select(row => Turn(time, row) is TimeSpan other ? Write(other) : string.Empty));

    /// <summary>
    /// Gets the time after turning the wheel by some rows, or null if it ends before.
    /// </summary>
    internal TimeSpan? Turn(TimeSpan time, int rows)
    {
        if (rows == 0)
        {
            return time;
        }

        // From 32 minutes, the next rows are 35 and 30.
        int value = GetValue(time);
        int next = ((rows > 0 ? value / Step : (value + Step - 1) / Step) + rows) * Step;
        int inside = ((next % Count) + Count) % Count;
        return IsEndless || next == inside ? Set(time, inside) : null;
    }

    /// <summary>
    /// Types a character into one of the wheels. What cannot belong to it goes to the next one, so that "6:30 PM"
    /// goes through all of them, and so does "630p". Returns the time, and the wheel for the next character with
    /// what was typed into it.
    /// </summary>
    internal static (TimeSpan Time, int Index, string Typed) Type(TimeWheel[] wheels, TimeSpan time, int index, string typed, char character)
    {
        string text = typed + character;

        for (int i = index; i < wheels.Length; i++, text = $"{character}")
        {
            if (wheels[i].Find(time, text) is TimeSpan found)
            {
                bool isComplete = wheels[i].Find(time, text + '0') == null && wheels[i].Find(time, text + '1') == null;
                return isComplete ? (found, Math.Min(i + 1, wheels.Length - 1), string.Empty) : (found, i, text);
            }

            if (text == "0")
            {
                // The beginning of "08:30" on a clock with twelve hours.
                return (time, i, text);
            }
        }

        // Anything else ends the number.
        return typed.Length > 0 && index < wheels.Length - 1 ? (time, index + 1, string.Empty) : (time, index, typed);
    }

    // The time with the number that was typed, or with the text that starts like that. Null if the wheel has neither.
    private TimeSpan? Find(TimeSpan time, string typed)
    {
        bool isNumber = int.TryParse(typed, out int number);
        return Enumerable.Range(0, typed.Length > 2 ? 0 : Count).Select(value => Set(time, value)).Where(other => IsTyped(Write(other))).Cast<TimeSpan?>().FirstOrDefault();

        bool IsTyped(string text) => isNumber
            ? int.TryParse(string.Concat(text.Where(char.IsDigit)), out int other) && other == number
            : text.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase);
    }

    private int GetValue(TimeSpan time) => (int)(time / Unit) % Count;

    private TimeSpan Set(TimeSpan time, int value) => time + ((value - GetValue(time)) * Unit);
}
