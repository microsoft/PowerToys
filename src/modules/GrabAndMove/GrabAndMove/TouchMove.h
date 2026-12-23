#pragma once

// Touch screen move and two-finger resize.
//
// Hold the modifier and drag a window with one finger on a touch screen (touch
// laptops, pen displays with touch). Two fingers can drag the nearest resize
// handle or pinch the window, depending on the selected mode.
//
// The low-level mouse hook does not see touch, and many apps (browsers, modern
// apps) pan, scroll or zoom on touch instead of letting Windows turn it into a
// mouse drag. So while the modifier is held, a transparent "touch catcher"
// window covers the screen: fingers land on it, Grab And Move gets them as
// pointer input and the app underneath never sees them.
//
// The catcher is shown only while the modifier is held and a touch screen is
// present. It gets out of the way at once for a mouse button (called from the
// mouse hook, before the click is hit-tested) and for a pen, and for a touch on
// something Grab And Move does not move (taskbar, desktop, excluded app): that
// touch is lost, the next one reaches the window, until the modifier is
// released.
//
// This class only decides what the fingers do. Grab And Move's core moves and
// resizes the window, through TouchMoveHost.

#include <optional>
#include <vector>

#include "PinchMath.h"

namespace GrabAndMoveInput
{
    enum class TouchResizeMode
    {
        Disabled,
        Drag,
        Pinch,
    };

    // What the touch move needs from Grab And Move's core.
    class TouchMoveHost
    {
    public:
        virtual ~TouchMoveHost() = default;

        virtual bool IsModifierHeld() = 0;
        // No move, resize or pending press in progress.
        virtual bool IsIdle() = 0;
        // The window under `pt` can be moved (the catcher is transparent to
        // hit-testing during the call).
        virtual bool CanMoveAt(POINT pt) = 0;
        // Starts a move of the window under `start`; false if it cannot be moved.
        virtual bool BeginMove(POINT start) = 0;
        virtual bool BeginResize(POINT start) = 0;
        // The current touchscreen drag is still running.
        virtual bool IsActive() = 0;
        virtual void UpdateDrag(POINT pt) = 0;
        // Ends the move at `end`.
        virtual void CompleteMove(POINT end) = 0;

        virtual void CompleteResize(POINT end) = 0;

        virtual bool BeginStandalonePinch(POINT start, RECT& current) = 0;
        virtual bool BeginPinch(POINT point, RECT& current) = 0;
        virtual void UpdatePinch(const RECT& rect) = 0;
        virtual void CompletePinch(const RECT& rect) = 0;
        virtual void ResumeMoveAfterPinch(POINT point, const RECT& rect) = 0;
    };

    class TouchMove
    {
    public:
        bool Create(HINSTANCE instance, TouchMoveHost* host);
        void Destroy();

        // After every input event and settings change: shows the catcher while it
        // is wanted, hides it otherwise.
        void Update(bool moveEnabled, TouchResizeMode resizeMode);

        // A real mouse button went down: end any touch move and stay hidden until
        // the modifier is released.
        void OnMouseButtonDown();

        bool IsContactInProgress() const { return m_phase != Phase::None; }

        // The catcher window, or nullptr if not created.
        HWND Window() const { return m_window; }

    private:
        enum class Phase
        {
            None,
            MovePending,
            Moving,
            ResizePending,
            Resizing,
            Pinching,
            Spent, // the move ended elsewhere; wait for the lift
        };

        struct ResizeContacts
        {
            POINT first;
            POINT second;
        };

        static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam);
        LRESULT OnMessage(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam);

        void OnPointerDown(UINT32 pointerId, POINT pt);
        void OnPointerUpdate(UINT32 pointerId, POINT pt);
        void OnPointerUp(UINT32 pointerId, POINT pt);
        void OnPointerLost(UINT32 pointerId);
        bool BeginPendingInteraction();
        bool IsResizeGesture() const;
        std::optional<ResizeContacts> ReadResizeContacts(UINT32 pointerId);
        void UpdateResize(UINT32 pointerId);
        void StartPinch(UINT32 pointerId, POINT pt);
        void ApplyPinch(const ResizeContacts& contacts);
        void EndPinch(UINT32 liftedId);
        void EndContact();
        void StepAside();
        void SetVisible(bool visible);
        static bool IsContactAlive(UINT32 pointerId);
        void RefreshTouchScreen();

        // Runs `fn` while hit-testing skips the catcher.
        template<typename Fn>
        auto BelowCatcher(Fn fn)
        {
            const LONG_PTR exStyle = GetWindowLongPtrW(m_window, GWL_EXSTYLE);
            SetWindowLongPtrW(m_window, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT);
            auto result = fn();
            SetWindowLongPtrW(m_window, GWL_EXSTYLE, exStyle);
            return result;
        }

        HWND m_window = nullptr;
        HINSTANCE m_instance = nullptr;
        TouchMoveHost* m_host = nullptr;
        bool m_moveEnabled = false;
        bool m_standalonePinch = false;
        TouchResizeMode m_resizeMode = TouchResizeMode::Disabled;
        bool m_visible = false;
        bool m_suppressed = false; // stepped aside until the modifier is released
        bool m_hasTouchScreen = false;

        Phase m_phase = Phase::None;
        UINT32 m_pointerId = 0;
        POINT m_start{};
        POINT m_last{};

        UINT32 m_secondId = 0;
        std::optional<POINT> m_resizeOrigin;
        POINT m_secondLast{};
        std::optional<PinchStart> m_pinchOrigin;
        RECT m_lastPinchRect{};
        std::vector<POINTER_INFO> m_pointerFrame;
    };
}
