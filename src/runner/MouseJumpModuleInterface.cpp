#include "pch.h"

#include "ModuleInterfaces.h"
#include <common/logger/logger.h>
#include "trace.h"
#include <common/SettingsAPI/settings_objects.h>
#include <common/interop/shared_constants.h>
#include <common/utils/process_path.h>
#include <common/utils/winapi_error.h>
#include <shellapi.h>

// The PowerToy name that will be shown in the settings.
static constexpr wchar_t MODULE_NAME[] = L"MouseJump";

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_WIN[] = L"win";
    const wchar_t JSON_KEY_ALT[] = L"alt";
    const wchar_t JSON_KEY_CTRL[] = L"ctrl";
    const wchar_t JSON_KEY_SHIFT[] = L"shift";
    const wchar_t JSON_KEY_CODE[] = L"code";
    const wchar_t JSON_KEY_ACTIVATION_SHORTCUT[] = L"activation_shortcut";

    struct FindWindowByPidData
    {
        DWORD pid;
        HWND hwnd;
    };

    // a callback function that can be used with EnumWindows to find the first
    // top-level window belonging to a given PID. stores the HWND in data->hwnd
    // and returns FALSE to stop enumeration when found, or TRUE to continue to
    // the next window. works for hidden windows as well as visible ones.
    BOOL CALLBACK FindWindowByPidProc(HWND hwnd, LPARAM lParam)
    {
        auto* data = reinterpret_cast<FindWindowByPidData*>(lParam);
        DWORD windowPid = 0;
        GetWindowThreadProcessId(hwnd, &windowPid);
        if (windowPid == data->pid)
        {
            data->hwnd = hwnd;
            return FALSE;
        }
        return TRUE;
    }
}

// Implement the PowerToy Module Interface and all the required methods.
class MouseJumpModuleInterface : public PowertoyModuleIface
{
private:
    // The PowerToy state.
    bool m_enabled = false;

    wil::unique_handle m_hProcess;

    Hotkey m_hotkey;

    // Handle to event used to invoke MouseJump
    wil::unique_handle m_hInvokeEvent;

    // Handle to event used to terminate MouseJump
    wil::unique_handle m_hTerminateEvent;

