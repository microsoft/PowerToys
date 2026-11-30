// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "Win32FilenameRules.h"

#include <climits>

namespace PowerRenameLib::FilenameRules
{
    namespace
    {
        constexpr bool EqualsAscii(std::wstring_view name, std::wstring_view ascii) noexcept
        {
            if (name.size() != ascii.size())
            {
                return false;
            }

            for (size_t i = 0; i < ascii.size(); ++i)
            {
                if (UpperAscii(name[i]) != ascii[i])
                {
                    return false;
                }
            }

            return true;
        }

        constexpr bool DeviceDigit(wchar_t ch) noexcept
        {
            return (ch >= L'1' && ch <= L'9') ||
                   ch == L'\u00B9' || ch == L'\u00B2' || ch == L'\u00B3';
        }

        // Win32 normalizes a trailing ASCII dot or space away in a path
        // component. Checking the canonical device stem makes CON .txt as
        // unsafe as CON.txt without rejecting names with internal whitespace.
        std::wstring_view DeviceStem(std::wstring_view name) noexcept
        {
            const size_t dot = name.find(L'.');
            if (dot != std::wstring_view::npos)
            {
                name = name.substr(0, dot);
            }

            while (!name.empty() && (name.back() == L' ' || name.back() == L'.'))
            {
                name.remove_suffix(1);
            }

            return name;
        }
    }

    bool IsReservedDeviceName(std::wstring_view name) noexcept
    {
        const std::wstring_view stem = DeviceStem(name);
        if (stem.empty())
        {
            return false;
        }

        if (EqualsAscii(stem, L"CON") ||
            EqualsAscii(stem, L"PRN") ||
            EqualsAscii(stem, L"AUX") ||
            EqualsAscii(stem, L"NUL") ||
            EqualsAscii(stem, L"CONIN$") ||
            EqualsAscii(stem, L"CONOUT$"))
        {
            return true;
        }

        return stem.size() == 4 &&
               ((UpperAscii(stem[0]) == L'C' &&
                 UpperAscii(stem[1]) == L'O' &&
                 UpperAscii(stem[2]) == L'M') ||
                (UpperAscii(stem[0]) == L'L' &&
                 UpperAscii(stem[1]) == L'P' &&
                 UpperAscii(stem[2]) == L'T')) &&
               DeviceDigit(stem[3]);
    }

    Result ValidateLeaf(std::wstring_view name, size_t maxComponentUnits) noexcept
    {
        if (name.empty())
        {
            return { Problem::Empty, 0 };
        }

        if (name == L"." || name == L"..")
        {
            return { Problem::DotComponent, 0 };
        }

        for (size_t i = 0; i < name.size(); ++i)
        {
            const wchar_t current = name[i];
            if (current < 0x20)
            {
                return { Problem::ControlCharacter, i };
            }

            if (ForbiddenCharacter(current))
            {
                return { Problem::InvalidCharacter, i };
            }

#if WCHAR_MAX <= 0xFFFF
            // A UTF-16 high surrogate requires a low surrogate next. Invalid
            // code-unit sequences can otherwise behave inconsistently across
            // the preview, shell API and filesystem normalization.
            if (current >= 0xD800 && current <= 0xDBFF)
            {
                if (i + 1 == name.size() ||
                    name[i + 1] < 0xDC00 || name[i + 1] > 0xDFFF)
                {
                    return { Problem::UnpairedSurrogate, i };
                }

                ++i;
            }
            else if (current >= 0xDC00 && current <= 0xDFFF)
            {
                return { Problem::UnpairedSurrogate, i };
            }
#endif
        }

        if (name.back() == L' ')
        {
            return { Problem::TrailingSpace, name.size() - 1 };
        }

        if (name.back() == L'.')
        {
            return { Problem::TrailingPeriod, name.size() - 1 };
        }

        if (IsReservedDeviceName(name))
        {
            return { Problem::ReservedDevice, 0 };
        }

        if (maxComponentUnits != 0 && name.size() > maxComponentUnits)
        {
            return { Problem::TooLong, maxComponentUnits };
        }

        return {};
    }
}
