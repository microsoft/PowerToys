// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <cstdint>
#include <span>
#include <string>
#include <string_view>

namespace PowerRenameLib::PreviewExport
{
    enum class Format : uint8_t
    {
        Csv,
        Json,
    };

    enum class Status : uint8_t
    {
        Unchanged,
        Ready,
        InvalidName,
        TooLong,
        DestinationOccupied,
        NotSelected,
    };

    struct Row
    {
        std::wstring originalPath;
        std::wstring proposedName;
        Status status = Status::Unchanged;
        bool isFolder = false;
        bool selected = false;
    };

    struct Options
    {
        Format format = Format::Csv;
        bool writeUtf8Bom = true;
        bool protectSpreadsheetFormulas = true;
        size_t maxBytes = 16u * 1024u * 1024u;
    };

    // Writes only a *preview*, never a claim that a file rename completed.
    // No file IO is performed by this library. The caller must request an
    // explicit export destination and use a separate transactional writer.
    // Serializing into a temporary string keeps output unchanged on failure.
    [[nodiscard]] bool Serialize(std::span<const Row> rows,
                                 std::string& output,
                                 const Options& options = {});

    [[nodiscard]] bool AppendUtf8(std::wstring_view text,
                                  std::string& output,
                                  size_t maxBytes);

    [[nodiscard]] const char* StatusName(Status status) noexcept;
}
