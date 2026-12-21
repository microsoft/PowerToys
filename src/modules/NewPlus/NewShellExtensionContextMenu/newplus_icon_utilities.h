#pragma once

#include <filesystem>
#include <string>
#include <string_view>
#include <windows.h>

namespace newplus::icon_utilities
{
    std::wstring get_explorer_icon(const std::filesystem::path& path, bool is_directory = false);
    HICON get_explorer_icon_handle(const std::filesystem::path& path);
    bool is_per_file_default_icon_spec(std::wstring_view icon_spec) noexcept;
    void clear_icon_cache();
}
