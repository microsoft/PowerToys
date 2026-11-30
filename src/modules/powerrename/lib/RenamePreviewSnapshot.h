// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once
#include <cstddef>
#include <cstdint>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib::PreviewSnapshots
{
    enum class ItemStatus : uint8_t
    {
        Unchanged,
        Ready,
        Invalid,
        Occupied,
    };

    struct Item
    {
        std::wstring sourcePath;
        std::wstring destinationLeaf;
        ItemStatus status = ItemStatus::Unchanged;
        bool selected = false;
        bool folder = false;
    };

    struct Snapshot
    {
        std::vector<Item> items;
        uint64_t revision = 0;
    };

    enum ChangeBits : uint32_t
    {
        None = 0,
        Added = 1 << 0,
        Removed = 1 << 1,
        TargetChanged = 1 << 2,
        SelectionChanged = 1 << 3,
        StatusChanged = 1 << 4,
        TypeChanged = 1 << 5,
    };

    struct Change
    {
        uint32_t bits = None;
        size_t previousIndex = static_cast<size_t>(-1);
        size_t currentIndex = static_cast<size_t>(-1);
        std::wstring key;

        [[nodiscard]] bool affectsExecution() const noexcept
        {
            return bits != None;
        }
    };

    struct Comparison
    {
        std::vector<Change> changes;
        size_t added = 0;
        size_t removed = 0;
        size_t modified = 0;

        [[nodiscard]] bool isUnchanged() const noexcept { return changes.empty(); }
    };

    // Content fingerprint is intended for detecting accidental stale preview
    // state within a process. It is NOT a cryptographic checksum, signature,
    // or proof that the underlying files have not changed on disk.
    [[nodiscard]] uint64_t Fingerprint(const Snapshot& snapshot) noexcept;

    [[nodiscard]] Comparison Compare(const Snapshot& before,
                                     const Snapshot& after);

    [[nodiscard]] bool IsSafeToReuse(const Snapshot& before,
                                     const Snapshot& after);
}
