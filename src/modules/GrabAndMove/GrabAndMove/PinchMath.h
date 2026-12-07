#pragma once

// Two-finger pinch on a window, shared by every device that can pinch (touch
// screen now, touchpad later). Only arithmetic, no Windows calls, so it can be
// tested without a device.

#include <algorithm>
#include <cmath>

namespace GrabAndMoveInput
{
    // The fingers and the window when the pinch began.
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

    // The window for the fingers now at a and b. Its diagonal grows or shrinks
    // by as many pixels as the fingers moved apart or together since the start,
    // so the edges keep pace with the fingers whatever the window's size (a
    // ratio of the finger distances would turn a small gesture on a large
    // window into a large jump). One factor for width and height, so the
    // proportions stay, around the point between the fingers, which the window
    // follows: the spot under the fingers stays under them. The size stays
    // between minSize and maxSize.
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
