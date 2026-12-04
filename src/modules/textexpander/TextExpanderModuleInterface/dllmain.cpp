#include "pch.h"

#include "trace.h"
#include "TextExpanderConstants.h"

#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/interop/shared_constants.h>
#include <common/logger/logger.h>
#include <common/utils/elevation.h>
#include <common/utils/logger_helper.h>
#include <common/utils/process_path.h>
#include <common/utils/resources.h>
#include <common/utils/winapi_error.h>

#include <chrono>
#include <condition_variable>
#include <filesystem>
#include <mutex>
#include <string>
#include <system_error>
#include <thread>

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

const static wchar_t* MODULE_NAME = L"TextExpander";
const static wchar_t* MODULE_DESC = L"Expands short triggers you type into longer snippets.";

// The engine is a self-contained .NET process living beside the runner. Stored relative, but
// always resolved against this DLL's own directory before launch -- see resolve_engine_path.
const static wchar_t* ENGINE_PATH = L"WinUI3Apps\\PowerToys.TextExpander.exe";

// --instance:powertoys scopes the engine's single-instance mutex and message-window class to
// this module.
const static wchar_t* ENGINE_ARGS = L"--instance:powertoys";

// Wait budgets for graceful engine exit so an in-flight paste can restore the clipboard
// without starving Runner's main thread or Windows' 5-second WM_ENDSESSION shutdown limit.
static constexpr DWORD DISABLE_EXIT_TIMEOUT_MS = 5000;
static constexpr DWORD DESTROY_EXIT_TIMEOUT_MS = 1500;
static constexpr DWORD TERMINATE_WAIT_TIMEOUT_MS = 500;

// Bounded elevated-logon retry when Runner starts before Explorer creates the shell window.
static constexpr std::chrono::milliseconds SHELL_RETRY_INTERVAL{ 1000 };
static constexpr int SHELL_RETRY_MAX_ATTEMPTS = 10;

// Where the Settings app writes this module's configuration. Passed explicitly so the
// dependency is visible on the command line. The engine watches the file, so changes apply live.
static std::wstring settings_argument()
{
    try
    {
        std::wstring path = PTSettingsHelper::get_module_save_file_location(TextExpanderConstants::ModuleKey);
        if (!path.empty())
        {
            // Quoted: the path is under a user profile, which routinely contains spaces.
            return L" --settings:\"" + path + L"\"";
        }
    }
    catch (...)
    {
    }

    Logger::warn(L"Could not resolve settings path; the engine will fall back to default settings.");
    return L"";
}

class TextExpander : public PowertoyModuleIface
{
    std::wstring app_key;

private:
    enum class LaunchResult
    {
        Succeeded,
        ShellUnavailable,
        Failed
    };

    // Protects runtime process, enabled, and retry state shared with is_enabled() and the retry thread.
    mutable std::mutex m_state_mutex;
    std::condition_variable m_retry_cv;
    bool m_enabled{ false };
    bool m_retry_pending{ false };
    bool m_retry_cancelled{ false };
    wil::unique_handle m_job;
    wil::unique_process_information m_process_info;
    std::thread m_retry_thread;

    // Checks whether the tracked engine process handle still refers to a live process.
    // Caller must hold m_state_mutex.
    bool is_process_running() const
    {
        return m_process_info.hProcess != nullptr && WaitForSingleObject(m_process_info.hProcess, 0) == WAIT_TIMEOUT;
    }

    /// <summary>
    /// The engine's absolute path, anchored to the directory holding this DLL.
    ///
    /// Passing ENGINE_PATH straight to CreateProcessW would resolve it against the current
    /// working directory, which other code in the runner process can change. Resolving against
    /// this DLL's own location ensures only the installed engine is launched.
    /// </summary>
    static std::wstring resolve_engine_path()
    {
        const std::wstring module_path = get_module_filename(reinterpret_cast<HMODULE>(&__ImageBase));
        if (module_path.empty())
        {
            Logger::error(L"PowerToys TextExpander could not resolve its own module path");
            return {};
        }

        const std::filesystem::path parent_dir = std::filesystem::path(module_path).parent_path();
        if (parent_dir.empty())
        {
            Logger::error(L"PowerToys TextExpander module path has no directory component");
            return {};
        }

        return (parent_dir / ENGINE_PATH).wstring();
    }

