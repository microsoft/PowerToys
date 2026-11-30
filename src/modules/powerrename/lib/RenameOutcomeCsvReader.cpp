// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenameOutcomeCsvReader.h"
#include <array>
#include <charconv>
#include <climits>
#include <cstdint>
#include <limits>
#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib::OutcomeJournal
{
    namespace
    {
        constexpr size_t MaximumFileBytes = 16u * 1024u * 1024u;
        constexpr size_t MaximumFieldBytes = 131072;
        constexpr std::string_view ExpectedHeader =
            "\"Token\",\"Preview row\",\"Original path\",\"Proposed path\",\"Observed path\",\"Outcome\",\"Native error\"";

        bool ReadRow(std::string_view text, size_t& at,
                     std::vector<std::string>& fields)
        {
            fields.clear();
            if (at >= text.size()) return false;
            while (true)
            {
                if (at >= text.size() || text[at] != '"')
                {
                    // The journal format quotes every text field and keeps
                    // token, row index, and native error as bare numerals.
                    if (fields.size() != 0 && fields.size() != 1 && fields.size() != 6)
                    {
                        return false;
                    }
                    const size_t start = at;
                    while (at < text.size() && text[at] != ',' &&
                           text[at] != '\r' && text[at] != '\n') ++at;
                    if (at == start || at - start > MaximumFieldBytes) return false;
                    fields.emplace_back(text.substr(start, at - start));
                }
                else
                {
                    if (fields.size() == 0 || fields.size() == 1 || fields.size() == 6)
                    {
                        return false;
                    }
                    ++at;
                    std::string value;
                    bool closed = false;
                    while (at < text.size())
                    {
                        const char ch = text[at++];
                        if (ch == '"')
                        {
                            if (at < text.size() && text[at] == '"')
                            {
                                value.push_back('"');
                                ++at;
                            }
                            else
                            {
                                closed = true;
                                break;
                            }
                        }
                        else value.push_back(ch);
                        if (value.size() > MaximumFieldBytes) return false;
                    }
                    if (!closed) return false;
                    fields.push_back(std::move(value));
                    if (at < text.size() && text[at] != ',' &&
                        text[at] != '\r' && text[at] != '\n') return false;
                }

                if (at < text.size() && text[at] == ',')
                {
                    ++at;
                    if (at >= text.size()) return false;
                    continue;
                }
                if (at < text.size())
                {
                    if (text[at] == '\r')
                    {
                        ++at;
                        if (at >= text.size() || text[at++] != '\n') return false;
                    }
                    else if (text[at] == '\n')
                    {
                        ++at;
                    }
                    else return false;
                }
                return true;
            }
        }

        bool ReadNumber(std::string_view value, uint64_t& output)
        {
            if (value.empty() || value.size() > 20) return false;
            uint64_t candidate = 0;
            const auto* start = value.data();
            const auto result = std::from_chars(start, start + value.size(), candidate);
            if (result.ec != std::errc{} || result.ptr != start + value.size()) return false;
            output = candidate;
            return true;
        }

        bool DecodeUtf8(std::string_view text, std::wstring& output)
        {
            std::wstring candidate;
            candidate.reserve(text.size());
            for (size_t i = 0; i < text.size();)
            {
                const uint8_t first = static_cast<uint8_t>(text[i++]);
                uint32_t value = 0;
                int continuation = 0;
                if (first < 0x80) value = first;
                else if (first >= 0xC2 && first <= 0xDF) { value = first & 0x1Fu; continuation = 1; }
                else if (first >= 0xE0 && first <= 0xEF) { value = first & 0x0Fu; continuation = 2; }
                else if (first >= 0xF0 && first <= 0xF4) { value = first & 0x07u; continuation = 3; }
                else return false;
                if (continuation > 0 && i + continuation > text.size()) return false;
                for (int j = 0; j < continuation; ++j)
                {
                    const uint8_t ch = static_cast<uint8_t>(text[i++]);
                    if ((ch & 0xC0u) != 0x80u) return false;
                    value = (value << 6) | (ch & 0x3Fu);
                }
                if ((continuation == 1 && value < 0x80) ||
                    (continuation == 2 && value < 0x800) ||
                    (continuation == 3 && value < 0x10000) ||
                    value == 0 || (value >= 0xD800 && value <= 0xDFFF) ||
                    value > 0x10FFFF) return false;
#if WCHAR_MAX <= 0xFFFF
                if (value > 0xFFFF)
                {
                    value -= 0x10000;
                    candidate.push_back(static_cast<wchar_t>(0xD800u + (value >> 10)));
                    candidate.push_back(static_cast<wchar_t>(0xDC00u + (value & 0x3FFu)));
                }
                else candidate.push_back(static_cast<wchar_t>(value));
#else
                candidate.push_back(static_cast<wchar_t>(value));
#endif
            }
            output.swap(candidate);
            return true;
        }

        bool ReadState(std::string_view name, State& status)
        {
            for (State candidate : { State::Pending, State::Succeeded,
                                     State::Failed, State::Cancelled })
            {
                if (name == StateName(candidate))
                {
                    status = candidate;
                    return true;
                }
            }
            return false;
        }
    }

    ParseResult ParseCsv(std::string_view text,
                         std::vector<Entry>& output,
                         size_t maximumRows)
    {
        if (text.size() > MaximumFileBytes) return { ParseError::TooLarge, 0, 0 };
        if (text.starts_with("\xEF\xBB\xBF")) text.remove_prefix(3);
        const size_t firstBreak = text.find("\r\n");
        if (firstBreak == std::string_view::npos || text.substr(0, firstBreak) != ExpectedHeader)
        {
            return { ParseError::InvalidHeader, 0, 0 };
        }

        size_t at = firstBreak + 2;
        std::vector<Entry> candidate;
        std::vector<std::string> fields;
        uint64_t lastToken = 0;
        while (at < text.size())
        {
            if (candidate.size() >= maximumRows)
            {
                return { ParseError::TooManyRows, candidate.size(), at };
            }
            const size_t recordStart = at;
            if (!ReadRow(text, at, fields) || fields.size() != 7)
            {
                return { ParseError::InvalidCsv, candidate.size(), recordStart };
            }

            uint64_t id = 0, index = 0, error = 0;
            if (!ReadNumber(fields[0], id) || !ReadNumber(fields[1], index) ||
                !ReadNumber(fields[6], error) || id <= lastToken ||
                index > static_cast<uint64_t>(std::numeric_limits<size_t>::max()) ||
                error > UINT32_MAX)
            {
                return { ParseError::InvalidNumber, candidate.size(), recordStart };
            }
            Entry entry;
            entry.id = id;
            entry.previewIndex = static_cast<size_t>(index);
            entry.error = static_cast<uint32_t>(error);
            if (!ReadState(fields[5], entry.state) ||
                (entry.state == State::Succeeded && fields[4].empty()))
            {
                return { ParseError::InvalidState, candidate.size(), recordStart };
            }
            if (!DecodeUtf8(fields[2], entry.originalPath) ||
                !DecodeUtf8(fields[3], entry.proposedPath) ||
                !DecodeUtf8(fields[4], entry.observedPath))
            {
                return { ParseError::InvalidUtf8, candidate.size(), recordStart };
            }
            if (entry.originalPath.empty() || entry.proposedPath.empty())
            {
                return { ParseError::InvalidCsv, candidate.size(), recordStart };
            }
            candidate.push_back(std::move(entry));
            lastToken = id;
        }
        output.swap(candidate);
        return { ParseError::None, output.size(), at };
    }
}
