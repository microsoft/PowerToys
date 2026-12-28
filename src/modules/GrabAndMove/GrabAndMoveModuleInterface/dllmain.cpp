#include "pch.h"
#include <interface/powertoy_module_interface.h>
#include "trace.h"
#include <common/logger/logger.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <common/utils/logger_helper.h>
#include <common/interop/shared_constants.h>
#include <atomic>
#include <future>
#include <mutex>

extern "C" IMAGE_DOS_HEADER __ImageBase;

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID lpReserved)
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

// The PowerToy name that will be shown in the settings.
const static wchar_t* MODULE_NAME = L"GrabAndMove";
// Add a description that will be shown in the module settings page.
const static wchar_t* MODULE_DESC = L"Move and resize windows with Alt+Drag (left button to move, right button to resize).";

class GrabAndMoveInterface : public PowertoyModuleIface
{
private:
    std::mutex m_lifecycle_mutex;
    std::future<void> m_launch;
    bool m_launchPending = false;
    std::atomic_bool m_enabled = false;
    HANDLE m_process{ nullptr };
    HANDLE m_reload_settings_event_handle{ nullptr };
    HANDLE m_exit_event_handle{ nullptr };

public:
    GrabAndMoveInterface()
    {
        LoggerHelpers::init_logger(L"GrabAndMove", L"ModuleInterface", LogSettings::grabAndMoveLoggerName);
        m_reload_settings_event_handle = CreateDefaultEvent(CommonSharedConstants::GRABANDMOVE_REFRESH_SETTINGS_EVENT);
        m_exit_event_handle = CreateDefaultEvent(CommonSharedConstants::GRABANDMOVE_EXIT_EVENT);
    }

    virtual const wchar_t* get_key() override
    {
        return L"GrabAndMove";
    }

    virtual void destroy() override
    {
        disable();
        // The worker still runs code from this DLL until CreateProcessW returns.
        if (m_launch.valid())
        {
            m_launch.wait();
        }
        delete this;
    }

    virtual const wchar_t* get_name() override
    {
        return MODULE_NAME;
    }

    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredGrabAndMoveEnabledValue();
    }

    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        PowerToysSettings::Settings settings(hinstance, get_name());
        settings.set_description(MODULE_DESC);
        settings.set_overview_link(L"https://aka.ms/powertoys");

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            auto values = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
            values.save_to_settings_file();

            // Signal the GrabAndMove process to reload settings
            if (m_reload_settings_event_handle)
            {
                SetEvent(m_reload_settings_event_handle);
            }
        }
        catch (const std::exception&)
        {
            Logger::error("[GrabAndMove] set_config: Failed to parse or apply config.");
        }
    }

    virtual void enable()
    {
        std::scoped_lock lock(m_lifecycle_mutex);
        if (m_launchPending)
        {
            m_enabled = true;
            return;
        }
        if (m_launch.valid())
        {
            m_launch.get();
        }

        if (m_process && WaitForSingleObject(m_process, 0) == WAIT_TIMEOUT)
        {
            m_enabled = true;
            Trace::Enable(true);
            Logger::debug(L"GrabAndMove process already running.");
            return;
        }

        if (m_process)
        {
            CloseHandle(m_process);
            m_process = nullptr;
        }

        // CreateProcessW can block. Let Runner finish startup and open Settings.
        m_enabled = true;
        m_launchPending = true;
        try
        {
            m_launch = std::async(std::launch::async, [this] { complete_launch(); });
        }
        catch (const std::exception& e)
        {
            m_launchPending = false;
            m_enabled = false;
            Logger::error("Could not schedule GrabAndMove launch: {}", e.what());
        }
    }

private:
    void complete_launch()
    {
        PROCESS_INFORMATION process{};
        try
        {
            process = create_suspended_process();
        }
        catch (const std::exception& e)
        {
            Logger::error("GrabAndMove launch failed: {}", e.what());
        }

        std::scoped_lock lock(m_lifecycle_mutex);
        if (process.hProcess)
        {
            if (m_enabled && m_exit_event_handle)
            {
                ResetEvent(m_exit_event_handle);
            }
            if (m_enabled && ResumeThread(process.hThread) != static_cast<DWORD>(-1))
            {
                m_process = process.hProcess;
                Trace::Enable(true);
                Logger::info(L"GrabAndMove process launched successfully (PID: {}).", process.dwProcessId);
            }
            else
            {
                TerminateProcess(process.hProcess, 0);
                CloseHandle(process.hProcess);
            }
            CloseHandle(process.hThread);
        }
        m_enabled = m_process != nullptr;
        m_launchPending = false;
    }

    static PROCESS_INFORMATION create_suspended_process()
    {
        Logger::info(L"Launching GrabAndMove process...");
        unsigned long powertoys_pid = GetCurrentProcessId();
        std::wstring args = std::to_wstring(powertoys_pid);
        std::wstring exe_name = L"PowerToys.GrabAndMove.exe";

        std::wstring resolved_path(MAX_PATH, L'\0');
        DWORD result = SearchPathW(
            nullptr,
            exe_name.c_str(),
            nullptr,
            static_cast<DWORD>(resolved_path.size()),
            resolved_path.data(),
            nullptr);

        if (result == 0 || result >= resolved_path.size())
        {
            Logger::error(
                L"Failed to locate GrabAndMove executable named '{}' at location '{}'",
                exe_name,
                resolved_path.c_str());
            return {};
        }

        resolved_path.resize(result);
        Logger::debug(L"Resolved executable path: {}", resolved_path);

        std::wstring command_line = L"\"" + resolved_path + L"\" " + args;

        STARTUPINFO si = { sizeof(si) };
        PROCESS_INFORMATION pi{};

        if (!CreateProcessW(
                resolved_path.c_str(),
                command_line.data(),
                nullptr,
                nullptr,
                TRUE,
                CREATE_SUSPENDED,
                nullptr,
                nullptr,
                &si,
                &pi))
        {
            Logger::error(L"Failed to launch GrabAndMove process. {}", get_last_error_or_default(GetLastError()));
            return {};
        }

        return pi;
    }

public:
    virtual void disable()
    {
        std::scoped_lock lock(m_lifecycle_mutex);
        Logger::info("GrabAndMove disabling");
        m_enabled = false;

        if (m_process)
        {
            if (m_exit_event_handle)
            {
                SetEvent(m_exit_event_handle);
            }
            constexpr DWORD timeout_ms = 1500;
            DWORD result = WaitForSingleObject(m_process, timeout_ms);

            if (result == WAIT_TIMEOUT)
            {
                Logger::warn("GrabAndMove: Process didn't exit in time. Forcing termination.");
                TerminateProcess(m_process, 0);
            }

            CloseHandle(m_process);
            m_process = nullptr;
        }

        Trace::Enable(false);
    }

    virtual bool is_enabled() override
    {
        return m_enabled;
    }

    virtual bool is_enabled_by_default() const override
    {
        return false;
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new GrabAndMoveInterface();
}
