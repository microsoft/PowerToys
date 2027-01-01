// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

/// <summary>
/// A single closed island outline in a 100 by 100 coordinate space.
/// Only absolute move, line, cubic Bézier and close commands are supported.
/// </summary>
public sealed record ThemeDockPath(ThemeDockPathPoint Start, IReadOnlyList<ThemeDockPathSegment> Segments)
{
    public const int MaximumLength = 2048;
    public const int MaximumSegments = 64;

    public static bool IsValid(string? path) =>
        path is null || (path.Length <= MaximumLength &&
            (string.IsNullOrWhiteSpace(path) || TryRead(path, null, out _)));

    public static ThemeDockPath? Parse(string path)
    {
        var segments = new List<ThemeDockPathSegment>();
        return path.Length <= MaximumLength && TryRead(path, segments, out var start)
            ? new(start, segments)
            : null;
    }

    private static bool TryRead(
        ReadOnlySpan<char> input,
        List<ThemeDockPathSegment>? segments,
        out ThemeDockPathPoint start)
    {
        start = default;
        input = input.Trim();
        if (input.IsEmpty || input[0] != 'M')
        {
            return false;
        }

        input = input[1..];
        if (!TryReadPoint(ref input, false, out start))
        {
            return false;
        }

        var count = 0;
        var hasCurve = false;
        input = input.TrimStart();
        while (!input.IsEmpty)
        {
            var command = input[0];
            input = input[1..];
            if (command == 'Z')
            {
                return input.IsEmpty && (hasCurve || count >= 2);
            }

            if (++count > MaximumSegments)
            {
                return false;
            }

            if (command == 'L' && TryReadPoint(ref input, false, out var end))
            {
                segments?.Add(new(end));
            }
            else if (command == 'C' &&
                TryReadPoint(ref input, false, out var control1) &&
                TryReadPoint(ref input, true, out var control2) &&
                TryReadPoint(ref input, true, out end))
            {
                hasCurve = true;
                segments?.Add(new(end, control1, control2));
            }
            else
            {
                return false;
            }

            input = input.TrimStart();
        }

        return false;
    }

    private static bool TryReadPoint(ref ReadOnlySpan<char> input, bool requireSeparator, out ThemeDockPathPoint point)
    {
        point = default;
        if (!TryReadCoordinate(ref input, requireSeparator, out var x) ||
            !TryReadCoordinate(ref input, true, out var y))
        {
            return false;
        }

        point = new(x, y);
        return true;
    }

    private static bool TryReadCoordinate(ref ReadOnlySpan<char> input, bool requireSeparator, out double value)
    {
        value = 0;
        var remaining = input.TrimStart();
        if (requireSeparator)
        {
            if (!remaining.IsEmpty && remaining[0] == ',')
            {
                remaining = remaining[1..].TrimStart();
            }
            else if (remaining.Length == input.Length)
            {
                return false;
            }
        }

        var length = 0;
        while (length < remaining.Length && (char.IsAsciiDigit(remaining[length]) || remaining[length] == '.'))
        {
            length++;
        }

        if (!double.TryParse(remaining[..length], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) ||
            value > 100)
        {
            return false;
        }

        input = remaining[length..];
        return true;
    }
}

public readonly record struct ThemeDockPathPoint(double X, double Y);

public readonly record struct ThemeDockPathSegment(
    ThemeDockPathPoint End,
    ThemeDockPathPoint? Control1 = null,
    ThemeDockPathPoint? Control2 = null);
