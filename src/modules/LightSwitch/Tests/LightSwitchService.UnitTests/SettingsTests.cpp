// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <CppUnitTest.h>
#include "LightSwitchSettings.h"
#include "LightSwitchStateManager.h"
#include "TestSupport.h"
#include <fstream>
#include <future>
#include <tuple>
#include <vector>
#include <wil/resource.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace LightSwitchServiceUnitTests
{
    namespace
    {
        constexpr wchar_t ValidSettings[] = LR"({"name":"LightSwitch","version":"1.0","properties":{"scheduleMode":{"value":"FixedHours","retained":42},"changeSystem":{"value":true},"changeApps":{"value":false},"lightTime":{"value":480},"darkTime":{"value":1200},"futureProperty":{"value":"keep"}},"metadata":"retained"})";

        struct TemporarySettings
        {
            std::wstring path;
            TemporarySettings()
            {
                wchar_t directory[MAX_PATH]{};
                wchar_t name[MAX_PATH]{};
                Assert::IsTrue(GetTempPathW(MAX_PATH, directory) != 0);
                Assert::IsTrue(GetTempFileNameW(directory, L"LSC", 0, name) != 0);
                path = name;
            }
            ~TemporarySettings()
            {
                DeleteFileW(path.c_str());
            }
            void Write(const std::wstring& text)
            {
                std::ofstream stream(path.c_str(), std::ios::binary | std::ios::trunc);
                stream << winrt::to_string(text);
                stream.close();
                Assert::IsFalse(stream.fail());
            }

            std::string Read() const
            {
                std::ifstream stream(path.c_str(), std::ios::binary);
                return { std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>() };
            }
        };

        struct TemporarySettingsDirectory
        {
            std::wstring directory;
            std::wstring path;

            TemporarySettingsDirectory()
            {
                wchar_t temporaryRoot[MAX_PATH]{};
                wchar_t name[MAX_PATH]{};
                Assert::IsTrue(GetTempPathW(MAX_PATH, temporaryRoot) != 0);
                Assert::IsTrue(GetTempFileNameW(temporaryRoot, L"LSW", 0, name) != 0);
                auto reservationCleanup = wil::scope_exit([&]() { DeleteFileW(name); });
                directory = name;
                path = directory + L"\\settings.json";
                Assert::IsTrue(DeleteFileW(directory.c_str()));
                Assert::IsTrue(CreateDirectoryW(directory.c_str(), nullptr));
                reservationCleanup.release();
            }

            ~TemporarySettingsDirectory()
            {
                DeleteFileW(path.c_str());
                RemoveDirectoryW(directory.c_str());
            }
        };

        json::JsonObject SunSettings()
        {
            auto document = json::JsonObject::Parse(ValidSettings);
            const auto properties = document.GetNamedObject(L"properties");
            properties.GetNamedObject(L"scheduleMode").SetNamedValue(L"value", json::value(L"SunsetToSunrise"));
            json::JsonObject latitude;
            latitude.SetNamedValue(L"value", json::value(L"22.3"));
            properties.SetNamedValue(L"latitude", latitude);
            json::JsonObject longitude;
            longitude.SetNamedValue(L"value", json::value(L"114.2"));
            properties.SetNamedValue(L"longitude", longitude);
            return document;
        }

        LightSwitchConfig ParseConfig(const json::JsonObject& document)
        {
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryParseLightSwitchConfig(document, config, error), error.c_str());
            return config;
        }
    }

    TEST_CLASS (SettingsTests)
    {
    public:
        TEST_METHOD (FileWatcherNotifiesTheFirstSettingsWrite)
        {
            TemporarySettingsDirectory file;
            const auto writeSettings = [&](const std::string& contents, DWORD disposition) {
                wil::unique_hfile settings(CreateFileW(file.path.c_str(), GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, disposition, FILE_ATTRIBUTE_NORMAL, nullptr));
                Assert::IsTrue(static_cast<bool>(settings));
                DWORD written = 0;
                Assert::IsTrue(WriteFile(settings.get(), contents.data(), static_cast<DWORD>(contents.size()), &written, nullptr));
                Assert::AreEqual(static_cast<DWORD>(contents.size()), written);
            };
            writeSettings("{\"changed\":0}", CREATE_NEW);
            {
                // Make the first edit distinct even on filesystems with coarse
                // timestamp resolution, without another write after subscribing.
                wil::unique_hfile initial(CreateFileW(file.path.c_str(), FILE_WRITE_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
                Assert::IsTrue(static_cast<bool>(initial));
                SYSTEMTIME earlier{};
                earlier.wYear = 2020;
                earlier.wMonth = earlier.wDay = 1;
                FILETIME lastWrite{};
                Assert::IsTrue(SystemTimeToFileTime(&earlier, &lastWrite));
                Assert::IsTrue(SetFileTime(initial.get(), nullptr, nullptr, &lastWrite));
            }

            wil::unique_handle changed(CreateEventW(nullptr, TRUE, FALSE, nullptr));
            Assert::IsTrue(static_cast<bool>(changed));
            FileWatcher watcher(file.path, [&]() { SetEvent(changed.get()); });

            // Overwrite once without truncating, which could generate a separate
            // first change. There is no priming write or delay after subscribing.
            writeSettings("{\"changed\":1}", OPEN_EXISTING);

            Assert::AreEqual<DWORD>(WAIT_OBJECT_0, WaitForSingleObject(changed.get(), 5000), L"The first settings write must notify its watcher.");
        }

        TEST_METHOD (StartupDefaultsMatchSettingsUIAndAllowTheFirstHotkey)
        {
            Apartment apartment;
            TemporarySettings file;
            Assert::IsTrue(DeleteFileW(file.path.c_str()));
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryInitializeLightSwitchSettings(file.path, config, error), error.c_str());
            Assert::IsTrue(config.scheduleMode == ScheduleMode::Off);
            Assert::IsTrue(config.changeSystem);
            Assert::IsTrue(config.changeApps);
            Assert::AreEqual(480, config.lightTime);
            Assert::AreEqual(1200, config.darkTime);
            Assert::AreEqual(0, config.sunrise_offset);
            Assert::AreEqual(0, config.sunset_offset);
            Assert::AreEqual(L"0.0", config.latitude.c_str());
            Assert::AreEqual(L"0.0", config.longitude.c_str());

            const auto document = json::from_file(file.path);
            Assert::IsTrue(document.has_value());
            Assert::AreEqual(L"LightSwitch", document->GetNamedString(L"name").c_str());
            Assert::IsFalse(document->GetNamedString(L"version").empty());
            const auto properties = document->GetNamedObject(L"properties");
            Assert::AreEqual(16u, properties.Size());
            const auto hotkey = properties.GetNamedObject(L"toggle-theme-hotkey").GetNamedObject(L"value");
            Assert::IsTrue(hotkey.GetNamedBoolean(L"win"));
            Assert::IsTrue(hotkey.GetNamedBoolean(L"ctrl"));
            Assert::IsTrue(hotkey.GetNamedBoolean(L"shift"));
            Assert::IsFalse(hotkey.GetNamedBoolean(L"alt"));
            Assert::AreEqual(68.0, hotkey.GetNamedNumber(L"code"));
            Assert::IsFalse(properties.GetNamedObject(L"enableDarkModeProfile").GetNamedBoolean(L"value"));
            Assert::IsFalse(properties.GetNamedObject(L"enableLightModeProfile").GetNamedBoolean(L"value"));
            Assert::IsTrue(properties.GetNamedObject(L"darkModeProfile").GetNamedString(L"value").empty());
            Assert::IsTrue(properties.GetNamedObject(L"lightModeProfile").GetNamedString(L"value").empty());
            Assert::AreEqual(0.0, properties.GetNamedObject(L"darkModeProfileId").GetNamedNumber(L"value"));
            Assert::AreEqual(0.0, properties.GetNamedObject(L"lightModeProfileId").GetNamedNumber(L"value"));

            bool systemLight = true;
            bool appsLight = true;
            int writes = 0;
            LightSwitchStateManagerDependencies dependencies;
            dependencies.loadSettings = [&](LightSwitchConfig& loaded, std::wstring& loadError) {
                const auto saved = json::from_file(file.path);
                return saved && TryParseLightSwitchConfig(*saved, loaded, loadError);
            };
            dependencies.readTheme = [&](bool system, bool& light) -> LSTATUS {
                light = system ? systemLight : appsLight;
                return ERROR_SUCCESS;
            };
            dependencies.writeTheme = [&](bool system, bool light) -> LSTATUS {
                (system ? systemLight : appsLight) = light;
                ++writes;
                return ERROR_SUCCESS;
            };
            dependencies.localTime = []() { return SYSTEMTIME{}; };
            dependencies.readNightLight = []() { return false; };
            dependencies.notifyThemeChanged = [](bool) {};
            dependencies.updateSunTimes = [](const LightSwitchConfig&, const SYSTEMTIME&) { return std::pair{ 480, 1200 }; };
            LightSwitchStateManager manager(std::move(dependencies));
            manager.SyncInitialThemeState();
            Assert::AreEqual(0, writes);
            Assert::IsTrue(manager.ToggleTheme().success);
            Assert::AreEqual(2, writes);
            Assert::IsFalse(systemLight);
            Assert::IsFalse(appsLight);
        }

        TEST_METHOD (StartupPreservesExistingSettingsIncludingUnknownFields)
        {
            TemporarySettings file;
            file.Write(ValidSettings);
            const auto original = file.Read();
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryInitializeLightSwitchSettings(file.path, config, error), error.c_str());
            Assert::IsTrue(config.scheduleMode == ScheduleMode::FixedHours);
            Assert::IsTrue(config.changeSystem);
            Assert::IsFalse(config.changeApps);
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (StartupDoesNotReplaceUnreadableSettings)
        {
            TemporarySettings file;
            file.Write(ValidSettings);
            const auto original = file.Read();
            wil::unique_hfile locked(CreateFileW(file.path.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
            Assert::IsTrue(static_cast<bool>(locked));
            LightSwitchConfig config;
            config.lightTime = 123;
            std::wstring error;
            Assert::IsFalse(TryInitializeLightSwitchSettings(file.path, config, error));
            Assert::IsFalse(error.empty());
            Assert::AreEqual(123, config.lightTime);
            locked.reset();
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (StartupReadsSettingsWhileAnotherHandleHasDeleteAccess)
        {
            TemporarySettings file;
            file.Write(ValidSettings);
            const auto original = file.Read();
            wil::unique_hfile publisher(CreateFileW(file.path.c_str(), DELETE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
            Assert::IsTrue(static_cast<bool>(publisher));
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryInitializeLightSwitchSettings(file.path, config, error), error.c_str());
            Assert::IsTrue(config.scheduleMode == ScheduleMode::FixedHours);
            Assert::IsTrue(config.changeSystem);
            Assert::IsFalse(config.changeApps);
            publisher.reset();
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (StartupDoesNotTreatAMissingParentAsAMissingSettingsFile)
        {
            TemporarySettings file;
            Assert::IsTrue(DeleteFileW(file.path.c_str()));
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsFalse(TryInitializeLightSwitchSettings(file.path + L"\\settings.json", config, error));
            Assert::IsFalse(error.empty());
            Assert::AreEqual(INVALID_FILE_ATTRIBUTES, GetFileAttributesW(file.path.c_str()));
        }

        TEST_METHOD (ConcurrentStartupPublishesACompleteSettingsFile)
        {
            Apartment apartment;
            TemporarySettings file;
            Assert::IsTrue(DeleteFileW(file.path.c_str()));
            std::promise<void> start;
            auto ready = start.get_future().share();
            std::vector<std::future<std::wstring>> operations;
            for (int index = 0; index < 12; ++index)
            {
                operations.push_back(std::async(std::launch::async, [&, ready]() {
                    ready.wait();
                    LightSwitchConfig config;
                    std::wstring error;
                    if (!TryInitializeLightSwitchSettings(file.path, config, error))
                        return error.empty() ? std::wstring{ L"Initialization failed without an error message." } : error;
                    return config.scheduleMode == ScheduleMode::Off && config.changeSystem && config.changeApps ?
                               std::wstring{} : std::wstring{ L"The published default configuration is inconsistent." };
                }));
            }
            start.set_value();
            for (auto& operation : operations)
            {
                const auto error = operation.get();
                Assert::IsTrue(error.empty(), error.c_str());
            }
            Assert::IsTrue(json::from_file(file.path).has_value());
            WIN32_FIND_DATAW entry{};
            const auto leftover = FindFirstFileW((file.path + L".init.*").c_str(), &entry);
            if (leftover != INVALID_HANDLE_VALUE)
                FindClose(leftover);
            Assert::IsTrue(leftover == INVALID_HANDLE_VALUE);
        }

        TEST_METHOD (ParsesExistingSettingsWithoutChangingTheSchema)
        {
            Apartment apartment;
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryParseLightSwitchConfig(json::JsonObject::Parse(ValidSettings), config, error));
            Assert::IsTrue(config.scheduleMode == ScheduleMode::FixedHours);
            Assert::IsTrue(config.changeSystem);
            Assert::IsFalse(config.changeApps);
            Assert::AreEqual(480, config.lightTime);
            Assert::AreEqual(1200, config.darkTime);
        }

        TEST_METHOD (InvalidSettingsDoNotProduceAPartialConfiguration)
        {
            Apartment apartment;
            auto document = json::JsonObject::Parse(ValidSettings);
            document.GetNamedObject(L"properties").GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1.5));
            LightSwitchConfig config;
            config.lightTime = 123;
            std::wstring error;
            Assert::IsFalse(TryParseLightSwitchConfig(document, config, error));
            Assert::AreEqual(123, config.lightTime);
            Assert::IsFalse(error.empty());
            document.GetNamedObject(L"properties").GetNamedObject(L"scheduleMode").SetNamedValue(L"value", json::value(L"unknown"));
            Assert::IsFalse(TryParseLightSwitchConfig(document, config, error));
        }

        TEST_METHOD (MissingThemeTargetsAreNotGuessed)
        {
            Apartment apartment;
            auto document = json::JsonObject::Parse(ValidSettings);
            document.GetNamedObject(L"properties").Remove(L"changeApps");
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsFalse(TryParseLightSwitchConfig(document, config, error));
            TemporarySettings file;
            file.Write(document.Stringify().c_str());
            const auto original = file.Read();
            Assert::IsFalse(TryInitializeLightSwitchSettings(file.path, config, error));
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (SchedulePatchRetainsUnrelatedFieldsAndCanBeReadBack)
        {
            Apartment apartment;
            TemporarySettings file;
            file.Write(ValidSettings);
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, config, error), error.c_str());
            Assert::IsTrue(config.scheduleMode == ScheduleMode::Off);
            const auto saved = json::from_file(file.path);
            Assert::IsTrue(saved.has_value());
            Assert::IsTrue(HasSameEffectiveLightSwitchSettings(ParseConfig(*saved), config));
            Assert::AreEqual(L"retained", saved->GetNamedString(L"metadata").c_str());
            const auto properties = saved->GetNamedObject(L"properties");
            Assert::AreEqual(L"keep", properties.GetNamedObject(L"futureProperty").GetNamedString(L"value").c_str());
            Assert::AreEqual(42.0, properties.GetNamedObject(L"scheduleMode").GetNamedNumber(L"retained"));
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, config, error));
            Assert::AreEqual(saved->Stringify().c_str(), json::from_file(file.path)->Stringify().c_str());
        }

        TEST_METHOD (MalformedSettingsAreNotReplacedByDefaults)
        {
            TemporarySettings file;
            file.Write(L"not json");
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsFalse(TryInitializeLightSwitchSettings(file.path, config, error));
            Assert::AreEqual("not json", file.Read().c_str());
            Assert::IsFalse(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, config, error));
            std::ifstream input(file.path.c_str(), std::ios::binary);
            const std::string remaining{ std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>() };
            Assert::AreEqual("not json", remaining.c_str());
        }

        TEST_METHOD (SunTimesSavePreservesLatestFieldsAndPropertyMetadata)
        {
            Apartment apartment;
            TemporarySettings file;
            auto document = SunSettings();
            const auto expected = ParseConfig(document);
            document.SetNamedValue(L"metadata", json::value(L"latest metadata"));
            const auto properties = document.GetNamedObject(L"properties");
            properties.GetNamedObject(L"futureProperty").SetNamedValue(L"value", json::value(L"latest future value"));
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"retained", json::value(L"light metadata"));
            properties.GetNamedObject(L"darkTime").SetNamedValue(L"retained", json::value(L"dark metadata"));
            // Cache values may have changed without invalidating the calculation.
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(490));
            file.Write(document.Stringify().c_str());
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Saved, error.c_str());
            Assert::AreEqual(500, saved.lightTime);
            Assert::AreEqual(1210, saved.darkTime);
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(500));
            properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1210));
            Assert::IsTrue(HasSameEffectiveLightSwitchSettings(ParseConfig(document), saved));
            Assert::AreEqual(document.Stringify().c_str(), json::from_file(file.path)->Stringify().c_str());
        }

        TEST_METHOD (SunTimesSaveAddsMissingCacheProperties)
        {
            Apartment apartment;
            TemporarySettings file;
            auto document = SunSettings();
            document.GetNamedObject(L"properties").Remove(L"lightTime");
            document.GetNamedObject(L"properties").Remove(L"darkTime");
            const auto expected = ParseConfig(document);
            file.Write(document.Stringify().c_str());
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Saved, error.c_str());
            const auto properties = json::from_file(file.path)->GetNamedObject(L"properties");
            Assert::AreEqual(500.0, properties.GetNamedObject(L"lightTime").GetNamedNumber(L"value"));
            Assert::AreEqual(1210.0, properties.GetNamedObject(L"darkTime").GetNamedNumber(L"value"));
        }

        TEST_METHOD (UnchangedSunTimesDoNotRequireWriteOrDeleteAccess)
        {
            Apartment apartment;
            TemporarySettings file;
            const auto document = SunSettings();
            const auto expected = ParseConfig(document);
            file.Write(document.Stringify().c_str());
            const auto original = file.Read();
            wil::unique_hfile reader(CreateFileW(file.path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
            Assert::IsTrue(static_cast<bool>(reader));
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, expected.lightTime, expected.darkTime, saved, error) == SunTimesSaveResult::Saved, error.c_str());
            reader.reset();
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (SunCalculationCannotUndoALaterCliScheduleDisable)
        {
            Apartment apartment;
            TemporarySettings file;
            const auto document = SunSettings();
            const auto expected = ParseConfig(document);
            file.Write(document.Stringify().c_str());
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, saved, error), error.c_str());
            const auto disabled = file.Read();
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Superseded);
            Assert::IsTrue(error.empty());
            Assert::AreEqual(disabled, file.Read());
            Assert::IsTrue(ParseConfig(*json::from_file(file.path)).scheduleMode == ScheduleMode::Off);
        }

        TEST_METHOD (CliScheduleDisableRetainsAnEarlierSolarCacheSave)
        {
            Apartment apartment;
            TemporarySettings file;
            const auto document = SunSettings();
            const auto expected = ParseConfig(document);
            file.Write(document.Stringify().c_str());
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Saved, error.c_str());
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, saved, error), error.c_str());
            Assert::IsTrue(saved.scheduleMode == ScheduleMode::Off);
            Assert::AreEqual(500, saved.lightTime);
            Assert::AreEqual(1210, saved.darkTime);
        }

        TEST_METHOD (SunTimesSaveSkipsSupersededEffectiveSettings)
        {
            Apartment apartment;
            const std::vector<std::pair<std::wstring, json::JsonValue>> edits{
                { L"scheduleMode", json::value(L"FixedHours") },
                { L"scheduleMode", json::value(L"FollowNightLight") },
                { L"latitude", json::value(L"23.3") },
                { L"longitude", json::value(L"115.2") },
                { L"sunrise_offset", json::value(1) },
                { L"sunset_offset", json::value(-1) },
                { L"changeSystem", json::value(false) },
                { L"changeApps", json::value(true) },
            };
            const auto expected = ParseConfig(SunSettings());
            for (const auto& [name, value] : edits)
            {
                TemporarySettings file;
                auto document = SunSettings();
                json::JsonObject property;
                property.SetNamedValue(L"value", value);
                document.GetNamedObject(L"properties").SetNamedValue(name, property);
                file.Write(document.Stringify().c_str());
                const auto original = file.Read();
                LightSwitchConfig saved;
                std::wstring error = L"previous error";
                Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Superseded, name.c_str());
                Assert::IsTrue(error.empty());
                Assert::AreEqual(original, file.Read());
            }
        }

        TEST_METHOD (SunTimesSaveDoesNotReplaceMalformedOrUnreadableSettings)
        {
            Apartment apartment;
            TemporarySettings file;
            const auto document = SunSettings();
            const auto expected = ParseConfig(document);
            LightSwitchConfig saved;
            std::wstring error;
            file.Write(L"not json");
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Failed);
            Assert::IsFalse(error.empty());
            Assert::AreEqual("not json", file.Read().c_str());

            file.Write(document.Stringify().c_str());
            const auto original = file.Read();
            wil::unique_hfile reader(CreateFileW(file.path.c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
            Assert::IsTrue(static_cast<bool>(reader));
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Failed);
            Assert::IsFalse(error.empty());
            reader.reset();
            Assert::AreEqual(original, file.Read());
        }

        TEST_METHOD (SunTimesSaveReportsAReplacementFailureWithoutChangingTheFile)
        {
            Apartment apartment;
            TemporarySettings file;
            const auto document = SunSettings();
            const auto expected = ParseConfig(document);
            file.Write(document.Stringify().c_str());
            const auto original = file.Read();
            wil::unique_hfile reader(CreateFileW(file.path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr));
            Assert::IsTrue(static_cast<bool>(reader));
            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, expected, 500, 1210, saved, error) == SunTimesSaveResult::Failed);
            Assert::IsFalse(error.empty());
            reader.reset();
            Assert::AreEqual(original, file.Read());
            WIN32_FIND_DATAW entry{};
            const auto leftover = FindFirstFileW((file.path + L".sun.*").c_str(), &entry);
            if (leftover != INVALID_HANDLE_VALUE)
                FindClose(leftover);
            Assert::IsTrue(leftover == INVALID_HANDLE_VALUE);
        }

        TEST_METHOD (EffectiveSettingsIgnoreOnlyDerivedSunTimes)
        {
            LightSwitchConfig left;
            left.scheduleMode = ScheduleMode::SunsetToSunrise;
            auto right = left;
            ++right.lightTime;
            Assert::IsTrue(HasSameEffectiveLightSwitchSettings(left, right));
            ++right.sunrise_offset;
            Assert::IsFalse(HasSameEffectiveLightSwitchSettings(left, right));
            left.scheduleMode = ScheduleMode::FixedHours;
            right = left;
            ++right.lightTime;
            Assert::IsFalse(HasSameEffectiveLightSwitchSettings(left, right));
        }

        TEST_METHOD (RoundTripThroughSunsetToSunriseRestoresManualFixedHoursAndSchedulesDarkMode)
        {
            Apartment apartment;
            TemporarySettings file;
            auto document = SunSettings();
            const auto properties = document.GetNamedObject(L"properties");
            properties.GetNamedObject(L"scheduleMode").SetNamedValue(L"value", json::value(L"FixedHours"));
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(450));
            properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1185));
            file.Write(document.Stringify().c_str());

            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::SunsetToSunrise, saved, error), error.c_str());
            Assert::IsTrue(saved.scheduleMode == ScheduleMode::SunsetToSunrise);
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(450));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1185));

            // Simulate polar day/night where the service caches identical sunrise and sunset minutes.
            Assert::IsTrue(SaveLightSwitchSunTimes(file.path, saved, 420, 420, saved, error) == SunTimesSaveResult::Saved, error.c_str());
            Assert::AreEqual(420, saved.lightTime);
            Assert::AreEqual(420, saved.darkTime);
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(450));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1185));

            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
            Assert::IsTrue(saved.scheduleMode == ScheduleMode::FixedHours);
            Assert::AreEqual(450, saved.lightTime);
            Assert::AreEqual(1185, saved.darkTime);
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(450));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1185));

            bool systemLight = true;
            bool appsLight = true;
            SYSTEMTIME now{};
            now.wYear = 2026;
            now.wMonth = 12;
            now.wDay = 24;
            now.wHour = 20;
            now.wMinute = 0;

            LightSwitchStateManagerDependencies dependencies;
            dependencies.loadSettings = [&](LightSwitchConfig& loaded, std::wstring& loadError) {
                const auto current = json::from_file(file.path);
                return current && TryParseLightSwitchConfig(*current, loaded, loadError);
            };
            dependencies.readTheme = [&](bool system, bool& light) -> LSTATUS {
                light = system ? systemLight : appsLight;
                return ERROR_SUCCESS;
            };
            dependencies.writeTheme = [&](bool system, bool light) -> LSTATUS {
                (system ? systemLight : appsLight) = light;
                return ERROR_SUCCESS;
            };
            dependencies.localTime = [&]() { return now; };
            dependencies.readNightLight = []() { return false; };
            dependencies.notifyThemeChanged = [](bool) {};
            dependencies.updateSunTimes = [](const LightSwitchConfig&, const SYSTEMTIME&) { return std::pair{ 420, 420 }; };

            LightSwitchStateManager manager(std::move(dependencies));
            Assert::IsTrue(manager.OnSettingsChanged().success);
            Assert::IsFalse(systemLight);

            now.wHour = 12;
            now.wMinute = 0;
            manager.OnTick();
            Assert::IsTrue(systemLight);
        }

        TEST_METHOD (LegacySunsetToSunriseDoesNotTurnSolarCacheIntoFixedHours)
        {
            Apartment apartment;
            for (const auto& [cachedLight, cachedDark] : std::vector<std::pair<int, int>>{ { 367, 1105 }, { 420, 420 } })
            {
                for (const bool throughOff : { false, true })
                {
                    TemporarySettings file;
                    auto document = SunSettings();
                    const auto properties = document.GetNamedObject(L"properties");
                    properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(cachedLight));
                    properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(cachedDark));
                    file.Write(document.Stringify().c_str());

                    LightSwitchConfig saved;
                    std::wstring error;
                    if (throughOff)
                    {
                        Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, saved, error), error.c_str());
                        Assert::IsTrue(saved.fixedLightTime == std::optional<int>(-1));
                        Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(-1));
                    }

                    Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
                    Assert::IsTrue(saved.scheduleMode == ScheduleMode::FixedHours);
                    Assert::AreEqual(480, saved.lightTime);
                    Assert::AreEqual(1200, saved.darkTime);
                    Assert::IsTrue(saved.fixedLightTime == std::optional<int>(480));
                    Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1200));
                }
            }
        }

        TEST_METHOD (OptionalFixedTimesValidateIntegerValuesAndAcceptNull)
        {
            Apartment apartment;
            auto document = json::JsonObject::Parse(ValidSettings);
            document.GetNamedObject(L"properties").SetNamedValue(L"fixedLightTime", json::JsonValue::CreateNullValue());
            LightSwitchConfig config;
            std::wstring error;
            Assert::IsTrue(TryParseLightSwitchConfig(document, config, error), error.c_str());
            Assert::IsFalse(config.fixedLightTime.has_value());

            json::JsonObject invalid;
            invalid.SetNamedValue(L"value", json::value(1.5));
            document.GetNamedObject(L"properties").SetNamedValue(L"fixedLightTime", invalid);
            config.lightTime = 123;
            Assert::IsFalse(TryParseLightSwitchConfig(document, config, error));
            Assert::AreEqual(123, config.lightTime);
            Assert::IsFalse(error.empty());
        }

        TEST_METHOD (PartialFixedTimesKeepExplicitBoundaryWhenMissingBoundaryFallbackCollides)
        {
            Apartment apartment;
            const std::vector<std::tuple<std::optional<int>, std::optional<int>, int, int>> cases{
                { std::nullopt, 480, 1200, 480 },
                { 1200, std::nullopt, 1200, 480 },
            };
            for (const auto& [fixedLight, fixedDark, expectedLight, expectedDark] : cases)
            {
                TemporarySettings file;
                auto document = SunSettings();
                const auto properties = document.GetNamedObject(L"properties");
                properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(367));
                properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1105));
                if (fixedLight.has_value())
                {
                    json::JsonObject property;
                    property.SetNamedValue(L"value", json::value(*fixedLight));
                    properties.SetNamedValue(L"fixedLightTime", property);
                }
                if (fixedDark.has_value())
                {
                    json::JsonObject property;
                    property.SetNamedValue(L"value", json::value(*fixedDark));
                    properties.SetNamedValue(L"fixedDarkTime", property);
                }
                file.Write(document.Stringify().c_str());

                LightSwitchConfig saved;
                std::wstring error;
                Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
                Assert::AreEqual(expectedLight, saved.lightTime);
                Assert::AreEqual(expectedDark, saved.darkTime);
                Assert::IsTrue(saved.fixedLightTime == std::optional<int>(expectedLight));
                Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(expectedDark));
            }
        }

        TEST_METHOD (OutOfRangeStoredFixedTimeDoesNotPullSolarCacheIntoFixedHours)
        {
            Apartment apartment;
            TemporarySettings file;
            auto document = SunSettings();
            const auto properties = document.GetNamedObject(L"properties");
            properties.GetNamedObject(L"scheduleMode").SetNamedValue(L"value", json::value(L"Off"));
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(367));
            properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1105));
            json::JsonObject invalidFixedLight;
            invalidFixedLight.SetNamedValue(L"value", json::value(-1));
            properties.SetNamedValue(L"fixedLightTime", invalidFixedLight);
            json::JsonObject validFixedDark;
            validFixedDark.SetNamedValue(L"value", json::value(1185));
            properties.SetNamedValue(L"fixedDarkTime", validFixedDark);
            file.Write(document.Stringify().c_str());

            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
            Assert::AreEqual(480, saved.lightTime);
            Assert::AreEqual(1185, saved.darkTime);
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(480));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1185));
        }

        TEST_METHOD (LegacySunsetToSunriseWithoutLocationPreservesValidManualHours)
        {
            Apartment apartment;
            for (const bool throughOff : { false, true })
            {
                TemporarySettings file;
                auto document = SunSettings();
                const auto properties = document.GetNamedObject(L"properties");
                properties.GetNamedObject(L"latitude").SetNamedValue(L"value", json::value(L"0.0"));
                properties.GetNamedObject(L"longitude").SetNamedValue(L"value", json::value(L"0.0"));
                properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(450));
                properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1185));
                file.Write(document.Stringify().c_str());

                LightSwitchConfig saved;
                std::wstring error;
                if (throughOff)
                {
                    Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, saved, error), error.c_str());
                    Assert::IsFalse(saved.fixedLightTime.has_value());
                    Assert::IsFalse(saved.fixedDarkTime.has_value());
                }

                Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
                Assert::AreEqual(450, saved.lightTime);
                Assert::AreEqual(1185, saved.darkTime);
                Assert::IsTrue(saved.fixedLightTime == std::optional<int>(450));
                Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(1185));
            }
        }

        TEST_METHOD (DisablingLegacySolarKeepsUnsetFallbackDistinguishableForOneSidedEdit)
        {
            Apartment apartment;
            TemporarySettings file;
            auto document = SunSettings();
            const auto properties = document.GetNamedObject(L"properties");
            properties.GetNamedObject(L"lightTime").SetNamedValue(L"value", json::value(367));
            properties.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(1105));
            file.Write(document.Stringify().c_str());

            LightSwitchConfig saved;
            std::wstring error;
            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::Off, saved, error), error.c_str());
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(-1));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(-1));

            // Simulate user setting only the dark boundary to 08:00 (480) while Off.
            auto afterOff = json::from_file(file.path);
            Assert::IsTrue(afterOff.has_value());
            const auto afterProps = afterOff->GetNamedObject(L"properties");
            afterProps.GetNamedObject(L"darkTime").SetNamedValue(L"value", json::value(480));
            afterProps.GetNamedObject(L"fixedDarkTime").SetNamedValue(L"value", json::value(480));
            file.Write(afterOff->Stringify().c_str());

            Assert::IsTrue(TryPatchLightSwitchScheduleMode(file.path, ScheduleMode::FixedHours, saved, error), error.c_str());
            Assert::AreEqual(1200, saved.lightTime);
            Assert::AreEqual(480, saved.darkTime);
            Assert::IsTrue(saved.fixedLightTime == std::optional<int>(1200));
            Assert::IsTrue(saved.fixedDarkTime == std::optional<int>(480));
        }
    };
}
