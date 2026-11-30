// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "../../../interface/powertoy_module_interface.h"
#include "../../../common/SettingsAPI/settings_objects.h"
#include "trace.h"
#include "../../../common/utils/process_path.h"
#include "../../../common/utils/resources.h"
#include "../../../common/logger/logger.h"
#include "../../../common/utils/logger_helper.h"
#include "../../../common/interop/shared_constants.h"
#include <atomic>
#include <thread>
#include <vector>
#include <map>
#include <string>
#include <algorithm>
#include <windows.h>
#include <dbt.h>
#include <sstream>
#include <winrt/Windows.Devices.Haptics.h>
#include "resource.h"
#include "CursorWrapCore.h"

// Disable C26451 arithmetic overflow warning for this file since the operations are safe in this context
#pragma warning(disable: 26451)

extern "C" IMAGE_DOS_HEADER __ImageBase;

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID /*lpReserved*/)
{
    switch (ul_reason_for_call)
    {
    case DLL_PROCESS_ATTACH:
        Trace::RegisterProvider();
        break;
    case DLL_THREAD_ATTACH:
    case DLL_THREAD_DETACH:
        break;
    case DLL_PROCESS_DETACH:
        Trace::UnregisterProvider();
        break;
    }
    return TRUE;
}

// Non-Localizable strings
namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_VALUE[] = L"value";
    const wchar_t JSON_KEY_ACTIVATION_SHORTCUT[] = L"activation_shortcut";
    const wchar_t JSON_KEY_AUTO_ACTIVATE[] = L"auto_activate";
    const wchar_t JSON_KEY_DISABLE_WRAP_DURING_DRAG[] = L"disable_wrap_during_drag";
    const wchar_t JSON_KEY_WRAP_MODE[] = L"wrap_mode";
    const wchar_t JSON_KEY_ACTIVATION_MODE[] = L"activation_mode";
    const wchar_t JSON_KEY_DISABLE_ON_SINGLE_MONITOR[] = L"disable_cursor_wrap_on_single_monitor";
    const wchar_t HAPTIC_EDGE_WINDOW_CLASS[] = L"CursorWrapHapticEdgeWindow";
}

// The PowerToy name that will be shown in the settings.
const static wchar_t* MODULE_NAME = L"CursorWrap";
// Add a description that will we shown in the module settings page.
const static wchar_t* MODULE_DESC = L"<no description>";

// Monitor device interface GUID for RegisterDeviceNotification
// {e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
static const GUID GUID_DEVINTERFACE_MONITOR =
    { 0xe6f07b5f, 0xee97, 0x4a90, { 0xb0, 0x76, 0x33, 0xf5, 0x7b, 0xf4, 0xea, 0xa7 } };

// HID device interface GUID for RegisterDeviceNotification (haptic pointer arrival/removal)
// {4d1e55b2-f16f-11cf-88cb-001111000030}
static const GUID GUID_DEVINTERFACE_HID =
    { 0x4d1e55b2, 0xf16f, 0x11cf, { 0x88, 0xcb, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30 } };

// Forward declaration
class CursorWrap;

// Global instance pointer for the mouse hook
static CursorWrap* g_cursorWrapInstance = nullptr;

// Implement the PowerToy Module Interface and all the required methods.
class CursorWrap : public PowertoyModuleIface
{
private:
    // The PowerToy state.
    bool m_enabled = false;
    bool m_autoActivate = false;
    bool m_disableWrapDuringDrag = true; // Default to true to prevent wrap during drag
    bool m_disableOnSingleMonitor = false; // Default to false
    int m_wrapMode = 0; // 0=Both (default), 1=VerticalOnly, 2=HorizontalOnly
    int m_activationMode = 0; // 0=Always (default), 1=HoldingCtrl (wraps only while held), 2=HoldingShift (wraps only while held)
    
    // Mouse hook
    HHOOK m_mouseHook = nullptr;
    std::atomic<bool> m_hookActive{ false };
    
    // Core wrapping engine (edge-based polygon model)
    CursorWrapCore m_core;
    
    // Hotkey
    Hotkey m_activationHotkey{};

    // Event-driven trigger support (for CmdPal/automation)
    HANDLE m_triggerEventHandle = nullptr;
    HANDLE m_terminateEventHandle = nullptr;
    std::thread m_eventThread;
    std::atomic_bool m_listening{ false };

    // Display and device change notification
    HWND m_messageWindow = nullptr;
    HDEVNOTIFY m_deviceNotify = nullptr;
    HDEVNOTIFY m_hidDeviceNotify = nullptr;
    static constexpr UINT_PTR TIMER_UPDATE_MONITORS = 1;
    static constexpr UINT_PTR TIMER_UPDATE_HAPTICS = 2;
    static constexpr UINT_PTR TIMER_PENDING_HAPTIC_WRAP = 3;
    static constexpr UINT DEBOUNCE_DELAY_MS = 500;
    static constexpr UINT PENDING_HAPTIC_WRAP_TIMEOUT_MS = 50;

    struct HapticEdgeWindow
    {
        HWND hwnd = nullptr;
        RECT rect{};
    };

