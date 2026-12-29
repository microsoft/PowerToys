// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;

namespace Peek.UITests;

internal static class PeekCliIconCue
{
    // Not an icon golden: reject uniform/blank peers without checking the OS icon design.
    // Preserve blank rejection when changing this cue; inspect the owned screenshot and
    // rerun PeekCliIconCueContractTests, PeekFolderFilePreview and the full live suite
    // (profile: Fixture maintenance). Never lower contrast just to accept a blank render.
    internal static bool HasVisibleInk(Bitmap bitmap, Rectangle region)
    {
        if (region.Width <= 0 || region.Height <= 0 || !new Rectangle(Point.Empty, bitmap.Size).Contains(region))
        {
            return false;
        }

        var minimum = 255;
        var maximum = 0;
        for (var y = region.Top; y < region.Bottom; y += 2)
        {
            for (var x = region.Left; x < region.Right; x += 2)
            {
                var pixel = bitmap.GetPixel(x, y);
                var brightness = (pixel.R + pixel.G + pixel.B) / 3;
                minimum = Math.Min(minimum, brightness);
                maximum = Math.Max(maximum, brightness);
            }
        }

        return maximum - minimum >= 80;
    }
}
