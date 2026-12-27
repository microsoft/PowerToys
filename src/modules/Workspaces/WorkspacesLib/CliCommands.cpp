// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
#include "pch.h"
#include "CliCommands.h"
#include "WorkspaceStore.h"

#include <algorithm>
#include <cmath>
#include <cwctype>
#include <set>
#include <shlobj.h>
#include <wil/resource.h>
#include <common/utils/gpo.h>

namespace WorkspacesCli
{
    void ValidateLaunch(const WorkspacesData::WorkspacesProject& project, bool allowMissingIds)
    {
        if (project.apps.empty())
            throw Error(8, L"invalidData", "Workspace has no applications.");
        std::set<std::wstring> appIds;
        std::set<unsigned int> monitors;
        for (const auto& monitor : project.monitors)
        {
            if (!monitor.dpi || !monitors.insert(monitor.number).second)
                throw Error(8, L"invalidData", "Workspace has invalid monitors.");
        }
        for (const auto& app : project.apps)
        {
            const bool requiresCustomPosition = !app.isMinimized && !app.isMaximized;
            if (!monitors.contains(app.monitor) || (requiresCustomPosition && (app.position.width <= 0 || app.position.height <= 0)))
                throw Error(8, L"invalidData", "Workspace has invalid application placement.");
            if (allowMissingIds && app.id.empty())
                continue;
            std::wstring id;
            try
            {
                id = NormalizeId(app.id);
            }
            catch (const Error&)
            {
                throw Error(8, L"invalidData", "Workspace has an invalid application ID.");
            }
            if (!appIds.insert(id).second)
                throw Error(8, L"invalidData", "Workspace has duplicate application IDs.");
        }
    }

    void EnsureApplicationIds(const std::filesystem::path& fileName, WorkspacesData::WorkspacesProject& project)
    {
        WorkspacesSession::InitializeApplicationIds(fileName, project);
    }

    std::wstring NormalizeId(const std::wstring& id)
    {
        std::wstring value = id;
        if (value.size() == 38 && value.front() == L'{' && value.back() == L'}')
        {
            value = value.substr(1, 36);
        }
        if (value.size() != 36)
        {
            throw Error(2, L"invalidArguments", "Expected a workspace GUID.");
        }
        for (size_t i = 0; i < value.size(); ++i)
        {
            if (i == 8 || i == 13 || i == 18 || i == 23)
            {
                if (value[i] != L'-')
                    throw Error(2, L"invalidArguments", "Invalid GUID separator.");
            }
            else if (!((value[i] >= L'0' && value[i] <= L'9') ||
                       (value[i] >= L'a' && value[i] <= L'f') ||
                       (value[i] >= L'A' && value[i] <= L'F')))
            {
                throw Error(2, L"invalidArguments", "Invalid GUID digit.");
            }
        }
        std::transform(value.begin(), value.end(), value.begin(), [](wchar_t c) { return static_cast<wchar_t>(std::towlower(c)); });
        return value;
    }

    const wchar_t* TelemetryCommandName(const std::vector<std::wstring>& arguments) noexcept
    {
        if (arguments.empty())
            return L"none";
        const auto& command = arguments.front();
        if (command == L"--help" ||
            (arguments.size() == 2 && (command == L"list" || command == L"launch") && arguments[1] == L"--help"))
            return L"help";
        if (command == L"--version")
            return L"version";
        if (command == L"list")
            return L"list";
        if (command == L"launch")
            return L"launch";
        return L"unknown";
    }

    bool WantsJson(const std::vector<std::wstring>& arguments)
    {
        for (size_t i = 1; i < arguments.size(); ++i)
        {
            if (arguments[i] == L"--json")
                return true;
            if (arguments[i] == L"--id" || arguments[i] == L"--name" || arguments[i] == L"--timeout")
                ++i;
        }
        return false;
    }

