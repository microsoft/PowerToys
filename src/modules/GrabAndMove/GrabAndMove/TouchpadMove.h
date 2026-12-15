#pragma once

// Touchpad move and two-finger resize.
//
// Hold the modifier, put a finger on the touchpad and slide: the window under
// the cursor follows, without pressing the touchpad. Lifting the finger or
// releasing the modifier ends the move.
//
// A finger may already rest on the touchpad when the modifier is pressed: the
// first slide with the modifier held starts the move, without a tap or a click.
// HID motion qualifies the drag; sampling the cursor preserves Windows pointer
// acceleration without depending on whether the mouse hook accepts its events.
//
// In drag mode, sliding both fingers drags the nearest edge
// or corner of the window under the cursor. The fingers' midpoint is mapped
// to screen pixels relative to the starting cursor position. Lifting either
// finger ends the resize. Pinch uses only separation and keeps the cursor fixed.
//
// This class only decides when a move or a resize starts and ends. Grab And
// Move's core does the moving and resizing, through TouchpadMoveHost.

#include "InputSource.h"
#include "TouchpadPinch.h"

namespace GrabAndMoveInput
{
    // What the touchpad move needs from Grab And Move's core.
    class TouchpadMoveHost
    {
    public:
        virtual ~TouchpadMoveHost() = default;

        virtual bool IsModifierHeld() = 0;
        // No move, resize or pending press in progress.
        virtual bool IsIdle() = 0;
        virtual bool TryGetCursorPosition(POINT& point) = 0;
        // Starts a move of the window under `start`; false if it cannot be moved.
        virtual bool BeginMove(POINT start) = 0;
        // The touchpad's interaction is still running.
        virtual bool IsActive() = 0;
        virtual void UpdateMove(POINT point) = 0;
        // Ends the move at `end`.
        virtual void CompleteMove(POINT end) = 0;

        virtual bool MoveEnabled() const = 0;
        virtual bool PinchSelected() const = 0;
        virtual void UpdatePinch(SIZE delta) = 0;
        virtual bool BeginResize(POINT start) = 0;
        virtual void UpdateResize(POINT point) = 0;
        virtual void CompleteResize() = 0;
    };

    class TouchpadMove
    {
    public:
        // Arms cursor sampling or records the latest two-finger position.
        void OnReport(TouchpadMoveHost& host, const TouchpadContactState& touch, bool resizeEnabled);

        // Periodic check while Busy(): samples cursor movement and handles lifts
        // for which reports stopped without a release.
        void OnTick(TouchpadMoveHost& host, const TouchpadContactState& touch, bool resizeEnabled);

        bool Resizing() const { return m_phase == Phase::ResizeArmed || m_phase == Phase::Resizing || m_phase == Phase::ResizeRejected; }
        bool Busy() const { return m_phase != Phase::Idle; }

        // The setting was turned off: end the current touchpad interaction.
        void Cancel(TouchpadMoveHost& host);

    private:
        enum class Phase
        {
            Idle,
            Armed, // finger on the touchpad with the modifier held, below the drag threshold
            Dragging, // the move runs
            ResizeArmed, // two fingers are down, below the drag threshold
            Resizing,
            ResizeRejected, // wait for a different pair of contacts
            Spent, // one-finger interaction ended; wait for lift or modifier release
        };

        bool IsSameTouch(const TouchpadContactState& touch) const;
        void Reset();
        void SampleMove(TouchpadMoveHost& host, const TouchpadContactState& touch);
        void ArmResize(TouchpadMoveHost& host, const TouchpadContactState& touch);
        bool IsSameResizeContacts(const TouchpadContactState& touch) const;
        POINT ResizePoint(const TouchpadContactState& touch) const;
        void SampleResize(TouchpadMoveHost& host);

        Phase m_phase = Phase::Idle;
        POINT m_start{};
        POINT m_last{};
        ULONGLONG m_touchStartTick = 0;
        bool m_movePending = false;

        ULONG m_firstResizeId = 0;
        ULONG m_secondResizeId = 0;
        double m_midpointX = 0;
        double m_midpointY = 0;
        double m_resizeScale = 1.0; // screen pixels per touchpad unit
        POINT m_resizePoint{};
        bool m_pinching = false;
        TouchpadPinch m_pinch;
    };
}
