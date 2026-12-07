// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <cstdio>
#include <cwchar>
#include <filesystem>
#include <string_view>

namespace ReportSettingsCopy
{
    inline void CopyAllowListedRegularFile(
        const std::filesystem::path& srcFile,
        const std::filesystem::path& dstFile)
    {
        std::error_code ec;
        const auto status = std::filesystem::symlink_status(srcFile, ec);
        if (ec || status.type() != std::filesystem::file_type::regular)
        {
            return;
        }

        std::filesystem::copy_file(srcFile, dstFile, std::filesystem::copy_options::overwrite_existing, ec);
        if (ec)
        {
            wprintf_s(L"Failed to copy %s. Error code: %d\n", srcFile.c_str(), ec.value());
        }
    }

    inline void CopyAllowListedLogSubtree(
        const std::filesystem::path& srcDir,
        const std::filesystem::path& dstDir,
        std::wstring_view parentSegment,
        std::wstring_view logsSegment)
    {
        std::error_code ec;
        const auto parentSrc = srcDir / parentSegment;
        if (std::filesystem::symlink_status(parentSrc, ec).type() != std::filesystem::file_type::directory || ec)
        {
            return;
        }

        const auto logsSrc = parentSrc / logsSegment;
        if (std::filesystem::symlink_status(logsSrc, ec).type() != std::filesystem::file_type::directory || ec)
        {
            return;
        }

        const auto logsDst = dstDir / parentSegment / logsSegment;
        std::filesystem::create_directories(logsDst, ec);
        if (ec)
        {
            wprintf_s(L"Failed to create %s. Error code: %d\n", logsDst.c_str(), ec.value());
            return;
        }

        std::filesystem::recursive_directory_iterator it(logsSrc, std::filesystem::directory_options::skip_permission_denied, ec);
        std::filesystem::recursive_directory_iterator end;
        while (!ec && it != end)
        {
            std::error_code entryEc;
            const auto entryStatus = std::filesystem::symlink_status(it->path(), entryEc);
            if (!entryEc && entryStatus.type() == std::filesystem::file_type::symlink)
            {
                it.disable_recursion_pending();
            }
            else if (!entryEc && entryStatus.type() == std::filesystem::file_type::regular)
            {
                const auto relative = std::filesystem::relative(it->path(), logsSrc, entryEc);
                if (!entryEc && !relative.empty())
                {
                    const auto target = logsDst / relative;
                    std::filesystem::create_directories(target.parent_path(), entryEc);
                    if (!entryEc)
                    {
                        std::filesystem::copy_file(it->path(), target, std::filesystem::copy_options::overwrite_existing, entryEc);
                    }

                    if (entryEc)
                    {
                        wprintf_s(L"Failed to copy %s. Error code: %d\n", it->path().c_str(), entryEc.value());
                    }
                }
            }

            it.increment(ec);
        }
    }

    inline void CopyTextExpanderDirectory(
        const std::filesystem::path& srcDir,
        const std::filesystem::path& dstDir)
    {
        std::error_code ec;
        if (std::filesystem::symlink_status(srcDir, ec).type() != std::filesystem::file_type::directory || ec)
        {
            return;
        }

        std::filesystem::create_directory(dstDir, srcDir, ec);
        if (ec)
        {
            wprintf_s(L"Failed to create %s. Error code: %d\n", dstDir.c_str(), ec.value());
            return;
        }

        // Allow-list only non-snippet diagnostics, settings (redacted later), and log subtrees so
        // snippets.json, .backup-*/.tmp-* artifacts, custom-named snippet files, and settings.json.lock
        // are never copied or able to fail bug report collection.
        CopyAllowListedRegularFile(srcDir / L"settings.json", dstDir / L"settings.json");
        CopyAllowListedRegularFile(srcDir / L"diagnostics.txt", dstDir / L"diagnostics.txt");
        CopyAllowListedLogSubtree(srcDir, dstDir, L"Editor", L"Logs");
        CopyAllowListedLogSubtree(srcDir, dstDir, L"ModuleInterface", L"Logs");
    }

    inline void Copy(
        const std::filesystem::path& settingsRoot,
        const std::filesystem::path& reportDir)
    {
        std::filesystem::create_directory(reportDir, settingsRoot);
        for (const auto& entry : std::filesystem::directory_iterator(settingsRoot))
        {
            const auto filename = entry.path().filename();
            // Runner holds this synchronization file exclusively for its entire lifetime.
            if (_wcsicmp(filename.c_str(), L"settings.json.cli-lock") == 0)
            {
                continue;
            }

            std::error_code ec;
            if (_wcsicmp(filename.c_str(), L"TextExpander") == 0 && entry.is_directory(ec) && !ec)
            {
                CopyTextExpanderDirectory(entry.path(), reportDir / L"TextExpander");
                continue;
            }

            std::filesystem::copy(entry.path(), reportDir / filename, std::filesystem::copy_options::recursive);
        }
    }
}
