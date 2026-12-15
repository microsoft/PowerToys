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

#include <span>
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
        LONG twoFingerWidth = 0; // Nonzero only with two valid positions.
        POINT first{};
        POINT second{};
        ULONG firstId = 0;
        ULONG secondId = 0;
    };

    struct TouchpadFinger
    {
        POINT position{};
        ULONG id = 0;
    };

    // A slowly sliding finger may advance less than the noise floor on every frame.
    // Track net displacement, never the sum of jitter. Once outside the band,
    // follow continued progress even when each new step is only one HID unit.
    class SingleFingerMotion
    {
    public:
        bool Update(POINT point, LONG noise, bool continuing)
        {
            if (!continuing)
            {
                m_anchor = point;
                return false;
            }

            const bool x = Advance(point.x, m_anchor.x, noise);
            const bool y = Advance(point.y, m_anchor.y, noise);
            return x || y;
        }

    private:
        static bool Advance(LONG position, LONG& anchor, LONG noise)
        {
            const auto delta = static_cast<long long>(position) - anchor;
            if (delta >= noise)
            {
                anchor = position - (noise - 1);
                return true;
            }
            if (delta <= -noise)
            {
                anchor = position + (noise - 1);
                return true;
            }
            return false;
        }

        POINT m_anchor{};
    };

    // Contact Count describes valid slots, including lifted contacts. Extra
    // slots in a parallel report can retain data from a previous frame.
    class TouchpadFrame
    {
    public:
        static constexpr UINT MaxFingers = 5;

        constexpr void BeginReport(ULONG contactCount) noexcept
        {
            // A zero count continues a hybrid frame only while slots are owed.
            if (contactCount != 0 || IsComplete())
            {
                m_remaining = contactCount;
                m_contactCount = 0;
                m_fingerCount = 0;
            }
        }

        constexpr bool IsComplete() const noexcept { return m_remaining == 0; }

        constexpr void AddContact(bool tipDown, const TouchpadFinger* finger = nullptr) noexcept
        {
            if (IsComplete())
            {
                return;
            }
            --m_remaining;
            if (tipDown)
            {
                ++m_contactCount;
                if (finger && m_fingerCount < MaxFingers)
                {
                    m_fingers[m_fingerCount++] = *finger;
                }
            }
        }

        constexpr UINT ContactCount() const noexcept { return m_contactCount; }
        constexpr std::span<const TouchpadFinger> Fingers() const noexcept { return { m_fingers, m_fingerCount }; }

    private:
        ULONG m_remaining = 0;
        UINT m_contactCount = 0;
        UINT m_fingerCount = 0;
        TouchpadFinger m_fingers[MaxFingers]{};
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

        // Returns true when a complete touchpad sample was published.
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
            TouchpadFrame frame;
        };

        DeviceCache* CacheFor(HANDLE device);
        void PublishContacts(const DeviceCache& device, UINT contacts, std::span<const TouchpadFinger> fingers, ULONGLONG now);

        HWND m_target = nullptr;
        std::vector<DeviceCache> m_devices;
        std::vector<BYTE> m_buffer;
        HANDLE m_contactDevice = nullptr;
        UINT m_contactCount = 0;
        SingleFingerMotion m_singleFingerMotion;
        TouchpadFinger m_fingers[TouchpadFrame::MaxFingers]{};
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
