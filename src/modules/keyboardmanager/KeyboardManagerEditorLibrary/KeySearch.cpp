#include "pch.h"
#include "KeySearch.h"

#include <algorithm>
#include <cwctype>

namespace
{
    bool IsSeparator(wchar_t c)
    {
        return c == L'/' || c == L'-' || c == L'_' || c == L'\\' || iswspace(c);
    }

    std::vector<std::wstring> SplitTokens(const std::wstring& text)
    {
        std::vector<std::wstring> tokens;
        std::wstring current;
        for (wchar_t c : text)
        {
            if (c == L' ')
            {
                if (!current.empty())
                {
                    tokens.push_back(current);
                    current.clear();
                }
            }
            else
            {
                current.push_back(c);
            }
        }

        if (!current.empty())
        {
            tokens.push_back(current);
        }

        return tokens;
    }

    bool StartsWith(const std::wstring& value, const std::wstring& prefix)
    {
        return value.size() >= prefix.size() && value.compare(0, prefix.size(), prefix) == 0;
    }

    bool Contains(const std::wstring& value, const std::wstring& part)
    {
        return value.find(part) != std::wstring::npos;
    }

    bool TokensMatch(const std::wstring& normalizedName, const std::wstring& normalizedQuery)
    {
        auto queryTokens = SplitTokens(normalizedQuery);
        auto nameTokens = SplitTokens(normalizedName);
        if (queryTokens.empty())
        {
            return false;
        }

        for (const auto& queryToken : queryTokens)
        {
            bool matched = false;
            for (const auto& nameToken : nameTokens)
            {
                if (StartsWith(nameToken, queryToken) || Contains(nameToken, queryToken))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    bool IsPlayPauseMediaAlias(const std::wstring& normalizedQuery)
    {
        return normalizedQuery == L"play pause" ||
               normalizedQuery == L"playpause" ||
               normalizedQuery == L"play pause media" ||
               normalizedQuery == L"media play pause" ||
               normalizedQuery == L"pause play";
    }

    std::wstring Compact(const std::wstring& text)
    {
        std::wstring compact;
        compact.reserve(text.size());
        for (wchar_t c : text)
        {
            if (c != L' ')
            {
                compact.push_back(c);
            }
        }
        return compact;
    }

    int ScoreKey(DWORD keyCode, const std::wstring& displayName, const std::wstring& normalizedQuery)
    {
        const std::wstring normalizedName = KeySearch::Normalize(displayName);
        if (normalizedName.empty() || normalizedQuery.empty())
        {
            return -1;
        }

        if (normalizedName == normalizedQuery)
        {
            return 0;
        }

        if (keyCode == KeySearch::PlayPauseMediaKeyCode && IsPlayPauseMediaAlias(normalizedQuery))
        {
            return 0;
        }

        if (StartsWith(normalizedName, normalizedQuery))
        {
            return 1;
        }

        if (TokensMatch(normalizedName, normalizedQuery))
        {
            return 2;
        }

        if (Contains(normalizedName, normalizedQuery))
        {
            return 3;
        }

        const std::wstring compactQuery = Compact(normalizedQuery);
        if (!compactQuery.empty() && Contains(Compact(normalizedName), compactQuery))
        {
            return 4;
        }

        return -1;
    }
}

namespace KeySearch
{
    std::wstring Normalize(const std::wstring& text)
    {
        std::wstring normalized;
        normalized.reserve(text.size());
        bool previousWasSpace = false;

        size_t start = 0;
        while (start < text.size() && iswspace(text[start]))
        {
            ++start;
        }

        size_t end = text.size();
        while (end > start && iswspace(text[end - 1]))
        {
            --end;
        }

        for (size_t i = start; i < end; ++i)
        {
            wchar_t c = static_cast<wchar_t>(towlower(text[i]));
            if (IsSeparator(c))
            {
                if (!previousWasSpace && !normalized.empty())
                {
                    normalized.push_back(L' ');
                    previousWasSpace = true;
                }
                continue;
            }

            normalized.push_back(c);
            previousWasSpace = false;
        }

        if (!normalized.empty() && normalized.back() == L' ')
        {
            normalized.pop_back();
        }

        return normalized;
    }

    int FindBestMatchIndex(const std::vector<std::pair<DWORD, std::wstring>>& keys, const std::wstring& query)
    {
        const std::wstring normalizedQuery = Normalize(query);
        if (normalizedQuery.empty())
        {
            return -1;
        }

        int bestIndex = -1;
        int bestScore = 100;
        for (int i = 0; i < static_cast<int>(keys.size()); ++i)
        {
            const int score = ScoreKey(keys[i].first, keys[i].second, normalizedQuery);
            if (score >= 0 && score < bestScore)
            {
                bestScore = score;
                bestIndex = i;
                if (bestScore == 0)
                {
                    break;
                }
            }
        }

        return bestIndex;
    }
}
