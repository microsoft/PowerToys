// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <Windows.h>
#include <CppUnitTest.h>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>

#include <common/updating/configBackup.h>

#include "..\BugReportTool\ReportPrivateData.h"
#include "..\BugReportTool\ZipTools\ZipFolder.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
namespace fs = std::filesystem;

namespace BugReportToolUnitTests
{
    // How the report treats private data in a copy of the settings folder, the updater's copy (ConfigBackup)
    // included. Each test works in a folder of its own under %TEMP%.
    TEST_CLASS (ReportPrivateDataTests)
    {
    private:
        fs::path workDir;

        // A Keyboard Manager profile with a key sequence (S, E, C, R, E, T), a text remap and a program remap
        static constexpr const char* ProfileJson =
            R"({"remapKeys":{"inProcess":[],"inProcessSequence":[{"originalKeys":"112","newRemapKeys":"83;69;67;82;69;84"}]},)"
            R"("remapKeysToText":{"inProcess":[{"originalKeys":"113","unicodeText":"private-text-fixture"}]},)"
            R"("remapShortcuts":{"global":[{"originalKeys":"17;65","newRemapKeys":"","runProgramFilePath":"C:\\private-program-fixture.exe"}],"appSpecific":[]},)"
            R"("remapShortcutsToText":{"global":[],"appSpecific":[]}})";

        // The new editor's settings (editorSettings.json), indented as the editor writes them: every mapping by
        // id, with the members of ShortcutKeyMapping. The first mapping uses every member that holds private
        // data; the second is a plain shortcut remap, whose members of that kind are empty.
        static constexpr const char* EditorSettingsJson =
            "{\r\n"
            "  \"ShortcutSettingsDictionary\": {\r\n"
            "    \"fixture-id-1\": {\r\n"
            "      \"Id\": \"fixture-id-1\",\r\n"
            "      \"Shortcut\": {\r\n"
            "        \"OriginalKeys\": \"113\",\r\n"
            "        \"TargetKeys\": \"\",\r\n"
            "        \"TargetApp\": \"editor-app-fixture.exe\",\r\n"
            "        \"OperationType\": 1,\r\n"
            "        \"ExactMatch\": false,\r\n"
            "        \"TargetText\": \"private-editor-text-fixture\",\r\n"
            "        \"ProgramPath\": \"C:\\\\private-editor-program-fixture.exe\",\r\n"
            "        \"ProgramArgs\": \"private-editor-args-fixture\",\r\n"
            "        \"StartInDirectory\": \"C:\\\\private-editor-folder-fixture\",\r\n"
            "        \"Elevation\": 0,\r\n"
            "        \"IfRunningAction\": 0,\r\n"
            "        \"Visibility\": 0,\r\n"
            "        \"UriToOpen\": \"https://private-editor-uri-fixture.example\",\r\n"
            "        \"Condition\": 0\r\n"
            "      },\r\n"
            "      \"Profiles\": [ \"default\" ],\r\n"
            "      \"IsActive\": true\r\n"
            "    },\r\n"
            "    \"fixture-id-2\": {\r\n"
            "      \"Id\": \"fixture-id-2\",\r\n"
            "      \"Shortcut\": {\r\n"
            "        \"OriginalKeys\": \"17;65\",\r\n"
            "        \"TargetKeys\": \"17;86\",\r\n"
            "        \"TargetApp\": \"\",\r\n"
            "        \"OperationType\": 0,\r\n"
            "        \"ExactMatch\": false,\r\n"
            "        \"TargetText\": \"\",\r\n"
            "        \"ProgramPath\": \"\",\r\n"
            "        \"ProgramArgs\": \"\",\r\n"
            "        \"StartInDirectory\": \"\",\r\n"
            "        \"Elevation\": 0,\r\n"
            "        \"IfRunningAction\": 0,\r\n"
            "        \"Visibility\": 0,\r\n"
            "        \"UriToOpen\": \"\",\r\n"
            "        \"Condition\": 0\r\n"
            "      },\r\n"
            "      \"Profiles\": [ \"default\" ],\r\n"
            "      \"IsActive\": true\r\n"
            "    }\r\n"
            "  },\r\n"
            "  \"ProfileDictionary\": { \"default\": [ \"fixture-id-1\", \"fixture-id-2\" ] },\r\n"
            "  \"ShortcutsByOperationType\": { \"RemapShortcut\": [ \"fixture-id-2\" ], \"RemapText\": [ \"fixture-id-1\" ] },\r\n"
            "  \"ActiveProfile\": \"default\"\r\n"
            "}";

        static void WriteFile(const fs::path& file, const std::string& text)
        {
            fs::create_directories(file.parent_path());
            std::ofstream out{ file, std::ios::binary };
            out << text;
        }

        static std::string ReadFile(const fs::path& file)
        {
            std::ifstream in{ file, std::ios::binary };
            std::stringstream text;
            text << in.rdbuf();
            return text.str();
        }

        static bool Contains(const std::string& text, const std::string& part)
        {
            return text.find(part) != std::string::npos;
        }

        // A settings folder as PowerToys keeps it, with the updater's copy made by the updater's own code
        fs::path MakeSettingsFolderWithUpdaterCopy()
        {
            const fs::path settings = workDir / L"settings";
            WriteFile(settings / L"settings.json", R"({"enabled":{}})");
            WriteFile(settings / L"Keyboard Manager" / L"settings.json", R"({"properties":{"activeConfiguration":{"value":"default"}}})");
            WriteFile(settings / L"Keyboard Manager" / L"default.json", ProfileJson);
            WriteFile(settings / L"Keyboard Manager" / L"editorSettings.json", EditorSettingsJson);
            WriteFile(settings / L"AdvancedPaste" / L"settings.json", R"({"properties":{"custom-actions":{"value":[{"name":"private-name-fixture","prompt":"private-prompt-fixture"}]}}})");

            const auto backup = updating::BackupConfigFiles(settings);
            Assert::AreEqual(0, backup.errors);
            Assert::IsTrue(fs::exists(settings / L"ConfigBackup" / L"Keyboard Manager" / L"default.json"));
            return settings;
        }

        // The report's working copy of the settings folder, as the tool makes it
        fs::path CopyForReport(const fs::path& settings)
        {
            const fs::path report = workDir / L"report";
            fs::copy(settings, report, fs::copy_options::recursive);
            return report;
        }

        static void AssertProfileCleaned(const std::string& profile)
        {
            Assert::IsFalse(Contains(profile, "83;69;67;82;69;84"), L"sequence targets");
            Assert::IsFalse(Contains(profile, "private-text-fixture"), L"text remap");
            Assert::IsFalse(Contains(profile, "private-program-fixture"), L"program path");
            Assert::IsTrue(Contains(profile, "<private_data>"));
            Assert::IsTrue(Contains(profile, R"("originalKeys":"112")"), L"the source key stays, for diagnosis");
        }

        // The cleaned form of EditorSettingsJson: no text, program, arguments, folder or URI, and what serves
        // diagnosis is still there. The app of an app-specific shortcut is part of that, as it is in a profile.
        static void AssertEditorSettingsCleaned(const std::string& editorSettings)
        {
            Assert::IsFalse(Contains(editorSettings, "private-editor-text-fixture"), L"TargetText");
            Assert::IsFalse(Contains(editorSettings, "private-editor-program-fixture"), L"ProgramPath");
            Assert::IsFalse(Contains(editorSettings, "private-editor-args-fixture"), L"ProgramArgs");
            Assert::IsFalse(Contains(editorSettings, "private-editor-folder-fixture"), L"StartInDirectory");
            Assert::IsFalse(Contains(editorSettings, "private-editor-uri-fixture"), L"UriToOpen");
            Assert::IsFalse(Contains(editorSettings, "private-editor"), L"no fixture value is left under any member");
            Assert::IsTrue(Contains(editorSettings, R"("TargetText":"<private_data>")"));

            Assert::IsTrue(Contains(editorSettings, R"("Id":"fixture-id-1")"), L"the ids stay");
            Assert::IsTrue(Contains(editorSettings, R"("Id":"fixture-id-2")"), L"the ids stay");
            Assert::IsTrue(Contains(editorSettings, R"("OriginalKeys":"113")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("OriginalKeys":"17;65")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("TargetKeys":"17;86")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("OperationType":1)"), L"the kind of mapping stays");
            Assert::IsTrue(Contains(editorSettings, R"("ActiveProfile":"default")"));
            Assert::IsTrue(Contains(editorSettings, R"("TargetApp":"editor-app-fixture.exe")"), L"the app of an app-specific shortcut stays, as in a profile");
            Assert::IsTrue(Contains(editorSettings, R"("TargetApp":"")"), L"an empty member stays empty: the mapping does not use it");
            Assert::IsTrue(Contains(editorSettings, R"("TargetText":"")"), L"an empty member stays empty: the mapping does not use it");
        }

    public:
        TEST_METHOD_INITIALIZE(CreateWorkDir)
        {
            wchar_t name[64];
            swprintf_s(name, L"BugReportToolTests-%lu-%llu", GetCurrentProcessId(), GetTickCount64());
            workDir = fs::temp_directory_path() / name;
            fs::create_directories(workDir);
        }

        TEST_METHOD_CLEANUP(RemoveWorkDir)
        {
            std::error_code err;
            fs::remove_all(workDir, err);
        }

        // The final ZIP: the updater's copy of a profile is cleaned like the live one, and so are the updater's
        // copies of the other modules' files that the tool cleans.
        TEST_METHOD (FinalZip_UpdaterCopyIsCleanedLikeTheLiveSettings)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            Assert::IsTrue(HideUserPrivateInfo(report));

            const fs::path zipDir = workDir / L"zip";
            fs::create_directories(zipDir);
            ZipFolder(zipDir, report);
            fs::path zip;
            for (const auto& entry : fs::directory_iterator(zipDir))
            {
                if (entry.path().extension() == L".zip")
                {
                    zip = entry.path();
                }
            }
            Assert::IsFalse(zip.empty(), L"no ZIP was made");

            const fs::path extracted = workDir / L"extracted";
            fs::create_directories(extracted);
            wchar_t windowsDir[MAX_PATH];
            GetWindowsDirectoryW(windowsDir, MAX_PATH);
            std::wstring commandLine = L"\"" + (fs::path(windowsDir) / L"System32\\tar.exe").wstring() + L"\" -x -f \"" + zip.wstring() + L"\" -C \"" + extracted.wstring() + L"\"";
            STARTUPINFOW si{ .cb = sizeof(si) };
            PROCESS_INFORMATION pi{};
            Assert::IsTrue(CreateProcessW(nullptr, commandLine.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi) != FALSE);
            const DWORD waited = WaitForSingleObject(pi.hProcess, 60000);
            DWORD tarExitCode = 1;
            if (waited == WAIT_OBJECT_0)
            {
                GetExitCodeProcess(pi.hProcess, &tarExitCode);
            }
            else
            {
                TerminateProcess(pi.hProcess, 1);
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            Assert::AreEqual((DWORD)WAIT_OBJECT_0, waited, L"tar did not finish extracting the ZIP");
            Assert::AreEqual((DWORD)0, tarExitCode, L"tar could not extract the ZIP");

            AssertProfileCleaned(ReadFile(extracted / L"Keyboard Manager" / L"default.json"));
            AssertProfileCleaned(ReadFile(extracted / L"ConfigBackup" / L"Keyboard Manager" / L"default.json"));

            // The new editor's settings hold the same mappings a second time
            AssertEditorSettingsCleaned(ReadFile(extracted / L"Keyboard Manager" / L"editorSettings.json"));
            AssertEditorSettingsCleaned(ReadFile(extracted / L"ConfigBackup" / L"Keyboard Manager" / L"editorSettings.json"));

            const std::string advancedPaste = ReadFile(extracted / L"ConfigBackup" / L"AdvancedPaste" / L"settings.json");
            Assert::IsFalse(advancedPaste.empty());
            Assert::IsFalse(Contains(advancedPaste, "private-prompt-fixture"));
            Assert::IsFalse(Contains(advancedPaste, "private-name-fixture"));
        }

        // Copies that are not profile files: a json file in a subfolder is cleaned, a file of another kind is
        // taken out (it cannot be searched for private data), a log is kept.
        TEST_METHOD (OtherCopiesInTheKeyboardManagerFolder_AreCleanedOrTakenOut)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path backupFolder = report / L"ConfigBackup" / L"Keyboard Manager";
            WriteFile(backupFolder / L"default.json.bak", ProfileJson);
            WriteFile(report / L"Keyboard Manager" / L"old copies" / L"Work.json", ProfileJson);
            WriteFile(report / L"Keyboard Manager" / L"old copies" / L"Work.txt", "private-text-fixture");
            WriteFile(report / L"Keyboard Manager" / L"Logs" / L"engine.log", "log line");

            Assert::IsTrue(HideUserPrivateInfo(report));

            Assert::IsFalse(fs::exists(backupFolder / L"default.json.bak"));
            AssertProfileCleaned(ReadFile(report / L"Keyboard Manager" / L"old copies" / L"Work.json"));
            Assert::IsFalse(fs::exists(report / L"Keyboard Manager" / L"old copies" / L"Work.txt"));
            Assert::IsTrue(fs::exists(report / L"Keyboard Manager" / L"Logs" / L"engine.log"));
            Assert::IsTrue(fs::exists(report / L"Keyboard Manager" / L"settings.json"), L"kept as it is");
        }

