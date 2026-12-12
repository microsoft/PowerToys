#include "pch.h"

#include "TouchpadMove.h"

#include <cmath>
#include <cstdlib>

namespace GrabAndMoveInput
{
    bool TouchpadMove::IsSameTouch(const TouchpadContactState& touch) const
    {
        return touch.count != 0 && touch.startTick == m_touchStartTick;
    }

    void TouchpadMove::SampleMove(TouchpadMoveHost& host, const TouchpadContactState& touch)
    {
        if (!m_movePending)
        {
            return;
        }
        if (touch.count != 1 || !touch.movedRecently)
        {
            m_movePending = false;
            return;
        }

        POINT pt{};
        if (!host.TryGetCursorPosition(pt) || (pt.x == m_last.x && pt.y == m_last.y))
        {
            return; // Windows may not have applied the motion yet.
        }

        m_last = pt;
        m_movePending = false;
        if (m_phase == Phase::Armed)
        {
            if (std::abs(pt.x - m_start.x) < GetSystemMetrics(SM_CXDRAG) &&
                std::abs(pt.y - m_start.y) < GetSystemMetrics(SM_CYDRAG))
            {
                return;
            }
            if (!host.BeginMove(m_start))
            {
                m_phase = Phase::Spent;
                return;
            }
            m_phase = Phase::Dragging;
        }
        host.UpdateMove(pt);
    }

    void TouchpadMove::OnReport(TouchpadMoveHost& host, const TouchpadContactState& touch, bool pinchEnabled)
    {
        if (Busy() && !IsSameTouch(touch))
        {
            Cancel(host);
        }
        if (touch.count == 0)
        {
            return;
        }

        const bool pinch = pinchEnabled && touch.pinchWidth > 0;
        const bool singleFingerMotion = touch.count == 1 && touch.movedInLastReport;

        switch (m_phase)
        {
        case Phase::Idle:
        case Phase::Armed:
            if (!host.IsModifierHeld() || !host.IsIdle())
            {
                Reset();
                return;
            }
            if (pinch)
            {
                POINT cursor{};
                if (!host.TryGetCursorPosition(cursor))
                {
                    return;
                }
                m_touchStartTick = touch.startTick;
                m_last = cursor;
                m_movePending = false;
                if (!host.BeginMove(cursor))
                {
                    m_phase = Phase::Spent;
                    return;
                }
                m_phase = Phase::Dragging;
                StartPinch(host, touch);
            }
            else if (singleFingerMotion)
            {
                if (m_phase == Phase::Idle)
                {
                    if (!host.TryGetCursorPosition(m_start))
                    {
                        return;
                    }
                    m_last = m_start;
                    m_touchStartTick = touch.startTick;
                    m_phase = Phase::Armed;
                }
                m_movePending = true;
            }
            else if (touch.count != 1)
            {
                Reset();
            }
            return;

        case Phase::Dragging:
            if (!host.IsMoveActive())
            {
                m_phase = Phase::Spent;
                m_movePending = false;
                return;
            }
            if (touch.count != 1)
            {
                m_movePending = false;
            }
            else if (singleFingerMotion)
            {
                m_movePending = true;
            }
            if (pinch && !m_pinchRefused)
            {
                StartPinch(host, touch);
            }
            return;

        case Phase::Pinching:
            if (!host.IsMoveActive())
            {
                m_phase = Phase::Spent;
                return;
            }
            if (pinch)
            {
                const SIZE minSize{ GetSystemMetrics(SM_CXMINTRACK), GetSystemMetrics(SM_CYMINTRACK) };
                const SIZE maxSize{ GetSystemMetrics(SM_CXMAXTRACK), GetSystemMetrics(SM_CYMAXTRACK) };
                m_lastRect = PinchRect(m_pinch, Map(touch.first), Map(touch.second), minSize, maxSize);
                host.UpdateRect(m_lastRect);
                return;
            }

            if (touch.count == 1)
            {
                POINT cursor{};
                if (host.TryGetCursorPosition(cursor))
                {
                    // Rebase at the surviving finger's cursor position.
                    m_last = cursor;
                    host.ContinueMove(cursor, m_lastRect);
                    m_phase = Phase::Dragging;
                }
            }
            // Three or more fingers: keep the last size until two or fewer touch.
            return;

        case Phase::Spent:
        default:
            return;
        }
    }

    void TouchpadMove::StartPinch(TouchpadMoveHost& host, const TouchpadContactState& touch)
    {
        POINT anchor{};
        if (!host.TryGetCursorPosition(anchor))
        {
            return;
        }
        RECT current{};
        if (!host.BeginPinch(&current))
        {
            m_pinchRefused = true; // fixed-size window: keep moving it
            return;
        }

        m_anchor = anchor;
        MONITORINFO monitor{ sizeof(monitor) };
        LONG screenWidth = GetSystemMetrics(SM_CXSCREEN);
        if (GetMonitorInfoW(MonitorFromPoint(m_anchor, MONITOR_DEFAULTTONEAREST), &monitor))
        {
            screenWidth = monitor.rcMonitor.right - monitor.rcMonitor.left;
        }
        m_scale = static_cast<double>(screenWidth) / touch.pinchWidth;
        m_padMid = POINT{ (touch.first.x + touch.second.x) / 2, (touch.first.y + touch.second.y) / 2 };

        m_pinch = PinchStart{ Map(touch.first), Map(touch.second), current };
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

    void TouchpadMove::OnTick(TouchpadMoveHost& host, const TouchpadContactState& touch)
    {
        if (!IsSameTouch(touch))
        {
            Cancel(host);
            return;
        }

        switch (m_phase)
        {
        case Phase::Armed:
            if (!host.IsModifierHeld() || !host.IsIdle() || !touch.movedRecently)
            {
                Reset();
            }
            else
            {
                SampleMove(host, touch);
            }
            break;

        case Phase::Dragging:
            if (!host.IsMoveActive())
            {
                m_phase = Phase::Spent;
                m_movePending = false;
            }
            else
            {
                SampleMove(host, touch);
            }
            break;

        case Phase::Pinching:
            if (!host.IsMoveActive())
            {
                m_phase = Phase::Spent;
            }
            break;

        case Phase::Idle:
        case Phase::Spent:
        default:
            break;
        }
    }
}