    Options Parse(const std::vector<std::wstring>& arguments)
    {
        Options result;
        if (arguments.empty())
            throw Error(2, L"invalidArguments", "Expected list or launch. Use --help.");
        result.command = arguments.front();
        if (arguments.size() == 2 && (result.command == L"list" || result.command == L"launch") && arguments[1] == L"--help")
        {
            result.command = L"--help";
            return result;
        }
        if (result.command != L"list" && result.command != L"launch" &&
            result.command != L"--help" && result.command != L"--version")
            throw Error(2, L"invalidArguments", "Unknown command.");

        std::set<std::wstring> seen;
        for (size_t i = 1; i < arguments.size(); ++i)
        {
            const auto& option = arguments[i];
            if (!seen.insert(option).second)
                throw Error(2, L"invalidArguments", "Duplicate option.");
            if (option == L"--json")
                result.json = true;
            else if (option == L"--details")
                result.details = true;
            else if (option == L"--id" || option == L"--name" || option == L"--timeout")
            {
                if (++i == arguments.size() || arguments[i].empty())
                    throw Error(2, L"invalidArguments", "Missing option value.");
                if (option == L"--id")
                {
                    NormalizeId(arguments[i]);
                    result.id = arguments[i];
                }
                else if (option == L"--name")
                {
                    if (std::all_of(arguments[i].begin(), arguments[i].end(), [](wchar_t c) { return std::iswspace(c) != 0; }))
                        throw Error(2, L"invalidArguments", "Workspace name must not be blank.");
                    result.name = arguments[i];
                }
                else
                {
                    const auto& value = arguments[i];
                    if (value.size() > 3 || !std::all_of(value.begin(), value.end(), [](wchar_t c) { return c >= L'0' && c <= L'9'; }))
                        throw Error(2, L"invalidArguments", "Timeout must be an integer from 1 to 600 seconds.");
                    result.timeoutSeconds = static_cast<DWORD>(std::stoul(value));
                    if (!result.timeoutSeconds || result.timeoutSeconds > 600)
                        throw Error(2, L"invalidArguments", "Timeout must be from 1 to 600 seconds.");
                }
            }
            else
                throw Error(2, L"invalidArguments", "Unknown option.");
        }
        const bool selected = !result.id.empty() || !result.name.empty();
        if ((!result.id.empty() && !result.name.empty()) ||
            (result.command == L"launch" && (!selected || result.details)) ||
            (result.command == L"list" && (seen.contains(L"--timeout") || (result.details && !selected))) ||
            (result.command.starts_with(L"--") && arguments.size() != 1))
            throw Error(2, L"invalidArguments", "Invalid combination of command options.");
        return result;
    }

    std::filesystem::path SettingsRoot()
    {
        wil::unique_cotaskmem_string local;
        winrt::check_hresult(SHGetKnownFolderPath(FOLDERID_LocalAppData, KF_FLAG_DONT_VERIFY, nullptr, &local));
        return std::filesystem::path(local.get()) / L"Microsoft" / L"PowerToys";
    }

