// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include "../FileExplorerScriptsPolicy.h"
#include "powerpreviewConstants.h"
#include <common/utils/json.h>
#include <filesystem>
#include <wil/filesystem.h>

namespace explorer_scripts
{
    inline std::optional<json::JsonObject> ReadSettings(const std::filesystem::path& path)
    {
        // Settings writers publish by replacement. Reading must not hold up the rename.
        wil::unique_hfile file{ CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr) };
        if (!file)
        {
            const auto error = GetLastError();
            if (error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND)
            {
                return std::nullopt;
            }
            winrt::check_win32(error);
        }
        std::string contents;
        char buffer[8192];
        DWORD count{};
        do
        {
            winrt::check_bool(ReadFile(file.get(), buffer, sizeof(buffer), &count, nullptr));
            if (contents.size() + count > 16 * 1024 * 1024)
            {
                winrt::throw_hresult(E_INVALIDARG);
            }
            contents.append(buffer, count);
        } while (count != 0);
        return json::JsonObject::Parse(winrt::to_hstring(contents));
    }

    // Unknown is not an opt-out. Either file can still contain an explicit disable.
    inline std::optional<bool> ReadEnabled(const std::filesystem::path& root)
    {
        const auto modulePolicy = ModulePolicy();
        const auto consumerPolicy = ConsumerPolicy();
        if (modulePolicy == false || consumerPolicy == false)
        {
            return false;
        }

        std::optional<json::JsonObject> config;
        bool configKnown = false;
        try
        {
            config = ReadSettings(root / L"PowerScripts" / L"config.json");
            if (!consumerPolicy && !(config && json::has(*config, L"consumers") &&
                                     config->GetNamedObject(L"consumers").GetNamedBoolean(L"file-explorer", false)))
            {
                return false;
            }
            configKnown = true;
        }
        catch (...)
        {
            // Still honor a disabled parent or module in the general settings below.
        }
        try
        {
            auto module = modulePolicy;
            const auto general = ReadSettings(root / L"settings.json");
            if (general && general->HasKey(L"enabled"))
            {
                const auto enabled = general->GetNamedObject(L"enabled");
                // Runner uses its module key; the Settings UI also persists "File Explorer Preview".
                if ((enabled.HasKey(powerpreviewConstants::ModuleKey) && !enabled.GetNamedBoolean(powerpreviewConstants::ModuleKey)) ||
                    (enabled.HasKey(L"File Explorer Preview") && !enabled.GetNamedBoolean(L"File Explorer Preview")))
                {
                    return false;
                }
                if (!module && enabled.HasKey(L"PowerScripts"))
                {
                    module = enabled.GetNamedBoolean(L"PowerScripts");
                }
            }
            if (!configKnown && module != false)
            {
                return std::nullopt;
            }
            return module ? *module : config && config->GetNamedBoolean(L"enabled", false);
        }
        catch (...)
        {
            return std::nullopt;
        }
    }

    template<typename Apply>
    bool RefreshIntegration(const std::filesystem::path& root, Apply apply)
    {
        const auto enabled = ReadEnabled(root);
        if (enabled.has_value())
        {
            // Stopping the catalogue also cancels its active request. Only act on a known state;
            // new requests independently check the parent settings and Host policy.
            apply(*enabled);
        }
        return enabled.has_value();
    }

    // Watch existing keys only. A non-recursive parent watch detects creation of a missing Policies key.
    struct PolicyNotification
    {
        wil::unique_hkey key;
        wil::unique_event changed{ wil::EventOptions::None };

        void Arm(HKEY hive)
        {
            key.reset();
            auto result = RegOpenKeyExW(hive, L"Software\\Policies", 0, KEY_NOTIFY | KEY_WOW64_64KEY, key.put());
            const bool policiesExist = result == ERROR_SUCCESS;
            if (result == ERROR_FILE_NOT_FOUND || result == ERROR_PATH_NOT_FOUND)
            {
                result = RegOpenKeyExW(hive, L"Software", 0, KEY_NOTIFY | KEY_WOW64_64KEY, key.put());
            }
            winrt::check_win32(result);
            changed.ResetEvent();
            winrt::check_win32(RegNotifyChangeKeyValue(key.get(), policiesExist, REG_NOTIFY_CHANGE_NAME | (policiesExist ? REG_NOTIFY_CHANGE_LAST_SET : 0), changed.get(), TRUE));
        }
    };

    template<typename Apply>
    void WatchIntegration(const std::filesystem::path& root, HANDLE stop, Apply apply)
    {
        wil::unique_event changed{ wil::EventOptions::None };
        const auto filter = wil::FolderChangeEvents::FileName | wil::FolderChangeEvents::DirectoryName | wil::FolderChangeEvents::LastWriteTime;
        auto general = wil::make_folder_change_reader(root.c_str(), false, filter, [&changed](wil::FolderChangeEvent kind, PCWSTR name) {
            if (kind == wil::FolderChangeEvent::ChangesLost || _wcsicmp(name, L"settings.json") == 0 || _wcsicmp(name, L"PowerScripts") == 0)
            {
                changed.SetEvent();
            }
        });
        PolicyNotification machine, user;
        machine.Arm(HKEY_LOCAL_MACHINE);
        user.Arm(HKEY_CURRENT_USER);
        const HANDLE events[]{ stop, changed.get(), machine.changed.get(), user.changed.get() };
        const auto directory = root / L"PowerScripts";
        wil::unique_folder_change_reader_nothrow config;
        bool rebind = true;
        while (WaitForSingleObject(stop, 0) == WAIT_TIMEOUT)
        {
            if (rebind)
            {
                // The module directory may not exist yet, or may have been replaced by a settings restore.
                config.reset();
                const auto hr = config.create(directory.c_str(), false, filter, [&changed](wil::FolderChangeEvent kind, PCWSTR name) {
                    if (kind == wil::FolderChangeEvent::ChangesLost || _wcsicmp(name, L"config.json") == 0)
                    {
                        changed.SetEvent();
                    }
                });
                if (hr != HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND) && hr != HRESULT_FROM_WIN32(ERROR_PATH_NOT_FOUND))
                {
                    winrt::check_hresult(hr);
                }
            }
            const bool known = RefreshIntegration(root, apply);
            const auto result = WaitForMultipleObjects(ARRAYSIZE(events), events, FALSE, known ? INFINITE : 5000);
            if (result == WAIT_OBJECT_0)
            {
                return;
            }
            if (result == WAIT_TIMEOUT)
            {
                rebind = false;
                continue;
            }
            rebind = result == WAIT_OBJECT_0 + 1;
            if (result == WAIT_OBJECT_0 + 2)
            {
                machine.Arm(HKEY_LOCAL_MACHINE);
            }
            else if (result == WAIT_OBJECT_0 + 3)
            {
                user.Arm(HKEY_CURRENT_USER);
            }
            else if (!rebind)
            {
                winrt::throw_last_error();
            }
        }
    }
}
