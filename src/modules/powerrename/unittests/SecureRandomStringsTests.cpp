// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "SecureRandomStrings.h"

#include <algorithm>
#include <array>
#include <map>
#include <numeric>
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::RandomStrings;

namespace PowerRenameSecureRandomTests
{
    class CyclingEntropy final : public EntropySource
    {
    public:
        explicit CyclingEntropy(uint8_t first = 0) : next(first) {}

        bool Fill(std::span<uint8_t> result) override
        {
            ++callCount;
            for (uint8_t& byte : result)
            {
                byte = next++;
            }
            return true;
        }

        uint8_t next;
        size_t callCount = 0;
    };

    class ConstantEntropy final : public EntropySource
    {
    public:
        explicit ConstantEntropy(uint8_t value) : value(value) {}

        bool Fill(std::span<uint8_t> result) override
        {
            std::fill(result.begin(), result.end(), value);
            ++callCount;
            return true;
        }

        uint8_t value;
        size_t callCount = 0;
    };

    class FailingEntropy final : public EntropySource
    {
    public:
        bool Fill(std::span<uint8_t> result) override
        {
            std::fill(result.begin(), result.end(), 17);
            return false;
        }
    };

    class FailAfterFirstFill final : public EntropySource
    {
    public:
        bool Fill(std::span<uint8_t> result) override
        {
            if (++callCount > 1)
            {
                return false;
            }
            std::fill(result.begin(), result.end(), 255);
            return true;
        }

        size_t callCount = 0;
    };

