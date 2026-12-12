#include "pch.h"

#include "LockingProcessFinderApi.h"

#include <LockingProcessFinder.h>

#include <combaseapi.h>
#include <new>

struct LockingProcessFinderResult
{
    std::vector<ProcessResult> processes;
};

namespace
{
    HRESULT current_exception_to_hresult() noexcept
    {
        try
        {
            throw;
        }
        catch (const std::bad_alloc&)
        {
            return E_OUTOFMEMORY;
        }
        catch (...)
        {
            return E_FAIL;
        }
    }

    // A scan can leave a stalled handle-query worker thread running in this DLL after it returns, so the
    // DLL must never be unloaded once a scan has started.
    void pin_module() noexcept
    {
        static const bool pinned = [] {
            HMODULE module = nullptr;
            return GetModuleHandleExW(
                       GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                       reinterpret_cast<LPCWSTR>(&pin_module),
                       &module) != FALSE;
        }();
        (void)pinned;
    }
}

HRESULT __stdcall LockingProcessFinder_FindProcessesRecursive(
    const wchar_t* const* paths,
    uint32_t pathCount,
    LockingProcessFinderResult** result)
{
    if (result == nullptr || (paths == nullptr && pathCount != 0))
    {
        return E_INVALIDARG;
    }

    *result = nullptr;
    pin_module();

    try
    {
        std::vector<std::wstring> paths_cpp;
        paths_cpp.reserve(pathCount);
        for (uint32_t i = 0; i < pathCount; i++)
        {
            paths_cpp.emplace_back(paths[i] != nullptr ? paths[i] : L"");
        }

        auto handle = std::make_unique<LockingProcessFinderResult>();
        handle->processes = find_processes_recursive(paths_cpp);
        *result = handle.release();
        return S_OK;
    }
    catch (...)
    {
        return current_exception_to_hresult();
    }
}

uint32_t __stdcall LockingProcessFinder_GetProcessCount(const LockingProcessFinderResult* result)
{
    return result != nullptr ? static_cast<uint32_t>(result->processes.size()) : 0;
}

HRESULT __stdcall LockingProcessFinder_GetProcess(
    const LockingProcessFinderResult* result,
    uint32_t processIndex,
    uint32_t* pid,
    const wchar_t** name,
    const wchar_t** user,
    uint32_t* fileCount)
{
    if (result == nullptr || pid == nullptr || name == nullptr || user == nullptr || fileCount == nullptr)
    {
        return E_INVALIDARG;
    }

    if (processIndex >= result->processes.size())
    {
        return E_BOUNDS;
    }

    const auto& process = result->processes[processIndex];
    *pid = process.pid;
    *name = process.name.c_str();
    *user = process.user.c_str();
    *fileCount = static_cast<uint32_t>(process.files.size());
    return S_OK;
}

HRESULT __stdcall LockingProcessFinder_GetFile(
    const LockingProcessFinderResult* result,
    uint32_t processIndex,
    uint32_t fileIndex,
    const wchar_t** file)
{
    if (result == nullptr || file == nullptr)
    {
        return E_INVALIDARG;
    }

    if (processIndex >= result->processes.size() || fileIndex >= result->processes[processIndex].files.size())
    {
        return E_BOUNDS;
    }

    *file = result->processes[processIndex].files[fileIndex].c_str();
    return S_OK;
}

void __stdcall LockingProcessFinder_FreeResult(LockingProcessFinderResult* result)
{
    delete result;
}

HRESULT __stdcall LockingProcessFinder_PidToFullPath(uint32_t pid, wchar_t** path)
{
    if (path == nullptr)
    {
        return E_INVALIDARG;
    }

    *path = nullptr;

    try
    {
        const auto full_path = pid_to_full_path(pid);
        const size_t bytes = (full_path.size() + 1) * sizeof(wchar_t);
        auto buffer = static_cast<wchar_t*>(CoTaskMemAlloc(bytes));
        if (buffer == nullptr)
        {
            return E_OUTOFMEMORY;
        }

        memcpy(buffer, full_path.c_str(), bytes);
        *path = buffer;
        return S_OK;
    }
    catch (...)
    {
        return current_exception_to_hresult();
    }
}
