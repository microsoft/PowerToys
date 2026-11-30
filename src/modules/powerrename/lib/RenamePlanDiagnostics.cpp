// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenamePlanDiagnostics.h"
#include <algorithm>
#include <limits>
#include <string>
#include <vector>

namespace PowerRenameLib::PlanningDiagnostics
{
    namespace
    {
        using BatchPlanning::Reason;
        using BatchPlanning::Item;

        Code ConvertReason(Reason reason) noexcept
        {
            switch (reason)
            {
            case Reason::Unchanged: return Code::NoChange;
            case Reason::Ready: return Code::Ready;
            case Reason::InvalidSource: return Code::InvalidSource;
            case Reason::InvalidDestination: return Code::InvalidTarget;
            case Reason::DuplicateSource: return Code::DuplicateSource;
            case Reason::DuplicateDestination: return Code::DuplicateDestination;
            case Reason::OccupiedByUnchangedInput: return Code::OccupiedByUnchanged;
            case Reason::OccupiedByPendingRename: return Code::OccupiedByPending;
            }
            return Code::UnsupportedCombination;
        }

        void Accumulate(Summary& summary, Severity severity, Code code)
        {
            if (severity == Severity::Blocker)
            {
                ++summary.blockedRows;
            }
            else if (severity == Severity::Warning)
            {
                ++summary.warningRows;
            }
            else if (code == Code::Ready)
            {
                ++summary.readyRows;
            }
            else
            {
                ++summary.noChangeRows;
            }
        }
    }

    Severity SeverityFor(Code code) noexcept
    {
        switch (code)
        {
        case Code::NoChange:
        case Code::Ready:
            return Severity::Information;
        case Code::OccupiedByPending:
            return Severity::Warning;
        default:
            return Severity::Blocker;
        }
    }

    std::string_view CodeName(Code code) noexcept
    {
        switch (code)
        {
        case Code::NoChange: return "unchanged";
        case Code::Ready: return "ready";
        case Code::InvalidSource: return "invalid_source";
        case Code::InvalidTarget: return "invalid_target";
        case Code::DuplicateSource: return "duplicate_source";
        case Code::DuplicateDestination: return "duplicate_destination";
        case Code::OccupiedByUnchanged: return "occupied_by_unchanged";
        case Code::OccupiedByPending: return "occupied_by_pending";
        case Code::DependencyCycle: return "dependency_cycle";
        case Code::DependencyBlocked: return "dependency_blocked";
        case Code::UnsupportedCombination: return "unsupported_combination";
        }
        return "unknown";
    }

    std::string_view Advisory(Code code) noexcept
    {
        switch (code)
        {
        case Code::NoChange: return "No name change is proposed.";
        case Code::Ready: return "The preview has no known in-batch conflict. The filesystem can still reject the operation.";
        case Code::InvalidSource: return "Review the original file path before applying.";
        case Code::InvalidTarget: return "Edit the target to a valid single filename.";
        case Code::DuplicateSource: return "Remove the duplicate source from the selection.";
        case Code::DuplicateDestination: return "Choose unique target names for these items.";
        case Code::OccupiedByUnchanged: return "Another selected item already owns this name.";
        case Code::OccupiedByPending: return "The target is occupied by a file that is also being renamed; order matters.";
        case Code::DependencyCycle: return "These items form a rename cycle and need a temporary name.";
        case Code::DependencyBlocked: return "The requested rename depends on a rejected or cyclic operation.";
        case Code::UnsupportedCombination: return "Review the proposed rename; the planner cannot classify it safely.";
        }
        return "Review the preview before applying.";
    }

    Report Inspect(std::span<const BatchPlanning::Candidate> candidates,
                   const BatchPlanning::Result& batch,
                   const BatchPlanning::DependencyPlan& dependencies)
    {
        Report report;
        report.summary.analyzedRows = candidates.size();
        report.summary.cycleGroups = dependencies.cycles.size();
        report.rows.reserve(candidates.size());
        if (batch.items.size() != candidates.size())
        {
            for (size_t i = 0; i < candidates.size(); ++i)
            {
                report.rows.push_back({ i, Code::UnsupportedCombination, Severity::Blocker,
                                        static_cast<size_t>(-1), candidates[i].sourcePath, {} });
                ++report.summary.blockedRows;
            }
            return report;
        }

        // A row has one primary diagnostic. The dependency planner may upgrade
        // the severity of that diagnostic but cannot erase an invalid target.
        std::vector<Code> codes;
        codes.reserve(candidates.size());
        for (const auto& item : batch.items)
        {
            codes.push_back(ConvertReason(item.reason));
        }

        for (const auto& cycle : dependencies.cycles)
        {
            for (size_t index : cycle)
            {
                if (index < codes.size() && codes[index] == Code::OccupiedByPending)
                {
                    codes[index] = Code::DependencyCycle;
                }
            }
        }
        for (size_t index : dependencies.blocked)
        {
            if (index < codes.size() && codes[index] == Code::OccupiedByPending)
            {
                codes[index] = Code::DependencyBlocked;
            }
        }

        for (size_t i = 0; i < candidates.size(); ++i)
        {
            const auto& candidate = candidates[i];
            const Item& item = batch.items[i];
            Diagnostic diagnostic;
            diagnostic.row = i;
            diagnostic.code = codes[i];
            diagnostic.severity = SeverityFor(diagnostic.code);
            diagnostic.relatedRow = item.relatedIndex;
            diagnostic.sourcePath = candidate.sourcePath;
            if (!candidate.sourcePath.empty() && !candidate.targetName.empty())
            {
                diagnostic.proposedPath = BatchPlanning::MakeTargetPath(
                    candidate.sourcePath, candidate.targetName);
            }
            Accumulate(report.summary, diagnostic.severity, diagnostic.code);
            report.rows.push_back(std::move(diagnostic));
        }
        return report;
    }
}
