// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

internal sealed class CompactResize(double from, double to, TimeSpan duration)
{
    private double _progress;

    public bool IsCollapsing => to < from;

    public bool IsComplete => _progress >= 1;

    // Rounding a measured XAML size to a pixel boundary can move the endpoint
    // by one DIP. Keep the current easing curve for that same destination.
    public bool HasTarget(double height) => Math.Abs(to - height) <= 1;

    public double Advance(TimeSpan elapsed)
    {
        // Realizing the first results page can stall the UI thread for longer than
        // the entire transition. Never consume more than a fifth of it in one frame.
        var step = duration > TimeSpan.Zero ? Math.Clamp(elapsed / duration, 0, 0.2) : 1;
        _progress = Math.Min(1, _progress + step);

        // Smoothstep keeps the velocity continuous with the resting card at both ends.
        var eased = _progress * _progress * (3 - (2 * _progress));
        return from + ((to - from) * eased);
    }
}
