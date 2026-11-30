#include "pch.h"

#include "Randomizer.h"

#include <limits>
#include <string_view>

namespace
{
    // A filename component is typically limited to 255 UTF-16 code units on
    // supported filesystems. Keeping an individual token within this bound also
    // prevents a malformed replacement string from allocating a huge result.
    constexpr int MaxRandomTokenLength = 255;
    constexpr std::wstring_view AlphanumericPrefix = L"rstringalnum=";
    constexpr std::wstring_view AlphabeticPrefix = L"rstringalpha=";
    constexpr std::wstring_view NumericPrefix = L"rstringdigit=";

    // Do not use std::stoi here: a user-supplied, otherwise plausible token like
    // ${rstringdigit=99999999999999999999} used to throw std::out_of_range while
    // configuring a rename operation. Overflow is rejected *during* parsing.
    std::optional<int> ParseLength(std::wstring_view text)
    {
        if (text.empty())
        {
            return std::nullopt;
        }

        int value = 0;
        for (const wchar_t digit : text)
        {
            if (digit < L'0' || digit > L'9')
            {
                return std::nullopt;
            }

            const int numericDigit = digit - L'0';
            if (value > (MaxRandomTokenLength - numericDigit) / 10)
            {
                return std::nullopt;
            }

            value = value * 10 + numericDigit;
        }

        // A zero-length token is valid for compatibility with the existing
        // replacement behavior: it contributes an empty string.
        return value;
    }

    std::optional<RandomizerOptions> ParseRandomToken(std::wstring_view token)
    {
        RandomizerOptions option;
        if (token == L"ruuidv4")
        {
            option.uuid = true;
            return option;
        }

        auto parseCategory = [&](std::wstring_view prefix, std::optional<boolean>& category) -> bool {
            if (!token.starts_with(prefix))
            {
                return false;
            }

            const auto length = ParseLength(token.substr(prefix.size()));
            if (!length)
            {
                return false;
            }

            category = true;
            option.length = *length;
            return true;
        };

        // A token must match *exactly*. Substring matching silently accepted
        // ${prefixrstringdigit=3suffix} and other unintended placeholders.
        if (parseCategory(AlphanumericPrefix, option.alnum) ||
            parseCategory(AlphabeticPrefix, option.alpha) ||
            parseCategory(NumericPrefix, option.digit))
        {
            return option;
        }

        return std::nullopt;
    }
}

std::vector<RandomizerOptions> parseRandomizerOptions(const std::wstring& replaceWith)
{
    std::vector<RandomizerOptions> options;

    // Scan token delimiters rather than running a broad regex over potentially
    // large untrusted replacement strings. All offsets are from the unmodified
    // replacement; enumeration and randomizer merging relies on that invariant.
    size_t scanFrom = 0;
    while (scanFrom < replaceWith.size())
    {
        const size_t opening = replaceWith.find(L"${", scanFrom);
        if (opening == std::wstring::npos)
        {
            break;
        }

        const size_t closing = replaceWith.find(L'}', opening + 2);
        if (closing == std::wstring::npos)
        {
            break;
        }

        // Reject nested braces; treat an invalid group as literal text and
        // continue searching after it for later valid groups.
        const size_t nested = replaceWith.find(L'{', opening + 2);
        if (nested != std::wstring::npos && nested < closing)
        {
            scanFrom = nested - 1;
            continue;
        }

        const std::wstring_view token(replaceWith.data() + opening + 2, closing - opening - 2);
        if (auto parsed = ParseRandomToken(token))
        {
            parsed->replaceStrSpan.offset = opening;
            parsed->replaceStrSpan.length = closing - opening + 1;
            options.push_back(*parsed);
        }

        scanFrom = closing + 1;
    }

    return options;
}