    static constexpr LONG_PTR HAPTIC_EDGE_ARMED_EXSTYLE =
        WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_LAYERED;
    static constexpr LONG_PTR HAPTIC_EDGE_PASSIVE_EXSTYLE =
        HAPTIC_EDGE_ARMED_EXSTYLE | WS_EX_TRANSPARENT;

    winrt::Windows::Devices::Haptics::InputHapticsManager m_inputHapticsManager{ nullptr };
    bool m_hapticApiSupported = false;
    bool m_hapticDevicePresent = false;
    std::vector<HapticEdgeWindow> m_hapticEdgeWindows;
    HWND m_armedHapticEdgeWindow = nullptr;
    POINT m_pendingWrapDestination{};
    bool m_hasPendingWrap = false;

public:
    // Constructor
    CursorWrap()
    {
        LoggerHelpers::init_logger(MODULE_NAME, L"ModuleInterface", LogSettings::cursorWrapLoggerName);
        init_settings();
        m_core.UpdateMonitorInfo();
        g_cursorWrapInstance = this; // Set global instance pointer
    };

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        // Ensure hooks/threads/handles are torn down before deletion
        disable();
        g_cursorWrapInstance = nullptr; // Clear global instance pointer
        delete this;
    }

    // Return the localized display name of the powertoy
    virtual const wchar_t* get_name() override
    {
        return MODULE_NAME;
    }

    // Return the non localized key of the powertoy, this will be cached by the runner
    virtual const wchar_t* get_key() override
    {
        return MODULE_NAME;
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredCursorWrapEnabledValue();
    }

    // Return JSON with the configuration options.
    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        PowerToysSettings::Settings settings(hinstance, get_name());

        settings.set_description(IDS_CURSORWRAP_NAME);
        settings.set_icon_key(L"pt-cursor-wrap");
        
        // Create HotkeyObject from the Hotkey struct for the settings
        auto hotkey_object = PowerToysSettings::HotkeyObject::from_settings(
            m_activationHotkey.win,
            m_activationHotkey.ctrl,
            m_activationHotkey.alt,
            m_activationHotkey.shift,
            m_activationHotkey.key);

        settings.add_hotkey(JSON_KEY_ACTIVATION_SHORTCUT, IDS_CURSORWRAP_NAME, hotkey_object);
        settings.add_bool_toggle(JSON_KEY_AUTO_ACTIVATE, IDS_CURSORWRAP_NAME, m_autoActivate);
        settings.add_bool_toggle(JSON_KEY_DISABLE_WRAP_DURING_DRAG, IDS_CURSORWRAP_NAME, m_disableWrapDuringDrag);

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    // Signal from the Settings editor to call a custom action.
    // This can be used to spawn more complex editors.
    virtual void call_custom_action(const wchar_t* /*action*/) override {}

    // Called by the runner to pass the updated settings values as a serialized JSON.
    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            parse_settings(values);
        }
        catch (std::exception&)
        {
            Logger::error("Invalid json when trying to parse CursorWrap settings json.");
        }
    }

    // Enable the powertoy
    virtual void enable()
    {
        m_enabled = true;
        Trace::EnableCursorWrap(true);

        // Start listening for external trigger event so we can invoke the same logic as the activation hotkey.
        m_triggerEventHandle = CreateEventW(nullptr, false, false, CommonSharedConstants::CURSOR_WRAP_TRIGGER_EVENT);
        m_terminateEventHandle = CreateEventW(nullptr, false, false, nullptr);
        if (m_triggerEventHandle)
        {
            ResetEvent(m_triggerEventHandle);
        }
        if (m_triggerEventHandle && m_terminateEventHandle)
        {
            m_listening = true;
            m_eventThread = std::thread([this]() {
                HANDLE handles[2] = { m_triggerEventHandle, m_terminateEventHandle };
                bool apartmentInitialized = false;

                try
                {
                    winrt::init_apartment(winrt::apartment_type::multi_threaded);
                    apartmentInitialized = true;
                    InitializeHaptics();
                }
                catch (const winrt::hresult_error& error)
                {
                    Logger::warn(L"CursorWrap haptics initialization failed: {}", error.message());
                }

                // WH_MOUSE_LL callbacks are delivered to the thread that installed the hook.
                // Ensure this thread has a message queue and pumps messages while the hook is active.
                MSG msg;
                PeekMessage(&msg, nullptr, WM_USER, WM_USER, PM_NOREMOVE);

                // Create message window for display change notifications
                RegisterForDisplayChanges();

                // Only start the mouse hook automatically if auto-activate is enabled
                if (m_autoActivate)
                {
                    StartMouseHook();
                    Logger::info("CursorWrap enabled - mouse hook started (auto-activate on)");
                }
                else
                {
                    Logger::info("CursorWrap enabled - waiting for activation hotkey (auto-activate off)");
                }

                while (m_listening)
                {
                    auto res = MsgWaitForMultipleObjects(2, handles, false, INFINITE, QS_ALLINPUT);
                    if (!m_listening)
                    {
                        break;
                    }

                    if (res == WAIT_OBJECT_0)
                    {
                        ToggleMouseHook();
                    }
                    else if (res == WAIT_OBJECT_0 + 1)
                    {
                        break;
                    }
                    else
                    {
                        while (PeekMessage(&msg, nullptr, 0, 0, PM_REMOVE))
                        {
                            TranslateMessage(&msg);
                            DispatchMessage(&msg);
                        }
                    }
                }

                // Cleanup display change notifications
                UnregisterDisplayChanges();

                StopMouseHook();
                m_inputHapticsManager = nullptr;
                m_hapticApiSupported = false;
                m_hapticDevicePresent = false;
                if (apartmentInitialized)
                {
                    winrt::uninit_apartment();
                }
                Logger::info("CursorWrap event listener stopped");
            });
        }
    }

    // Disable the powertoy
    virtual void disable()
    {
        m_enabled = false;
        Trace::EnableCursorWrap(false);

        m_listening = false;
        if (m_terminateEventHandle)
        {
            SetEvent(m_terminateEventHandle);
        }
        if (m_eventThread.joinable())
        {
            m_eventThread.join();
        }
        if (m_triggerEventHandle)
        {
            CloseHandle(m_triggerEventHandle);
            m_triggerEventHandle = nullptr;
        }
        if (m_terminateEventHandle)
        {
            CloseHandle(m_terminateEventHandle);
            m_terminateEventHandle = nullptr;
        }
    }

    // Returns if the powertoys is enabled
    virtual bool is_enabled() override
    {
        return m_enabled;
    }

    // Returns whether the PowerToys should be enabled by default
    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    // Legacy hotkey support
    virtual size_t get_hotkeys(Hotkey* buffer, size_t buffer_size) override
    {
        if (buffer && buffer_size >= 1)
        {
            buffer[0] = m_activationHotkey;
        }
        return 1;
    }

    virtual bool on_hotkey(size_t hotkeyId) override
    {
        if (!m_enabled || hotkeyId != 0)
        {
            return false;
        }

        // Toggle on the thread that owns the WH_MOUSE_LL hook (the event listener thread).
        if (m_triggerEventHandle)
        {
            return SetEvent(m_triggerEventHandle);
        }

        return false;
    }

    // Called when display configuration changes - update monitor topology
    void OnDisplayChange()
    {
#ifdef _DEBUG
        OutputDebugStringW(L"[CursorWrap] Display configuration changed, updating monitor topology\n");
#endif
        Logger::info("Display configuration changed, updating monitor topology");
        m_core.UpdateMonitorInfo();
        RefreshHapticDevicePresence(false, false);
        if (m_hookActive)
        {
            RebuildHapticEdgeWindows();
        }
    }

