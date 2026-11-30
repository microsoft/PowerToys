#include "pch.h"
#include "Enumerating.h"

#include <array>
#include <limits>
#include <random>
#include <string_view>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace PowerRenameEnumerationTests
{
    TEST_CLASS(ParseEnumerationTests)
    {
    public:
        TEST_METHOD(DefaultCounterPlaceholderDoesNotNeedAttributes)
        {
            for (const wchar_t* replacement : { L"${}", L"${unknown}", L"pre${}post" })
            {
                const std::wstring source(replacement);
                const auto entries = parseEnumOptions(source);
                Assert::AreEqual(size_t{ 1 }, entries.size());
                Assert::IsFalse(entries.front().start.has_value());
                Assert::IsFalse(entries.front().increment.has_value());
                Assert::IsFalse(entries.front().padding.has_value());
                Assert::IsTrue(entries.front().replaceStrSpan.length >= 3);
            }
        }

        TEST_METHOD(ParsesDocumentedEnumerationOptions)
        {
            const auto entries = parseEnumOptions(L"prefix_${start=10,increment=2,padding=4}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::AreEqual(10, entries.front().start.value());
            Assert::AreEqual(2, entries.front().increment.value());
            Assert::AreEqual(uint32_t{ 4 }, entries.front().padding.value());
        }

        TEST_METHOD(ParsesNegativeStartingValuesAndIncrements)
        {
            const auto entries = parseEnumOptions(L"${start=-1000,increment=-5,padding=4}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::AreEqual(-1000, entries.front().start.value());
            Assert::AreEqual(-5, entries.front().increment.value());
            Assert::AreEqual(uint32_t{ 4 }, entries.front().padding.value());
        }

        TEST_METHOD(ParsesExactIntegerBoundaries)
        {
            const auto entries = parseEnumOptions(
                L"${start=-2147483648,increment=2147483647,padding=4294967295}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::AreEqual(std::numeric_limits<int>::min(), entries.front().start.value());
            Assert::AreEqual(std::numeric_limits<int>::max(), entries.front().increment.value());
            Assert::AreEqual(std::numeric_limits<uint32_t>::max(), entries.front().padding.value());
        }

        TEST_METHOD(OutOfRangeNumericFieldsUseDefaults)
        {
            const auto entries = parseEnumOptions(
                L"${start=99999999999999999999999999,increment=-99999999999999999999999999,padding=99999999999999999999}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::IsFalse(entries.front().start.has_value());
            Assert::IsFalse(entries.front().increment.has_value());
            Assert::IsFalse(entries.front().padding.has_value());
        }

        TEST_METHOD(OneInvalidNumericFieldDoesNotDiscardValidOthers)
        {
            const auto entries = parseEnumOptions(
                L"${start=999999999999999999999,increment=2,padding=4}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::IsFalse(entries.front().start.has_value());
            Assert::AreEqual(2, entries.front().increment.value());
            Assert::AreEqual(uint32_t{ 4 }, entries.front().padding.value());
        }

        TEST_METHOD(MultipleCountersPreserveOriginalOffsets)
        {
            const std::wstring replacement = L"pre${start=1}A${increment=3}B${padding=5}end";
            const auto entries = parseEnumOptions(replacement);
            Assert::AreEqual(size_t{ 3 }, entries.size());
            const std::array<std::wstring_view, 3> tokens = { L"${start=1}", L"${increment=3}", L"${padding=5}" };
            for (size_t i = 0; i < entries.size(); ++i)
            {
                const auto span = entries[i].replaceStrSpan;
                Assert::AreEqual(replacement.find(tokens[i]), span.offset);
                Assert::AreEqual(tokens[i].size(), span.length);
            }
        }

        TEST_METHOD(InvalidUnicodeNumericValuesDoNotTruncate)
        {
            const auto entries = parseEnumOptions(L"${start=\u0661,increment=\uFF11,padding=\u0662}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Assert::IsFalse(entries.front().start.has_value());
            Assert::IsFalse(entries.front().increment.has_value());
            Assert::IsFalse(entries.front().padding.has_value());
        }

        TEST_METHOD(EmptyInputHasNoCounters)
        {
            Assert::IsTrue(parseEnumOptions(L"").empty());
            Assert::IsTrue(parseEnumOptions(L"word with no macro").empty());
            Assert::IsTrue(parseEnumOptions(L"${unclosed").empty());
        }

        TEST_METHOD(RandomizedCounterOffsetsAlwaysRemainInBounds)
        {
            std::mt19937 generator(0x4F6ABu);
            const std::array<std::wstring_view, 8> fragments = {
                L"x", L"${}", L"${start=1}", L"${increment=-5}",
                L"${padding=4}", L"${start=99999999999999999}",
                L"${ruuidv4}", L"${incomplete",
            };
            for (int iteration = 0; iteration < 4000; ++iteration)
            {
                std::wstring input;
                for (int j = 0; j < 15; ++j)
                {
                    input += fragments[generator() % fragments.size()];
                }

                const auto entries = parseEnumOptions(input);
                size_t end = 0;
                for (const auto& entry : entries)
                {
                    Assert::IsTrue(entry.replaceStrSpan.offset >= end);
                    Assert::IsTrue(entry.replaceStrSpan.offset <= input.size());
                    Assert::IsTrue(entry.replaceStrSpan.length <= input.size() - entry.replaceStrSpan.offset);
                    const auto token = input.substr(entry.replaceStrSpan.offset, entry.replaceStrSpan.length);
                    Assert::IsTrue(token.starts_with(L"${"));
                    Assert::IsTrue(token.ends_with(L'}'));
                    end = entry.replaceStrSpan.offset + entry.replaceStrSpan.length;
                }
            }
        }
    };

    TEST_CLASS(CounterArithmeticTests)
    {
    public:
        TEST_METHOD(DefaultCounterStartsAtZeroAndIncrementsByOne)
        {
            Enumerator counter(EnumOptions{});
            Assert::AreEqual(int32_t{ 0 }, counter.enumerate(0));
            Assert::AreEqual(int32_t{ 1 }, counter.enumerate(1));
            Assert::AreEqual(int32_t{ 99 }, counter.enumerate(99));
        }

        TEST_METHOD(CustomIncrementIsAppliedCorrectly)
        {
            EnumOptions options;
            options.start = 10;
            options.increment = 5;
            Enumerator counter(options);
            Assert::AreEqual(int32_t{ 10 }, counter.enumerate(0));
            Assert::AreEqual(int32_t{ 15 }, counter.enumerate(1));
            Assert::AreEqual(int32_t{ 20 }, counter.enumerate(2));
        }

        TEST_METHOD(NegativeIncrementIsAppliedCorrectly)
        {
            EnumOptions options;
            options.start = 0;
            options.increment = -5;
            Enumerator counter(options);
            Assert::AreEqual(int32_t{ -5 }, counter.enumerate(1));
            Assert::AreEqual(int32_t{ -20 }, counter.enumerate(4));
        }

        TEST_METHOD(OverflowSaturatesAtMaximumInt)
        {
            EnumOptions options;
            options.start = std::numeric_limits<int>::max() - 1;
            options.increment = 100;
            Enumerator counter(options);
            Assert::AreEqual(std::numeric_limits<int32_t>::max(), counter.enumerate(2));
            Assert::AreEqual(std::numeric_limits<int32_t>::max(), counter.enumerate(4000000000UL));
        }

        TEST_METHOD(UnderflowSaturatesAtMinimumInt)
        {
            EnumOptions options;
            options.start = std::numeric_limits<int>::min() + 1;
            options.increment = -100;
            Enumerator counter(options);
            Assert::AreEqual(std::numeric_limits<int32_t>::min(), counter.enumerate(2));
            Assert::AreEqual(std::numeric_limits<int32_t>::min(), counter.enumerate(4000000000UL));
        }

        TEST_METHOD(ZeroIncrementKeepsConstantValue)
        {
            EnumOptions options;
            options.start = 42;
            options.increment = 0;
            Enumerator counter(options);
            Assert::AreEqual(int32_t{ 42 }, counter.enumerate(0));
            Assert::AreEqual(int32_t{ 42 }, counter.enumerate(4000000000UL));
        }

        TEST_METHOD(PaddingFormatsNumbersAtRequestedWidth)
        {
            EnumOptions options;
            options.start = 7;
            options.increment = 1;
            options.padding = 5;
            Enumerator counter(options);
            wchar_t output[32] = {};
            Assert::AreEqual(size_t{ 5 }, counter.printTo(output, ARRAYSIZE(output), 0));
            Assert::AreEqual(L"00007", output);
            Assert::AreEqual(size_t{ 5 }, counter.printTo(output, ARRAYSIZE(output), 10));
            Assert::AreEqual(L"00017", output);
        }

        TEST_METHOD(NegativeNumbersPreserveSignWhilePadding)
        {
            EnumOptions options;
            options.start = -7;
            options.padding = 5;
            Enumerator counter(options);
            wchar_t output[32] = {};
            Assert::AreEqual(size_t{ 5 }, counter.printTo(output, ARRAYSIZE(output), 0));
            Assert::AreEqual(L"-0007", output);
        }

        TEST_METHOD(TooSmallBufferFallsBackToUnpaddedValue)
        {
            EnumOptions options;
            options.start = 42;
            options.padding = 20;
            Enumerator counter(options);
            wchar_t output[5] = {};
            Assert::AreEqual(size_t{ 2 }, counter.printTo(output, ARRAYSIZE(output), 0));
            Assert::AreEqual(L"42", output);
        }

        TEST_METHOD(BufferTooSmallForValueFailsSafely)
        {
            EnumOptions options;
            options.start = 12345;
            Enumerator counter(options);
            wchar_t output[3] = { L'x', L'x', L'\0' };
            Assert::AreEqual(size_t{ 0 }, counter.printTo(output, ARRAYSIZE(output), 0));
            Assert::AreEqual(L"", output);
        }

        TEST_METHOD(NullOutputAndZeroCapacityAreSafe)
        {
            Enumerator counter(EnumOptions{});
            wchar_t output[1] = { L'x' };
            Assert::AreEqual(size_t{ 0 }, counter.printTo(nullptr, 0, 0));
            Assert::AreEqual(size_t{ 0 }, counter.printTo(output, 0, 0));
            Assert::AreEqual(L'x', output[0]);
        }

        TEST_METHOD(ParsedCounterCanBeFormattedDirectly)
        {
            auto entries = parseEnumOptions(L"${start=10,increment=2,padding=4}");
            Assert::AreEqual(size_t{ 1 }, entries.size());
            Enumerator counter(entries.front());
            wchar_t output[32] = {};
            Assert::AreEqual(size_t{ 4 }, counter.printTo(output, ARRAYSIZE(output), 3));
            Assert::AreEqual(L"0016", output);
        }
    };
}
