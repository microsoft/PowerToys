#pragma once

namespace GrabAndMoveInput
{
    struct LegacyGestureDefaults
    {
        bool move;
        bool resize;
        bool pinch;
    };

    // Must match GrabAndMoveProperties.OnDeserialized. The native process can
    // start before Settings has saved the new keys to the shared file.
    constexpr LegacyGestureDefaults MigrateLegacyGestures(bool pad, bool screen, bool padDrag, bool screenResize, bool screenPinch)
    {
        const bool dragEnabled = pad && padDrag;
        const bool screenResizeEnabled = screen && screenResize;
        return { pad || screen, dragEnabled || screenResizeEnabled, !dragEnabled && screenResizeEnabled && screenPinch };
    }
}
