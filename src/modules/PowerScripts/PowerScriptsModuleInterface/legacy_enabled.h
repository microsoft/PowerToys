// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <filesystem>
#include <common/SettingsAPI/settings_helpers.h>
#include <common/utils/json.h>

namespace powerscripts
{
    inline bool legacy_enabled_by_default()
    {
        try
        {
            const auto generalPath = PTSettingsHelper::get_powertoys_general_save_file_location();
            std::error_code error;
            const auto generalExists = std::filesystem::exists(generalPath, error);
            if (error)
            {
                return false;
            }

            if (generalExists)
            {
                const auto general = json::from_file(generalPath);
                if (!general || (general->HasKey(L"enabled") &&
                                 (!json::has(*general, L"enabled") || general->GetNamedObject(L"enabled").HasKey(L"PowerScripts"))))
                {
                    return false;
                }
            }

            // Only a genuinely absent general preference can inherit a prototype choice.
            const auto path = std::filesystem::path(PTSettingsHelper::get_module_save_folder_location(L"PowerScripts")) / L"config.json";
            const auto legacy = json::from_file(path.wstring());
            return legacy && json::has(*legacy, L"enabled", json::JsonValueType::Boolean) && legacy->GetNamedBoolean(L"enabled");
        }
        catch (...)
        {
            return false;
        }
    }
}