    // Whether the engine must not inherit the runner's token: it is elevated, or the token can't be read.
    // Fails closed (unlike common/utils/elevation.h's is_process_elevated, which returns false on error)
    // so an elevated runner never falls back to launching an elevated engine.
    static bool runner_may_be_elevated()
    {
        wil::unique_handle token;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
        {
            return true;
        }

        TOKEN_ELEVATION elevation = {};
        DWORD size = 0;
        const bool read = GetTokenInformation(token.get(), TokenElevation, &elevation, sizeof(elevation), &size) != FALSE;
        return !read || elevation.TokenIsElevated != 0;
    }

    // Signals our tracked engine to exit via its exit event, waits up to timeout_ms when signaled,
    // and falls back to TerminateProcess immediately if signaling failed or the wait timed out.
    static void stop_owned_process(HANDLE process, DWORD timeout_ms)
    {
        if (!process || WaitForSingleObject(process, 0) == WAIT_OBJECT_0)
        {
            return;
        }

        bool signaled = false;
        wil::unique_handle exit_event(CreateEventW(nullptr, FALSE, FALSE, CommonSharedConstants::TEXT_EXPANDER_EXIT_EVENT));
        if (!exit_event)
        {
            Logger::warn(L"Failed to create exit event for PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
        }
        else if (!SetEvent(exit_event.get()))
        {
            Logger::warn(L"Failed to signal exit event for PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
        }
        else
        {
            Logger::trace(L"Signaled exit event for PowerToys TextExpander.");
            signaled = true;
        }

        if (signaled)
        {
            if (WaitForSingleObject(process, timeout_ms) == WAIT_OBJECT_0)
            {
                return;
            }

            Logger::warn(L"PowerToys TextExpander did not exit within {} ms; terminating it.", timeout_ms);
        }

        if (!TerminateProcess(process, 1))
        {
            Logger::warn(L"Failed to terminate PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
        }
        else
        {
            WaitForSingleObject(process, TERMINATE_WAIT_TIMEOUT_MS);
        }
    }

    // Caller must hold m_state_mutex.
    LaunchResult launch_process_locked()
    {
        Logger::trace(L"Launching PowerToys TextExpander process");
        m_process_info.reset();
        m_job.reset();

        const unsigned long powertoys_pid = GetCurrentProcessId();

        const std::wstring application_path = resolve_engine_path();
        if (application_path.empty())
        {
            Logger::error(L"PowerToys TextExpander not started: engine path unresolved");
            return LaunchResult::Failed;
        }

        // The engine watches the runner pid and exits with it, so it never outlives the runner
        // while holding a keyboard hook.
        const std::wstring args = std::to_wstring(powertoys_pid) + L" " + ENGINE_ARGS + settings_argument();
        Logger::trace(L"PowerToys TextExpander launching: \"{}\" {}", application_path, args);

        // A runner that isn't elevated has a token that the engine can simply inherit, which also works
        // at sign-in, before Explorer has created the shell window. An elevated runner's token must
        // not be passed on, so the engine is then started from the shell, and not at all without one.
        wil::unique_process_information process_info;
        const bool from_shell = runner_may_be_elevated();
        if (from_shell)
        {
            if (!GetShellWindow())
            {
                Logger::warn(L"PowerToys Text Expander could not find the desktop shell to launch its medium-integrity engine");
                return LaunchResult::ShellUnavailable;
            }

            if (!run_non_elevated(application_path, args, process_info, nullptr, true, true))
            {
                if (!GetShellWindow())
                {
                    return LaunchResult::ShellUnavailable;
                }

                Logger::error(L"PowerToys Text Expander failed to start as the desktop user.");
                return LaunchResult::Failed;
            }
        }
        else
        {
            std::wstring full_command_path = L"\"" + application_path + L"\" " + args;
            STARTUPINFOW startup_info = { sizeof(startup_info) };
            if (!CreateProcessW(
                    application_path.c_str(),
                    full_command_path.data(),
                    nullptr,
                    nullptr,
                    FALSE,
                    CREATE_SUSPENDED,
                    nullptr,
                    nullptr,
                    &startup_info,
                    &process_info))
            {
                const DWORD error = GetLastError();
                Logger::error(L"PowerToys Text Expander failed to start with error: {}", error);
                return LaunchResult::Failed;
            }
        }

        // Assign the suspended engine to an anonymous Job Object so an unexpected Runner crash
        // or forced kill immediately terminates the medium-IL engine via the kernel.
        wil::unique_handle job(CreateJobObjectW(nullptr, nullptr));
        if (!job)
        {
            Logger::warn(L"PowerToys Text Expander failed to create job object. {}", get_last_error_or_default(GetLastError()));
        }
        else
        {
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION jeli = {};
            jeli.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK;
            if (!SetInformationJobObject(job.get(), JobObjectExtendedLimitInformation, &jeli, sizeof(jeli)))
            {
                Logger::warn(L"PowerToys Text Expander failed to configure job object. {}", get_last_error_or_default(GetLastError()));
                job.reset();
            }
            else if (!AssignProcessToJobObject(job.get(), process_info.hProcess))
            {
                // Ignore gracefully if the process is already in a job disallowing nesting.
                Logger::warn(L"PowerToys Text Expander failed to assign engine to job object. {}", get_last_error_or_default(GetLastError()));
                job.reset();
            }
        }

        // Always resume the suspended primary thread before closing the thread handle.
        if (process_info.hThread)
        {
            if (ResumeThread(process_info.hThread) == static_cast<DWORD>(-1))
            {
                Logger::error(L"PowerToys Text Expander failed to resume engine thread. {}", get_last_error_or_default(GetLastError()));
                TerminateProcess(process_info.hProcess, 1);
                return LaunchResult::Failed;
            }

            CloseHandle(process_info.hThread);
            process_info.hThread = nullptr;
        }

        m_job = std::move(job);
        m_process_info = std::move(process_info);
        return LaunchResult::Succeeded;
    }

    void retry_shell_launch()
    {
        for (int attempt = 1; attempt <= SHELL_RETRY_MAX_ATTEMPTS; ++attempt)
        {
            {
                std::unique_lock lock(m_state_mutex);
                if (m_retry_cv.wait_for(lock, SHELL_RETRY_INTERVAL, [this] { return m_retry_cancelled; }))
                {
                    m_retry_pending = false;
                    return;
                }
            }

            if (!GetShellWindow())
            {
                Logger::trace(L"PowerToys Text Expander waiting for desktop shell (attempt {}/{})", attempt, SHELL_RETRY_MAX_ATTEMPTS);
                continue;
            }

            bool launched = false;
            {
                std::scoped_lock lock(m_state_mutex);
                if (m_retry_cancelled || !m_enabled)
                {
                    m_retry_pending = false;
                    return;
                }

                if (is_process_running())
                {
                    m_retry_pending = false;
                    return;
                }

                const LaunchResult result = launch_process_locked();
                if (result == LaunchResult::Succeeded)
                {
                    m_retry_pending = false;
                    launched = true;
                }
                else if (result == LaunchResult::Failed)
                {
                    m_retry_pending = false;
                    m_enabled = false;
                    return;
                }
            }

            if (launched)
            {
                Trace::EnableTextExpander(true);
                return;
            }
        }

        std::scoped_lock lock(m_state_mutex);
        m_retry_pending = false;
        if (!m_retry_cancelled && !is_process_running())
        {
            m_enabled = false;
            Logger::error(L"PowerToys Text Expander could not find the desktop shell after {} attempts; engine not started.", SHELL_RETRY_MAX_ATTEMPTS);
        }
    }

    // Must be called WITHOUT holding m_state_mutex so the retry thread can acquire it and exit.
    void cancel_retry_thread()
    {
        std::thread retry_thread;
        {
            std::scoped_lock lock(m_state_mutex);
            m_retry_cancelled = true;
            m_retry_pending = false;
            retry_thread = std::move(m_retry_thread);
            m_retry_cv.notify_one();
        }

        if (retry_thread.joinable())
        {
            retry_thread.join();
        }
    }

    void stop_engine(DWORD timeout_ms, bool trace_disable)
    {
        cancel_retry_thread();

        bool was_enabled = false;
        wil::unique_process_information process_info;
        wil::unique_handle job;
        {
            std::scoped_lock lock(m_state_mutex);
            was_enabled = m_enabled;
            m_enabled = false;
            process_info = std::move(m_process_info);
            job = std::move(m_job);
        }

        if (was_enabled || process_info.hProcess)
        {
            Logger::trace(L"Disabling TextExpander... {}", was_enabled);

            if (process_info.hProcess)
            {
                stop_owned_process(process_info.hProcess, timeout_ms);
            }
        }

        // Close process and Job Object handles only after the graceful wait completes.
        process_info.reset();
        job.reset();

        if (trace_disable)
        {
            Trace::EnableTextExpander(false);
        }
    }

public:
    TextExpander()
    {
        app_key = TextExpanderConstants::ModuleKey;
        LoggerHelpers::init_logger(app_key, L"ModuleInterface", "TextExpander");
        Logger::info("TextExpander object is constructing");
    }

    ~TextExpander() = default;

    virtual void destroy() override
    {
        stop_engine(DESTROY_EXIT_TIMEOUT_MS, false);
        delete this;
    }

    virtual const wchar_t* get_name() override
    {
        return MODULE_NAME;
    }

    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        PowerToysSettings::Settings settings(hinstance, get_name());
        settings.set_description(MODULE_DESC);

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    virtual const wchar_t* get_key() override
    {
        return app_key.c_str();
    }

    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredTextExpanderEnabledValue();
    }

    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            values.save_to_settings_file();
        }
        catch (std::exception&)
        {
            // Improper JSON.
        }
    }

