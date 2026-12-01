#include "pch.h"
#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/interop/shared_constants.h>
#include "trace.h"
#include "TextExpanderConstants.h"
#include <common/logger/logger.h>

#include <common/utils/logger_helper.h>
#include <common/utils/resources.h>
#include <common/utils/winapi_error.h>

#include <shlobj.h>
#include <algorithm>
#include <atomic>
#include <mutex>
#include <string>
#include <system_error>
#include <thread>
#include <vector>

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
// always resolved against the runner's own directory before launch -- see resolve_engine_path.
const static wchar_t* ENGINE_PATH = L"WinUI3Apps\\PowerToys.TextExpander.exe";

// --managed runs the engine without UI of its own; PowerToys owns the UI.
// --instance:powertoys scopes the engine's single-instance mutex and message-window class to
// this module, so the runner can always find and stop the engines it started, this session's or earlier.
const static wchar_t* ENGINE_ARGS = L"--managed --instance:powertoys";

// The window of an engine started with --instance:powertoys, the message that asks it to exit, and its file name, as in
// the engine's Program.cs. The window and the message are as old as the engine, so an engine from any build answers.
const static wchar_t* ENGINE_WINDOW_CLASS = L"PowerToys.TextExpander.MessageWindow.powertoys";
const static wchar_t* ENGINE_SHUTDOWN_MESSAGE = L"PowerToys.TextExpander.RequestShutdown";
const static wchar_t* ENGINE_FILE_NAME = L"PowerToys.TextExpander.exe";

// Wait budgets for graceful engine exit so an in-flight paste can restore the clipboard
// without starving Runner's main thread or Windows' 5-second WM_ENDSESSION shutdown limit.
static constexpr DWORD DISABLE_EXIT_TIMEOUT_MS = 5000;
static constexpr DWORD DISABLE_UNSIGNALED_EXIT_TIMEOUT_MS = 1500;
static constexpr DWORD DESTROY_EXIT_TIMEOUT_MS = 1500;
static constexpr DWORD OTHER_ENGINE_EXIT_TIMEOUT_MS = 1500;
static constexpr DWORD TERMINATE_WAIT_TIMEOUT_MS = 500;

// Bounded elevated-logon retry when Runner starts before Explorer creates the shell window.
static constexpr DWORD SHELL_RETRY_INTERVAL_MS = 1000;
static constexpr int SHELL_RETRY_MAX_ATTEMPTS = 10;

// Upper bound for dynamic module path growth in resolve_engine_path().
static constexpr size_t MAX_MODULE_PATH_CHARS = 32768;

