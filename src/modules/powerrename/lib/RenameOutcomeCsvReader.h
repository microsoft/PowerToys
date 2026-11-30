// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once
#include "RenameOutcomeJournal.h"
#include <cstddef>
#include <string_view>
#include <vector>

namespace PowerRenameLib::OutcomeJournal
{
    enum class ParseError
    {
        None,
        TooLarge,
        InvalidHeader,
        InvalidCsv,
        InvalidUtf8,
        InvalidNumber,
        InvalidState,
        TooManyRows,
    };

    struct ParseResult
    {
        ParseError error = ParseError::None;
        size_t parsedRows = 0;
        size_t byteOffset = 0;
        [[nodiscard]] bool ok() const noexcept { return error == ParseError::None; }
    };

    // Read the journal schema written by Journal::ExportCsv. This is a data
    // parser only: it never replays renames or trusts the log as evidence that
    // an operation succeeded. CSV formula-escape apostrophes are preserved.
    // Output is unchanged if parsing fails at any point.
    [[nodiscard]] ParseResult ParseCsv(std::string_view text,
                                       std::vector<Entry>& output,
                                       size_t maximumRows = 200000);
}
