#include "pch.h"
#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/resources.h>
#include "Generated Files/resource.h"
#include <keyboardmanager/common/KeyboardManagerConstants.h>
#include <common/utils/winapi_error.h>
#include <keyboardmanager/dll/trace.h>
#include <shellapi.h>
#include <objbase.h>
#include <common/utils/EventWaiter.h>
#include <common/utils/logger_helper.h>
#include <common/interop/shared_constants.h>
#include <atomic>
#include <mutex>

BOOL APIENTRY DllMain(HMODULE /*hModule*/, DWORD ul_reason_for_call, LPVOID /*lpReserved*/)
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

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_WIN[] = L"win";
    const wchar_t JSON_KEY_ALT[] = L"alt";
    const wchar_t JSON_KEY_CTRL[] = L"ctrl";
    const wchar_t JSON_KEY_SHIFT[] = L"shift";
    const wchar_t JSON_KEY_CODE[] = L"code";
    const wchar_t JSON_KEY_EDITOR_SHORTCUT[] = L"EditorShortcut";
    const wchar_t JSON_KEY_USE_NEW_EDITOR[] = L"useNewEditor";
}

// Implement the PowerToy Module Interface and all the required methods.
class KeyboardManager : public PowertoyModuleIface
{
private:
    // The PowerToy state.
    std::atomic<bool> m_enabled{ false };
    bool m_active = false;

    // The PowerToy name that will be shown in the settings.
    const std::wstring app_name = GET_RESOURCE_STRING(IDS_KEYBOARDMANAGER);

    //contains the non localized key of the powertoy
    std::wstring app_key = KeyboardManagerConstants::ModuleName;

    // Hotkey for opening the editor
    Hotkey m_editorHotkey = { .key = 0 };

    // Whether to use the new WinUI3 editor
    bool m_useNewEditor = true;

    ULONGLONG m_lastHotkeyTime = 0;

    HANDLE m_hProcess = nullptr;
    std::mutex m_editorMutex;
    winrt::handle m_hEditorProcess;
    winrt::handle m_hEditorShutdownEvent;

    HANDLE m_hTerminateEngineEvent = nullptr;
    HANDLE m_open_new_editor_event_handle{ nullptr };
    EventWaiter m_openEditorEventWaiter;
    std::atomic<bool> m_pendingHotkeyLaunch{ false };


    void refresh_process_state()
    {
        if (m_hProcess && WaitForSingleObject(m_hProcess, 0) != WAIT_TIMEOUT)
        {
            CloseHandle(m_hProcess);
            m_hProcess = nullptr;
            m_active = false;
        }
    }

    bool start_engine()
    {
        refresh_process_state();
        if (m_hProcess)
        {
            m_active = true;
            return true;
        }

        if (!m_hTerminateEngineEvent)
        {
            Logger::error(L"Cannot start keyboard manager engine because terminate event is not available");
            m_active = false;
            return false;
        }

        unsigned long powertoys_pid = GetCurrentProcessId();
        std::wstring executable_args = std::to_wstring(powertoys_pid);

        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI };
        sei.lpFile = L"KeyboardManagerEngine\\PowerToys.KeyboardManagerEngine.exe";
        sei.nShow = SW_SHOWNORMAL;
        sei.lpParameters = executable_args.data();
        if (ShellExecuteExW(&sei) == false)
        {
            Logger::error(L"Failed to start keyboard manager engine");
            auto message = get_last_error_message(GetLastError());
            if (message.has_value())
            {
                Logger::error(message.value());
            }

            m_active = false;
            return false;
        }

        m_hProcess = sei.hProcess;
        if (m_hProcess)
        {
            SetPriorityClass(m_hProcess, REALTIME_PRIORITY_CLASS);
            m_active = true;
            return true;
        }

