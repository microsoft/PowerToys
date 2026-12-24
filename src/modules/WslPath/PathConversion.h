#pragma once

#include <functional>
#include <optional>
#include <string>
#include <string_view>

namespace wsl_path
{
    // Returns the Linux path of a lowercase drive's root without a trailing slash, for example "/mnt/c".
    using drive_root_resolver = std::function<std::optional<std::wstring>(wchar_t drive)>;

    // Uses WSL's default /mnt automount root.
    std::optional<std::wstring> convert(std::wstring_view path);
    std::optional<std::wstring> convert(std::wstring_view path, const drive_root_resolver& drive_root);
}