    virtual void enable() override
    {
        {
            std::scoped_lock lock(m_state_mutex);
            if (m_enabled && (is_process_running() || m_retry_pending))
            {
                return;
            }
        }

        // Reap any previously finished retry thread before launching or starting a new one.
        cancel_retry_thread();

        bool start_retry = false;
        bool launched = false;
        {
            std::scoped_lock lock(m_state_mutex);
            if (m_enabled && (is_process_running() || m_retry_pending))
            {
                return;
            }

            const LaunchResult result = launch_process_locked();
            if (result == LaunchResult::Succeeded)
            {
                m_enabled = true;
                launched = true;
            }
            else if (result == LaunchResult::ShellUnavailable)
            {
                // Keep m_enabled true while the bounded retry waits for Explorer at elevated logon,
                // so Runner does not prematurely persist TextExpander as disabled.
                m_enabled = true;
                m_retry_pending = true;
                m_retry_cancelled = false;
                try
                {
                    m_retry_thread = std::thread(&TextExpander::retry_shell_launch, this);
                    start_retry = true;
                }
                catch (const std::system_error& ex)
                {
                    Logger::error("PowerToys Text Expander failed to start shell retry thread: {}", ex.what());
                    m_retry_pending = false;
                    m_enabled = false;
                }
            }
            else
            {
                m_enabled = false;
            }
        }

        if (start_retry)
        {
            Logger::info(L"PowerToys Text Expander desktop shell not ready yet; scheduling bounded retry.");
        }
        else if (launched)
        {
            Trace::EnableTextExpander(true);
        }
    }

    virtual void disable() override
    {
        stop_engine(DISABLE_EXIT_TIMEOUT_MS, true);
    }

    virtual bool is_enabled() override
    {
        std::scoped_lock lock(m_state_mutex);
        return m_enabled;
    }

    virtual bool is_enabled_by_default() const override
    {
        return false;
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new TextExpander();
}
