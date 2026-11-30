// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once
#include <cstddef>
#include <string>
#include <string_view>
#include <vector>
#include <span>

namespace PowerRenameLib::ChildPaths
{
    enum class RebaseResult
    {
        Rebased,
        NotDescendant,
        InvalidPrefix,
        InvalidDestination,
        TooLong,
    };

    struct ChildRecord
    {
        std::wstring path;
        size_t parentPrefixLength = 0;
        bool selected = true;
    };

    struct ChildUpdate
    {
        RebaseResult result = RebaseResult::NotDescendant;
        std::wstring proposedPath;
        size_t originalIndex = 0;
    };

    // Convert a descendant path to a new parent name only when the segment
    // immediately after the old parent prefix is a separator. This prevents
    // renaming C:\\Project from accidentally rewriting C:\\ProjectBackup.
    // The caller already validated the old parent's identity; only its
    // original path *length* is available in the COM manager callback.
    [[nodiscard]] RebaseResult TryRebase(std::wstring_view child,
                                          size_t oldParentPathLength,
                                          std::wstring_view newParentPath,
                                          std::wstring& result,
                                          size_t maximumUnits = 32767);

    // A preflight check for a whole selected set, leaving input unmodified.
    // All updates retain input ordering and are safe to inspect in preview.
    [[nodiscard]] std::vector<ChildUpdate> Preflight(
        std::span<const ChildRecord> children,
        std::wstring_view newParentPath,
        size_t maximumUnits = 32767);
}
