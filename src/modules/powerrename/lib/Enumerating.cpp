#include <pch.h>

#include "Enumerating.h"

namespace
{
    // Parses strictly ASCII decimal digits (and optional leading '-') into a bounded
    // stack buffer via non-throwing std::from_chars. Non-ASCII digits are rejected.
    template<typename T>
    bool TryParseInt(std::wstring_view text, size_t& pos, T& out, bool allowNegative)
    {
        size_t i = pos;
        if (allowNegative && i < text.size() && text[i] == L'-')
        {
            ++i;
        }
        const size_t digitsStart = i;
        while (i < text.size() && text[i] >= L'0' && text[i] <= L'9')
        {
            ++i;
        }
        if (i == digitsStart || (i - pos) > 31)
        {
            return false;
        }

        char buffer[32]{};
        for (size_t k = pos; k < i; ++k)
        {
            buffer[k - pos] = static_cast<char>(text[k]);
        }

        T value{};
        const auto [ptr, ec] = std::from_chars(buffer, buffer + (i - pos), value);
        if (ec != std::errc{})
        {
            return false;
        }

        out = value;
        pos = i;
        return true;
    }
}

// Scans inside a single ${...} token for pure-ASCII option keys. Advancing by one
// UTF-16 code unit on non-matches cannot falsely match inside surrogate pairs or combining marks.
EnumOptions ParseEnumContent(std::wstring_view content)
{
    EnumOptions option;
    size_t i = 0;
    while (i < content.size())
    {
        if (content.substr(i).starts_with(L"start="))
        {
            size_t valuePos = i + 6;
            int value = 0;
            if (TryParseInt(content, valuePos, value, true))
            {
                option.start = value;
                i = valuePos;
                continue;
            }
        }
        else if (content.substr(i).starts_with(L"increment="))
        {
            size_t valuePos = i + 10;
            int value = 0;
            if (TryParseInt(content, valuePos, value, true))
            {
                option.increment = value;
                i = valuePos;
                continue;
            }
        }
        else if (content.substr(i).starts_with(L"padding="))
        {
            size_t valuePos = i + 8;
            uint32_t value = 0;
            if (TryParseInt(content, valuePos, value, false))
            {
                option.padding = value;
                i = valuePos;
                continue;
            }
        }

        ++i;
    }

    return option;
}
