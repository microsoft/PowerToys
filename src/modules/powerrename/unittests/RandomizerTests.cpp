#include "pch.h"
#include "Randomizer.h"

#include <algorithm>
#include <array>
#include <random>
#include <string_view>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace PowerRenameRandomizerTests
{
    TEST_CLASS(RandomTokenParserTests)
    {
    public:
        struct ValidTokenCase
        {
            const wchar_t* token;
            int length;
            bool alnum;
            bool alpha;
            bool digit;
            bool uuid;
        };

        TEST_METHOD(RecognizesDocumentedTokensExactly)
        {
            constexpr ValidTokenCase cases[] = {
                { L"${rstringalnum=0}", 0, true, false, false, false },
                { L"${rstringalnum=1}", 1, true, false, false, false },
                { L"${rstringalnum=9}", 9, true, false, false, false },
                { L"${rstringalnum=255}", 255, true, false, false, false },
                { L"${rstringalpha=0}", 0, false, true, false, false },
                { L"${rstringalpha=1}", 1, false, true, false, false },
                { L"${rstringalpha=13}", 13, false, true, false, false },
                { L"${rstringalpha=255}", 255, false, true, false, false },
                { L"${rstringdigit=0}", 0, false, false, true, false },
                { L"${rstringdigit=1}", 1, false, false, true, false },
                { L"${rstringdigit=36}", 36, false, false, true, false },
                { L"${rstringdigit=255}", 255, false, false, true, false },
                { L"${ruuidv4}", 0, false, false, false, true },
            };

            for (const auto& testCase : cases)
            {
                const std::wstring replacement(testCase.token);
                const auto results = parseRandomizerOptions(replacement);
                Assert::AreEqual(size_t{ 1 }, results.size(), testCase.token);
                const auto& found = results.front();
                Assert::AreEqual(size_t{ 0 }, found.replaceStrSpan.offset);
                Assert::AreEqual(replacement.size(), found.replaceStrSpan.length);
                Assert::AreEqual(testCase.alnum, found.alnum.value_or(false));
                Assert::AreEqual(testCase.alpha, found.alpha.value_or(false));
                Assert::AreEqual(testCase.digit, found.digit.value_or(false));
                Assert::AreEqual(testCase.uuid, found.uuid.value_or(false));
                if (testCase.uuid)
                {
                    Assert::IsFalse(found.length.has_value());
                }
                else
                {
                    Assert::IsTrue(found.length.has_value());
                    Assert::AreEqual(testCase.length, *found.length);
                }
            }
        }

        TEST_METHOD(RejectsMalformedTokensWithoutThrowing)
        {
            constexpr std::array cases = {
                L"${}",
                L"${foo}",
                L"${rstringalnum}",
                L"${rstringalnum=}",
                L"${rstringalnum=-1}",
                L"${rstringalnum=+1}",
                L"${rstringalnum=256}",
                L"${rstringalnum=99999999999999999999999999}",
                L"${rstringalnum=1x}",
                L"${rstringalpha=-1}",
                L"${rstringalpha=256}",
                L"${rstringalpha=1.5}",
                L"${rstringalpha=1  }",
                L"${rstringdigit=-1}",
                L"${rstringdigit=+1}",
                L"${rstringdigit=256}",
                L"${rstringdigit=9999999999999999999999}",
                L"${rstringdigit=2abc}",
                L"${rstringdigit= 1}",
                L"${rstringdigit=1 }",
                L"${rstringdigit=１}",
                L"${rstringdigit=١}",
                L"${rstringdigit=\n3}",
                L"${RUUidV4}",
                L"${ruuidv4anything}",
                L"${anythingruuidv4}",
                L"${prefixrstringalpha=9}",
                L"${rstringalpha=9suffix}",
                L"${rstringalpha=9rstringdigit=3}",
                L"${rstringdigit=3suffix}${not-a-token}",
            };

            for (const wchar_t* testCase : cases)
            {
                const auto options = parseRandomizerOptions(testCase);
                Assert::IsTrue(options.empty(), testCase);
            }
        }

        TEST_METHOD(RecordsOriginalOffsetsForConsecutiveAndMixedTokens)
        {
            const std::wstring text = L"pre-${rstringalpha=6}_${ruuidv4}-${rstringdigit=3}-post";
            const auto options = parseRandomizerOptions(text);
            Assert::AreEqual(size_t{ 3 }, options.size());

            const std::array<std::wstring_view, 3> tokens = {
                L"${rstringalpha=6}",
                L"${ruuidv4}",
                L"${rstringdigit=3}",
            };
            for (size_t i = 0; i < tokens.size(); ++i)
            {
                const auto& span = options[i].replaceStrSpan;
                Assert::AreEqual(text.find(tokens[i]), span.offset);
                Assert::AreEqual(tokens[i].size(), span.length);
                Assert::AreEqual(std::wstring(tokens[i]), text.substr(span.offset, span.length));
            }
        }

        TEST_METHOD(IgnoresInvalidTokensWithoutLosingSubsequentValidOnes)
        {
            const std::wstring text =
                L"${rstringdigit=-1}|${rstringalpha=7}|${rstringdigit=99999999999}|${ruuidv4}";
            const auto results = parseRandomizerOptions(text);
            Assert::AreEqual(size_t{ 2 }, results.size());
            Assert::AreEqual(text.find(L"${rstringalpha=7}"), results[0].replaceStrSpan.offset);
            Assert::AreEqual(text.find(L"${ruuidv4}"), results[1].replaceStrSpan.offset);
        }

        TEST_METHOD(HandlesNestedGroupsByContinuingAtTheInnerToken)
        {
            const std::wstring text = L"${outer${rstringdigit=3}}";
            const auto results = parseRandomizerOptions(text);
            Assert::AreEqual(size_t{ 1 }, results.size());
            Assert::AreEqual(text.find(L"${rstringdigit=3}"), results[0].replaceStrSpan.offset);
        }

        TEST_METHOD(HandlesUnterminatedGroupsWithoutException)
        {
            const std::wstring text = L"some text ${missing end";
            Assert::IsTrue(parseRandomizerOptions(text).empty());
            Assert::IsTrue(parseRandomizerOptions(L"${rstringalpha=3").empty());
            Assert::IsTrue(parseRandomizerOptions(L"${").empty());
            Assert::IsTrue(parseRandomizerOptions(L"").empty());
        }

        TEST_METHOD(LeadingZeroesPreserveTokenSpanAndNumericValue)
        {
            const std::wstring text = L"a${rstringdigit=0009}b";
            const auto results = parseRandomizerOptions(text);
            Assert::AreEqual(size_t{ 1 }, results.size());
            Assert::AreEqual(9, *results[0].length);
            Assert::AreEqual(size_t{ 1 }, results[0].replaceStrSpan.offset);
            Assert::AreEqual(std::wstring(L"${rstringdigit=0009}").size(), results[0].replaceStrSpan.length);
        }

        TEST_METHOD(OverlongZeroPaddedDigitsDoNotOverflow)
        {
            const std::wstring text = L"${rstringdigit=" + std::wstring(100000, L'0') + L"9}";
            const auto results = parseRandomizerOptions(text);
            Assert::AreEqual(size_t{ 1 }, results.size());
            Assert::AreEqual(9, *results.front().length);
        }

        TEST_METHOD(OverlongLargeNumericTokensAreSafelyRejected)
        {
            const std::wstring text = L"${rstringalnum=" + std::wstring(100000, L'9') + L"}";
            Assert::IsTrue(parseRandomizerOptions(text).empty());
        }

        TEST_METHOD(ScannedTokensHaveNonOverlappingSpans)
        {
            std::mt19937 rng(0x3ACBEu);
            const std::array<std::wstring_view, 9> fragments = {
                L"_", L"a", L"${rstringalpha=5}", L"${rstringdigit=5}",
                L"${ruuidv4}", L"${rstringdigit=999999999999}",
                L"${bad}", L"${outer${rstringalpha=2}}", L"-end",
            };

            for (int iteration = 0; iteration < 2000; ++iteration)
            {
                std::wstring input;
                for (int part = 0; part < 50; ++part)
                {
                    input += fragments[rng() % fragments.size()];
                }

                const auto parsed = parseRandomizerOptions(input);
                size_t endOfLastToken = 0;
                for (const auto& entry : parsed)
                {
                    const auto span = entry.replaceStrSpan;
                    Assert::IsTrue(entry.isValid());
                    Assert::IsTrue(span.offset >= endOfLastToken);
                    Assert::IsTrue(span.length > 3);
                    Assert::IsTrue(span.offset <= input.size());
                    Assert::IsTrue(span.length <= input.size() - span.offset);
                    const auto token = input.substr(span.offset, span.length);
                    Assert::IsTrue(token.starts_with(L"${"));
                    Assert::IsTrue(token.ends_with(L'}'));
                    endOfLastToken = span.offset + span.length;
                }
            }
        }
    };

    TEST_CLASS(RandomTokenGenerationTests)
    {
    public:
        static bool AllCharsInSet(const std::string& result, std::string_view alphabet)
        {
            return std::all_of(result.begin(), result.end(), [&](char c) {
                return alphabet.find(c) != std::string_view::npos;
            });
        }

        TEST_METHOD(AlphabeticTokensGenerateOnlyAlphabeticCharacters)
        {
            for (const int length : { 1, 5, 40, 255 })
            {
                RandomizerOptions options;
                options.alpha = true;
                options.length = length;
                const std::string result = Randomizer(options).randomize();
                Assert::AreEqual(static_cast<size_t>(length), result.size());
                Assert::IsTrue(AllCharsInSet(result, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ"));
            }
        }

        TEST_METHOD(DigitTokensGenerateOnlyDigits)
        {
            for (const int length : { 1, 9, 255 })
            {
                RandomizerOptions options;
                options.digit = true;
                options.length = length;
                const std::string result = Randomizer(options).randomize();
                Assert::AreEqual(static_cast<size_t>(length), result.size());
                Assert::IsTrue(AllCharsInSet(result, "0123456789"));
            }
        }

        TEST_METHOD(AlphanumericTokensGenerateOnlyAlphanumericCharacters)
        {
            for (const int length : { 1, 9, 36, 255 })
            {
                RandomizerOptions options;
                options.alnum = true;
                options.length = length;
                const std::string result = Randomizer(options).randomize();
                Assert::AreEqual(static_cast<size_t>(length), result.size());
                Assert::IsTrue(AllCharsInSet(result, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
            }
        }

        TEST_METHOD(MissingLengthUsesDocumentedDefault)
        {
            RandomizerOptions options;
            options.alnum = true;
            Assert::AreEqual(size_t{ 10 }, Randomizer(options).randomize().size());
        }

        TEST_METHOD(InvalidLengthsReturnEmptyWithoutAllocation)
        {
            for (const int length : { -2147483647, -1, 256, 2147483647 })
            {
                RandomizerOptions options;
                options.digit = true;
                options.length = length;
                Assert::IsTrue(Randomizer(options).randomize().empty());
            }
        }

        TEST_METHOD(ZeroLengthTokensRemainValidAndGenerateEmptyStrings)
        {
            const std::wstring replacement = L"${rstringalnum=0}${rstringalpha=0}${rstringdigit=0}";
            const auto parsed = parseRandomizerOptions(replacement);
            Assert::AreEqual(size_t{ 3 }, parsed.size());
            for (const auto& option : parsed)
            {
                Assert::IsTrue(option.isValid());
                Assert::IsTrue(option.length.has_value());
                Assert::AreEqual(0, *option.length);
                Assert::IsTrue(Randomizer(option).randomize().empty());
            }
        }

        TEST_METHOD(EmptyCategoriesCannotAccidentallyGenerateRandomText)
        {
            RandomizerOptions options;
            options.length = 12;
            Assert::IsTrue(Randomizer(options).randomize().empty());
        }

        TEST_METHOD(UUIDGenerationProducesCanonicalUnbracedShape)
        {
            RandomizerOptions options;
            options.uuid = true;
            const std::string uuid = Randomizer(options).randomize();
            Assert::AreEqual(size_t{ 36 }, uuid.size());
            for (const size_t i : { size_t{ 8 }, size_t{ 13 }, size_t{ 18 }, size_t{ 23 } })
            {
                Assert::AreEqual('-', uuid[i]);
            }
            for (size_t i = 0; i < uuid.size(); ++i)
            {
                if (uuid[i] != '-')
                {
                    Assert::IsTrue((uuid[i] >= '0' && uuid[i] <= '9') ||
                                   (uuid[i] >= 'a' && uuid[i] <= 'f') ||
                                   (uuid[i] >= 'A' && uuid[i] <= 'F'));
                }
            }
        }

        TEST_METHOD(OptionsReturnedByParserCanBeGenerated)
        {
            const auto options = parseRandomizerOptions(
                L"${rstringalnum=5}|${rstringalpha=8}|${rstringdigit=10}|${ruuidv4}");
            Assert::AreEqual(size_t{ 4 }, options.size());
            for (const auto& option : options)
            {
                const auto generated = Randomizer(option).randomize();
                Assert::IsFalse(generated.empty());
                Assert::AreEqual(option.length.has_value() ? static_cast<size_t>(*option.length) : size_t{ 36 }, generated.size());
            }
        }
    };
}
