// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif

#include "RenamePreviewExport.h"

#include <array>
#include <climits>
#include <limits>
#include <string>
#include <string_view>
#include <utility>

namespace PowerRenameLib::PreviewExport
{
    namespace
    {
        constexpr size_t MaxRows = 200000;
        constexpr size_t MaxColumnUnits = 32768;
        constexpr std::string_view Utf8Bom = "\xEF\xBB\xBF";

        bool Add(std::string_view text, std::string& output, size_t cap)
        {
            if (text.size() > cap || output.size() > cap - text.size())
            {
                return false;
            }
            output.append(text);
            return true;
        }

        bool AddCodepoint(uint32_t codepoint, std::string& output, size_t cap)
        {
            if (codepoint > 0x10FFFF || (codepoint >= 0xD800 && codepoint <= 0xDFFF))
            {
                return false;
            }

            std::array<char, 4> bytes{};
            size_t length = 0;
            if (codepoint <= 0x7F)
            {
                bytes[0] = static_cast<char>(codepoint);
                length = 1;
            }
            else if (codepoint <= 0x7FF)
            {
                bytes[0] = static_cast<char>(0xC0 | (codepoint >> 6));
                bytes[1] = static_cast<char>(0x80 | (codepoint & 0x3F));
                length = 2;
            }
            else if (codepoint <= 0xFFFF)
            {
                bytes[0] = static_cast<char>(0xE0 | (codepoint >> 12));
                bytes[1] = static_cast<char>(0x80 | ((codepoint >> 6) & 0x3F));
                bytes[2] = static_cast<char>(0x80 | (codepoint & 0x3F));
                length = 3;
            }
            else
            {
                bytes[0] = static_cast<char>(0xF0 | (codepoint >> 18));
                bytes[1] = static_cast<char>(0x80 | ((codepoint >> 12) & 0x3F));
                bytes[2] = static_cast<char>(0x80 | ((codepoint >> 6) & 0x3F));
                bytes[3] = static_cast<char>(0x80 | (codepoint & 0x3F));
                length = 4;
            }

            return Add(std::string_view(bytes.data(), length), output, cap);
        }

        bool IsSpreadsheetFormula(std::wstring_view value)
        {
            // Excel and other spreadsheet applications may evaluate formulas
            // even when fields are quoted. Ignore benign leading whitespace,
            // including tabs and line breaks, before checking the trigger.
            for (wchar_t ch : value)
            {
                if (ch == L' ' || ch == L'\t' || ch == L'\r' || ch == L'\n')
                {
                    continue;
                }

                return ch == L'=' || ch == L'+' || ch == L'-' || ch == L'@';
            }

            return false;
        }

        bool AddCsvField(std::wstring_view text,
                         std::string& output,
                         const Options& options)
        {
            if (text.size() > MaxColumnUnits || !Add("\"", output, options.maxBytes))
            {
                return false;
            }

            if (options.protectSpreadsheetFormulas && IsSpreadsheetFormula(text) &&
                !Add("'", output, options.maxBytes))
            {
                return false;
            }

            // Convert the entire field first so UTF-16 surrogate pairs stay
            // together across the CSV-quote escaping pass.
            std::string converted;
            if (!AppendUtf8(text, converted, options.maxBytes))
            {
                return false;
            }
            for (char ch : converted)
            {
                if (ch == '"' && !Add("\"", output, options.maxBytes))
                {
                    return false;
                }
                if (!Add(std::string_view(&ch, 1), output, options.maxBytes))
                {
                    return false;
                }
            }

            return Add("\"", output, options.maxBytes);
        }

        bool AddJsonField(std::wstring_view text,
                          std::string& output,
                          size_t cap)
        {
            if (text.size() > MaxColumnUnits || !Add("\"", output, cap))
            {
                return false;
            }

            std::string converted;
            if (!AppendUtf8(text, converted, cap))
            {
                return false;
            }

            constexpr char Hex[] = "0123456789ABCDEF";
            for (unsigned char ch : converted)
            {
                if (ch == '"' || ch == '\\')
                {
                    const char pair[2] = { '\\', static_cast<char>(ch) };
                    if (!Add(std::string_view(pair, 2), output, cap))
                    {
                        return false;
                    }
                }
                else if (ch < 0x20)
                {
                    const char unicode[] = { '\\', 'u', '0', '0', Hex[ch >> 4], Hex[ch & 0x0F] };
                    if (!Add(std::string_view(unicode, sizeof(unicode)), output, cap))
                    {
                        return false;
                    }
                }
                else if (!Add(std::string_view(reinterpret_cast<const char*>(&ch), 1), output, cap))
                {
                    return false;
                }
            }

            return Add("\"", output, cap);
        }

