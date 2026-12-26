#include "pch.h"
#include <WinSafer.h>
#include <Sddl.h>
#include <sstream>
#include <aclapi.h>
#include <thread>

#include "powertoy_module.h"
#include <common/interop/two_way_pipe_message_ipc.h>
#include <common/interop/shared_constants.h>
#include "tray_icon.h"
#include "general_settings.h"
#include "restart_elevated.h"
#include "UpdateUtils.h"
#include "centralized_kb_hook.h"
#include "Generated files/resource.h"
#include "hotkey_conflict_detector.h"

#include <common/utils/json.h>
#include <common/SettingsAPI/settings_helpers.cpp>
#include <common/version/version.h>
#include <common/version/helper.h>
#include <common/logger/logger.h>
#include <common/utils/resources.h>
#include <common/utils/elevation.h>
#include <common/utils/process_path.h>
#include <common/utils/timeutil.h>
#include <common/utils/winapi_error.h>
#include <common/updating/updateState.h>
#include <common/themes/windows_colors.h>
#include "settings_window.h"
#include "settings_window_startup.h"
#include "settings_cli_request.h"
#include "bug_report.h"
#include "quick_access_host.h"

#define BUFSIZE 1024

TwoWayPipeMessageIPC* current_settings_ipc = NULL;
std::mutex ipc_mutex;
bool g_isLaunchInProgress = false; // Protected by ipc_mutex.
std::atomic_bool isUpdateCheckThreadRunning = false;
std::atomic<DWORD> g_settings_process_id = 0;
HANDLE g_terminateSettingsEvent = CreateEventW(nullptr, false, false, CommonSharedConstants::TERMINATE_SETTINGS_SHARED_EVENT);

namespace
{
    json::JsonObject get_cli_settings_snapshot();
    SettingsWindowStartup settings_window_startup;

    using CliRequest = settings_cli::Request;

    wil::unique_event cli_stop_event;
    wil::unique_hfile cli_pipe;
    std::thread cli_thread;

    void apply_cli_request(PVOID data)
    {
        const std::unique_ptr<std::shared_ptr<CliRequest>> holder{ static_cast<std::shared_ptr<CliRequest>*>(data) };
        const auto& request = *holder;
        if (request->cancelled || GetTickCount64() >= request->deadline)
        {
            return;
        }
        settings_cli::complete_request(*request, [&] {
            const auto config = json::JsonObject::Parse(request->message);
            if (config.Size() != 1 || config.First().Current().Value().ValueType() != json::JsonValueType::Boolean)
            {
                throw std::runtime_error("Expected exactly one module name and a Boolean state.");
            }
            apply_module_status_update(config, true, true);
        }, [] {
            // The Settings UI also watches settings.json. Refresh its runtime snapshot
            // immediately when it already has a connection to the Runner.
            std::unique_lock lock{ ipc_mutex };
            if (current_settings_ipc)
            {
                current_settings_ipc->send(get_cli_settings_snapshot().Stringify().c_str());
            }
        });
    }

    bool wait_cli_io(HANDLE pipe, OVERLAPPED& operation, BOOL immediate, DWORD& transferred, DWORD timeout)
    {
        if (immediate)
        {
            return true;
        }
        if (GetLastError() != ERROR_IO_PENDING)
        {
            return false;
        }
        const HANDLE events[] = { cli_stop_event.get(), operation.hEvent };
        if (WaitForMultipleObjects(ARRAYSIZE(events), events, FALSE, timeout) == WAIT_OBJECT_0 + 1)
        {
            return GetOverlappedResult(pipe, &operation, &transferred, FALSE);
        }
        CancelIoEx(pipe, &operation);
        // The OVERLAPPED and its buffer must outlive cancellation completion.
        GetOverlappedResult(pipe, &operation, &transferred, TRUE);
        return false;
    }

