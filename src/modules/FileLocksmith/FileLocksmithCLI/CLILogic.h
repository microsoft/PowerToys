#pragma once
#include <vector>
#include <string>
#include <common/LockingProcessFinder/LockingProcessFinderLib/LockingProcessFinder.h>
#include <Windows.h>

struct CommandResult
{
    int exit_code;
    std::wstring output;
    std::wstring command_name;
    std::wstring error_output{};
};

struct IProcessFinder
{
    virtual std::vector<ProcessResult> find(const std::vector<std::wstring>& paths) = 0;
    virtual ~IProcessFinder() = default;
};

struct IProcessTerminator
{
    virtual bool terminate(DWORD pid) = 0;
    virtual ~IProcessTerminator() = default;
};

struct IStringProvider
{
    virtual std::wstring GetString(UINT id) = 0;
    virtual ~IStringProvider() = default;
};

CommandResult run_command(int argc, wchar_t* argv[], IProcessFinder& finder, IProcessTerminator& terminator, IStringProvider& strings);