    std::optional<json::JsonObject> ReadJson(const std::filesystem::path& path)
    {
        wil::unique_handle file(CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
        if (!file)
        {
            const auto error = GetLastError();
            if (error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND)
                return std::nullopt;
            throw Error(8, L"storageError", "Cannot read the configuration file.", false, path.wstring());
        }
        LARGE_INTEGER size{};
        if (!GetFileSizeEx(file.get(), &size) || size.QuadPart <= 0 || size.QuadPart > 16 * 1024 * 1024)
            throw Error(8, L"invalidData", "Configuration is empty or exceeds the supported size.", false, path.wstring());
        std::string bytes(static_cast<size_t>(size.QuadPart), '\0');
        DWORD read{};
        if (!ReadFile(file.get(), bytes.data(), static_cast<DWORD>(bytes.size()), &read, nullptr) || read != bytes.size())
            throw Error(8, L"storageError", "Configuration changed or could not be read completely.", false, path.wstring());
        try
        {
            if (bytes.starts_with("\xEF\xBB\xBF"))
                bytes.erase(0, 3);
            return json::JsonObject::Parse(winrt::to_hstring(bytes));
        }
        catch (const winrt::hresult_error&)
        {
            throw Error(8, L"invalidData", "Configuration contains invalid JSON.", false, path.wstring());
        }
    }

    void CheckUserSetting(const std::optional<json::JsonObject>& settings)
    {
        bool enabled = false;
        try
        {
            if (settings && settings->HasKey(L"enabled"))
                enabled = settings->GetNamedObject(L"enabled").GetNamedBoolean(L"Workspaces", false);
        }
        catch (const winrt::hresult_error&)
        {
            throw Error(8, L"invalidData", "Invalid module enablement configuration.");
        }
        if (!enabled)
            throw Error(6, L"disabledByUser", "Workspaces is disabled in PowerToys Settings.");
    }

    void CheckEnabled()
    {
        const auto policy = powertoys_gpo::getConfiguredWorkspacesEnabledValue();
        if (policy == powertoys_gpo::gpo_rule_configured_disabled)
            throw Error(6, L"disabledByPolicy", "Workspaces is disabled by policy.");
        if (policy == powertoys_gpo::gpo_rule_configured_enabled)
            return;
        if (policy != powertoys_gpo::gpo_rule_configured_not_configured)
            throw Error(6, L"policyError", "Cannot determine the Workspaces policy.");
        CheckUserSetting(ReadJson(SettingsRoot() / L"settings.json"));
    }

    std::vector<WorkspacesData::WorkspacesProject> LoadWorkspaces()
    {
        const auto file = SettingsRoot() / L"Workspaces" / L"workspaces.json";
        const auto data = ReadJson(file);
        if (!data)
            return {};
        auto parsed = WorkspacesData::WorkspacesListJSON::FromJson(*data);
        if (!parsed)
            throw Error(8, L"invalidData", "Invalid workspace configuration.", false, file.wstring());
        return *parsed;
    }

    std::vector<WorkspacesData::WorkspacesProject> Select(
        const std::vector<WorkspacesData::WorkspacesProject>& workspaces,
        const Options& options)
    {
        std::set<std::wstring> ids;
        std::vector<WorkspacesData::WorkspacesProject> result;
        for (const auto& project : workspaces)
        {
            std::wstring id;
            try
            {
                id = NormalizeId(project.id);
            }
            catch (const Error&)
            {
                throw Error(8, L"invalidData", "A saved workspace has an invalid ID.");
            }
            if (!ids.insert(id).second || project.name.empty())
                throw Error(8, L"invalidData", "Workspace IDs must be unique and names must be present.");
            if ((!options.id.empty() && id == NormalizeId(options.id)) ||
                (!options.name.empty() && CompareStringOrdinal(project.name.c_str(), static_cast<int>(project.name.size()), options.name.c_str(), static_cast<int>(options.name.size()), TRUE) == CSTR_EQUAL) ||
                (options.id.empty() && options.name.empty()))
                result.push_back(project);
        }
        if ((!options.id.empty() || !options.name.empty()) && result.empty())
            throw Error(3, L"workspaceNotFound", "No workspace matches the selector.");
        if (!options.name.empty() && result.size() > 1)
            throw Error(4, L"ambiguousName", "More than one workspace has this name. Select by ID.");
        std::sort(result.begin(), result.end(), [](const auto& a, const auto& b) { return NormalizeId(a.id) < NormalizeId(b.id); });
        return result;
    }

    json::JsonObject Envelope(const std::wstring& command, const std::wstring& state, const json::JsonObject& result)
    {
        json::JsonObject output;
        output.SetNamedValue(L"schemaVersion", json::value(1));
        output.SetNamedValue(L"command", json::value(command));
        output.SetNamedValue(L"state", json::value(state));
        output.SetNamedValue(L"result", result);
        return output;
    }

    json::JsonObject Failure(const std::wstring& command, const Error& error)
    {
        json::JsonObject detail;
        detail.SetNamedValue(L"code", json::value(error.code));
        detail.SetNamedValue(L"message", json::value(winrt::to_hstring(error.what())));
        detail.SetNamedValue(L"exitCode", json::value(error.exitCode));
        json::JsonObject output;
        output.SetNamedValue(L"schemaVersion", json::value(1));
        output.SetNamedValue(L"command", json::value(command));
        output.SetNamedValue(L"state", json::value(L"failed"));
        output.SetNamedValue(L"error", detail);
        return output;
    }

    json::JsonObject ListResult(const std::vector<WorkspacesData::WorkspacesProject>& workspaces, bool details)
    {
        json::JsonArray items;
        for (const auto& project : workspaces)
        {
            auto item = WorkspacesData::WorkspacesProjectJSON::ToJson(project);
            if (!details)
            {
                json::JsonObject summary;
                summary.SetNamedValue(L"id", item.GetNamedValue(L"id"));
                summary.SetNamedValue(L"name", item.GetNamedValue(L"name"));
                json::JsonArray apps;
                for (const auto& value : item.GetNamedArray(L"applications"))
                {
                    json::JsonObject app;
                    app.SetNamedValue(L"application", value.GetObjectW().GetNamedValue(L"application"));
                    apps.Append(app);
                }
                summary.SetNamedValue(L"applications", apps);
                item = summary;
            }
            items.Append(item);
        }
        json::JsonObject result;
        result.SetNamedValue(L"view", json::value(details ? L"detail" : L"summary"));
        result.SetNamedValue(L"workspaces", items);
        return result;
    }

    json::JsonObject SessionResult(const WorkspacesSession::Result& session, int& exitCode)
    {
        auto result = LaunchResult(session.project, session.applications, session.operationId, exitCode,
                                   session.applicationErrors, session.approvals);
        if (!session.loggingAvailable)
        {
            json::JsonObject warning;
            warning.SetNamedValue(L"code", json::value(L"loggingUnavailable"));
            warning.SetNamedValue(L"message", json::value(L"File logging is unavailable for this operation."));
            result.GetNamedArray(L"warnings").Append(warning);
        }
        if (session.persistence)
        {
            const auto saved = *session.persistence;
            result.GetNamedObject(L"result").SetNamedValue(L"persistenceStatus",
                json::value(saved == WorkspaceStore::UpdateResult::Updated ? L"updated" :
                            saved == WorkspaceStore::UpdateResult::Conflict ? L"conflict" :
                            saved == WorkspaceStore::UpdateResult::Unverified ? L"unverified" : L"failed"));
            if (saved == WorkspaceStore::UpdateResult::Unverified)
            {
                exitCode = 11;
                result.SetNamedValue(L"state", json::value(L"failed"));
                result.SetNamedValue(L"error", Failure(L"launch", { 11, L"persistenceUnverified", "Workspace persistence could not be verified." }).GetNamedObject(L"error"));
            }
            else if (saved != WorkspaceStore::UpdateResult::Updated)
            {
                json::JsonObject warning;
                warning.SetNamedValue(L"code", json::value(saved == WorkspaceStore::UpdateResult::Conflict ? L"metadataSaveConflict" : L"metadataSaveFailed"));
                warning.SetNamedValue(L"message", json::value(L"Launch history could not be saved. Do not relaunch only to update history."));
                result.GetNamedArray(L"warnings").Append(warning);
            }
        }
        return result;
    }

    WorkspacesData::LaunchingAppStateMap ParseArrangerResult(
        const json::JsonObject& message,
        const WorkspacesData::LaunchingAppStateMap& expected,
        const std::wstring& operationId)
    {
        try
        {
            if (message.GetNamedString(L"kind") != L"arranger-result" ||
                message.GetNamedNumber(L"protocolVersion") != 1 || message.GetNamedString(L"operationId") != operationId)
                throw Error(9, L"outcomeUnknown", "Invalid final arranger protocol.");
            const auto applications = message.GetNamedArray(L"applications");
            if (applications.Size() != expected.size())
                throw Error(9, L"outcomeUnknown", "Incomplete final arranger result.");
            auto remaining = expected;
            WorkspacesData::LaunchingAppStateMap result;
            for (const auto& value : applications)
            {
                const auto object = value.GetObjectW();
                const auto state = object.GetNamedNumber(L"state");
                if (!std::isfinite(state) || std::trunc(state) != state ||
                    state <= static_cast<int>(LaunchingState::Waiting) || state > static_cast<int>(LaunchingState::Skipped))
                    throw Error(9, L"outcomeUnknown", "Invalid final arranger application state.");
                const auto item = WorkspacesData::AppLaunchInfoJSON::FromJson(object);
                if (!item || !remaining.erase(item->application))
                    throw Error(9, L"outcomeUnknown", "Invalid final arranger application outcome.");
                result.emplace(item->application, *item);
            }
            return result;
        }
        catch (const winrt::hresult_error&)
        {
            throw Error(9, L"outcomeUnknown", "Malformed final arranger result.");
        }
    }

    json::JsonObject LaunchResult(const WorkspacesData::WorkspacesProject& project,
                                  const WorkspacesData::LaunchingAppStateMap& states,
                                  const std::wstring& operationId,
                                  int& exitCode,
                                  const std::map<std::wstring, DWORD>& errors,
                                  const std::map<std::wstring, LaunchDecision>& approvals)
    {
        json::JsonArray apps;
        size_t arranged = 0;
        bool hasLaunchProgress = false;
        for (const auto& app : project.apps)
        {
            const auto entry = states.find(app);
            const auto state = entry == states.end() ? LaunchingState::Waiting : entry->second.state;
            if (state <= LaunchingState::Waiting || state > LaunchingState::Skipped)
                throw Error(9, L"outcomeUnknown", "No conclusive application launch outcome was received.");
            hasLaunchProgress = hasLaunchProgress || state == LaunchingState::Launched || state == LaunchingState::LaunchedAndMoved;
            const wchar_t* name = L"launched";
            if (state == LaunchingState::LaunchedAndMoved)
            {
                name = L"arranged";
                ++arranged;
            }
            else if (state == LaunchingState::Failed)
                name = errors.contains(app.id) ? L"launchFailed" : L"arrangeFailed";
            else if (state == LaunchingState::Canceled)
                name = L"canceled";
            else if (state == LaunchingState::Skipped)
                name = L"skipped";
            json::JsonObject item;
            item.SetNamedValue(L"id", json::value(app.id));
            item.SetNamedValue(L"state", json::value(name));
            if (state == LaunchingState::Launched)
                item.SetNamedValue(L"message", json::value(L"The application launch succeeded, but window arrangement was not confirmed."));
            const auto approval = approvals.find(app.id);
            if (state == LaunchingState::Skipped)
            {
                item.SetNamedValue(L"code", json::value(L"skipped"));
            }
            else if (approval != approvals.end() && approval->second != LaunchDecision::Approved)
            {
                const wchar_t* code = L"confirmationFailed";
                if (approval->second == LaunchDecision::UiUnavailable)
                    code = L"confirmationRequired";
                else if (approval->second == LaunchDecision::TimedOut)
                    code = L"confirmationTimedOut";
                else if (approval->second == LaunchDecision::Canceled)
                    code = L"canceled";
                item.SetNamedValue(L"code", json::value(code));
            }
            else if (const auto error = errors.find(app.id); error != errors.end())
            {
                item.SetNamedValue(L"code", json::value(error->second == ERROR_CANCELLED ? L"consentDenied" : L"launchFailed"));
                if (error->second != ERROR_SUCCESS)
                    item.SetNamedValue(L"nativeError", json::value(error->second));
            }
            apps.Append(item);
        }
        exitCode = arranged == project.apps.size() ? 0 : 10;
        json::JsonObject result;
        result.SetNamedValue(L"workspaceId", json::value(project.id));
        result.SetNamedValue(L"operationId", json::value(operationId));
        result.SetNamedValue(L"applications", apps);
        result.SetNamedValue(L"persistenceStatus", json::value(L"unchanged"));
        auto output = Envelope(L"launch", exitCode == 0 ? L"completed" : (hasLaunchProgress ? L"partial" : L"failed"), result);
        output.SetNamedValue(L"warnings", json::JsonArray{});
        return output;
    }
}
