#pragma once

#include <algorithm>
#include <cmath>

namespace GrabAndMoveInput
{
    // Activated only by the user's pinch selection. Translation never selects a gesture.
    class TouchpadPinch
    {
    public:
        void Start(POINT a, POINT b, double pixelsPerUnit)
        {
            m_width = Span(a.x, b.x);
            m_height = Span(a.y, b.y);
            m_scale = pixelsPerUnit;
            m_delta = {};
            m_applied = {};
        }

        void Sample(POINT a, POINT b)
        {
            m_delta = { std::lround((Span(a.x, b.x) - m_width) * m_scale),
                        std::lround((Span(a.y, b.y) - m_height) * m_scale) };
        }

        bool Ready() const
        {
            return std::abs(m_delta.cx) >= GetSystemMetrics(SM_CXDRAG) ||
                   std::abs(m_delta.cy) >= GetSystemMetrics(SM_CYDRAG);
        }

        template<typename Host>
        void Apply(Host& host)
        {
            if (m_delta.cx != m_applied.cx || m_delta.cy != m_applied.cy)
            {
                m_applied = m_delta;
                host.UpdatePinch(m_delta);
            }
        }

    private:
        static double Span(LONG a, LONG b) { return std::abs(static_cast<double>(a) - b); }

        double m_width = 0;
        double m_height = 0;
        double m_scale = 1;
        SIZE m_delta{};
        SIZE m_applied{};
    };
}
