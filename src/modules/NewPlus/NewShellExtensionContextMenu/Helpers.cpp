// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "Helpers.h"
#include <cwchar>
#include <string>
#include <string_view>

// Minimal subset of PowerRename Helpers used by NewPlus
// This is a copy from PowerRename main branch to avoid cross-module dependencies

namespace
{
    // Use the name's own locale: this runs in Explorer, so it must not change the process-wide C locale.
    void CapitalizeFirstLetter(_In_ PCWSTR localeName, _Inout_ PWSTR text)
    {
        wchar_t upper = L'\0';
        if (text[0] != L'\0' && LCMapStringEx(localeName, LCMAP_UPPERCASE, text, 1, &upper, 1, nullptr, nullptr, 0) == 1)
        {
            text[0] = upper;
        }
    }
}

HRESULT GetDatedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, SYSTEMTIME fileTime)
{
    if (!source || source[0] == L'\0')
    {
        return E_INVALIDARG;
    }

    if (wcschr(source, L'$') == nullptr)
    {
        return StringCchCopy(result, cchMax, source);
    }

    const std::wstring_view src(source);
    std::wstring res;
    res.reserve(src.size() + 32);

    const int hour12 = (fileTime.wHour % 12) == 0 ? 12 : (fileTime.wHour % 12);

    // Lazily query user locale and locale date names only if $MMMM/$MMM/$DDDD/$DDD appear.
    bool localeLoaded = false;
    wchar_t localeName[LOCALE_NAME_MAX_LENGTH]{};
    auto ensureLocale = [&]() -> PCWSTR {
        if (!localeLoaded)
        {
            if (GetUserDefaultLocaleName(localeName, LOCALE_NAME_MAX_LENGTH) == 0)
            {
                StringCchCopy(localeName, LOCALE_NAME_MAX_LENGTH, L"en-US");
            }
            localeLoaded = true;
        }
        return localeName;
    };

    std::wstring monthLong;
    std::wstring monthShort;
    std::wstring dayLong;
    std::wstring dayShort;
    auto getFormattedPart = [&](std::wstring& cache, PCWSTR format) -> const std::wstring& {
        if (cache.empty())
        {
            wchar_t formattedDate[MAX_PATH] = { 0 };
            PCWSTR loc = ensureLocale();
            if (GetDateFormatEx(loc, 0, &fileTime, format, formattedDate, MAX_PATH, nullptr) > 0)
            {
                CapitalizeFirstLetter(loc, formattedDate);
                cache = formattedDate;
            }
        }
        return cache;
    };

    auto appendFormatted = [&](PCWSTR fmt, int value) {
        wchar_t buf[32]{};
        if (SUCCEEDED(StringCchPrintfW(buf, ARRAYSIZE(buf), fmt, value)))
        {
            res.append(buf);
        }
    };

    size_t i = 0;
    const size_t n = src.size();
    while (i < n)
    {
        const size_t dollarPos = src.find(L'$', i);
        if (dollarPos == std::wstring_view::npos)
        {
            res.append(src.substr(i));
            break;
        }

        res.append(src.substr(i, dollarPos - i));

        size_t dollarEnd = dollarPos;
        while (dollarEnd < n && src[dollarEnd] == L'$')
        {
            ++dollarEnd;
        }
        const size_t dollarCount = dollarEnd - dollarPos;

        // Even runs of '$' are escaped pairs ($$, $$$$, ...) and never introduce a token.
        if ((dollarCount & 1) == 0 || dollarEnd == n)
        {
            res.append(dollarCount, L'$');
            i = dollarEnd;
            continue;
        }

        const std::wstring_view rest = src.substr(dollarEnd);
        size_t consumed = 0;
        auto matchToken = [&](std::wstring_view token) -> bool {
            if (rest.starts_with(token))
            {
                consumed = token.size();
                return true;
            }
            return false;
        };

        const size_t prefixPos = res.size();
        res.append(dollarCount - 1, L'$');
        bool matched = true;

        switch (rest[0])
        {
        case L'Y':
            if (matchToken(L"YYYY"))
            {
                appendFormatted(L"%04d", fileTime.wYear);
            }
            else if (matchToken(L"YY"))
            {
                appendFormatted(L"%02d", fileTime.wYear % 100);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wYear % 10);
            }
            break;

        case L'M':
            if (matchToken(L"MMMM"))
            {
                res.append(getFormattedPart(monthLong, L"MMMM"));
            }
            else if (matchToken(L"MMM"))
            {
                res.append(getFormattedPart(monthShort, L"MMM"));
            }
            else if (matchToken(L"MM"))
            {
                appendFormatted(L"%02d", fileTime.wMonth);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wMonth);
            }
            break;

        case L'D':
            if (matchToken(L"DDDD"))
            {
                res.append(getFormattedPart(dayLong, L"dddd"));
            }
            else if (matchToken(L"DDD"))
            {
                res.append(getFormattedPart(dayShort, L"ddd"));
            }
            else if (matchToken(L"DD"))
            {
                appendFormatted(L"%02d", fileTime.wDay);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wDay);
            }
            break;

        case L'H':
            if (matchToken(L"HH"))
            {
                appendFormatted(L"%02d", hour12);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", hour12);
            }
            break;

        case L'T':
            if (matchToken(L"TT"))
            {
                res.append((fileTime.wHour < 12) ? L"AM" : L"PM");
            }
            else
            {
                matched = false;
            }
            break;

        case L't':
            if (matchToken(L"tt"))
            {
                res.append((fileTime.wHour < 12) ? L"am" : L"pm");
            }
            else
            {
                matched = false;
            }
            break;

        case L'h':
            if (matchToken(L"hh"))
            {
                appendFormatted(L"%02d", fileTime.wHour);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wHour);
            }
            break;

        case L'm':
            if (matchToken(L"mm"))
            {
                appendFormatted(L"%02d", fileTime.wMinute);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wMinute);
            }
            break;

        case L's':
            if (matchToken(L"ss"))
            {
                appendFormatted(L"%02d", fileTime.wSecond);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wSecond);
            }
            break;

        case L'f':
            if (matchToken(L"fff"))
            {
                appendFormatted(L"%03d", fileTime.wMilliseconds);
            }
            else if (matchToken(L"ff"))
            {
                appendFormatted(L"%02d", fileTime.wMilliseconds / 10);
            }
            else
            {
                consumed = 1;
                appendFormatted(L"%d", fileTime.wMilliseconds / 100);
            }
            break;

        default:
            matched = false;
            break;
        }

        if (!matched)
        {
            res.resize(prefixPos);
            res.append(dollarCount, L'$');
            i = dollarEnd;
        }
        else
        {
            i = dollarEnd + consumed;
        }
    }

    return StringCchCopy(result, cchMax, res.c_str());
}
