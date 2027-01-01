// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <Windows.h>
#include <RestartManager.h>
#include <filesystem>
#include <vector>

#pragma comment(lib, "Rstrtmgr.lib")

namespace updating
{
    // Inspect file owners, not process names: multiple PowerToys installations and other
    // MXC clients can coexist. Never ask Restart Manager to shut down a guest or its owner.
    inline DWORD CheckPowerScriptsPayload(const std::filesystem::path& installation)
    {
        if (!installation.is_absolute())
        {
            return ERROR_BAD_PATHNAME;
        }
        std::vector<std::filesystem::path> files;
        for (const auto name : { L"PowerScripts.Host.exe", L"wxc-exec.exe", L"wxc-wslc-daemon.exe", L"wslcsdk.dll", L"plm.exe" })
        {
            auto path = installation / L"PowerScripts" / name;
            if (GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES)
            {
                files.push_back(std::move(path));
            }
            else
            {
                const auto error = GetLastError();
                if (error != ERROR_FILE_NOT_FOUND && error != ERROR_PATH_NOT_FOUND)
                {
                    return error;
                }
            }
        }
        if (files.empty())
        {
            return ERROR_SUCCESS;
        }
        std::vector<LPCWSTR> paths;
        for (const auto& file : files)
        {
            paths.push_back(file.c_str());
        }
        DWORD session{};
        WCHAR key[CCH_RM_SESSION_KEY + 1]{};
        auto result = RmStartSession(&session, 0, key);
        if (result == ERROR_SUCCESS)
        {
            result = RmRegisterResources(session, static_cast<UINT>(paths.size()), paths.data(), 0, nullptr, 0, nullptr);
            if (result == ERROR_SUCCESS)
            {
                UINT needed{}, count{};
                DWORD reasons{};
                result = RmGetList(session, &needed, &count, nullptr, &reasons);
                if (result == ERROR_MORE_DATA || (result == ERROR_SUCCESS && (needed || reasons)))
                {
                    result = ERROR_SHARING_VIOLATION;
                }
            }
            RmEndSession(session);
        }
        return result;
    }

    inline DWORD WaitForPowerScriptsPayload(const std::filesystem::path& installation, DWORD graceMilliseconds)
    {
        const auto result = CheckPowerScriptsPayload(installation);
        if (result != ERROR_SHARING_VIOLATION)
        {
            return result;
        }

        // A fresh Restart Manager session is needed to observe holders that exited during the grace period.
        Sleep(graceMilliseconds);
        return CheckPowerScriptsPayload(installation);
    }
}