    void serve_cli()
    try
    {
        winrt::init_apartment(winrt::apartment_type::multi_threaded);
        auto uninitialize = wil::scope_exit([] { winrt::uninit_apartment(); });
        interop_auth::CallerPolicy policy;
        policy.enabled = true;
        policy.expectedDirectory = get_module_folderpath() + L"\\WinUI3Apps";
        policy.allowedBasenames = { L"PowerToys.Settings.Cli.exe" };
        policy.expectedVersion = interop_auth::GetOwnModuleVersion();
        interop_auth::VerificationCache cache;
        DWORD own_session = 0;
        THROW_IF_WIN32_BOOL_FALSE(ProcessIdToSessionId(GetCurrentProcessId(), &own_session));

        while (WaitForSingleObject(cli_stop_event.get(), 0) == WAIT_TIMEOUT)
        {
            wil::unique_event io_event{ CreateEventW(nullptr, TRUE, FALSE, nullptr) };
            THROW_LAST_ERROR_IF(!io_event);
            OVERLAPPED operation{};
            operation.hEvent = io_event.get();
            DWORD transferred = 0;
            const BOOL connected = settings_cli::connect_pipe(cli_pipe.get(), operation, cli_stop_event.get());
            if (!connected && GetLastError() != ERROR_PIPE_CONNECTED &&
                !wait_cli_io(cli_pipe.get(), operation, connected, transferred, INFINITE))
            {
                break;
            }

            auto disconnect = wil::scope_exit([] { DisconnectNamedPipe(cli_pipe.get()); });
            const auto identity = interop_auth::AuthenticateClient(cli_pipe.get(), policy, cache);
            DWORD client_session = MAXDWORD;
            if (!identity.accepted || !ProcessIdToSessionId(identity.pid, &client_session) || client_session != own_session)
            {
                continue;
            }

            wchar_t buffer[1024]{};
            ResetEvent(io_event.get());
            operation = {};
            operation.hEvent = io_event.get();
            if (!wait_cli_io(cli_pipe.get(), operation, ReadFile(cli_pipe.get(), buffer, sizeof(buffer), &transferred, &operation), transferred, 10000) ||
                transferred == 0 || transferred % sizeof(wchar_t) != 0)
            {
                continue;
            }

            const auto request = std::make_shared<CliRequest>();
            THROW_LAST_ERROR_IF(!request->completed);
            request->message.assign(buffer, transferred / sizeof(wchar_t));
            auto holder = std::make_unique<std::shared_ptr<CliRequest>>(request);
            if (!dispatch_run_on_main_ui_thread(apply_cli_request, holder.get()))
            {
                continue;
            }
            holder.release();
            const HANDLE events[] = { cli_stop_event.get(), request->completed.get() };
            if (WaitForMultipleObjects(ARRAYSIZE(events), events, FALSE, 10000) != WAIT_OBJECT_0 + 1)
            {
                request->cancelled = true;
                continue;
            }

            ResetEvent(io_event.get());
            operation = {};
            operation.hEvent = io_event.get();
            const auto& response = request->response;
            if (!wait_cli_io(cli_pipe.get(), operation, WriteFile(cli_pipe.get(), response.data(), static_cast<DWORD>(response.size() * sizeof(wchar_t)), &transferred, &operation), transferred, 10000))
            {
                continue;
            }
            // Wait for consumption before disconnecting (without an unbounded FlushFileBuffers).
            ResetEvent(io_event.get());
            operation = {};
            operation.hEvent = io_event.get();
            wait_cli_io(cli_pipe.get(), operation, ReadFile(cli_pipe.get(), buffer, sizeof(wchar_t), &transferred, &operation), transferred, 10000);
        }
    }
    catch (...)
    {
        Logger::error(L"Settings CLI server stopped unexpectedly; restart PowerToys to retry CLI module toggles.");
    }
}

void start_settings_cli_server()
try
{
    wil::unique_handle token;
    THROW_IF_WIN32_BOOL_FALSE(OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, token.put()));
    DWORD size = 0;
    GetTokenInformation(token.get(), TokenGroups, nullptr, 0, &size);
    std::vector<BYTE> groups_buffer(size);
    THROW_IF_WIN32_BOOL_FALSE(GetTokenInformation(token.get(), TokenGroups, groups_buffer.data(), size, &size));
    const auto groups = reinterpret_cast<TOKEN_GROUPS*>(groups_buffer.data());
    std::wstring logon_sid;
    for (DWORD i = 0; i < groups->GroupCount; ++i)
    {
        if ((groups->Groups[i].Attributes & SE_GROUP_LOGON_ID) == SE_GROUP_LOGON_ID)
        {
            wil::unique_hlocal_string sid;
            THROW_IF_WIN32_BOOL_FALSE(ConvertSidToStringSidW(groups->Groups[i].Sid, sid.put()));
            logon_sid = sid.get();
            break;
        }
    }
    THROW_HR_IF(E_ACCESSDENIED, logon_sid.empty());

    // Only this logon session can read/write data; clients cannot create pipe
    // instances or change the ACL. The medium label permits a non-elevated CLI.
    const auto sddl = std::wstring(is_process_elevated() ? L"O:BAG:BA" : L"") +
                      L"D:P(A;;GA;;;BA)(A;;0x12019b;;;" + logon_sid + L")S:(ML;;NW;;;ME)";
    wil::unique_hlocal_security_descriptor descriptor;
    THROW_IF_WIN32_BOOL_FALSE(ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, descriptor.put(), nullptr));
    SECURITY_ATTRIBUTES attributes{ sizeof(attributes), descriptor.get(), FALSE };
    const auto name = L"\\\\.\\pipe\\powertoys_settings_cli_" + std::to_wstring(GetCurrentProcessId());
    cli_stop_event.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    THROW_LAST_ERROR_IF(!cli_stop_event);
    cli_pipe.reset(CreateNamedPipeW(name.c_str(), PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_REJECT_REMOTE_CLIENTS, 1, 4096, 4096, 0, &attributes));
    THROW_LAST_ERROR_IF(!cli_pipe);
    cli_thread = std::thread(serve_cli);
}
catch (...)
{
    stop_settings_cli_server();
    Logger::error(L"Could not start the Settings CLI server; PowerToys will continue without CLI module toggles.");
}

void stop_settings_cli_server()
{
    SetEvent(cli_stop_event.get());
    if (cli_thread.joinable())
    {
        cli_thread.join();
    }
    cli_pipe.reset();
    cli_stop_event.reset();
}

json::JsonObject get_power_toys_settings()
{
    // Only loaded modules are reported. Settings does not read module configs from this response,
    // so loading deferred DLLs here would undo lazy loading for no consumer.
    // Main thread (Settings IPC is dispatched there), so reading modules() needs no lock.
    json::JsonObject result;
    for (const auto& [name, powertoy] : modules())
    {
        try
        {
            if (const auto config = powertoy.json_config())
            {
                result.SetNamedValue(name, *config);
            }
        }
        catch (...)
        {
            Logger::error(L"get_power_toys_settings(): got malformed json for {} module", name);
        }
    }
    return result;
}

