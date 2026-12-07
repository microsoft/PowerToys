#include "pch.h"

#include "TouchMove.h"

#include <windowsx.h>
#include <cstdlib>
#include <vector>

namespace GrabAndMoveInput
{
    namespace
    {
        constexpr wchar_t CATCHER_CLASS_NAME[] = L"GrabAndMove_TouchCatcher";
        // Window property the shell reads to not treat a window as a full-screen ("rude") app.
        constexpr wchar_t NON_RUDE_PROP[] = L"NonRudeHWND";
    }

    bool TouchMove::Create(HINSTANCE instance, TouchMoveHost* host)
    {
        if (m_window)
        {
            return true;
        }

        m_instance = instance;
        m_host = host;

        WNDCLASSEXW windowClass{};
        windowClass.cbSize = sizeof(windowClass);
        windowClass.lpfnWndProc = WndProc;
        windowClass.hInstance = instance;
        windowClass.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        windowClass.lpszClassName = CATCHER_CLASS_NAME;
        if (!RegisterClassExW(&windowClass))
        {
            return false;
        }

        // Alpha 1, not 0: invisible, but still hit-tested, so touch lands on it.
        m_window = CreateWindowExW(
            WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            CATCHER_CLASS_NAME,
            nullptr,
            WS_POPUP,
            0,
            0,
            1,
            1,
            nullptr,
            nullptr,
            instance,
            this);
        if (!m_window || !SetLayeredWindowAttributes(m_window, 0, 1, LWA_ALPHA))
        {
            Destroy();
            return false;
        }

        // A topmost window that covers a whole monitor counts for the shell as a
        // full-screen app, and the taskbar would hide while the catcher is shown.
        SetPropW(m_window, NON_RUDE_PROP, reinterpret_cast<HANDLE>(TRUE));
        // Touch screens attached or removed later.
        RegisterPointerDeviceNotifications(m_window, FALSE);
        RefreshTouchScreen();
        return true;
    }

    void TouchMove::Destroy()
    {
        if (m_window)
        {
            RemovePropW(m_window, NON_RUDE_PROP);
            DestroyWindow(m_window);
            m_window = nullptr;
        }
        if (m_instance)
        {
            UnregisterClassW(CATCHER_CLASS_NAME, m_instance);
        }
        m_visible = false;
        m_phase = Phase::None;
    }

    void TouchMove::RefreshTouchScreen()
    {
        m_hasTouchScreen = false;
        UINT32 count = 0;
        if (!GetPointerDevices(&count, nullptr) || count == 0)
        {
            return;
        }
        std::vector<POINTER_DEVICE_INFO> devices(count);
        if (!GetPointerDevices(&count, devices.data()))
        {
            return;
        }
        for (UINT32 i = 0; i < count; ++i)
        {
            if (devices[i].pointerDeviceType == POINTER_DEVICE_TYPE_TOUCH)
            {
                m_hasTouchScreen = true;
                return;
            }
        }
    }

    bool TouchMove::IsContactAlive() const
    {
        // If the pointer data is not available the state is uncertain: keep the
        // contact; WM_POINTERUP, cancel, capture loss or a mouse click end it.
        POINTER_INFO info{};
        return !GetPointerInfo(m_pointerId, &info) || (info.pointerFlags & POINTER_FLAG_INCONTACT) != 0;
    }

    void TouchMove::Update(bool enabled, bool pinchEnabled)
    {
        m_enabled = enabled;
        m_pinchEnabled = pinchEnabled;
        if (!m_window || !m_host)
        {
            return;
        }

        // Safety net: a contact the system dropped without WM_POINTERUP.
        if (IsContactInProgress() && !IsContactAlive())
        {
            EndContact(true);
        }

        const bool modifierHeld = m_host->IsModifierHeld();
        if (!modifierHeld)
        {
            m_suppressed = false;
            // Below the drag threshold when the modifier is released: no move.
            if (m_phase == Phase::Pending)
            {
                m_phase = Phase::None;
            }
        }

        const bool wanted =
            IsContactInProgress() ||
            (enabled && m_hasTouchScreen && !m_suppressed && modifierHeld && m_host->IsIdle());
        SetVisible(wanted);
    }

