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

    inline double PinchDistance(POINT a, POINT b)
    {
        const double dx = static_cast<double>(b.x) - a.x;
        const double dy = static_cast<double>(b.y) - a.y;
        return std::sqrt(dx * dx + dy * dy);
    }

    // Apply the change in finger separation to the window's diagonal rather
    // than multiplying by the ratio of the two distances. This avoids large
    // jumps and keeps the aspect ratio and the point under the midpoint.
    inline RECT PinchRect(const PinchStart& start, POINT a, POINT b, SIZE minSize, SIZE maxSize)
    {
        const double width = static_cast<double>(start.window.right) - start.window.left;
        const double height = static_cast<double>(start.window.bottom) - start.window.top;
        if (width <= 0 || height <= 0)
        {
            return start.window;
        }

        const double diagonal = std::sqrt(width * width + height * height);
        double scale = (diagonal + PinchDistance(a, b) - PinchDistance(start.a, start.b)) / diagonal;
        scale = (std::max)({ scale, minSize.cx / width, minSize.cy / height });
        scale = (std::min)({ scale, maxSize.cx / width, maxSize.cy / height });

        const double startMidX = (static_cast<double>(start.a.x) + start.b.x) / 2.0;
        const double startMidY = (static_cast<double>(start.a.y) + start.b.y) / 2.0;
        const double midX = (static_cast<double>(a.x) + b.x) / 2.0;
        const double midY = (static_cast<double>(a.y) + b.y) / 2.0;

        const LONG left = std::lround(midX + (start.window.left - startMidX) * scale);
        const LONG top = std::lround(midY + (start.window.top - startMidY) * scale);
        return RECT{ left, top, left + std::lround(width * scale), top + std::lround(height * scale) };
    }
}