json::JsonObject get_all_settings()
{
    json::JsonObject result;

    result.SetNamedValue(L"general", get_general_settings().to_json());
    result.SetNamedValue(L"powertoys", get_power_toys_settings());
    return result;
}

namespace
{
    json::JsonObject get_cli_settings_snapshot()
    {
        json::JsonObject result;
        result.SetNamedValue(L"cli_general", get_general_settings().to_json());
        return result;
    }
}

std::optional<std::wstring> dispatch_json_action_to_module(const json::JsonObject& powertoys_configs)
{
    std::optional<std::wstring> result;
    for (const auto& powertoy_element : powertoys_configs)
    {
        const std::wstring name{ powertoy_element.Key().c_str() };
        // Currently, there is only one custom action in the general settings screen,
        // so it has to be the "restart as (non-)elevated" button.
        if (name == L"general")
        {
            try
            {
                const auto value = powertoy_element.Value().GetObjectW();
                const auto action = value.GetNamedString(L"action_name");
                if (action == L"restart_elevation")
                {
                    if (is_process_elevated())
                    {
                        schedule_restart_as_non_elevated();
                        PostQuitMessage(0);
                    }
                    else
                    {
                        schedule_restart_as_elevated(true);
                        PostQuitMessage(0);
                    }
                }
                else if (action == L"restart_maintain_elevation")
                {
                    // this was added to restart and maintain elevation, which is needed after settings are change from outside the normal process.
                    // since a normal PostQuitMessage(0) would usually cause this process to save its in memory settings to disk, we need to
                    // send a PostQuitMessage(1) and check for that on exit, and skip the settings-flush.
                    auto loaded = PTSettingsHelper::load_general_settings();

                    if (is_process_elevated())
                    {
                        schedule_restart_as_elevated(true);
                        PostQuitMessage(1);
                    }
                    else
                    {
                        schedule_restart_as_non_elevated(true);
                        PostQuitMessage(1);
                    }
                }
                else if (action == L"check_for_updates")
                {
                    bool expected_isUpdateCheckThreadRunning = false;
                    if (isUpdateCheckThreadRunning.compare_exchange_strong(expected_isUpdateCheckThreadRunning, true))
                    {
                        std::thread([]() {
                            CheckForUpdatesCallback();
                            isUpdateCheckThreadRunning.store(false);
                        }).detach();
                    }
                }
                else if (action == L"request_update_state_date")
                {
                    json::JsonObject json;

                    auto update_state = UpdateState::read();
                    if (update_state.githubUpdateLastCheckedDate)
                    {
                        const time_t date = *update_state.githubUpdateLastCheckedDate;
                        json.SetNamedValue(L"updateStateDate", json::value(std::to_wstring(date)));
                    }

                    result.emplace(json.Stringify());
                }
            }
            catch (...)
            {
            }
        }
        else if (auto* powertoy = load_known_module(name))
        {
            const auto element = powertoy_element.Value().Stringify();
            (*powertoy)->call_custom_action(element.c_str());
        }
    }

    return result;
}

void send_json_config_to_module(const std::wstring& module_key, const std::wstring& settings, bool hotkeyUpdated)
{
    if (auto* powertoy = load_known_module(module_key))
    {
        (*powertoy)->set_config(settings.c_str());

        if (hotkeyUpdated)
        {
            powertoy->remove_hotkey_records();
            powertoy->update_hotkeys();
            powertoy->UpdateHotkeyEx();
        }
    }
}

void dispatch_json_config_to_modules(const json::JsonObject& powertoys_configs)
{
    for (const auto& powertoy_element : powertoys_configs)
    {
        const auto element = powertoy_element.Value().Stringify();

        /* As PowerToys Run hotkeys are not registered by the runner, hotkey updates are
         * triggered only when hotkey properties change to avoid incorrect conflict detection; 
         * otherwise, the existing logic remains.
         */
        auto settings = powertoy_element.Value().GetObjectW();
        bool hotkeyUpdated = true;
        if (settings.HasKey(L"properties"))
        {
            const auto properties = settings.GetNamedObject(L"properties");

            // Currently, only PowerToys Run settings use the 'hotkey_changed' property.
            if (properties.HasKey(L"hotkey_changed"))
            {
                json::get(properties, L"hotkey_changed", hotkeyUpdated, true);
            }
        }
        
        send_json_config_to_module(powertoy_element.Key().c_str(), element.c_str(), hotkeyUpdated);
    }
};