private:
    void InitializeHaptics()
    {
        using namespace winrt::Windows::Devices::Haptics;

        m_hapticApiSupported = false;
        m_hapticDevicePresent = false;
        m_inputHapticsManager = nullptr;

        auto statics = winrt::try_get_activation_factory<InputHapticsManager, IInputHapticsManagerStatics>();
        if (!statics)
        {
            Logger::info("CursorWrap haptic feedback API is unavailable");
            return;
        }

        const bool isSupported = statics.IsSupported();
        m_hapticApiSupported = isSupported;
        if (!isSupported)
        {
            Logger::info("CursorWrap haptic feedback status: API supported=false, haptic device present=false");
            return;
        }

        RefreshHapticDevicePresence(true, false);
    }

    void RefreshHapticDevicePresence(bool forceLog = false, bool syncEdgeWindows = true)
    {
        using namespace winrt::Windows::Devices::Haptics;

        if (!m_hapticApiSupported)
        {
            return;
        }

        bool isHapticDevicePresent = false;
        try
        {
            auto statics = winrt::try_get_activation_factory<InputHapticsManager, IInputHapticsManagerStatics>();
            if (statics && statics.IsSupported())
            {
                isHapticDevicePresent = statics.IsHapticDevicePresent();
                if (isHapticDevicePresent && !m_inputHapticsManager)
                {
                    m_inputHapticsManager = statics.GetForCurrentThread();
                }
            }
        }
        catch (const winrt::hresult_error& error)
        {
            Logger::warn(L"CursorWrap haptic device presence refresh failed: {}", error.message());
            isHapticDevicePresent = false;
        }

        const bool presenceChanged = (isHapticDevicePresent != m_hapticDevicePresent);
        if (forceLog || presenceChanged)
        {
            Logger::info(
                "CursorWrap haptic feedback status: API supported={}, haptic device present={}",
                m_hapticApiSupported,
                isHapticDevicePresent);
        }

        m_hapticDevicePresent = isHapticDevicePresent;

        if (!syncEdgeWindows)
        {
            return;
        }

        if (!m_hapticDevicePresent)
        {
            UnregisterHapticEdgeWindows();
        }
        else if (m_hookActive && m_hapticEdgeWindows.empty())
        {
            RegisterHapticEdgeWindows();
        }
    }

    void PlayWrapHaptic()
    {
        using namespace winrt::Windows::Devices::Haptics;

        if (!m_hapticDevicePresent || !m_inputHapticsManager)
        {
            return;
        }

        try
        {
#ifdef _DEBUG
            const auto deviceType = m_inputHapticsManager.CurrentHapticsControllerDeviceType();
            const bool hasController = m_inputHapticsManager.CurrentHapticsController() != nullptr;
            Logger::info(
                "CursorWrap current haptic input: device type={}, controller={}",
                static_cast<int>(deviceType),
                hasController);
#endif
            [[maybe_unused]] const bool feedbackSent = m_inputHapticsManager.TrySendHapticWaveform(
                KnownSimpleHapticsControllerWaveforms::Grow(),
                0);
#ifdef _DEBUG
            Logger::info("CursorWrap haptic feedback sent={}", feedbackSent);
#endif
        }
        catch (const winrt::hresult_error& error)
        {
            Logger::warn(L"CursorWrap failed to play haptic feedback: {}", error.message());
            m_inputHapticsManager = nullptr;
        }
    }

    void SetHapticEdgeWindowInteractive(HWND hwnd, bool interactive)
    {
        if (!hwnd)
        {
            return;
        }

        SetWindowLongPtrW(
            hwnd,
            GWL_EXSTYLE,
            interactive ? HAPTIC_EDGE_ARMED_EXSTYLE : HAPTIC_EDGE_PASSIVE_EXSTYLE);
        SetWindowPos(
            hwnd,
            nullptr,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSENDCHANGING | SWP_FRAMECHANGED);
    }

    void DisarmHapticEdgeWindow()
    {
        if (m_messageWindow)
        {
            KillTimer(m_messageWindow, TIMER_PENDING_HAPTIC_WRAP);
        }

        if (m_armedHapticEdgeWindow)
        {
            SetHapticEdgeWindowInteractive(m_armedHapticEdgeWindow, false);
            m_armedHapticEdgeWindow = nullptr;
        }
    }

    void CancelPendingHapticWrap()
    {
        if (!m_hasPendingWrap && !m_armedHapticEdgeWindow)
        {
            return;
        }

        m_hasPendingWrap = false;
        DisarmHapticEdgeWindow();
    }

    std::vector<RECT> BuildHapticEdgeRects() const
    {
        std::vector<RECT> edgeRects;
        const auto& outerEdges = m_core.GetTopology().GetOuterEdges();
        edgeRects.reserve(outerEdges.size());

        for (const auto& edge : outerEdges)
        {
            RECT rect{};
            switch (edge.type)
            {
            case EdgeType::Left:
            case EdgeType::Right:
                rect = { edge.position, edge.start, edge.position + 1, edge.end };
                break;
            case EdgeType::Top:
            case EdgeType::Bottom:
                rect = { edge.start, edge.position, edge.end, edge.position + 1 };
                break;
            }

            if (rect.right > rect.left && rect.bottom > rect.top)
            {
                edgeRects.push_back(rect);
            }
        }

        if (edgeRects.empty())
        {
            const int virtualLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
            const int virtualTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
            const int virtualWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            const int virtualHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (virtualWidth > 0 && virtualHeight > 0)
            {
                edgeRects = {
                    { virtualLeft, virtualTop, virtualLeft + 1, virtualTop + virtualHeight },
                    { virtualLeft + virtualWidth - 1, virtualTop, virtualLeft + virtualWidth, virtualTop + virtualHeight },
                    { virtualLeft, virtualTop, virtualLeft + virtualWidth, virtualTop + 1 },
                    { virtualLeft, virtualTop + virtualHeight - 1, virtualLeft + virtualWidth, virtualTop + virtualHeight }
                };
            }
        }

        return edgeRects;
    }

    bool TryDeferWrapToHapticEdgeWindow(const POINT& currentPos, const POINT& destination)
    {
        if (!m_hapticDevicePresent || m_hapticEdgeWindows.empty())
        {
            return false;
        }

        RECT clampRect{};
        MONITORINFO monitorInfo{ sizeof(monitorInfo) };
        if (HMONITOR monitor = MonitorFromPoint(currentPos, MONITOR_DEFAULTTONEAREST);
            monitor && GetMonitorInfoW(monitor, &monitorInfo))
        {
            clampRect = monitorInfo.rcMonitor;
        }
        else
        {
            clampRect.left = GetSystemMetrics(SM_XVIRTUALSCREEN);
            clampRect.top = GetSystemMetrics(SM_YVIRTUALSCREEN);
            clampRect.right = clampRect.left + GetSystemMetrics(SM_CXVIRTUALSCREEN);
            clampRect.bottom = clampRect.top + GetSystemMetrics(SM_CYVIRTUALSCREEN);
        }

        if (clampRect.right <= clampRect.left || clampRect.bottom <= clampRect.top)
        {
            return false;
        }

        const POINT hitTestPoint{
            std::clamp(currentPos.x, clampRect.left, clampRect.right - 1),
            std::clamp(currentPos.y, clampRect.top, clampRect.bottom - 1)
        };

        HWND candidateWindow = nullptr;
        for (const auto& edgeWindow : m_hapticEdgeWindows)
        {
            if (edgeWindow.hwnd && PtInRect(&edgeWindow.rect, hitTestPoint))
            {
                candidateWindow = edgeWindow.hwnd;
                break;
            }
        }

        if (!candidateWindow)
        {
            CancelPendingHapticWrap();
            return false;
        }

        if (m_armedHapticEdgeWindow && m_armedHapticEdgeWindow != candidateWindow)
        {
            SetHapticEdgeWindowInteractive(m_armedHapticEdgeWindow, false);
            m_armedHapticEdgeWindow = nullptr;
        }

        if (m_armedHapticEdgeWindow != candidateWindow)
        {
            SetHapticEdgeWindowInteractive(candidateWindow, true);
        }

        if (WindowFromPoint(hitTestPoint) != candidateWindow)
        {
            SetHapticEdgeWindowInteractive(candidateWindow, false);
            m_armedHapticEdgeWindow = nullptr;
            CancelPendingHapticWrap();
            return false;
        }

        m_armedHapticEdgeWindow = candidateWindow;
        m_pendingWrapDestination = destination;
        m_hasPendingWrap = true;
        if (m_messageWindow)
        {
            SetTimer(m_messageWindow, TIMER_PENDING_HAPTIC_WRAP, PENDING_HAPTIC_WRAP_TIMEOUT_MS, nullptr);
        }
        return true;
    }

    void CompletePendingHapticWrap(bool allowHaptic)
    {
        const bool hasPendingWrap = m_hasPendingWrap;
        const POINT destination = m_pendingWrapDestination;
        m_hasPendingWrap = false;
        DisarmHapticEdgeWindow();

        if (!hasPendingWrap)
        {
            return;
        }

        if (SetCursorPos(destination.x, destination.y) && allowHaptic)
        {
            PlayWrapHaptic();
        }
    }

    void RegisterHapticEdgeWindows()
    {
        if (!m_hapticDevicePresent || !m_hapticEdgeWindows.empty())
        {
            return;
        }

        const auto edgeRects = BuildHapticEdgeRects();
        if (edgeRects.empty())
        {
            return;
        }

        WNDCLASSEXW wc{ sizeof(wc) };
        wc.lpfnWndProc = HapticEdgeWindowProc;
        wc.hInstance = GetModuleHandle(nullptr);
        wc.lpszClassName = HAPTIC_EDGE_WINDOW_CLASS;
        RegisterClassExW(&wc);

        m_hapticEdgeWindows.reserve(edgeRects.size());
        for (const auto& rect : edgeRects)
        {
            HWND hwnd = CreateWindowExW(
                static_cast<DWORD>(HAPTIC_EDGE_PASSIVE_EXSTYLE),
                HAPTIC_EDGE_WINDOW_CLASS,
                nullptr,
                WS_POPUP,
                rect.left,
                rect.top,
                rect.right - rect.left,
                rect.bottom - rect.top,
                nullptr,
                nullptr,
                GetModuleHandle(nullptr),
                nullptr);

            if (hwnd)
            {
                SetLayeredWindowAttributes(hwnd, 0, 1, LWA_ALPHA);
                ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                m_hapticEdgeWindows.push_back({ hwnd, rect });
            }
        }
    }

    void UnregisterHapticEdgeWindows()
    {
        CancelPendingHapticWrap();

        for (auto& edgeWindow : m_hapticEdgeWindows)
        {
            if (edgeWindow.hwnd)
            {
                DestroyWindow(edgeWindow.hwnd);
                edgeWindow.hwnd = nullptr;
            }
        }

        m_hapticEdgeWindows.clear();
        UnregisterClassW(HAPTIC_EDGE_WINDOW_CLASS, GetModuleHandle(nullptr));
    }

    void RebuildHapticEdgeWindows()
    {
        UnregisterHapticEdgeWindows();
        if (m_hookActive && m_hapticDevicePresent)
        {
            RegisterHapticEdgeWindows();
        }
    }

    static LRESULT CALLBACK HapticEdgeWindowProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WM_MOUSEMOVE && g_cursorWrapInstance)
        {
            g_cursorWrapInstance->CompletePendingHapticWrap(true);
            return 0;
        }

        if (msg == WM_MOUSEACTIVATE)
        {
            return MA_NOACTIVATE;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    void ToggleMouseHook()
    {
        // Toggle cursor wrapping.
        if (m_hookActive)
        {
            StopMouseHook();
        }
        else
        {
            StartMouseHook();
        }
    }

    // Load the settings file.
    void init_settings()
    {
        try
        {
            // Load and parse the settings file for this PowerToy.
            PowerToysSettings::PowerToyValues settings =
                PowerToysSettings::PowerToyValues::load_from_settings_file(CursorWrap::get_key());
            parse_settings(settings);
        }
        catch (std::exception&)
        {
            Logger::error("Invalid json when trying to load the CursorWrap settings json from file.");
        }
    }

    void parse_settings(PowerToysSettings::PowerToyValues& settings)
    {
        auto settingsObject = settings.get_raw_json();
        if (settingsObject.GetView().Size())
        {
            try
            {
                // Parse activation HotKey
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_ACTIVATION_SHORTCUT);
                auto hotkey = PowerToysSettings::HotkeyObject::from_json(jsonPropertiesObject);

                m_activationHotkey.win = hotkey.win_pressed();
                m_activationHotkey.ctrl = hotkey.ctrl_pressed();
                m_activationHotkey.shift = hotkey.shift_pressed();
                m_activationHotkey.alt = hotkey.alt_pressed();
                m_activationHotkey.key = static_cast<unsigned char>(hotkey.get_code());
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap activation shortcut");
            }
            
            try
            {
                // Parse auto activate
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_AUTO_ACTIVATE);
                m_autoActivate = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap auto activate from settings. Will use default value");
            }
            
            try
            {
                // Parse disable wrap during drag
                auto propertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
                if (propertiesObject.HasKey(JSON_KEY_DISABLE_WRAP_DURING_DRAG))
                {
                    auto disableDragObject = propertiesObject.GetNamedObject(JSON_KEY_DISABLE_WRAP_DURING_DRAG);
                    m_disableWrapDuringDrag = disableDragObject.GetNamedBoolean(JSON_KEY_VALUE);
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap disable wrap during drag from settings. Will use default value (true)");
            }
            
            try
            {
                // Parse wrap mode
                auto propertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
                if (propertiesObject.HasKey(JSON_KEY_WRAP_MODE))
                {
                    auto wrapModeObject = propertiesObject.GetNamedObject(JSON_KEY_WRAP_MODE);
                    m_wrapMode = static_cast<int>(wrapModeObject.GetNamedNumber(JSON_KEY_VALUE));
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap wrap mode from settings. Will use default value (0=Both)");
            }
            
            try
            {
                // Parse activation mode
                auto propertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
                if (propertiesObject.HasKey(JSON_KEY_ACTIVATION_MODE))
                {
                    auto activationModeObject = propertiesObject.GetNamedObject(JSON_KEY_ACTIVATION_MODE);
                    m_activationMode = static_cast<int>(activationModeObject.GetNamedNumber(JSON_KEY_VALUE));
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap activation mode from settings. Will use default value (0=Always)");
            }
            
            try
            {
                // Parse disable on single monitor
                auto propertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
                if (propertiesObject.HasKey(JSON_KEY_DISABLE_ON_SINGLE_MONITOR))
                {
                    auto disableOnSingleMonitorObject = propertiesObject.GetNamedObject(JSON_KEY_DISABLE_ON_SINGLE_MONITOR);
                    m_disableOnSingleMonitor = disableOnSingleMonitorObject.GetNamedBoolean(JSON_KEY_VALUE);
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize CursorWrap disable on single monitor from settings. Will use default value (false)");
            }
        }
        else
        {
            Logger::info("CursorWrap settings are empty");
        }
        
        // Set default hotkey if not configured
        if (m_activationHotkey.key == 0)
        {
            m_activationHotkey.win = true;
            m_activationHotkey.alt = true;
            m_activationHotkey.ctrl = false;
            m_activationHotkey.shift = false;
            m_activationHotkey.key = 'U'; // Win+Alt+U
        }
    }

    void StartMouseHook()
    {
        if (m_mouseHook || m_hookActive)
        {
            Logger::info("CursorWrap mouse hook already active");
            return;
        }

        // Refresh monitor info and haptic availability before starting hook
        m_core.UpdateMonitorInfo();
        RefreshHapticDevicePresence(false, false);
        RegisterHapticEdgeWindows();
        
        m_mouseHook = SetWindowsHookEx(WH_MOUSE_LL, MouseHookProc, GetModuleHandle(nullptr), 0);
        if (m_mouseHook)
        {
            m_hookActive = true;
            Logger::info("CursorWrap mouse hook started successfully");
#ifdef _DEBUG
            Logger::info(L"CursorWrap DEBUG: Hook installed");
#endif
        }
        else
        {
            UnregisterHapticEdgeWindows();
            DWORD error = GetLastError();
            Logger::error(L"Failed to install CursorWrap mouse hook, error: {}", error);
        }
    }

    void StopMouseHook()
    {
        if (m_mouseHook)
        {
            UnhookWindowsHookEx(m_mouseHook);
            m_mouseHook = nullptr;
            m_hookActive = false;
            UnregisterHapticEdgeWindows();
            Logger::info("CursorWrap mouse hook stopped");
#ifdef _DEBUG
            Logger::info("CursorWrap DEBUG: Mouse hook stopped");
#endif
        }
    }

    void RegisterForDisplayChanges()
    {
        if (m_messageWindow)
        {
            return; // Already registered
        }

        // Create a hidden top-level window to receive broadcast messages
        // NOTE: Message-only windows (HWND_MESSAGE parent) do NOT receive
        // WM_DISPLAYCHANGE, WM_SETTINGCHANGE, or WM_DEVICECHANGE broadcasts.
        // We must use a real (hidden) top-level window instead.
        WNDCLASSEXW wc = { sizeof(WNDCLASSEXW) };
        wc.lpfnWndProc = MessageWindowProc;
        wc.hInstance = GetModuleHandle(nullptr);
        wc.lpszClassName = L"CursorWrapDisplayChangeWindow";

        RegisterClassExW(&wc);

        // Create a hidden top-level window (not message-only)
        // WS_EX_TOOLWINDOW prevents taskbar button, WS_POPUP with no size makes it invisible
        m_messageWindow = CreateWindowExW(
            WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            L"CursorWrapDisplayChangeWindow",
            nullptr,
            WS_POPUP,  // Minimal window style
            0, 0, 0, 0,  // Zero size = invisible
            nullptr,  // No parent - top-level window to receive broadcasts
            nullptr,
            GetModuleHandle(nullptr),
            nullptr);

        if (m_messageWindow)
        {
#ifdef _DEBUG
            OutputDebugStringW(L"[CursorWrap] Registered for display change notifications\n");
#endif
            Logger::info("Registered for display change notifications");

            // Register for device notifications (monitor hardware add/remove)
            DEV_BROADCAST_DEVICEINTERFACE filter = {};
            filter.dbcc_size = sizeof(DEV_BROADCAST_DEVICEINTERFACE);
            filter.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE;
            filter.dbcc_classguid = GUID_DEVINTERFACE_MONITOR;

            m_deviceNotify = RegisterDeviceNotificationW(
                m_messageWindow,
                &filter,
                DEVICE_NOTIFY_WINDOW_HANDLE);

            if (m_deviceNotify)
            {
#ifdef _DEBUG
                OutputDebugStringW(L"[CursorWrap] Registered for device notifications (monitor hardware changes)\n");
#endif
                Logger::info("Registered for device notifications (monitor hardware changes)");
            }
            else
            {
                DWORD error = GetLastError();
#ifdef _DEBUG
                std::wostringstream oss;
                oss << L"[CursorWrap] Failed to register device notifications. Error: " << error << L"\n";
                OutputDebugStringW(oss.str().c_str());
#endif
                Logger::warn("Failed to register device notifications. Error: {}", error);
            }

            // Register for HID device notifications (haptic pointer connect/disconnect)
            DEV_BROADCAST_DEVICEINTERFACE hidFilter = {};
            hidFilter.dbcc_size = sizeof(DEV_BROADCAST_DEVICEINTERFACE);
            hidFilter.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE;
            hidFilter.dbcc_classguid = GUID_DEVINTERFACE_HID;

            m_hidDeviceNotify = RegisterDeviceNotificationW(
                m_messageWindow,
                &hidFilter,
                DEVICE_NOTIFY_WINDOW_HANDLE);

            if (!m_hidDeviceNotify)
            {
                DWORD error = GetLastError();
                Logger::warn("Failed to register HID device notifications. Error: {}", error);
            }
        }
        else
        {
            DWORD error = GetLastError();
            Logger::error(L"Failed to create message window for display changes, error: {}", error);
        }
    }

    void UnregisterDisplayChanges()
    {
        if (m_hidDeviceNotify)
        {
            UnregisterDeviceNotification(m_hidDeviceNotify);
            m_hidDeviceNotify = nullptr;
        }

        if (m_deviceNotify)
        {
#ifdef _DEBUG
            OutputDebugStringW(L"[CursorWrap] Unregistering device notifications...\n");
#endif
            UnregisterDeviceNotification(m_deviceNotify);
            m_deviceNotify = nullptr;
            Logger::info("Unregistered device notifications");
        }

        if (m_messageWindow)
        {
            KillTimer(m_messageWindow, TIMER_UPDATE_MONITORS);
            KillTimer(m_messageWindow, TIMER_UPDATE_HAPTICS);
            KillTimer(m_messageWindow, TIMER_PENDING_HAPTIC_WRAP);
            DestroyWindow(m_messageWindow);
            m_messageWindow = nullptr;
            UnregisterClassW(L"CursorWrapDisplayChangeWindow", GetModuleHandle(nullptr));
#ifdef _DEBUG
            OutputDebugStringW(L"[CursorWrap] Unregistered display change notifications\n");
#endif
            Logger::info("Unregistered display change notifications");
        }
    }

    static LRESULT CALLBACK MessageWindowProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
    {
        if (!g_cursorWrapInstance)
        {
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        switch (msg)
        {
        case WM_DISPLAYCHANGE:
#ifdef _DEBUG
            OutputDebugStringW(L"[CursorWrap] WM_DISPLAYCHANGE received - monitor resolution/DPI changed\n");
#endif
            Logger::info("WM_DISPLAYCHANGE received - resolution/DPI changed");
            // Debounce: Wait for multiple changes to settle
            KillTimer(hwnd, TIMER_UPDATE_MONITORS);
            SetTimer(hwnd, TIMER_UPDATE_MONITORS, DEBOUNCE_DELAY_MS, nullptr);
            break;

        case WM_SETTINGCHANGE:
            if (wParam == SPI_SETWORKAREA)
            {
#ifdef _DEBUG
                OutputDebugStringW(L"[CursorWrap] WM_SETTINGCHANGE (SPI_SETWORKAREA) received - taskbar changed\n");
#endif
                Logger::info("WM_SETTINGCHANGE (SPI_SETWORKAREA) received");
                // Taskbar position/size changed
                KillTimer(hwnd, TIMER_UPDATE_MONITORS);
                SetTimer(hwnd, TIMER_UPDATE_MONITORS, DEBOUNCE_DELAY_MS, nullptr);
            }
            break;

        case WM_DEVICECHANGE:
            // Handle monitor and HID device arrival/removal
            if (wParam == DBT_DEVNODES_CHANGED)
            {
#ifdef _DEBUG
                OutputDebugStringW(L"[CursorWrap] DBT_DEVNODES_CHANGED received - device hardware change detected\n");
#endif
                Logger::info("DBT_DEVNODES_CHANGED received - device hardware change detected");
                // Debounce: Wait for multiple changes to settle
                KillTimer(hwnd, TIMER_UPDATE_MONITORS);
                SetTimer(hwnd, TIMER_UPDATE_MONITORS, DEBOUNCE_DELAY_MS, nullptr);
                return TRUE;
            }
            else if ((wParam == DBT_DEVICEARRIVAL || wParam == DBT_DEVICEREMOVECOMPLETE) && lParam != 0)
            {
                const auto* header = reinterpret_cast<const DEV_BROADCAST_HDR*>(lParam);
                if (header->dbch_devicetype == DBT_DEVTYP_DEVICEINTERFACE)
                {
                    const auto* deviceInterface = reinterpret_cast<const DEV_BROADCAST_DEVICEINTERFACE_W*>(lParam);
                    if (IsEqualGUID(deviceInterface->dbcc_classguid, GUID_DEVINTERFACE_HID))
                    {
                        KillTimer(hwnd, TIMER_UPDATE_HAPTICS);
                        SetTimer(hwnd, TIMER_UPDATE_HAPTICS, DEBOUNCE_DELAY_MS, nullptr);
                        return TRUE;
                    }

                    if (IsEqualGUID(deviceInterface->dbcc_classguid, GUID_DEVINTERFACE_MONITOR))
                    {
                        KillTimer(hwnd, TIMER_UPDATE_MONITORS);
                        SetTimer(hwnd, TIMER_UPDATE_MONITORS, DEBOUNCE_DELAY_MS, nullptr);
                        return TRUE;
                    }
                }
            }
            break;

        case WM_TIMER:
            if (wParam == TIMER_UPDATE_MONITORS)
            {
#ifdef _DEBUG
                OutputDebugStringW(L"[CursorWrap] Debounce timer expired - triggering topology update\n");
#endif
                KillTimer(hwnd, TIMER_UPDATE_MONITORS);
                g_cursorWrapInstance->OnDisplayChange();
            }
            else if (wParam == TIMER_UPDATE_HAPTICS)
            {
                KillTimer(hwnd, TIMER_UPDATE_HAPTICS);
                g_cursorWrapInstance->RefreshHapticDevicePresence();
            }
            else if (wParam == TIMER_PENDING_HAPTIC_WRAP)
            {
                KillTimer(hwnd, TIMER_PENDING_HAPTIC_WRAP);
                g_cursorWrapInstance->CompletePendingHapticWrap(false);
            }
            break;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    static LRESULT CALLBACK MouseHookProc(int nCode, WPARAM wParam, LPARAM lParam)
    {
        if (nCode >= 0 && g_cursorWrapInstance && g_cursorWrapInstance->m_hookActive)
        {
            if (wParam != WM_MOUSEMOVE)
            {
                // Preserve clicks and wheel events by immediately restoring click-through on any armed edge window.
                g_cursorWrapInstance->CancelPendingHapticWrap();
                return CallNextHookEx(nullptr, nCode, wParam, lParam);
            }

            auto* pMouseStruct = reinterpret_cast<MSLLHOOKSTRUCT*>(lParam);
            POINT currentPos = { pMouseStruct->pt.x, pMouseStruct->pt.y };
            
            // Check activation mode to determine if wrapping should happen.
            // 0=Always, 1=HoldingCtrl (wraps only when Ctrl held), 2=HoldingShift (wraps only when Shift held)
            int activationMode = g_cursorWrapInstance->m_activationMode;
            bool shouldWrap = true;
            
            if (activationMode == 1) // HoldingCtrl - wrap only when Ctrl is held
            {
                shouldWrap = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            }
            else if (activationMode == 2) // HoldingShift - wrap only when Shift is held
            {
                shouldWrap = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
            }
            
            if (!shouldWrap)
            {
                // Activation key is not held, do not wrap - let normal behavior happen.
                g_cursorWrapInstance->CancelPendingHapticWrap();
                return CallNextHookEx(nullptr, nCode, wParam, lParam);
            }
            
            POINT newPos = g_cursorWrapInstance->m_core.HandleMouseMove(
                currentPos,
                g_cursorWrapInstance->m_disableWrapDuringDrag,
                g_cursorWrapInstance->m_wrapMode,
                g_cursorWrapInstance->m_disableOnSingleMonitor);
                
            if (newPos.x != currentPos.x || newPos.y != currentPos.y)
            {
#ifdef _DEBUG
                Logger::info(L"CursorWrap DEBUG: Wrapping cursor from ({}, {}) to ({}, {})", 
                            currentPos.x, currentPos.y, newPos.x, newPos.y);
#endif
                if (g_cursorWrapInstance->TryDeferWrapToHapticEdgeWindow(currentPos, newPos))
                {
                    return CallNextHookEx(nullptr, nCode, wParam, lParam);
                }

                if (SetCursorPos(newPos.x, newPos.y))
                {
                    g_cursorWrapInstance->PlayWrapHaptic();
                }

                return 1; // Suppress the original message
            }
        }
        
        return CallNextHookEx(nullptr, nCode, wParam, lParam);
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new CursorWrap();
}
