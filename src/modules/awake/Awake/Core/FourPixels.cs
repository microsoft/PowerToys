// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.Intrinsics;

namespace Awake.Core;

/// <summary>
/// The colors of four pixels in a row, taken apart to calculate with all of them at once.
/// </summary>
internal readonly record struct FourPixels(Vector128<float> Alpha, Vector128<float> Red, Vector128<float> Green, Vector128<float> Blue)
{
    internal FourPixels(uint color)
        : this(ToPart(color >> 24), ToPart(color >> 16), ToPart(color >> 8), ToPart(color))
    {
    }

    /// <summary>
    /// Gets a color between two others for each pixel. The share is that of the second one.
    /// </summary>
    internal FourPixels Mix(FourPixels other, Vector128<float> share) => new(
        Vector128.Lerp(Alpha, other.Alpha, share),
        Vector128.Lerp(Red, other.Red, share),
        Vector128.Lerp(Green, other.Green, share),
        Vector128.Lerp(Blue, other.Blue, share));

    /// <summary>
    /// Writes as many of the four as there is room for.
    /// </summary>
    internal void CopyTo(Span<uint> pixels)
    {
        Vector128<int> colors = (ToInteger(Alpha) << 24) | (ToInteger(Red) << 16) | (ToInteger(Green) << 8) | ToInteger(Blue);

        for (int i = 0; i < 4 && i < pixels.Length; i++)
        {
            pixels[i] = (uint)colors[i];
        }
    }

    private static Vector128<float> ToPart(uint color) => Vector128.Create((float)(color & 0xFF));

    private static Vector128<int> ToInteger(Vector128<float> part) => Vector128.ConvertToInt32Native(part);
}
