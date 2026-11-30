// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include "RenameBatchPlanner.h"
#include "RenameDependencyGraph.h"

#include <cstddef>
#include <string>
#include <string_view>
#include <span>
#include <vector>

namespace PowerRenameLib::PlanningDiagnostics
{
    enum class Severity
    {
        Information,
        Warning,
        Blocker,
    };

    enum class Code
    {
        NoChange,
        Ready,
        InvalidSource,
        InvalidTarget,
        DuplicateSource,
        DuplicateDestination,
        OccupiedByUnchanged,
        OccupiedByPending,
        DependencyCycle,
        DependencyBlocked,
        UnsupportedCombination,
    };

    struct Diagnostic
    {
        size_t row = 0;
        Code code = Code::NoChange;
        Severity severity = Severity::Information;
        size_t relatedRow = static_cast<size_t>(-1);
        std::wstring sourcePath;
        std::wstring proposedPath;
    };

    struct Summary
    {
        size_t analyzedRows = 0;
        size_t readyRows = 0;
        size_t noChangeRows = 0;
        size_t warningRows = 0;
        size_t blockedRows = 0;
        size_t cycleGroups = 0;
    };

    struct Report
    {
        Summary summary;
        std::vector<Diagnostic> rows;

        [[nodiscard]] bool canApplyDirectly() const noexcept
        {
            return summary.blockedRows == 0;
        }
    };

    [[nodiscard]] Severity SeverityFor(Code code) noexcept;
    [[nodiscard]] std::string_view CodeName(Code code) noexcept;
    [[nodiscard]] std::string_view Advisory(Code code) noexcept;

    // Analysis-only diagnostics. No file system calls and no changes to
    // candidates. Source and target names stay in memory until explicitly
    // passed to an export action.
    [[nodiscard]] Report Inspect(std::span<const BatchPlanning::Candidate> candidates,
                                  const BatchPlanning::Result& batch,
                                  const BatchPlanning::DependencyPlan& dependencies);
}
