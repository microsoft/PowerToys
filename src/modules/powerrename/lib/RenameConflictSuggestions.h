// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include "RenameBatchPlanner.h"
#include <cstddef>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib::ConflictSuggestions
{
    struct Suggestion
    {
        size_t candidateIndex = 0;
        std::wstring name;
        size_t examinedSuffixes = 0;
        bool availableInPreview = false;
    };

    struct Options
    {
        size_t maximumFilenameUnits = 255;
        size_t maximumSuffixSearch = 2048;
        size_t maximumSuggestions = 10;
        bool preserveExtension = true;
    };

    [[nodiscard]] std::wstring_view NameStem(std::wstring_view leaf) noexcept;
    [[nodiscard]] std::wstring_view NameExtension(std::wstring_view leaf) noexcept;

    // Enumerate suggestions for *display only*. The actual filesystem could
    // contain names absent from the PowerRename selection, including hidden
    // items and files created after this preview. Never automatically apply.
    [[nodiscard]] std::vector<Suggestion> Suggest(
        std::span<const BatchPlanning::Candidate> candidates,
        const BatchPlanning::Result& preview,
        size_t selectedIndex,
        const Options& options = {});
}
