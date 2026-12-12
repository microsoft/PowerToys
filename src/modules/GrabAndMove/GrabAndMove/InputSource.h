#pragma once

// Input source detection for Grab And Move.
//
// Tells where a pointer event came from (mouse, pen, touch screen, precision
// touchpad) without acting on it. Device-specific features build on this; the
// core move/resize code does not depend on it.
//
// - Pen and touch: Windows marks mouse input it promoted from a pen or a touch
//   contact with a signature in dwExtraInfo.
// - Touchpad: its mouse input carries no mark. The touchpad's own HID reports
//   (raw input, precision touchpad collection) tell when a finger is on it; a
//   mouse event that arrives while a finger is on the touchpad came from it.

#include <string>
#include <vector>

namespace GrabAndMoveInput
{
    enum class Source
    {
        Mouse,
        Pen,
        Touch,
        Touchpad,
    };

    const wchar_t* SourceName(Source source);

    // MI_WP_SIGNATURE: Windows marks mouse input it promoted from a pen or a
    // touch contact; touch also sets the 0x80 bit.
    inline constexpr ULONG_PTR PROMOTION_SIGNATURE_MASK = 0xFFFFFF00;
    inline constexpr ULONG_PTR PROMOTION_SIGNATURE = 0xFF515700;
    inline constexpr ULONG_PTR PROMOTION_TOUCH_FLAG = 0x80;

    constexpr bool IsPromotedFromPen(ULONG_PTR extraInfo)
    {
        return (extraInfo & PROMOTION_SIGNATURE_MASK) == PROMOTION_SIGNATURE &&
               (extraInfo & PROMOTION_TOUCH_FLAG) == 0;
    }

    constexpr bool IsPromotedFromTouch(ULONG_PTR extraInfo)
    {
        return (extraInfo & PROMOTION_SIGNATURE_MASK) == PROMOTION_SIGNATURE &&
               (extraInfo & PROMOTION_TOUCH_FLAG) != 0;
    }

    // One input device as Windows reports it, for diagnostics and setup decisions.
    struct DeviceInfo
    {
        std::wstring kind; // mouse, keyboard, hid, pen, touch, touchpad
        USHORT usagePage = 0; // HID usage page (0 when not a HID collection)
        USHORT usage = 0;
        UINT32 maxContacts = 0; // pointer devices only
        std::wstring name;
    };

    // Raw input devices and pointer devices (pen, touch, touchpad) present now.
    std::vector<DeviceInfo> EnumerateDevices();

    struct TouchpadContactState
    {
        ULONGLONG startTick = 0;
        UINT count = 0;
        bool movedInLastReport = false;
        bool movedRecently = false;
        LONG pinchWidth = 0; // Nonzero only with two valid positions.
        POINT first{};
        POINT second{};
    };

    // Follows the fingers on precision touchpads through raw input. Receives
    // reports for any app in the foreground (RIDEV_INPUTSINK); never blocks or
    // changes the input the system and the apps get.
    class TouchpadMonitor
    {
    public:
        // The window must pass WM_INPUT to OnRawInput (and on to DefWindowProc).
        bool Start(HWND target);
        void Stop();
        bool IsStarted() const { return m_target != nullptr; }

        // Returns true when the report came from a touchpad.
        bool OnRawInput(HRAWINPUT input);

        TouchpadContactState GetContactState(ULONGLONG nowTick) const;

        // At least one finger touches the touchpad now. Each finger's tip switch
        // tells when it lifts; without tip switches (or if reports stop), a finger
        // counts as lifted once no report came for a while.
        bool IsFingerOn(ULONGLONG nowTick) const;

        // A finger on the touchpad moved a moment ago. A finger only resting on
        // the touchpad does not make the cursor moves (or the wheel) come from
        // it: they may come from a mouse used at the same time.
        bool FingerMovedRecently(ULONGLONG nowTick) const;

        // When the current touch began (first finger down after none), or 0.
        ULONGLONG TouchStartTick() const { return m_fingerDown ? m_touchStartTick : 0; }

        // Fingers touching in the last frame.
        UINT ContactCount() const { return m_contactCount; }

        // Where the two fingers are, when exactly two touch the touchpad (in the
        // last complete frame). Touchpad units, the same scale on both axes.
        bool TwoFingers(POINT* a, POINT* b) const;

        // Width of the touchpad in the units of TwoFingers (0 if unknown).
        LONG Width() const { return m_width; }
        ULONGLONG Reports() const { return m_reports; }

    private:
        struct DeviceCache
        {
            HANDLE device = nullptr;
            std::vector<BYTE> preparsed;
            std::vector<USHORT> fingerCollections; // link collections of the fingers
            bool isTouchpad = false; // a precision touchpad collection
            LONG width = 0; // logical X range
            double yScale = 1.0; // Y units to X units (the axes may differ in resolution)
        };

        static constexpr UINT MAX_FINGERS = 5;

        DeviceCache* CacheFor(HANDLE device);

        HWND m_target = nullptr;
        std::vector<DeviceCache> m_devices;
        std::vector<BYTE> m_buffer;
        UINT m_contactCount = 0;
        UINT m_frameTips = 0; // fingers with the tip switch set in the current frame
        ULONG m_frameExpected = 0; // contacts the current frame announced
        ULONG m_frameSlots = 0; // contacts the current frame reported so far, touching or lifted
        POINT m_frameFingers[MAX_FINGERS]{}; // the fingers of the current frame so far
        ULONG m_frameIds[MAX_FINGERS]{}; // their contact ids
        UINT m_framePoints = 0; // fingers of the current frame with a valid position
        POINT m_fingers[MAX_FINGERS]{}; // the fingers of the last complete frame
        ULONG m_ids[MAX_FINGERS]{};
        UINT m_fingerCount = 0;
        ULONGLONG m_lastMotionTick = 0;
        LONG m_width = 0;
        bool m_fingerDown = false;
        bool m_hasTipSwitch = false; // the last report came from a device with finger collections
        bool m_movedInLastReport = false;
        ULONGLONG m_touchStartTick = 0;
        ULONGLONG m_lastContactTick = 0;
        ULONGLONG m_reports = 0;
    };

    // Where a mouse hook event came from. The touchpad monitor may be null or
    // not started; the touchpad is then reported as the mouse.
    Source Classify(ULONG_PTR extraInfo, const TouchpadMonitor* touchpad, ULONGLONG nowTick);
}
