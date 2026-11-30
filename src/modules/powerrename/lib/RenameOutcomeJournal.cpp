// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenameOutcomeJournal.h"
#include "RenamePreviewExport.h"

#include <algorithm>
#include <limits>
#include <string>
#include <string_view>
#include <utility>

namespace PowerRenameLib::OutcomeJournal
{
    namespace
    {
        constexpr size_t MaximumNameUnits = 32768;

        bool Add(std::string_view chunk, std::string& out, size_t limit)
        {
            if (chunk.size() > limit || out.size() > limit - chunk.size()) return false;
            out.append(chunk);
            return true;
        }

        bool IsFormula(std::wstring_view value)
        {
            for (wchar_t ch : value)
            {
                if (ch == L' ' || ch == L'\t' || ch == L'\r' || ch == L'\n') continue;
                return ch == L'=' || ch == L'+' || ch == L'-' || ch == L'@';
            }
            return false;
        }

        bool JsonField(std::wstring_view value, std::string& out, size_t limit)
        {
            if (value.size() > MaximumNameUnits || !Add("\"", out, limit)) return false;
            std::string utf8;
            if (!PowerRenameLib::PreviewExport::AppendUtf8(value, utf8, limit)) return false;
            constexpr char hex[] = "0123456789ABCDEF";
            for (unsigned char ch : utf8)
            {
                if (ch == '"' || ch == '\\')
                {
                    char escaped[2] = { '\\', static_cast<char>(ch) };
                    if (!Add(std::string_view(escaped, 2), out, limit)) return false;
                }
                else if (ch < 32)
                {
                    char escaped[6] = { '\\', 'u', '0', '0', hex[ch >> 4], hex[ch & 0x0Fu] };
                    if (!Add(std::string_view(escaped, 6), out, limit)) return false;
                }
                else
                {
                    const char byte = static_cast<char>(ch);
                    if (!Add(std::string_view(&byte, 1), out, limit)) return false;
                }
            }
            return Add("\"", out, limit);
        }

        bool CsvField(std::wstring_view value, std::string& out, size_t limit)
        {
            if (value.size() > MaximumNameUnits || !Add("\"", out, limit)) return false;
            if (IsFormula(value) && !Add("'", out, limit)) return false;
            std::string utf8;
            if (!PowerRenameLib::PreviewExport::AppendUtf8(value, utf8, limit)) return false;
            for (char c : utf8)
            {
                if (c == '"' && !Add("\"", out, limit)) return false;
                if (!Add(std::string_view(&c, 1), out, limit)) return false;
            }
            return Add("\"", out, limit);
        }
    }

    std::string_view StateName(State state) noexcept
    {
        switch (state)
        {
        case State::Pending: return "Pending";
        case State::Succeeded: return "Succeeded";
        case State::Failed: return "Failed";
        case State::Cancelled: return "Cancelled";
        }
        return "Unknown";
    }

    Journal::Journal(size_t maximumEntries) noexcept :
        maximumEntries_(std::min(maximumEntries, size_t{ 200000 }))
    {
    }

    uint64_t Journal::Begin(size_t previewIndex,
                             std::wstring_view original,
                             std::wstring_view proposed)
    {
        if (entries_.size() >= maximumEntries_ || nextId_ == 0 ||
            original.empty() || proposed.empty() ||
            original.size() > MaximumNameUnits || proposed.size() > MaximumNameUnits ||
            original.find(L'\0') != std::wstring_view::npos ||
            proposed.find(L'\0') != std::wstring_view::npos)
        {
            return 0;
        }
        const uint64_t token = nextId_++;
        entries_.push_back({ token, previewIndex, std::wstring(original),
                             std::wstring(proposed), {}, State::Pending, 0 });
        return token;
    }

    bool Journal::Finish(uint64_t token, bool success,
                         std::wstring_view observedPath,
                         uint32_t nativeError)
    {
        if (token == 0 || observedPath.size() > MaximumNameUnits ||
            observedPath.find(L'\0') != std::wstring_view::npos)
        {
            return false;
        }
        const auto found = std::find_if(entries_.begin(), entries_.end(),
                                        [&](const Entry& entry) { return entry.id == token; });
        if (found == entries_.end() || found->state != State::Pending ||
            (success && observedPath.empty()))
        {
            return false;
        }
        found->observedPath = std::wstring(observedPath);
        found->state = success ? State::Succeeded : State::Failed;
        found->error = success ? 0 : nativeError;
        return true;
    }

