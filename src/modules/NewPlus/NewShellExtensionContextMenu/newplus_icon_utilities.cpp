#include "pch.h"
// pch.h first
#include "newplus_icon_utilities.h"
#include <cwctype>
#include <mutex>
#include <unordered_map>
#include <unordered_set>

#pragma comment(lib, "Shlwapi.lib")

namespace newplus::icon_utilities
{

namespace
{
    struct custom_folder_icon_entry
    {
        FILETIME desktop_ini_mtime{};
        std::wstring icon_resource;
    };

    std::mutex g_icon_cache_mutex;
    std::unordered_map<std::wstring, std::wstring> g_ext_icon_cache;
    std::unordered_set<std::wstring> g_dynamic_per_file_extensions;
    std::unordered_map<std::wstring, std::wstring> g_path_icon_cache;
    std::unordered_map<std::wstring, custom_folder_icon_entry> g_custom_folder_icon_cache;
    std::wstring g_standard_folder_icon;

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

    std::wstring to_lower_extension(std::wstring ext)
    {
        for (auto& ch : ext)
        {
            if (ch >= L'A' && ch <= L'Z')
            {
                ch = static_cast<wchar_t>(ch - L'A' + L'a');
            }
            else if (ch > 0x7F)
            {
                ch = static_cast<wchar_t>(towlower(ch));
            }
        }
        return ext;
    }

    bool is_per_file_icon_extension(const std::wstring& lower_ext)
    {
        if (lower_ext.empty())
        {
            return true;
        }

        // Extensions whose Explorer icon can vary per file (embedded binary icon, shortcut target, etc.)
        static const std::unordered_set<std::wstring> per_file_extensions = {
            L".exe", L".lnk", L".ico", L".cur", L".ani", L".url", L".msi", L".scr", L".cpl", L".dll"
        };
        return per_file_extensions.contains(lower_ext);
    }

    std::wstring query_default_icon(const wchar_t* association)
    {
        DWORD buffer_length = 0;
        const HRESULT size_result = AssocQueryString(
            ASSOCF_INIT_IGNOREUNKNOWN,
            ASSOCSTR_DEFAULTICON,
            association,
            nullptr,
            nullptr,
            &buffer_length);
        if (size_result != S_FALSE || buffer_length == 0)
        {
            return {};
        }

        std::wstring icon_resource(buffer_length, L'\0');
        const HRESULT query_result = AssocQueryString(
            ASSOCF_INIT_IGNOREUNKNOWN,
            ASSOCSTR_DEFAULTICON,
            association,
            nullptr,
            icon_resource.data(),
            &buffer_length);
        if (FAILED(query_result))
        {
            return {};
        }

        icon_resource.resize(wcsnlen_s(icon_resource.c_str(), icon_resource.size()));
        return icon_resource;
    }

    std::wstring format_shgfi_icon_location(const SHFILEINFOW& shell_file_info)
    {
        if (shell_file_info.szDisplayName[0] == L'\0')
        {
            return {};
        }
        return std::wstring(shell_file_info.szDisplayName) + L"," + std::to_wstring(shell_file_info.iIcon);
    }

    std::wstring get_standard_folder_icon(const std::wstring& fallback_folder_path)
    {
        {
            std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
            if (!g_standard_folder_icon.empty())
            {
                return g_standard_folder_icon;
            }
        }

        SHFILEINFOW shell_file_info{};
        SHGetFileInfoW(L"folder", FILE_ATTRIBUTE_DIRECTORY, &shell_file_info, sizeof(shell_file_info), SHGFI_ICONLOCATION | SHGFI_USEFILEATTRIBUTES);
        std::wstring icon_resource = format_shgfi_icon_location(shell_file_info);

        if (icon_resource.empty() && !fallback_folder_path.empty())
        {
            SHFILEINFOW fallback_info{};
            SHGetFileInfoW(fallback_folder_path.c_str(), 0, &fallback_info, sizeof(fallback_info), SHGFI_ICONLOCATION);
            icon_resource = format_shgfi_icon_location(fallback_info);
        }

        if (icon_resource.empty())
        {
            icon_resource = query_default_icon(L"");
        }

        if (!icon_resource.empty())
        {
            std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
            g_standard_folder_icon = icon_resource;
        }

        return icon_resource;
    }

