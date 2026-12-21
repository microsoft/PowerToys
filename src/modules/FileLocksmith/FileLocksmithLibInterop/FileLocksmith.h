#pragma once

#include "pch.h"

// Keep in sync with FileLocksmithLib/ProcessResult.h; new members go last (positional init in CLI tests).
struct ProcessResult
{
    std::wstring name;
    DWORD pid;
    std::wstring user;
    std::vector<std::wstring> files;
    std::wstring user_sid;
};

// Second version, checks handles towards files and all subfiles and folders of given dirs, if any.
std::vector<ProcessResult> find_processes_recursive(const std::vector<std::wstring>& paths);

// Gives the full path of the executable, given the process id
std::wstring pid_to_full_path(DWORD pid);
