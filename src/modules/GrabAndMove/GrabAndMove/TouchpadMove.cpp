#include "pch.h"

#include "TouchpadMove.h"

#include <cmath>
#include <cstdlib>

namespace GrabAndMoveInput
{
    bool TouchpadMove::IsSameTouch(const TouchpadMonitor& touchpad, ULONGLONG nowTick) const
    {
        return touchpad.IsFingerOn(nowTick) && touchpad.TouchStartTick() == m_touchStartTick;
    }

    bool TouchpadMove::OnMouseMove(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, POINT pt, ULONGLONG nowTick)
    {
        m_last = pt;

        switch (m_phase)
        {
        case Phase::Idle:
            // A finger moving on the touchpad with the modifier held arms a move,
            // also one that was already resting there when the modifier was
            // pressed. A finger that only rests there while a mouse moves the
            // cursor does not.
            if (touchpad.FingerMovedRecently(nowTick) &&
                host.IsModifierHeld() &&
                host.IsIdle())
            {
                m_phase = Phase::Armed;
                m_start = pt;
                m_touchStartTick = touchpad.TouchStartTick();
            }
            return false;

        case Phase::Armed:
            if (!IsSameTouch(touchpad, nowTick) || !host.IsModifierHeld() || !host.IsIdle())
            {
                m_phase = Phase::Idle;
                return false;
            }
            if (std::abs(pt.x - m_start.x) < GetSystemMetrics(SM_CXDRAG) &&
                std::abs(pt.y - m_start.y) < GetSystemMetrics(SM_CYDRAG))
            {
                return false;
            }
            if (!touchpad.FingerMovedRecently(nowTick))
            {
                return false; // the cursor moved, the finger did not: not the touchpad
            }
            if (!host.BeginMove(m_start))
            {
                m_phase = Phase::Spent;
                return false;
            }
            m_phase = Phase::Dragging;
            return true;

        case Phase::Dragging:
        case Phase::Pinching:
            if (!host.IsMoveActive())
            {
                // Ended elsewhere (modifier released, mouse click): this touch is done.
                m_phase = Phase::Spent;
            }
            return false;

        case Phase::Spent:
        default:
            return false;
        }
    }

    void TouchpadMove::OnReport(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, bool pinchEnabled, ULONGLONG nowTick)
    {
        POINT a{};
        POINT b{};
        const bool two = pinchEnabled && touchpad.Width() > 0 && touchpad.TwoFingers(&a, &b);

        switch (m_phase)
        {
        case Phase::Idle:
        case Phase::Armed:
        {
            if (!two || !host.IsModifierHeld() || !host.IsIdle())
            {
                return;
            }
            // Two fingers resize the window under the cursor.
            POINT cursor{};
            GetCursorPos(&cursor);
            m_touchStartTick = touchpad.TouchStartTick();
            m_last = cursor;
            if (!host.BeginMove(cursor))
            {
                m_phase = Phase::Spent;
                return;
            }
            m_phase = Phase::Dragging;
            StartPinch(host, touchpad, a, b);
            return;
        }

        case Phase::Dragging:
            if (two && !m_pinchRefused && host.IsMoveActive())
            {
                StartPinch(host, touchpad, a, b);
            }
            return;

        case Phase::Pinching:
        {
            if (!host.IsMoveActive())
            {
                m_phase = IsSameTouch(touchpad, nowTick) ? Phase::Spent : Phase::Idle;
                return;
            }
            if (two)
            {
                const SIZE minSize{ GetSystemMetrics(SM_CXMINTRACK), GetSystemMetrics(SM_CYMINTRACK) };
                const SIZE maxSize{ GetSystemMetrics(SM_CXMAXTRACK), GetSystemMetrics(SM_CYMAXTRACK) };
                m_lastRect = PinchRect(m_pinch, Map(a), Map(b), minSize, maxSize);
                host.UpdateRect(m_lastRect);
                return;
            }

            const UINT fingers = touchpad.IsFingerOn(nowTick) ? touchpad.ContactCount() : 0;
            if (fingers == 1)
            {
                // One finger lifted: the other one moves the window on.
                POINT cursor{};
                GetCursorPos(&cursor);
                m_last = cursor;
                host.ContinueMove(cursor, m_lastRect);
                m_phase = Phase::Dragging;
            }
            else if (fingers == 0)
            {
                Reset();
                host.CompleteRect(m_lastRect);
            }
            // Three or more fingers: keep the last size until two or fewer touch.
            return;
        }

        case Phase::Spent:
        default:
            return;
        }
    }

    void TouchpadMove::StartPinch(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, POINT a, POINT b)
    {
        RECT current{};
        if (!host.BeginPinch(&current))
        {
            m_pinchRefused = true; // fixed-size window: keep moving it
            return;
        }

        GetCursorPos(&m_anchor);
        MONITORINFO monitor{ sizeof(monitor) };
        LONG screenWidth = GetSystemMetrics(SM_CXSCREEN);
        if (GetMonitorInfoW(MonitorFromPoint(m_anchor, MONITOR_DEFAULTTONEAREST), &monitor))
        {
            screenWidth = monitor.rcMonitor.right - monitor.rcMonitor.left;
        }
        m_scale = static_cast<double>(screenWidth) / touchpad.Width();
        m_padMid = POINT{ (a.x + b.x) / 2, (a.y + b.y) / 2 };

        m_pinch = PinchStart{ Map(a), Map(b), current };
        m_lastRect = current;
        m_phase = Phase::Pinching;
    }

    POINT TouchpadMove::Map(POINT pad) const
    {
        return POINT{
            m_anchor.x + std::lround((static_cast<double>(pad.x) - m_padMid.x) * m_scale),
            m_anchor.y + std::lround((static_cast<double>(pad.y) - m_padMid.y) * m_scale)
        };
    }

    void TouchpadMove::Cancel(TouchpadMoveHost& host)
    {
        const Phase phase = m_phase;
        Reset();
        if (!host.IsMoveActive())
        {
            return;
        }
        if (phase == Phase::Dragging)
        {
            host.CompleteMove(m_last);
        }
        else if (phase == Phase::Pinching)
        {
            host.CompleteRect(m_lastRect);
        }
    }

    void TouchpadMove::OnTick(TouchpadMoveHost& host, const TouchpadMonitor& touchpad, ULONGLONG nowTick)
    {
        const bool touching = IsSameTouch(touchpad, nowTick);

        switch (m_phase)
        {
        case Phase::Dragging:
            if (!host.IsMoveActive())
            {
                m_phase = touching ? Phase::Spent : Phase::Idle;
            }
            else if (!touching)
            {
                Reset();
                host.CompleteMove(m_last);
            }
            break;

        case Phase::Pinching:
            if (!host.IsMoveActive())
            {
                m_phase = touching ? Phase::Spent : Phase::Idle;
            }
            else if (!touching)
            {
                // The fingers lifted without a last report saying so.
                Reset();
                host.CompleteRect(m_lastRect);
            }
            break;

        case Phase::Armed:
        case Phase::Spent:
            if (!touching)
            {
                Reset();
            }
            break;

        case Phase::Idle:
        default:
            break;
        }
    }
}
