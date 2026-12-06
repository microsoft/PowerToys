#pragma once

#include <filesystem>
#include <string>
#include <windows.h>

namespace newplus::icon_utilities
{
    std::wstring get_explorer_icon(const std::filesystem::path& path, bool is_directory = false);
    HICON get_explorer_icon_handle(const std::filesystem::path& path);
    void clear_icon_cache();
}
