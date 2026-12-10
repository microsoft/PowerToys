#include "pch.h"
#include "CLILogic.h"
#include <common/utils/json.h>
#include <iostream>
#include <sstream>
#include <chrono>
#include "resource.h"
#include <common/logger/logger.h>
#include <common/utils/logger_helper.h>
#include <common/version/version.h>
#include <type_traits>

template<typename T>
DWORD_PTR ToDwordPtr(T val)
{
    if constexpr (std::is_pointer_v<T>)
    {
        return reinterpret_cast<DWORD_PTR>(val);
    }
    else
    {
        return static_cast<DWORD_PTR>(val);
    }
}

template<typename... Args>
std::wstring FormatString(IStringProvider& strings, UINT id, Args... args)
{
    std::wstring format = strings.GetString(id);
    if (format.empty()) return L"";

    // FormatMessageW converts bare LF in lpSource into CRLF; preserve a trailing LF directly.
    const bool has_trailing_lf = format.ends_with(L'\n') && !format.ends_with(L"\r\n");
    if (has_trailing_lf)
    {
        format.pop_back();
        if (format.empty())
        {
            return L"\n";
        }
    }

    DWORD_PTR arguments[] = { ToDwordPtr(args)..., 0 };

    LPWSTR buffer = nullptr;
    FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_STRING | FORMAT_MESSAGE_ARGUMENT_ARRAY,
                   format.c_str(),
                   0,
                   0,
                   reinterpret_cast<LPWSTR>(&buffer),
                   0,
                   reinterpret_cast<va_list*>(arguments));

    if (buffer)
    {
        std::wstring result(buffer);
        LocalFree(buffer);
        if (has_trailing_lf)
        {
            result.push_back(L'\n');
        }
        return result;
    }
    return L"";
}

std::wstring get_usage(IStringProvider& strings)
{
    return strings.GetString(IDS_USAGE);
}

std::wstring get_version()
{
    return L"PowerToys File Locksmith CLI " + get_std_product_version(false) + L"\n";
}

std::wstring get_json(const std::vector<ProcessResult>& results)
{
    json::JsonObject root;
    json::JsonArray processes;

    for (const auto& result : results)
    {
        json::JsonObject process;
        process.SetNamedValue(L"pid", json::JsonValue::CreateNumberValue(result.pid));
        process.SetNamedValue(L"name", json::JsonValue::CreateStringValue(result.name));
        process.SetNamedValue(L"user", json::JsonValue::CreateStringValue(result.user));
        
        json::JsonArray files;
        for (const auto& file : result.files)
        {
            files.Append(json::JsonValue::CreateStringValue(file));
        }
        process.SetNamedValue(L"files", files);
        
        processes.Append(process);
    }

    root.SetNamedValue(L"processes", processes);
    return root.Stringify().c_str();
}

std::wstring get_text(const std::vector<ProcessResult>& results, IStringProvider& strings)
{
    std::wstringstream ss;
    if (results.empty())
    {
        ss << strings.GetString(IDS_NO_PROCESSES);
        return ss.str();
    }

    ss << strings.GetString(IDS_HEADER);
    for (const auto& result : results)
    {
        ss << result.pid << L"\t" 
           << result.user << L"\t" 
           << result.name << std::endl;
    }
    return ss.str();
}

std::wstring kill_processes(const std::vector<ProcessResult>& results, IProcessTerminator& terminator, IStringProvider& strings)
{
    std::wstringstream ss;
    for (const auto& result : results)
    {
        if (terminator.terminate(result.pid))
        {
            ss << FormatString(strings, IDS_TERMINATED, result.pid, result.name.c_str());
        }
        else
        {
            ss << FormatString(strings, IDS_FAILED_TERMINATE, result.pid, result.name.c_str());
        }
    }
    return ss.str();
}

