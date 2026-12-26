#pragma once

#include <windows.h>

namespace PowerToysWindowBorder
{
    // One refresh of a border that tracks another window. `queryFrame(RECT&)` returns false when the
    // tracked window's frame can't be read, for example a transient DWM failure. The border is
    // hidden for that tick and shown again by the next successful refresh. `apply(border, frame)`
    // updates the geometry. Show() is a no-op when the border is already visible.
    // Returns whether the frame was read.
    template<typename Border, typename QueryFrame, typename Apply>
    bool RefreshTrackedBorder(Border& border, QueryFrame&& queryFrame, Apply&& apply)
    {
        RECT frame{};
        if (!queryFrame(frame))
        {
            border.Hide();
            return false;
        }

        apply(border, frame);
        border.Show();
        return true;
    }
}
