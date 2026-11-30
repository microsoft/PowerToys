// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include <CppUnitTest.h>
#include "ThemeHelper.h"
#include <array>
#include <atomic>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace LightSwitchServiceUnitTests
{
    namespace
    {
        struct TemporaryRegistryKey
        {
            HKEY key = nullptr;
            std::wstring path;
            TemporaryRegistryKey()
            {
                static std::atomic<unsigned long> sequence{ 0 };
                path = L"Software\\Microsoft\\PowerToys\\LightSwitchUnitTests\\" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(++sequence);
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegCreateKeyExW(HKEY_CURRENT_USER, path.c_str(), 0, nullptr, 0, KEY_QUERY_VALUE | KEY_SET_VALUE, nullptr, &key, nullptr));
            }
            ~TemporaryRegistryKey()
            {
                if (key)
                    RegCloseKey(key);
                RegDeleteTreeW(HKEY_CURRENT_USER, path.c_str());
            }
        };

        void SetDword(HKEY key, const wchar_t* name, DWORD value)
        {
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(key, name, 0, REG_DWORD, reinterpret_cast<const BYTE*>(&value), sizeof(value)));
        }

        LSTATUS GetDword(HKEY key, const wchar_t* name, DWORD& value)
        {
            DWORD size = sizeof(value);
            return RegGetValueW(key, nullptr, name, RRF_RT_REG_DWORD, nullptr, &value, &size);
        }
    }

    TEST_CLASS (ThemeHelperTests)
    {
    public:
        TEST_METHOD (ThemeValuesCanBeWrittenAndVerifiedWithoutBroadcasting)
        {
            TemporaryRegistryKey registry;
            bool light = false;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::WriteThemeValue(registry.key, L"Theme", true));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::ReadThemeValue(registry.key, L"Theme", light));
            Assert::IsTrue(light);
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::WriteThemeValue(registry.key, L"Theme", false));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::ReadThemeValue(registry.key, L"Theme", light));
            Assert::IsFalse(light);
        }

        TEST_METHOD (MissingValuesDoNotGuessLightOrModifyTheOutput)
        {
            TemporaryRegistryKey registry;
            bool light = false;
            Assert::AreEqual<LSTATUS>(ERROR_FILE_NOT_FOUND, LightSwitchThemeHelpers::ReadThemeValue(registry.key, L"Missing", light));
            Assert::IsFalse(light);
        }

        TEST_METHOD (InvalidTypesAndValuesAreRejected)
        {
            TemporaryRegistryKey registry;
            DWORD value = 2;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Theme", 0, REG_DWORD, reinterpret_cast<const BYTE*>(&value), sizeof(value)));
            bool light = true;
            Assert::AreEqual<LSTATUS>(ERROR_INVALID_DATA, LightSwitchThemeHelpers::ReadThemeValue(registry.key, L"Theme", light));
            Assert::IsTrue(light);
            const wchar_t text[] = L"light";
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Theme", 0, REG_SZ, reinterpret_cast<const BYTE*>(text), sizeof(text)));
            Assert::IsTrue(LightSwitchThemeHelpers::ReadThemeValue(registry.key, L"Theme", light) != ERROR_SUCCESS);
        }

        TEST_METHOD (ReadOnlyKeysReportWriteFailures)
        {
            TemporaryRegistryKey registry;
            HKEY readOnly = nullptr;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegOpenKeyExW(HKEY_CURRENT_USER, registry.path.c_str(), 0, KEY_QUERY_VALUE, &readOnly));
            const auto result = LightSwitchThemeHelpers::WriteThemeValue(readOnly, L"Theme", true);
            RegCloseKey(readOnly);
            Assert::AreEqual<LSTATUS>(ERROR_ACCESS_DENIED, result);
        }

        TEST_METHOD (AccentColorIsSavedForLightAndRestoredForDark)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"ColorPrevalence", 1);
            SetDword(personalization.key, L"SystemUsesLightTheme", 1);
            DWORD value = 0;

            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, false, true));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(0, value);

            // Reapplying light must not replace the saved choice with the light theme's 0.
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, true, true));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
            Assert::AreEqual<DWORD>(1, value);

            SetDword(personalization.key, L"SystemUsesLightTheme", 0);
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, true, false));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(1, value);
            Assert::AreEqual<LSTATUS>(ERROR_FILE_NOT_FOUND, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
        }

        TEST_METHOD (AccentColorIsOnlyRestoredWhenLeavingLight)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"ColorPrevalence", 0);
            SetDword(personalization.key, L"SystemUsesLightTheme", 0);
            SetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, 1);
            DWORD value = 1;

            // Reapplying dark keeps a choice the user made while dark.
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, false, false));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(0, value);

            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegDeleteValueW(state.key, SAVED_COLOR_PREVALENCE_VALUE));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, true, false));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(0, value);
        }

        TEST_METHOD (AccentColorIsNotRestoredUntilWindowsConfirmsDark)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"ColorPrevalence", 0);
            SetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, 1);
            DWORD value = 1;

            // Another editor switched back to light, or the theme cannot be read.
            for (const bool missingTheme : { false, true })
            {
                if (missingTheme)
                    Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegDeleteValueW(personalization.key, L"SystemUsesLightTheme"));
                else
                    SetDword(personalization.key, L"SystemUsesLightTheme", 1);
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, true, false));
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
                Assert::AreEqual<DWORD>(0, value);
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
                Assert::AreEqual<DWORD>(1, value);
            }
        }

        TEST_METHOD (AccentColorChangedWhileLightIsKept)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"ColorPrevalence", 1);
            SetDword(personalization.key, L"SystemUsesLightTheme", 0);
            SetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, 0);
            DWORD value = 0;

            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, true, false));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(1, value);
            Assert::AreEqual<LSTATUS>(ERROR_FILE_NOT_FOUND, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
        }

        TEST_METHOD (DarkThemeDiscardsTheSavedAccentColor)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"SystemUsesLightTheme", 1);
            SetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, 1);
            DWORD value = 0;

            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::DiscardSavedColorPrevalenceIfDark(personalization.key, state.key));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
            Assert::AreEqual<DWORD>(1, value);

            SetDword(personalization.key, L"SystemUsesLightTheme", 0);
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::DiscardSavedColorPrevalenceIfDark(personalization.key, state.key));
                Assert::AreEqual<LSTATUS>(ERROR_FILE_NOT_FOUND, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
            }
        }

        TEST_METHOD (UnknownPreviousThemeClearsAccentColorWithoutSaving)
        {
            TemporaryRegistryKey personalization;
            TemporaryRegistryKey state;
            SetDword(personalization.key, L"ColorPrevalence", 1);
            SetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, 0);
            DWORD value = 1;

            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, state.key, std::nullopt, true));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(0, value);
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(state.key, SAVED_COLOR_PREVALENCE_VALUE, value));
            Assert::AreEqual<DWORD>(0, value);

            SetDword(personalization.key, L"ColorPrevalence", 1);
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::UpdateColorPrevalence(personalization.key, nullptr, false, true));
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, GetDword(personalization.key, L"ColorPrevalence", value));
            Assert::AreEqual<DWORD>(0, value);
        }

        TEST_METHOD (NightLightBinaryValuesDistinguishOnAndOff)
        {
            TemporaryRegistryKey registry;
            std::array<BYTE, 25> data{};
            for (const bool expected : { true, false })
            {
                data[23] = expected ? 0x10 : 0;
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_BINARY, data.data(), static_cast<DWORD>(data.size())));
                bool enabled = !expected;
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled));
                Assert::AreEqual(expected, enabled);
            }

            data[23] = 0x10;
            data[24] = 1;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_BINARY, data.data(), static_cast<DWORD>(data.size())));
            bool enabled = true;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled));
            Assert::IsFalse(enabled);
        }

        TEST_METHOD (MissingNightLightDataDoesNotInventAnOffState)
        {
            TemporaryRegistryKey registry;
            for (const bool initial : { false, true })
            {
                bool enabled = initial;
                Assert::AreEqual<LSTATUS>(ERROR_FILE_NOT_FOUND, LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled));
                Assert::AreEqual(initial, enabled);
            }
        }

        TEST_METHOD (WrongTypeAndTruncatedNightLightDataPreserveTheOutput)
        {
            TemporaryRegistryKey registry;
            const wchar_t text[] = L"Night Light enabled";
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_SZ, reinterpret_cast<const BYTE*>(text), sizeof(text)));
            bool enabled = true;
            Assert::IsTrue(LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled) != ERROR_SUCCESS);
            Assert::IsTrue(enabled);

            std::array<BYTE, 24> truncated{};
            truncated[23] = 0x10;
            for (const DWORD size : { DWORD{ 0 }, static_cast<DWORD>(truncated.size()) })
            {
                Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_BINARY, truncated.data(), size));
                Assert::AreEqual<LSTATUS>(ERROR_INVALID_DATA, LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled));
                Assert::IsTrue(enabled);
            }
        }

        TEST_METHOD (OversizedNightLightDataPreservesTheOutput)
        {
            TemporaryRegistryKey registry;
            const std::vector<BYTE> oversized(64 * 1024 + 1);
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_BINARY, oversized.data(), static_cast<DWORD>(oversized.size())));
            bool enabled = true;
            Assert::AreEqual<LSTATUS>(ERROR_MORE_DATA, LightSwitchThemeHelpers::ReadNightLightState(registry.key, enabled));
            Assert::IsTrue(enabled);
        }

        TEST_METHOD (NightLightReadAccessFailuresPreserveTheOutput)
        {
            TemporaryRegistryKey registry;
            std::array<BYTE, 25> data{};
            data[23] = 0x10;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegSetValueExW(registry.key, L"Data", 0, REG_BINARY, data.data(), static_cast<DWORD>(data.size())));
            HKEY writeOnly = nullptr;
            Assert::AreEqual<LSTATUS>(ERROR_SUCCESS, RegOpenKeyExW(HKEY_CURRENT_USER, registry.path.c_str(), 0, KEY_SET_VALUE, &writeOnly));
            bool enabled = true;
            const auto result = LightSwitchThemeHelpers::ReadNightLightState(writeOnly, enabled);
            RegCloseKey(writeOnly);
            Assert::AreEqual<LSTATUS>(ERROR_ACCESS_DENIED, result);
            Assert::IsTrue(enabled);
        }
    };
}
