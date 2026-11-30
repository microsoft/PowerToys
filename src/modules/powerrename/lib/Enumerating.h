#pragma once

#include "pch.h"

#include <algorithm>
#include <cstdint>
#include <limits>

struct EnumSpan
{
    size_t offset = 0;
    size_t length = 0;
};

struct EnumOptions
{
    std::optional<int> start;
    std::optional<int> increment;
    std::optional<uint32_t> padding;

    EnumSpan replaceStrSpan;

    std::strong_ordering operator<=>(const EnumOptions& rhs) const noexcept
    {
        return std::make_tuple(start, increment, padding) <=> std::make_tuple(rhs.start, rhs.increment, rhs.padding);
    }

    bool operator==(const EnumOptions& rhs) const noexcept
    {
        return std::make_tuple(start, increment, padding) == std::make_tuple(rhs.start, rhs.increment, rhs.padding);
    }
};

std::vector<EnumOptions> parseEnumOptions(const std::wstring& replaceWith);

struct Enumerator
{
    inline Enumerator(EnumOptions options) :
        start{ options.start.value_or(0) }, increment{ options.increment.value_or(1) }, padding{ options.padding.value_or(0) % MAX_PATH }, replaceStrSpan{ options.replaceStrSpan }
    {
    }

    inline int32_t enumerate(const unsigned long index) const
    {
        // The original mixed signed/unsigned multiplication could overflow and
        // produce unrelated negative counter values. Saturate at the documented
        // 32-bit counter boundary instead of invoking undefined signed behavior.
        const int64_t value = static_cast<int64_t>(start) +
                              static_cast<int64_t>(index) * static_cast<int64_t>(increment);
        return static_cast<int32_t>(std::clamp(value,
                                               static_cast<int64_t>(std::numeric_limits<int32_t>::min()),
                                               static_cast<int64_t>(std::numeric_limits<int32_t>::max())));
    }

    inline size_t printTo(wchar_t* buf, const size_t bufSize, const unsigned long index) const
    {
        if (buf == nullptr || bufSize == 0)
        {
            return 0;
        }

        buf[0] = L'\0';
        const int32_t number = enumerate(index);
        const std::wstring unpadded = std::to_wstring(number);
        if (unpadded.size() >= bufSize)
        {
            return 0;
        }

        const size_t paddedWidth = std::max(unpadded.size(), static_cast<size_t>(padding));
        const int width = paddedWidth < bufSize ? static_cast<int>(padding) : 0;
        const int written = swprintf_s(buf, bufSize, L"%0*d", width, number);
        return written < 0 ? 0 : static_cast<size_t>(written);
    }

    EnumSpan replaceStrSpan;

private:
    int start;
    int increment;
    uint32_t padding;
};