    void parse_hotkey(PowerToysSettings::PowerToyValues& settings)
    {
        auto settingsObject = settings.get_raw_json();
        if (settingsObject.GetView().Size())
        {
            try
            {
                auto jsonHotkeyObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_ACTIVATION_SHORTCUT);
                m_hotkey.win = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_WIN);
                m_hotkey.alt = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_ALT);
                m_hotkey.shift = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_SHIFT);
                m_hotkey.ctrl = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_CTRL);
                m_hotkey.key = static_cast<unsigned char>(jsonHotkeyObject.GetNamedNumber(JSON_KEY_CODE));
            }
            catch (...)
            {
                Logger::error("Failed to initialize Mouse Jump start shortcut");
            }
        }
        else
        {
            Logger::info("MouseJump settings are empty");
        }

        if (!m_hotkey.key)
        {
            Logger::info("MouseJump is going to use default shortcut");
            m_hotkey.win = true;
            m_hotkey.alt = false;
            m_hotkey.shift = true;
            m_hotkey.ctrl = false;
            m_hotkey.key = 'D';
        }
    }

    bool is_process_running()
    {
        return m_hProcess && WaitForSingleObject(m_hProcess.get(), 0) == WAIT_TIMEOUT;
    }

    void launch_process()
    {
        Logger::trace(L"Starting MouseJump process");
        unsigned long powertoys_pid = GetCurrentProcessId();

        std::wstring executable_args = L"";
        executable_args.append(std::to_wstring(powertoys_pid));

        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI };
        const auto executable = get_module_folderpath() + L"\\WinUI3Apps\\PowerToys.MouseJump.WinUI3.exe";
        sei.lpFile = executable.c_str();
        sei.nShow = SW_SHOWNORMAL;
        sei.lpParameters = executable_args.data();
        if (ShellExecuteExW(&sei))
        {
            Logger::trace("Successfully started the Mouse Jump process");
        }
        else
        {
            Logger::error(L"Mouse Jump failed to start. {}", get_last_error_or_default(GetLastError()));
        }

        m_hProcess.reset(sei.hProcess);
    }

    // Load initial settings from the persisted values.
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
    MouseJumpModuleInterface()
    {
        m_hInvokeEvent.reset(CreateDefaultEvent(CommonSharedConstants::MOUSE_JUMP_SHOW_PREVIEW_EVENT));
        m_hTerminateEvent.reset(CreateDefaultEvent(CommonSharedConstants::TERMINATE_MOUSE_JUMP_SHARED_EVENT));
        init_settings();
    };

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        Logger::trace("MouseJumpModuleInterface::destroy()");
        disable();
        delete this;
    }

    // Return the display name of the powertoy, this will be cached by the runner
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
        return powertoys_gpo::getConfiguredMouseJumpEnabledValue();
    }

    // Signal from the Settings editor to call a custom action.
    // This can be used to spawn more complex editors.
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
        Logger::trace("MouseJumpModuleInterface::enable()");
        if (m_enabled || !m_hInvokeEvent || !m_hTerminateEvent)
        {
            return;
        }
        ResetEvent(m_hInvokeEvent.get());
        ResetEvent(m_hTerminateEvent.get());

        // pre-launch the ui exe so its window is ready before the first hotkey press
        launch_process();

        m_enabled = true;
        Trace::MouseJump::Enable(true);
    }

    // Disable the powertoy
    virtual void disable()
    {
        Logger::trace("MouseJumpModuleInterface::disable()");
        if (!m_enabled)
        {
            return;
        }
        ResetEvent(m_hInvokeEvent.get());
        SetEvent(m_hTerminateEvent.get());
        if (m_hProcess && WaitForSingleObject(m_hProcess.get(), 1500) == WAIT_TIMEOUT)
        {
            TerminateProcess(m_hProcess.get(), 1);
        }
        m_hProcess.reset();
        m_enabled = false;
        Trace::MouseJump::Enable(false);
    }

    virtual bool on_hotkey(size_t /*hotkeyId*/) override
    {
        if (m_enabled)
        {
            Logger::trace(L"MouseJump hotkey pressed");
            Trace::MouseJump::InvokeJumpTool();
            if (!is_process_running())
            {
                launch_process();
            }

            // find the winui3 window by pid. if we don't find one (e.g. the
            // process is still starting up), drop this activation — the user
            // can press the hotkey again once it's ready
            if (!m_hProcess)
            {
                return true;
            }
            FindWindowByPidData findData{ GetProcessId(m_hProcess.get()), nullptr };
            EnumWindows(FindWindowByPidProc, reinterpret_cast<LPARAM>(&findData));
            if (findData.hwnd == nullptr)
            {
                Logger::warn(L"WinUI3 window not ready yet - dropping activation. Press the hotkey again.");
                return true;
            }

            // on_hotkey() is called by the "runner" process in response to a
            // hotkey activation. the hotkey activation means the runner process
            // hook thread has the "last input" status, which in turn means we
            // can call SetForegroundWindow on the ui exe window to make it the
            // foreground window. this is more reliable than other options like
            // AllowSetForegroundWindow (which the runner invalidates by calling
            // SendInput straight after it calls action()).
            BOOL sfwResult = SetForegroundWindow(findData.hwnd);
            if (sfwResult)
            {
                Logger::trace(L"SetForegroundWindow on WinUI3 window succeeded with result {}", sfwResult);
            }
            else
            {
                Logger::warn(L"SetForegroundWindow on WinUI3 window failed with result {}. {}", sfwResult, get_last_error_or_default(GetLastError()));
            }

            SetEvent(m_hInvokeEvent.get());
            return true;
        }

        return false;
    }

    virtual size_t get_hotkeys(Hotkey* hotkeys, size_t buffer_size) override
    {
        if (m_hotkey.key)
        {
            if (hotkeys && buffer_size >= 1)
            {
                hotkeys[0] = m_hotkey;
            }

            return 1;
        }
        else
        {
            return 0;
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

};

PowertoyModuleIface* CreateMouseJumpModule()
{
    return new MouseJumpModuleInterface();
}
