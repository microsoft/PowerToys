#pragma once

#include <string>
#include <utility>
#include <vector>

namespace KeySearch
{
    constexpr DWORD PlayPauseMediaKeyCode = 0xB3;

    std::wstring Normalize(const std::wstring& text);

    // Returns the index of the best matching key, or -1 when nothing matches.
    int FindBestMatchIndex(const std::vector<std::pair<DWORD, std::wstring>>& keys, const std::wstring& query);
}
