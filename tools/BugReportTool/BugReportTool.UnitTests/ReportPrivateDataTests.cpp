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
            "        \"TargetApp\": \"private-editor-app-fixture\",\r\n"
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

        // The cleaned form of EditorSettingsJson: no text, program, arguments, folder, URI or app name, and what
        // serves diagnosis is still there
        static void AssertEditorSettingsCleaned(const std::string& editorSettings)
        {
            Assert::IsFalse(Contains(editorSettings, "private-editor-text-fixture"), L"TargetText");
            Assert::IsFalse(Contains(editorSettings, "private-editor-program-fixture"), L"ProgramPath");
            Assert::IsFalse(Contains(editorSettings, "private-editor-args-fixture"), L"ProgramArgs");
            Assert::IsFalse(Contains(editorSettings, "private-editor-folder-fixture"), L"StartInDirectory");
            Assert::IsFalse(Contains(editorSettings, "private-editor-uri-fixture"), L"UriToOpen");
            Assert::IsFalse(Contains(editorSettings, "private-editor-app-fixture"), L"TargetApp");
            Assert::IsFalse(Contains(editorSettings, "private-editor"), L"no fixture value is left under any member");
            Assert::IsTrue(Contains(editorSettings, R"("TargetText":"<private_data>")"));

            Assert::IsTrue(Contains(editorSettings, R"("Id":"fixture-id-1")"), L"the ids stay");
            Assert::IsTrue(Contains(editorSettings, R"("Id":"fixture-id-2")"), L"the ids stay");
            Assert::IsTrue(Contains(editorSettings, R"("OriginalKeys":"113")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("OriginalKeys":"17;65")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("TargetKeys":"17;86")"), L"the key codes stay");
            Assert::IsTrue(Contains(editorSettings, R"("OperationType":1)"), L"the kind of mapping stays");
            Assert::IsTrue(Contains(editorSettings, R"("ActiveProfile":"default")"));
            Assert::IsTrue(Contains(editorSettings, R"("TargetApp":"")"), L"an empty member stays empty: the mapping does not use it");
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

        // The new editor keeps every mapping a second time in editorSettings.json, under other member names than
        // a profile has. The members that hold text, a program, its arguments, a folder, a URI or an app name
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