    HICON extract_default_icon(const wchar_t* association)
    {
        const std::wstring icon_resource = query_default_icon(association);
        if (icon_resource.empty() || is_per_file_default_icon_spec(icon_resource))
        {
            return nullptr;
        }

        const DWORD expanded_length = ExpandEnvironmentStrings(icon_resource.c_str(), nullptr, 0);
        if (expanded_length == 0)
        {
            return nullptr;
        }

        std::wstring icon_path(expanded_length, L'\0');
        const DWORD expand_result = ExpandEnvironmentStrings(icon_resource.c_str(), icon_path.data(), expanded_length);
        if (expand_result == 0 || expand_result > expanded_length)
        {
            return nullptr;
        }

        const int icon_index = PathParseIconLocation(icon_path.data());
        PathUnquoteSpaces(icon_path.data());
        icon_path.resize(wcsnlen_s(icon_path.c_str(), icon_path.size()));

        HICON icon = nullptr;
        const UINT icon_size = static_cast<UINT>(GetSystemMetrics(SM_CXSMICON));
        if (FAILED(SHDefExtractIcon(icon_path.c_str(), icon_index, 0, nullptr, &icon, MAKELONG(0, icon_size))))
        {
            return nullptr;
        }

        return icon;
    }
}

bool is_per_file_default_icon_spec(std::wstring_view icon_spec) noexcept
{
    auto trim = [](std::wstring_view sv) noexcept {
        while (!sv.empty() && (sv.front() == L' ' || sv.front() == L'\t' || sv.front() == L'\r' || sv.front() == L'\n'))
        {
            sv.remove_prefix(1);
        }
        while (!sv.empty() && (sv.back() == L' ' || sv.back() == L'\t' || sv.back() == L'\r' || sv.back() == L'\n'))
        {
            sv.remove_suffix(1);
        }
        return sv;
    };

    icon_spec = trim(icon_spec);
    if (icon_spec.empty())
    {
        return false;
    }

    std::wstring_view path_part = icon_spec;
    if (path_part.front() == L'"')
    {
        const size_t close_quote = path_part.find(L'"', 1);
        if (close_quote != std::wstring_view::npos)
        {
            const std::wstring_view trailing = trim(path_part.substr(close_quote + 1));
            if (!trailing.empty() && trailing.front() != L',')
            {
                return false;
            }
            path_part = path_part.substr(1, close_quote - 1);
        }
    }

    if (const size_t comma = path_part.find(L','); comma != std::wstring_view::npos)
    {
        path_part = path_part.substr(0, comma);
    }

    path_part = trim(path_part);
    return path_part == L"%1";
}

void clear_icon_cache()
{
    std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
    g_ext_icon_cache.clear();
    g_dynamic_per_file_extensions.clear();
    g_path_icon_cache.clear();
    g_custom_folder_icon_cache.clear();
    g_standard_folder_icon.clear();
}

std::wstring get_explorer_icon(const std::filesystem::path& path, bool is_directory)
{
    // Explorer can call into the shell extension on multiple threads concurrently, so the
    // process-wide caches must be synchronized. The lock is only ever held around map
    // lookup/insert and never while calling into the shell (SHGetFileInfoW/AssocQueryString),
    // because those calls can be reentrant and would otherwise risk deadlocking this mutex.
    if (!is_directory)
    {
        const std::wstring lower_ext = to_lower_extension(path.extension().wstring());

        bool force_per_file = is_per_file_icon_extension(lower_ext);
        bool skip_default_icon_fallback = false;
        if (!force_per_file)
        {
            std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
            if (g_dynamic_per_file_extensions.contains(lower_ext))
            {
                force_per_file = true;
                skip_default_icon_fallback = true;
            }
            else if (const auto it = g_ext_icon_cache.find(lower_ext); it != g_ext_icon_cache.end())
            {
                return it->second;
            }
        }

        if (!force_per_file)
        {
            // Query DefaultIcon by extension first (fast registry lookup, zero disk access),
            // falling back to SHGetFileInfoW with SHGFI_USEFILEATTRIBUTES if no DefaultIcon is registered.
            std::wstring icon_resource = query_default_icon(lower_ext.c_str());
            if (is_per_file_default_icon_spec(icon_resource))
            {
                // "%1" means the ProgID delegates icon lookup to each file (e.g. a Shell IconHandler).
                // Record this extension as per-file and fall through to the full-path lookup below.
                {
                    std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
                    g_dynamic_per_file_extensions.insert(lower_ext);
                }
                force_per_file = true;
                skip_default_icon_fallback = true;
            }
            else
            {
                if (icon_resource.empty())
                {
                    SHFILEINFOW shell_file_info{};
                    SHGetFileInfoW(lower_ext.c_str(), FILE_ATTRIBUTE_NORMAL, &shell_file_info, sizeof(shell_file_info), SHGFI_ICONLOCATION | SHGFI_USEFILEATTRIBUTES);
                    icon_resource = format_shgfi_icon_location(shell_file_info);
                }

                if (is_per_file_default_icon_spec(icon_resource))
                {
                    {
                        std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
                        g_dynamic_per_file_extensions.insert(lower_ext);
                    }
                    force_per_file = true;
                    skip_default_icon_fallback = true;
                }
                else
                {
                    if (!icon_resource.empty())
                    {
                        std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
                        g_ext_icon_cache[lower_ext] = icon_resource;
                    }

                    return icon_resource;
                }
            }
        }

        // Per-file-icon types (.exe, .lnk, .ico, etc., IconHandler "%1" extensions, and extensionless files):
        // cache by full path.
        const std::wstring key = path.wstring();
        {
            std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
            const auto it = g_path_icon_cache.find(key);
            if (it != g_path_icon_cache.end())
            {
                return it->second;
            }
        }

        SHFILEINFOW shell_file_info{};
        SHGetFileInfoW(key.c_str(), 0, &shell_file_info, sizeof(shell_file_info), SHGFI_ICONLOCATION);
        std::wstring icon_resource = format_shgfi_icon_location(shell_file_info);
        if (icon_resource.empty() && !skip_default_icon_fallback)
        {
            std::wstring default_icon = query_default_icon(lower_ext.c_str());
            if (!is_per_file_default_icon_spec(default_icon))
            {
                icon_resource = std::move(default_icon);
            }
        }

        if (is_per_file_default_icon_spec(icon_resource))
        {
            return {};
        }

        if (!icon_resource.empty())
        {
            std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
            g_path_icon_cache[key] = icon_resource;
        }

        return icon_resource;
    }

    // Directories: Windows Explorer only applies a custom desktop.ini icon when desktop.ini exists
    // AND the folder has FILE_ATTRIBUTE_READONLY or FILE_ATTRIBUTE_SYSTEM set.
    const std::wstring filepath = path.wstring();
    std::wstring desktop_ini_path = filepath;
    if (!desktop_ini_path.empty() && desktop_ini_path.back() != L'\\' && desktop_ini_path.back() != L'/')
    {
        desktop_ini_path.push_back(L'\\');
    }
    desktop_ini_path += L"desktop.ini";

    WIN32_FILE_ATTRIBUTE_DATA desktop_ini_attr{};
    const bool has_desktop_ini =
        GetFileAttributesExW(desktop_ini_path.c_str(), GetFileExInfoStandard, &desktop_ini_attr) != 0 &&
        (desktop_ini_attr.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0;

    if (has_desktop_ini)
    {
        const DWORD folder_attrs = GetFileAttributesW(filepath.c_str());
        if (folder_attrs != INVALID_FILE_ATTRIBUTES &&
            (folder_attrs & (FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_SYSTEM)) != 0)
        {
            const bool mtime_cacheable = is_mtime_safe_to_cache(desktop_ini_attr.ftLastWriteTime);
            if (mtime_cacheable)
            {
                std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
                const auto it = g_custom_folder_icon_cache.find(filepath);
                if (it != g_custom_folder_icon_cache.end() &&
                    it->second.desktop_ini_mtime.dwLowDateTime == desktop_ini_attr.ftLastWriteTime.dwLowDateTime &&
                    it->second.desktop_ini_mtime.dwHighDateTime == desktop_ini_attr.ftLastWriteTime.dwHighDateTime)
                {
                    return it->second.icon_resource;
                }
            }

            SHFILEINFOW shell_file_info{};
            SHGetFileInfoW(filepath.c_str(), 0, &shell_file_info, sizeof(shell_file_info), SHGFI_ICONLOCATION);
            std::wstring icon_resource = format_shgfi_icon_location(shell_file_info);
            if (icon_resource.empty())
            {
                icon_resource = get_standard_folder_icon(filepath);
            }

            {
                std::lock_guard<std::mutex> cache_lock(g_icon_cache_mutex);
                if (mtime_cacheable && !icon_resource.empty())
                {
                    g_custom_folder_icon_cache[filepath] = { desktop_ini_attr.ftLastWriteTime, icon_resource };
                }
                else
                {
                    g_custom_folder_icon_cache.erase(filepath);
                }
            }

            return icon_resource;
        }
    }

    return get_standard_folder_icon(filepath);
}

HICON get_explorer_icon_handle(const std::filesystem::path& path)
{
    SHFILEINFO shell_file_info = { 0 };
    const std::wstring filepath = path.wstring();
    SHGetFileInfo(filepath.c_str(), 0, &shell_file_info, sizeof(shell_file_info), SHGFI_ICON);
    if (shell_file_info.hIcon)
    {
        return shell_file_info.hIcon;
    }

    const std::wstring extension = path.extension().wstring();
    return extract_default_icon(extension.c_str());
}

}
