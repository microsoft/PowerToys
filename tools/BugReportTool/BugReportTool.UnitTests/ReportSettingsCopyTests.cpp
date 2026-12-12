// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <Windows.h>
#include <CppUnitTest.h>
#include <fstream>
#include <random>
#include <string>

#include "..\BugReportTool\ReportSettingsCopy.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
namespace fs = std::filesystem;

namespace BugReportToolUnitTests
{
    TEST_CLASS (ReportSettingsCopyTests)
    {
    public:
        TEST_METHOD (SkipsLockedQuickAccentSnapshotAndKeepsDiagnosticFiles)
        {
            TemporaryDirectory temporary;
            const auto settings = temporary.path / L"settings";
            const auto report = temporary.path / L"report";
            const auto quickAccent = fs::path{ L"quickaccent" };
            const auto snapshot = fs::path{ L"USAGEINFO.JSON.0123456789ABCDEF0123456789ABCDEF.TMP" };
            const auto lockedPath = settings / quickAccent / snapshot;
            Write(lockedPath);
            const fs::path retainedPaths[] = {
                quickAccent / L"UsageInfo.json",
                quickAccent / L"settings.json",
                quickAccent / L"Logs" / L"quickaccent.log",
                quickAccent / L"Logs" / snapshot,
                quickAccent / L"UsageInfo.json.tmp",
                quickAccent / L"UsageInfo.json..tmp",
                quickAccent / L"OtherUsageInfo.json.1.tmp",
                quickAccent / L"UsageInfo.json.1.tmp.bak",
                fs::path{ L"OtherModule" } / snapshot,
                fs::path{ L"settings.json" },
            };
            for (const auto& retained : retainedPaths)
            {
                Write(settings / retained);
            }
            Write(settings / L"settings.json.cli-lock");

            const auto handle = CreateFileW(lockedPath.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);
            try
            {
                ReportSettingsCopy::Copy(settings, report);
            }
            catch (...)
            {
                CloseHandle(handle);
                throw;
            }
            CloseHandle(handle);

            Assert::IsTrue(fs::exists(lockedPath));
            Assert::IsFalse(fs::exists(report / quickAccent / snapshot));
            Assert::IsFalse(fs::exists(report / L"settings.json.cli-lock"));
            for (const auto& retained : retainedPaths)
            {
                Assert::IsTrue(fs::exists(report / retained), retained.c_str());
            }
        }

    private:
        struct TemporaryDirectory
        {
            fs::path path;

            TemporaryDirectory()
            {
                do
                {
                    path = fs::temp_directory_path() / ("BugReportSettingsCopyTests-" + std::to_string(std::random_device{}()));
                } while (!fs::create_directory(path));
            }

            ~TemporaryDirectory()
            {
                std::error_code error;
                fs::remove_all(path, error);
            }
        };

        static void Write(const fs::path& file)
        {
            fs::create_directories(file.parent_path());
            std::ofstream output(file, std::ios::binary);
            output.exceptions(std::ios::failbit | std::ios::badbit);
            output << "diagnostic fixture";
        }
    };
}