void dispatch_received_json(const std::wstring& json_to_parse)
{
    json::JsonObject j;
    const bool ok = json::JsonObject::TryParse(json_to_parse, j);
    if (!ok)
    {
        Logger::error(L"dispatch_received_json: got malformed json");
        return;
    }

    Logger::info(L"dispatch_received_json: received message");

    const auto acknowledge_settings = [&] {
        if (!json::has(j, L"settings_request_id", json::JsonValueType::String))
        {
            return;
        }
        json::JsonObject response;
        response.SetNamedValue(L"settings_applied", j.GetNamedValue(L"settings_request_id"));
        const std::wstring message{ response.Stringify() };
        // Each UI accepts only its own outstanding request IDs.
        {
            std::unique_lock lock{ ipc_mutex };
            if (current_settings_ipc)
                current_settings_ipc->send(message);
        }
        QuickAccessHost::send(message);
    };

    for (const auto& base_element : j)
    {
        const auto name = base_element.Key();
        const auto value = base_element.Value();

        if (name == L"general")
        {
            apply_general_settings(value.GetObjectW());
            acknowledge_settings();
        }
        else if (name == L"module_status")
        {
            // Handle single module enable/disable update
            // Expected format: {"module_status": {"ModuleName": true/false}}
            apply_module_status_update(value.GetObjectW());
            acknowledge_settings();
        }
        else if (name == L"quick_access_sort_order")
        {
            auto general = get_general_settings().to_json();
            general.SetNamedValue(L"dashboard_sort_order", value);
            apply_general_settings(general);
            acknowledge_settings();
        }
        else if (name == L"powertoys")
        {
            dispatch_json_config_to_modules(value.GetObjectW());
            const std::wstring settings_string{ get_all_settings().Stringify().c_str() };
            {
                std::unique_lock lock{ ipc_mutex };
                if (current_settings_ipc)
                    current_settings_ipc->send(settings_string);
            }
        }
        else if (name == L"refresh")
        {
            const std::wstring settings_string{ get_all_settings().Stringify().c_str() };
            {
                std::unique_lock lock{ ipc_mutex };
                if (current_settings_ipc)
                    current_settings_ipc->send(settings_string);
            }
        }
        else if (name == L"action")
        {
            auto result = dispatch_json_action_to_module(value.GetObjectW());
            if (result.has_value())
            {
                {
                    std::unique_lock lock{ ipc_mutex };
                    if (current_settings_ipc)
                        current_settings_ipc->send(result.value());
                }
            }
        }
        else if (name == L"bugreport")
        {
            launch_bug_report();
        }
        else if (name == L"bug_report_status")
        {
            json::JsonObject result;
            result.SetNamedValue(L"bug_report_running", winrt::Windows::Data::Json::JsonValue::CreateBooleanValue(is_bug_report_running()));
            std::unique_lock lock{ ipc_mutex };
            if (current_settings_ipc)
                current_settings_ipc->send(result.Stringify().c_str());
        }
        else if (name == L"killrunner")
        {
            const auto pt_main_window = FindWindowW(pt_tray_icon_window_class, nullptr);
            if (pt_main_window != nullptr)
            {
                SendMessageW(pt_main_window, WM_CLOSE, 0, 0);
            }
        }
        else if (name == L"language")
        {
            constexpr const wchar_t* language_filename = L"\\language.json";
            const std::wstring save_file_location = PTSettingsHelper::get_root_save_folder_location() + language_filename;
            json::to_file(save_file_location, j);
        }
        else if (name == L"check_hotkey_conflict")
        {
            try
            {
                PowertoyModuleIface::Hotkey hotkey;
                hotkey.win = value.GetObjectW().GetNamedBoolean(L"win", false);
                hotkey.ctrl = value.GetObjectW().GetNamedBoolean(L"ctrl", false);
                hotkey.shift = value.GetObjectW().GetNamedBoolean(L"shift", false);
                hotkey.alt = value.GetObjectW().GetNamedBoolean(L"alt", false);
                hotkey.key = static_cast<unsigned char>(value.GetObjectW().GetNamedNumber(L"key", 0));

                std::wstring requestId = value.GetObjectW().GetNamedString(L"request_id", L"").c_str();

                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                bool hasConflict = hkmng.HasConflict(hotkey);

                json::JsonObject response;
                response.SetNamedValue(L"response_type", json::JsonValue::CreateStringValue(L"hotkey_conflict_result"));
                response.SetNamedValue(L"request_id", json::JsonValue::CreateStringValue(requestId));
                response.SetNamedValue(L"has_conflict", json::JsonValue::CreateBooleanValue(hasConflict));

                if (hasConflict)
                {
                    auto conflicts = hkmng.GetAllConflicts(hotkey);
                    if (!conflicts.empty())
                    {
                        // Include all conflicts in the response
                        json::JsonArray allConflicts;
                        for (const auto& conflict : conflicts)
                        {
                            json::JsonObject conflictObj;
                            conflictObj.SetNamedValue(L"module", json::JsonValue::CreateStringValue(conflict.moduleName));
                            conflictObj.SetNamedValue(L"hotkeyID", json::JsonValue::CreateNumberValue(conflict.hotkeyID));
                            allConflicts.Append(conflictObj);
                        }
                        response.SetNamedValue(L"all_conflicts", allConflicts);
                    }
                }

                std::unique_lock lock{ ipc_mutex };
                if (current_settings_ipc)
                {
                    current_settings_ipc->send(response.Stringify().c_str());
                }
            }
            catch (...)
            {
                Logger::error(L"Failed to process hotkey conflict check request");
            }
        }
        else if (name == L"get_all_hotkey_conflicts")
        {
            try
            {
                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                auto conflictsJson = hkmng.GetHotkeyConflictsAsJson();

                // Add response type identifier
                conflictsJson.SetNamedValue(L"response_type", json::JsonValue::CreateStringValue(L"all_hotkey_conflicts"));

                std::unique_lock lock{ ipc_mutex };
                if (current_settings_ipc)
                {
                    current_settings_ipc->send(conflictsJson.Stringify().c_str());
                }
            }
            catch (...)
            {
                Logger::error(L"Failed to process get all hotkey conflicts request");
            }
        }
    }
    return;
}

