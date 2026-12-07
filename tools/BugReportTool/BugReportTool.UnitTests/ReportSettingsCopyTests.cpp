// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <Windows.h>
#include <CppUnitTest.h>
#include <filesystem>
#include <fstream>
#include <random>
#include <string>

#include "..\BugReportTool\ReportSettingsCopy.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace BugReportToolUnitTests
{
    namespace
    {
        struct TempDirectory
        {
            std::filesystem::path Path;

            TempDirectory()
            {
                std::random_device rd;
                const auto name = L"PowerToys-BugReportCopyTest-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(rd());
                Path = std::filesystem::temp_directory_path() / name;
                std::filesystem::create_directories(Path);
            }

            ~TempDirectory()
            {
                std::error_code ec;
                std::filesystem::remove_all(Path, ec);
            }
        };

        void WriteFile(const std::filesystem::path& filePath, const std::string& content)
        {
            std::filesystem::create_directories(filePath.parent_path());
            std::ofstream stream(filePath, std::ios::binary | std::ios::trunc);
            stream << content;
        }
    }

    TEST_CLASS (ReportSettingsCopyTests)
    {
    public:
        TEST_METHOD (CopiesOnlyAllowListedTextExpanderFilesAndSkipsLockedLockFile)
        {
            TempDirectory root;
            const auto settingsRoot = root.Path / L"src";
            const auto reportDir = root.Path / L"dst";
            const auto teDir = settingsRoot / L"TextExpander";

            WriteFile(teDir / L"settings.json", R"({"properties":{"snippets_path":"C:\\secret\\work.json"}})");
            WriteFile(teDir / L"diagnostics.txt", "snippets_location=custom\n");
            WriteFile(teDir / L"Editor" / L"Logs" / L"0.99.0.0" / L"Log_2026-12-07.log", "editor log");
            WriteFile(teDir / L"ModuleInterface" / L"Logs" / L"0.99.0.0" / L"log_2026-12-07.log", "module log");

            // Sensitive or transient files that must never be copied.
            WriteFile(teDir / L"snippets.json", R"({"snippets":[{"trigger":"!s","replacement":"secret"}]})");
            WriteFile(teDir / L"snippets.json.backup-20261207-120000-abcd", "secret backup");
            WriteFile(teDir / L"snippets.json.tmp-1234", "secret tmp");
            WriteFile(teDir / L"work.json", "custom snippet db");
            WriteFile(teDir / L".settings.json.1234.tmp", "staging settings");
            WriteFile(teDir / L"Editor" / L"stray.json", "stray editor file");
            WriteFile(settingsRoot / L"OtherModule" / L"settings.json", "{}");

            const auto lockPath = teDir / L"settings.json.lock";
            HANDLE lockHandle = CreateFileW(lockPath.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::AreNotEqual(INVALID_HANDLE_VALUE, lockHandle);

            try
            {
                ReportSettingsCopy::Copy(settingsRoot, reportDir);
            }
            catch (...)
            {
                CloseHandle(lockHandle);
                throw;
            }

            CloseHandle(lockHandle);

            const auto dstTe = reportDir / L"TextExpander";
            Assert::IsTrue(std::filesystem::exists(dstTe / L"settings.json"));
            Assert::IsTrue(std::filesystem::exists(dstTe / L"diagnostics.txt"));
            Assert::IsTrue(std::filesystem::exists(dstTe / L"Editor" / L"Logs" / L"0.99.0.0" / L"Log_2026-12-07.log"));
            Assert::IsTrue(std::filesystem::exists(dstTe / L"ModuleInterface" / L"Logs" / L"0.99.0.0" / L"log_2026-12-07.log"));
            Assert::IsTrue(std::filesystem::exists(reportDir / L"OtherModule" / L"settings.json"));

            Assert::IsFalse(std::filesystem::exists(dstTe / L"snippets.json"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L"snippets.json.backup-20261207-120000-abcd"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L"snippets.json.tmp-1234"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L"work.json"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L".settings.json.1234.tmp"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L"settings.json.lock"));
            Assert::IsFalse(std::filesystem::exists(dstTe / L"Editor" / L"stray.json"));
        }

        TEST_METHOD (HandlesMixedCaseMissingSubdirsAndLockedLogFileGracefully)
        {
            TempDirectory root;
            const auto settingsRoot = root.Path / L"src";
            const auto reportDir = root.Path / L"dst";
            const auto teDir = settingsRoot / L"TEXTEXPANDER";

            WriteFile(teDir / L"SETTINGS.JSON", R"({"properties":{}})");
            WriteFile(teDir / L"editor" / L"logs" / L"1.0" / L"readable.log", "ok");

            const auto lockedLog = teDir / L"editor" / L"logs" / L"1.0" / L"locked.log";
            HANDLE lockedHandle = CreateFileW(lockedLog.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::AreNotEqual(INVALID_HANDLE_VALUE, lockedHandle);

            try
            {
                ReportSettingsCopy::Copy(settingsRoot, reportDir);
            }
            catch (...)
            {
                CloseHandle(lockedHandle);
                throw;
            }

            CloseHandle(lockedHandle);

            // Canonical casing guarantees Main.cpp escapeInfo redacts TextExpander\settings.json.
            Assert::IsTrue(std::filesystem::exists(reportDir / L"TextExpander" / L"settings.json"));
            Assert::IsTrue(std::filesystem::exists(reportDir / L"TextExpander" / L"Editor" / L"Logs" / L"1.0" / L"readable.log"));
            Assert::IsFalse(std::filesystem::exists(reportDir / L"TextExpander" / L"diagnostics.txt"));
        }
    };
}