        m_active = false;
        return false;
    }

    void stop_engine()
    {
        refresh_process_state();
        if (!m_hProcess)
        {
            m_active = false;
            return;
        }

        SetEvent(m_hTerminateEngineEvent);
        auto waitResult = WaitForSingleObject(m_hProcess, 1500);
        if (waitResult == WAIT_TIMEOUT)
        {
            TerminateProcess(m_hProcess, 0);
            WaitForSingleObject(m_hProcess, 500);
        }

        CloseHandle(m_hProcess);
        m_hProcess = nullptr;
        ResetEvent(m_hTerminateEngineEvent);
        m_active = false;
    }

    void parse_hotkey(PowerToysSettings::PowerToyValues& settings)
    {
        auto settingsObject = settings.get_raw_json();

        // Parse editor shortcut
        bool editorShortcutParsed = false;
        if (settingsObject.GetView().Size())
        {
            try
            {
                auto jsonEditorHotkeyObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES)
                                                  .GetNamedObject(JSON_KEY_EDITOR_SHORTCUT);
                m_editorHotkey.win = jsonEditorHotkeyObject.GetNamedBoolean(JSON_KEY_WIN);
                m_editorHotkey.alt = jsonEditorHotkeyObject.GetNamedBoolean(JSON_KEY_ALT);
                m_editorHotkey.shift = jsonEditorHotkeyObject.GetNamedBoolean(JSON_KEY_SHIFT);
                m_editorHotkey.ctrl = jsonEditorHotkeyObject.GetNamedBoolean(JSON_KEY_CTRL);
                m_editorHotkey.key = static_cast<unsigned char>(jsonEditorHotkeyObject.GetNamedNumber(JSON_KEY_CODE));
                editorShortcutParsed = true;
            }
            catch (...)
            {
                Logger::error("Failed to initialize Keyboard Manager editor shortcut");
            }
        }

        if (!editorShortcutParsed && !m_editorHotkey.key)
        {
            // Set default: Win+Shift+Q (only when no setting exists)
            m_editorHotkey.win = true;
            m_editorHotkey.shift = true;
            m_editorHotkey.ctrl = false;
            m_editorHotkey.alt = false;
            m_editorHotkey.key = 'Q';
        }

        // Parse useNewEditor setting
        if (settingsObject.GetView().Size())
        {
            try
            {
                auto propertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
                m_useNewEditor = propertiesObject.GetNamedBoolean(JSON_KEY_USE_NEW_EDITOR, true);
            }
            catch (...)
            {
                Logger::warn("Failed to parse useNewEditor setting, defaulting to true");
            }
        }
    }

    // Load the settings file.
    void init_settings()
    {
        try
        {
            // Load and parse the settings file for this PowerToy.
            PowerToysSettings::PowerToyValues settings =
                PowerToysSettings::PowerToyValues::load_from_settings_file(get_key());
            parse_hotkey(settings);
        }
        catch (std::exception&)
        {
            Logger::warn(L"An exception occurred while loading the settings file");
            // Error while loading from the settings file. Let default values stay as they are.
        }
    }