void dispatch_received_json_callback(PVOID data)
{
    const std::unique_ptr<std::wstring> msg{ static_cast<std::wstring*>(data) };
    dispatch_received_json(*msg);
}

void receive_json_send_to_main_thread(const std::wstring& msg)
{
    auto copy = std::make_unique<std::wstring>(msg);
    if (dispatch_run_on_main_ui_thread(dispatch_received_json_callback, copy.get()))
    {
        copy.release();
    }
}

// Try to run the Settings process with non-elevated privileges.
BOOL run_settings_non_elevated(LPCWSTR executable_path, LPWSTR executable_args, PROCESS_INFORMATION* process_info)
{
    HWND hwnd = GetShellWindow();
    if (!hwnd)
    {
        return false;
    }

    DWORD pid;
    GetWindowThreadProcessId(hwnd, &pid);

    winrt::handle process{ OpenProcess(PROCESS_CREATE_PROCESS, FALSE, pid) };
    if (!process)
    {
        return false;
    }

    SIZE_T size = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &size);
    auto pproc_buffer = std::unique_ptr<char[]>{ new (std::nothrow) char[size] };
    auto pptal = reinterpret_cast<PPROC_THREAD_ATTRIBUTE_LIST>(pproc_buffer.get());
    if (!pptal)
    {
        return false;
    }

    if (!InitializeProcThreadAttributeList(pptal, 1, 0, &size))
    {
        return false;
    }

    if (!UpdateProcThreadAttribute(pptal,
                                   0,
                                   PROC_THREAD_ATTRIBUTE_PARENT_PROCESS,
                                   &process,
                                   sizeof(process),
                                   nullptr,
                                   nullptr))
    {
        return false;
    }

    STARTUPINFOEX siex = { 0 };
    siex.lpAttributeList = pptal;
    siex.StartupInfo.cb = sizeof(siex);

    BOOL process_created = CreateProcessW(executable_path,
                                          executable_args,
                                          nullptr,
                                          nullptr,
                                          FALSE,
                                          EXTENDED_STARTUPINFO_PRESENT,
                                          nullptr,
                                          nullptr,
                                          &siex.StartupInfo,
                                          process_info);
    return process_created;
}