        // The module's own settings.json (the name of the active profile, no mapping) is the one Keyboard
        // Manager file that is kept as it is: byte for byte, in the folder itself and in the updater's copy.
        TEST_METHOD (KeyboardManagerSettingsFile_IsKeptByteForByte)
        {
            const fs::path settings = MakeSettingsFolderWithUpdaterCopy();
            const std::string original = ReadFile(settings / L"Keyboard Manager" / L"settings.json");
            Assert::IsFalse(original.empty());
            const fs::path report = CopyForReport(settings);

            Assert::IsTrue(HideUserPrivateInfo(report));

            Assert::AreEqual(original, ReadFile(report / L"Keyboard Manager" / L"settings.json"));
            Assert::AreEqual(original, ReadFile(report / L"ConfigBackup" / L"Keyboard Manager" / L"settings.json"));
        }

        // A file in the folder itself that is not a json file is taken out, whatever it is: the new editor's
        // lock file and the temporary file it writes its settings to first are two that Keyboard Manager
        // itself leaves there, and the second can hold every mapping.
        TEST_METHOD (FilesInTheKeyboardManagerFolderThatAreNotJson_AreTakenOut)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path folder = report / L"Keyboard Manager";
            WriteFile(folder / L"editorTransaction.lock", "");
            WriteFile(folder / L"editorSettings.11112222333344445555666677778888.tmp", EditorSettingsJson);
            WriteFile(folder / L"default.json.tmp", ProfileJson);
            WriteFile(folder / L"notes", "private-text-fixture");

