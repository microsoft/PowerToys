// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <Windows.h>
#include <aclapi.h>
#include <atomic>
#include <string>
#include <wil/resource.h>
#include <wil/result.h>

namespace general_settings
{
    inline void save_to_file_atomic(const std::wstring& path, const std::string& contents, decltype(&WriteFile) write_file = WriteFile, decltype(&CreateFileW) create_file = CreateFileW)
    {
        static std::atomic_ulong sequence{ 0 };
        const auto temporary = path + L".cli." + std::to_wstring(GetCurrentProcessId()) + L"." +
                               std::to_wstring(GetTickCount64()) + L"." + std::to_wstring(++sequence) + L".tmp";

        // Protect the staged contents like the destination, including its integrity label.
        wil::unique_hlocal_security_descriptor security;
        const auto security_result = GetNamedSecurityInfoW(path.c_str(), SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | GROUP_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION | LABEL_SECURITY_INFORMATION, nullptr, nullptr, nullptr, nullptr, security.put());
        const bool exists = security_result == ERROR_SUCCESS;
        THROW_WIN32_IF(security_result, !exists && security_result != ERROR_FILE_NOT_FOUND);
        SECURITY_ATTRIBUTES attributes{ sizeof(attributes), security.get(), FALSE };
        bool created = false;
        auto cleanup = wil::scope_exit([&] {
            if (created)
            {
                DeleteFileW(temporary.c_str());
            }
        });
        wil::unique_hfile file{ create_file(temporary.c_str(), GENERIC_WRITE, 0, exists ? &attributes : nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr) };
        if (!file && exists && GetLastError() == ERROR_INVALID_OWNER)
        {
            // An elevated run can leave an Administrators-owned file. A medium
            // token can preserve its ACL/label but cannot assign that owner.
            THROW_IF_WIN32_ERROR(GetNamedSecurityInfoW(path.c_str(), SE_FILE_OBJECT, DACL_SECURITY_INFORMATION | LABEL_SECURITY_INFORMATION, nullptr, nullptr, nullptr, nullptr, security.put()));
            attributes.lpSecurityDescriptor = security.get();
            file.reset(create_file(temporary.c_str(), GENERIC_WRITE, 0, &attributes, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr));
        }
        THROW_LAST_ERROR_IF(!file);
        created = true;

        DWORD written = 0;
        THROW_HR_IF(E_INVALIDARG, contents.size() > MAXDWORD);
        THROW_IF_WIN32_BOOL_FALSE(write_file(file.get(), contents.data(), static_cast<DWORD>(contents.size()), &written, nullptr));
        THROW_WIN32_IF(ERROR_WRITE_FAULT, written != contents.size());
        THROW_IF_WIN32_BOOL_FALSE(FlushFileBuffers(file.get()));
        THROW_IF_WIN32_BOOL_FALSE(CloseHandle(file.release()));

        // Publish on the same volume, with the destination security already staged.
        // On first creation, do not overwrite a file created after our existence check.
        THROW_IF_WIN32_BOOL_FALSE(MoveFileExW(temporary.c_str(), path.c_str(), MOVEFILE_WRITE_THROUGH | (exists ? MOVEFILE_REPLACE_EXISTING : 0)));
    }
}
