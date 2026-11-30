// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <cstdint>
#include <string_view>

namespace PowerRenameLib::FilenameRules
{
    // Paths must be decomposed before calling this API. The path separator is
    // invalid for a single component, not a delimiter that this API accepts.
    enum class Problem : uint8_t
    {
        None,
        Empty,
        DotComponent,
        InvalidCharacter,
        ControlCharacter,
        TrailingSpace,
        TrailingPeriod,
        ReservedDevice,
        TooLong,
        UnpairedSurrogate,
    };

    struct Result
    {
        Problem problem = Problem::None;
        size_t offset = 0;

        [[nodiscard]] constexpr bool valid() const noexcept
        {
            return problem == Problem::None;
        }

        [[nodiscard]] constexpr explicit operator bool() const noexcept
        {
            return valid();
        }
    };

    // Returns the first validation problem with a UTF-16-unit offset on
    // Windows. maxComponentUnits == 0 disables the optional length limit:
    // callers can pass the volume-specific limit after GetVolumeInformationW.
    [[nodiscard]] Result ValidateLeaf(
        std::wstring_view name,
        size_t maxComponentUnits = 0) noexcept;

    // Windows allows a device name followed by an extension to address the
    // same reserved device, for example NUL.txt. Superscript ¹, ² and ³ are
    // reserved after COM and LPT as documented by the Win32 file-name rules.
    [[nodiscard]] bool IsReservedDeviceName(std::wstring_view name) noexcept;

    // Performs only ordinal ASCII folding for the fixed Windows device-name
    // syntax; does not change or case-normalize arbitrary user filenames.
    [[nodiscard]] constexpr wchar_t UpperAscii(wchar_t ch) noexcept
    {
        return ch >= L'a' && ch <= L'z' ? ch - (L'a' - L'A') : ch;
    }

    [[nodiscard]] constexpr bool ForbiddenCharacter(wchar_t ch) noexcept
    {
        switch (ch)
        {
        case L'<':
        case L'>':
        case L':':
        case L'"':
        case L'/':
        case L'\\':
        case L'|':
        case L'?':
        case L'*':
            return true;
        default:
            return false;
        }
    }
}
