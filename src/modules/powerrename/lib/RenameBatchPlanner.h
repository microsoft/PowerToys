// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <functional>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib::BatchPlanning
{
    struct Candidate
    {
        // Full path as returned by the shell item. The planner never opens,
        // modifies, deletes, or probes this file.
        std::wstring sourcePath;

        // New single-component name as produced by PowerRename's preview.
        std::wstring targetName;

        // Eligibility already incorporates selection, exclusions, and the
        // item's status. Ineligible items remain in the input to identify
        // destination names occupied by unchanged items.
        bool eligible = false;
    };

    enum class Reason
    {
        Unchanged,
        Ready,
        InvalidDestination,
        InvalidSource,
        DuplicateSource,
        DuplicateDestination,
        OccupiedByUnchangedInput,
        OccupiedByPendingRename,
    };

    struct Item
    {
        Reason reason = Reason::Unchanged;
        std::wstring sourceKey;
        std::wstring destinationKey;
        size_t relatedIndex = static_cast<size_t>(-1);

        [[nodiscard]] bool CanQueue() const noexcept
        {
            // IFileOperation can handle a rename target which another item
            // might vacate, but doing so may require explicit staging. The
            // preview must not silently claim the destination is free.
            return reason == Reason::Ready;
        }
    };

    struct Result
    {
        std::vector<Item> items;
        size_t readyCount = 0;
        size_t duplicateCount = 0;
        size_t conflictCount = 0;
    };

    // A normalized key must be a filesystem-name comparison key, not a path
    // passed to IFileOperation. Canonicalizing keys never modifies user paths.
    [[nodiscard]] std::wstring MakeComparisonKey(std::wstring_view path);

    // Only the final path component can be renamed. A full parent path is
    // retained byte-for-byte for the operation, and only normalized to detect
    // collisions in the preview.
    [[nodiscard]] std::wstring MakeTargetPath(std::wstring_view sourcePath,
                                               std::wstring_view targetLeaf);

    [[nodiscard]] std::wstring_view LeafName(std::wstring_view fullPath) noexcept;

    // Resolves duplicate destinations deterministically without inspecting the
    // filesystem. All indices correspond exactly to the supplied order. This
    // is a *preview* check; it does not replace IFileOperation's error handling
    // or guarantee that a destination is free at execution time.
    [[nodiscard]] Result Analyze(std::span<const Candidate> candidates);
}
