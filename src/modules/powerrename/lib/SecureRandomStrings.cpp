// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif

#include "SecureRandomStrings.h"

#include <algorithm>
#include <array>
#include <limits>
#include <random>
#include <string>
#include <vector>

#ifdef _WIN32
#include <bcrypt.h>
#pragma comment(lib, "bcrypt.lib")
#endif

namespace PowerRenameLib::RandomStrings
{
    bool SystemEntropy::Fill(std::span<uint8_t> output)
    {
        if (output.empty())
        {
            return true;
        }

#ifdef _WIN32
        // The system-preferred provider supports a nullptr algorithm handle,
        // and Windows 10+ includes the algorithm without an external package.
        // Chunk size is small (<= 512), so ULONG conversion is always safe.
        if (output.size() > static_cast<size_t>(std::numeric_limits<ULONG>::max()))
        {
            return false;
        }

        return BCryptGenRandom(nullptr,
                               reinterpret_cast<PUCHAR>(output.data()),
                               static_cast<ULONG>(output.size()),
                               BCRYPT_USE_SYSTEM_PREFERRED_RNG) == 0;
#else
        // Portable test harness only. Windows production builds use the native
        // OS cryptographic RNG above; no security claim is made for this branch.
        std::random_device device;
        for (uint8_t& byte : output)
        {
            byte = static_cast<uint8_t>(device() & 0xFFu);
        }
        return true;
#endif
    }

    bool GenerateWithEntropy(std::string_view alphabet,
                             size_t requestedLength,
                             EntropySource& source,
                             std::string& output)
    {
        if (requestedLength == 0 || requestedLength > MaxTokenLength ||
            alphabet.empty() || alphabet.size() > 256)
        {
            return false;
        }

        // Character-set alphabets should be unique. Multiple copies of the
        // same character would create a biased output even with a uniform RNG.
        std::array<bool, 256> seen{};
        for (unsigned char ch : alphabet)
        {
            if (seen[ch])
            {
                return false;
            }
            seen[ch] = true;
        }

        const unsigned modulus = 256;
        const unsigned alphabetSize = static_cast<unsigned>(alphabet.size());
        const unsigned acceptedRange = modulus - modulus % alphabetSize;

        std::string candidate;
        candidate.reserve(requestedLength);
        std::array<uint8_t, 256> sample{};

        // Rejection is normally rare for PowerRename's digit/letter/ASCII
        // alphabets. Bound work to avoid a hung UI if an entropy source fails,
        // repeatedly returns rejected values, or is mocked incorrectly.
        const size_t maxSamples = requestedLength * 16 + 256;
        size_t consumed = 0;
        while (candidate.size() < requestedLength && consumed < maxSamples)
        {
            const size_t remainingBudget = maxSamples - consumed;
            const size_t wanted = std::min(sample.size(), remainingBudget);
            if (wanted == 0 || !source.Fill(std::span(sample.data(), wanted)))
            {
                return false;
            }

            for (size_t i = 0; i < wanted && candidate.size() < requestedLength; ++i)
            {
                ++consumed;
                const unsigned raw = sample[i];
                if (raw >= acceptedRange)
                {
                    continue;
                }

                candidate.push_back(alphabet[raw % alphabetSize]);
            }
        }

        if (candidate.size() != requestedLength)
        {
            return false;
        }

        output.swap(candidate);
        return true;
    }

    bool Generate(std::string_view alphabet,
                  size_t requestedLength,
                  std::string& output)
    {
        SystemEntropy entropy;
        return GenerateWithEntropy(alphabet, requestedLength, entropy, output);
    }
}
