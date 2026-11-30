// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenameConflictSuggestions.h"
#include "Win32FilenameRules.h"

#include <algorithm>
#include <limits>
#include <string>
#include <unordered_set>
#include <utility>

namespace PowerRenameLib::ConflictSuggestions
{
    namespace
    {
        using PowerRenameLib::BatchPlanning::Candidate;
        using PowerRenameLib::BatchPlanning::Item;
        using PowerRenameLib::BatchPlanning::Reason;

        bool IsBreakableProblem(Reason reason) noexcept
        {
            return reason == Reason::DuplicateDestination ||
                   reason == Reason::OccupiedByUnchangedInput ||
                   reason == Reason::OccupiedByPendingRename;
        }

        bool EndsInHighSurrogate(wchar_t ch) noexcept
        {
            return static_cast<unsigned int>(ch) >= 0xD800u &&
                   static_cast<unsigned int>(ch) <= 0xDBFFu;
        }

        std::wstring Compose(std::wstring_view stem, std::wstring_view extension,
                             size_t suffix, size_t maximumUnits)
        {
            const std::wstring number = L" (" + std::to_wstring(suffix) + L")";
            if (extension.size() + number.size() >= maximumUnits)
            {
                return {};
            }
            size_t stemLimit = maximumUnits - number.size() - extension.size();
            if (stem.size() < stemLimit)
            {
                stemLimit = stem.size();
            }
            // Truncating the high half of a UTF-16 surrogate pair would
            // produce an invalid destination on Windows.
            if (stemLimit > 0 && stemLimit < stem.size() && EndsInHighSurrogate(stem[stemLimit - 1]))
            {
                --stemLimit;
            }
            if (stemLimit == 0)
            {
                return {};
            }
            std::wstring result(stem.substr(0, stemLimit));
            result.append(number);
            result.append(extension);
            return result;
        }

        std::unordered_set<std::wstring> OccupiedKeys(
            std::span<const Candidate> candidates,
            const BatchPlanning::Result& preview)
        {
            std::unordered_set<std::wstring> occupied;
            occupied.reserve(candidates.size() * 2);
            for (size_t i = 0; i < candidates.size(); ++i)
            {
                const auto& candidate = candidates[i];
                if (!candidate.sourcePath.empty())
                {
                    occupied.insert(BatchPlanning::MakeComparisonKey(candidate.sourcePath));
                }
                if (i < preview.items.size() && !preview.items[i].destinationKey.empty())
                {
                    occupied.insert(preview.items[i].destinationKey);
                }
            }
            return occupied;
        }
    }

    std::wstring_view NameExtension(std::wstring_view leaf) noexcept
    {
        const size_t position = leaf.find_last_of(L'.');
        if (position == std::wstring_view::npos || position == 0 || position == leaf.size() - 1)
        {
            return {};
        }
        return leaf.substr(position);
    }

    std::wstring_view NameStem(std::wstring_view leaf) noexcept
    {
        const std::wstring_view extension = NameExtension(leaf);
        return leaf.substr(0, leaf.size() - extension.size());
    }

    std::vector<Suggestion> Suggest(std::span<const Candidate> candidates,
                                    const BatchPlanning::Result& preview,
                                    size_t selectedIndex,
                                    const Options& options)
    {
        std::vector<Suggestion> output;
        if (selectedIndex >= candidates.size() || preview.items.size() != candidates.size() ||
            options.maximumFilenameUnits == 0 || options.maximumSuffixSearch == 0 ||
            options.maximumSuggestions == 0)
        {
            return output;
        }
        const auto& candidate = candidates[selectedIndex];
        if (!candidate.eligible || !IsBreakableProblem(preview.items[selectedIndex].reason) ||
            !FilenameRules::ValidateLeaf(candidate.targetName, options.maximumFilenameUnits).valid())
        {
            return output;
        }
        const std::wstring_view leaf(candidate.targetName);
        const std::wstring_view extension = options.preserveExtension ? NameExtension(leaf) : std::wstring_view{};
        const std::wstring_view stem = options.preserveExtension ? NameStem(leaf) : leaf;
        auto occupied = OccupiedKeys(candidates, preview);
        output.reserve(std::min(options.maximumSuggestions, options.maximumSuffixSearch));
        for (size_t ordinal = 1;
             ordinal <= options.maximumSuffixSearch && output.size() < options.maximumSuggestions;
             ++ordinal)
        {
            std::wstring proposed = Compose(stem, extension, ordinal, options.maximumFilenameUnits);
            if (proposed.empty())
            {
                continue;
            }
            if (!FilenameRules::ValidateLeaf(proposed, options.maximumFilenameUnits).valid())
            {
                continue;
            }
            const auto targetPath = BatchPlanning::MakeTargetPath(candidate.sourcePath, proposed);
            const auto key = BatchPlanning::MakeComparisonKey(targetPath);
            if (!occupied.insert(key).second)
            {
                continue;
            }
            output.push_back({ selectedIndex, std::move(proposed), ordinal, true });
        }
        return output;
    }
}
