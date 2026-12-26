// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <cstddef>
#include <filesystem>
#include <vector>

namespace ReportSanitizer
{
    inline constexpr std::size_t MaxRegexFileSize = 1024 * 1024;

    std::filesystem::path CreateStagingDirectory(const std::vector<std::filesystem::path>& candidates, const std::vector<std::filesystem::path>& excludedRoots);
    void CopyInstallerLogs(const std::filesystem::path& tempDirectory, const std::filesystem::path& reportDirectory, const std::vector<std::filesystem::path>& scriptsRoots);
    void CopyReportableSettings(const std::filesystem::path& settingsDirectory, const std::filesystem::path& reportDirectory, const std::vector<std::filesystem::path>& scriptsRoots);
    void CopyReportableLogs(const std::filesystem::path& logsDirectory, const std::filesystem::path& reportDirectory, const std::vector<std::filesystem::path>& scriptsRoots);

    // If a failed staging file or folder cannot be deleted, throw to stop report creation.
    std::vector<std::filesystem::path> Sanitize(const std::filesystem::path& reportDirectory);
}