    void TouchMove::OnMouseButtonDown()
    {
        if (!m_window)
        {
            return;
        }
        if (IsContactInProgress())
        {
            EndContact(true);
        }
        if (m_visible)
        {
            m_suppressed = true;
            SetVisible(false);
        }
    }

    void TouchMove::SetVisible(bool visible)
    {
        if (visible == m_visible || !m_window)
        {
            return;
        }

        if (visible)
        {
            // On failure the state stays hidden, so the next update tries again.
            if (!SetWindowPos(
                    m_window,
                    HWND_TOPMOST,
                    GetSystemMetrics(SM_XVIRTUALSCREEN),
                    GetSystemMetrics(SM_YVIRTUALSCREEN),
                    GetSystemMetrics(SM_CXVIRTUALSCREEN),
                    GetSystemMetrics(SM_CYVIRTUALSCREEN),
                    SWP_NOACTIVATE | SWP_SHOWWINDOW))
            {
                return;
            }
        }
        else
        {
            ShowWindow(m_window, SW_HIDE);
        }
        m_visible = visible;
    }

    void TouchMove::StepAside()
    {
        m_phase = Phase::None;
        m_hasSecond = false;
        m_pinching = false;
        m_suppressed = true;
        SetVisible(false);
    }

    void TouchMove::EndContact(bool complete)
    {
        const Phase phase = m_phase;
        const bool pinching = m_pinching;
        m_phase = Phase::None;
        m_hasSecond = false;
        m_pinching = false;
        if (complete && phase == Phase::Active && m_host->IsMoveActive())
        {
            if (pinching)
            {
                m_host->CompleteRect(m_lastRect);
            }
            else
            {
                m_host->CompleteMove(m_last);
            }
        }
    }

    bool TouchMove::StartMove()
    {
        if (!BelowCatcher([&] { return m_host->BeginMove(m_start); }))
        {
            StepAside();
            return false;
        }
        m_phase = Phase::Active;
        return true;
    }

    void TouchMove::OnPointerDown(UINT32 pointerId, POINT pt)
    {
        POINTER_INPUT_TYPE type = PT_POINTER;
        const bool touch = GetPointerType(pointerId, &type) && type == PT_TOUCH;

        if (IsContactInProgress())
        {
            if (touch)
            {
                OnSecondFingerDown(pointerId, pt);
            }
            return; // one owner: other contacts do not take over
        }

        if (!touch)
        {
            // A pen (or anything else) is not handled here: get out of its way.
            StepAside();
            return;
        }

        if (!m_host->IsModifierHeld() || !m_host->IsIdle() ||
            !BelowCatcher([&] { return m_host->CanMoveAt(pt); }))
        {
            // Nothing to move there (taskbar, desktop...): the next touch reaches it.
            StepAside();
            return;
        }

        m_pointerId = pointerId;
        m_phase = Phase::Pending;
        m_start = pt;
        m_last = pt;
    }

    void TouchMove::OnSecondFingerDown(UINT32 pointerId, POINT pt)
    {
        if (!m_pinchEnabled || m_hasSecond || (m_phase != Phase::Pending && m_phase != Phase::Active))
        {
            return; // a third finger, or pinch is off: ignored
        }
        if (m_phase == Phase::Pending && !StartMove())
        {
            return;
        }

        RECT current{};
        if (!m_host->BeginPinch(&current))
        {
            return; // this window is not resized: keep moving with one finger
        }

        m_hasSecond = true;
        m_secondId = pointerId;
        m_secondLast = pt;
        m_pinching = true;
        m_pinch = PinchStart{ m_last, pt, current };
        m_lastRect = current;
    }

    void TouchMove::ApplyPinch()
    {
        if (!m_host->IsMoveActive())
        {
            // Ended elsewhere (modifier released): these touches are done.
            m_phase = Phase::Spent;
            m_pinching = false;
            return;
        }

        const SIZE minSize{ GetSystemMetrics(SM_CXMINTRACK), GetSystemMetrics(SM_CYMINTRACK) };
        const SIZE maxSize{ GetSystemMetrics(SM_CXMAXTRACK), GetSystemMetrics(SM_CYMAXTRACK) };
        m_lastRect = PinchRect(m_pinch, m_last, m_secondLast, minSize, maxSize);
        m_host->UpdateRect(m_lastRect);
    }

