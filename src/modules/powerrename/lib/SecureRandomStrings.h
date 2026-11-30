// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <cstdint>
#include <span>
#include <string>
#include <string_view>

namespace PowerRenameLib::RandomStrings
{
    // PowerRename character tokens are limited by the typical Win32 filename
    // component limit. This bound also prevents excessive allocation from a
    // malformed or hostile macro.
    constexpr size_t MaxTokenLength = 255;

    // Injection point for deterministic native tests. This deliberately
    // separates randomness acquisition from character-set mapping.
    class EntropySource
    {
    public:
        virtual ~EntropySource() = default;
        virtual bool Fill(std::span<uint8_t> output) = 0;
    };

    // Production implementation uses BCryptGenRandom on Windows. It never
    // retains entropy or shares mutable PRNG state between GUI threads.
    class SystemEntropy final : public EntropySource
    {
    public:
        bool Fill(std::span<uint8_t> output) override;
    };

    // A bounded rejection sampler maps random octets into an alphabet without
    // modulo bias. Rejecting values >= 256 - (256 % alphabet.size()) prevents
    // characters at the beginning of non-power-of-two alphabets from being
    // more likely than the others.
    //
    // On failure, output is unchanged. In particular, partial random tokens
    // must never leak into a filename when entropy acquisition fails.
    [[nodiscard]] bool GenerateWithEntropy(std::string_view alphabet,
                                           size_t requestedLength,
                                           EntropySource& source,
                                           std::string& output);

    [[nodiscard]] bool Generate(std::string_view alphabet,
                                size_t requestedLength,
                                std::string& output);
}
