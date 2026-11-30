// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once
#include "RenameBatchPlanner.h"
#include "RenameDependencyGraph.h"
#include <cstddef>
#include <span>
#include <string>
#include <vector>

namespace PowerRenameLib::StagingPlanner
{
    enum class Phase
    {
        Direct,
        SaveTemporary,
        MoveWithinCycle,
        RestoreTemporary,
    };

    struct Step
    {
        size_t candidateIndex = 0;
        std::wstring sourcePath;
        std::wstring destinationPath;
        Phase phase = Phase::Direct;
    };

    struct StagingPlan
    {
        std::vector<Step> steps;
        std::vector<size_t> unresolved;
        size_t cyclesStaged = 0;
        size_t temporaryNamesReserved = 0;
        bool needsExternalFilesystemCheck = true;

        [[nodiscard]] bool isComplete() const noexcept { return unresolved.empty(); }
    };

    // Construct preview-only instructions for rename cycles using temporary
    // names in the same directory. The planner never executes a rename or
    // certifies that a temporary destination is absent on the filesystem.
    // Consumers MUST validate current disk state before attempting execution.
    [[nodiscard]] StagingPlan Propose(
        std::span<const BatchPlanning::Candidate> candidates,
        const BatchPlanning::Result& preview,
        const BatchPlanning::DependencyPlan& dependency,
        size_t maximumTemporaryAttempts = 4096);
}
