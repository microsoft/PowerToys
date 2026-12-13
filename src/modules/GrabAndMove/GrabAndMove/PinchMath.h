#pragma once

// Two-finger touchscreen pinch on a window. Only arithmetic, no Windows calls.

#include <algorithm>
#include <cmath>

namespace GrabAndMoveInput
{
    struct PinchStart
    {
        POINT a{};
        POINT b{};
        RECT window{};
    };

    // Apply the change in separation in screen pixels on each axis. Using
    // deltas rather than ratios avoids jumps when the initial span is small.
    inline RECT PinchRect(const PinchStart& start, POINT a, POINT b, SIZE minSize, SIZE maxSize)
    {
        const double width = static_cast<double>(start.window.right) - start.window.left;
        const double height = static_cast<double>(start.window.bottom) - start.window.top;
        if (width <= 0 || height <= 0)
        {
            return start.window;
        }

        const double deltaX = std::abs(static_cast<double>(b.x) - a.x) -
                              std::abs(static_cast<double>(start.b.x) - start.a.x);
        const double deltaY = std::abs(static_cast<double>(b.y) - a.y) -
                              std::abs(static_cast<double>(start.b.y) - start.a.y);
        const double newWidth = std::clamp(width + deltaX, static_cast<double>(minSize.cx), static_cast<double>(maxSize.cx));
        const double newHeight = std::clamp(height + deltaY, static_cast<double>(minSize.cy), static_cast<double>(maxSize.cy));

        const double startMidX = (static_cast<double>(start.a.x) + start.b.x) / 2.0;
        const double startMidY = (static_cast<double>(start.a.y) + start.b.y) / 2.0;
        const double midX = (static_cast<double>(a.x) + b.x) / 2.0;
        const double midY = (static_cast<double>(a.y) + b.y) / 2.0;

        const LONG left = std::lround(midX + (start.window.left - startMidX) * (newWidth / width));
        const LONG top = std::lround(midY + (start.window.top - startMidY) * (newHeight / height));
        return RECT{ left, top, left + std::lround(newWidth), top + std::lround(newHeight) };
    }
}
