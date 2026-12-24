#include "pch.h"

#include "TouchMove.h"

#include <windowsx.h>
#include <cstdlib>
#include <numeric>

namespace GrabAndMoveInput
{
    namespace
    {
        constexpr wchar_t CATCHER_CLASS_NAME[] = L"GrabAndMove_TouchCatcher";
        // Window property the shell reads to not treat a window as a full-screen ("rude") app.
        constexpr wchar_t NON_RUDE_PROP[] = L"NonRudeHWND";

        bool ReachedDragThreshold(POINT start, POINT point)
        {
            return std::abs(point.x - start.x) >= GetSystemMetrics(SM_CXDRAG) ||
                   std::abs(point.y - start.y) >= GetSystemMetrics(SM_CYDRAG);
        }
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

    bool TouchMove::IsContactAlive(UINT32 pointerId)
    {
        // If the pointer data is not available the state is uncertain: keep the
        // contact; WM_POINTERUP, cancel, capture loss or a mouse click end it.
        POINTER_INFO info{};
        return !GetPointerInfo(pointerId, &info) || (info.pointerFlags & POINTER_FLAG_INCONTACT) != 0;
    }

    void TouchMove::Update(bool moveEnabled, TouchResizeMode resizeMode)
    {
        m_moveEnabled = moveEnabled;
        const bool changedMode = m_resizeMode != resizeMode;
        const bool enabled = moveEnabled || resizeMode != TouchResizeMode::Disabled;
        m_resizeMode = resizeMode;
        if (!m_window || !m_host)
        {
            return;
        }

        const bool modifierHeld = m_host->IsModifierHeld();
        // A resize requires both contacts. Also recover if Windows dropped one without an up event.
        if (IsContactInProgress() &&
            (!enabled || (!moveEnabled && m_phase == Phase::Moving) || !IsContactAlive(m_pointerId) ||
             (IsResizeGesture() && (changedMode || resizeMode == TouchResizeMode::Disabled ||
                                    !modifierHeld || !IsContactAlive(m_secondId)))))
        {
            EndContact();
        }

        if (!modifierHeld)
        {
            m_suppressed = false;
            // Below the drag threshold when the modifier is released: no move.
            if (m_phase == Phase::MovePending)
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
            EndContact();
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
        m_suppressed = true;
        SetVisible(false);
    }

    bool TouchMove::IsResizeGesture() const
    {
        return m_phase == Phase::ResizePending || m_phase == Phase::Resizing || m_phase == Phase::Pinching;
    }

    void TouchMove::EndContact()
    {
        const Phase phase = m_phase;
        m_phase = Phase::None;
        if (phase == Phase::Moving && m_host->IsActive())
        {
            m_host->CompleteMove(m_last);
        }
        else if (phase == Phase::Resizing && m_host->IsActive())
        {
            m_host->CompleteResize(m_last);
        }
        else if (phase == Phase::Pinching && m_host->IsActive())
        {
            m_host->CompletePinch(m_lastPinchRect);
        }
    }

    bool TouchMove::BeginPendingInteraction()
    {
        const bool resize = m_phase == Phase::ResizePending;
        if (!BelowCatcher([&] { return resize ? m_host->BeginResize(m_start) : m_host->BeginMove(m_start); }))
        {
            StepAside();
            return false;
        }
        m_phase = resize ? Phase::Resizing : Phase::Moving;
        return true;
    }

    void TouchMove::OnPointerDown(UINT32 pointerId, POINT pt)
    {
        POINTER_INPUT_TYPE type = PT_POINTER;
        const bool touch = GetPointerType(pointerId, &type) && type == PT_TOUCH;

        if (IsContactInProgress())
        {
            if (touch && pointerId != m_pointerId && m_host->IsModifierHeld())
            {
                if (m_resizeMode == TouchResizeMode::Pinch && (m_phase == Phase::MovePending || m_phase == Phase::Moving))
                {
                    StartPinch(pointerId, pt);
                }
                else if (m_resizeMode == TouchResizeMode::Drag && m_phase == Phase::MovePending)
                {
                    m_secondId = pointerId;
                    m_resizeOrigin.reset();
                    m_last = m_start;
                    m_phase = Phase::ResizePending;
                    UpdateResize(pointerId);
                }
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
        m_phase = Phase::MovePending;
        m_start = pt;
        m_last = pt;
    }

    std::optional<TouchMove::ResizeContacts> TouchMove::ReadResizeContacts(UINT32 pointerId)
    {
        // Read both fingers from the same frame so spreading them around a
        // stationary midpoint cannot appear to translate it.
        UINT32 count = 0;
        if (!GetPointerFrameInfo(pointerId, &count, nullptr) || count < 2)
        {
            return std::nullopt;
        }
        m_pointerFrame.resize(count);
        if (!GetPointerFrameInfo(pointerId, &count, m_pointerFrame.data()))
        {
            return std::nullopt;
        }

        const POINTER_INFO* first = nullptr;
        const POINTER_INFO* second = nullptr;
        for (UINT32 i = 0; i < count; ++i)
        {
            const auto& pointer = m_pointerFrame[i];
            if ((pointer.pointerFlags & (POINTER_FLAG_INCONTACT | POINTER_FLAG_CANCELED)) != POINTER_FLAG_INCONTACT)
            {
                continue;
            }
            if (pointer.pointerId == m_pointerId)
            {
                first = &pointer;
            }
            else if (pointer.pointerId == m_secondId)
            {
                second = &pointer;
            }
        }

        if (!first || !second)
        {
            return std::nullopt;
        }
        return ResizeContacts{ first->ptPixelLocation, second->ptPixelLocation };
    }

    void TouchMove::UpdateResize(UINT32 pointerId)
    {
        if (!m_host->IsModifierHeld() || (m_phase != Phase::ResizePending && !m_host->IsActive()))
        {
            EndContact();
            return;
        }
        const auto contacts = ReadResizeContacts(pointerId);
        if (!contacts)
        {
            return;
        }
        if (m_phase == Phase::Pinching)
        {
            ApplyPinch(*contacts);
            return;
        }
        const POINT midpoint{
            std::midpoint(contacts->first.x, contacts->second.x),
            std::midpoint(contacts->first.y, contacts->second.y)
        };
        if (!m_resizeOrigin)
        {
            m_resizeOrigin = midpoint;
            return;
        }
        const POINT pt{ m_start.x + (midpoint.x - m_resizeOrigin->x), m_start.y + (midpoint.y - m_resizeOrigin->y) };
        if (m_phase == Phase::ResizePending && (!ReachedDragThreshold(m_start, pt) || !BeginPendingInteraction()))
        {
            return;
        }
        if (pt.x != m_last.x || pt.y != m_last.y)
        {
            m_last = pt;
            m_host->UpdateDrag(pt);
        }
    }

    void TouchMove::StartPinch(UINT32 pointerId, POINT pt)
    {
        m_standalonePinch = !m_moveEnabled;
        if (m_standalonePinch)
        {
            if (!BelowCatcher([&] { return m_host->BeginStandalonePinch(m_start, m_lastPinchRect); }))
            {
                return;
            }
        }
        else if ((m_phase == Phase::MovePending && !BeginPendingInteraction()) || !m_host->BeginPinch(m_last, m_lastPinchRect))
        {
            return;
        }
        m_secondId = pointerId;
        m_secondLast = pt;
        m_pinchOrigin.reset();
        m_phase = Phase::Pinching;
        UpdateResize(pointerId);
    }

    void TouchMove::ApplyPinch(const ResizeContacts& contacts)
    {
        m_last = contacts.first;
        m_secondLast = contacts.second;
        if (!m_pinchOrigin)
        {
            m_pinchOrigin = PinchStart{ m_last, m_secondLast, m_lastPinchRect };
            return;
        }
        const SIZE minSize{ GetSystemMetrics(SM_CXMINTRACK), GetSystemMetrics(SM_CYMINTRACK) };
        const SIZE maxSize{ GetSystemMetrics(SM_CXMAXTRACK), GetSystemMetrics(SM_CYMAXTRACK) };
        const RECT rect = PinchRect(*m_pinchOrigin, m_last, m_secondLast, minSize, maxSize);
        if (!EqualRect(&rect, &m_lastPinchRect))
        {
            m_lastPinchRect = rect;
            m_host->UpdatePinch(rect);
        }
    }

    void TouchMove::EndPinch(UINT32 liftedId)
    {
        if (m_standalonePinch || !m_moveEnabled || !m_host->IsActive() || !m_host->IsModifierHeld())
        {
            EndContact();
            return;
        }
        if (liftedId == m_pointerId)
        {
            m_pointerId = m_secondId;
            m_last = m_secondLast;
        }
        m_phase = Phase::Moving;
        m_host->ResumeMoveAfterPinch(m_last, m_lastPinchRect);
    }

    void TouchMove::OnPointerUpdate(UINT32 pointerId, POINT pt)
    {
        if (!IsContactInProgress())
        {
            return;
        }

        if (IsResizeGesture())
        {
            if (pointerId == m_pointerId || pointerId == m_secondId)
            {
                UpdateResize(pointerId);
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
        case Phase::MovePending:
            if (!m_host->IsModifierHeld())
            {
                m_phase = Phase::Spent;
                return;
            }
            if (m_moveEnabled && ReachedDragThreshold(m_start, pt) && BeginPendingInteraction())
            {
                m_host->UpdateDrag(pt);
            }
            return;

        case Phase::Moving:
            if (!m_host->IsActive())
            {
                // Ended elsewhere (modifier released): this touch is done.
                m_phase = Phase::Spent;
                return;
            }
            m_host->UpdateDrag(pt);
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

        if (IsResizeGesture())
        {
            if (pointerId == m_pointerId || pointerId == m_secondId)
            {
                if (m_phase == Phase::Pinching)
                {
                    EndPinch(pointerId);
                }
                else
                {
                    EndContact();
                }
            }
            return;
        }
        if (pointerId == m_pointerId)
        {
            m_last = pt;
            EndContact();
        }
    }

    // Canceled by the system or capture lost.
    void TouchMove::OnPointerLost(UINT32 pointerId)
    {
        if (!IsContactInProgress())
        {
            return;
        }
        if (pointerId == m_pointerId || (IsResizeGesture() && pointerId == m_secondId))
        {
            EndContact();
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
            Update(m_moveEnabled, m_resizeMode);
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
            Update(m_moveEnabled, m_resizeMode); // hide once the modifier is no longer held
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