public:
    // Constructor
    KeyboardManager()
    {
        LoggerHelpers::init_logger(KeyboardManagerConstants::ModuleName, L"ModuleInterface", LogSettings::keyboardManagerLoggerName);

        std::filesystem::path oldLogPath(PTSettingsHelper::get_module_save_folder_location(app_key));
        oldLogPath.append("Logs");
        LoggerHelpers::delete_old_log_folder(oldLogPath);

        m_hTerminateEngineEvent = CreateDefaultEvent(CommonSharedConstants::TERMINATE_KBM_SHARED_EVENT);
        if (!m_hTerminateEngineEvent)
        {
            Logger::error(L"Failed to create terminate Engine event");
            auto message = get_last_error_message(GetLastError());
            if (message.has_value())
            {
                Logger::error(message.value());
            }
        }

        m_open_new_editor_event_handle = CreateDefaultEvent(CommonSharedConstants::OPEN_NEW_KEYBOARD_MANAGER_EVENT);
        if (!m_open_new_editor_event_handle)
        {
            Logger::error(L"Failed to create open new editor event");
            auto message = get_last_error_message(GetLastError());
            if (message.has_value())
            {
                Logger::error(message.value());
            }
        }

        if (!m_openEditorEventWaiter.start(CommonSharedConstants::OPEN_NEW_KEYBOARD_MANAGER_EVENT, [this](DWORD err) {
                if (err == ERROR_SUCCESS)
                {
                    const bool viaHotkey = m_pendingHotkeyLaunch.exchange(false, std::memory_order_acq_rel);
                    launch_editor(viaHotkey);
                }
            }))
        {
            Logger::error(L"Failed to start open new editor event waiter");
        }

        init_settings();
    };

    ~KeyboardManager()
    {
        m_openEditorEventWaiter.stop();
        {
            std::scoped_lock lock(m_editorMutex);
            m_enabled.store(false, std::memory_order_release);
            m_pendingHotkeyLaunch.store(false, std::memory_order_release);
            stop_editor_locked();
        }
        stop_engine();
        if (m_hTerminateEngineEvent)
        {
            CloseHandle(m_hTerminateEngineEvent);
            m_hTerminateEngineEvent = nullptr;
        }
        if (m_open_new_editor_event_handle)
        {
            CloseHandle(m_open_new_editor_event_handle);
            m_open_new_editor_event_handle = nullptr;
        }
    }

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        delete this;
    }

    // Return the localized display name of the powertoy
    virtual const wchar_t* get_name() override
    {
        return app_name.c_str();
    }

    // Return the non localized key of the powertoy, this will be cached by the runner
    virtual const wchar_t* get_key() override
    {
        return app_key.c_str();
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredKeyboardManagerEnabledValue();
    }

    // Return JSON with the configuration options.
    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        // Create a Settings object.
        PowerToysSettings::Settings settings(hinstance, get_name());
        settings.set_description(IDS_SETTINGS_DESCRIPTION);
        settings.set_overview_link(L"https://aka.ms/PowerToysOverview_KeyboardManager");

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    // Signal from the Settings editor to call a custom action.
    virtual void call_custom_action(const wchar_t* /*action*/) override
    {
    }

    // Called by the runner to pass the updated settings values as a serialized JSON.
    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
            parse_hotkey(values);

            // If you don't need to do any custom processing of the settings, proceed
            // to persists the values calling:
            values.save_to_settings_file();
        }
        catch (std::exception&)
        {
            // Improper JSON.
        }
    }

    // Enable the powertoy
    virtual void enable()
    {
        {
            std::scoped_lock lock(m_editorMutex);
            m_enabled.store(true, std::memory_order_release);
        }
        // Log telemetry
        Trace::EnableKeyboardManager(true);
        start_engine();
    }

    // Disable the powertoy
    virtual void disable()
    {
        {
            std::scoped_lock lock(m_editorMutex);
            m_enabled.store(false, std::memory_order_release);
            m_pendingHotkeyLaunch.store(false, std::memory_order_release);
            if (m_open_new_editor_event_handle)
            {
                ResetEvent(m_open_new_editor_event_handle);
            }
            stop_editor_locked();
        }
        // Log telemetry
        Trace::EnableKeyboardManager(false);
        stop_engine();
    }

    // Returns if the powertoys is enabled
    virtual bool is_enabled() override
    {
        return m_enabled.load(std::memory_order_acquire);
    }

    // Returns whether the PowerToys should be enabled by default
    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    // Return the invocation hotkey for opening the editor
    virtual size_t get_hotkeys(Hotkey* hotkeys, size_t buffer_size) override
    {
        size_t count = 0;

        // Hotkey 0: open editor (only when using new editor)
        if (m_useNewEditor && m_editorHotkey.key)
        {
            if (hotkeys && buffer_size > count)
            {
                hotkeys[count] = m_editorHotkey;
            }
            count++;
        }

        return count;
    }

    void stop_editor_locked()
    {
        if (m_hEditorProcess && WaitForSingleObject(m_hEditorProcess.get(), 0) == WAIT_TIMEOUT)
        {
            constexpr DWORD editorShutdownTimeoutMs = 3000;
            if (!m_hEditorShutdownEvent ||
                !SetEvent(m_hEditorShutdownEvent.get()) ||
                WaitForSingleObject(m_hEditorProcess.get(), editorShutdownTimeoutMs) != WAIT_OBJECT_0)
            {
                Logger::warn(L"Keyboard Manager editor did not shut down gracefully; terminating process.");
                TerminateProcess(m_hEditorProcess.get(), 0);
                WaitForSingleObject(m_hEditorProcess.get(), 500);
            }
        }

        m_hEditorProcess.close();
        m_hEditorShutdownEvent.close();
    }

    bool launch_editor(bool viaHotkey)
    {
        std::scoped_lock lock(m_editorMutex);
        if (!m_enabled.load(std::memory_order_acquire))
        {
            return false;
        }

        // Check if editor launched by this module is already running
        if (m_hEditorProcess)
        {
            if (WaitForSingleObject(m_hEditorProcess.get(), 0) == WAIT_TIMEOUT)
            {
                DWORD editorPid = GetProcessId(m_hEditorProcess.get());
                if (editorPid)
                {
                    AllowSetForegroundWindow(editorPid);
                }

                winrt::handle activateEvent{ OpenEventW(EVENT_MODIFY_STATE, FALSE, KeyboardManagerConstants::EditorUIActivateEventName.c_str()) };
                if (activateEvent)
                {
                    SetEvent(activateEvent.get());
                    return true;
                }

                // Fallback if the editor has not yet created its activation event.
                if (editorPid)
                {
                    EnumWindows([](HWND hwnd, LPARAM lParam) -> BOOL {
                        DWORD windowPid = 0;
                        GetWindowThreadProcessId(hwnd, &windowPid);
                        if (windowPid == static_cast<DWORD>(lParam) && IsWindowVisible(hwnd) && GetWindow(hwnd, GW_OWNER) == nullptr)
                        {
                            if (IsIconic(hwnd))
                            {
                                ShowWindow(hwnd, SW_RESTORE);
                            }
                            SetForegroundWindow(hwnd);
                            return FALSE;
                        }
                        return TRUE;
                    }, static_cast<LPARAM>(editorPid));
                }

                return true;
            }
            else
            {
                m_hEditorProcess.close();
                m_hEditorShutdownEvent.close();
            }
        }

        // Check if a standalone instance of the editor is already running.
        winrt::handle existingActivateEvent{ OpenEventW(EVENT_MODIFY_STATE, FALSE, KeyboardManagerConstants::EditorUIActivateEventName.c_str()) };
        if (existingActivateEvent)
        {
            AllowSetForegroundWindow(ASFW_ANY);
            SetEvent(existingActivateEvent.get());
            return true;
        }
        else if (GetLastError() == ERROR_ACCESS_DENIED)
        {
            Logger::warn(L"An elevated Keyboard Manager editor instance is already running and cannot be activated from the current privilege level.");
            return false;
        }

        unsigned long powertoys_pid = GetCurrentProcessId();
        std::wstring executable_args = std::to_wstring(powertoys_pid);

        winrt::handle shutdownEvent;
        GUID shutdownGuid{};
        if (SUCCEEDED(CoCreateGuid(&shutdownGuid)))
        {
            wchar_t guidBuffer[64]{};
            if (StringFromGUID2(shutdownGuid, guidBuffer, static_cast<int>(ARRAYSIZE(guidBuffer))) > 0)
            {
                std::wstring shutdownEventName = KeyboardManagerConstants::EditorUIShutdownEventPrefix + guidBuffer;
                HANDLE rawShutdownEvent = CreateEventW(nullptr, TRUE, FALSE, shutdownEventName.c_str());
                const DWORD createError = GetLastError();
                shutdownEvent.attach(rawShutdownEvent);
                if (shutdownEvent && createError != ERROR_ALREADY_EXISTS)
                {
                    executable_args += L" " + shutdownEventName;
                }
                else
                {
                    Logger::warn(L"Could not create the Keyboard Manager editor shutdown event.");
                    shutdownEvent.close();
                }
            }
        }

        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI };
        sei.lpFile = L"WinUI3Apps\\PowerToys.KeyboardManagerEditorUI.exe";
        sei.nShow = SW_SHOWNORMAL;
        sei.lpParameters = executable_args.c_str();
        if (ShellExecuteExW(&sei) == false)
        {
            Logger::error(L"Failed to start new keyboard manager editor");
            auto message = get_last_error_message(GetLastError());
            if (message.has_value())
            {
                Logger::error(message.value());
            }
            return false;
        }

        m_hEditorProcess.attach(sei.hProcess);
        if (m_hEditorProcess)
        {
            m_hEditorShutdownEvent = std::move(shutdownEvent);
            Trace::LaunchEditor(viaHotkey);
            return true;
        }

        return false;
    }

    // Process the hotkey event (invoked on the WH_KEYBOARD_LL hook thread; keep lock-free and non-blocking)
    virtual bool on_hotkey(size_t hotkeyId) override
    {
        if (!m_enabled.load(std::memory_order_acquire))
        {
            return false;
        }

        constexpr ULONGLONG hotkeyDebounceMs = 500;
        const auto now = GetTickCount64();
        if (now - m_lastHotkeyTime < hotkeyDebounceMs)
        {
            return true;
        }
        m_lastHotkeyTime = now;

        if (hotkeyId == 0 && m_open_new_editor_event_handle)
        {
            m_pendingHotkeyLaunch.store(true, std::memory_order_release);
            SetEvent(m_open_new_editor_event_handle);
        }

        return true;
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new KeyboardManager();
}