            Assert::IsTrue(HideUserPrivateInfo(report));

            Assert::IsFalse(fs::exists(folder / L"editorTransaction.lock"));
            Assert::IsFalse(fs::exists(folder / L"editorSettings.11112222333344445555666677778888.tmp"));
            Assert::IsFalse(fs::exists(folder / L"default.json.tmp"));
            Assert::IsFalse(fs::exists(folder / L"notes"));
            Assert::IsTrue(fs::exists(folder / L"default.json"), L"the profile stays");
            Assert::IsTrue(fs::exists(folder / L"editorSettings.json"), L"the new editor's settings stay");
        }

        // A profile copy that can be neither cleaned nor removed (here: held open without sharing) makes the
        // tool report failure, so that no archive is made.
        TEST_METHOD (ProfileThatCanBeNeitherCleanedNorRemoved_FailsTheReport)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path locked = report / L"ConfigBackup" / L"Keyboard Manager" / L"default.json";
            HANDLE handle = CreateFileW(locked.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);

            const bool hidden = HideUserPrivateInfo(report);
            CloseHandle(handle);

            Assert::IsFalse(hidden);
            Assert::IsTrue(Contains(ReadFile(locked), "83;69;67;82;69;84"), L"the file really was left as it was");
        }

        // A profile copy that cannot be read as JSON is replaced by a note: its content is gone from the report.
        TEST_METHOD (ProfileThatIsNotJson_IsReplacedByANote)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path broken = report / L"ConfigBackup" / L"Keyboard Manager" / L"broken.json";
            WriteFile(broken, "{ not json 83;69;67;82;69;84");

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string note = ReadFile(broken);
            Assert::IsTrue(Contains(note, "bugReportToolNote"));
            Assert::IsFalse(Contains(note, "83;69;67;82;69;84"));
        }

        // The files of other modules that the tool cleans follow the same policy as a Keyboard Manager file. The
        // report's copy keeps the attributes of the user's file, and a read-only, hidden or system file cannot
        // be rewritten as it is: it must still come out cleaned.
        void OtherModuleFileWithAttributes_IsCleaned(const DWORD attributes)
        {
            const fs::path settings = MakeSettingsFolderWithUpdaterCopy();
            const fs::path source = settings / L"AdvancedPaste" / L"settings.json";
            const fs::path sourceBackup = settings / L"ConfigBackup" / L"AdvancedPaste" / L"settings.json";
            Assert::IsTrue(SetFileAttributesW(source.c_str(), attributes) != FALSE);
            Assert::IsTrue(SetFileAttributesW(sourceBackup.c_str(), attributes) != FALSE);
            const fs::path report = CopyForReport(settings);

            // Back to ordinary files, so that the work folder can be deleted whatever happens below
            SetFileAttributesW(source.c_str(), FILE_ATTRIBUTE_NORMAL);
            SetFileAttributesW(sourceBackup.c_str(), FILE_ATTRIBUTE_NORMAL);

            const fs::path copy = report / L"AdvancedPaste" / L"settings.json";
            const fs::path copyBackup = report / L"ConfigBackup" / L"AdvancedPaste" / L"settings.json";
            Assert::AreEqual(attributes, GetFileAttributesW(copy.c_str()) & attributes, L"the copy keeps the attributes");
            Assert::AreEqual(attributes, GetFileAttributesW(copyBackup.c_str()) & attributes, L"the copy keeps the attributes");

            const bool hidden = HideUserPrivateInfo(report);

            // Read the result before the asserts, and make the copies ordinary files for the cleanup
            SetFileAttributesW(copy.c_str(), FILE_ATTRIBUTE_NORMAL);
            SetFileAttributesW(copyBackup.c_str(), FILE_ATTRIBUTE_NORMAL);
            Assert::IsTrue(hidden);
            for (const fs::path& file : { copy, copyBackup })
            {
                Assert::IsTrue(fs::exists(file), L"the file was taken out of the report");
                const std::string text = ReadFile(file);
                Assert::IsFalse(Contains(text, "private-prompt-fixture"));
                Assert::IsFalse(Contains(text, "private-name-fixture"));
                Assert::IsTrue(Contains(text, "<private_data>"));
            }
        }

        TEST_METHOD (ReadOnlyFileOfAnotherModule_IsCleaned)
        {
            OtherModuleFileWithAttributes_IsCleaned(FILE_ATTRIBUTE_READONLY);
        }

        TEST_METHOD (HiddenFileOfAnotherModule_IsCleaned)
        {
            OtherModuleFileWithAttributes_IsCleaned(FILE_ATTRIBUTE_HIDDEN);
        }

        TEST_METHOD (HiddenSystemReadOnlyFileOfAnotherModule_IsCleaned)
        {
            OtherModuleFileWithAttributes_IsCleaned(FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM | FILE_ATTRIBUTE_READONLY);
        }

        // A file of another module that cannot be read as JSON cannot be searched for private data: its content
        // is taken out of the report and a note is left in its place, as for a Keyboard Manager file (the
        // broken file is often the reason for the report, so the report says that it was there). The report is
        // still made.
        TEST_METHOD (FileOfAnotherModuleThatIsNotJson_IsReplacedByANote)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path broken = report / L"AdvancedPaste" / L"settings.json";
            WriteFile(broken, R"({"properties":{"custom-actions":{"value":[{"prompt":"private-prompt-fixture")");

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string note = ReadFile(broken);
            Assert::IsTrue(Contains(note, "bugReportToolNote"), L"no note was left in the place of the file");
            Assert::IsFalse(Contains(note, "private-prompt-fixture"));
            const std::string backupCopy = ReadFile(report / L"ConfigBackup" / L"AdvancedPaste" / L"settings.json");
            Assert::IsFalse(Contains(backupCopy, "private-prompt-fixture"), L"the other copy is cleaned as before");
            Assert::IsTrue(Contains(backupCopy, "<private_data>"));
        }

        // A file of another module that can be neither cleaned nor taken out (here: held open without sharing)
        // makes the tool report failure, so that no archive is made.
        TEST_METHOD (FileOfAnotherModuleThatCanBeNeitherCleanedNorRemoved_FailsTheReport)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path locked = report / L"ConfigBackup" / L"AdvancedPaste" / L"settings.json";
            HANDLE handle = CreateFileW(locked.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);

            const bool hidden = HideUserPrivateInfo(report);
            CloseHandle(handle);

            Assert::IsFalse(hidden);
            Assert::IsTrue(Contains(ReadFile(locked), "private-prompt-fixture"), L"the file really was left as it was");
        }

        // A module that was never used has none of the files the tool cleans: nothing to do, and no failure.
        TEST_METHOD (MissingFilesOfOtherModules_DoNotFailTheReport)
        {
            const fs::path report = workDir / L"report";
            WriteFile(report / L"settings.json", R"({"enabled":{}})");

            Assert::IsTrue(HideUserPrivateInfo(report));
            Assert::IsTrue(fs::exists(report / L"settings.json"));
        }

        // The files and folders the tool takes out of the report whole (queries, history, templates) are taken
        // out, a read-only one included: the report's copy keeps the attributes of the user's file.
        TEST_METHOD (FilesOnTheDeleteList_AreTakenOut)
        {
            const fs::path report = workDir / L"report";
            WriteFile(report / L"settings.json", R"({"enabled":{}})");
            const fs::path history = report / L"PowerToys Run" / L"Settings" / L"QueryHistory.json";
            const fs::path readOnlyTemplate = report / L"NewPlus" / L"Templates" / L"private-template-fixture.txt";
            WriteFile(history, "private-query-fixture");
            WriteFile(readOnlyTemplate, "private-template-fixture");
            Assert::IsTrue(SetFileAttributesW(readOnlyTemplate.c_str(), FILE_ATTRIBUTE_READONLY) != FALSE);

            const bool hidden = HideUserPrivateInfo(report);

            // An ordinary file again, so that the work folder can be deleted if the file is still there
            SetFileAttributesW(readOnlyTemplate.c_str(), FILE_ATTRIBUTE_NORMAL);
            Assert::IsTrue(hidden);
            Assert::IsFalse(fs::exists(history));
            Assert::IsFalse(fs::exists(report / L"NewPlus" / L"Templates"));
            Assert::IsTrue(fs::exists(report / L"settings.json"));
        }

        // One of those files that cannot be deleted (here: held open without sharing) makes the tool report
        // failure, so that no archive is made with it.
        TEST_METHOD (FileOnTheDeleteListThatCannotBeDeleted_FailsTheReport)
        {
            const fs::path report = workDir / L"report";
            const fs::path locked = report / L"PowerToys Run" / L"Settings" / L"QueryHistory.json";
            WriteFile(locked, "private-query-fixture");
            HANDLE handle = CreateFileW(locked.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);

            const bool hidden = HideUserPrivateInfo(report);
            CloseHandle(handle);

            Assert::IsFalse(hidden);
            Assert::IsTrue(Contains(ReadFile(locked), "private-query-fixture"), L"the file really was left as it was");
        }

        // The same for a file inside a folder that is taken out whole, in the updater's copy.
        TEST_METHOD (FileInAFolderOnTheDeleteListThatCannotBeDeleted_FailsTheReport)
        {
            const fs::path report = workDir / L"report";
            const fs::path locked = report / L"ConfigBackup" / L"NewPlus" / L"Templates" / L"private-template-fixture.txt";
            WriteFile(locked, "private-template-fixture");
            HANDLE handle = CreateFileW(locked.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);

            const bool hidden = HideUserPrivateInfo(report);
            CloseHandle(handle);

            Assert::IsFalse(hidden);
            Assert::IsTrue(Contains(ReadFile(locked), "private-template-fixture"), L"the file really was left as it was");
        }

        // The letter keys S, E, C, R, E, T: what a key sequence must not show in the report
        static constexpr const char* SecretKeys = "83;69;67;82;69;84";

        static size_t Count(const std::string& text, const std::string& part)
        {
            size_t count = 0;
            for (size_t at = text.find(part); at != std::string::npos; at = text.find(part, at + part.size()))
            {
                count++;
            }
            return count;
        }

        // Cleans a report that holds the given profile only, and returns the profile as it is in the report then
        std::string CleanProfile(const std::string& profileJson)
        {
            const fs::path report = workDir / L"report";
            const fs::path profile = report / L"Keyboard Manager" / L"default.json";
            WriteFile(profile, profileJson);
            Assert::IsTrue(HideUserPrivateInfo(report));
            return ReadFile(profile);
        }

        // The same for a profile with the given value of "inProcessSequence"
        std::string CleanProfileWithSequences(const std::string& sequencesJson)
        {
            return CleanProfile(R"({"remapKeys":{"inProcess":[],"inProcessSequence":)" + sequencesJson + R"(},"remapKeysToText":{"inProcess":[]}})");
        }

        // The key sequences of a profile are written by hand, and Keyboard Manager keeps the list through every
        // save as it found it. The report keeps of each entry only the source key, and only when it is a plain
        // key code; whatever else is there is replaced, one test per shape below.

        // Entries of the expected shape: the source keys and the number of entries stay
        TEST_METHOD (KeySequences_EntriesOfTheExpectedShape_KeepSourceKeysAndCount)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([{"originalKeys":"112","newRemapKeys":"83;69;67;82;69;84"},{"originalKeys":"2147483683","newRemapKeys":"65"}])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"112")"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"2147483683")"), L"a keypad key code has 10 digits");
            Assert::AreEqual((size_t)2, Count(cleaned, R"("newRemapKeys":"<private_data>")"));
        }

        // The list is one string (what the keys of one entry look like)
        TEST_METHOD (KeySequences_ListThatIsAString_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"("83;69;67;82;69;84")");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("inProcessSequence":"<private_data>")"));
        }

        // The list is an object, not a list
        TEST_METHOD (KeySequences_ListThatIsAnObject_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"({"originalKeys":"112","newRemapKeys":"83;69;67;82;69;84"})");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("inProcessSequence":"<private_data>")"));
        }

        // The list holds strings, not entries: each is replaced, and their number stays
        TEST_METHOD (KeySequences_ElementsThatAreStrings_AreHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"(["83;69;67;82;69;84","112"])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("inProcessSequence":["<private_data>","<private_data>"])"));
        }

        // Elements of other types (a number, null, true, a list) next to an entry
        TEST_METHOD (KeySequences_ElementsOfOtherTypes_AreHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([8369, null, true, ["83;69;67;82;69;84"], {"originalKeys":"112","newRemapKeys":"65"}])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsFalse(Contains(cleaned, "8369"));
            Assert::IsTrue(Contains(cleaned, R"("inProcessSequence":["<private_data>","<private_data>","<private_data>","<private_data>",{)"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"112")"));
        }

        // A member name with a typing error: Keyboard Manager skips the entry, and the file keeps it
        TEST_METHOD (KeySequences_MisspelledMember_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([{"originalKeys":"112","newRemapKey":"83;69;67;82;69;84"}])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("newRemapKey":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"112")"));
        }

        // A member name in another letter case, source key included
        TEST_METHOD (KeySequences_MemberInAnotherLetterCase_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([{"OriginalKeys":"83;69;67;82;69;84","NewRemapKeys":"83;69;67;82;69;84"}])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("NewRemapKeys":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("OriginalKeys":"<private_data>")"));
        }

        // A member Keyboard Manager does not know (a note the user added)
        TEST_METHOD (KeySequences_ExtraMember_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([{"originalKeys":"112","newRemapKeys":"65;66","note":"private-note-fixture","more":{"note":"private-note-fixture"}}])");

            Assert::IsFalse(Contains(cleaned, "private-note-fixture"));
            Assert::IsTrue(Contains(cleaned, R"("note":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("more":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"112")"));
        }

        // The two members swapped: the keys that are sent are in the source key
        TEST_METHOD (KeySequences_SwappedMembers_AreHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(R"([{"originalKeys":"83;69;67;82;69;84","newRemapKeys":"112"}])");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("newRemapKeys":"<private_data>")"));
        }

        // A source key that is not a plain key code: a number, text, an object, more digits than a key code has
        TEST_METHOD (KeySequences_SourceKeyThatIsNotAPlainKeyCode_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(
                R"([{"originalKeys":112,"newRemapKeys":"65"},{"originalKeys":"private-source-fixture","newRemapKeys":"65"},)"
                R"({"originalKeys":{"a":"private-source-fixture"},"newRemapKeys":"65"},{"originalKeys":"12345678901","newRemapKeys":"65"},)"
                R"({"originalKeys":"","newRemapKeys":"65"},{"originalKeys":" 112","newRemapKeys":"65"}])");

            Assert::IsFalse(Contains(cleaned, "private-source-fixture"));
            Assert::IsFalse(Contains(cleaned, "112"));
            Assert::IsFalse(Contains(cleaned, "12345678901"));
            Assert::AreEqual((size_t)6, Count(cleaned, R"("originalKeys":"<private_data>")"));
            Assert::AreEqual((size_t)6, Count(cleaned, R"("newRemapKeys":"<private_data>")"));
        }

        // A source key that is a run of digits but not a key code Keyboard Manager accepts there: 10 digits that
        // are no key code, 0, 231 (VK_PACKET), 255, 256, a number above 254, the largest 32-bit number, a letter
        // key with the numpad bit (bit 31), and that bit alone. Such a run of digits can be anything.
        TEST_METHOD (KeySequences_SourceKeyThatIsNotAnAcceptedKeyCode_IsHidden)
        {
            const std::string cleaned = CleanProfileWithSequences(
                R"([{"originalKeys":"0901234567","newRemapKeys":"65"},{"originalKeys":"0","newRemapKeys":"65"},)"
                R"({"originalKeys":"231","newRemapKeys":"65"},{"originalKeys":"255","newRemapKeys":"65"},)"
                R"({"originalKeys":"256","newRemapKeys":"65"},{"originalKeys":"999","newRemapKeys":"65"},)"
                R"({"originalKeys":"4294967295","newRemapKeys":"65"},{"originalKeys":"2147483713","newRemapKeys":"65"},)"
                R"({"originalKeys":"2147483648","newRemapKeys":"65"}])");

            Assert::IsFalse(Contains(cleaned, "0901234567"));
            Assert::IsFalse(Contains(cleaned, "4294967295"));
            Assert::IsFalse(Contains(cleaned, "2147483713"));
            Assert::AreEqual((size_t)9, Count(cleaned, R"("originalKeys":"<private_data>")"));
            Assert::AreEqual((size_t)9, Count(cleaned, R"("newRemapKeys":"<private_data>")"));
        }

        // The source keys Keyboard Manager accepts stay: 1-254, 260 (either Win key), and the keys that can come
        // from the numpad with the numpad bit (Enter, Divide and End here)
        TEST_METHOD (KeySequences_SourceKeysThatAreAcceptedKeyCodes_Stay)
        {
            const std::string cleaned = CleanProfileWithSequences(
                R"([{"originalKeys":"1","newRemapKeys":"65"},{"originalKeys":"16","newRemapKeys":"65"},)"
                R"({"originalKeys":"27","newRemapKeys":"65"},{"originalKeys":"254","newRemapKeys":"65"},)"
                R"({"originalKeys":"260","newRemapKeys":"65"},{"originalKeys":"2147483661","newRemapKeys":"65"},)"
                R"({"originalKeys":"2147483759","newRemapKeys":"65"},{"originalKeys":"2147483683","newRemapKeys":"65"}])");

            for (const char* key : { "1", "16", "27", "254", "260", "2147483661", "2147483759", "2147483683" })
            {
                Assert::IsTrue(Contains(cleaned, std::string(R"("originalKeys":")") + key + R"(")"), L"an accepted source key was hidden");
            }
            Assert::AreEqual((size_t)0, Count(cleaned, R"("originalKeys":"<private_data>")"));
            Assert::AreEqual((size_t)8, Count(cleaned, R"("newRemapKeys":"<private_data>")"));
        }

        // The list, or the object it is in, under a name in another letter case: Keyboard Manager does not read
        // it, and the file keeps it
        TEST_METHOD (KeySequences_ListUnderANameInAnotherLetterCase_IsCleaned)
        {
            const std::string cleaned = CleanProfile(
                R"({"remapKeys":{"inProcess":[],"InProcessSequence":[{"originalKeys":"112","newRemapKeys":"83;69;67;82;69;84"}]},)"
                R"("RemapKeys":{"inProcessSequence":[{"originalKeys":"113","newRemapKeys":"83;69;67;82;69;84"}]}})");

            Assert::IsFalse(Contains(cleaned, SecretKeys));
            Assert::AreEqual((size_t)2, Count(cleaned, R"("newRemapKeys":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"112")"));
            Assert::IsTrue(Contains(cleaned, R"("originalKeys":"113")"));
        }

        // The new editor keeps every mapping a second time in editorSettings.json, under other member names than
        // a profile has. The members that hold text, a program, its arguments, a folder or a URI
        // are hidden in the folder itself, in the updater's copy and in a copy in a subfolder, under any file
        // name; ids and key codes stay.
        TEST_METHOD (EditorSettings_PrivateMembersAreHidden_IdsAndKeyCodesStay)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            WriteFile(report / L"Keyboard Manager" / L"old copies" / L"editorSettings.json", EditorSettingsJson);
            WriteFile(report / L"Keyboard Manager" / L"old copies" / L"editorSettings - Copy.json", EditorSettingsJson);

            Assert::IsTrue(HideUserPrivateInfo(report));

            AssertEditorSettingsCleaned(ReadFile(report / L"Keyboard Manager" / L"editorSettings.json"));
            AssertEditorSettingsCleaned(ReadFile(report / L"ConfigBackup" / L"Keyboard Manager" / L"editorSettings.json"));
            AssertEditorSettingsCleaned(ReadFile(report / L"Keyboard Manager" / L"old copies" / L"editorSettings.json"));
            AssertEditorSettingsCleaned(ReadFile(report / L"Keyboard Manager" / L"old copies" / L"editorSettings - Copy.json"));
        }

        // An app-specific shortcut is stored twice: in the profile ("targetApp") and in the new editor's
        // settings ("TargetApp"). For a shortcut that starts a program, the two files of one report agree: the
        // app stays in both (it tells which shortcut the report is about), and the program is hidden in both.
        // (They do not agree for every kind of mapping: of a shortcut that sends text the profile loses the
        // whole entry, the editor's settings only the text.)
        TEST_METHOD (AppOfAnAppSpecificShortcut_StaysInTheProfileAndInTheEditorSettingsAlike)
        {
            const fs::path report = workDir / L"report";
            const fs::path profile = report / L"Keyboard Manager" / L"default.json";
            const fs::path editorSettings = report / L"Keyboard Manager" / L"editorSettings.json";
            WriteFile(profile, R"({"remapKeys":{"inProcess":[]},"remapKeysToText":{"inProcess":[]},"remapShortcuts":{"global":[],"appSpecific":[{"originalKeys":"17;65","newRemapKeys":"","targetApp":"app-fixture.exe","runProgramFilePath":"C:\\private-program-fixture.exe"}]},"remapShortcutsToText":{"global":[],"appSpecific":[]}})");
            WriteFile(editorSettings, R"({"ShortcutSettingsDictionary":{"id-1":{"Id":"id-1","Shortcut":{"OriginalKeys":"17;65","TargetKeys":"","TargetApp":"app-fixture.exe","ProgramPath":"C:\\private-program-fixture.exe"}}}})");

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string cleanedProfile = ReadFile(profile);
            const std::string cleanedEditorSettings = ReadFile(editorSettings);
            Assert::IsTrue(Contains(cleanedProfile, R"("targetApp":"app-fixture.exe")"));
            Assert::IsTrue(Contains(cleanedEditorSettings, R"("TargetApp":"app-fixture.exe")"));
            Assert::IsFalse(Contains(cleanedProfile, "private-program-fixture"));
            Assert::IsFalse(Contains(cleanedEditorSettings, "private-program-fixture"));
        }

        // The key members of the new editor's settings are kept only while they hold key codes: text in their
        // place (the members swapped by hand) is hidden like the text members.
        TEST_METHOD (EditorSettings_KeyMemberThatDoesNotHoldKeyCodes_IsHidden)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path editorSettings = report / L"Keyboard Manager" / L"editorSettings.json";
            WriteFile(editorSettings, R"({"ShortcutSettingsDictionary":{"id-1":{"Id":"id-1","Shortcut":{"OriginalKeys":"private-swapped-fixture","TargetKeys":["private-list-fixture"],"TargetText":"113"}},"id-2":{"Id":"id-2","Shortcut":{"OriginalKeys":"17;65","TargetKeys":"86"}}}})");

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string cleaned = ReadFile(editorSettings);
            Assert::IsFalse(Contains(cleaned, "private-swapped-fixture"), L"OriginalKeys");
            Assert::IsFalse(Contains(cleaned, "private-list-fixture"), L"TargetKeys");
            Assert::IsTrue(Contains(cleaned, R"("OriginalKeys":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("TargetKeys":"<private_data>")"));
            Assert::IsTrue(Contains(cleaned, R"("OriginalKeys":"17;65")"), L"key codes stay");
            Assert::IsTrue(Contains(cleaned, R"("TargetKeys":"86")"), L"key codes stay");
        }

        // The new editor's settings that cannot be read as JSON are replaced by a note, like a profile.
        TEST_METHOD (EditorSettingsThatAreNotJson_AreReplacedByANote)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path broken = report / L"Keyboard Manager" / L"editorSettings.json";
            WriteFile(broken, R"({ "ShortcutSettingsDictionary": { "TargetText": "private-editor-text-fixture")");

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string note = ReadFile(broken);
            Assert::IsTrue(Contains(note, "bugReportToolNote"));
            Assert::IsFalse(Contains(note, "private-editor-text-fixture"));
        }

        // Nested more deeply than the tool searches (and than Keyboard Manager ever writes): not searched in
        // part, but replaced by a note.
        TEST_METHOD (EditorSettingsNestedTooDeeply_AreReplacedByANote)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path deep = report / L"Keyboard Manager" / L"editorSettings.json";
            std::string text;
            constexpr int levels = 40;
            for (int i = 0; i < levels; i++)
            {
                text += R"({"a":)";
            }
            text += R"({"TargetText":"private-editor-text-fixture"})";
            text += std::string(levels, '}');
            WriteFile(deep, text);

            Assert::IsTrue(HideUserPrivateInfo(report));

            const std::string note = ReadFile(deep);
            Assert::IsTrue(Contains(note, "bugReportToolNote"));
            Assert::IsFalse(Contains(note, "private-editor-text-fixture"));
        }

        // The new editor's settings that can be neither cleaned nor removed (here: held open without sharing)
        // stop the report, like a profile.
        TEST_METHOD (EditorSettingsThatCanBeNeitherCleanedNorRemoved_FailTheReport)
        {
            const fs::path report = CopyForReport(MakeSettingsFolderWithUpdaterCopy());
            const fs::path locked = report / L"Keyboard Manager" / L"editorSettings.json";
            HANDLE handle = CreateFileW(locked.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(handle != INVALID_HANDLE_VALUE);

            const bool hidden = HideUserPrivateInfo(report);
            CloseHandle(handle);

            Assert::IsFalse(hidden);
            Assert::IsTrue(Contains(ReadFile(locked), "private-editor-text-fixture"), L"the file really was left as it was");
        }

        // The report's copy of a profile keeps the attributes of the user's file. A hidden or system file cannot
        // be rewritten in place as it is (and a read-only one neither): the copy must still come out cleaned,
        // not replaced by a note or taken out of the report.
        void ProfileWithAttributes_IsCleanedNotRemoved(const DWORD attributes)
        {
            const fs::path settings = MakeSettingsFolderWithUpdaterCopy();
            const fs::path source = settings / L"Keyboard Manager" / L"default.json";
            Assert::IsTrue(SetFileAttributesW(source.c_str(), attributes) != FALSE);
            const fs::path report = CopyForReport(settings);

            // Back to an ordinary file, so that the work folder can be deleted whatever happens below
            SetFileAttributesW(source.c_str(), FILE_ATTRIBUTE_NORMAL);

            const fs::path copy = report / L"Keyboard Manager" / L"default.json";
            Assert::AreEqual(attributes, GetFileAttributesW(copy.c_str()) & attributes, L"the copy keeps the attributes");

            Assert::IsTrue(HideUserPrivateInfo(report));

            Assert::IsTrue(fs::exists(copy), L"the profile was taken out of the report");
            AssertProfileCleaned(ReadFile(copy));
        }

        TEST_METHOD (HiddenProfile_IsCleanedNotRemoved)
        {
            ProfileWithAttributes_IsCleanedNotRemoved(FILE_ATTRIBUTE_HIDDEN);
        }

        TEST_METHOD (SystemProfile_IsCleanedNotRemoved)
        {
            ProfileWithAttributes_IsCleanedNotRemoved(FILE_ATTRIBUTE_SYSTEM);
        }

        TEST_METHOD (HiddenReadOnlyProfile_IsCleanedNotRemoved)
        {
            ProfileWithAttributes_IsCleanedNotRemoved(FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_READONLY);
        }
    };
}
