#include "pch.h"

#include "Dimmer.h"
#include "DimmerLogic.h"
#include "trace.h"

#include <common/utils/game_mode.h>
#include <common/utils/winapi_error.h>

namespace
{
    constexpr wchar_t CONTROLLER_CLASS_NAME[] = L"PowerToys_Dimmer_Controller";
    constexpr wchar_t OVERLAY_CLASS_NAME[] = L"PowerToys_Dimmer_Overlay";

    constexpr UINT WM_DIMMER_TOGGLE = WM_APP + 1;
    constexpr UINT WM_DIMMER_SETTINGS = WM_APP + 2;

    constexpr UINT Z_ORDER_ONLY = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER;

    // Shell surfaces that take the focus for a moment. The window used before them stays bright.
    constexpr std::array SHELL_WINDOW_CLASSES = {
        L"Shell_TrayWnd", // Taskbar
        L"Shell_SecondaryTrayWnd", // Taskbar on other monitors
        L"NotifyIconOverflowWindow", // Tray overflow (Windows 10)
        L"TopLevelWindowForOverflowXamlIsland", // Tray overflow (Windows 11)
        L"Windows.UI.Core.CoreWindow", // Start, Search, Notification Center
        L"ControlCenterWindow", // Quick Settings
        L"XamlExplorerHostIslandWindow", // Alt+Tab and Task View (Windows 11)
        L"MultitaskingViewFrame", // Alt+Tab and Task View (Windows 10)
        L"ForegroundStaging", // Shown while switching tasks
    };

    // There is one Dimmer per thread; window and event callbacks use this to reach it.
    thread_local Dimmer* t_dimmer = nullptr;

    bool HasClass(HWND window, const wchar_t* className)
    {
        wchar_t buffer[256]{};
        GetClassNameW(window, buffer, ARRAYSIZE(buffer));
        return wcscmp(buffer, className) == 0;
    }

    bool IsShellWindow(HWND window)
    {
        return std::any_of(SHELL_WINDOW_CLASSES.begin(), SHELL_WINDOW_CLASSES.end(), [window](const wchar_t* name) { return HasClass(window, name); });
    }

    bool IsTaskbar(HWND window)
    {
        return HasClass(window, L"Shell_TrayWnd") || HasClass(window, L"Shell_SecondaryTrayWnd");
    }

    // Whether focusing this shell surface means the taskbar is in use. The task switcher doesn't count.
    // On Windows 11 it shares its window class with Task View, so only the held Alt key tells them apart.
    bool UsesTaskbar(HWND window)
    {
        if (HasClass(window, L"XamlExplorerHostIslandWindow") || HasClass(window, L"MultitaskingViewFrame"))
        {
            return (GetAsyncKeyState(VK_MENU) & 0x8000) == 0;
        }

        return !HasClass(window, L"ForegroundStaging");
    }

    bool IsDesktop(HWND window)
    {
        return window == GetShellWindow() || HasClass(window, L"Progman") || HasClass(window, L"WorkerW");
    }

    bool IsOwnProcessWindow(HWND window)
    {
        DWORD processId = 0;
        GetWindowThreadProcessId(window, &processId);
        return processId == GetCurrentProcessId();
    }

