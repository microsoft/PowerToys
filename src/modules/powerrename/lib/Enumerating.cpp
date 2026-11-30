#include <pch.h>

#include "Enumerating.h"

#include <charconv>
#include <string_view>
#include <system_error>

namespace
{
    template<typename Number>
    std::optional<Number> ParseAsciiInteger(const std::wstring& numericText)
    {
        if (numericText.empty())
        {
            return std::nullopt;
        }

        std::string ascii;
        ascii.reserve(numericText.size());
        for (const wchar_t digit : numericText)
        {
            // regex `\\d` can be locale-dependent. from_chars must receive
            // ASCII digits only; a lossy wide-to-narrow conversion is unsafe.
            if (digit > 127)
            {
                return std::nullopt;
            }

            ascii.push_back(static_cast<char>(digit));
        }

        Number number{};
        const auto [end, error] = std::from_chars(ascii.data(), ascii.data() + ascii.size(), number);
        if (error != std::errc{} || end != ascii.data() + ascii.size())
        {
            return std::nullopt;
        }

        return number;
    }
}

std::vector<EnumOptions> parseEnumOptions(const std::wstring& replaceWith)
{
    static const std::wregex enumStartRegex(LR"(start=(-?\d+))");
    static const std::wregex enumIncrementRegex(LR"(increment=(-?\d+))");
    static const std::wregex enumPaddingRegex(LR"(padding=(\d+))");

    std::vector<EnumOptions> options;
    const std::wregex enumGroupRegex(LR"(\$\{.*?\})");
    for (std::wsregex_iterator i{ begin(replaceWith), end(replaceWith), enumGroupRegex }, end; i != end; ++i)
    {
        const std::wsmatch match = *i;
        const std::wstring matchString = match.str();

        EnumOptions option;
        option.replaceStrSpan.offset = static_cast<size_t>(match.position());
        option.replaceStrSpan.length = static_cast<size_t>(match.length());

        std::wsmatch subMatch;
        if (std::regex_search(matchString, subMatch, enumStartRegex))
        {
            option.start = ParseAsciiInteger<int>(subMatch[1].str());
        }
        if (std::regex_search(matchString, subMatch, enumIncrementRegex))
        {
            option.increment = ParseAsciiInteger<int>(subMatch[1].str());
        }
        if (std::regex_search(matchString, subMatch, enumPaddingRegex))
        {
            option.padding = ParseAsciiInteger<uint32_t>(subMatch[1].str());
        }

        // Even a blank ${} is a documented counter with default parameters.
        // Invalid attributes remain unset, so the caller can use those same
        // defaults without a partly parsed, silently truncated integer.
        options.emplace_back(std::move(option));
    }

    return options;
}