// Where the Settings app writes this module's configuration. Passed explicitly so the
// dependency is visible on the command line. The engine watches the file, so changes apply live.
static std::wstring settings_argument()
{
    wchar_t* localAppData = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &localAppData)) || !localAppData)
    {
        Logger::warn(L"Could not resolve LocalAppData; the engine will fall back to environment settings.");
        if (localAppData)
        {
            CoTaskMemFree(localAppData);
        }
        return L"";
    }

    std::wstring path = std::wstring(localAppData) + L"\\Microsoft\\PowerToys\\" +
                        TextExpanderConstants::ModuleKey + L"\\settings.json";
    CoTaskMemFree(localAppData);

    // Quoted: the path is under a user profile, which routinely contains spaces.
    return L" --settings:\"" + path + L"\"";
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

    // Serializes public lifecycle transitions (enable/disable/destroy). Never acquired by the
    // background retry thread or is_enabled(), preventing lock-order inversion during join().
    std::mutex m_lifecycle_mutex;

    // Protects runtime process/enabled state shared with is_enabled() and the retry thread.
    mutable std::mutex m_state_mutex;
    bool m_enabled{ false };
    bool m_retry_pending{ false };
    PROCESS_INFORMATION p_info{};
    HANDLE m_job{ nullptr };

    std::atomic<bool> m_retry_cancelled{ false };
    HANDLE m_retry_cancel_event{ nullptr };
    std::thread m_retry_thread;

    static bool create_process_from_shell(
        const std::wstring& application_path,
        std::wstring& command_line,
        PROCESS_INFORMATION* process_info,
        bool* shell_unavailable)
    {
        if (shell_unavailable)
        {
            *shell_unavailable = false;
        }

        HWND shell_window = GetShellWindow();
        if (!shell_window)
        {
            if (shell_unavailable)
            {
                *shell_unavailable = true;
            }
            Logger::warn(L"PowerToys Text Expander could not find the desktop shell to launch its medium-integrity engine");
            return false;
        }

        DWORD shell_pid = 0;
        GetWindowThreadProcessId(shell_window, &shell_pid);
        HANDLE shell_process = shell_pid ? OpenProcess(PROCESS_CREATE_PROCESS, FALSE, shell_pid) : nullptr;
        if (!shell_process)
        {
            if (shell_unavailable && (shell_pid == 0 || !GetShellWindow()))
            {
                *shell_unavailable = true;
            }
            Logger::error(L"PowerToys Text Expander could not open the desktop shell process");
            return false;
        }

        SIZE_T attribute_list_size = 0;
        InitializeProcThreadAttributeList(nullptr, 1, 0, &attribute_list_size);
        if (GetLastError() != ERROR_INSUFFICIENT_BUFFER || attribute_list_size == 0)
        {
            CloseHandle(shell_process);
            Logger::error(L"PowerToys Text Expander could not size process attributes");
            return false;
        }

        std::vector<char> attribute_buffer(attribute_list_size);
        auto attribute_list = reinterpret_cast<PPROC_THREAD_ATTRIBUTE_LIST>(attribute_buffer.data());
        if (!InitializeProcThreadAttributeList(attribute_list, 1, 0, &attribute_list_size))
        {
            CloseHandle(shell_process);
            Logger::error(L"PowerToys Text Expander could not initialize process attributes");
            return false;
        }

        HANDLE parent_process = shell_process;
        const bool attributes_set = UpdateProcThreadAttribute(
            attribute_list,
            0,
            PROC_THREAD_ATTRIBUTE_PARENT_PROCESS,
            &parent_process,
            sizeof(parent_process),
            nullptr,
            nullptr) != FALSE;

        STARTUPINFOEXW startup_info = {};
        startup_info.StartupInfo.cb = sizeof(startup_info);
        startup_info.lpAttributeList = attribute_list;

        const bool created = attributes_set && (CreateProcessW(
            application_path.c_str(),
            command_line.data(),
            nullptr,
            nullptr,
            FALSE,
            EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED,
            nullptr,
            nullptr,
            &startup_info.StartupInfo,
            process_info) != FALSE);

        DWORD error = created ? ERROR_SUCCESS : GetLastError();
        DeleteProcThreadAttributeList(attribute_list);
        CloseHandle(shell_process);
        SetLastError(error);
        return created;
    }

    // Checks whether the tracked engine process handle still refers to a live process.
    // Caller must hold m_state_mutex.
    bool is_process_running() const
    {
        return p_info.hProcess != nullptr && WaitForSingleObject(p_info.hProcess, 0) == WAIT_TIMEOUT;
    }

    // Closes the thread, process, and Job Object handles and clears the record. CreateProcess does
    // not touch PROCESS_INFORMATION on failure, so without this a failed enable() leaves the previous
    // cycle's already-closed handle values in place -- and the next disable() would call
    // TerminateProcess on a handle value Windows may since have recycled into an unrelated
    // process, then close it twice. Caller must hold m_state_mutex.
    void reset_process_info()
    {
        if (p_info.hThread)
        {
            CloseHandle(p_info.hThread);
        }
        if (p_info.hProcess)
        {
            CloseHandle(p_info.hProcess);
        }
        if (m_job)
        {
            CloseHandle(m_job);
            m_job = nullptr;
        }
        p_info = {};
    }

    /// <summary>
    /// The engine's absolute path, anchored to the directory holding this DLL.
    ///
    /// Passing ENGINE_PATH straight to CreateProcessW would resolve it against the current
    /// working directory, which other code in the runner process can change. Resolving against
    /// this DLL's own location (as LightSwitch and GrabAndMove do) ensures only the installed
    /// engine is launched.
    /// </summary>
    static std::wstring resolve_engine_path()
    {
        HINSTANCE self = reinterpret_cast<HINSTANCE>(&__ImageBase);

        std::wstring module_path(MAX_PATH, L'\0');
        DWORD length = 0;
        for (;;)
        {
            length = GetModuleFileNameW(self, module_path.data(), static_cast<DWORD>(module_path.size()));
            if (length == 0)
            {
                Logger::error(L"PowerToys TextExpander could not resolve its own module path");
                return {};
            }

            if (length < module_path.size())
            {
                break;
            }

            if (module_path.size() >= MAX_MODULE_PATH_CHARS)
            {
                Logger::error(L"PowerToys TextExpander module path exceeds maximum supported length");
                return {};
            }

            const size_t doubled = module_path.size() * 2;
            module_path.resize(doubled < MAX_MODULE_PATH_CHARS ? doubled : MAX_MODULE_PATH_CHARS, L'\0');
        }

        module_path.resize(length);

        size_t separator = module_path.find_last_of(L'\\');
        if (separator == std::wstring::npos)
        {
            Logger::error(L"PowerToys TextExpander module path has no directory component");
            return {};
        }

        return module_path.substr(0, separator + 1) + ENGINE_PATH;
    }

    // Whether the engine must not inherit the runner's token: it is elevated, or can't be read.
    // is_process_elevated in common/utils/elevation.h reads the same flag, but including that
    // header would pull WIL into this module.
    static bool runner_may_be_elevated()
    {
        HANDLE token = nullptr;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
        {
            return true;
        }

        TOKEN_ELEVATION elevation = {};
        DWORD size = 0;
        const bool read = GetTokenInformation(token, TokenElevation, &elevation, sizeof(elevation), &size) != FALSE;
        CloseHandle(token);
        return !read || elevation.TokenIsElevated != 0;
    }

    // Whether process runs a Text Expander engine: a window of the engine's class could belong to any process.
    static bool is_engine_process(HANDLE process)
    {
        std::wstring path(MAX_MODULE_PATH_CHARS, L'\0');
        DWORD size = static_cast<DWORD>(path.size());
        if (!QueryFullProcessImageNameW(process, 0, path.data(), &size))
        {
            return false;
        }

        path.resize(size);
        size_t separator = path.find_last_of(L'\\');
        return _wcsicmp(path.c_str() + (separator == std::wstring::npos ? 0 : separator + 1), ENGINE_FILE_NAME) == 0;
    }

    // Posts a non-blocking shutdown message to any engine process other than keep_pid without
    // waiting on it, so DLL load never stalls Runner's main thread.
    static void request_other_engines_shutdown(DWORD keep_pid)
    {
        const UINT shutdown_message = RegisterWindowMessageW(ENGINE_SHUTDOWN_MESSAGE);
        if (shutdown_message == 0)
        {
            return;
        }

        std::vector<DWORD> pids;
        for (HWND window = FindWindowExW(nullptr, nullptr, ENGINE_WINDOW_CLASS, nullptr); window;
             window = FindWindowExW(nullptr, window, ENGINE_WINDOW_CLASS, nullptr))
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(window, &pid);
            if (pid == 0 || pid == keep_pid || std::find(pids.begin(), pids.end(), pid) != pids.end())
            {
                continue;
            }

            HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
            if (!process)
            {
                continue;
            }

            const bool is_engine = is_engine_process(process);
            CloseHandle(process);
            if (!is_engine)
            {
                continue;
            }

            pids.push_back(pid);
            Logger::info(L"Asking a Text Expander engine this runner didn't start to exit (process {}).", pid);
            if (!PostMessageW(window, shutdown_message, 0, 0))
            {
                Logger::warn(L"Could not ask Text Expander engine {} to exit. {}", pid, get_last_error_or_default(GetLastError()));
            }
        }
    }

    // Posts RequestShutdown directly to a specific engine PID's message window if present.
    static bool post_shutdown_to_process(DWORD target_pid)
    {
        if (target_pid == 0)
        {
            return false;
        }

        const UINT shutdown_message = RegisterWindowMessageW(ENGINE_SHUTDOWN_MESSAGE);
        if (shutdown_message == 0)
        {
            return false;
        }

        for (HWND window = FindWindowExW(nullptr, nullptr, ENGINE_WINDOW_CLASS, nullptr); window;
             window = FindWindowExW(nullptr, window, ENGINE_WINDOW_CLASS, nullptr))
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(window, &pid);
            if (pid == target_pid)
            {
                return PostMessageW(window, shutdown_message, 0, 0) != FALSE;
            }
        }

        return false;
    }

    // Asks every engine PowerToys started in this session to exit, except keep_pid, and terminates any still running
    // within OTHER_ENGINE_EXIT_TIMEOUT_MS total. Windows that could not be signaled are terminated immediately rather
    // than waiting out the timeout.
    static void stop_other_engines(DWORD keep_pid)
    {
        struct EngineProcess
        {
            DWORD pid{ 0 };
            HANDLE process{ nullptr };
            bool signaled{ false };
        };

        const UINT shutdown_message = RegisterWindowMessageW(ENGINE_SHUTDOWN_MESSAGE);
        std::vector<DWORD> pids;
        std::vector<EngineProcess> engines;
        for (HWND window = FindWindowExW(nullptr, nullptr, ENGINE_WINDOW_CLASS, nullptr); window;
             window = FindWindowExW(nullptr, window, ENGINE_WINDOW_CLASS, nullptr))
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(window, &pid);
            if (pid == 0 || pid == keep_pid || std::find(pids.begin(), pids.end(), pid) != pids.end())
            {
                continue;
            }

            HANDLE process = OpenProcess(SYNCHRONIZE | PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
            if (!process)
            {
                Logger::warn(L"Could not open a Text Expander engine this runner didn't start (process {}). {}", pid, get_last_error_or_default(GetLastError()));
                continue;
            }

            if (!is_engine_process(process))
            {
                CloseHandle(process);
                continue;
            }

            // The engine exits as it does for the runner's own request, putting back a clipboard a paste borrowed.
            Logger::info(L"Asking a Text Expander engine this runner didn't start to exit (process {}).", pid);
            const bool signaled = shutdown_message != 0 && PostMessageW(window, shutdown_message, 0, 0) != FALSE;
            if (!signaled)
            {
                Logger::warn(L"Could not ask Text Expander engine {} to exit. {}", pid, get_last_error_or_default(GetLastError()));
            }

            pids.push_back(pid);
            engines.push_back({ pid, process, signaled });
        }

        const ULONGLONG deadline = GetTickCount64() + OTHER_ENGINE_EXIT_TIMEOUT_MS;
        for (const EngineProcess& engine : engines)
        {
            DWORD wait_ms = 0;
            if (engine.signaled)
            {
                const ULONGLONG now = GetTickCount64();
                wait_ms = now < deadline ? static_cast<DWORD>(deadline - now) : 0;
            }

            if (WaitForSingleObject(engine.process, wait_ms) != WAIT_OBJECT_0)
            {
                Logger::warn(L"Text Expander engine {} did not exit when asked; terminating it.", engine.pid);
                if (TerminateProcess(engine.process, 1))
                {
                    WaitForSingleObject(engine.process, TERMINATE_WAIT_TIMEOUT_MS);
                }
                else
                {
                    Logger::warn(L"Failed to terminate Text Expander engine {}. {}", engine.pid, get_last_error_or_default(GetLastError()));
                }
            }

            CloseHandle(engine.process);
        }
    }

    // Signals our tracked engine to exit gracefully (event + direct RequestShutdown message if
    // its window is present), waits up to the caller's budget, and falls back to TerminateProcess.
    static void stop_owned_process(
        HANDLE process,
        DWORD process_id,
        DWORD signaled_timeout_ms,
        DWORD unsignaled_timeout_ms)
    {
        if (!process)
        {
            return;
        }

        if (WaitForSingleObject(process, 0) == WAIT_OBJECT_0)
        {
            return;
        }

        bool signaled = false;

        HANDLE exitEvent = CreateEventW(nullptr, FALSE, FALSE, CommonSharedConstants::TEXT_EXPANDER_EXIT_EVENT);
        if (!exitEvent)
        {
            Logger::warn(L"Failed to create exit event for PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
        }
        else
        {
            if (!SetEvent(exitEvent))
            {
                Logger::warn(L"Failed to signal exit event for PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
            }
            else
            {
                Logger::trace(L"Signaled exit event for PowerToys TextExpander.");
                signaled = true;
            }

            CloseHandle(exitEvent);
        }

        // Also post RequestShutdown directly if the message window exists (non-blocking backup).
        if (post_shutdown_to_process(process_id))
        {
            signaled = true;
        }

        const DWORD wait_timeout = signaled ? signaled_timeout_ms : unsignaled_timeout_ms;
        if (WaitForSingleObject(process, wait_timeout) != WAIT_OBJECT_0)
        {
            Logger::warn(L"PowerToys TextExpander did not exit within {} ms; terminating it.", wait_timeout);
            if (!TerminateProcess(process, 1))
            {
                Logger::warn(L"Failed to terminate PowerToys TextExpander. {}", get_last_error_or_default(GetLastError()));
            }
            else
            {
                WaitForSingleObject(process, TERMINATE_WAIT_TIMEOUT_MS);
            }
        }
    }

    // Caller must hold m_state_mutex.
    LaunchResult launch_process_locked()
    {
        Logger::trace(L"Launching PowerToys TextExpander process");
        reset_process_info();

        unsigned long powertoys_pid = GetCurrentProcessId();

        std::wstring application_path = resolve_engine_path();
        if (application_path.empty())
        {
            Logger::error(L"PowerToys TextExpander not started: engine path unresolved");
            return LaunchResult::Failed;
        }

        // The engine watches the runner pid and exits with it, so it never outlives the runner
        // while holding a keyboard hook. The path is quoted because it can contain spaces.
        std::wstring full_command_path =
            L"\"" + application_path + L"\" " + std::to_wstring(powertoys_pid) + L" " + ENGINE_ARGS +
            settings_argument();
        Logger::trace(L"PowerToys TextExpander launching: " + full_command_path);

        // A runner that isn't elevated has a token the engine can simply inherit, which also works
        // at sign-in, before Explorer has created the shell window. An elevated runner's token must
        // not be passed on, so the engine is then started from the shell, and not at all without one.
        const bool from_shell = runner_may_be_elevated();
        bool shell_unavailable = false;
        bool created = false;
        if (from_shell)
        {
            created = create_process_from_shell(application_path, full_command_path, &p_info, &shell_unavailable);
        }
        else
        {
            STARTUPINFOW startup_info = { sizeof(startup_info) };
            created = CreateProcessW(
                application_path.c_str(),
                full_command_path.data(),
                nullptr,
                nullptr,
                FALSE,
                CREATE_SUSPENDED,
                nullptr,
                nullptr,
                &startup_info,
                &p_info) != FALSE;
        }

        if (!created)
        {
            DWORD error = GetLastError();
            p_info = {};
            if (shell_unavailable)
            {
                return LaunchResult::ShellUnavailable;
            }

            std::wstring message = from_shell ? L"PowerToys Text Expander failed to start as the desktop user with error: " :
                                                L"PowerToys Text Expander failed to start with error: ";
            message += std::to_wstring(error);
            Logger::error(message);
            return LaunchResult::Failed;
        }

        // Assign the suspended engine to an anonymous Job Object so an unexpected Runner crash
        // or forced kill immediately terminates the medium-IL engine via the kernel.
        HANDLE job = CreateJobObjectW(nullptr, nullptr);
        if (!job)
        {
            Logger::warn(L"PowerToys Text Expander failed to create job object. {}", get_last_error_or_default(GetLastError()));
        }
        else
        {
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION jeli = {};
            jeli.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK;
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &jeli, sizeof(jeli)))
            {
                Logger::warn(L"PowerToys Text Expander failed to configure job object. {}", get_last_error_or_default(GetLastError()));
                CloseHandle(job);
            }
            else if (!AssignProcessToJobObject(job, p_info.hProcess))
            {
                // Ignore gracefully if the process is already in a job disallowing nesting.
                Logger::warn(L"PowerToys Text Expander failed to assign engine to job object. {}", get_last_error_or_default(GetLastError()));
                CloseHandle(job);
            }
            else
            {
                m_job = job;
            }
        }

        // Always resume the suspended primary thread before closing the thread handle.
        if (p_info.hThread)
        {
            if (ResumeThread(p_info.hThread) == static_cast<DWORD>(-1))
            {
                Logger::error(L"PowerToys Text Expander failed to resume engine thread. {}", get_last_error_or_default(GetLastError()));
                TerminateProcess(p_info.hProcess, 1);
                reset_process_info();
                return LaunchResult::Failed;
            }

            CloseHandle(p_info.hThread);
            p_info.hThread = nullptr;
        }

        return LaunchResult::Succeeded;
    }

    bool wait_for_retry_interval() const
    {
        if (m_retry_cancel_event)
        {
            return WaitForSingleObject(m_retry_cancel_event, SHELL_RETRY_INTERVAL_MS) == WAIT_TIMEOUT &&
                   !m_retry_cancelled.load(std::memory_order_acquire);
        }

        constexpr DWORD SLICE_MS = 100;
        for (DWORD elapsed = 0; elapsed < SHELL_RETRY_INTERVAL_MS; elapsed += SLICE_MS)
        {
            if (m_retry_cancelled.load(std::memory_order_acquire))
            {
                return false;
            }
            Sleep(SLICE_MS);
        }

        return !m_retry_cancelled.load(std::memory_order_acquire);
    }

    void retry_shell_launch()
    {
        for (int attempt = 1; attempt <= SHELL_RETRY_MAX_ATTEMPTS; ++attempt)
        {
            if (!wait_for_retry_interval())
            {
                std::scoped_lock lock(m_state_mutex);
                m_retry_pending = false;
                return;
            }

            if (!GetShellWindow())
            {
                Logger::trace(L"PowerToys Text Expander waiting for desktop shell (attempt {}/{})", attempt, SHELL_RETRY_MAX_ATTEMPTS);
                continue;
            }

            stop_other_engines(0);

            bool launched = false;
            {
                std::scoped_lock lock(m_state_mutex);
                if (m_retry_cancelled.load(std::memory_order_acquire) || !m_enabled)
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
                    m_enabled = true;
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
        if (!m_retry_cancelled.load(std::memory_order_acquire) && !is_process_running())
        {
            m_enabled = false;
            Logger::error(L"PowerToys Text Expander could not find the desktop shell after {} attempts; engine not started.", SHELL_RETRY_MAX_ATTEMPTS);
        }
    }

    // Must be called WITHOUT holding m_state_mutex so the retry thread can acquire it and exit.
    void cancel_retry_thread()
    {
        m_retry_cancelled.store(true, std::memory_order_release);
        if (m_retry_cancel_event)
        {
            SetEvent(m_retry_cancel_event);
        }

        if (m_retry_thread.joinable())
        {
            m_retry_thread.join();
        }

        std::scoped_lock lock(m_state_mutex);
        m_retry_pending = false;
    }

public:
    TextExpander()
    {
        app_key = TextExpanderConstants::ModuleKey;
        LoggerHelpers::init_logger(app_key, L"ModuleInterface", "TextExpander");
        Logger::info("TextExpander object is constructing");

        m_retry_cancel_event = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!m_retry_cancel_event)
        {
            Logger::warn(L"PowerToys TextExpander failed to create retry cancel event. {}", get_last_error_or_default(GetLastError()));
        }

        // Fire-and-forget shutdown request to any orphaned engine from an earlier session
        // without blocking Runner's main thread during DLL load.
        request_other_engines_shutdown(0);
    }

    ~TextExpander()
    {
        cancel_retry_thread();
        {
            std::scoped_lock lock(m_state_mutex);
            reset_process_info();
        }

        if (m_retry_cancel_event)
        {
            CloseHandle(m_retry_cancel_event);
            m_retry_cancel_event = nullptr;
        }
    }

    virtual void destroy() override
    {
        {
            std::scoped_lock lifecycle_lock(m_lifecycle_mutex);
            cancel_retry_thread();

            HANDLE process = nullptr;
            DWORD process_id = 0;
            {
                std::scoped_lock lock(m_state_mutex);
                process = p_info.hProcess;
                process_id = p_info.dwProcessId;
            }

            if (process)
            {
                stop_owned_process(process, process_id, DESTROY_EXIT_TIMEOUT_MS, DESTROY_EXIT_TIMEOUT_MS);
            }

            // Close hProcess and m_job only after graceful shutdown wait completes.
            std::scoped_lock lock(m_state_mutex);
            reset_process_info();
            m_enabled = false;
        }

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
        std::scoped_lock lifecycle_lock(m_lifecycle_mutex);

        {
            std::scoped_lock lock(m_state_mutex);
            if (m_enabled && (is_process_running() || m_retry_pending))
            {
                return;
            }

            if (m_enabled && !is_process_running())
            {
                reset_process_info();
                m_enabled = false;
            }
        }

        // Reap any previously finished retry thread before potentially starting a new one.
        if (m_retry_thread.joinable())
        {
            m_retry_thread.join();
        }

        // An engine still running now isn't this runner's, and would keep the one it starts from running.
        stop_other_engines(0);

        bool start_retry = false;
        bool launched = false;
        {
            std::scoped_lock lock(m_state_mutex);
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
                m_retry_cancelled.store(false, std::memory_order_release);
                if (m_retry_cancel_event)
                {
                    ResetEvent(m_retry_cancel_event);
                }
                start_retry = true;
            }
            else
            {
                m_enabled = false;
            }
        }

        if (start_retry)
        {
            Logger::info(L"PowerToys Text Expander desktop shell not ready yet; scheduling bounded retry.");
            try
            {
                m_retry_thread = std::thread(&TextExpander::retry_shell_launch, this);
            }
            catch (const std::system_error& ex)
            {
                Logger::error("PowerToys Text Expander failed to start shell retry thread: {}", ex.what());
                std::scoped_lock lock(m_state_mutex);
                m_retry_pending = false;
                m_enabled = false;
            }
        }
        else if (launched)
        {
            Trace::EnableTextExpander(true);
        }
    }

    virtual void disable() override
    {
        std::scoped_lock lifecycle_lock(m_lifecycle_mutex);
        cancel_retry_thread();

        bool was_enabled = false;
        HANDLE process = nullptr;
        DWORD process_id = 0;
        {
            std::scoped_lock lock(m_state_mutex);
            was_enabled = m_enabled;
            process = p_info.hProcess;
            process_id = p_info.dwProcessId;
        }

        if (was_enabled || process)
        {
            Logger::trace(L"Disabling TextExpander... {}", was_enabled);

            // Any other engine first, so the exit event, which wakes only one, reaches this runner's.
            stop_other_engines(process_id);

            if (process)
            {
                stop_owned_process(process, process_id, DISABLE_EXIT_TIMEOUT_MS, DISABLE_UNSIGNALED_EXIT_TIMEOUT_MS);
            }
        }

        // Close hProcess and m_job only after graceful shutdown wait completes.
        {
            std::scoped_lock lock(m_state_mutex);
            reset_process_info();
            m_enabled = false;
        }

        Trace::EnableTextExpander(false);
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
