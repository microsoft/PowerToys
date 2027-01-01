#pragma once

#include <windows.h>

#include <algorithm>

// Pure helpers, kept separate from the window management so they can be unit tested.
namespace DimmerLogic
{
    constexpr int ClampPercent(int percent)
    {
        return std::clamp(percent, 0, 100);
    }

    constexpr BYTE AlphaFromPercent(int percent)
    {
        return static_cast<BYTE>((ClampPercent(percent) * 255 + 50) / 100);
    }

    // The opacity of a single layer that looks like two layers on top of each other.
    constexpr BYTE CombinedAlpha(int percent, int extraPercent)
    {
        const int clear = (100 - ClampPercent(percent)) * (100 - ClampPercent(extraPercent)); // out of 10000
        return static_cast<BYTE>(((10000 - clear) * 255 + 5000) / 10000);
    }

    constexpr bool Covers(const RECT& outer, const RECT& inner)
    {
        return outer.left <= inner.left && outer.top <= inner.top && outer.right >= inner.right && outer.bottom >= inner.bottom;
    }
}