    // One of the two fingers lifted: the other one moves the window on.
    void TouchMove::EndPinch()
    {
        m_hasSecond = false;
        if (!m_pinching)
        {
            return;
        }
        m_pinching = false;
        if (m_phase == Phase::Active && m_host->IsMoveActive())
        {
            m_host->ContinueMove(m_last, m_lastRect);
        }
    }

    void TouchMove::OnPointerUpdate(UINT32 pointerId, POINT pt)
    {
        if (!IsContactInProgress())
        {
            return;
        }

        if (m_hasSecond && pointerId == m_secondId)
        {
            m_secondLast = pt;
            if (m_pinching && m_phase == Phase::Active)
            {
                ApplyPinch();
            }
            return;
        }
        if (pointerId != m_pointerId)
        {
            return;
        }

        m_last = pt;
        switch (m_phase)
        {
        case Phase::Pending:
            if (!m_host->IsModifierHeld())
            {
                m_phase = Phase::Spent;
                return;
            }
            if (std::abs(pt.x - m_start.x) < GetSystemMetrics(SM_CXDRAG) &&
                std::abs(pt.y - m_start.y) < GetSystemMetrics(SM_CYDRAG))
            {
                return;
            }
            if (StartMove())
            {
                m_host->UpdateMove(pt);
            }
            return;

        case Phase::Active:
            if (m_pinching)
            {
                ApplyPinch();
                return;
            }
            if (!m_host->IsMoveActive())
            {
                // Ended elsewhere (modifier released): this touch is done.
                m_phase = Phase::Spent;
                return;
            }
            m_host->UpdateMove(pt);
            return;

        default:
            return;
        }
    }

    void TouchMove::OnPointerUp(UINT32 pointerId, POINT pt)
    {
        if (!IsContactInProgress())
        {
            return;
        }

        if (m_hasSecond && pointerId == m_secondId)
        {
            m_secondLast = pt;
            EndPinch();
            return;
        }
        if (pointerId != m_pointerId)
        {
            return;
        }

        m_last = pt;
        if (m_hasSecond)
        {
            // The first finger lifted: the second one carries on.
            m_pointerId = m_secondId;
            m_last = m_secondLast;
            EndPinch();
            return;
        }
        EndContact(true);
    }

    // Canceled by the system or capture lost.
    void TouchMove::OnPointerLost(UINT32 pointerId)
    {
        if (!IsContactInProgress())
        {
            return;
        }
        if (m_hasSecond && pointerId == m_secondId)
        {
            EndPinch();
        }
        else if (pointerId == m_pointerId)
        {
            EndContact(true);
        }
    }

    LRESULT CALLBACK TouchMove::WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WM_NCCREATE)
        {
            const auto* create = reinterpret_cast<CREATESTRUCTW*>(lParam);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
        }

        auto* self = reinterpret_cast<TouchMove*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
        return self && self->m_host ? self->OnMessage(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    LRESULT TouchMove::OnMessage(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        const UINT32 pointerId = GET_POINTERID_WPARAM(wParam);
        const POINT pt{ GET_X_LPARAM(lParam), GET_Y_LPARAM(lParam) };

        switch (msg)
        {
        case WM_POINTERACTIVATE:
            return PA_NOACTIVATE;

        case WM_MOUSEACTIVATE:
            return MA_NOACTIVATE;

        // Handled without DefWindowProc, so the touch is not turned into mouse input.
        case WM_POINTERDOWN:
            OnPointerDown(pointerId, pt);
            Update(m_enabled, m_pinchEnabled);
            return 0;

        case WM_POINTERUPDATE:
            if (IS_POINTER_CANCELED_WPARAM(wParam))
            {
                OnPointerLost(pointerId);
            }
            else if (IS_POINTER_INCONTACT_WPARAM(wParam))
            {
                OnPointerUpdate(pointerId, pt);
            }
            return 0;

        case WM_POINTERUP:
            if (IS_POINTER_CANCELED_WPARAM(wParam))
            {
                OnPointerLost(pointerId);
            }
            else
            {
                OnPointerUp(pointerId, pt);
            }
            Update(m_enabled, m_pinchEnabled); // hide once the modifier is no longer held
            return 0;

        case WM_POINTERCAPTURECHANGED:
            OnPointerLost(pointerId);
            return 0;

        case WM_POINTERDEVICECHANGE:
            RefreshTouchScreen();
            return 0;

        default:
            break;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }
}