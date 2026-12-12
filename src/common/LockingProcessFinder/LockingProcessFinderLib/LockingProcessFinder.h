#pragma once

#include "ProcessResult.h"

// Finds the processes that hold a handle to, or have loaded a module from, any of the given
// paths. Directories are searched recursively.
std::vector<ProcessResult> find_processes_recursive(const std::vector<std::wstring>& paths);

// Gives the full path of the executable, given the process id
std::wstring pid_to_full_path(DWORD pid);