void run_settings_window(bool show_oobe_window, bool show_scoobe_window, std::optional<std::wstring> settings_window, const std::wstring& settings_theme, bool isElevated, bool isAdmin)
{
    wil::unique_process_information process_info;
    wil::unique_handle hToken;

    // Arguments for calling the settings executable:
    // "C:\powertoys_path\PowerToysSettings.exe" powertoys_pipe settings_pipe powertoys_pid settings_theme
    // powertoys_pipe: PowerToys pipe server.
    // settings_pipe : Settings pipe server.
    // powertoys_pid : PowerToys process pid.
    // settings_theme: pass "dark" to start the settings window in dark mode

    // Arg 1: executable path.
    std::wstring executable_path = get_module_folderpath();

    executable_path.append(L"\\WinUI3Apps\\PowerToys.Settings.exe");

    // Args 2,3: pipe server. Generate unique names for the pipes, if getting a UUID is possible.
    std::wstring powertoys_pipe_name(L"\\\\.\\pipe\\powertoys_runner_");
    std::wstring settings_pipe_name(L"\\\\.\\pipe\\powertoys_settings_");
    UUID temp_uuid;
    wchar_t* uuid_chars = nullptr;
    if (UuidCreate(&temp_uuid) == RPC_S_UUID_NO_ADDRESS)
    {
        auto val = get_last_error_message(GetLastError());
        Logger::warn(L"UuidCreate cannot create guid. {}", val.has_value() ? val.value() : L"");
    }
    else if (UuidToString(&temp_uuid, reinterpret_cast<RPC_WSTR*>(&uuid_chars)) != RPC_S_OK)
    {
        auto val = get_last_error_message(GetLastError());
        Logger::warn(L"UuidToString cannot convert to string. {}", val.has_value() ? val.value() : L"");
    }

    if (uuid_chars != nullptr)
    {
        powertoys_pipe_name += std::wstring(uuid_chars);
        settings_pipe_name += std::wstring(uuid_chars);
        RpcStringFree(reinterpret_cast<RPC_WSTR*>(&uuid_chars));
        uuid_chars = nullptr;
    }

    // Arg 4: process pid.
    DWORD powertoys_pid = GetCurrentProcessId();

    // Arg 6: elevated status
    std::wstring settings_elevatedStatus = isElevated ? L"true" : L"false";

    // Arg 7: is user an admin
    std::wstring settings_isUserAnAdmin = isAdmin ? L"true" : L"false";

    // Arg 8: should oobe window be shown
    std::wstring settings_showOobe = show_oobe_window ? L"true" : L"false";

    // Arg 9: should scoobe window be shown
    std::wstring settings_showScoobe = show_scoobe_window ? L"true" : L"false";

    // Arg 10: contains if there's a settings window argument. If true, will add one extra argument with the value to the call.
    std::wstring settings_containsSettingsWindow = settings_window.has_value() ? L"true" : L"false";

    // Args 11, .... : Optional arguments depending on the options presented before. All by the same value.

    std::wstring executable_args = fmt::format(L"\"{}\" {} {} {} {} {} {} {} {} {}",
                                               executable_path,
                                               powertoys_pipe_name,
                                               settings_pipe_name,
                                               std::to_wstring(powertoys_pid),
                                               settings_theme,
                                               settings_elevatedStatus,
                                               settings_isUserAnAdmin,
                                               settings_showOobe,
                                               settings_showScoobe,
                                               settings_containsSettingsWindow);

    if (settings_window.has_value())
    {
        executable_args.append(L" ");
        executable_args.append(settings_window.value());
    }

    BOOL process_created = false;

    // Commented out to fix #22659
    // Running settings non-elevated and modules elevated when PowerToys is running elevated results
    // in settings making changes in one file (non-elevated user dir) and modules are reading settings
    // from different (elevated user) dir
    //if (is_process_elevated())
    //{

    //    auto res = RunNonElevatedFailsafe(executable_path, executable_args, get_module_folderpath());
    //    process_created = res.has_value();
    //    if (process_created)
    //    {
    //        process_info.dwProcessId = res->processID;
    //        process_info.hProcess = res->processHandle.release();
    //    }
    //}

    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, hToken.put()))
    {
        Logger::error(L"Failed to open Runner token before launching Settings: {}", GetLastError());
        goto LExit;
    }

    if (FALSE == process_created)
    {
        // The runner is not elevated or we failed to create the process using the
        // attribute list from Windows Explorer (this happens when PowerToys is executed
        // as Administrator from a non-Administrator user or an error occur trying).
        // In the second case the Settings process will run elevated.
        if (!settings_window_startup.TryLaunch([&]() {
                STARTUPINFO startup_info = { sizeof(startup_info) };
                if (!CreateProcessW(executable_path.c_str(),
                                    executable_args.data(),
                                    nullptr,
                                    nullptr,
                                    FALSE,
                                    0,
                                    nullptr,
                                    nullptr,
                                    &startup_info,
                                    &process_info))
                {
                    Logger::error(L"Failed to launch Settings: {}", GetLastError());
                    return false;
                }

                g_settings_process_id = process_info.dwProcessId;
                return true;
            }))
        {
            goto LExit;
        }
    }

    {
        std::unique_lock lock{ ipc_mutex };
        current_settings_ipc = new TwoWayPipeMessageIPC(powertoys_pipe_name, settings_pipe_name, receive_json_send_to_main_thread);

        // Authenticate the connecting client (Settings) before dispatching any privileged command.
        // The expected image directory is derived from the Runner's own module folder so it adapts to
        // both installed and dev-build layouts; only Microsoft-signed PowerToys.Settings.exe at the
        // Runner's own version is accepted (signature check is compiled out in Debug).
        interop_auth::CallerPolicy settings_caller_policy;
        settings_caller_policy.enabled = true;
        settings_caller_policy.expectedDirectory = get_module_folderpath() + L"\\WinUI3Apps";
        settings_caller_policy.allowedBasenames = { L"PowerToys.Settings.exe" };
        settings_caller_policy.expectedVersion = interop_auth::GetOwnModuleVersion();
        settings_caller_policy.requireMicrosoftSignature = true;
        settings_caller_policy.logReject = [](const interop_auth::AuthResult& r) {
            Logger::warn(L"Rejected unauthenticated Settings pipe client: pid={} image='{}' reason={}",
                         r.pid,
                         r.imagePath,
                         r.reasonCode);
        };
        current_settings_ipc->start(hToken.get(), settings_caller_policy);

        // Register callback for bug report status changes
        BugReportManager::instance().register_callback([](bool isRunning) {
            json::JsonObject result;
            result.SetNamedValue(L"bug_report_running", winrt::Windows::Data::Json::JsonValue::CreateBooleanValue(isRunning));

            std::unique_lock lock{ ipc_mutex };
            if (current_settings_ipc)
                current_settings_ipc->send(result.Stringify().c_str());
        });

        g_isLaunchInProgress = false;
    }

    if (process_info.hProcess)
    {
        WaitForSingleObject(process_info.hProcess, INFINITE);
        if (WaitForSingleObject(process_info.hProcess, INFINITE) != WAIT_OBJECT_0)
        {
            show_last_error_message(L"Couldn't wait on the Settings Window to close.", GetLastError(), L"PowerToys - runner");
        }
    }
    else
    {
        auto val = get_last_error_message(GetLastError());
        Logger::error(L"Process handle is empty. {}", val.has_value() ? val.value() : L"");
    }

LExit:

    process_info.reset();
    {
        std::unique_lock lock{ ipc_mutex };
        if (current_settings_ipc)
        {
            current_settings_ipc->end();
            delete current_settings_ipc;
            current_settings_ipc = nullptr;
        }
        g_settings_process_id = 0;
        g_isLaunchInProgress = false;
    }
}

