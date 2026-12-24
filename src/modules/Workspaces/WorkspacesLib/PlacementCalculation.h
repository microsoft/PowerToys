#pragma once

#include <algorithm>
#include <cmath>
#include <optional>
#include <vector>

#include <common/Display/dpi_aware.h>
#include <WorkspacesLib/WorkspacesData.h>

namespace WorkspacesPlacement
{
    struct PlacementPlan
    {
        HMONITOR monitor{};
        RECT rect{};
        bool launchMinimized{ false };
        bool launchMaximized{ false };
        bool usedPrimaryFallback{ false };
    };

    inline std::optional<PlacementPlan> CalculateTargetPlacement(
        const WorkspacesData::WorkspacesProject::Application& app,
        const std::vector<WorkspacesData::WorkspacesProject::Monitor>& savedMonitors,
        const std::vector<WorkspacesData::WorkspacesProject::Monitor>& currentMonitors,
        HMONITOR primaryMonitor,
        const RECT& primaryWorkArea,
        UINT primaryDpi,
        const std::optional<RECT>& currentMonitorWorkArea = std::nullopt) noexcept
    {
        const auto snapMonitorIter = std::find_if(
            savedMonitors.begin(),
            savedMonitors.end(),
            [&](const WorkspacesData::WorkspacesProject::Monitor& val) { return val.number == app.monitor; });
        if (snapMonitorIter == savedMonitors.end())
        {
            return std::nullopt;
        }

        UINT snapDPI = snapMonitorIter->dpi;
        bool launchMinimized = app.isMinimized;
        bool launchMaximized = app.isMaximized;
        RECT rect = app.position.toRect();

        HMONITOR targetMonitor{};
        UINT targetDpi = DPIAware::DEFAULT_DPI;
        bool usedPrimaryFallback = false;

        const auto currentMonitorIter = std::find_if(
            currentMonitors.begin(),
            currentMonitors.end(),
            [&](const WorkspacesData::WorkspacesProject::Monitor& val) { return val.number == app.monitor; });
        if (currentMonitorIter != currentMonitors.end())
        {
            targetMonitor = currentMonitorIter->monitor;
            targetDpi = currentMonitorIter->dpi;
            if (launchMaximized && !launchMinimized && (rect.right <= rect.left || rect.bottom <= rect.top) && currentMonitorWorkArea.has_value())
            {
                rect = *currentMonitorWorkArea;
                snapDPI = DPIAware::DEFAULT_DPI;
            }
        }
        else
        {
            targetMonitor = primaryMonitor;
            targetDpi = primaryDpi;
            snapDPI = DPIAware::DEFAULT_DPI;
            launchMinimized = true;
            launchMaximized = false;
            usedPrimaryFallback = true;
            rect = primaryWorkArea;
        }

        const float mult = targetDpi > 0 ? static_cast<float>(snapDPI) / targetDpi : 1.0f;
        rect.left = static_cast<long>(std::round(rect.left * mult));
        rect.right = static_cast<long>(std::round(rect.right * mult));
        rect.top = static_cast<long>(std::round(rect.top * mult));
        rect.bottom = static_cast<long>(std::round(rect.bottom * mult));

        return PlacementPlan{
            .monitor = targetMonitor,
            .rect = rect,
            .launchMinimized = launchMinimized,
            .launchMaximized = launchMaximized,
            .usedPrimaryFallback = usedPrimaryFallback,
        };
    }
}
