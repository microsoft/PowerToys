#pragma once

// Touchpad move and pinch (opt-in, touchpadMove and touchpadPinch settings).
//
// Hold the modifier, put a finger on the touchpad and slide: the window under
// the cursor follows, without pressing the touchpad. Lifting the finger or
// releasing the modifier ends the move.
//
// A finger may already rest on the touchpad when the modifier is pressed: the
// first slide with the modifier held starts the move, without a tap or a click.
// Nothing is clicked or injected; Grab And Move runs the move exactly as a
// modifier + drag with the mouse.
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
        // Starts a move of the window under `start`; false if it cannot be moved.
        virtual bool BeginMove(POINT start) = 0;
        // The move started by BeginMove is still running (the modifier release
        // or a mouse click may end it first).
        virtual bool IsMoveActive() = 0;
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
        // Every mouse move. Returns true when this move started a touchpad drag;
        // the caller then handles it as the first move of the drag.
        bool OnMouseMove(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, POINT pt, ULONGLONG nowTick);

        // Every touchpad report: starts, follows and ends a pinch.
        void OnReport(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, bool pinchEnabled, ULONGLONG nowTick);

        // Periodic check while Busy(): a lifted finger ends the drag (it sends no
        // mouse move to notice it by).
        void OnTick(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, ULONGLONG nowTick);

        bool Busy() const { return m_phase != Phase::Idle; }
        bool IsDragging() const { return m_phase == Phase::Dragging; }
        bool IsPinching() const { return m_phase == Phase::Pinching; }

        // The setting was turned off: end a move or a pinch this touch runs.
        void Cancel(TouchpadMoveHost& host);
        void Reset()
        {
            m_phase = Phase::Idle;
            m_pinchRefused = false;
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

        bool IsSameTouch(const TouchpadMonitor& touchpad, ULONGLONG nowTick) const;
        void StartPinch(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, POINT a, POINT b);
        // A point on the touchpad, on the screen.
        POINT Map(POINT pad) const;

        Phase m_phase = Phase::Idle;
        POINT m_start{};
        POINT m_last{};
        ULONGLONG m_touchStartTick = 0;

        bool m_pinchRefused = false; // the window cannot be resized: only move it
        POINT m_anchor{}; // the cursor when the pinch began
        POINT m_padMid{}; // the point between the fingers then, on the touchpad
        double m_scale = 1.0; // screen pixels per touchpad unit
        PinchStart m_pinch{};
        RECT m_lastRect{};
    };
}
