#pragma once

#include <cstddef>
#include <string>
#include <string_view>
#include <vector>

namespace ShortcutMappingText
{
    namespace Details
    {
        inline void SkipWhitespace(std::wstring_view& input)
        {
            const auto start = input.find_first_not_of(L" \t\r\n");
            input.remove_prefix(start == std::wstring_view::npos ? input.size() : start);
        }

        inline bool Consume(std::wstring_view& input, wchar_t token)
        {
            SkipWhitespace(input);
            if (!input.starts_with(token))
            {
                return false;
            }
            input.remove_prefix(1);
            return true;
        }

        inline std::wstring_view TakeString(std::wstring_view& input)
        {
            if (!input.starts_with(L'"'))
            {
                return {};
            }
            for (std::size_t i = 1; i < input.size(); ++i)
            {
                if (input[i] == L'\\')
                {
                    ++i;
                }
                else if (input[i] == L'"')
                {
                    const auto result = input.substr(0, i + 1);
                    input.remove_prefix(i + 1);
                    return result;
                }
            }
            return {};
        }

        inline bool MatchesName(std::wstring_view quoted, std::wstring_view name)
        {
            const auto text = quoted.substr(1, quoted.size() - 2);
            std::size_t offset = 0;
            for (wchar_t expected : name)
            {
                if (offset == text.size())
                {
                    return false;
                }
                auto ch = text[offset++];
                if (ch == L'\\')
                {
                    if (offset == text.size())
                    {
                        return false;
                    }
                    ch = text[offset++];
                    if (ch == L'u')
                    {
                        if (text.size() - offset < 4)
                        {
                            return false;
                        }
                        unsigned int codeUnit = 0;
                        for (int i = 0; i < 4; ++i)
                        {
                            constexpr std::wstring_view hex = L"0123456789abcdefABCDEF";
                            const auto digit = hex.find(text[offset++]);
                            if (digit == std::wstring_view::npos)
                            {
                                return false;
                            }
                            codeUnit = 16 * codeUnit + static_cast<unsigned int>(digit < 16 ? digit : digit - 6);
                        }
                        ch = static_cast<wchar_t>(codeUnit);
                    }
                    else
                    {
                        constexpr std::wstring_view escaped = L"\"\\/bfnrt";
                        constexpr std::wstring_view decoded = L"\"\\/\b\f\n\r\t";
                        const auto index = escaped.find(ch);
                        if (index == std::wstring_view::npos)
                        {
                            return false;
                        }
                        ch = decoded[index];
                    }
                }
                if (ch != expected)
                {
                    return false;
                }
            }
            return offset == text.size();
        }

        inline std::wstring_view TakeValue(std::wstring_view& input)
        {
            SkipWhitespace(input);
            const auto value = input;
            if (input.starts_with(L'"'))
            {
                return TakeString(input);
            }
            if (input.starts_with(L'{') || input.starts_with(L'['))
            {
                // The JSON is already parsed, so only depth and string boundaries matter here.
                std::size_t depth = 1;
                input.remove_prefix(1);
                while (depth != 0 && !input.empty())
                {
                    const auto ch = input.front();
                    if (ch == L'"')
                    {
                        if (TakeString(input).empty())
                        {
                            return {};
                        }
                        continue;
                    }
                    input.remove_prefix(1);
                    if (ch == L'{' || ch == L'[')
                    {
                        ++depth;
                    }
                    else if (ch == L'}' || ch == L']')
                    {
                        --depth;
                    }
                }
                if (depth != 0)
                {
                    return {};
                }
            }
            else
            {
                const auto end = input.find_first_of(L",]} \t\r\n");
                input.remove_prefix(end == std::wstring_view::npos ? input.size() : end);
            }
            return value.substr(0, value.size() - input.size());
        }

        inline std::wstring_view FindProperty(std::wstring_view object, std::wstring_view name)
        {
            if (!Consume(object, L'{') || Consume(object, L'}'))
            {
                return {};
            }

            std::wstring_view result;
            do
            {
                SkipWhitespace(object);
                const auto key = TakeString(object);
                if (key.empty() || !Consume(object, L':'))
                {
                    return {};
                }
                const auto value = TakeValue(object);
                if (value.empty())
                {
                    return {};
                }
                if (MatchesName(key, name))
                {
                    if (!result.empty())
                    {
                        return {};
                    }
                    result = value;
                }
            } while (Consume(object, L','));

            if (!Consume(object, L'}'))
            {
                return {};
            }
            SkipWhitespace(object);
            return object.empty() ? result : std::wstring_view{};
        }
    }

    // Input must be valid JSON text and outlive the returned views. Non-object entries have empty views;
    // an ambiguous section or array name yields no entries.
    inline std::vector<std::wstring_view> ReadEntries(std::wstring_view json, std::wstring_view sectionName, std::wstring_view arrayName)
    {
        auto array = Details::FindProperty(Details::FindProperty(json, sectionName), arrayName);
        if (!Details::Consume(array, L'[') || Details::Consume(array, L']'))
        {
            return {};
        }

        std::vector<std::wstring_view> entries;
        do
        {
            const auto entry = Details::TakeValue(array);
            if (entry.empty())
            {
                return {};
            }
            entries.push_back(entry.starts_with(L'{') ? entry : std::wstring_view{});
        } while (Details::Consume(array, L','));

        if (!Details::Consume(array, L']') || !array.empty())
        {
            return {};
        }
        return entries;
    }
}