    bool Journal::Cancel(uint64_t token)
    {
        if (token == 0) return false;
        const auto found = std::find_if(entries_.begin(), entries_.end(),
                                        [&](const Entry& entry) { return entry.id == token; });
        if (found == entries_.end() || found->state != State::Pending) return false;
        found->state = State::Cancelled;
        return true;
    }

    Summary Journal::GetSummary() const noexcept
    {
        Summary summary;
        summary.started = entries_.size();
        for (const auto& entry : entries_)
        {
            switch (entry.state)
            {
            case State::Pending: ++summary.pending; break;
            case State::Succeeded: ++summary.succeeded; break;
            case State::Failed: ++summary.failed; break;
            case State::Cancelled: ++summary.cancelled; break;
            }
        }
        return summary;
    }

    const std::vector<Entry>& Journal::Entries() const noexcept
    {
        return entries_;
    }

    bool Journal::AllResolved() const noexcept
    {
        return GetSummary().pending == 0;
    }

    bool Journal::ExportCsv(std::string& output, size_t byteLimit) const
    {
        // Explicitly separate actual outcomes from mere preview proposals.
        // Transactional output is essential if a Unicode scalar or size
        // validation fails late in a long journal.
        if (byteLimit == 0) return false;
        std::string candidate = "\xEF\xBB\xBF";
        if (!Add("\"Token\",\"Preview row\",\"Original path\",\"Proposed path\",\"Observed path\",\"Outcome\",\"Native error\"\r\n",
                 candidate, byteLimit)) return false;
        for (const Entry& entry : entries_)
        {
            if (!Add(std::to_string(entry.id) + "," + std::to_string(entry.previewIndex) + ",", candidate, byteLimit) ||
                !CsvField(entry.originalPath, candidate, byteLimit) || !Add(",", candidate, byteLimit) ||
                !CsvField(entry.proposedPath, candidate, byteLimit) || !Add(",", candidate, byteLimit) ||
                !CsvField(entry.observedPath, candidate, byteLimit) || !Add(",", candidate, byteLimit) ||
                !Add("\"", candidate, byteLimit) ||
                !Add(StateName(entry.state), candidate, byteLimit) ||
                !Add("\"," + std::to_string(entry.error) + "\r\n", candidate, byteLimit))
            {
                return false;
            }
        }
        output.swap(candidate);
        return true;
    }
    bool Journal::ExportJson(std::string& output, size_t byteLimit) const
    {
        // JSON contains observed results and is never a list of commands to
        // execute. Do not report a queued rename as an actual success.
        if (byteLimit == 0) return false;
        std::string candidate;
        if (!Add("{\n  \"schemaVersion\": 1,\n  \"kind\": \"PowerRenameOperationJournal\",\n  \"entries\": [",
                 candidate, byteLimit)) return false;
        for (size_t i = 0; i < entries_.size(); ++i)
        {
            const Entry& entry = entries_[i];
            if (!Add(i == 0 ? "\n    {\"token\": " : ",\n    {\"token\": ", candidate, byteLimit) ||
                !Add(std::to_string(entry.id), candidate, byteLimit) ||
                !Add(", \"previewIndex\": ", candidate, byteLimit) ||
                !Add(std::to_string(entry.previewIndex), candidate, byteLimit) ||
                !Add(", \"originalPath\": ", candidate, byteLimit) ||
                !JsonField(entry.originalPath, candidate, byteLimit) ||
                !Add(", \"proposedPath\": ", candidate, byteLimit) ||
                !JsonField(entry.proposedPath, candidate, byteLimit) ||
                !Add(", \"observedPath\": ", candidate, byteLimit) ||
                !JsonField(entry.observedPath, candidate, byteLimit) ||
                !Add(", \"outcome\": \"", candidate, byteLimit) ||
                !Add(StateName(entry.state), candidate, byteLimit) ||
                !Add("\", \"nativeError\": ", candidate, byteLimit) ||
                !Add(std::to_string(entry.error), candidate, byteLimit) ||
                !Add("}", candidate, byteLimit))
            {
                return false;
            }
        }
        if (!Add("\n  ]\n}\n", candidate, byteLimit)) return false;
        output.swap(candidate);
        return true;
    }

}