#define MAX_TITLE_LENGTH 100
void bring_settings_to_front()
{
    auto callback = [](HWND hwnd, LPARAM /*data*/) -> BOOL {
        DWORD processId;
        if (GetWindowThreadProcessId(hwnd, &processId) && processId == g_settings_process_id)
        {
            std::wstring windowTitle = L"PowerToys Settings";

            WCHAR title[MAX_TITLE_LENGTH];
            int len = GetWindowTextW(hwnd, title, MAX_TITLE_LENGTH);
            if (len <= 0)
            {
                return TRUE;
            }
            if (wcsncmp(title, windowTitle.c_str(), len) == 0)
            {
                auto lStyles = GetWindowLong(hwnd, GWL_STYLE);

                if (lStyles & WS_MAXIMIZE)
                {
                    ShowWindow(hwnd, SW_MAXIMIZE);
                }
                else
                {
                    ShowWindow(hwnd, SW_RESTORE);
                }

                SetForegroundWindow(hwnd);
                return FALSE;
            }
        }

        return TRUE;
    };

    EnumWindows(callback, 0);
}

namespace
{
    bool launch_settings_window(bool show_oobe_window, bool show_scoobe_window, std::optional<std::wstring> page)
    {
        {
            std::unique_lock lock{ ipc_mutex };
            if (g_settings_process_id != 0 || g_isLaunchInProgress)
            {
                return false;
            }
            g_isLaunchInProgress = true;
        }

        // Claim the launch before creating the worker so concurrent requests cannot
        // create multiple Settings processes. Process creation/waiting stays off-thread.
        try
        {
            // Snapshot and initialize on the Runner thread, serialized with CLI/UI
            // updates. The worker must not write an older snapshot after a toggle.
            auto settings = get_general_settings();
            if (settings.isDataLoadedSuccessfully)
            {
                PTSettingsHelper::save_general_settings(settings.to_json());
            }
            else
            {
                Logger::warn(L"launch_settings_window: Skipping save due to transient read error on settings.json.");
            }
            std::wstring settings_theme = L"system";
            if (settings.theme == L"dark" || (settings.theme == L"system" && WindowsColors::is_dark_mode()))
            {
                settings_theme = L"dark";
            }

            std::thread([show_oobe_window, show_scoobe_window, page = std::move(page), settings_theme = std::move(settings_theme), isElevated = settings.isElevated, isAdmin = settings.isAdmin]() {
                run_settings_window(show_oobe_window, show_scoobe_window, page, settings_theme, isElevated, isAdmin);
            }).detach();
            return true;
        }
        catch (...)
        {
            std::unique_lock lock{ ipc_mutex };
            g_isLaunchInProgress = false;
            throw;
        }
    }
}

void open_settings_window(std::optional<std::wstring> settings_window)
{
    if (settings_window_startup.DeferOrCancel(settings_window))
    {
        return;
    }

    {
        std::unique_lock lock{ ipc_mutex };
        if (g_settings_process_id != 0)
        {
            if (current_settings_ipc)
            {
                std::wstring msg = L"{\"ShowYourself\":\"" + settings_window.value_or(L"Dashboard") + L"\"}";
                current_settings_ipc->send(msg);
            }
            return;
        }
    }
    launch_settings_window(false, false, std::move(settings_window));
}

SettingsWindowStartup::Completion complete_settings_window_startup(bool openSettings, std::optional<std::wstring> settings_window)
{
    return settings_window_startup.CompleteStartup(openSettings, std::move(settings_window));
}

void cancel_settings_window_startup()
{
    settings_window_startup.Stop();
}

void close_settings_window()
{
    if (g_settings_process_id != 0)
    {
        SetEvent(g_terminateSettingsEvent);
        wil::unique_handle proc{ OpenProcess(PROCESS_ALL_ACCESS, false, g_settings_process_id) };
        if (proc)
        {
            WaitForSingleObject(proc.get(), 1500);
            TerminateProcess(proc.get(), 0);
        }
    }
}

bool open_oobe_window()
{
    return launch_settings_window(true, false, std::nullopt);
}

void open_scoobe_window()
{
    launch_settings_window(false, true, std::nullopt);
}

std::string ESettingsWindowNames_to_string(ESettingsWindowNames value)
{
    switch (value)
    {
    case ESettingsWindowNames::Dashboard:
        return "Dashboard";
    case ESettingsWindowNames::Overview:
        return "Overview";
    case ESettingsWindowNames::AlwaysOnTop:
        return "AlwaysOnTop";
    case ESettingsWindowNames::Awake:
        return "Awake";
    case ESettingsWindowNames::ColorPicker:
        return "ColorPicker";
    case ESettingsWindowNames::CmdNotFound:
        return "CmdNotFound";
    case ESettingsWindowNames::LightSwitch:
        return "LightSwitch";
    case ESettingsWindowNames::FancyZones:
        return "FancyZones";
    case ESettingsWindowNames::FileLocksmith:
        return "FileLocksmith";
    case ESettingsWindowNames::Run:
        return "Run";
    case ESettingsWindowNames::ImageResizer:
        return "ImageResizer";
    case ESettingsWindowNames::KBM:
        return "KBM";
    case ESettingsWindowNames::MouseUtils:
        return "MouseUtils";
    case ESettingsWindowNames::MouseWithoutBorders:
        return "MouseWithoutBorders";
    case ESettingsWindowNames::Peek:
        return "Peek";
    case ESettingsWindowNames::PowerAccent:
        return "PowerAccent";
    case ESettingsWindowNames::PowerLauncher:
        return "PowerLauncher";
    case ESettingsWindowNames::PowerPreview:
        return "PowerPreview";
    case ESettingsWindowNames::PowerRename:
        return "PowerRename";
    case ESettingsWindowNames::FileExplorer:
        return "FileExplorer";
    case ESettingsWindowNames::ShortcutGuide:
        return "ShortcutGuide";
    case ESettingsWindowNames::Hosts:
        return "Hosts";
    case ESettingsWindowNames::MeasureTool:
        return "MeasureTool";
    case ESettingsWindowNames::PowerOCR:
        return "PowerOcr";
    case ESettingsWindowNames::Workspaces:
        return "Workspaces";
    case ESettingsWindowNames::RegistryPreview:
        return "RegistryPreview";
    case ESettingsWindowNames::CropAndLock:
        return "CropAndLock";
    case ESettingsWindowNames::EnvironmentVariables:
        return "EnvironmentVariables";
    case ESettingsWindowNames::AdvancedPaste:
        return "AdvancedPaste";
    case ESettingsWindowNames::NewPlus:
        return "NewPlus";
    case ESettingsWindowNames::CmdPal:
        return "CmdPal";
    case ESettingsWindowNames::ZoomIt:
        return "ZoomIt";
    case ESettingsWindowNames::PowerDisplay:
        return "PowerDisplay";
    case ESettingsWindowNames::GrabAndMove:
        return "GrabAndMove";
    case ESettingsWindowNames::ScrollAcceleration:
        return "ScrollAcceleration";
    default:
    {
        Logger::error(L"Can't convert ESettingsWindowNames value={} to string", static_cast<int>(value));
        assert(false);
    }
    }
    return "";
}

