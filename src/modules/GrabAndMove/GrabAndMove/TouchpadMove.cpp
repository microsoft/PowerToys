#include "pch.h"

#include "TouchpadMove.h"

#include <cmath>
#include <cstdlib>

namespace GrabAndMoveInput
{
    namespace
    {
        bool ReachedDragThreshold(POINT start, POINT point)
        {
            return std::abs(point.x - start.x) >= GetSystemMetrics(SM_CXDRAG) ||
                   std::abs(point.y - start.y) >= GetSystemMetrics(SM_CYDRAG);
        }

        constexpr double Midpoint(LONG first, LONG second)
        {
            return (static_cast<double>(first) + second) / 2.0;
        }
    }

    bool TouchpadMove::IsSameTouch(const TouchpadContactState& touch) const
    {
        return touch.count != 0 && touch.startTick == m_touchStartTick;
    }

    void TouchpadMove::Reset()
    {
        m_phase = Phase::Idle;
        m_movePending = false;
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
            if (!ReachedDragThreshold(m_start, pt))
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

    void TouchpadMove::OnReport(TouchpadMoveHost& host, const TouchpadContactState& touch, bool resizeEnabled)
    {
        if (!host.IsModifierHeld())
        {
            if (Busy())
            {
                Cancel(host);
            }
            return;
        }
        if (Busy() && !IsSameTouch(touch))
        {
            Cancel(host);
        }
        if (touch.count == 0)
        {
            return;
        }

        const bool singleFingerMotion = touch.count == 1 && touch.movedInLastReport && host.MoveEnabled();

        switch (m_phase)
        {
        case Phase::Idle:
        case Phase::Armed:
            if (!host.IsIdle())
            {
                Reset();
                return;
            }
            if (resizeEnabled && touch.twoFingerWidth > 0)
            {
                ArmResize(host, touch);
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
            if (!host.IsActive())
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
            return;

        case Phase::ResizeArmed:
        case Phase::Resizing:
        case Phase::ResizeRejected:
            if (!resizeEnabled || touch.count != 2)
            {
                Cancel(host);
            }
            else if (touch.twoFingerWidth > 0)
            {
                if (!IsSameResizeContacts(touch))
                {
                    // Rebase if a contact was replaced without an intervening lift report.
                    Cancel(host);
                    if (host.IsIdle())
                    {
                        ArmResize(host, touch);
                    }
                }
                else if (m_phase != Phase::ResizeRejected)
                {
                    if (m_pinching)
                    {
                        m_pinch.Sample(touch.first, touch.second);
                    }
                    else
                    {
                        m_resizePoint = ResizePoint(touch);
                    }
                }
            }
            return;

        case Phase::Spent:
        default:
            return;
        }
    }

    void TouchpadMove::ArmResize(TouchpadMoveHost& host, const TouchpadContactState& touch)
    {
        if (!host.TryGetCursorPosition(m_start))
        {
            Reset();
            return;
        }

        MONITORINFO monitor{ sizeof(monitor) };
        LONG screenWidth = GetSystemMetrics(SM_CXSCREEN);
        if (GetMonitorInfoW(MonitorFromPoint(m_start, MONITOR_DEFAULTTONEAREST), &monitor))
        {
            screenWidth = monitor.rcMonitor.right - monitor.rcMonitor.left;
        }

        m_resizeScale = static_cast<double>(screenWidth) / touch.twoFingerWidth;
        m_pinching = host.PinchSelected();
        if (m_pinching)
        {
            m_pinch.Start(touch.first, touch.second, m_resizeScale);
        }
        else
        {
            m_midpointX = Midpoint(touch.first.x, touch.second.x);
            m_midpointY = Midpoint(touch.first.y, touch.second.y);
        }
        m_firstResizeId = touch.firstId;
        m_secondResizeId = touch.secondId;
        m_resizePoint = m_last = m_start;
        m_touchStartTick = touch.startTick;
        m_movePending = false;
        m_phase = Phase::ResizeArmed;
    }

    bool TouchpadMove::IsSameResizeContacts(const TouchpadContactState& touch) const
    {
        return touch.twoFingerWidth > 0 &&
               ((touch.firstId == m_firstResizeId && touch.secondId == m_secondResizeId) ||
                (touch.firstId == m_secondResizeId && touch.secondId == m_firstResizeId));
    }

    POINT TouchpadMove::ResizePoint(const TouchpadContactState& touch) const
    {
        return POINT{
            m_start.x + std::lround((Midpoint(touch.first.x, touch.second.x) - m_midpointX) * m_resizeScale),
            m_start.y + std::lround((Midpoint(touch.first.y, touch.second.y) - m_midpointY) * m_resizeScale)
        };
    }

    void TouchpadMove::SampleResize(TouchpadMoveHost& host)
    {
        if (m_phase == Phase::ResizeArmed)
        {
            if (m_pinching ? !m_pinch.Ready() : !ReachedDragThreshold(m_start, m_resizePoint))
            {
                return;
            }
            if (!host.BeginResize(m_start))
            {
                m_phase = Phase::ResizeRejected;
                return;
            }
            m_phase = Phase::Resizing;
        }

        if (m_pinching)
        {
            m_pinch.Apply(host);
        }
        else if (m_last.x != m_resizePoint.x || m_last.y != m_resizePoint.y)
        {
            m_last = m_resizePoint;
            host.UpdateResize(m_last);
        }
    }

    void TouchpadMove::Cancel(TouchpadMoveHost& host)
    {
        const Phase phase = m_phase;
        Reset();
        if (!host.IsActive())
        {
            return;
        }
        if (phase == Phase::Dragging)
        {
            host.CompleteMove(m_last);
        }
        else if (phase == Phase::Resizing)
        {
            if (m_pinching)
            {
                m_pinch.Apply(host);
            }
            else if (m_last.x != m_resizePoint.x || m_last.y != m_resizePoint.y)
            {
                // Apply the last report even if the lift beat the next timer tick.
                host.UpdateResize(m_resizePoint);
            }
            host.CompleteResize();
        }
    }

    void TouchpadMove::OnTick(TouchpadMoveHost& host, const TouchpadContactState& touch, bool resizeEnabled)
    {
        if (!IsSameTouch(touch) || !host.IsModifierHeld())
        {
            Cancel(host);
            return;
        }

        switch (m_phase)
        {
        case Phase::Armed:
            if (!host.IsIdle() || !touch.movedRecently)
            {
                Reset();
            }
            else
            {
                SampleMove(host, touch);
            }
            break;

        case Phase::Dragging:
            if (!host.IsActive())
            {
                m_phase = Phase::Spent;
                m_movePending = false;
            }
            else
            {
                SampleMove(host, touch);
            }
            break;

        case Phase::ResizeArmed:
        case Phase::Resizing:
            if (!resizeEnabled || touch.count != 2)
            {
                Cancel(host);
            }
            else if (m_phase == Phase::ResizeArmed ? !host.IsIdle() : !host.IsActive())
            {
                m_phase = Phase::ResizeRejected;
            }
            else if (touch.twoFingerWidth > 0)
            {
                SampleResize(host);
            }
            break;

        case Phase::Idle:
        case Phase::ResizeRejected:
        case Phase::Spent:
        default:
            break;
        }
    }
}
