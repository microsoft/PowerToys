#pragma once
#include <string>
#include <vector>
#include <Windows.h>

// Keep in sync with FileLocksmithLibInterop/FileLocksmith.h; new members go last (positional init in CLI tests).
struct ProcessResult
{
    std::wstring name;
    DWORD pid;
    std::wstring user;
    std::vector<std::wstring> files;
    std::wstring user_sid;
};
