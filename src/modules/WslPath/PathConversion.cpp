#include "PathConversion.h"

#include <algorithm>

namespace
{
    constexpr wchar_t ascii_lower(wchar_t ch)
    {
        return ch >= L'A' && ch <= L'Z' ? ch + (L'a' - L'A') : ch;
    }

    bool consume_prefix(std::wstring_view& path, std::wstring_view prefix)
    {
        if (!std::ranges::equal(path.substr(0, prefix.size()), prefix, {}, ascii_lower))
        {
            return false;
        }

        path.remove_prefix(prefix.size());
        return true;
    }
}

std::optional<std::wstring> wsl_path::convert(std::wstring_view path)
{
    return convert(path, [](wchar_t drive) -> std::optional<std::wstring> { return std::wstring{ L"/mnt/" } + drive; });
}

std::optional<std::wstring> wsl_path::convert(std::wstring_view path, const drive_root_resolver& drive_root)
{
    if (path.find_first_of(std::wstring_view{ L"\0\r\n", 3 }) != std::wstring_view::npos)
    {
        return std::nullopt;
    }

    const bool extended = consume_prefix(path, LR"(\\?\)");
    const bool unc = extended ? consume_prefix(path, LR"(unc\)") : consume_prefix(path, LR"(\\)");
    std::wstring result;

    if (unc)
    {
        if (!consume_prefix(path, LR"(wsl.localhost\)") && !consume_prefix(path, LR"(wsl$\)"))
        {
            return std::nullopt;
        }

        const auto distroEnd = path.find(L'\\');
        if (path.empty() || distroEnd == 0)
        {
            return std::nullopt;
        }

        // The distro name is not part of the Linux path, even at the distro root.
        path = distroEnd == std::wstring_view::npos ? std::wstring_view{ L"/" } : path.substr(distroEnd);
    }
    else
    {
        if (path.size() < 3 || path[1] != L':' || path[2] != L'\\')
        {
            return std::nullopt;
        }

        const auto drive = ascii_lower(path[0]);
        if (drive < L'a' || drive > L'z')
        {
            return std::nullopt;
        }

        auto root = drive_root(drive);
        if (!root || root->empty() || root->front() != L'/')
        {
            return std::nullopt;
        }

        result = std::move(*root);
        path.remove_prefix(2);
    }

    result.append(path);
    std::ranges::replace(result, L'\\', L'/');
    return result;
}
