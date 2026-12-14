#include "pch.h"
#include <shellapi.h>
#include <algorithm>
#include <mutex>
#include "template_folder.h"

using namespace newplus;

namespace
{
    struct cached_template_folder_state
    {
        std::wstring folder_path;
        FILETIME last_write_time{};
        std::vector<std::shared_ptr<template_item>> templates;
        bool valid = false;
    };

    std::mutex g_template_folder_cache_mutex;
    cached_template_folder_state g_template_folder_cache;

    constexpr ULONGLONG racy_mtime_window_100ns = 500'000ULL; // 50 ms guard against same-tick NTFS edits

    ULONGLONG filetime_to_u64(const FILETIME& ft) noexcept
    {
        ULARGE_INTEGER uli{};
        uli.LowPart = ft.dwLowDateTime;
        uli.HighPart = ft.dwHighDateTime;
        return uli.QuadPart;
    }

    bool is_mtime_safe_to_cache(const FILETIME& mtime) noexcept
    {
        FILETIME now_ft{};
        GetSystemTimeAsFileTime(&now_ft);
        const ULONGLONG now_u64 = filetime_to_u64(now_ft);
        const ULONGLONG mtime_u64 = filetime_to_u64(mtime);
        return now_u64 >= mtime_u64 && (now_u64 - mtime_u64) >= racy_mtime_window_100ns;
    }

    struct find_handle_guard
    {
        HANDLE handle = INVALID_HANDLE_VALUE;
        explicit find_handle_guard(HANDLE h) noexcept : handle(h) {}
        ~find_handle_guard()
        {
            if (handle != INVALID_HANDLE_VALUE)
            {
                FindClose(handle);
            }
        }
        find_handle_guard(const find_handle_guard&) = delete;
        find_handle_guard& operator=(const find_handle_guard&) = delete;
    };
}

template_folder::template_folder(){};

template_folder::template_folder(const std::filesystem::path newplus_template_folder)
{
    this->template_folder_path = newplus_template_folder;
}

template_folder::~template_folder()
{
    list_of_templates.clear();
}

void template_folder::init()
{
    rescan_template_folder();
}

void template_folder::clear_cache()
{
    std::lock_guard<std::mutex> lock(g_template_folder_cache_mutex);
    g_template_folder_cache.valid = false;
    g_template_folder_cache.folder_path.clear();
    g_template_folder_cache.last_write_time = {};
    g_template_folder_cache.templates.clear();
}

void template_folder::rescan_template_folder(bool create_if_missing)
{
    WIN32_FILE_ATTRIBUTE_DATA folder_attr{};
    if (!GetFileAttributesExW(template_folder_path.c_str(), GetFileExInfoStandard, &folder_attr))
    {
        if (!create_if_missing)
        {
            list_of_templates.clear();
            return;
        }

        std::error_code ec;
        std::filesystem::create_directory(template_folder_path, ec);
        if (!GetFileAttributesExW(template_folder_path.c_str(), GetFileExInfoStandard, &folder_attr))
        {
            list_of_templates.clear();
            return;
        }
    }

    if ((folder_attr.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0)
    {
        list_of_templates.clear();
        return;
    }

    const std::wstring folder_key = template_folder_path.wstring();
    const bool mtime_cacheable = is_mtime_safe_to_cache(folder_attr.ftLastWriteTime);
    if (mtime_cacheable)
    {
        std::lock_guard<std::mutex> lock(g_template_folder_cache_mutex);
        if (g_template_folder_cache.valid &&
            g_template_folder_cache.folder_path == folder_key &&
            g_template_folder_cache.last_write_time.dwLowDateTime == folder_attr.ftLastWriteTime.dwLowDateTime &&
            g_template_folder_cache.last_write_time.dwHighDateTime == folder_attr.ftLastWriteTime.dwHighDateTime)
        {
            list_of_templates = g_template_folder_cache.templates;
            return;
        }
    }

    std::wstring search_pattern = folder_key;
    if (!search_pattern.empty() && search_pattern.back() != L'\\' && search_pattern.back() != L'/')
    {
        search_pattern.push_back(L'\\');
    }
    search_pattern.push_back(L'*');

    std::vector<std::shared_ptr<template_item>> dirs;
    std::vector<std::shared_ptr<template_item>> files;

    WIN32_FIND_DATAW find_data{};
    const find_handle_guard find_handle(FindFirstFileExW(
        search_pattern.c_str(),
        FindExInfoBasic,
        &find_data,
        FindExSearchNameMatch,
        nullptr,
        FIND_FIRST_EX_LARGE_FETCH));

    if (find_handle.handle == INVALID_HANDLE_VALUE)
    {
        if (GetLastError() != ERROR_FILE_NOT_FOUND)
        {
            list_of_templates.clear();
            return;
        }
    }
    else
    {
        do
        {
            const wchar_t* name = find_data.cFileName;
            if (name[0] == L'.' && (name[1] == L'\0' || (name[1] == L'.' && name[2] == L'\0')))
            {
                continue;
            }

            if ((find_data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
            {
                dirs.push_back(std::make_shared<template_item>(template_folder_path / name, find_data.dwFileAttributes));
            }
            else if ((find_data.dwFileAttributes & (FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM)) == 0)
            {
                files.push_back(std::make_shared<template_item>(template_folder_path / name, find_data.dwFileAttributes));
            }
        } while (FindNextFileW(find_handle.handle, &find_data));
    }

    // List of templates are sorted, with template-directories/folders first then followed by template-files
    const auto by_path = [](const std::shared_ptr<template_item>& a, const std::shared_ptr<template_item>& b) {
        return a->path.native() < b->path.native();
    };
    std::sort(dirs.begin(), dirs.end(), by_path);
    std::sort(files.begin(), files.end(), by_path);

    std::vector<std::shared_ptr<template_item>> scanned;
    scanned.reserve(dirs.size() + files.size());
    scanned.insert(scanned.end(), std::make_move_iterator(dirs.begin()), std::make_move_iterator(dirs.end()));
    scanned.insert(scanned.end(), std::make_move_iterator(files.begin()), std::make_move_iterator(files.end()));

    {
        std::lock_guard<std::mutex> lock(g_template_folder_cache_mutex);
        if (mtime_cacheable)
        {
            g_template_folder_cache.folder_path = folder_key;
            g_template_folder_cache.last_write_time = folder_attr.ftLastWriteTime;
            g_template_folder_cache.templates = scanned;
            g_template_folder_cache.valid = true;
        }
        else if (g_template_folder_cache.valid && g_template_folder_cache.folder_path == folder_key)
        {
            g_template_folder_cache.valid = false;
            g_template_folder_cache.folder_path.clear();
            g_template_folder_cache.last_write_time = {};
            g_template_folder_cache.templates.clear();
        }
    }

    list_of_templates = std::move(scanned);
}

std::shared_ptr<template_item> template_folder::get_template_item(const size_t index) const
{
    return list_of_templates[index];
}
