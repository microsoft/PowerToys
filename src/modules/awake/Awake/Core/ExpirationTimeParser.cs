// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

namespace Awake.Core;

internal static class ExpirationTimeParser
{
    private const DateTimeStyles UtcStyles = DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal;
    private static readonly DateTime ProbeDateMonday = new(2000, 1, 3);
    private static readonly DateTime ProbeDateTuesday = new(2000, 1, 4);

    internal static ExpirationTimeParseStatus TryParse(
        string? value,
        DateTimeOffset now,
        CultureInfo culture,
        TimeZoneInfo timeZone,
        out DateTimeOffset expirationDateTime)
    {
        expirationDateTime = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return ExpirationTimeParseStatus.InvalidFormat;
        }

        if (DateTime.TryParse(value, culture, UtcStyles, out DateTime parsedStandalone))
        {
            if (TryParseTimeOnly(value, culture, parsedStandalone.Kind == DateTimeKind.Unspecified, out TimeSpan elapsedFromDate, out TimeSpan? fixedOffset))
            {
                try
                {
                    DateTimeOffset anchoredNow = fixedOffset.HasValue
                        ? now.ToOffset(fixedOffset.Value)
                        : TimeZoneInfo.ConvertTime(now, timeZone);

                    DateTime candidateLocal = anchoredNow.Date + elapsedFromDate;
                    DateTimeOffset candidate = new(candidateLocal, fixedOffset ?? timeZone.GetUtcOffset(candidateLocal));

                    if (candidate <= now)
                    {
                        DateTime tomorrowLocal = candidateLocal.AddDays(1);
                        candidate = new DateTimeOffset(tomorrowLocal, fixedOffset ?? timeZone.GetUtcOffset(tomorrowLocal));
                    }

                    expirationDateTime = candidate;
                    return ExpirationTimeParseStatus.Success;
                }
                catch (ArgumentOutOfRangeException)
                {
                    return ExpirationTimeParseStatus.InvalidFormat;
                }
            }

            if (parsedStandalone.Kind == DateTimeKind.Unspecified)
            {
                try
                {
                    DateTimeOffset localCandidate = new(parsedStandalone, timeZone.GetUtcOffset(parsedStandalone));
                    if (localCandidate <= now)
                    {
                        return ExpirationTimeParseStatus.InThePast;
                    }

                    expirationDateTime = localCandidate;
                    return ExpirationTimeParseStatus.Success;
                }
                catch (ArgumentOutOfRangeException)
                {
                    return parsedStandalone.Year == 1
                        ? ExpirationTimeParseStatus.InThePast
                        : ExpirationTimeParseStatus.InvalidFormat;
                }
            }
        }

        if (!DateTimeOffset.TryParse(value, culture, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset parsedOffset))
        {
            return ExpirationTimeParseStatus.InvalidFormat;
        }

        if (parsedOffset <= now)
        {
            return ExpirationTimeParseStatus.InThePast;
        }

        expirationDateTime = parsedOffset;
        return ExpirationTimeParseStatus.Success;
    }

    private static bool TryParseTimeOnly(
        string value,
        CultureInfo culture,
        bool isUnspecifiedKind,
        out TimeSpan elapsedFromDate,
        out TimeSpan? fixedOffset)
    {
        elapsedFromDate = default;
        fixedOffset = null;

        string mondayPrefix = ProbeDateMonday.ToString("d", culture);
        string tuesdayPrefix = ProbeDateTuesday.ToString("d", culture);

        if (!DateTime.TryParse(mondayPrefix, culture, UtcStyles, out DateTime probeBase))
        {
            return false;
        }

        if (isUnspecifiedKind)
        {
            if (DateTime.TryParse($"{mondayPrefix} {value}", culture, UtcStyles, out DateTime first)
                && DateTime.TryParse($"{tuesdayPrefix} {value}", culture, UtcStyles, out DateTime second)
                && first.Kind == DateTimeKind.Unspecified
                && second.Kind == DateTimeKind.Unspecified
                && second - first == TimeSpan.FromDays(1))
            {
                TimeSpan delta = first - probeBase;
                if (delta >= TimeSpan.Zero && delta <= TimeSpan.FromDays(1))
                {
                    elapsedFromDate = delta;
                    return true;
                }
            }

            return false;
        }

        if (DateTimeOffset.TryParse($"{mondayPrefix} {value}", culture, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset firstOffset)
            && DateTimeOffset.TryParse($"{tuesdayPrefix} {value}", culture, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset secondOffset)
            && secondOffset.DateTime - firstOffset.DateTime == TimeSpan.FromDays(1)
            && firstOffset.Offset == secondOffset.Offset)
        {
            TimeSpan delta = firstOffset.DateTime - probeBase;
            if (delta >= TimeSpan.Zero && delta <= TimeSpan.FromDays(1))
            {
                elapsedFromDate = delta;
                fixedOffset = firstOffset.Offset;
                return true;
            }
        }

        return false;
    }
}
