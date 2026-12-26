#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <filesystem>
#include <fstream>
#include <thread>

#include <common/utils/json.h>
#include <keyboardmanager/common/SettingsFile.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    // The engine saves a profile switch (auto-switch, cycle hotkey) with
    // KeyboardManagerSettingsFile::WriteActiveConfiguration and reports success only when it
    // returns true. Every test works in its own folder under the temp folder.
    TEST_CLASS (ActiveConfigurationWriteTests)
    {
    private:
        std::filesystem::path folder;
        std::filesystem::path settingsPath;

        static std::string ReadAll(const std::filesystem::path& path)
        {
            std::ifstream stream(path, std::ios::binary);
            return std::string{ std::istreambuf_iterator<char>{ stream }, std::istreambuf_iterator<char>{} };
        }

        static void WriteAll(const std::filesystem::path& path, const std::string& text)
        {
            std::ofstream stream(path, std::ios::binary | std::ios::trunc);
            stream << text;
        }

        size_t TemporaryFileCount() const
        {
            size_t count = 0;
            for (const auto& entry : std::filesystem::directory_iterator(folder))
            {
                if (entry.path().extension() == L".tmp")
                {
                    ++count;
                }
            }

            return count;
        }

        static constexpr const char* InitialSettings =
            R"({"name":"Keyboard Manager","properties":{"activeConfiguration":{"value":"default"},"keyboardConfigurations":{"value":["default","Work"]},"useNewEditor":{"value":true}},"version":"1"})";

    public:
        TEST_METHOD_INITIALIZE(CreateFolder)
        {
            wchar_t temp[MAX_PATH + 1]{};
            GetTempPathW(MAX_PATH, temp);
            folder = std::filesystem::path(temp) / (L"kbm-active-config-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64()));
            std::filesystem::create_directories(folder);
            settingsPath = folder / L"settings.json";
            WriteAll(settingsPath, InitialSettings);
        }

        TEST_METHOD_CLEANUP(RemoveFolder)
        {
            SetFileAttributesW(settingsPath.c_str(), FILE_ATTRIBUTE_NORMAL);
            std::error_code ec;
            std::filesystem::remove_all(folder, ec);
        }

        TEST_METHOD (ReplacesTheValue_AndKeepsTheOtherProperties)
        {
            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            const auto parsed = json::from_file(settingsPath.wstring());
            Assert::IsTrue(parsed.has_value());
            const auto properties = parsed.value().GetNamedObject(L"properties");
            Assert::AreEqual(std::wstring(L"Work"), std::wstring(properties.GetNamedObject(L"activeConfiguration").GetNamedString(L"value")));
            Assert::AreEqual(2u, properties.GetNamedObject(L"keyboardConfigurations").GetNamedArray(L"value").Size());
            Assert::IsTrue(properties.GetNamedObject(L"useNewEditor").GetNamedBoolean(L"value"));
            Assert::AreEqual(std::wstring(L"Keyboard Manager"), std::wstring(parsed.value().GetNamedString(L"name")));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        // The file cannot be replaced (here: read-only): the switch is reported as not saved, and the
        // previous file is byte for byte what it was.
        TEST_METHOD (WhenTheFileCannotBeReplaced_ReturnsFalse_AndLeavesTheOldFileIntact)
        {
            Assert::IsTrue(SetFileAttributesW(settingsPath.c_str(), FILE_ATTRIBUTE_READONLY) != 0);

            Assert::IsFalse(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            Assert::AreEqual(std::string(InitialSettings), ReadAll(settingsPath));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        // A read-only file cannot be replaced by trying again, so it is not waited for.
        TEST_METHOD (ReadOnlyFile_FailsWithoutWaiting)
        {
            Assert::IsTrue(SetFileAttributesW(settingsPath.c_str(), FILE_ATTRIBUTE_READONLY) != 0);

            const ULONGLONG before = GetTickCount64();
            Assert::IsFalse(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            // Ten tries 50 ms apart would take about 450 ms.
            Assert::IsTrue(GetTickCount64() - before < 300);
        }

        // While the engine waits for a busy file, the editor may save a change to it (a new profile
        // in the list). The engine must then write that newer file with only the active profile
        // changed, not the copy it read before waiting.
        TEST_METHOD (ChangeSavedWhileWaiting_IsKept)
        {
            const HANDLE reader = CreateFileW(settingsPath.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(reader != INVALID_HANDLE_VALUE);
            const std::filesystem::path path = settingsPath;
            std::thread other([reader, path] {
                Sleep(90);

                // Written in place through a second handle (the reader blocks only the rename).
                std::ofstream stream(path, std::ios::binary | std::ios::trunc);
                stream << R"({"name":"Keyboard Manager","properties":{"activeConfiguration":{"value":"default"},"keyboardConfigurations":{"value":["default","Work","Home"]},"useNewEditor":{"value":true}},"version":"1"})";
                stream.close();
                CloseHandle(reader);
            });

            const bool saved = KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work");
            other.join();

            Assert::IsTrue(saved);
            const auto parsed = json::from_file(settingsPath.wstring());
            Assert::IsTrue(parsed.has_value());
            const auto properties = parsed.value().GetNamedObject(L"properties");
            Assert::AreEqual(std::wstring(L"Work"), std::wstring(properties.GetNamedObject(L"activeConfiguration").GetNamedString(L"value")));
            Assert::AreEqual(3u, properties.GetNamedObject(L"keyboardConfigurations").GetNamedArray(L"value").Size());
        }

        // The switch was saved before and only its reload failed (the profile's file cannot be parsed):
        // asking for the same switch again must not replace settings.json once more. The file here is
        // spaced in a way the writer never produces, so any rewrite would change its bytes.
        TEST_METHOD (FileAlreadyNamesTheProfile_IsNotWrittenAgain)
        {
            const std::string spaced = "{ \"name\": \"Keyboard Manager\",\r\n  \"properties\": { \"activeConfiguration\": { \"value\": \"Work\" },\r\n    \"keyboardConfigurations\": { \"value\": [ \"default\", \"Work\" ] } },\r\n  \"version\": \"1\" }\r\n";
            WriteAll(settingsPath, spaced);

            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            Assert::AreEqual(spaced, ReadAll(settingsPath));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        // Nothing has to be written, so a file that cannot be replaced is no failure either: the
        // caller goes on to ask for the reload.
        TEST_METHOD (FileAlreadyNamesTheProfile_ReadOnlyFile_IsReportedAsSaved)
        {
            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));
            const std::string saved = ReadAll(settingsPath);
            Assert::IsTrue(SetFileAttributesW(settingsPath.c_str(), FILE_ATTRIBUTE_READONLY) != 0);

            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            Assert::AreEqual(saved, ReadAll(settingsPath));
        }

        // Only the exact name counts as "already there": another spelling of the same profile is
        // written as asked, as before.
        TEST_METHOD (FileNamesTheProfileInAnotherSpelling_IsWritten)
        {
            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"work"));
            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            const auto parsed = json::from_file(settingsPath.wstring());
            Assert::IsTrue(parsed.has_value());
            Assert::AreEqual(std::wstring(L"Work"), std::wstring(parsed.value().GetNamedObject(L"properties").GetNamedObject(L"activeConfiguration").GetNamedString(L"value")));
        }

        // An activeConfiguration of the wrong shape is not "already there": it is replaced, as before.
        TEST_METHOD (ActiveConfigurationOfTheWrongType_IsReplaced)
        {
            WriteAll(settingsPath, R"({"name":"Keyboard Manager","properties":{"activeConfiguration":"Work","keyboardConfigurations":{"value":["default","Work"]}},"version":"1"})");

            Assert::IsTrue(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            const auto parsed = json::from_file(settingsPath.wstring());
            Assert::IsTrue(parsed.has_value());
            Assert::AreEqual(std::wstring(L"Work"), std::wstring(parsed.value().GetNamedObject(L"properties").GetNamedObject(L"activeConfiguration").GetNamedString(L"value")));
        }

        TEST_METHOD (IsSameProfile_IgnoresLetterCase)
        {
            Assert::IsTrue(KeyboardManagerSettingsFile::IsSameProfile(L"Work", L"work"));
            Assert::IsTrue(KeyboardManagerSettingsFile::IsSameProfile(L"default", L"Default"));
            Assert::IsTrue(KeyboardManagerSettingsFile::IsSameProfile(L"", L""));
            Assert::IsFalse(KeyboardManagerSettingsFile::IsSameProfile(L"Work", L"Work2"));
            Assert::IsFalse(KeyboardManagerSettingsFile::IsSameProfile(L"Work", L""));
        }

        // Review: the module's own files are never profiles, also when a restored or hand-edited
        // settings.json lists one. The same rule as KeyboardManagerSettings.IsReservedProfileFileStem.
        TEST_METHOD (IsReservedProfileName_NamesTheModulesOwnFiles)
        {
            for (const wchar_t* reserved : { L"deviceProfiles", L"DEVICEPROFILES", L"settings", L"Settings", L"profileMetadata", L"editorSettings", L"editorSettings.Work", L"EditorSettingsWork", L"Work.deleting-1234", L"Work.bak", L"." })
            {
                Assert::IsTrue(KeyboardManagerSettingsFile::IsReservedProfileName(reserved), reserved);
            }

            for (const wchar_t* profile : { L"default", L"Work", L"device", L"deviceProfiles2", L"my settings", L"editor", L"" })
            {
                Assert::IsFalse(KeyboardManagerSettingsFile::IsReservedProfileName(profile), profile);
            }
        }

        // What the engine activates or loads: no reserved name, and nothing that is not a file name (a
        // path separator would reach a reserved file all the same).
        TEST_METHOD (IsActivatableProfileName_RefusesReservedNamesAndPaths)
        {
            for (const wchar_t* refused : { L"", L"deviceProfiles", L"settings", L"Work.bak", L"\\deviceProfiles", L"/deviceProfiles", L"sub\\Work", L"..\\Work", L"C:Work", L"Work?", L"Work*", L"Wo\trk" })
            {
                Assert::IsFalse(KeyboardManagerSettingsFile::IsActivatableProfileName(refused), refused);
            }

            for (const wchar_t* profile : { L"default", L"Work", L"My keyboard (home)", L"deviceProfiles2" })
            {
                Assert::IsTrue(KeyboardManagerSettingsFile::IsActivatableProfileName(profile), profile);
            }
        }

        // The cycle hotkey skips a listed name that is reserved, as the engine's predicate does.
        TEST_METHOD (NextProfileInCycle_SkipsAReservedName)
        {
            const std::vector<std::wstring> profiles{ L"default", L"deviceProfiles", L"Home" };
            const auto notReserved = [](const std::wstring& profile) { return KeyboardManagerSettingsFile::IsActivatableProfileName(profile); };
            Assert::AreEqual(std::wstring(L"Home"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"default", notReserved));
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"Home", notReserved));
        }

        // The cycle hotkey: the next listed profile, wrapping around, compared without letter case.
        TEST_METHOD (NextProfileInCycle_GoesToTheNextEntry_AndWrapsAround)
        {
            const std::vector<std::wstring> profiles{ L"default", L"Work", L"Home" };
            const auto all = [](const std::wstring&) { return true; };
            Assert::AreEqual(std::wstring(L"Work"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"default", all));
            Assert::AreEqual(std::wstring(L"Home"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"work", all));
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"Home", all));
        }

        // A listed profile whose file is gone must not stop the cycle in front of the ones after it.
        TEST_METHOD (NextProfileInCycle_SkipsAProfileThatCannotBeActivated)
        {
            const std::vector<std::wstring> profiles{ L"default", L"Work", L"Home" };
            const auto workIsGone = [](const std::wstring& profile) { return profile != L"Work"; };
            Assert::AreEqual(std::wstring(L"Home"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"default", workIsGone));
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"Home", workIsGone));
        }

        TEST_METHOD (NextProfileInCycle_WithNoOtherProfileToGoTo_ReturnsEmpty)
        {
            const auto all = [](const std::wstring&) { return true; };
            const auto none = [](const std::wstring&) { return false; };
            Assert::IsTrue(KeyboardManagerSettingsFile::NextProfileInCycle({}, L"default", all).empty());
            Assert::IsTrue(KeyboardManagerSettingsFile::NextProfileInCycle({ L"default" }, L"default", all).empty());
            Assert::IsTrue(KeyboardManagerSettingsFile::NextProfileInCycle({ L"default", L"Work" }, L"default", none).empty());

            // The same profile listed twice in different case is not "another" profile.
            Assert::IsTrue(KeyboardManagerSettingsFile::NextProfileInCycle({ L"Default", L"default" }, L"default", all).empty());
        }

        // A restored settings backup can leave the same profile in the list twice in different case
        // (the editor shows it once). The cycle must still reach every profile: with the duplicate
        // kept, the step after "work" is looked up at the first "Work", and "Travel" is never reached.
        TEST_METHOD (NextProfileInCycle_SameProfileListedTwiceInDifferentCase_FullCycleVisitsEveryProfile)
        {
            const std::vector<std::wstring> profiles{ L"default", L"Work", L"Home", L"work", L"Travel" };
            const auto all = [](const std::wstring&) { return true; };

            std::vector<std::wstring> visited;
            std::wstring current = L"default";
            for (int step = 0; step < 4; ++step)
            {
                current = KeyboardManagerSettingsFile::NextProfileInCycle(profiles, current, all);
                visited.push_back(current);
            }

            Assert::IsTrue(visited == std::vector<std::wstring>{ L"Work", L"Home", L"Travel", L"default" });

            // Also when the active profile is stored in the second spelling.
            Assert::AreEqual(std::wstring(L"Home"), KeyboardManagerSettingsFile::NextProfileInCycle(profiles, L"work", all));
        }

        // The list as the cycle hotkey reads it from settings.json: an entry that is not a string (a
        // hand edit, a damaged backup) is skipped, as the editor does, and does not fail the read.
        TEST_METHOD (ListedProfiles_SkipsEntriesThatAreNotStrings)
        {
            const auto properties = json::JsonObject::Parse(LR"({"keyboardConfigurations":{"value":["default",null,"Work",7,{"a":1},"Home"]}})");
            Assert::IsTrue(KeyboardManagerSettingsFile::ListedProfiles(properties) == std::vector<std::wstring>{ L"default", L"Work", L"Home" });
        }

        TEST_METHOD (ListedProfiles_WithoutAUsableList_IsEmpty)
        {
            Assert::IsTrue(KeyboardManagerSettingsFile::ListedProfiles(json::JsonObject::Parse(LR"({})")).empty());
            Assert::IsTrue(KeyboardManagerSettingsFile::ListedProfiles(json::JsonObject::Parse(LR"({"keyboardConfigurations":null})")).empty());
            Assert::IsTrue(KeyboardManagerSettingsFile::ListedProfiles(json::JsonObject::Parse(LR"({"keyboardConfigurations":{"value":"Work"}})")).empty());
        }

        // "default" is in the editor's picker also when the list does not name it, so the cycle
        // can go back to it: a list of only named profiles must not be a one-way street.
        TEST_METHOD (NextProfileInCycle_IncludesDefault_WhenTheListDoesNotNameIt)
        {
            const auto all = [](const std::wstring&) { return true; };
            Assert::AreEqual(std::wstring(L"Work"), KeyboardManagerSettingsFile::NextProfileInCycle({ L"Work" }, L"default", all));
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle({ L"Work" }, L"Work", all));
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle({ L"Work", L"Home" }, L"Home", all));
        }

        // The active profile is not in the list (its entry was removed by hand): the cycle starts
        // at the first entry.
        TEST_METHOD (NextProfileInCycle_FromAProfileThatIsNotListed_GoesToTheFirstEntry)
        {
            const auto all = [](const std::wstring&) { return true; };
            Assert::AreEqual(std::wstring(L"default"), KeyboardManagerSettingsFile::NextProfileInCycle({ L"default", L"Work", L"Home" }, L"Gone", all));
        }

        // Another program keeps the file open without delete sharing for the whole call (as a reader
        // that never lets go): same result.
        TEST_METHOD (WhenAReaderNeverReleasesTheFile_ReturnsFalse_AndLeavesTheOldFileIntact)
        {
            const HANDLE reader = CreateFileW(settingsPath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(reader != INVALID_HANDLE_VALUE);

            const bool saved = KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work");
            CloseHandle(reader);

            Assert::IsFalse(saved);
            Assert::AreEqual(std::string(InitialSettings), ReadAll(settingsPath));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        // A reader that has the file open only for a moment does not make the switch fail.
        TEST_METHOD (WaitsForAReaderThatReleasesTheFile)
        {
            const HANDLE reader = CreateFileW(settingsPath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            Assert::IsTrue(reader != INVALID_HANDLE_VALUE);
            std::thread releaser([reader] {
                Sleep(150);
                CloseHandle(reader);
            });

            const bool saved = KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work");
            releaser.join();

            Assert::IsTrue(saved);
            const auto parsed = json::from_file(settingsPath.wstring());
            Assert::IsTrue(parsed.has_value());
            Assert::AreEqual(std::wstring(L"Work"), std::wstring(parsed.value().GetNamedObject(L"properties").GetNamedObject(L"activeConfiguration").GetNamedString(L"value")));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        // A settings.json that cannot be parsed is not written back (that would erase the profile list).
        TEST_METHOD (UnreadableSettings_ReturnsFalse_AndDoesNotTouchTheFile)
        {
            const std::string broken = R"({ "properties": )";
            WriteAll(settingsPath, broken);

            Assert::IsFalse(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            Assert::AreEqual(broken, ReadAll(settingsPath));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }

        TEST_METHOD (MissingSettings_ReturnsFalse_AndCreatesNothing)
        {
            std::filesystem::remove(settingsPath);

            Assert::IsFalse(KeyboardManagerSettingsFile::WriteActiveConfiguration(settingsPath.wstring(), L"Work"));

            Assert::IsFalse(std::filesystem::exists(settingsPath));
            Assert::AreEqual(size_t{ 0 }, TemporaryFileCount());
        }
    };
}
