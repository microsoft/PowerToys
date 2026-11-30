// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif

#include "RenameBatchPlanner.h"
#include "Win32FilenameRules.h"

#include <algorithm>
#include <climits>
#include <cwctype>
#include <limits>
#include <string>
#include <unordered_map>
#include <utility>

#ifdef _WIN32
#include <windows.h>
#endif

namespace PowerRenameLib::BatchPlanning
{
    namespace
    {
        // Used when the Windows string-mapping API is unavailable, e.g., the
        // portable test harness or a failed Unicode preflight. ASCII-only
        // folding is deliberately conservative for non-ASCII filenames.
        std::wstring SimpleKey(std::wstring_view path)
        {
            std::wstring key;
            key.reserve(path.size());
            for (wchar_t ch : path)
            {
                if (ch == L'/')
                {
                    ch = L'\\';
                }

                key.push_back(PowerRenameLib::FilenameRules::UpperAscii(ch));
            }

            return key;
        }

        bool IsUnchanged(std::wstring_view fullPath, std::wstring_view name)
        {
            return LeafName(fullPath) == name;
        }

        // Returns the first matching index, or npos. The collection is a
        // multimap because two source entries can already denote the same
        // logical file (e.g., a shell selection mixed with a nested item).
        using Index = std::vector<size_t>;
        using IndexByPath = std::unordered_map<std::wstring, Index>;

        void Record(IndexByPath& index, const std::wstring& key, size_t i)
        {
            index[key].push_back(i);
        }

        void SetReason(Result& result, size_t i, Reason reason, size_t related)
        {
            Item& item = result.items[i];
            item.reason = reason;
            item.relatedIndex = related;
        }
    }

    std::wstring_view LeafName(std::wstring_view fullPath) noexcept
    {
        const size_t separator = fullPath.find_last_of(L"\\/");
        return separator == std::wstring_view::npos ?
                   fullPath : fullPath.substr(separator + 1);
    }

    std::wstring MakeTargetPath(std::wstring_view sourcePath,
                                std::wstring_view targetLeaf)
    {
        const size_t separator = sourcePath.find_last_of(L"\\/");
        std::wstring result;
        if (separator != std::wstring_view::npos)
        {
            result.assign(sourcePath.substr(0, separator + 1));
        }

        result.append(targetLeaf);
        return result;
    }

    std::wstring MakeComparisonKey(std::wstring_view path)
    {
        std::wstring normalized = SimpleKey(path);
#ifdef _WIN32
        // Use an invariant Unicode uppercase mapping before comparing on a
        // typical case-insensitive Windows filesystem. This is not a complete
        // filesystem identity check: per-directory case sensitivity, hard
        // links, short names and reparse points still need shell validation.
        if (!normalized.empty() && normalized.size() <= INT_MAX)
        {
            const int required = LCMapStringEx(LOCALE_NAME_INVARIANT, LCMAP_UPPERCASE,
                                               normalized.data(), static_cast<int>(normalized.size()),
                                               nullptr, 0, nullptr, nullptr, 0);
            if (required > 0)
            {
                std::wstring mapped(static_cast<size_t>(required), L'\0');
                const int written = LCMapStringEx(LOCALE_NAME_INVARIANT, LCMAP_UPPERCASE,
                                                  normalized.data(), static_cast<int>(normalized.size()),
                                                  mapped.data(), required, nullptr, nullptr, 0);
                if (written > 0)
                {
                    mapped.resize(static_cast<size_t>(written));
                    return mapped;
                }
            }
        }
#endif
        return normalized;
    }

    Result Analyze(std::span<const Candidate> candidates)
    {
        Result result;
        result.items.resize(candidates.size());
        IndexByPath sources;
        IndexByPath destinations;
        sources.reserve(candidates.size());
        destinations.reserve(candidates.size());

        // Stage 1: construct normalized source paths. Ineligible items still
        // occupy their existing source names and can block pending renames.
        for (size_t i = 0; i < candidates.size(); ++i)
        {
            const Candidate& candidate = candidates[i];
            Item& item = result.items[i];
            if (candidate.sourcePath.empty() || LeafName(candidate.sourcePath).empty())
            {
                item.reason = Reason::InvalidSource;
                continue;
            }

            item.sourceKey = MakeComparisonKey(candidate.sourcePath);
            Record(sources, item.sourceKey, i);

            if (!candidate.eligible ||
                IsUnchanged(candidate.sourcePath, candidate.targetName))
            {
                item.reason = Reason::Unchanged;
                continue;
            }

            if (!FilenameRules::ValidateLeaf(candidate.targetName).valid())
            {
                item.reason = Reason::InvalidDestination;
                continue;
            }

            item.destinationKey = MakeComparisonKey(
                MakeTargetPath(candidate.sourcePath, candidate.targetName));
            item.reason = Reason::Ready;
            Record(destinations, item.destinationKey, i);
        }

        // Stage 2: duplicate source entries are invalid even when their
        // proposed target names differ. We cannot rename one shell item twice
        // by accident, and which operation would win is not deterministic.
        for (const auto& [key, indices] : sources)
        {
            if (indices.size() < 2)
            {
                continue;
            }

            for (size_t i : indices)
            {
                if (result.items[i].reason == Reason::Ready)
                {
                    const size_t other = indices.front() == i ? indices[1] : indices.front();
                    SetReason(result, i, Reason::DuplicateSource, other);
                }
            }
        }

        // Stage 3: an operation cannot safely assign the same destination to
        // several source items. Mark every contender (rather than selecting a
        // winner based on unstable enumeration order).
        for (const auto& [key, indices] : destinations)
        {
            if (indices.size() < 2)
            {
                continue;
            }

            for (size_t i : indices)
            {
                if (result.items[i].reason == Reason::Ready)
                {
                    const size_t other = indices.front() == i ? indices[1] : indices.front();
                    SetReason(result, i, Reason::DuplicateDestination, other);
                }
            }
        }

        // Stage 4: detect targets which are already names of selected source
        // items. A target owned by an unchanged item is blocked. A target
        // owned by a pending rename requires staged execution or confirmation
        // from IFileOperation; do not falsely promise that it is available.
        for (size_t i = 0; i < candidates.size(); ++i)
        {
            Item& item = result.items[i];
            if (item.reason != Reason::Ready || item.destinationKey == item.sourceKey)
            {
                continue; // Case-only rename of the same shell item is valid.
            }

            const auto owners = sources.find(item.destinationKey);
            if (owners == sources.end())
            {
                continue;
            }

            for (size_t owner : owners->second)
            {
                if (owner == i)
                {
                    continue;
                }

                const Reason ownerReason = result.items[owner].reason;
                if (ownerReason != Reason::Ready &&
                    ownerReason != Reason::OccupiedByPendingRename)
                {
                    SetReason(result, i, Reason::OccupiedByUnchangedInput, owner);
                }
                else
                {
                    SetReason(result, i, Reason::OccupiedByPendingRename, owner);
                }
                break;
            }
        }

        for (const Item& item : result.items)
        {
            switch (item.reason)
            {
            case Reason::Ready:
                ++result.readyCount;
                break;
            case Reason::DuplicateDestination:
                ++result.duplicateCount;
                break;
            case Reason::InvalidDestination:
            case Reason::InvalidSource:
            case Reason::DuplicateSource:
            case Reason::OccupiedByUnchangedInput:
            case Reason::OccupiedByPendingRename:
                ++result.conflictCount;
                break;
            default:
                break;
            }
        }

        return result;
    }
}