    bool IsCloaked(HWND window)
    {
        DWORD cloaked = 0;
        return SUCCEEDED(DwmGetWindowAttribute(window, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && cloaked != 0;
    }

    bool IsOnScreen(HWND window)
    {
        return window && IsWindowVisible(window) && !IsIconic(window) && !IsCloaked(window);
    }

    bool IsTopmost(HWND window)
    {
        return (GetWindowLongPtrW(window, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
    }

    // The layer of the z-order a window is in. Windows keeps its own surfaces in layers above the regular
    // one. There is no documented function for this; returns 0 if the undocumented one is missing.
    DWORD WindowBand(HWND window)
    {
        using GetWindowBandFunction = BOOL(WINAPI*)(HWND, DWORD*);
        static const auto getWindowBand = reinterpret_cast<GetWindowBandFunction>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetWindowBand"));

        DWORD band = 0;
        return getWindowBand && getWindowBand(window, &band) ? band : 0;
    }

    // The next visible window in the z-order; `direction` is GW_HWNDNEXT (below) or GW_HWNDPREV (above).
    HWND NextVisible(HWND window, UINT direction)
    {
        do
        {
            window = GetWindow(window, direction);
        } while (window && !IsWindowVisible(window));

        return window;
    }

    bool IsBelow(HWND window, HWND reference)
    {
        for (HWND next = GetWindow(reference, GW_HWNDNEXT); next; next = GetWindow(next, GW_HWNDNEXT))
        {
            if (next == window)
            {
                return true;
            }
        }

        return false;
    }

    bool HasArea(HWND window)
    {
        RECT rect{};
        return GetWindowRect(window, &rect) && !IsRectEmpty(&rect);
    }

    // The window the overlays go beneath: the active one, or the lowest of its owners, so that
    // the windows behind a dialog stay bright with it.
    HWND LowestBrightWindow(HWND window)
    {
        // Some dialogs, like the one that empties the Recycle Bin, are owned by the desktop or the
        // taskbar. Going beneath such an owner would leave nothing dimmed.
        for (HWND owner = GetWindow(window, GW_OWNER); owner && IsOnScreen(owner) && !IsDesktop(owner) && !IsShellWindow(owner); owner = GetWindow(owner, GW_OWNER))
        {
            // Helper windows without a size have nothing to keep bright and can be anywhere in the z-order.
            if (HasArea(owner))
            {
                window = owner;
            }
        }

        return window;
    }

    // Returns the monitor the window is covering in full screen, or nullptr.
    HMONITOR FullscreenMonitor(HWND window)
    {
        if (!IsOnScreen(window))
        {
            return nullptr;
        }

        // A maximized window can cover the monitor too, for example when the taskbar auto-hides.
        if (IsZoomed(window) && (GetWindowLongPtrW(window, GWL_STYLE) & WS_CAPTION) == WS_CAPTION)
        {
            return nullptr;
        }

        const HMONITOR monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONULL);
        MONITORINFO info{ .cbSize = sizeof(info) };
        RECT rect{};
        if (monitor && GetMonitorInfoW(monitor, &info) && GetWindowRect(window, &rect) && DimmerLogic::Covers(rect, info.rcMonitor))
        {
            return monitor;
        }

        return nullptr;
    }

    // Shows the overlay below the reference window and verifies that this is where it ended up.
    bool InsertBelow(HWND overlay, HWND reference)
    {
        SetWindowPos(overlay, reference, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_SHOWWINDOW);
        return IsBelow(overlay, reference);
    }

    // Puts the overlay directly beneath the reference window. Returns false if that was refused.
    bool PlaceBelow(HWND overlay, HWND reference)
    {
        if (IsWindowVisible(overlay) && NextVisible(reference, GW_HWNDNEXT) == overlay)
        {
            return true;
        }

        // Never risk dimming the window being used: report failure unless the overlay ended up below it.
        return InsertBelow(overlay, reference);
    }

    bool IsOverlay(HWND window)
    {
        return HasClass(window, OVERLAY_CLASS_NAME);
    }

    // True if only always-on-top windows and other overlays are above the overlay.
    bool IsOnTop(HWND overlay)
    {
        if (!IsWindowVisible(overlay) || IsTopmost(overlay))
        {
            return false;
        }

        for (HWND above = NextVisible(overlay, GW_HWNDPREV); above; above = NextVisible(above, GW_HWNDPREV))
        {
            if (!IsTopmost(above) && !IsOverlay(above))
            {
                return false;
            }
        }

        return true;
    }

    // Puts the overlay above all regular windows, but below the always-on-top ones.
    void PlaceOnTop(HWND overlay)
    {
        if (IsOnTop(overlay))
        {
            return;
        }

        SetWindowPos(overlay, HWND_TOPMOST, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_SHOWWINDOW);
        SetWindowPos(overlay, HWND_NOTOPMOST, 0, 0, 0, 0, Z_ORDER_ONLY);
    }

    // Puts the overlay directly above the target. Returns false if that was refused.
    bool PlaceAbove(HWND overlay, HWND target)
    {
        const HWND above = NextVisible(target, GW_HWNDPREV);

        // Overlays of other monitors may be in between. They don't overlap this one.
        for (HWND next = above; next && IsOverlay(next); next = NextVisible(next, GW_HWNDPREV))
        {
            if (next == overlay)
            {
                return true;
            }
        }

        const bool topmost = IsTopmost(target);
        if (above && IsTopmost(above) == topmost)
        {
            return InsertBelow(overlay, above) && IsTopmost(overlay) == topmost;
        }

        // The target is the highest window of its band.
        if (topmost)
        {
            return SetWindowPos(overlay, HWND_TOPMOST, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_SHOWWINDOW);
        }

        PlaceOnTop(overlay);
        return true;
    }

    // An owned window stays above its owner. Windows also raises it along when it raises the taskbar out
    // of reach of other windows, which it does while Start, Search or Task View is open.
    void SetOwner(HWND overlay, HWND taskbar)
    {
        if (GetWindow(overlay, GW_OWNER) != taskbar)
        {
            SetWindowLongPtrW(overlay, GWLP_HWNDPARENT, reinterpret_cast<LONG_PTR>(taskbar));
        }
    }

    // Shows one taskbar overlay and hides the other in the same screen update, so that the taskbar doesn't
    // flicker while one takes over from the other.
    void Swap(HWND replacement, HWND retired, HWND taskbar)
    {
        HWND above = NextVisible(taskbar, GW_HWNDPREV);
        if (above == retired)
        {
            above = NextVisible(above, GW_HWNDPREV);
        }

        HDWP positions = BeginDeferWindowPos(2);
        if (positions)
        {
            positions = DeferWindowPos(positions, replacement, above && IsTopmost(above) ? above : HWND_TOPMOST, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_SHOWWINDOW);
        }

        if (positions)
        {
            positions = DeferWindowPos(positions, retired, nullptr, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_NOZORDER | SWP_HIDEWINDOW);
        }

        if (positions)
        {
            EndDeferWindowPos(positions);
        }
    }

    void MoveOverlay(HWND overlay, const RECT& rect)
    {
        RECT current{};
        if (GetWindowRect(overlay, &current) && !EqualRect(&current, &rect))
        {
            SetWindowPos(overlay, nullptr, rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top, SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    // The window hosting the desktop icons, which is Progman or one of the WorkerW windows.
    HWND FindDesktop()
    {
        const HWND shell = GetShellWindow();
        if (FindWindowExW(shell, nullptr, L"SHELLDLL_DefView", nullptr))
        {
            return shell;
        }

        for (HWND worker = FindWindowExW(nullptr, nullptr, L"WorkerW", nullptr); worker; worker = FindWindowExW(nullptr, worker, L"WorkerW", nullptr))
        {
            if (FindWindowExW(worker, nullptr, L"SHELLDLL_DefView", nullptr))
            {
                return worker;
            }
        }

        return shell;
    }

    HWND FindTaskbar(HMONITOR monitor)
    {
        for (const auto className : { L"Shell_TrayWnd", L"Shell_SecondaryTrayWnd" })
        {
            for (HWND taskbar = FindWindowExW(nullptr, nullptr, className, nullptr); taskbar; taskbar = FindWindowExW(nullptr, taskbar, className, nullptr))
            {
                if (MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST) == monitor)
                {
                    return taskbar;
                }
            }
        }

        return nullptr;
    }
}

Dimmer::Dimmer(HINSTANCE instance, const DimmerSettings& settings) :
    m_instance(instance),
    m_settings(settings)
{
    std::promise<HWND> ready;
    auto window = ready.get_future();
    m_thread = std::thread(&Dimmer::Run, this, std::move(ready));
    m_window = window.get();
}

Dimmer::~Dimmer()
{
    if (m_window)
    {
        PostMessageW(m_window, WM_CLOSE, 0, 0);
    }

    m_thread.join();
}

void Dimmer::Toggle() const noexcept
{
    PostMessageW(m_window, WM_DIMMER_TOGGLE, 0, 0);
}

void Dimmer::UpdateSettings(const DimmerSettings& settings) const
{
    auto copy = std::make_unique<DimmerSettings>(settings);
    if (PostMessageW(m_window, WM_DIMMER_SETTINGS, 0, reinterpret_cast<LPARAM>(copy.get())))
    {
        copy.release(); // owned by the message now
    }
}

void Dimmer::Run(std::promise<HWND> ready)
{
    t_dimmer = this;

    WNDCLASSEXW controllerClass{ .cbSize = sizeof(controllerClass) };
    controllerClass.lpfnWndProc = WndProc;
    controllerClass.hInstance = m_instance;
    controllerClass.lpszClassName = CONTROLLER_CLASS_NAME;
    RegisterClassExW(&controllerClass);

    WNDCLASSEXW overlayClass{ .cbSize = sizeof(overlayClass) };
    overlayClass.lpfnWndProc = WndProc;
    overlayClass.hInstance = m_instance;
    overlayClass.hbrBackground = static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH));
    overlayClass.lpszClassName = OVERLAY_CLASS_NAME;
    RegisterClassExW(&overlayClass);

    // A hidden top-level window, because message-only windows do not receive display change broadcasts.
    const HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, CONTROLLER_CLASS_NAME, L"", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, m_instance, nullptr);
    if (window)
    {
        // Sent by Explorer when it restarts, possibly at a lower integrity level than ours.
        m_taskbarCreatedMessage = RegisterWindowMessageW(L"TaskbarCreated");
        ChangeWindowMessageFilterEx(window, m_taskbarCreatedMessage, MSGFLT_ALLOW, nullptr);
    }
    else
    {
        Logger::error(L"Failed to create the Dimmer window. {}", get_last_error_or_default(GetLastError()));
    }

    ready.set_value(window);

    MSG message{};
    while (window && GetMessageW(&message, nullptr, 0, 0) > 0)
    {
        DispatchMessageW(&message);
    }

    // The runner may unload the DLL, so the classes must not outlive the thread.
    UnregisterClassW(OVERLAY_CLASS_NAME, m_instance);
    UnregisterClassW(CONTROLLER_CLASS_NAME, m_instance);
    t_dimmer = nullptr;
}

LRESULT CALLBACK Dimmer::WndProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) noexcept
{
    if (message == WM_NCHITTEST)
    {
        return HTTRANSPARENT;
    }

    if (t_dimmer && HasClass(window, CONTROLLER_CLASS_NAME))
    {
        return t_dimmer->HandleMessage(window, message, wparam, lparam);
    }

    return DefWindowProcW(window, message, wparam, lparam);
}

LRESULT Dimmer::HandleMessage(HWND window, UINT message, WPARAM wparam, LPARAM lparam) noexcept
{
    switch (message)
    {
    case WM_DIMMER_TOGGLE:
        if (m_active)
        {
            Deactivate();
        }
        else if (!IsSuppressedByGameMode())
        {
            Activate();
        }
        return 0;

    case WM_DIMMER_SETTINGS:
        m_settings = *std::unique_ptr<DimmerSettings>(reinterpret_cast<DimmerSettings*>(lparam));
        ApplyOpacity();
        Update();
        Logger::info(
            L"Applied Dimmer settings. Dimming is {}, strength {}, extra desktop dimming {}, taskbar dimming mode {}, extra taskbar dimming {}, always dim desktop {}",
            m_active ? L"on" : L"off",
            m_settings.strength,
            m_settings.extraDesktopDimming,
            static_cast<int>(m_settings.taskbarDimming),
            m_settings.extraTaskbarDimming,
            m_settings.alwaysDimDesktop);
        return 0;

    case WM_DISPLAYCHANGE:
    case WM_SETTINGCHANGE: // the work area changes with the taskbar
        Update();
        return 0;

    case WM_CLOSE:
        Deactivate();
        DestroyWindow(window);
        return 0;

    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    }

    if (message == m_taskbarCreatedMessage)
    {
        Update();
    }

    return DefWindowProcW(window, message, wparam, lparam);
}

void CALLBACK Dimmer::WinEventProc(HWINEVENTHOOK, DWORD event, HWND window, LONG object, LONG child, DWORD, DWORD) noexcept
{
    if (t_dimmer)
    {
        t_dimmer->HandleWinEvent(event, window, object, child);
    }
}

void Dimmer::HandleWinEvent(DWORD event, HWND window, LONG object, LONG child)
{
    switch (event)
    {
    case EVENT_SYSTEM_FOREGROUND:
    case EVENT_SYSTEM_MINIMIZESTART:
    case EVENT_SYSTEM_MINIMIZEEND:
        Update();
        break;

    case EVENT_OBJECT_REORDER:
        // Top-level windows changed their z-order, e.g. the taskbar moved above its overlay.
        if (window == GetDesktopWindow())
        {
            Update();
        }
        break;

    default:
        // The remaining events are frequent, so only the active window, the taskbars and a foreground
        // window that may only now be showing up matter.
        if (object != OBJID_WINDOW || child != CHILDID_SELF || !window || (window != m_activeWindow && window != GetForegroundWindow() && !IsTaskbar(window)))
        {
            break;
        }

        // Moving or resizing the active window only matters when it enters or leaves full screen.
        if (event == EVENT_OBJECT_LOCATIONCHANGE && window == m_activeWindow && FullscreenMonitor(window) == m_fullscreenMonitor)
        {
            break;
        }

        Update();
        break;
    }
}

void Dimmer::Activate()
{
    m_active = true;

    constexpr std::pair<DWORD, DWORD> events[] = {
        { EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND },
        { EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND },
        { EVENT_OBJECT_DESTROY, EVENT_OBJECT_REORDER }, // destroy, show, hide, reorder
        { EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE },
        { EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED },
    };

    for (const auto& [first, last] : events)
    {
        if (const auto hook = SetWinEventHook(first, last, nullptr, WinEventProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS))
        {
            m_hooks.push_back(hook);
        }
        else
        {
            Logger::error(L"Failed to set a Dimmer event hook. {}", get_last_error_or_default(GetLastError()));
        }
    }

    Update();
    Trace::ToggleDimming(true);
}

void Dimmer::Deactivate()
{
    if (!m_active)
    {
        return;
    }

    m_active = false;
    for (const auto hook : m_hooks)
    {
        UnhookWinEvent(hook);
    }

    m_hooks.clear();
    DestroyOverlays();
    m_activeWindow = nullptr;
    m_fullscreenMonitor = nullptr;
    m_usedTaskbarMonitor = nullptr;
    m_desktopInUse = false;
    Trace::ToggleDimming(false);
}

bool Dimmer::IsSuppressedByGameMode() const
{
    return m_settings.doNotActivateOnGameMode && detect_game_mode();
}

void Dimmer::Update()
{
    if (!m_active)
    {
        return;
    }

    if (IsSuppressedByGameMode())
    {
        HideOverlays();
        return;
    }

    const HWND foreground = GetForegroundWindow();
    // Tray menus, for example, give the focus to a hidden window. That doesn't take the highlight.
    if (IsOnScreen(foreground) && HasArea(foreground) && !IsOwnProcessWindow(foreground))
    {
        if (!IsShellWindow(foreground))
        {
            m_usedTaskbarMonitor = nullptr;

            // The desktop never takes the highlight away from the last used window.
            m_desktopInUse = IsDesktop(foreground);
            if (!m_desktopInUse)
            {
                m_activeWindow = foreground;
            }
        }
        else if (UsesTaskbar(foreground))
        {
            m_usedTaskbarMonitor = MonitorFromWindow(foreground, MONITOR_DEFAULTTONEAREST);
        }
    }

    m_fullscreenMonitor = FullscreenMonitor(m_activeWindow);

    if (m_desktopInUse && !m_settings.alwaysDimDesktop)
    {
        HideOverlays();
        return;
    }

    SyncMonitors();

    HWND reference = IsOnScreen(m_activeWindow) ? LowestBrightWindow(m_activeWindow) : nullptr;

    // The overlays never join the always-on-top windows, so that none of those is ever dimmed.
    // An active window among them is above every overlay already.
    if (reference && IsTopmost(reference))
    {
        reference = nullptr;
    }

    // Without a window to go beneath, the overlays go on top of the regular windows.
    for (const auto& monitor : m_monitors)
    {
        if (!reference)
        {
            PlaceOnTop(monitor.overlay);
        }
        else if (PlaceBelow(monitor.overlay, reference))
        {
            reference = monitor.overlay;
        }
        else
        {
            // Windows may refuse to order against a window, for example one in a higher z-order
            // band. Keep dimming from the top if that still leaves the window clear.
            PlaceOnTop(monitor.overlay);
            if (!IsBelow(monitor.overlay, reference))
            {
                ShowWindow(monitor.overlay, SW_HIDE);
            }
        }
    }

    const HWND desktop = FindDesktop();
    for (auto& monitor : m_monitors)
    {
        if (m_settings.taskbarDimming == TaskbarDimming::Never)
        {
            // Nothing to dim, no layer attached to the taskbar.
            if (monitor.taskbarOverlay)
            {
                DestroyWindow(monitor.taskbarOverlay);
                monitor.taskbarOverlay = nullptr;
            }
        }
        else
        {
            UpdateTaskbarOverlay(monitor);
        }

        if (m_settings.extraDesktopDimming <= 0)
        {
            // No extra dimming, no extra layer.
            if (monitor.desktopOverlay)
            {
                DestroyWindow(monitor.desktopOverlay);
                monitor.desktopOverlay = nullptr;
            }

            continue;
        }

        if (!monitor.desktopOverlay)
        {
            monitor.desktopOverlay = CreateOverlay(monitor.rect);
            ApplyOpacity();
        }

        if (!desktop || !PlaceAbove(monitor.desktopOverlay, desktop))
        {
            ShowWindow(monitor.desktopOverlay, SW_HIDE);
        }
    }
}

void Dimmer::UpdateTaskbarOverlay(Monitor& monitor)
{
    // Restarting Explorer takes the overlay down along with the taskbar that owned it.
    if (!IsWindow(monitor.taskbarOverlay))
    {
        monitor.taskbarOverlay = CreateOverlay({});
        ApplyOpacity();
    }

    const HWND taskbar = FindTaskbar(monitor.handle);
    const bool inUse = m_usedTaskbarMonitor == monitor.handle;

    // A full screen window covers the taskbar, unless the taskbar is brought up over it.
    RECT rect{};
    const bool onScreen = taskbar && IsWindowVisible(taskbar) && IsTopmost(taskbar) &&
                          (m_fullscreenMonitor != monitor.handle || inUse) &&
                          GetWindowRect(taskbar, &rect) && IntersectRect(&rect, &rect, &monitor.rect);

    if (!onScreen || (inUse && m_settings.taskbarDimming == TaskbarDimming::WhenInactive))
    {
        ShowWindow(monitor.taskbarOverlay, SW_HIDE);
        return;
    }

    // While the taskbar is raised, the overlay stays as it is. Changing its owner then would leave it
    // behind the taskbar.
    const DWORD regularBand = WindowBand(m_window);
    const bool raised = WindowBand(taskbar) != regularBand;
    if (!raised)
    {
        // Windows raises the overlay along with the taskbar, but doesn't bring it back down, where it
        // would dim the always-on-top windows. Only a new window starts in the regular band again.
        HWND retired{};
        if (WindowBand(monitor.taskbarOverlay) != regularBand)
        {
            retired = monitor.taskbarOverlay;
            monitor.taskbarOverlay = CreateOverlay(rect);
            ApplyOpacity();
        }

        SetOwner(monitor.taskbarOverlay, taskbar);
        if (retired)
        {
            Swap(monitor.taskbarOverlay, retired, taskbar);
            DestroyWindow(retired);
        }
    }

    MoveOverlay(monitor.taskbarOverlay, rect);

    // An owned overlay is above the taskbar wherever it is. While Explorer raises the taskbar, and if the
    // overlay can't be put directly above it, the overlay is only shown, as reordering it would flicker.
    const bool owned = GetWindow(monitor.taskbarOverlay, GW_OWNER) != nullptr;
    if ((raised && owned) || !PlaceAbove(monitor.taskbarOverlay, taskbar))
    {
        const UINT keepOrder = owned ? SWP_NOZORDER : 0;
        SetWindowPos(monitor.taskbarOverlay, HWND_TOPMOST, 0, 0, 0, 0, Z_ORDER_ONLY | SWP_SHOWWINDOW | keepOrder);
    }
}

void Dimmer::SyncMonitors()
{
    std::vector<Monitor> monitors;
    EnumDisplayMonitors(
        nullptr,
        nullptr,
        [](HMONITOR handle, HDC, LPRECT rect, LPARAM data) -> BOOL {
            reinterpret_cast<std::vector<Monitor>*>(data)->push_back({ .handle = handle, .rect = *rect });
            return TRUE;
        },
        reinterpret_cast<LPARAM>(&monitors));

    const bool unchanged = std::equal(monitors.begin(), monitors.end(), m_monitors.begin(), m_monitors.end(), [](const Monitor& current, const Monitor& previous) {
        // Overlays left behind on another virtual desktop are cloaked and have to be recreated.
        return current.handle == previous.handle && EqualRect(&current.rect, &previous.rect) && !IsCloaked(previous.overlay);
    });

    if (unchanged)
    {
        return;
    }

    DestroyOverlays();
    for (auto& monitor : monitors)
    {
        monitor.overlay = CreateOverlay(monitor.rect);
    }

    m_monitors = std::move(monitors);
    ApplyOpacity();
}

HWND Dimmer::CreateOverlay(const RECT& rect) const
{
    const HWND overlay = CreateWindowExW(
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        OVERLAY_CLASS_NAME,
        L"",
        WS_POPUP,
        rect.left,
        rect.top,
        rect.right - rect.left,
        rect.bottom - rect.top,
        nullptr,
        nullptr,
        m_instance,
        nullptr);

    if (!overlay)
    {
        Logger::error(L"Failed to create a Dimmer overlay. {}", get_last_error_or_default(GetLastError()));
        return nullptr;
    }

    // Show and hide instantly, and stay in place during Aero Peek.
    const BOOL enabled = TRUE;
    DwmSetWindowAttribute(overlay, DWMWA_TRANSITIONS_FORCEDISABLED, &enabled, sizeof(enabled));
    DwmSetWindowAttribute(overlay, DWMWA_EXCLUDED_FROM_PEEK, &enabled, sizeof(enabled));
    return overlay;
}

void Dimmer::ApplyOpacity() const
{
    const BYTE alpha = DimmerLogic::AlphaFromPercent(m_settings.strength);
    const BYTE taskbarAlpha = DimmerLogic::CombinedAlpha(m_settings.strength, m_settings.extraTaskbarDimming);
    const BYTE desktopAlpha = DimmerLogic::AlphaFromPercent(m_settings.extraDesktopDimming);
    for (const auto& monitor : m_monitors)
    {
        SetLayeredWindowAttributes(monitor.overlay, 0, alpha, LWA_ALPHA);
        SetLayeredWindowAttributes(monitor.taskbarOverlay, 0, taskbarAlpha, LWA_ALPHA);
        SetLayeredWindowAttributes(monitor.desktopOverlay, 0, desktopAlpha, LWA_ALPHA);
    }
}

void Dimmer::HideOverlays() const
{
    for (const auto& monitor : m_monitors)
    {
        ShowWindow(monitor.overlay, SW_HIDE);
        ShowWindow(monitor.desktopOverlay, SW_HIDE);
        ShowWindow(monitor.taskbarOverlay, SW_HIDE);
    }
}

void Dimmer::DestroyOverlays()
{
    for (const auto& monitor : m_monitors)
    {
        DestroyWindow(monitor.overlay);
        DestroyWindow(monitor.desktopOverlay);
        DestroyWindow(monitor.taskbarOverlay);
    }

    m_monitors.clear();
}
