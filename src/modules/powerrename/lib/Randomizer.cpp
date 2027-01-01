#include "pch.h"

#include "Randomizer.h"

namespace
{
    // Parses strictly ASCII decimal digits (and optional leading '-') into a bounded
    // stack buffer via non-throwing std::from_chars. Non-ASCII digits are rejected.
    bool TryParseInt(std::wstring_view text, size_t& pos, int& out, bool allowNegative)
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

        int value = 0;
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

// Scans inside a single ${...} token for pure-ASCII randomizer keys. Advancing by one
// UTF-16 code unit on non-matches cannot falsely match inside surrogate pairs or
// combining marks.
RandomizerOptions ParseRandomizerContent(std::wstring_view content)
{
    RandomizerOptions option;
    size_t i = 0;
    while (i < content.size())
    {
        const std::wstring_view tail = content.substr(i);
        if (tail.starts_with(L"rstringalnum="))
        {
            size_t valuePos = i + 13;
            int value = 0;
            if (TryParseInt(content, valuePos, value, false))
            {
                option.alnum = true;
                option.length = value;
                i = valuePos;
                continue;
            }
        }
        else if (tail.starts_with(L"rstringalpha="))
        {
            size_t valuePos = i + 13;
            int value = 0;
            if (TryParseInt(content, valuePos, value, true))
            {
                option.alpha = true;
                option.length = value;
                i = valuePos;
                continue;
            }
        }
        else if (tail.starts_with(L"rstringdigit="))
        {
            size_t valuePos = i + 13;
            int value = 0;
            if (TryParseInt(content, valuePos, value, false))
            {
                option.digit = true;
                option.length = value;
                i = valuePos;
                continue;
            }
        }
        else if (tail.starts_with(L"ruuidv4"))
        {
            option.uuid = true;
            i += 7;
            continue;
        }
        ++i;
    }

    return option;
}
