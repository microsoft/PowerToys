#pragma once

#include "pch.h"
#include <filesystem>
#include <iostream>
#include <string>
#include <map>

using namespace Microsoft::WRL;

namespace context_menu_lifecycle
{
    class activity_guard;
}

namespace newplus
{
    class template_item
    {
    public:
        template_item(std::filesystem::path entry);
        template_item(std::filesystem::path entry, DWORD file_attributes);

        std::wstring get_menu_title(const bool show_extension, const bool show_starting_digits, const bool show_resolved_variables) const;

        std::wstring get_target_filename(const bool include_starting_digits) const;

        std::wstring get_explorer_icon() const;
        
        HICON get_explorer_icon_handle() const;

        std::filesystem::path copy_object_to(const HWND window_handle, const std::filesystem::path destination) const;

        void refresh_target(const std::filesystem::path target_final_fullpath) const;

        void enter_rename_mode(const std::filesystem::path target_fullpath, const POINT mouse_position_at_invoke, const context_menu_lifecycle::activity_guard& activity) const;

        std::filesystem::path path;
        bool is_dir = false;
        DWORD file_attributes = INVALID_FILE_ATTRIBUTES;

    private:
        static DWORD WINAPI rename_worker_thread_proc(void* parameter);
        static void rename_on_other_thread_workaround(const std::filesystem::path& target_fullpath, const POINT mouse_position_at_invoke);

        std::wstring remove_starting_digits_from_filename(std::wstring filename) const;
    };
}
