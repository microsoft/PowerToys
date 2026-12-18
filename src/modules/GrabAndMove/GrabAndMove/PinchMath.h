#pragma once

// Two-finger touchscreen pinch on a window. Only arithmetic, no Windows calls.

#include "ResizeGeometry.h"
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
        const double deltaX = std::abs(static_cast<double>(b.x) - a.x) -
                              std::abs(static_cast<double>(start.b.x) - start.a.x);
        const double deltaY = std::abs(static_cast<double>(b.y) - a.y) -
                              std::abs(static_cast<double>(start.b.y) - start.a.y);
        // Anchor at the initial midpoint so translation alone cannot move the window.
        const double x = (static_cast<double>(start.a.x) + start.b.x) / 2.0;
        const double y = (static_cast<double>(start.a.y) + start.b.y) / 2.0;
        return ResizeAroundAnchor(start.window, x, y, deltaX, deltaY, minSize, maxSize);
    }
}
