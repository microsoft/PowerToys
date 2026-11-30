// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenamePreviewSnapshot.h"
#include "RenameBatchPlanner.h"

#include <algorithm>
#include <deque>
#include <limits>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

namespace PowerRenameLib::PreviewSnapshots
{
    namespace
    {
        constexpr uint64_t FnvaOffset = 14695981039346656037ull;
        constexpr uint64_t FnvaPrime = 1099511628211ull;

        void MixByte(uint64_t& value, uint8_t part) noexcept
        {
            value ^= part;
            value *= FnvaPrime;
        }

        void MixU64(uint64_t& value, uint64_t numeric) noexcept
        {
            for (int i = 0; i < 8; ++i)
            {
                MixByte(value, static_cast<uint8_t>(numeric & 0xffu));
                numeric >>= 8;
            }
        }

        void MixWide(uint64_t& value, std::wstring_view text) noexcept
        {
            // Encode each wchar as a fixed-width integer. This checksum is
            // compared within one executable, never persisted across OSes.
            MixU64(value, static_cast<uint64_t>(text.size()));
            for (wchar_t ch : text)
            {
                const uint32_t scalar = static_cast<uint32_t>(ch);
                for (int shift = 0; shift < 32; shift += 8)
                {
                    MixByte(value, static_cast<uint8_t>((scalar >> shift) & 0xffu));
                }
            }
        }

        std::wstring Key(std::wstring_view path)
        {
            return BatchPlanning::MakeComparisonKey(path);
        }
    }

    uint64_t Fingerprint(const Snapshot& snapshot) noexcept
    {
        uint64_t hash = FnvaOffset;
        MixU64(hash, snapshot.revision);
        MixU64(hash, snapshot.items.size());
        for (const auto& item : snapshot.items)
        {
            MixWide(hash, item.sourcePath);
            MixByte(hash, 0xF1);
            MixWide(hash, item.destinationLeaf);
            MixByte(hash, 0xF2);
            MixByte(hash, static_cast<uint8_t>(item.status));
            MixByte(hash, item.selected ? 1 : 0);
            MixByte(hash, item.folder ? 1 : 0);
        }
        return hash;
    }

    Comparison Compare(const Snapshot& before,
                       const Snapshot& after)
    {
        Comparison comparison;
        using Indices = std::deque<size_t>;
        std::unordered_map<std::wstring, Indices> oldIndices;
        oldIndices.reserve(before.items.size());
        for (size_t i = 0; i < before.items.size(); ++i)
        {
            oldIndices[Key(before.items[i].sourcePath)].push_back(i);
        }
        std::vector<bool> seen(before.items.size(), false);
        comparison.changes.reserve(before.items.size() + after.items.size());

        for (size_t i = 0; i < after.items.size(); ++i)
        {
            const auto& current = after.items[i];
            std::wstring key = Key(current.sourcePath);
            auto existing = oldIndices.find(key);
            if (existing == oldIndices.end() || existing->second.empty())
            {
                comparison.changes.push_back({ Added, static_cast<size_t>(-1), i, std::move(key) });
                ++comparison.added;
                continue;
            }

            const size_t previousIndex = existing->second.front();
            existing->second.pop_front();
            seen[previousIndex] = true;
            const auto& previous = before.items[previousIndex];
            uint32_t bits = None;
            if (previous.destinationLeaf != current.destinationLeaf) bits |= TargetChanged;
            if (previous.selected != current.selected) bits |= SelectionChanged;
            if (previous.status != current.status) bits |= StatusChanged;
            if (previous.folder != current.folder) bits |= TypeChanged;
            if (bits != None)
            {
                comparison.changes.push_back({ bits, previousIndex, i, std::move(key) });
                ++comparison.modified;
            }
        }

        // Append removals after additions/edits so output is deterministic
        // even if unordered_map's iteration order changes between processes.
        for (size_t i = 0; i < before.items.size(); ++i)
        {
            if (!seen[i])
            {
                comparison.changes.push_back({ Removed, i, static_cast<size_t>(-1),
                                               Key(before.items[i].sourcePath) });
                ++comparison.removed;
            }
        }
        return comparison;
    }

    bool IsSafeToReuse(const Snapshot& before,
                       const Snapshot& after)
    {
        // A revision change means the user changed the search expression or
        // file-selection source, even if individual rows happen to look equal.
        return before.revision == after.revision && Compare(before, after).isUnchanged();
    }
}
