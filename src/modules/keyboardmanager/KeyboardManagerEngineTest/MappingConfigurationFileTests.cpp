#include "pch.h"

#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <keyboardmanager/common/MappingConfiguration.h>
#include <common/interop/shared_constants.h>
#include <atomic>
#include <filesystem>
#include <fstream>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (MappingConfigurationFileTests)
    {
        struct IsolatedStorage
        {
            std::filesystem::path directory;
            std::wstring eventName;
            winrt::handle event;

            IsolatedStorage()
            {
                static std::atomic<unsigned long> sequence = 0;
                const auto id = std::to_wstring(GetCurrentProcessId()) + L"-" +
                                std::to_wstring(GetTickCount64()) + L"-" + std::to_wstring(++sequence);
                directory = std::filesystem::current_path() / L"artifacts" / L"keyboard-layered" / L"native-refactor" / id;
                std::filesystem::create_directories(directory);
                eventName = L"Local\\PowerToys_KBM_NativeTest_" + id;
                event.attach(CreateEventW(nullptr, FALSE, FALSE, eventName.c_str()));
                Assert::IsTrue(static_cast<bool>(event));
                Assert::AreEqual(DWORD{ WAIT_TIMEOUT }, WaitForSingleObject(event.get(), 0));
            }

            ~IsolatedStorage()
            {
                std::error_code error;
                std::filesystem::remove_all(directory, error);
            }

            void ExpectSignal(bool signaled)
            {
                Assert::AreEqual(signaled ? DWORD{ WAIT_OBJECT_0 } : DWORD{ WAIT_TIMEOUT }, WaitForSingleObject(event.get(), 0));
                Assert::AreEqual(DWORD{ WAIT_TIMEOUT }, WaitForSingleObject(event.get(), 0));
            }
        };

        static Shortcut Chord(DWORD modifier, DWORD action)
        {
            Shortcut result;
            result.SetKey(modifier);
            result.SetKey(action);
            return result;
        }

        static std::string ReadFile(const std::filesystem::path& path)
        {
            std::ifstream file(path, std::ios::binary);
            Assert::IsTrue(file.good());
            return { std::istreambuf_iterator<char>{ file }, std::istreambuf_iterator<char>{} };
        }

    public:
        TEST_METHOD (SaveLoad_RoundTripsEveryRemapTableAndSignalsOnlyIsolatedEvent)
        {
            IsolatedStorage storage;
            MappingConfiguration writer;
            writer.currentConfig = L"roundtrip";
            const auto shortcut = Chord(VK_LCONTROL, 'A');
            const auto target = Chord(VK_LMENU, 'B');
            const std::wstring text = L" \t\u4e2d\u00e9\r\nrepeat repeat  ";
            writer.AddSingleKeyRemap('A', static_cast<DWORD>('B'));
            writer.AddSingleKeyRemap('C', CommonSharedConstants::VK_DISABLED);
            writer.AddSingleKeyRemap('D', target);
            writer.AddSingleKeyAloneRemap(VK_RCONTROL, static_cast<DWORD>(VK_ESCAPE));
            writer.AddSingleKeyAloneRemap(VK_RMENU, target);
            writer.AddSingleKeyToTextRemap('E', text);
            writer.AddOSLevelShortcut(shortcut, target);
            writer.AddOSLevelShortcut(Chord(VK_LCONTROL, 'C'), text);
            writer.AddAppSpecificShortcut(L"MiXeD.ExE", shortcut, static_cast<DWORD>('F'));
            writer.AddAppSpecificShortcut(L"MiXeD.ExE", Chord(VK_LCONTROL, 'D'), text);
            Assert::IsTrue(writer.SaveSettingsToFile(storage.directory.wstring(), storage.eventName));
            storage.ExpectSignal(true);

            const auto source = json::JsonObject::Parse(winrt::to_hstring(ReadFile(storage.directory / L"roundtrip.json")));
            const auto keys = source.GetNamedObject(L"remapKeys").GetNamedArray(L"inProcess");
            Assert::AreEqual(uint32_t{ 5 }, keys.Size());
            size_t alone = 0;
            for (const auto& value : keys)
            {
                const auto key = value.GetObjectW();
                if (key.HasKey(L"condition"))
                {
                    Assert::AreEqual(std::wstring{ L"alone" }, std::wstring{ key.GetNamedString(L"condition") });
                    ++alone;
                }
            }
            Assert::AreEqual(size_t{ 2 }, alone);

            MappingConfiguration reader;
            Assert::IsTrue(reader.LoadSettings(storage.directory.wstring(), L"roundtrip"));
            Assert::IsTrue(reader.IsConfigurationNameResolved());
            Assert::AreEqual(std::wstring{ L"roundtrip" }, reader.currentConfig);
            Assert::AreEqual(size_t{ 3 }, reader.singleKeyReMap.size());
            Assert::AreEqual(DWORD{ 'B' }, std::get<DWORD>(reader.singleKeyReMap.at('A')));
            Assert::AreEqual(CommonSharedConstants::VK_DISABLED, std::get<DWORD>(reader.singleKeyReMap.at('C')));
            Assert::IsTrue(target == std::get<Shortcut>(reader.singleKeyReMap.at('D')));
            Assert::AreEqual(size_t{ 2 }, reader.aloneSingleKeyReMap.size());
            Assert::AreEqual(DWORD{ VK_ESCAPE }, std::get<DWORD>(reader.aloneSingleKeyReMap.at(VK_RCONTROL)));
            Assert::IsTrue(target == std::get<Shortcut>(reader.aloneSingleKeyReMap.at(VK_RMENU)));
            Assert::AreEqual(text, std::get<std::wstring>(reader.singleKeyToTextReMap.at('E')));
            Assert::AreEqual(size_t{ 2 }, reader.osLevelShortcutReMap.size());
            Assert::AreEqual(size_t{ 2 }, reader.osLevelShortcutReMapSortedKeys.size());
            Assert::IsTrue(target == std::get<Shortcut>(reader.osLevelShortcutReMap.at(shortcut).targetShortcut));
            Assert::AreEqual(text, std::get<std::wstring>(reader.osLevelShortcutReMap.at(Chord(VK_LCONTROL, 'C')).targetShortcut));
            const auto& app = reader.appSpecificShortcutReMap.at(L"mixed.exe");
            Assert::AreEqual(size_t{ 2 }, app.size());
            Assert::AreEqual(DWORD{ 'F' }, std::get<DWORD>(app.at(shortcut).targetShortcut));
            Assert::AreEqual(text, std::get<std::wstring>(app.at(Chord(VK_LCONTROL, 'D')).targetShortcut));
            Assert::AreEqual(size_t{ 2 }, reader.appSpecificShortcutReMapSortedKeys.at(L"mixed.exe").size());
            storage.ExpectSignal(false);
            Assert::AreEqual(size_t{ 1 }, static_cast<size_t>(std::distance(std::filesystem::directory_iterator(storage.directory), std::filesystem::directory_iterator{})));
        }

        TEST_METHOD (Load_ChangesConfigurationAndClearsPreviousTables_WithoutSignaling)
        {
            IsolatedStorage storage;
            MappingConfiguration first;
            first.currentConfig = L"first";
            first.AddSingleKeyRemap('A', static_cast<DWORD>('B'));
            first.AddSingleKeyAloneRemap(VK_RCONTROL, static_cast<DWORD>(VK_ESCAPE));
            first.AddSingleKeyToTextRemap('C', L"old");
            first.AddOSLevelShortcut(Chord(VK_LCONTROL, 'A'), static_cast<DWORD>('D'));
            first.AddAppSpecificShortcut(L"old.exe", Chord(VK_LCONTROL, 'B'), static_cast<DWORD>('E'));
            Assert::IsTrue(first.SaveSettingsToFile(storage.directory.wstring(), storage.eventName));
            storage.ExpectSignal(true);
            MappingConfiguration second;
            second.currentConfig = L"second";
            second.AddSingleKeyRemap('Z', static_cast<DWORD>('Y'));
            Assert::IsTrue(second.SaveSettingsToFile(storage.directory.wstring(), storage.eventName));
            storage.ExpectSignal(true);

            MappingConfiguration reader;
            Assert::IsTrue(reader.LoadSettings(storage.directory.wstring(), L"first"));
            Assert::IsTrue(reader.LoadSettings(storage.directory.wstring(), L"second"));
            Assert::AreEqual(std::wstring{ L"second" }, reader.currentConfig);
            Assert::AreEqual(size_t{ 1 }, reader.singleKeyReMap.size());
            Assert::AreEqual(DWORD{ 'Y' }, std::get<DWORD>(reader.singleKeyReMap.at('Z')));
            Assert::IsTrue(reader.aloneSingleKeyReMap.empty());
            Assert::IsTrue(reader.singleKeyToTextReMap.empty());
            Assert::IsTrue(reader.osLevelShortcutReMap.empty());
            Assert::IsTrue(reader.osLevelShortcutReMapSortedKeys.empty());
            Assert::IsTrue(reader.appSpecificShortcutReMap.empty());
            Assert::IsTrue(reader.appSpecificShortcutReMapSortedKeys.empty());
            storage.ExpectSignal(false);

            Assert::IsFalse(reader.LoadSettings(storage.directory.wstring(), L"missing"));
            Assert::IsTrue(reader.IsConfigurationNameResolved());
            Assert::AreEqual(std::wstring{ L"missing" }, reader.currentConfig);
            Assert::AreEqual(size_t{ 1 }, reader.singleKeyReMap.size());
            {
                std::ofstream malformed(storage.directory / L"malformed.json", std::ios::binary);
                malformed << "{invalid json";
            }
            Assert::IsFalse(reader.LoadSettings(storage.directory.wstring(), L"malformed"));
            Assert::AreEqual(std::wstring{ L"malformed" }, reader.currentConfig);
            Assert::AreEqual(size_t{ 1 }, reader.singleKeyReMap.size());
            storage.ExpectSignal(false);
        }

        TEST_METHOD (FailedAtomicReplace_PreservesExistingFileAndDoesNotSignalOrLeaveScratch)
        {
            IsolatedStorage storage;
            MappingConfiguration config;
            config.currentConfig = L"locked";
            config.AddSingleKeyRemap('A', static_cast<DWORD>('B'));
            Assert::IsTrue(config.SaveSettingsToFile(storage.directory.wstring(), storage.eventName));
            storage.ExpectSignal(true);
            const auto path = storage.directory / L"locked.json";
            const auto original = ReadFile(path);
            winrt::handle lock{ CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr) };
            Assert::IsTrue(static_cast<bool>(lock));
            config.AddSingleKeyRemap('C', static_cast<DWORD>('D'));
            Assert::IsFalse(config.SaveSettingsToFile(storage.directory.wstring(), storage.eventName));
            Assert::AreEqual(original, ReadFile(path));
            storage.ExpectSignal(false);
            Assert::AreEqual(size_t{ 1 }, static_cast<size_t>(std::distance(std::filesystem::directory_iterator(storage.directory), std::filesystem::directory_iterator{})));
        }
    };
}