ESettingsWindowNames ESettingsWindowNames_from_string(std::string value)
{
    if (value == "Dashboard")
    {
        return ESettingsWindowNames::Dashboard;
    }
    else if (value == "Overview")
    {
        return ESettingsWindowNames::Overview;
    }
    else if (value == "AlwaysOnTop")
    {
        return ESettingsWindowNames::AlwaysOnTop;
    }
    else if (value == "Awake")
    {
        return ESettingsWindowNames::Awake;
    }
    else if (value == "ColorPicker")
    {
        return ESettingsWindowNames::ColorPicker;
    }
    else if (value == "CmdNotFound")
    {
        return ESettingsWindowNames::CmdNotFound;
    }
    else if (value == "LightSwitch")
    {
        return ESettingsWindowNames::LightSwitch;
    }
    else if (value == "FancyZones")
    {
        return ESettingsWindowNames::FancyZones;
    }
    else if (value == "FileLocksmith")
    {
        return ESettingsWindowNames::FileLocksmith;
    }
    else if (value == "Run")
    {
        return ESettingsWindowNames::Run;
    }
    else if (value == "ImageResizer")
    {
        return ESettingsWindowNames::ImageResizer;
    }
    else if (value == "KBM")
    {
        return ESettingsWindowNames::KBM;
    }
    else if (value == "MouseUtils")
    {
        return ESettingsWindowNames::MouseUtils;
    }
    else if (value == "MouseWithoutBorders")
    {
        return ESettingsWindowNames::MouseWithoutBorders;
    }
    else if (value == "Peek")
    {
        return ESettingsWindowNames::Peek;
    }
    else if (value == "PowerAccent")
    {
        return ESettingsWindowNames::PowerAccent;
    }
    else if (value == "PowerLauncher")
    {
        return ESettingsWindowNames::PowerLauncher;
    }
    else if (value == "PowerPreview")
    {
        return ESettingsWindowNames::PowerPreview;
    }
    else if (value == "PowerRename")
    {
        return ESettingsWindowNames::PowerRename;
    }
    else if (value == "FileExplorer")
    {
        return ESettingsWindowNames::FileExplorer;
    }
    else if (value == "ShortcutGuide")
    {
        return ESettingsWindowNames::ShortcutGuide;
    }
    else if (value == "Hosts")
    {
        return ESettingsWindowNames::Hosts;
    }
    else if (value == "MeasureTool")
    {
        return ESettingsWindowNames::MeasureTool;
    }
    else if (value == "PowerOcr")
    {
        return ESettingsWindowNames::PowerOCR;
    }
    else if (value == "Workspaces")
    {
        return ESettingsWindowNames::Workspaces;
    }
    else if (value == "RegistryPreview")
    {
        return ESettingsWindowNames::RegistryPreview;
    }
    else if (value == "CropAndLock")
    {
        return ESettingsWindowNames::CropAndLock;
    }
    else if (value == "EnvironmentVariables")
    {
        return ESettingsWindowNames::EnvironmentVariables;
    }
    else if (value == "AdvancedPaste")
    {
        return ESettingsWindowNames::AdvancedPaste;
    }
    else if (value == "NewPlus")
    {
        return ESettingsWindowNames::NewPlus;
    }
    else if (value == "CmdPal")
    {
        return ESettingsWindowNames::CmdPal;
    }
    else if (value == "ZoomIt")
    {
        return ESettingsWindowNames::ZoomIt;
    }
    else if (value == "PowerDisplay")
    {
        return ESettingsWindowNames::PowerDisplay;
    }
    else if (value == "GrabAndMove")
    {
        return ESettingsWindowNames::GrabAndMove;
    }
    else if (value == "ScrollAcceleration")
    {
        return ESettingsWindowNames::ScrollAcceleration;
    }
    else
    {
        Logger::error(L"Can't convert string value={} to ESettingsWindowNames", winrt::to_hstring(value));
        assert(false);
    }

    return ESettingsWindowNames::Dashboard;
}
