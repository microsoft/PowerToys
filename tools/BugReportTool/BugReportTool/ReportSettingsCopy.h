// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <cstddef>
#include <cwchar>
#include <filesystem>
#include <string_view>

namespace ReportSettingsCopy
{
    namespace details
    {
        inline bool IsQuickAccentSnapshot(const std::filesystem::path& filename)
        {
            constexpr std::wstring_view prefix = L"UsageInfo.json.";
            constexpr std::wstring_view suffix = L".tmp";
            constexpr std::size_t guidLength = 32;
            const auto& name = filename.native();
            return name.size() == prefix.size() + guidLength + suffix.size() &&
                   _wcsnicmp(name.c_str(), prefix.data(), prefix.size()) == 0 &&
                   _wcsicmp(name.c_str() + prefix.size() + guidLength, suffix.data()) == 0 &&
                   std::wstring_view{ name }.substr(prefix.size(), guidLength).find_first_not_of(L"0123456789abcdefABCDEF") == std::wstring_view::npos;
        }
    }

    inline void Copy(const std::filesystem::path& settingsRoot, const std::filesystem::path& reportDirectory)
    {
        namespace fs = std::filesystem;
        fs::create_directory(reportDirectory, settingsRoot);
        for (const auto& entry : fs::directory_iterator(settingsRoot))
        {
            const auto filename = entry.path().filename();
            // Runner holds this synchronization file exclusively for its entire lifetime.
            if (_wcsicmp(filename.c_str(), L"settings.json.cli-lock") == 0)
            {
                continue;
            }

            const auto destination = reportDirectory / filename;
            if (_wcsicmp(filename.c_str(), L"QuickAccent") != 0 || !entry.is_directory())
            {
                fs::copy(entry.path(), destination, fs::copy_options::recursive);
                continue;
            }

            fs::create_directory(destination, entry.path());
            for (const auto& child : fs::directory_iterator(entry.path()))
            {
                const auto childName = child.path().filename();
                // Skip by name before touching the file: a checkpoint can move it at any time.
                if (!details::IsQuickAccentSnapshot(childName))
                {
                    fs::copy(child.path(), destination / childName, fs::copy_options::recursive);
                }
            }
        }
    }
}
