#pragma once

#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace wsl_path
{
    // Names are interpolated into wsl.exe command lines, so only WSL's own name characters are accepted.
    bool is_valid_distribution_name(std::wstring_view name);

    // Parses wsl.exe --list --quiet output, which is UTF-16LE unless WSL_UTF8 is set.
    std::vector<std::wstring> parse_distribution_list(std::string_view output);

    // Parses wslpath -u output for a drive root (for example "/mnt/c/\n") into "/mnt/c".
    std::optional<std::wstring> parse_drive_root(std::string_view output);

    // Derives another drive's root from a known one, matching WSL's automount layout ("/mnt/c" -> "/mnt/d").
    std::optional<std::wstring> sibling_drive_root(std::wstring_view known_root, wchar_t drive);
}
