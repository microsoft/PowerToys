#include "pch.h"
#include "LaunchSessionHost.h"

#include <algorithm>
#include <shellapi.h>
#include <string_view>
#include <spdlog/sinks/null_sink.h>
#include <wil/resource.h>
#include <common/utils/UnhandledExceptionHandler.h>
#include <common/utils/logger_helper.h>
#include <common/utils/resources.h>
#include <WorkspacesLib/CliCommands.h>
#include <WorkspacesLib/LaunchSession.h>
#include <WorkspacesLib/LauncherContract.h>
#include <workspaces-common/GuidUtils.h>
#include <Generated Files/resource.h>

int APIENTRY WinMain(HINSTANCE, HINSTANCE, LPSTR, int)
{
    Logger::init(std::vector<spdlog::sink_ptr>{ std::make_shared<spdlog::sinks::null_sink_mt>() });
    InitUnhandledExceptionHandler();
    winrt::init_apartment();
    int count{};
    wil::unique_hlocal_ptr<wchar_t*> argv(CommandLineToArgvW(GetCommandLineW(), &count));
    if (!argv || !count)
        return 1;
    const std::vector<std::wstring> arguments(argv.get() + 1, argv.get() + count);
    if (const auto worker = WorkspacesSession::TryRunHost(arguments))
        return *worker;
    LoggerHelpers::init_logger(L"Workspaces\\WorkspacesLauncher", L"", LogSettings::workspacesLauncherLoggerName);
    const bool hasDraftArg = std::ranges::any_of(arguments, [](const auto& arg) { return arg.starts_with(L"--editor-draft"); });
    const auto parsed = WorkspacesLauncherContract::ParseArguments(arguments);
    if (!parsed)
    {
        if (hasDraftArg)
        {
            Logger::error("Invalid editor draft launch arguments.");
        }
        else
        {
            MessageBoxW(nullptr, GET_RESOURCE_STRING(IDS_INCORRECT_ARGS).c_str(), GET_RESOURCE_STRING(IDS_WORKSPACES).c_str(), MB_ICONERROR | MB_OK);
        }
        return 1;
    }
    const auto& request = parsed->request;
    try
    {
        std::optional<WorkspacesData::WorkspacesProject> draft;
        if (parsed->draftToken)
        {
            try
            {
                draft = WorkspacesLauncherContract::ReadEditorDraft(request.id, *parsed->draftToken);
            }
            catch (const WorkspacesSession::Error& error)
            {
                Logger::error("Cannot read the requested editor draft: {}", error.what());
                return error.exitCode;
            }
            if (!draft)
            {
                Logger::error("The requested editor draft is missing, invalid, or belongs to another workspace.");
                return 1;
            }
        }
        const auto result = draft ? WorkspacesSession::StartSnapshot(request, *draft, true) : WorkspacesSession::Start(request);
        if (result.persistence && *result.persistence != WorkspaceStore::UpdateResult::Updated)
            Logger::warn("Workspace launch history could not be saved.");
        return WorkspacesLauncherContract::ExitCodeForResult(request.invokePoint, result);
    }
    catch (const WorkspacesSession::Error& error)
    {
        Logger::error("Workspace session failed: {}", error.what());
        Logger::flush();
        WorkspacesSession::ExitIfExecutionUnresponsive(error);
        if (error.code == L"busy" || error.code == L"disabledByPolicy" || error.code == L"canceled")
        {
            return WorkspacesLauncherContract::ExitCodeForSessionError(request.invokePoint, error);
        }
        std::wstring message;
        if (error.code == L"workspaceNotFound")
            message = fmt::format(GET_RESOURCE_STRING(IDS_PROJECT_NOT_FOUND), request.id);
        else if (error.code == L"invalidArguments")
            message = GET_RESOURCE_STRING(IDS_INCORRECT_ARGS);
        else if (error.code == L"storageError" || error.code == L"invalidData")
        {
            const auto resource = error.code == L"storageError" ? IDS_FILE_READING_ERROR : IDS_INCORRECT_FILE_ERROR;
            message = fmt::format(GET_RESOURCE_STRING(resource), error.fileName.empty() ? WorkspacesData::WorkspacesFile() : error.fileName);
        }
        if (!message.empty())
            MessageBoxW(nullptr, message.c_str(), GET_RESOURCE_STRING(IDS_WORKSPACES).c_str(), MB_ICONERROR | MB_OK);
        return 1;
    }
    catch (const winrt::hresult_error& error)
    {
        Logger::error(L"Workspace session Windows error: {}", error.message());
        return 1;
    }
    catch (const std::exception& error)
    {
        Logger::error("Workspace session error: {}", error.what());
        return 1;
    }
}
