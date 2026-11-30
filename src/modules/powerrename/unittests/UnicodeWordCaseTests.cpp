#include "pch.h"
#include "Helpers.h"

#include <array>
#include <random>
#include <string_view>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace PowerRenameUnicodeWordCaseTests
{
    TEST_CLASS(UnicodeWordCaseTests)
    {
    private:
        static void VerifyCase(const wchar_t* input, const wchar_t* expected, DWORD flags, bool isFolder = false)
        {
            wchar_t output[MAX_PATH] = {};
            Assert::AreEqual(S_OK, GetTransformedFileName(output, ARRAYSIZE(output), input, flags, isFolder));
            Assert::AreEqual(expected, output);
        }

    public:
        TEST_METHOD(TitleCasePreservesConnectorWords)
        {
            VerifyCase(L"foo And The To.txt", L"Foo and the To.txt", Titlecase);
            VerifyCase(L"a book about the world.txt", L"A Book About the World.txt", Titlecase);
            VerifyCase(L"the and an a.txt", L"The and an A.txt", Titlecase);
            VerifyCase(L"ONE or THE OTHER.TXT", L"One or the Other.TXT", Titlecase);
        }

        TEST_METHOD(CapitalizeEachWordHasNoConnectorExceptions)
        {
            VerifyCase(L"foo and the to.txt", L"Foo And The To.txt", Capitalized);
            VerifyCase(L"the and an a", L"The And An A", Capitalized, true);
            VerifyCase(L"hello OR the WORLD.txt", L"Hello Or The World.txt", Capitalized);
        }

        TEST_METHOD(TitleCaseKeepsContractionsTogether)
        {
            VerifyCase(L"the foo i'll and i've you're dogs' the i'd it's i'm don't to y'all",
                       L"The Foo I'll and I've You're Dogs' the I'd It's I'm Don't to Y'all", Titlecase, true);
            VerifyCase(L"rock'n'roll and the world.txt", L"Rock'n'roll and the World.txt", Titlecase);
            VerifyCase(L"'the 'foo' 'i'll' and i've.txt", L"'The 'Foo' 'I'll' and I've.txt", Titlecase);
        }

        TEST_METHOD(CapitalizedKeepsContractionsTogether)
        {
            VerifyCase(L"foo i'll and i've you're dogs' the i'd it's i'm don't to y'all",
                       L"Foo I'll And I've You're Dogs' The I'd It's I'm Don't To Y'all", Capitalized, true);
            VerifyCase(L"rock'n'roll and the world.txt", L"Rock'n'roll And The World.txt", Capitalized);
        }

        TEST_METHOD(UnicodeDeseretLettersAreCompleteCodepoints)
        {
            VerifyCase(L"\U00010428 TEST.txt", L"\U00010400 Test.txt", Titlecase);
            VerifyCase(L"\U00010428 TEST.txt", L"\U00010400 Test.txt", Capitalized);
            VerifyCase(L"\U00010428 \U00010400.TEST", L"\U00010400 \U00010400.TEST", Titlecase);
        }

        TEST_METHOD(UnicodeGreekFinalSigmaUsesWordContext)
        {
            VerifyCase(L"\u03A6\u03A9\u03A3.txt", L"\u03A6\u03C9\u03C2.txt", Titlecase);
            VerifyCase(L"\u03A6\u03A9\u03A3.txt", L"\u03A6\u03C9\u03C2.txt", Capitalized);
            VerifyCase(L"\u03A6\u03A9\u03A3 and \u03A6\u03A9\u03A3.txt",
                       L"\u03A6\u03C9\u03C2 and \u03A6\u03C9\u03C2.txt", Titlecase);
        }

        TEST_METHOD(UnicodeSharpSAndCombiningMarks)
        {
            VerifyCase(L"stra\u00DFe and the world.txt", L"Stra\u00DFe and the World.txt", Titlecase);
            VerifyCase(L"stra\u00DFe and the world.txt", L"Stra\u00DFe And The World.txt", Capitalized);
            VerifyCase(L"a\u0308 B.test", L"A\u0308 B.test", Titlecase);
        }

        TEST_METHOD(IdeographicWhitespaceIsNotTrimmedByFormatting)
        {
            VerifyCase(L"\u3000hello\u3000world.txt", L"\u3000Hello\u3000World.txt", Titlecase);
            VerifyCase(L"\u3000hello\u3000world.txt", L"\u3000Hello\u3000World.txt", Capitalized);
            VerifyCase(L"\u3000123.txt", L"\u3000123.txt", Titlecase);
            VerifyCase(L"\u3000123.txt", L"\u3000123.txt", Capitalized);
        }

        TEST_METHOD(FormattingPreservesPunctuationAndTrailingWhitespace)
        {
            VerifyCase(L"--hello WORLD--.txt", L"--Hello World--.txt", Titlecase);
            VerifyCase(L"hello WORLD ...   ", L"Hello World ...   ", Titlecase, true);
            VerifyCase(L"--hello WORLD--", L"--Hello World--", Capitalized, true);
            VerifyCase(L"01 - hello world.txt", L"01 - Hello World.txt", Titlecase);
        }

        TEST_METHOD(NameOnlyLeavesExtensionCaseUntouched)
        {
            VerifyCase(L"hello and WORLD.TXT", L"Hello and World.TXT", Titlecase | NameOnly);
            VerifyCase(L"hello and WORLD.TXT", L"Hello And World.TXT", Capitalized | NameOnly);
            VerifyCase(L"\U00010428 TEST.TxT", L"\U00010400 Test.TxT", Titlecase | NameOnly);
            VerifyCase(L"\u03A6\u03A9\u03A3.TXT", L"\u03A6\u03C9\u03C2.TXT", Capitalized | NameOnly);
        }

        TEST_METHOD(ExtensionOnlyDoesNotChangeText)
        {
            VerifyCase(L"HELLO WORLD.TXT", L"HELLO WORLD.TXT", Titlecase | ExtensionOnly);
            VerifyCase(L"HELLO WORLD.TXT", L"HELLO WORLD.TXT", Capitalized | ExtensionOnly);
            VerifyCase(L"\U00010428 TEST.TXT", L"\U00010428 TEST.TXT", Titlecase | ExtensionOnly);
            VerifyCase(L"folder name", L"folder name", Capitalized | ExtensionOnly, true);
        }

        TEST_METHOD(WhitespaceAndSymbolsDoNotCreateRenames)
        {
            for (const auto word : { L"", L"123", L"--", L"\u3000123", L".?" })
            {
                VerifyCase(word, word, Titlecase, true);
                VerifyCase(word, word, Capitalized, true);
            }
        }

        TEST_METHOD(InvalidParametersReturnFailure)
        {
            wchar_t buffer[MAX_PATH] = {};
            Assert::AreEqual(E_INVALIDARG, GetTransformedFileName(buffer, ARRAYSIZE(buffer), nullptr, Titlecase, true));
            Assert::AreEqual(E_INVALIDARG, GetTransformedFileName(buffer, ARRAYSIZE(buffer), L"hello", 0, true));
            Assert::AreEqual(E_INVALIDARG, GetTransformedFileName(nullptr, ARRAYSIZE(buffer), L"hello", Titlecase, true));
            Assert::AreEqual(E_INVALIDARG, GetTransformedFileName(buffer, 0, L"hello", Capitalized, true));
        }

        TEST_METHOD(OutputBufferCapacityIsRespected)
        {
            wchar_t tiny[3] = { L'a', L'b', L'\0' };
            Assert::AreEqual(STRSAFE_E_INSUFFICIENT_BUFFER,
                             GetTransformedFileName(tiny, ARRAYSIZE(tiny), L"hello", Titlecase, true));
            Assert::AreEqual(STRSAFE_E_INSUFFICIENT_BUFFER,
                             GetTransformedFileName(tiny, ARRAYSIZE(tiny), L"hello", Capitalized, true));
        }

        TEST_METHOD(WordCaseIsIdempotentForRepresentativeInputs)
        {
            const wchar_t* inputs[] = {
                L"hello WORLD.txt", L"the foo i'll.txt", L"ONE and THE OTHER.txt",
                L"\u03A6\u03A9\u03A3.TXT", L"\U00010428 TEST.TxT", L"\u3000hello world.txt",
                L"123 HELLO.txt", L"rock'n'roll.txt", L"stra\u00DFe.txt",
                L"hello WORLD ... --.txt"
            };

            for (const wchar_t* input : inputs)
            {
                for (const DWORD flags : { DWORD{ Titlecase }, DWORD{ Capitalized } })
                {
                    wchar_t first[MAX_PATH] = {};
                    wchar_t second[MAX_PATH] = {};
                    Assert::AreEqual(S_OK, GetTransformedFileName(first, ARRAYSIZE(first), input, flags, false));
                    Assert::AreEqual(S_OK, GetTransformedFileName(second, ARRAYSIZE(second), first, flags, false));
                    Assert::AreEqual(first, second);
                }
            }
        }

        TEST_METHOD(DeterministicRandomInputDoesNotOverflowBuffers)
        {
            std::mt19937 generator(0x5A17);
            std::array<wchar_t, 12> alphabet = {
                L'a', L'b', L'c', L'Z', L'Q', L' ', L'\'', L'-', L'_',
                L'\u03A3', L'\u00DF', L'\u3000'
            };

            for (int trial = 0; trial < 1024; ++trial)
            {
                std::wstring input;
                const size_t length = static_cast<size_t>(generator() % 60);
                for (size_t i = 0; i < length; ++i)
                {
                    input.push_back(alphabet[generator() % alphabet.size()]);
                }

                for (const DWORD flags : { DWORD{ Titlecase }, DWORD{ Capitalized } })
                {
                    wchar_t output[1024] = {};
                    Assert::AreEqual(S_OK, GetTransformedFileName(output, ARRAYSIZE(output), input.c_str(), flags, true));
                    Assert::IsTrue(wcslen(output) < ARRAYSIZE(output));
                }
            }
        }
    };
}