        bool SerializeCsv(std::span<const Row> rows,
                          std::string& output,
                          const Options& options)
        {
            if (options.writeUtf8Bom && !Add(Utf8Bom, output, options.maxBytes))
            {
                return false;
            }

            if (!Add("\"Original path\",\"Proposed name\",\"Status\",\"Selected\",\"Type\"\r\n",
                     output, options.maxBytes))
            {
                return false;
            }

            for (const Row& row : rows)
            {
                if (!AddCsvField(row.originalPath, output, options) ||
                    !Add(",", output, options.maxBytes) ||
                    !AddCsvField(row.proposedName, output, options) ||
                    !Add(",\"", output, options.maxBytes) ||
                    !Add(StatusName(row.status), output, options.maxBytes) ||
                    !Add("\",\"", output, options.maxBytes) ||
                    !Add(row.selected ? "Yes" : "No", output, options.maxBytes) ||
                    !Add("\",\"", output, options.maxBytes) ||
                    !Add(row.isFolder ? "Folder" : "File", output, options.maxBytes) ||
                    !Add("\"\r\n", output, options.maxBytes))
                {
                    return false;
                }
            }

            return true;
        }

        bool SerializeJson(std::span<const Row> rows,
                           std::string& output,
                           const Options& options)
        {
            if (!Add("{\n  \"schemaVersion\": 1,\n  \"kind\": \"PowerRenamePreview\",\n  \"rows\": [",
                     output, options.maxBytes))
            {
                return false;
            }

            for (size_t i = 0; i < rows.size(); ++i)
            {
                const Row& row = rows[i];
                if (!Add(i ? ",\n    {\"originalPath\": " : "\n    {\"originalPath\": ",
                         output, options.maxBytes) ||
                    !AddJsonField(row.originalPath, output, options.maxBytes) ||
                    !Add(", \"proposedName\": ", output, options.maxBytes) ||
                    !AddJsonField(row.proposedName, output, options.maxBytes) ||
                    !Add(", \"status\": \"", output, options.maxBytes) ||
                    !Add(StatusName(row.status), output, options.maxBytes) ||
                    !Add("\", \"selected\": ", output, options.maxBytes) ||
                    !Add(row.selected ? "true" : "false", output, options.maxBytes) ||
                    !Add(", \"isFolder\": ", output, options.maxBytes) ||
                    !Add(row.isFolder ? "true" : "false", output, options.maxBytes) ||
                    !Add("}", output, options.maxBytes))
                {
                    return false;
                }
            }

            return Add("\n  ]\n}\n", output, options.maxBytes);
        }
    }

    const char* StatusName(Status status) noexcept
    {
        switch (status)
        {
        case Status::Unchanged: return "Unchanged";
        case Status::Ready: return "Ready";
        case Status::InvalidName: return "Invalid name";
        case Status::TooLong: return "Path too long";
        case Status::DestinationOccupied: return "Destination occupied";
        case Status::NotSelected: return "Not selected";
        }
        return "Unknown";
    }

    bool AppendUtf8(std::wstring_view text, std::string& output, size_t maxBytes)
    {
        if (output.size() > maxBytes)
        {
            return false;
        }

        // Preserve the destination if a later scalar fails validation or
        // encoding. This API is also used independently of Serialize().
        std::string candidate = output;

        // Decode the wide input into Unicode scalars. On PowerToys Windows,
        // wchar_t is UTF-16; the portable harness uses UTF-32 wchar_t.
        for (size_t i = 0; i < text.size(); ++i)
        {
            uint32_t scalar = static_cast<uint32_t>(text[i]);
#if WCHAR_MAX <= 0xFFFF
            if (scalar >= 0xD800 && scalar <= 0xDBFF)
            {
                if (i + 1 == text.size())
                {
                    return false;
                }
                const uint32_t low = static_cast<uint32_t>(text[++i]);
                if (low < 0xDC00 || low > 0xDFFF)
                {
                    return false;
                }
                scalar = 0x10000u + ((scalar - 0xD800u) << 10) + (low - 0xDC00u);
            }
            else if (scalar >= 0xDC00 && scalar <= 0xDFFF)
            {
                return false;
            }
#endif
            if (!AddCodepoint(scalar, candidate, maxBytes))
            {
                return false;
            }
        }
        output.swap(candidate);
        return true;
    }

    bool Serialize(std::span<const Row> rows,
                   std::string& output,
                   const Options& options)
    {
        if (rows.size() > MaxRows || options.maxBytes == 0)
        {
            return false;
        }

        std::string candidate;
        const bool success = options.format == Format::Csv ?
                                 SerializeCsv(rows, candidate, options) :
                                 options.format == Format::Json ?
                                     SerializeJson(rows, candidate, options) : false;

        if (!success)
        {
            return false;
        }

        output.swap(candidate);
        return true;
    }
}
