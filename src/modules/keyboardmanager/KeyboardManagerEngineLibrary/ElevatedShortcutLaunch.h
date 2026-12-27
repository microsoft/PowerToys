#pragma once

#include <optional>
#include <string>
#include <string_view>

namespace ElevatedShortcutLaunch
{
    bool Confirm(const std::wstring& path, const std::wstring& arguments, const std::wstring& directory);
    bool RequestWindowsElevationIfAlreadyElevated();
    std::optional<int> RunElevationHelper(std::wstring_view commandLine);
}
