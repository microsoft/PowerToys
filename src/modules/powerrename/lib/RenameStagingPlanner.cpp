// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenameStagingPlanner.h"
#include "Win32FilenameRules.h"
#include <algorithm>
#include <limits>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>

namespace PowerRenameLib::StagingPlanner
{
    namespace
    {
        using namespace PowerRenameLib::BatchPlanning;

        std::wstring Parent(std::wstring_view path)
        {
            const auto separator = path.find_last_of(L"\\/");
            return separator == std::wstring_view::npos ? std::wstring{} :
                   std::wstring(path.substr(0, separator + 1));
        }

        bool FindAvailableTemporary(std::wstring_view original,
                                    std::unordered_set<std::wstring>& reserved,
                                    size_t attempts,
                                    std::wstring& temporary)
        {
            const std::wstring parent = Parent(original);
            if (parent.empty()) return false;
            for (size_t suffix = 1; suffix <= attempts; ++suffix)
            {
                const std::wstring leaf = L".PowerRename-stage-" + std::to_wstring(suffix) + L".tmp";
                if (!FilenameRules::ValidateLeaf(leaf).valid()) continue;
                const std::wstring destination = parent + leaf;
                if (reserved.insert(MakeComparisonKey(destination)).second)
                {
                    temporary = destination;
                    return true;
                }
            }
            return false;
        }

        std::unordered_set<std::wstring> MakeReserved(
            std::span<const Candidate> candidates,
            const Result& preview)
        {
            std::unordered_set<std::wstring> occupied;
            occupied.reserve(candidates.size() * 2);
            for (size_t i = 0; i < candidates.size(); ++i)
            {
                if (!candidates[i].sourcePath.empty())
                {
                    occupied.insert(MakeComparisonKey(candidates[i].sourcePath));
                }
                if (i < preview.items.size() && !preview.items[i].destinationKey.empty())
                {
                    occupied.insert(preview.items[i].destinationKey);
                }
            }
            return occupied;
        }

        bool StageCycle(const std::vector<size_t>& cycle,
                        std::span<const Candidate> candidates,
                        const Result& preview,
                        std::unordered_set<std::wstring>& reserved,
                        size_t attempts,
                        std::vector<Step>& steps)
        {
            if (cycle.size() < 2) return false;
            const size_t anchor = *std::min_element(cycle.begin(), cycle.end());
            if (anchor >= candidates.size()) return false;
            const std::wstring& anchorPath = candidates[anchor].sourcePath;
            std::wstring temporary;
            if (!FindAvailableTemporary(anchorPath, reserved, attempts, temporary))
            {
                return false;
            }

            // Map every occupied source key to the item that will move into
            // that name. We traverse the inverse edges to ensure every move
            // writes into the just-vacated path, avoiding collisions.
            std::unordered_map<std::wstring, size_t> predecessors;
            predecessors.reserve(cycle.size());
            for (size_t index : cycle)
            {
                if (index >= candidates.size() || !candidates[index].eligible ||
                    preview.items[index].destinationKey.empty() ||
                    !predecessors.emplace(preview.items[index].destinationKey, index).second)
                {
                    return false;
                }
            }

            std::vector<Step> cycleSteps;
            cycleSteps.reserve(cycle.size() + 1);
            cycleSteps.push_back({ anchor, anchorPath, temporary, Phase::SaveTemporary });
            std::unordered_set<size_t> visited;
            visited.insert(anchor);
            std::wstring vacated = preview.items[anchor].sourceKey;
            while (visited.size() < cycle.size())
            {
                const auto preceding = predecessors.find(vacated);
                if (preceding == predecessors.end()) return false;
                const size_t current = preceding->second;
                if (!visited.insert(current).second) return false;
                const std::wstring desired = MakeTargetPath(
                    candidates[current].sourcePath, candidates[current].targetName);
                cycleSteps.push_back({ current, candidates[current].sourcePath, desired,
                                      Phase::MoveWithinCycle });
                vacated = preview.items[current].sourceKey;
            }
            if (vacated != preview.items[anchor].destinationKey) return false;
            cycleSteps.push_back({ anchor, temporary,
                                  MakeTargetPath(anchorPath, candidates[anchor].targetName),
                                  Phase::RestoreTemporary });
            steps.insert(steps.end(), cycleSteps.begin(), cycleSteps.end());
            return true;
        }
    }

    StagingPlan Propose(std::span<const BatchPlanning::Candidate> candidates,
                        const BatchPlanning::Result& preview,
                        const BatchPlanning::DependencyPlan& dependency,
                        size_t maximumTemporaryAttempts)
    {
        StagingPlan output;
        if (preview.items.size() != candidates.size())
        {
            for (size_t i = 0; i < candidates.size(); ++i) output.unresolved.push_back(i);
            return output;
        }

        std::vector<bool> visited(candidates.size(), false);
        for (size_t i : dependency.directExecutionOrder)
        {
            if (i < candidates.size() && candidates[i].eligible &&
                !candidates[i].sourcePath.empty() &&
                !preview.items[i].destinationKey.empty() && !visited[i])
            {
                output.steps.push_back({ i, candidates[i].sourcePath,
                                         MakeTargetPath(candidates[i].sourcePath, candidates[i].targetName),
                                         Phase::Direct });
                visited[i] = true;
            }
        }

        auto reserved = MakeReserved(candidates, preview);
        for (const auto& cycle : dependency.cycles)
        {
            if (maximumTemporaryAttempts == 0 ||
                !StageCycle(cycle, candidates, preview, reserved,
                            maximumTemporaryAttempts, output.steps))
            {
                continue;
            }
            ++output.cyclesStaged;
            ++output.temporaryNamesReserved;
            for (size_t index : cycle)
            {
                if (index < visited.size()) visited[index] = true;
            }
        }

        for (size_t index : dependency.blocked)
        {
            if (index < visited.size() && !visited[index])
            {
                output.unresolved.push_back(index);
                visited[index] = true;
            }
        }
        // An item rejected by validation or not considered by the dependency
        // planner is unresolved, not silently lost from the proposed plan.
        for (size_t i = 0; i < candidates.size(); ++i)
        {
            if (!visited[i] && candidates[i].eligible &&
                preview.items[i].reason != Reason::Unchanged)
            {
                output.unresolved.push_back(i);
            }
        }
        std::sort(output.unresolved.begin(), output.unresolved.end());
        output.unresolved.erase(std::unique(output.unresolved.begin(), output.unresolved.end()),
                                output.unresolved.end());
        return output;
    }
}
