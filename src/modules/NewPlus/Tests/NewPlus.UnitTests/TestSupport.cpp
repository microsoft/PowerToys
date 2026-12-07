#include "pch.h"
#include "TestSupport.h"

#include <atomic>
#include <objbase.h>

// Definitions for externs declared in dll_main.h
HMODULE module_instance_handle = nullptr;
Shared::Trace::ETWTrace trace(L"NewPlusUnitTests");
std::atomic_uint32_t active_rename_workers = 0;

namespace newplus_unit_tests
{
    namespace
    {
        std::atomic_uint64_t g_temp_counter{ 0 };
    }

    ScopedTempDir::ScopedTempDir(const wchar_t* prefix)
    {
        wchar_t temp_root[MAX_PATH]{};
        GetTempPathW(ARRAYSIZE(temp_root), temp_root);
        const auto id = g_temp_counter.fetch_add(1) + 1;
        const std::wstring dir_name = std::wstring(prefix) + L"_" +
                                      std::to_wstring(GetCurrentProcessId()) + L"_" +
                                      std::to_wstring(id);
        dir_path_ = std::filesystem::path(temp_root) / dir_name;
        std::error_code ec;
        std::filesystem::remove_all(dir_path_, ec);
        std::filesystem::create_directories(dir_path_, ec);
    }

    ScopedTempDir::~ScopedTempDir()
    {
        if (dir_path_.empty())
        {
            return;
        }

        // Clear READONLY/HIDDEN/SYSTEM attributes on files and subfolders so remove_all always succeeds.
        std::error_code ec;
        for (const auto& entry : std::filesystem::recursive_directory_iterator(dir_path_, ec))
        {
            SetFileAttributesW(entry.path().c_str(), FILE_ATTRIBUTE_NORMAL);
        }
        SetFileAttributesW(dir_path_.c_str(), FILE_ATTRIBUTE_NORMAL);
        std::filesystem::remove_all(dir_path_, ec);
    }

    ScopedEnvVar::ScopedEnvVar(const wchar_t* name, const wchar_t* value)
        : name_(name)
    {
        const DWORD needed = GetEnvironmentVariableW(name_.c_str(), nullptr, 0);
        if (needed > 0)
        {
            had_previous_ = true;
            previous_value_.resize(needed, L'\0');
            const DWORD copied = GetEnvironmentVariableW(name_.c_str(), previous_value_.data(), needed);
            if (copied < needed)
            {
                previous_value_.resize(copied);
            }
        }
        SetEnvironmentVariableW(name_.c_str(), value);
    }

    ScopedEnvVar::~ScopedEnvVar()
    {
        if (had_previous_)
        {
            SetEnvironmentVariableW(name_.c_str(), previous_value_.c_str());
        }
        else
        {
            SetEnvironmentVariableW(name_.c_str(), nullptr);
        }
    }

    ScopedComInit::ScopedComInit(DWORD flags)
    {
        const HRESULT hr = CoInitializeEx(nullptr, flags);
        initialized_ = SUCCEEDED(hr);
    }

    ScopedComInit::~ScopedComInit()
    {
        if (initialized_)
        {
            CoUninitialize();
        }
    }

    void WriteTextFile(const std::filesystem::path& file_path, const std::string& content)
    {
        std::ofstream out(file_path, std::ios::binary | std::ios::trunc);
        out.write(content.data(), static_cast<std::streamsize>(content.size()));
        out.flush();
    }

    FILETIME GetFileLastWriteTime(const std::filesystem::path& target_path)
    {
        WIN32_FILE_ATTRIBUTE_DATA attr{};
        if (GetFileAttributesExW(target_path.c_str(), GetFileExInfoStandard, &attr))
        {
            return attr.ftLastWriteTime;
        }
        return {};
    }

    void SetFileLastWriteTime(const std::filesystem::path& target_path, const FILETIME& mtime)
    {
        WIN32_FILE_ATTRIBUTE_DATA attr{};
        if (!GetFileAttributesExW(target_path.c_str(), GetFileExInfoStandard, &attr))
        {
            return;
        }

        const DWORD flags = (attr.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0 ? FILE_FLAG_BACKUP_SEMANTICS : FILE_ATTRIBUTE_NORMAL;
        HANDLE h = CreateFileW(target_path.c_str(), FILE_WRITE_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, flags, nullptr);
        if (h != INVALID_HANDLE_VALUE)
        {
            SetFileTime(h, nullptr, nullptr, &mtime);
            CloseHandle(h);
        }
    }

    void ShiftFileTime(const std::filesystem::path& target_path, LONGLONG delta_100ns)
    {
        WIN32_FILE_ATTRIBUTE_DATA attr{};
        if (!GetFileAttributesExW(target_path.c_str(), GetFileExInfoStandard, &attr))
        {
            return;
        }

        ULARGE_INTEGER uli{};
        uli.LowPart = attr.ftLastWriteTime.dwLowDateTime;
        uli.HighPart = attr.ftLastWriteTime.dwHighDateTime;
        uli.QuadPart = static_cast<ULONGLONG>(static_cast<LONGLONG>(uli.QuadPart) + delta_100ns);

        FILETIME updated{};
        updated.dwLowDateTime = uli.LowPart;
        updated.dwHighDateTime = uli.HighPart;

        SetFileLastWriteTime(target_path, updated);
    }
}
