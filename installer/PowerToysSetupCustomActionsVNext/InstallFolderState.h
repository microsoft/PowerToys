// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

#pragma once

#include <Windows.h>

inline bool IsInstallFolderMissing(PCWSTR path)
{
    if (!path || !*path || GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES)
    {
        return false;
    }

    const DWORD error = GetLastError();
    return error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND;
}
