#pragma once

#include <Windows.h>
#include <string>

namespace wsl_path
{
    inline constexpr wchar_t module_key[] = L"WslPath";
    inline constexpr wchar_t start_stopped_distributions_setting[] = L"start_stopped_distributions";
    inline constexpr wchar_t command_clsid[] = L"{EB90D805-6197-484D-8F9D-A16148D901F7}";

    HMODULE module_handle() noexcept;
    const std::wstring& command_title();
}