CommandResult run_command(int argc, wchar_t* argv[], IProcessFinder& finder, IProcessTerminator& terminator, IStringProvider& strings)
{
    Logger::info("Parsing arguments");
    if (argc < 2)
    {
        Logger::warn("No arguments provided");
        return { 1, get_usage(strings), L"help" };
    }

    bool json_output = false;
    bool kill = false;
    bool wait = false;
    bool end_of_options = false;
    bool show_version = false;
    bool has_other_args = false;
    int timeout_ms = -1;
    UINT timeout_error_id = 0;
    std::wstring first_unknown_option;
    std::vector<std::wstring> paths;

    for (int i = 1; i < argc; ++i)
    {
        std::wstring arg = argv[i];
        if (end_of_options)
        {
            paths.push_back(arg);
            has_other_args = true;
            continue;
        }

        if (arg == L"--")
        {
            end_of_options = true;
            has_other_args = true;
        }
        else if (arg == L"--help" || arg == L"-h" || arg == L"-?" || arg == L"/?")
        {
            return { 0, get_usage(strings), L"help" };
        }
        else if (arg == L"--version")
        {
            show_version = true;
        }
        else if (arg == L"--json")
        {
            json_output = true;
            has_other_args = true;
        }
        else if (arg == L"--kill")
        {
            kill = true;
            has_other_args = true;
        }
        else if (arg == L"--wait")
        {
            wait = true;
            has_other_args = true;
        }
        else if (arg == L"--timeout")
        {
            has_other_args = true;
            if (i + 1 < argc)
            {
                try
                {
                    timeout_ms = std::stoi(argv[++i]);
                }
                catch (...)
                {
                    if (timeout_error_id == 0)
                    {
                        timeout_error_id = IDS_ERROR_INVALID_TIMEOUT;
                    }
                }
            }
            else if (timeout_error_id == 0)
            {
                timeout_error_id = IDS_ERROR_TIMEOUT_ARG;
            }
        }
        else if (!arg.empty() && arg[0] == L'-')
        {
            if (first_unknown_option.empty())
            {
                first_unknown_option = arg;
            }
        }
        else
        {
            paths.push_back(arg);
            has_other_args = true;
        }
    }

    if (!first_unknown_option.empty())
    {
        Logger::error("Unknown option provided");
        return { 1, L"", L"unknown", FormatString(strings, IDS_ERROR_UNKNOWN_OPTION, first_unknown_option.c_str()) };
    }

    if (show_version)
    {
        if (has_other_args)
        {
            Logger::error("Version option combined with other arguments");
            return { 1, L"", L"version", strings.GetString(IDS_ERROR_VERSION_WITH_ARGS) };
        }

        return { 0, get_version(), L"version" };
    }

    if (timeout_error_id != 0)
    {
        if (timeout_error_id == IDS_ERROR_INVALID_TIMEOUT)
        {
            Logger::error("Invalid timeout value");
        }
        else
        {
            Logger::error("Timeout argument missing");
        }

        return { 1, strings.GetString(timeout_error_id), L"query-wait" };
    }

    if (paths.empty())
    {
        Logger::error("No paths specified");
        return { 1, strings.GetString(IDS_ERROR_NO_PATHS), L"query" };
    }

    Logger::info("Processing {} paths", paths.size());

    if (wait)
    {
        std::wstringstream ss;
        if (json_output)
        {
             Logger::warn("Wait is incompatible with JSON output");
             ss << strings.GetString(IDS_WARN_JSON_WAIT);
             json_output = false;
        }
        
        ss << strings.GetString(IDS_WAITING);
        auto start_time = std::chrono::steady_clock::now();
        while (true)
        {
            auto results = finder.find(paths);
            if (results.empty())
            {
                Logger::info("Files unlocked");
                ss << strings.GetString(IDS_UNLOCKED);
                break;
            }

            if (timeout_ms >= 0)
            {
                auto current_time = std::chrono::steady_clock::now();
                auto elapsed = std::chrono::duration_cast<std::chrono::milliseconds>(current_time - start_time).count();
                if (elapsed > timeout_ms)
                {
                    Logger::warn("Timeout waiting for files to be unlocked");
                    ss << strings.GetString(IDS_TIMEOUT);
                    return { 1, ss.str(), L"query-wait" };
                }
            }

            Sleep(200);
        }
        return { 0, ss.str(), L"query-wait" };
    }

    auto results = finder.find(paths);
    Logger::info("Found {} processes locking the files", results.size());
    std::wstringstream output_ss;

    if (kill)
    {
        Logger::info("Killing processes");
        output_ss << kill_processes(results, terminator, strings);
        // Re-check after killing
        results = finder.find(paths);
        Logger::info("Remaining processes: {}", results.size());
    }

    if (json_output)
    {
        output_ss << get_json(results) << std::endl;
    }
    else
    {
        output_ss << get_text(results, strings);
    }

    std::wstring cmd_name = kill ? L"kill" : (json_output ? L"query-json" : L"query");
    return { 0, output_ss.str(), cmd_name };
}
