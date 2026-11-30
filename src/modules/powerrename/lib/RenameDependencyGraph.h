// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <vector>

namespace PowerRenameLib::BatchPlanning
{
    struct Result;

    struct DependencyPlan
    {
        // Destination of each entry may be occupied by another source.
        // Moving an occupant first makes the later move possible. A cycle
        // cannot be handled by this direct sequence without temporary names.
        std::vector<size_t> directExecutionOrder;

        // Cycles are returned as groups of caller indices. A member of a cycle
        // is never included in directExecutionOrder.
        std::vector<std::vector<size_t>> cycles;

        // Items which depend on rejected proposals, unchanged sources, or a
        // cycle. These require separate user action or a staged execution.
        std::vector<size_t> blocked;

        // Invalid candidate names and duplicate destinations are intentionally
        // excluded from the dependency graph; they are not executable.
        size_t rejectedCount = 0;

        [[nodiscard]] bool canExecuteDirectly() const noexcept
        {
            return cycles.empty() && blocked.empty() && rejectedCount == 0;
        }
    };

    // Produces a safe dependency-first order for the subset of simple renames
    // whose preview destinations are unique and become available via other
    // successful renames. This is an analysis only: no files are opened or
    // renamed, and shell error-handling / undo remain essential at execution.
    [[nodiscard]] DependencyPlan AnalyzeDependencies(const Result& preview);
}
