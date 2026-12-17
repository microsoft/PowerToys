// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <Windows.h>
#include <optional>

namespace explorer_scripts
{
    inline std::optional<bool> ReadPolicy(const wchar_t* key, const wchar_t* name)
    {
        for (const auto hive : { HKEY_LOCAL_MACHINE, HKEY_CURRENT_USER })
        {
            DWORD value{};
            DWORD size = sizeof(value);
            const auto result = RegGetValueW(hive, key, name, RRF_SUBKEY_WOW6464KEY | RRF_RT_REG_DWORD, nullptr, &value, &size);
            if (result != ERROR_FILE_NOT_FOUND && result != ERROR_PATH_NOT_FOUND)
            {
                return result == ERROR_SUCCESS && size == sizeof(value) && value == 1;
            }
        }
        return std::nullopt;
    }

    inline std::optional<bool> ModulePolicy()
    {
        constexpr auto key = L"Software\\Policies\\PowerToys";
        const auto module = ReadPolicy(key, L"ConfigureEnabledUtilityPowerScripts");
        return module ? module : ReadPolicy(key, L"ConfigureGlobalUtilityEnabledState");
    }

    inline std::optional<bool> ConsumerPolicy()
    {
        return ReadPolicy(L"Software\\Policies\\PowerToys\\PowerScripts\\Consumers", L"file-explorer");
    }
}
