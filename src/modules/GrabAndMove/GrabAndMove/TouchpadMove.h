#pragma once

// Touchpad move and pinch (opt-in, touchpadMove and touchpadPinch settings).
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
// With pinch on, two fingers resize the window under the cursor: spread them
// apart to make it larger, bring them together to make it smaller (see
// PinchMath.h). Two fingers do not move the cursor, so the fingers are read
// from the touchpad's own reports; the whole width of the touchpad stands for
// the width of the screen. Lifting one finger goes back to moving with the
// other. While the modifier is held, Grab And Move's core keeps the scroll and
// zoom of two fingers away from the apps.
//
// This class only decides when a move or a pinch starts and ends. Grab And
// Move's core does the moving and resizing, through TouchpadMoveHost.

#include "InputSource.h"
#include "PinchMath.h"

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
        // The move started by BeginMove is still running (the modifier release
        // may end it first).
        virtual bool IsMoveActive() = 0;
        virtual void UpdateMove(POINT point) = 0;
        // Ends the move at `end`.
        virtual void CompleteMove(POINT end) = 0;

        // Pinch, during a move: the window rect now (a maximized window is
        // restored first); false if the window cannot be resized.
        virtual bool BeginPinch(RECT* current) = 0;
        virtual void UpdateRect(const RECT& rect) = 0;
        // One finger lifted: apply `rect`, then move on from the cursor at `pt`.
        virtual void ContinueMove(POINT pt, const RECT& rect) = 0;
        // Both fingers lifted: apply `rect` and end.
        virtual void CompleteRect(const RECT& rect) = 0;
    };

    class TouchpadMove
    {
    public:
        // Arms cursor sampling for a moving finger, or follows a pinch.
        void OnReport(TouchpadMoveHost& host, const TouchpadContactState& touch, bool pinchEnabled);

        // Periodic check while Busy(): samples cursor movement and handles lifts
        // for which reports stopped without a release.
        void OnTick(TouchpadMoveHost& host, const TouchpadContactState& touch);

        bool Busy() const { return m_phase != Phase::Idle; }
        bool IsDragging() const { return m_phase == Phase::Dragging; }
        bool IsPinching() const { return m_phase == Phase::Pinching; }

        // The setting was turned off: end a move or a pinch this touch runs.
        void Cancel(TouchpadMoveHost& host);
        void Reset()
        {
            m_phase = Phase::Idle;
            m_pinchRefused = false;
            m_movePending = false;
        }

    private:
        enum class Phase
        {
            Idle,
            Armed, // finger on the touchpad with the modifier held, below the drag threshold
            Dragging, // the move runs
            Pinching, // two fingers resize the window
            Spent, // no move for this touch (nothing movable); wait for the lift
        };

        bool IsSameTouch(const TouchpadContactState& touch) const;
        void SampleMove(TouchpadMoveHost& host, const TouchpadContactState& touch);
        void StartPinch(TouchpadMoveHost& host, const TouchpadContactState& touch);
        // A point on the touchpad, on the screen.
        POINT Map(POINT pad) const;

        Phase m_phase = Phase::Idle;
        POINT m_start{};
        POINT m_last{};
        ULONGLONG m_touchStartTick = 0;
        bool m_movePending = false;

        bool m_pinchRefused = false; // the window cannot be resized: only move it
        POINT m_anchor{}; // the cursor when the pinch began
        POINT m_padMid{}; // the point between the fingers then, on the touchpad
        double m_scale = 1.0; // screen pixels per touchpad unit
        PinchStart m_pinch{};
        RECT m_lastRect{};
    };
}
