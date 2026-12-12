#pragma once

#include <Windows.h>
#include <stdint.h>

// Flat C ABI over the locking process finder, for consumers that can't use C++ or WinRT
// (for example .NET NativeAOT through LibraryImport).
//
// A result handle owns every string returned by the getters below. The strings stay valid until
// the handle is passed to LockingProcessFinder_FreeResult.

#ifdef __cplusplus
extern "C" {
#endif

typedef struct LockingProcessFinderResult LockingProcessFinderResult;

// Finds the processes that hold a handle to, or have loaded a module from, any of the given
// paths. Directories are searched recursively. On success, *result receives a handle that must be
// freed with LockingProcessFinder_FreeResult.
HRESULT __stdcall LockingProcessFinder_FindProcessesRecursive(
    const wchar_t* const* paths,
    uint32_t pathCount,
    LockingProcessFinderResult** result);

uint32_t __stdcall LockingProcessFinder_GetProcessCount(const LockingProcessFinderResult* result);

HRESULT __stdcall LockingProcessFinder_GetProcess(
    const LockingProcessFinderResult* result,
    uint32_t processIndex,
    uint32_t* pid,
    const wchar_t** name,
    const wchar_t** user,
    uint32_t* fileCount);

HRESULT __stdcall LockingProcessFinder_GetFile(
    const LockingProcessFinderResult* result,
    uint32_t processIndex,
    uint32_t fileIndex,
    const wchar_t** file);

void __stdcall LockingProcessFinder_FreeResult(LockingProcessFinderResult* result);

// Gives the full path of the executable for the given process id, or an empty string if it can't
// be read. On success, *path receives a string allocated with CoTaskMemAlloc; free it with
// CoTaskMemFree.
HRESULT __stdcall LockingProcessFinder_PidToFullPath(uint32_t pid, wchar_t** path);

#ifdef __cplusplus
}
#endif
