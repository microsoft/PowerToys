// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Windows.UI;

namespace Microsoft.CmdPal.UI.Helpers;

internal static class ColorContrast
{
    internal static byte Composite(byte foreground, byte alpha, byte background) =>
        (byte)(((foreground * alpha) + (background * (byte.MaxValue - alpha)) + 127) / byte.MaxValue);

    // Black and white have equal contrast at a relative luminance of approximately 0.179.
    internal static bool PreferBlack(byte red, byte green, byte blue) => Luminance(red, green, blue) > 0.179;

    internal static double Ratio(Color foreground, Color background)
    {
        var ink = Luminance(
            Composite(foreground.R, foreground.A, background.R),
            Composite(foreground.G, foreground.A, background.G),
            Composite(foreground.B, foreground.A, background.B));
        var fill = Luminance(background.R, background.G, background.B);
        return (Math.Max(ink, fill) + 0.05) / (Math.Min(ink, fill) + 0.05);
    }

    private static double Luminance(byte red, byte green, byte blue) =>
        (0.2126 * ToLinear(red)) + (0.7152 * ToLinear(green)) + (0.0722 * ToLinear(blue));

    private static double ToLinear(byte channel)
    {
        var value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
