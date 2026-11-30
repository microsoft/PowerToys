// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "Win32FilenameRules.h"

#include <array>
#include <random>
#include <string>
#include <string_view>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using PowerRenameLib::FilenameRules::Problem;
using PowerRenameLib::FilenameRules::Result;
using PowerRenameLib::FilenameRules::ValidateLeaf;
using PowerRenameLib::FilenameRules::IsReservedDeviceName;

namespace PowerRenameFilenameRulesTests
{
    TEST_CLASS(WindowsLeafValidation)
    {
    private:
        static void ExpectProblem(std::wstring_view input, Problem expected, size_t offset)
        {
            const Result result = ValidateLeaf(input);
            Assert::AreEqual(static_cast<int>(expected), static_cast<int>(result.problem));
            Assert::AreEqual(offset, result.offset);
            Assert::AreEqual(expected == Problem::None, result.valid());
        }

    public:
        TEST_METHOD(RejectsEmptyAndNavigationSegments)
        {
            ExpectProblem(L"", Problem::Empty, 0);
            ExpectProblem(L".", Problem::DotComponent, 0);
            ExpectProblem(L"..", Problem::DotComponent, 0);
            ExpectProblem(L"...", Problem::TrailingPeriod, 2);
            ExpectProblem(L"a.", Problem::TrailingPeriod, 1);
        }

        TEST_METHOD(RejectsEveryForbiddenWin32Character)
        {
            constexpr std::wstring_view forbidden = L"<>:\"/\\|?*";
            for (const wchar_t ch : forbidden)
            {
                const std::wstring name = std::wstring(L"before") + ch + L"after.txt";
                ExpectProblem(name, Problem::InvalidCharacter, 6);
            }
        }

        TEST_METHOD(RejectsEveryControlCodeUnit)
        {
            for (wchar_t ch = 0; ch < 32; ++ch)
            {
                const std::wstring name = std::wstring(L"abc") + ch + L".txt";
                ExpectProblem(name, Problem::ControlCharacter, 3);
            }
        }

        TEST_METHOD(FirstInvalidCharacterIsReturned)
        {
            ExpectProblem(L"a?b/c", Problem::InvalidCharacter, 1);
            ExpectProblem(L"a\tb:c", Problem::ControlCharacter, 1);
            ExpectProblem(L"a.txt ", Problem::TrailingSpace, 5);
            ExpectProblem(L"a.txt.", Problem::TrailingPeriod, 5);
        }

        TEST_METHOD(AcceptsOrdinaryFilenamesAndDirectories)
        {
            for (std::wstring_view name : {
                     L"report.txt", L"report.final.txt", L"New File", L".gitignore",
                     L".config.json", L"filename_with-emoji\U0001F680.txt",
                     L"English 日本語 हिन्दी.txt", L"space inside", L" leading-space.txt",
                     L"data..backup", L"one.two.three", L"README", L"2026-11-30" })
            {
                ExpectProblem(name, Problem::None, 0);
            }
        }

        TEST_METHOD(DotfilesAreNotConfusedWithDotNavigation)
        {
            ExpectProblem(L".foo", Problem::None, 0);
            ExpectProblem(L".foo.bar", Problem::None, 0);
            ExpectProblem(L"..foo", Problem::None, 0);
            ExpectProblem(L"..foo.", Problem::TrailingPeriod, 5);
        }

        TEST_METHOD(RejectsReservedBaseDeviceNames)
        {
            for (std::wstring_view name : { L"CON", L"PRN", L"AUX", L"NUL", L"CONIN$", L"CONOUT$" })
            {
                ExpectProblem(name, Problem::ReservedDevice, 0);
            }
        }

        TEST_METHOD(ReservedDeviceExtensionsAreStillReserved)
        {
            for (std::wstring_view name : {
                     L"con.txt", L"Con.JPG", L"prn.tar.gz", L"nul.log", L"aux.dat",
                     L"conin$.txt", L"conout$.txt", L"CoM1.exe", L"Lpt9.txt" })
            {
                ExpectProblem(name, Problem::ReservedDevice, 0);
            }
        }

        TEST_METHOD(RejectsAllSerialAndPrinterDeviceDigits)
        {
            for (wchar_t ch = L'1'; ch <= L'9'; ++ch)
            {
                const std::wstring serial = std::wstring(L"COM") + ch;
                const std::wstring printer = std::wstring(L"LPT") + ch;
                ExpectProblem(serial, Problem::ReservedDevice, 0);
                ExpectProblem(printer, Problem::ReservedDevice, 0);
                ExpectProblem(serial + L".txt", Problem::ReservedDevice, 0);
                ExpectProblem(printer + L".dat", Problem::ReservedDevice, 0);
            }
        }

        TEST_METHOD(RejectsSuperscriptWin32DeviceDigits)
        {
            for (wchar_t ch : { L'\u00B9', L'\u00B2', L'\u00B3' })
            {
                ExpectProblem(std::wstring(L"COM") + ch, Problem::ReservedDevice, 0);
                ExpectProblem(std::wstring(L"lpt") + ch, Problem::ReservedDevice, 0);
                ExpectProblem(std::wstring(L"Com") + ch + L".log", Problem::ReservedDevice, 0);
            }
        }

        TEST_METHOD(DoesNotBlockSimilarButOrdinaryNames)
        {
            for (std::wstring_view name : {
                     L"CONTEXT.txt", L"COM0.txt", L"COM10.txt", L"LPT0", L"LPT12",
                     L"PRINTER", L"AUXILIARY.txt", L"NULLED", L"console",
                     L"aCON.txt", L"CONSOLE.txt", L".CON", L"folderCON" })
            {
                ExpectProblem(name, Problem::None, 0);
            }
        }

        TEST_METHOD(DisallowsDeviceNamesWithSpacesBeforeAnExtension)
        {
            ExpectProblem(L"CON .txt", Problem::ReservedDevice, 0);
            ExpectProblem(L"lpt1 .txt", Problem::ReservedDevice, 0);
            ExpectProblem(L"nul  .log", Problem::ReservedDevice, 0);
        }

        TEST_METHOD(TrailingAsciiSpaceAndPeriodAreNotPreservedByShell)
        {
            ExpectProblem(L"report ", Problem::TrailingSpace, 6);
            ExpectProblem(L"report.", Problem::TrailingPeriod, 6);
            ExpectProblem(L"con ", Problem::TrailingSpace, 3);
            ExpectProblem(L"file.txt. ", Problem::TrailingSpace, 9);
        }

        TEST_METHOD(PreservesNonAsciiAndInternalWhitespace)
        {
            ExpectProblem(L"\u3000report.txt", Problem::None, 0);
            ExpectProblem(L"name\u3000space.txt", Problem::None, 0);
            ExpectProblem(L"A\u00A0B.txt", Problem::None, 0);
            ExpectProblem(L"a b.txt", Problem::None, 0);
            ExpectProblem(L"a\tb.txt", Problem::ControlCharacter, 1);
        }

        TEST_METHOD(ValidatesPerVolumeComponentLength)
        {
            const std::wstring name(255, L'x');
            Assert::IsTrue(ValidateLeaf(name).valid());
            Assert::IsTrue(ValidateLeaf(name, 255).valid());
            Assert::AreEqual(static_cast<int>(Problem::TooLong), static_cast<int>(ValidateLeaf(name, 254).problem));
            Assert::AreEqual(size_t{ 254 }, ValidateLeaf(name, 254).offset);
            Assert::IsTrue(ValidateLeaf(name, 0).valid());
        }

        TEST_METHOD(InvalidCharactersTakePriorityOverLength)
        {
            std::wstring name(260, L'x');
            name[200] = L'*';
            ExpectProblem(name, Problem::InvalidCharacter, 200);
            Assert::AreEqual(static_cast<int>(Problem::InvalidCharacter),
                             static_cast<int>(ValidateLeaf(name, 20).problem));
        }

        TEST_METHOD(NulControlIsNotSilentlyTreatedAsEnd)
        {
            const std::wstring name = std::wstring(L"foo") + wchar_t{ 0 } + L".txt";
            Assert::AreEqual(static_cast<int>(Problem::ControlCharacter),
                             static_cast<int>(ValidateLeaf(name).problem));
        }

        TEST_METHOD(SurrogatePairsAreValidatedOnWindows)
        {
#if WCHAR_MAX <= 0xFFFF
            const std::wstring valid = { L'A', wchar_t{ 0xD83D }, wchar_t{ 0xDE80 }, L'.', L't', L'x', L't' };
            Assert::IsTrue(ValidateLeaf(valid).valid());
            const std::wstring missingLow = { L'A', wchar_t{ 0xD83D }, L'b' };
            const std::wstring unexpectedLow = { wchar_t{ 0xDE80 }, L'A' };
            Assert::AreEqual(static_cast<int>(Problem::UnpairedSurrogate),
                             static_cast<int>(ValidateLeaf(missingLow).problem));
            Assert::AreEqual(static_cast<int>(Problem::UnpairedSurrogate),
                             static_cast<int>(ValidateLeaf(unexpectedLow).problem));
#endif
        }

        TEST_METHOD(DeterministicRandomizedValidAndInvalidSegments)
        {
            std::mt19937 generator(0x529378u);
            constexpr std::wstring_view alphabet = L"abcdefghijklmnopqrstuvwxyz0123456789_-";
            constexpr std::wstring_view forbidden = L"<>:\"/\\|?*";
            for (int trial = 0; trial < 12000; ++trial)
            {
                std::wstring input;
                const size_t length = 1 + (generator() % 160);
                for (size_t i = 0; i < length; ++i)
                {
                    input.push_back(alphabet[generator() % alphabet.size()]);
                }

                Assert::IsTrue(ValidateLeaf(input).valid());
                const size_t offset = generator() % input.size();
                input[offset] = forbidden[generator() % forbidden.size()];
                const Result invalid = ValidateLeaf(input);
                Assert::AreEqual(static_cast<int>(Problem::InvalidCharacter),
                                 static_cast<int>(invalid.problem));
                Assert::AreEqual(offset, invalid.offset);
            }
        }

        TEST_METHOD(DeviceNameMatchingIsAsciiCaseInsensitive)
        {
            constexpr std::wstring_view letters = L"cOn";
            Assert::IsTrue(IsReservedDeviceName(letters));
            Assert::IsTrue(IsReservedDeviceName(L"lPt1.XYZ"));
            Assert::IsFalse(IsReservedDeviceName(L"lpt10.xyz"));
            Assert::IsFalse(IsReservedDeviceName(L"conveyor"));
        }
    };
}
