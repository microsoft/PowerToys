// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif

#include "RenameDependencyGraph.h"
#include "RenameBatchPlanner.h"

#include <algorithm>
#include <cstdint>
#include <functional>
#include <limits>
#include <queue>
#include <unordered_map>
#include <utility>
#include <vector>

namespace PowerRenameLib::BatchPlanning
{
    namespace
    {
        constexpr size_t NoItem = static_cast<size_t>(-1);

        bool CanBeMoved(Reason reason) noexcept
        {
            return reason == Reason::Ready ||
                   reason == Reason::OccupiedByPendingRename ||
                   reason == Reason::OccupiedByUnchangedInput;
        }

        struct Node
        {
            size_t requiredOwner = NoItem;
            std::vector<size_t> dependents;
            bool active = false;
            bool emitted = false;
            bool blocked = false;
        };
    }

    DependencyPlan AnalyzeDependencies(const Result& preview)
    {
        DependencyPlan plan;
        const size_t count = preview.items.size();
        if (count == 0)
        {
            return plan;
        }

        std::vector<Node> nodes(count);
        std::unordered_map<std::wstring, size_t> sourceOwners;
        sourceOwners.reserve(count);

        for (size_t i = 0; i < count; ++i)
        {
            if (CanBeMoved(preview.items[i].reason))
            {
                nodes[i].active = true;
            }
            else if (preview.items[i].reason != Reason::Unchanged)
            {
                ++plan.rejectedCount;
            }

            // A duplicated source makes the ownership ambiguous; the earlier
            // batch analyzer already marks such entries as non-executable.
            const std::wstring& source = preview.items[i].sourceKey;
            if (!source.empty())
            {
                sourceOwners.try_emplace(source, i);
            }
        }

        // Every destination has at most one source owner after the previous
        // batch validation. Each node has at most one dependency, allowing a
        // compact graph without a general-purpose topological-sort library.
        for (size_t i = 0; i < count; ++i)
        {
            Node& node = nodes[i];
            if (!node.active)
            {
                continue;
            }

            const Item& item = preview.items[i];
            if (item.reason == Reason::OccupiedByUnchangedInput)
            {
                node.blocked = true;
                continue;
            }

            const auto ownerIt = sourceOwners.find(item.destinationKey);
            if (ownerIt == sourceOwners.end() || ownerIt->second == i)
            {
                continue;
            }

            const size_t owner = ownerIt->second;
            if (!nodes[owner].active ||
                preview.items[owner].destinationKey == preview.items[owner].sourceKey)
            {
                // Case-only changes keep ownership of the same comparison
                // key. They cannot clear the name for another item.
                node.blocked = true;
                continue;
            }

            node.requiredOwner = owner;
            nodes[owner].dependents.push_back(i);
        }

        // Propagate permanent blockers through a chain. Doing this before the
        // Kahn traversal ensures an item whose owner can never move is not
        // incorrectly scheduled as ready.
        std::queue<size_t> blockedQueue;
        for (size_t i = 0; i < count; ++i)
        {
            if (nodes[i].active && nodes[i].blocked)
            {
                blockedQueue.push(i);
            }
        }

        while (!blockedQueue.empty())
        {
            const size_t owner = blockedQueue.front();
            blockedQueue.pop();
            for (const size_t dependent : nodes[owner].dependents)
            {
                if (!nodes[dependent].blocked)
                {
                    nodes[dependent].blocked = true;
                    blockedQueue.push(dependent);
                }
            }
        }

        // The minimum-index heap preserves a deterministic result even when
        // unordered_map buckets are rebuilt or the same batch is repeated.
        std::priority_queue<size_t, std::vector<size_t>, std::greater<>> ready;
        for (size_t i = 0; i < count; ++i)
        {
            if (nodes[i].active &&
                !nodes[i].blocked &&
                nodes[i].requiredOwner == NoItem)
            {
                ready.push(i);
            }
        }

        while (!ready.empty())
        {
            const size_t owner = ready.top();
            ready.pop();
            if (nodes[owner].emitted)
            {
                continue;
            }

            nodes[owner].emitted = true;
            plan.directExecutionOrder.push_back(owner);

            for (const size_t dependent : nodes[owner].dependents)
            {
                if (nodes[dependent].active &&
                    !nodes[dependent].blocked &&
                    !nodes[dependent].emitted)
                {
                    ready.push(dependent);
                }
            }
        }

        // Remaining active nodes form a functional graph of cycles and tails
        // which lead into cycles. Iterate rather than recurse: thousands of
        // interdependent names must not exhaust a thread's stack.
        std::vector<uint8_t> processed(count, 0);
        for (size_t origin = 0; origin < count; ++origin)
        {
            if (!nodes[origin].active ||
                nodes[origin].blocked ||
                nodes[origin].emitted ||
                processed[origin])
            {
                continue;
            }

            std::vector<size_t> chain;
            std::unordered_map<size_t, size_t> positions;
            size_t current = origin;
            while (current != NoItem &&
                   !processed[current] &&
                   nodes[current].active &&
                   !nodes[current].blocked &&
                   !nodes[current].emitted)
            {
                const auto [at, inserted] = positions.emplace(current, chain.size());
                if (!inserted)
                {
                    // The suffix from the first appearance is precisely the
                    // cycle, regardless of how many dependent nodes led here.
                    std::vector<size_t> cycle(chain.begin() + at->second, chain.end());
                    const auto first = std::min_element(cycle.begin(), cycle.end());
                    std::rotate(cycle.begin(), first, cycle.end());
                    plan.cycles.push_back(std::move(cycle));
                    break;
                }

                chain.push_back(current);
                current = nodes[current].requiredOwner;
            }

            for (const size_t entry : chain)
            {
                processed[entry] = 1;
            }
        }

        // Any unscheduled active node is either part of a detected cycle or
        // depends on one. The caller gets one complete list of unschedulable
        // work while the cycle list explains what caused it.
        for (size_t i = 0; i < count; ++i)
        {
            if (nodes[i].active && !nodes[i].emitted)
            {
                plan.blocked.push_back(i);
            }
        }

        std::sort(plan.cycles.begin(), plan.cycles.end(),
                  [](const std::vector<size_t>& a, const std::vector<size_t>& b) {
                      return a.front() < b.front();
                  });

        return plan;
    }
}
