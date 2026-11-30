// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#include <windows.h>
#endif
#include "RenamePreviewFileWriter.h"

#include <algorithm>
#include <array>
#include <limits>
#include <string>
#include <string_view>

namespace PowerRenameLib::PreviewExport
{
    namespace
    {
        constexpr size_t MaximumExportSize = 16u * 1024u * 1024u;

#ifdef _WIN32
        class ScopedHandle
        {
        public:
            explicit ScopedHandle(HANDLE handle = INVALID_HANDLE_VALUE) noexcept :
                handle_(handle) {}

            ~ScopedHandle()
            {
                if (handle_ != INVALID_HANDLE_VALUE && handle_ != nullptr)
                {
                    CloseHandle(handle_);
                }
            }

            ScopedHandle(const ScopedHandle&) = delete;
            ScopedHandle& operator=(const ScopedHandle&) = delete;

            [[nodiscard]] bool valid() const noexcept
            {
                return handle_ != INVALID_HANDLE_VALUE && handle_ != nullptr;
            }

            [[nodiscard]] HANDLE get() const noexcept { return handle_; }

        private:
            HANDLE handle_;
        };

        class TemporaryFile
        {
        public:
            explicit TemporaryFile(std::wstring path) : path_(std::move(path)) {}
            TemporaryFile(const TemporaryFile&) = delete;
            TemporaryFile& operator=(const TemporaryFile&) = delete;

            ~TemporaryFile()
            {
                if (!path_.empty() && !committed_)
                {
                    DeleteFileW(path_.c_str());
                }
            }

            [[nodiscard]] const std::wstring& path() const noexcept { return path_; }
            void committed() noexcept { committed_ = true; }

        private:
            std::wstring path_;
            bool committed_ = false;
        };

        [[nodiscard]] bool WriteAll(HANDLE handle, std::string_view bytes) noexcept
        {
            size_t offset = 0;
            while (offset < bytes.size())
            {
                const auto count = static_cast<DWORD>(std::min<size_t>(64u * 1024u, bytes.size() - offset));
                DWORD written = 0;
                if (!WriteFile(handle, bytes.data() + offset, count, &written, nullptr) || written == 0)
                {
                    return false;
                }
                offset += written;
            }
            return true;
        }
#endif
    }

    std::wstring ParentDirectory(std::wstring_view path)
    {
        if (path.empty() || path.find(L'\0') != std::wstring_view::npos ||
            path.back() == L'\\' || path.back() == L'/')
        {
            return {};
        }
        const size_t separator = path.find_last_of(L"\\/");
        if (separator == std::wstring_view::npos || separator == 0)
        {
            return {};
        }
        const auto asciiLetter = [](wchar_t ch) noexcept {
            return (ch >= L'A' && ch <= L'Z') || (ch >= L'a' && ch <= L'z');
        };
        const bool driveRoot = separator == 2 && path.size() > 3 &&
                               path[1] == L':' && asciiLetter(path[0]);
        const bool deviceDriveRoot = separator == 6 && path.size() > 7 &&
                                     path[0] == L'\\' && path[1] == L'\\' &&
                                     (path[2] == L'?' || path[2] == L'.') &&
                                     path[3] == L'\\' && path[5] == L':' &&
                                     asciiLetter(path[4]);
        return std::wstring(path.substr(0, separator + ((driveRoot || deviceDriveRoot) ? 1 : 0)));
    }

    WriteResult WriteToSelectedPath(std::wstring_view path,
                                    std::string_view content) noexcept
    {
        if (path.empty() || path.find(L'\0') != std::wstring_view::npos)
        {
            return WriteResult::InvalidDestination;
        }
        if (content.size() > MaximumExportSize)
        {
            return WriteResult::TooLarge;
        }
#ifndef _WIN32
        // The native utility is Windows-only. Portable tests exercise the
        // serializer; no Linux filesystem side-effects are permitted here.
        return WriteResult::CannotCreateTemporaryFile;
#else
        try
        {
            const std::wstring outputPath(path);
            const std::wstring parentDirectory = ParentDirectory(path);
            if (parentDirectory.empty())
            {
                return WriteResult::InvalidDestination;
            }
            std::array<wchar_t, MAX_PATH> temporaryName{};
            if (!GetTempFileNameW(parentDirectory.c_str(), L"PTX", 0, temporaryName.data()))
            {
                return WriteResult::CannotCreateTemporaryFile;
            }

            TemporaryFile temporary(temporaryName.data());
            {
                ScopedHandle handle(CreateFileW(temporary.path().c_str(), GENERIC_WRITE, 0,
                                                    nullptr, TRUNCATE_EXISTING,
                                                    FILE_ATTRIBUTE_NORMAL, nullptr));
                if (!handle.valid())
                {
                    return WriteResult::CannotCreateTemporaryFile;
                }
                if (!WriteAll(handle.get(), content) || !FlushFileBuffers(handle.get()))
                {
                    return WriteResult::CannotWrite;
                }
            }

            // The Save dialog already showed the overwrite prompt, so only
            // its explicitly selected destination may be replaced.
            if (!MoveFileExW(temporary.path().c_str(), outputPath.c_str(),
                             MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            {
                return WriteResult::CannotCommit;
            }
            temporary.committed();
            return WriteResult::Success;
        }
        catch (...)
        {
            return WriteResult::CannotCreateTemporaryFile;
        }
#endif
    }
}
