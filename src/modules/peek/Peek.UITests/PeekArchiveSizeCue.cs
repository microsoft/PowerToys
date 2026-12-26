// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Peek.UITests;

internal static class PeekArchiveSizeCue
{
    // The pinned ZIP fixture has nonempty entries and the UI-test desktop uses English labels.
    public static string GetByteCountSuffix(long byteCount, CultureInfo culture)
    {
        var unit = byteCount == 1 ? "byte" : "bytes";
        return $" ({byteCount.ToString("N0", culture)} {unit})";
    }

    public static bool HasByteCountSuffix(string label, string suffix) =>
        label.EndsWith(suffix, StringComparison.Ordinal) &&
        !label.AsSpan(0, label.Length - suffix.Length).IsWhiteSpace();
}
