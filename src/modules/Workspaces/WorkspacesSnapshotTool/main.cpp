#include "pch.h"

#include <chrono>

#include <workspaces-common/GuidUtils.h>
#include <workspaces-common/MonitorUtils.h>

#include <WorkspacesLib/JsonUtils.h>
#include <WorkspacesLib/WorkspacesData.h>
#include <WorkspacesLib/WorkspacesRepository.h>

#include <SnapshotUtils.h>

#include <common/utils/gpo.h>
#include <common/utils/logger_helper.h>
#include <common/utils/UnhandledExceptionHandler.h>
#include <WorkspacesLib/utils.h>

const std::wstring moduleName = L"Workspaces\\WorkspacesSnapshotTool";
const std::wstring internalPath = L"";

int APIENTRY WinMain(HINSTANCE hInst, HINSTANCE hInstPrev, LPSTR cmdLine, int cmdShow)
{
    LoggerHelpers::init_logger(moduleName, internalPath, LogSettings::workspacesSnapshotToolLoggerName);
    InitUnhandledExceptionHandler();

    if (powertoys_gpo::getConfiguredWorkspacesEnabledValue() == powertoys_gpo::gpo_rule_configured_disabled)
    {
        Logger::warn(L"Tried to start with a GPO policy setting the utility to always be disabled. Please contact your systems administrator.");
        return 0;
    }

    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

    HRESULT comInitHres = CoInitializeEx(0, COINIT_MULTITHREADED);
    if (FAILED(comInitHres))
    {
        Logger::error(L"Failed to initialize COM library. {}", comInitHres);
        return -1;
    }

    // Set general COM security levels.
    comInitHres = CoInitializeSecurity(NULL, -1, NULL, NULL, RPC_C_AUTHN_LEVEL_DEFAULT, RPC_C_IMP_LEVEL_IMPERSONATE, NULL, EOAC_NONE, NULL);
    if (FAILED(comInitHres))
    {
        Logger::error(L"Failed to initialize security. Error code: {}", get_last_error_or_default(comInitHres));
        CoUninitialize();
        return -1;
    }

    std::wstring cmdLineStr{ GetCommandLineW() };
    auto cmdArgs = split(cmdLineStr, L" ");

    // create new project
    time_t creationTime = std::chrono::system_clock::to_time_t(std::chrono::system_clock::now());
    const auto requestId = cmdArgs.workspaceId.empty() ? std::nullopt : GuidFromString(cmdArgs.workspaceId);
    WorkspacesData::WorkspacesProject project{ .id = requestId ? GuidToString(*requestId) : CreateGuidString(), .creationTime = creationTime };
    Logger::trace(L"Creating workspace {}:{}", project.name, project.id);

    project.monitors = MonitorUtils::IdentifyMonitors();
    if (project.monitors.empty())
    {
        Logger::error("Cannot capture a workspace without a monitor configuration");
        CoUninitialize();
        return 1;
    }
    bool isGuidNeeded = cmdArgs.invokePoint == InvokePoint::LaunchAndEdit;
    project.apps = SnapshotUtils::GetApps(isGuidNeeded, [&](HWND window) -> unsigned int {
        auto windowMonitor = MonitorFromWindow(window, MONITOR_DEFAULTTOPRIMARY);
        unsigned int monitorNumber = 0;
        for (const auto& monitor : project.monitors)
        {
            if (monitor.monitor == windowMonitor)
            {
                monitorNumber = monitor.number;
                break;
            }
        }

        return monitorNumber;
        }, [&](unsigned int monitorId) -> WorkspacesData::WorkspacesProject::Monitor::MonitorRect {
        for (const auto& monitor : project.monitors)
        {
            if (monitor.number == monitorId)
            {
                return monitor.monitorRectDpiUnaware;
            }
        }
        return project.monitors[0].monitorRectDpiUnaware; });

    try
    {
        SnapshotUtils::AssignUniqueApplicationIds(project.apps);
        Workspaces::Repository repository;
        auto id = repository.CreatePreview(project);
        DWORD written = 0;
        if (!WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), id.data(), static_cast<DWORD>(id.size()), &written, nullptr) || written != id.size())
        {
            Logger::error("Could not return the protected capture reference");
            CoUninitialize();
            return 1;
        }
    }
    catch (const PowerToys::ProtectedStorage::Error& error)
    {
        Logger::error("Could not create a complete protected Workspaces capture: {} (native={})", error.what(), error.code);
        CoUninitialize();
        return 1;
    }
    catch (const std::exception& error)
    {
        Logger::error("Could not create a complete protected Workspaces capture: {}", error.what());
        CoUninitialize();
        return 1;
    }
    catch (...)
    {
        Logger::error("Could not create a complete protected Workspaces capture");
        CoUninitialize();
        return 1;
    }
    Logger::trace(L"WorkspacesProject {}:{} created", project.name, project.id);

    CoUninitialize();
    return 0;
}