    TEST_CLASS(RandomTokenGeneration)
    {
    private:
        static void AssertOnlyCharacters(std::string_view output, std::string_view alphabet)
        {
            for (const char ch : output)
            {
                Assert::IsTrue(alphabet.find(ch) != std::string_view::npos);
            }
        }

    public:
        TEST_METHOD(RejectsEmptyCharacterSet)
        {
            CyclingEntropy entropy;
            std::string result = "unchanged";
            Assert::IsFalse(GenerateWithEntropy("", 10, entropy, result));
            Assert::AreEqual("unchanged", result.c_str());
            Assert::AreEqual(size_t{ 0 }, entropy.callCount);
        }

        TEST_METHOD(RejectsEmptyRequestedLength)
        {
            CyclingEntropy entropy;
            std::string result = "before";
            Assert::IsFalse(GenerateWithEntropy("0123456789", 0, entropy, result));
            Assert::AreEqual("before", result.c_str());
        }

        TEST_METHOD(RejectsOversizedTokensBeforeAcquiringEntropy)
        {
            CyclingEntropy entropy;
            std::string result = "before";
            Assert::IsFalse(GenerateWithEntropy("0123456789", 256, entropy, result));
            Assert::IsFalse(GenerateWithEntropy("0123456789", 2000, entropy, result));
            Assert::AreEqual(size_t{ 0 }, entropy.callCount);
            Assert::AreEqual("before", result.c_str());
        }

        TEST_METHOD(RejectsDuplicateAlphabetCharacters)
        {
            CyclingEntropy entropy;
            std::string output = "original";
            Assert::IsFalse(GenerateWithEntropy("112345", 10, entropy, output));
            Assert::IsFalse(GenerateWithEntropy("ABCABC", 10, entropy, output));
            Assert::AreEqual("original", output.c_str());
            Assert::AreEqual(size_t{ 0 }, entropy.callCount);
        }

        TEST_METHOD(OneCharacterAlphabetIsAlwaysThatCharacter)
        {
            CyclingEntropy entropy;
            std::string output;
            Assert::IsTrue(GenerateWithEntropy("Z", 100, entropy, output));
            Assert::AreEqual(std::string(100, 'Z'), output);
        }

        TEST_METHOD(CanGenerateMaximumLength)
        {
            CyclingEntropy entropy;
            std::string output;
            Assert::IsTrue(GenerateWithEntropy("abcdef", 255, entropy, output));
            Assert::AreEqual(size_t{ 255 }, output.size());
            AssertOnlyCharacters(output, "abcdef");
        }

        TEST_METHOD(GeneratesDigitsOnly)
        {
            CyclingEntropy entropy;
            std::string output;
            Assert::IsTrue(GenerateWithEntropy("0123456789", 255, entropy, output));
            AssertOnlyCharacters(output, "0123456789");
        }

        TEST_METHOD(GeneratesLettersOnly)
        {
            CyclingEntropy entropy;
            std::string output;
            const std::string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
            Assert::IsTrue(GenerateWithEntropy(alphabet, 255, entropy, output));
            AssertOnlyCharacters(output, alphabet);
        }

        TEST_METHOD(GeneratesAlphanumericTokens)
        {
            CyclingEntropy entropy;
            std::string output;
            const std::string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            Assert::IsTrue(GenerateWithEntropy(alphabet, 255, entropy, output));
            AssertOnlyCharacters(output, alphabet);
        }

        TEST_METHOD(DeterministicEntropyMakesOutputReproducible)
        {
            CyclingEntropy first(17);
            CyclingEntropy second(17);
            std::string a;
            std::string b;
            Assert::IsTrue(GenerateWithEntropy("0123456789ABCDEF", 64, first, a));
            Assert::IsTrue(GenerateWithEntropy("0123456789ABCDEF", 64, second, b));
            Assert::AreEqual(a, b);
        }

        TEST_METHOD(ConstantEntropyMapsToExpectedAlphabetIndex)
        {
            ConstantEntropy entropy(4);
            std::string output;
            Assert::IsTrue(GenerateWithEntropy("abcdefgh", 64, entropy, output));
            Assert::AreEqual(std::string(64, 'e'), output);
        }

        TEST_METHOD(RejectionSamplerRejectsOutOfRangeOctets)
        {
            ConstantEntropy entropy(255);
            std::string output = "unchanged";
            Assert::IsFalse(GenerateWithEntropy("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 10, entropy, output));
            Assert::AreEqual("unchanged", output.c_str());
            Assert::IsTrue(entropy.callCount > 1);
        }

        TEST_METHOD(UniformByteCycleHasNoModuloBiasForSixtyTwoCharacters)
        {
            CyclingEntropy entropy;
            const std::string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            std::string output;
            Assert::IsTrue(GenerateWithEntropy(alphabet, 248, entropy, output));
            std::array<size_t, 62> frequencies{};
            for (char ch : output)
            {
                const size_t pos = alphabet.find(ch);
                Assert::IsTrue(pos < alphabet.size());
                ++frequencies[pos];
            }
            for (const size_t count : frequencies)
            {
                Assert::AreEqual(size_t{ 4 }, count);
            }
        }

        TEST_METHOD(EntropyFailureLeavesOutputUnchanged)
        {
            FailingEntropy entropy;
            std::string output = "original filename";
            Assert::IsFalse(GenerateWithEntropy("0123456789", 10, entropy, output));
            Assert::AreEqual("original filename", output.c_str());
        }

        TEST_METHOD(LateEntropyFailureLeavesOutputUnchanged)
        {
            FailAfterFirstFill entropy;
            std::string output = "keep-this";
            Assert::IsFalse(GenerateWithEntropy("0123456789", 10, entropy, output));
            Assert::AreEqual("keep-this", output.c_str());
            Assert::IsTrue(entropy.callCount > 1);
        }

        TEST_METHOD(EmptyOutputIsFilledOnSuccess)
        {
            CyclingEntropy entropy;
            std::string output;
            Assert::IsTrue(GenerateWithEntropy("ABC", 5, entropy, output));
            Assert::AreEqual(size_t{ 5 }, output.size());
        }

        TEST_METHOD(ExistingOutputIsReplacedAtomicallyOnSuccess)
        {
            CyclingEntropy entropy;
            std::string output = "before";
            Assert::IsTrue(GenerateWithEntropy("ABC", 8, entropy, output));
            Assert::AreEqual(size_t{ 8 }, output.size());
            Assert::IsTrue(output != "before");
        }

        TEST_METHOD(FullByteAlphabetMapsAllValuesWithoutRejection)
        {
            std::string alphabet;
            alphabet.reserve(256);
            for (int i = 0; i < 256; ++i)
            {
                alphabet.push_back(static_cast<char>(i));
            }
            CyclingEntropy entropy;
            std::string output;
            Assert::IsTrue(GenerateWithEntropy(alphabet, 255, entropy, output));
            Assert::AreEqual(size_t{ 255 }, output.size());
            for (int i = 0; i < 255; ++i)
            {
                Assert::AreEqual(static_cast<unsigned>(i), static_cast<unsigned>(static_cast<uint8_t>(output[i])));
            }
        }

        TEST_METHOD(RandomizedAlphabetAndLengthPropertyCoverage)
        {
            std::mt19937 rng(0x724B9A7u);
            const std::string pool = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-";
            for (int trial = 0; trial < 6000; ++trial)
            {
                std::string alphabet = pool;
                std::shuffle(alphabet.begin(), alphabet.end(), rng);
                alphabet.resize(1 + (rng() % pool.size()));
                const size_t length = 1 + (rng() % 255);
                CyclingEntropy entropy(static_cast<uint8_t>(rng()));
                std::string result;
                Assert::IsTrue(GenerateWithEntropy(alphabet, length, entropy, result));
                Assert::AreEqual(length, result.size());
                AssertOnlyCharacters(result, alphabet);
            }
        }

        TEST_METHOD(ProductionEntropyProducesValidFileNameAlphabet)
        {
            std::string output;
            Assert::IsTrue(Generate("abcdefghijklmnopqrstuvwxyz0123456789", 24, output));
            Assert::AreEqual(size_t{ 24 }, output.size());
            AssertOnlyCharacters(output, "abcdefghijklmnopqrstuvwxyz0123456789");
        }
    };
}
