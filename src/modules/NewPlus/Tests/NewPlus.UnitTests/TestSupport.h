#pragma once

#include <Windows.h>
#include <filesystem>
#include <fstream>
#include <string>

namespace newplus_unit_tests
{
    class ScopedTempDir
    {
    public:
        explicit ScopedTempDir(const wchar_t* prefix);
        ~ScopedTempDir();

        ScopedTempDir(const ScopedTempDir&) = delete;
        ScopedTempDir& operator=(const ScopedTempDir&) = delete;

        const std::filesystem::path& path() const noexcept { return dir_path_; }

    private:
        std::filesystem::path dir_path_;
    };

    class ScopedEnvVar
    {
    public:
        ScopedEnvVar(const wchar_t* name, const wchar_t* value);
        ~ScopedEnvVar();

        ScopedEnvVar(const ScopedEnvVar&) = delete;
        ScopedEnvVar& operator=(const ScopedEnvVar&) = delete;

    private:
        std::wstring name_;
        bool had_previous_ = false;
        std::wstring previous_value_;
    };

    class ScopedComInit
    {
    public:
        explicit ScopedComInit(DWORD flags = COINIT_APARTMENTTHREADED);
        ~ScopedComInit();

        ScopedComInit(const ScopedComInit&) = delete;
        ScopedComInit& operator=(const ScopedComInit&) = delete;

    private:
        bool initialized_ = false;
    };

    void WriteTextFile(const std::filesystem::path& file_path, const std::string& content);
    FILETIME GetFileLastWriteTime(const std::filesystem::path& target_path);
    void SetFileLastWriteTime(const std::filesystem::path& target_path, const FILETIME& mtime);
    void ShiftFileTime(const std::filesystem::path& target_path, LONGLONG delta_100ns);
}
