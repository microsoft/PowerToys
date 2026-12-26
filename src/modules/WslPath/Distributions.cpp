#include "Distributions.h"

#include <Windows.h>

#include <algorithm>
#include <cstring>

namespace
{
    constexpr bool looks_like_utf16le(std::string_view bytes)
    {
        return bytes.size() >= 2 && bytes.size() % 2 == 0 &&
               (bytes[1] == '\0' || (bytes[0] == '\xFF' && bytes[1] == '\xFE'));
    }

    std::wstring decode(std::string_view bytes)
    {
        if (looks_like_utf16le(bytes))
        {
            std::wstring text(bytes.size() / 2, L'\0');
            std::memcpy(text.data(), bytes.data(), text.size() * sizeof(wchar_t));
            if (!text.empty() && text.front() == L'\xFEFF')
            {
                text.erase(0, 1);
            }
            return text;
        }

        if (bytes.empty())
        {
            return {};
        }
        const int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), static_cast<int>(bytes.size()), nullptr, 0);
        if (length <= 0)
        {
            return {};
        }
        std::wstring text(length, L'\0');
        MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), static_cast<int>(bytes.size()), text.data(), length);
        return text;
    }
}

bool wsl_path::is_valid_distribution_name(std::wstring_view name)
{
    return !name.empty() && name.size() <= 64 && name.front() != L'-' && std::ranges::all_of(name, [](wchar_t ch) {
               return (ch >= L'a' && ch <= L'z') || (ch >= L'A' && ch <= L'Z') || (ch >= L'0' && ch <= L'9') ||
                      ch == L'.' || ch == L'_' || ch == L'-';
           });
}

std::vector<std::wstring> wsl_path::parse_distribution_list(std::string_view output)
{
    std::vector<std::wstring> names;
    const auto text = decode(output);
    size_t start = 0;
    while (start < text.size())
    {
        auto end = text.find_first_of(L"\r\n", start);
        if (end == std::wstring::npos)
        {
            end = text.size();
        }
        const auto line = std::wstring_view{ text }.substr(start, end - start);
        if (is_valid_distribution_name(line))
        {
            names.emplace_back(line);
        }
        start = end + 1;
    }
    return names;
}

std::optional<std::wstring> wsl_path::parse_drive_root(std::string_view output)
{
    if (looks_like_utf16le(output))
    {
        // wsl.exe reports its own errors in UTF-16; wslpath output is UTF-8.
        return std::nullopt;
    }

    auto text = decode(output);
    if (text.ends_with(L'\n'))
    {
        text.pop_back();
    }
    while (text.size() > 1 && text.back() == L'/')
    {
        text.pop_back();
    }
    if (text.size() < 2 || text.front() != L'/' || text.find_first_of(std::wstring_view{ L"\0\r\n\\", 4 }) != std::wstring::npos)
    {
        return std::nullopt;
    }
    return text;
}

std::optional<std::wstring> wsl_path::sibling_drive_root(std::wstring_view known_root, wchar_t drive)
{
    const auto separator = known_root.rfind(L'/');
    if (separator == std::wstring_view::npos || separator + 2 != known_root.size())
    {
        return std::nullopt;
    }
    std::wstring root{ known_root.substr(0, separator + 1) };
    root += drive;
    return root;
}
