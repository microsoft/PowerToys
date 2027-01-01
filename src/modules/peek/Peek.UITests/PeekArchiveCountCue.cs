// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Peek.UITests;

internal static class PeekArchiveCountCue
{
    internal static bool HasExpectedCount(string caption, int expected)
    {
        // Peek formats each total as one ungrouped integer. The localized words and
        // their position can vary, but a trailing digit of a larger total is not a match.
        var numbers = Regex.Matches(caption, @"[+\-−]?[0-9]+");
        return numbers.Count == 1 &&
            int.TryParse(numbers[0].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var actual) &&
            actual == expected;
    }
}
