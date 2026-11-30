// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once
#include <cstddef>
#include <cstdint>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib::OutcomeJournal
{
    enum class State : uint8_t
    {
        Pending,
        Succeeded,
        Failed,
        Cancelled,
    };

    struct Entry
    {
        uint64_t id = 0;
        size_t previewIndex = 0;
        std::wstring originalPath;
        std::wstring proposedPath;
        std::wstring observedPath;
        State state = State::Pending;
        uint32_t error = 0;
    };

    struct Summary
    {
        size_t started = 0;
        size_t pending = 0;
        size_t succeeded = 0;
        size_t failed = 0;
        size_t cancelled = 0;
    };

    // This journal is inert until a caller explicitly records a completed
    // native operation. An item cannot become Succeeded by merely appearing
    // in PowerRename's preview or being added to an IFileOperation queue.
    class Journal
    {
    public:
        explicit Journal(size_t maximumEntries = 200000) noexcept;
        [[nodiscard]] uint64_t Begin(size_t previewIndex,
                                     std::wstring_view original,
                                     std::wstring_view proposed);
        [[nodiscard]] bool Finish(uint64_t token, bool success,
                                  std::wstring_view observedPath,
                                  uint32_t nativeError = 0);
        [[nodiscard]] bool Cancel(uint64_t token);
        [[nodiscard]] Summary GetSummary() const noexcept;
        [[nodiscard]] const std::vector<Entry>& Entries() const noexcept;
        [[nodiscard]] bool AllResolved() const noexcept;
        [[nodiscard]] bool ExportCsv(std::string& output, size_t byteLimit = 16u * 1024u * 1024u) const;
        [[nodiscard]] bool ExportJson(std::string& output, size_t byteLimit = 16u * 1024u * 1024u) const;

    private:
        std::vector<Entry> entries_;
        size_t maximumEntries_;
        uint64_t nextId_ = 1;
    };

    [[nodiscard]] std::string_view StateName(State state) noexcept;
}
