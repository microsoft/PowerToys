#include "pch.h"
#include "Enumerating.h"
#include "Helpers.h"
#include "Settings.h"
#include "MetadataPatternExtractor.h"
#include "MetadataTypes.h"
#include "dll/PowerRenameInvokeHelper.h"
#include "..\PowerRenameUILib\PowerRenameXAML\ExplorerItemState.h"

#include <atomic>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <shlobj.h>
#include <shobjidl.h>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace HelpersTests
{
    TEST_CLASS(EnumeratingTests)
    {
    public:
        TEST_METHOD(FormatsFiveValuesUsingConfiguredStartIncrementAndPadding)
        {
            EnumOptions options{};
            options.start = 10;
            options.increment = 2;
            options.padding = 4;
            const Enumerator enumerator(options);
            const wchar_t* expected[] = { L"0010", L"0012", L"0014", L"0016", L"0018" };

            for (unsigned long index = 0; index < _countof(expected); ++index)
            {
                wchar_t result[64]{};
                const size_t written = enumerator.printTo(result, _countof(result), index);
                Assert::AreEqual<size_t>(4, written);
                Assert::AreEqual(expected[index], result);
            }
        }
    };

    TEST_CLASS(GetMetadataFileNameTests)
    {
    public:
        TEST_METHOD(BasicPatternReplacement)
        {
            // Test basic pattern replacement with available metadata
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            patterns[L"ISO"] = L"ISO 400";
            patterns[L"DATE_TAKEN_YYYY"] = L"2024";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$CAMERA_MAKE_$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_Canon_ISO 400", result);
        }

        TEST_METHOD(PatternWithoutValueShowsPatternName)
        {
            // Test that patterns without values show the pattern name with $ prefix
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            // ISO is not in the map

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$CAMERA_MAKE_$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_Canon_$ISO", result);
        }

        TEST_METHOD(EmptyPatternShowsPatternName)
        {
            // Test that patterns with empty value show the pattern name with $ prefix
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            patterns[L"ISO"] = L"";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$CAMERA_MAKE_$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_Canon_$ISO", result);
        }

        TEST_METHOD(EscapedDollarSigns)
        {
            // Test that $$ is converted to single $
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"ISO"] = L"ISO 400";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$$_$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_$_ISO 400", result);
        }

        TEST_METHOD(MultipleEscapedDollarSigns)
        {
            // Test that $$$$ is converted to $$
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"ISO"] = L"ISO 400";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$$$$price", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_$$price", result);
        }

        TEST_METHOD(OddDollarSignsWithPattern)
        {
            // Test that $$$ becomes $ followed by pattern
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"ISO"] = L"ISO 400";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$$$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_$ISO 400", result);
        }

        TEST_METHOD(LongestPatternMatchPriority)
        {
            // Test that longer patterns are matched first (DATE_TAKEN_YYYY vs DATE_TAKEN_YY)
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"DATE_TAKEN_YYYY"] = L"2024";
            patterns[L"DATE_TAKEN_YY"] = L"24";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$DATE_TAKEN_YYYY", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_2024", result);
        }

        TEST_METHOD(MultiplePatterns)
        {
            // Test multiple patterns in one string
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            patterns[L"CAMERA_MODEL"] = L"EOS R5";
            patterns[L"ISO"] = L"ISO 800";
            patterns[L"DATE_TAKEN_YYYY"] = L"2024";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, 
                L"$DATE_TAKEN_YYYY-$CAMERA_MAKE-$CAMERA_MODEL-$ISO", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"2024-Canon-EOS R5-ISO 800", result);
        }

        TEST_METHOD(UnrecognizedPatternIgnored)
        {
            // Test that unrecognized patterns are not replaced
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$CAMERA_MAKE_$INVALID_PATTERN", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_Canon_$INVALID_PATTERN", result);
        }

        TEST_METHOD(NoPatterns)
        {
            // Test string with no patterns
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_name_without_patterns", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_name_without_patterns", result);
        }

        TEST_METHOD(EmptyInput)
        {
            // Test with empty input string
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"", patterns);

            Assert::IsTrue(FAILED(hr));
        }

        TEST_METHOD(NullInput)
        {
            // Test with null input
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, nullptr, patterns);

            Assert::IsTrue(FAILED(hr));
        }

        TEST_METHOD(DollarAtEnd)
        {
            // Test dollar sign at the end of string
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"ISO"] = L"ISO 400";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$ISO$", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_ISO 400$", result);
        }

        TEST_METHOD(ThreeDollarsAtEnd)
        {
            // Test three dollar signs at the end
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo$$$", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo$$$", result);
        }

        TEST_METHOD(ComplexMixedScenario)
        {
            // Test complex scenario with mixed patterns, escapes, and regular text
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            patterns[L"ISO"] = L"ISO 400";
            patterns[L"APERTURE"] = L"f/2.8";
            patterns[L"LENS"] = L""; // Empty value

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH,
                L"$$price_$CAMERA_MAKE_$$$ISO_$APERTURE_$LENS_$$end", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"$price_Canon_$ISO 400_f/2.8_$LENS_$end", result);
        }

        TEST_METHOD(AllEXIFPatterns)
        {
            // Test with various EXIF patterns
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"WIDTH"] = L"4000";
            patterns[L"HEIGHT"] = L"3000";
            patterns[L"FOCAL"] = L"50mm";
            patterns[L"SHUTTER"] = L"1/100s";
            patterns[L"FLASH"] = L"Flash Off";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, 
                L"photo_$WIDTH x $HEIGHT_$FOCAL_$SHUTTER_$FLASH", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_4000 x 3000_50mm_1/100s_Flash Off", result);
        }

        TEST_METHOD(AllXMPPatterns)
        {
            // Test with various XMP patterns
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"TITLE"] = L"Sunset";
            patterns[L"CREATOR"] = L"John Doe";
            patterns[L"DESCRIPTION"] = L"Beautiful sunset";
            patterns[L"CREATE_DATE_YYYY"] = L"2024";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, 
                L"$CREATE_DATE_YYYY-$TITLE-by-$CREATOR", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"2024-Sunset-by-John Doe", result);
        }

        TEST_METHOD(DateComponentPatterns)
        {
            // Test date component patterns
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"DATE_TAKEN_YYYY"] = L"2024";
            patterns[L"DATE_TAKEN_MM"] = L"03";
            patterns[L"DATE_TAKEN_DD"] = L"15";
            patterns[L"DATE_TAKEN_HH"] = L"14";
            patterns[L"DATE_TAKEN_mm"] = L"30";
            patterns[L"DATE_TAKEN_SS"] = L"45";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, 
                L"photo_$DATE_TAKEN_YYYY-$DATE_TAKEN_MM-$DATE_TAKEN_DD_$DATE_TAKEN_HH-$DATE_TAKEN_mm-$DATE_TAKEN_SS", 
                patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_2024-03-15_14-30-45", result);
        }

        TEST_METHOD(SpecialCharactersInValues)
        {
            // Test that special characters in metadata values are preserved
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"TITLE"] = L"Photo (with) [brackets] & symbols!";
            patterns[L"DESCRIPTION"] = L"Test: value; with, punctuation.";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, 
                L"$TITLE - $DESCRIPTION", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"Photo (with) [brackets] & symbols! - Test: value; with, punctuation.", result);
        }

        TEST_METHOD(ConsecutivePatternsWithoutSeparator)
        {
            // Test consecutive patterns without separator
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";
            patterns[L"CAMERA_MODEL"] = L"R5";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$CAMERA_MAKE$CAMERA_MODEL", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"CanonR5", result);
        }

        TEST_METHOD(PatternAtStart)
        {
            // Test pattern at the beginning of string
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$CAMERA_MAKE_photo", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"Canon_photo", result);
        }

        TEST_METHOD(PatternAtEnd)
        {
            // Test pattern at the end of string
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$CAMERA_MAKE", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo_Canon", result);
        }

        TEST_METHOD(OnlyPattern)
        {
            // Test string with only a pattern
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$CAMERA_MAKE", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"Canon", result);
        }
    };

    TEST_CLASS(PatternMatchingTests)
    {
    public:
        TEST_METHOD(VerifyLongestPatternMatching)
        {
            // This test verifies the greedy matching behavior
            // When we have overlapping pattern names, the longest should be matched first
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"DATE_TAKEN_Y"] = L"4";
            patterns[L"DATE_TAKEN_YY"] = L"24";
            patterns[L"DATE_TAKEN_YYYY"] = L"2024";

            wchar_t result[MAX_PATH] = { 0 };
            
            // Should match YYYY (longest)
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$DATE_TAKEN_YYYY", patterns);
            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"2024", result);

            // Should match YY (available pattern)
            hr = GetMetadataFileName(result, MAX_PATH, L"$DATE_TAKEN_YY", patterns);
            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"24", result);
        }

        TEST_METHOD(PartialPatternNames)
        {
            // Test that partial pattern names don't match longer patterns
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MODEL"] = L"EOS R5";

            wchar_t result[MAX_PATH] = { 0 };
            // CAMERA is not a valid pattern, should not match
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$CAMERA_MODEL", patterns);
            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"EOS R5", result);
        }

        TEST_METHOD(CaseSensitivePatterns)
        {
            // Test that pattern names are case-sensitive
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            wchar_t result[MAX_PATH] = { 0 };
            // lowercase should not match
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$camera_make", patterns);
            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"$camera_make", result); // Not replaced
        }

        TEST_METHOD(EmptyPatternMap)
        {
            // Test with empty pattern map
            PowerRenameLib::MetadataPatternMap patterns; // Empty

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo_$ISO_$CAMERA_MAKE", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            // Patterns should show with $ prefix since they're valid but have no values
            Assert::AreEqual(L"photo_$ISO_$CAMERA_MAKE", result);
        }
    };

    TEST_CLASS(EdgeCaseTests)
    {
    public:
        TEST_METHOD(VeryLongString)
        {
            // Test with a very long input string
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"CAMERA_MAKE"] = L"Canon";

            std::wstring longInput = L"prefix_";
            for (int i = 0; i < 100; i++)
            {
                longInput += L"$CAMERA_MAKE_";
            }

            wchar_t result[4096] = { 0 };
            HRESULT hr = GetMetadataFileName(result, 4096, longInput.c_str(), patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            // Verify it starts correctly
            Assert::IsTrue(wcsstr(result, L"prefix_Canon_") == result);
        }

        TEST_METHOD(ManyConsecutiveDollars)
        {
            // Test with many consecutive dollar signs
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            // 8 dollars should become 4 dollars
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"photo$$$$$$$$name", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"photo$$$$name", result);
        }

        TEST_METHOD(OnlyDollars)
        {
            // Test string with only dollar signs
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$$$$", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"$$", result);
        }

        TEST_METHOD(UnicodeCharacters)
        {
            // Test with unicode characters in pattern values
            PowerRenameLib::MetadataPatternMap patterns;
            patterns[L"TITLE"] = L"照片_фото_φωτογραφία";
            patterns[L"CREATOR"] = L"张三_Иван_Γιάννης";

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"$TITLE-$CREATOR", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"照片_фото_φωτογραφία-张三_Иван_Γιάννης", result);
        }

        TEST_METHOD(SingleDollar)
        {
            // Test with single dollar not followed by pattern
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"price$100", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"price$100", result);
        }

        TEST_METHOD(DollarFollowedByNumber)
        {
            // Test dollar followed by numbers (not a pattern)
            PowerRenameLib::MetadataPatternMap patterns;

            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetMetadataFileName(result, MAX_PATH, L"cost_$123.45", patterns);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"cost_$123.45", result);
        }
    };

    TEST_CLASS(GetDatedFileNameTests)
    {
    public:
        // Helper to get a fixed test time for consistent testing
        SYSTEMTIME GetTestTime()
        {
            SYSTEMTIME testTime = { 0 };
            testTime.wYear = 2024;
            testTime.wMonth = 3;      // March
            testTime.wDay = 15;       // 15th
            testTime.wHour = 14;      // 2 PM (24-hour format)
            testTime.wMinute = 30;
            testTime.wSecond = 45;
            testTime.wMilliseconds = 123;
            testTime.wDayOfWeek = 5;  // Friday (0=Sunday, 5=Friday)
            return testTime;
        }

        // Category 1: Tests for patterns with extra characters. Verifies negative
        // lookahead doesn't cause issues with partially matched patterns and the
        // ordering of pattern matches is correct, i.e. longer patterns are matched
        // first.

        TEST_METHOD(ValidPattern_YYY_PartiallyMatched)
        {
            // Test $YYY (3 Y's) is recognized as a valid pattern $YY plus a verbatim 'Y'
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$YYY", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_24Y", result);
        }

        TEST_METHOD(ValidPattern_DDD_Matched)
        {
            // Test that $DDD (short weekday) is not confused with $DD (2-digit day)
            // Verifies that the matching of $DDD before $DD works correctly
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DDD", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Fri", result);  // Should be "Fri", not "15D"
        }

        TEST_METHOD(ValidPattern_MMM_Matched)
        {
            // Test that $MMM (short month name) is not confused with $MM (2-digit month)
            // Verifies that the matching of $MMM before $MM works correctly
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$MMM", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Mar", result);  // Should be "Mar", not "03M"
        }

        TEST_METHOD(ValidPattern_HHH_PartiallyMatched)
        {
            // Test $HHH (3 H's) should match $HH and leave extra H unchanged
            // Also confirms that $HH is matched before $H
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$HHH", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_02H", result);
        }

        TEST_METHOD(SeparatedPatterns_SingleY)
        {
            // Test multiple $Y with separators works correctly
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$Y-$Y-$Y", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_4-4-4", result);  // Each $Y outputs "4" (from 2024)
        }

        TEST_METHOD(SeparatedPatterns_SingleD)
        {
            // Test multiple $D with separators works correctly
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$D.$D.$D", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_15.15.15", result);  // Each $D outputs "15"
        }

        // Category 2: Tests for mixed length patterns (verify longer patterns don't get matched incorrectly)

        TEST_METHOD(MixedLengthYear_QuadFollowedBySingle)
        {
            // Test $YYYY$Y - should be 2024 + 4
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$YYYY$Y", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_20244", result);
        }

        TEST_METHOD(MixedLengthDay_TripleFollowedBySingle)
        {
            // Test $DDD$D - should be "Fri" + "15"
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DDD$D", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Fri15", result);
        }

        TEST_METHOD(MixedLengthDay_QuadFollowedByDouble)
        {
            // Test $DDDD$DD - should be "Friday" + "15"
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DDDD$DD", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Friday15", result);
        }

        TEST_METHOD(MixedLengthMonth_TripleFollowedBySingle)
        {
            // Test $MMM$M - should be "Mar" + "3"
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$MMM$M", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Mar3", result);
        }

        // Category 3: Tests for boundary conditions (patterns at start, end, with special chars)

        TEST_METHOD(PatternAtStart)
        {
            // Test pattern at the very start of filename
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"$YYYY$M$D", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"2024315", result);
        }

        TEST_METHOD(PatternAtEnd)
        {
            // Test pattern at the very end of filename
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$Y", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_4", result);
        }

        TEST_METHOD(PatternWithSpecialChars)
        {
            // Test patterns surrounded by special characters
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file-$Y.$Y-$M", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file-4.4-3", result);
        }

        TEST_METHOD(EmptyFileName)
        {
            // Test with empty input string - should return E_INVALIDARG
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"", testTime);

            Assert::IsTrue(FAILED(hr));  // Empty string should fail
            Assert::AreEqual(E_INVALIDARG, hr);
        }

        TEST_METHOD (PreservesEscapedAndUnrelatedPatternsWhileExpandingSuppliedTime)
        {
            const SYSTEMTIME testTime{ 2026, 7, 0, 2, 11, 54, 54, 123 };
            wchar_t result[MAX_PATH] = {};
            Assert::AreEqual(S_OK, GetDatedFileName(result, MAX_PATH, L"$YYYY_$$YYYY_$DATE_TAKEN_YYYY_$HEIGHT_$DD_$hh-$mm-$ss-$fff", testTime));
            Assert::AreEqual(L"2026_$$YYYY_$DATE_TAKEN_YYYY_$HEIGHT_02_11-54-54-123", result);
        }

        // Category 4: Tests to explicitly verify execution order

        TEST_METHOD(ExecutionOrder_YearNotMatchedInYYYY)
        {
            // Verify $Y doesn't match when part of $YYYY
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$YYYY", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_2024", result);  // Should be "2024", not "202Y"
        }

        TEST_METHOD(ExecutionOrder_MonthNotMatchedInMMM)
        {
            // Verify $M or $MM don't match when $MMM is given
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$MMM", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Mar", result);  // Should be "Mar", not "3ar"
        }

        TEST_METHOD(ExecutionOrder_DayNotMatchedInDDDD)
        {
            // Verify $D or $DD don't match when $DDDD is given
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DDDD", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_Friday", result);  // Should be "Friday", not "15riday"
        }

        TEST_METHOD(ExecutionOrder_HourNotMatchedInHH)
        {
            // Verify $H doesn't match when part of $HH
            // Note: $HH is 12-hour format, so 14:00 (2 PM) displays as "02"
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$HH", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_02", result);  // 14:00 in 12-hour format is "02 PM"
        }

        TEST_METHOD(ExecutionOrder_MillisecondNotMatchedInFFF)
        {
            // Verify $f or $ff don't match when $fff is given
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$fff", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_123", result);  // Should be "123", not "1ff"
        }

        // Category 5: Complex mixed scenarios

        TEST_METHOD(ComplexMixedPattern_AllFormats)
        {
            // Test a complex realistic filename with mixed pattern lengths
            // Note: Using $hh for 24-hour format instead of $HH (which is 12-hour)
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"Photo_$YYYY-$MM-$DD_$hh-$mm-$ss_$fff", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"Photo_2024-03-15_14-30-45_123", result);
        }

        TEST_METHOD(ComplexMixedPattern_WithSeparators)
        {
            // Test multiple patterns of different lengths with separators
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"$YYYY_$Y-$Y_$MM_$M", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"2024_4-4_03_3", result);
        }

        TEST_METHOD(ComplexMixedPattern_DayFormats)
        {
            // Test all day format variations in one string
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"$D-$DD-$DDD-$DDDD", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"15-15-Fri-Friday", result);
        }

        // Category 6: Specific bug fixes and collision avoidance

        TEST_METHOD(BugFix_DDT_AllowsSuffixT)
        {
            // #44202 - $DDT should be allowed and matched as $DD plus verbatim 'T'. It
            // was previously blocked due to the negative lookahead for any capital
            // letter after $DD.
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DDT", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_15T", result);
        }

        TEST_METHOD(RelaxedConstraint_VerbatimCapitalAfterPatterns)
        {
            // Verify that patterns can be followed by capital letters that are not part
            // of longer patterns, e.g., $DDC should match $DD + 'C'.
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$YYYYA_$MMB_$DDC", testTime); /* #no-spell-check-line */

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_2024A_03B_15C", result);
        }

        TEST_METHOD(Collision_DateTaken_Protected)
        {
            // Verify that date patterns do not collide with metadata patterns like
            // DATE_TAKEN_YYYY.
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DATE_TAKEN_YYYY", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_$DATE_TAKEN_YYYY", result); // Not replaced
        }

        TEST_METHOD(Collision_Height_Protected)
        {
            // Verify that HEIGHT metadata pattern does not collide with date pattern $H.
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$HEIGHT", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_$HEIGHT", result); // Not replaced
        }

        TEST_METHOD(Collision_SafeSuffix_Deer)
        {
            // Verifies that patterns can be safely followed by certain suffix letters as
            // long as they don't match a longer pattern. $DEER should be matched as
            // $D + 'EER'
            SYSTEMTIME testTime = GetTestTime();
            wchar_t result[MAX_PATH] = { 0 };
            HRESULT hr = GetDatedFileName(result, MAX_PATH, L"file_$DEER", testTime);

            Assert::IsTrue(SUCCEEDED(hr));
            Assert::AreEqual(L"file_15EER", result);
        }
    };

    // Tests ExplorerItem's visual-state selection without constructing a UI.
    TEST_CLASS (ExplorerItemStateTests)
    {
    public:
        TEST_METHOD (NormalStatusesDoNotHighlight)
        {
            // Preserve the existing Normal mapping for the currently unused AlreadyExists
            // status.
            for (auto status : { PowerRenameItemRenameStatus::Init, PowerRenameItemRenameStatus::ItemNameAlreadyExists })
            {
                for (bool hasRenameCandidate : { false, true })
                {
                    const auto state = PowerRenameItemRenameStatusToString(status, hasRenameCandidate);
                    Assert::AreEqual(L"Normal", state.c_str());
                }
            }
        }

        TEST_METHOD (ShouldRenameRequiresCandidateToHighlight)
        {
            const auto withoutCandidate = PowerRenameItemRenameStatusToString(PowerRenameItemRenameStatus::ShouldRename, false);
            Assert::AreEqual(L"Normal", withoutCandidate.c_str());
            const auto withCandidate = PowerRenameItemRenameStatusToString(PowerRenameItemRenameStatus::ShouldRename, true);
            Assert::AreEqual(L"Highlight", withCandidate.c_str());
        }

        TEST_METHOD (ErrorsRemainVisibleWithOrWithoutCandidate)
        {
            for (auto status : {
                     PowerRenameItemRenameStatus::ItemNameInvalidChar,
                     PowerRenameItemRenameStatus::ItemNameTooLong,
                     PowerRenameItemRenameStatus::ItemUnavailable })
            {
                for (bool hasRenameCandidate : { false, true })
                {
                    const auto state = PowerRenameItemRenameStatusToString(status, hasRenameCandidate);
                    Assert::AreEqual(L"Error", state.c_str());
                }
            }
        }

        TEST_METHOD (InvalidStatusIsRejected)
        {
            for (bool hasRenameCandidate : { false, true })
            {
                Assert::ExpectException<std::invalid_argument>([hasRenameCandidate] {
                    PowerRenameItemRenameStatusToString(static_cast<PowerRenameItemRenameStatus>(-1), hasRenameCandidate);
                });
            }
        }
    };

    namespace
    {
        struct ComTrackingCounters
        {
            std::atomic<int> itemsCreated{ 0 };
            std::atomic<int> itemsDestroyed{ 0 };
            std::atomic<int> itemOutstandingRefs{ 0 };
            std::atomic<int> enumsCreated{ 0 };
            std::atomic<int> enumsDestroyed{ 0 };
            std::atomic<int> enumOutstandingRefs{ 0 };
            std::atomic<int> getAttributesCalls{ 0 };
        };

        class TrackingShellItem final : public IShellItem
        {
        public:
            TrackingShellItem(SFGAOF attrs, ComTrackingCounters& counters) :
                m_attrs(attrs),
                m_counters(counters)
            {
                ++m_counters.itemsCreated;
                ++m_counters.itemOutstandingRefs;
            }

            ~TrackingShellItem()
            {
                ++m_counters.itemsDestroyed;
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IShellItem)
                {
                    *ppv = static_cast<IShellItem*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override
            {
                ++m_counters.itemOutstandingRefs;
                return static_cast<ULONG>(++m_refCount);
            }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                --m_counters.itemOutstandingRefs;
                long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP BindToHandler(IBindCtx*, REFGUID, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetParent(IShellItem**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetDisplayName(SIGDN, LPWSTR*) override { return E_NOTIMPL; }

            IFACEMETHODIMP GetAttributes(SFGAOF sfgaoMask, SFGAOF* psfgaoAttribs) override
            {
                ++m_counters.getAttributesCalls;
                if (!psfgaoAttribs)
                {
                    return E_POINTER;
                }
                *psfgaoAttribs = m_attrs & sfgaoMask;
                return (*psfgaoAttribs == sfgaoMask) ? S_OK : S_FALSE;
            }

            IFACEMETHODIMP Compare(IShellItem*, SICHINTF, int*) override { return E_NOTIMPL; }

        private:
            std::atomic<long> m_refCount{ 1 };
            SFGAOF m_attrs;
            ComTrackingCounters& m_counters;
        };

        class TrackingEnumShellItems final : public IEnumShellItems
        {
        public:
            TrackingEnumShellItems(std::vector<SFGAOF> itemAttrs, ComTrackingCounters& counters) :
                m_itemAttrs(std::move(itemAttrs)),
                m_counters(counters)
            {
                ++m_counters.enumsCreated;
                ++m_counters.enumOutstandingRefs;
            }

            ~TrackingEnumShellItems()
            {
                ++m_counters.enumsDestroyed;
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IEnumShellItems)
                {
                    *ppv = static_cast<IEnumShellItems*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override
            {
                ++m_counters.enumOutstandingRefs;
                return static_cast<ULONG>(++m_refCount);
            }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                --m_counters.enumOutstandingRefs;
                long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP Next(ULONG celt, IShellItem** rgelt, ULONG* pceltFetched) override
            {
                if (!rgelt)
                {
                    return E_POINTER;
                }
                ULONG fetched = 0;
                while (fetched < celt && m_index < m_itemAttrs.size())
                {
                    rgelt[fetched] = new TrackingShellItem(m_itemAttrs[m_index++], m_counters);
                    ++fetched;
                }
                if (pceltFetched)
                {
                    *pceltFetched = fetched;
                }
                return (fetched == celt) ? S_OK : S_FALSE;
            }

            IFACEMETHODIMP Skip(ULONG celt) override
            {
                m_index = std::min(m_index + celt, m_itemAttrs.size());
                return (m_index < m_itemAttrs.size()) ? S_OK : S_FALSE;
            }

            IFACEMETHODIMP Reset() override
            {
                m_index = 0;
                return S_OK;
            }

            IFACEMETHODIMP Clone(IEnumShellItems**) override { return E_NOTIMPL; }

        private:
            std::atomic<long> m_refCount{ 1 };
            std::vector<SFGAOF> m_itemAttrs;
            size_t m_index{ 0 };
            ComTrackingCounters& m_counters;
        };

        class TrackingShellItemArray final : public IShellItemArray
        {
        public:
            TrackingShellItemArray(std::vector<SFGAOF> itemAttrs, ComTrackingCounters& counters) :
                m_itemAttrs(std::move(itemAttrs)),
                m_counters(counters)
            {
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IShellItemArray)
                {
                    *ppv = static_cast<IShellItemArray*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override { return static_cast<ULONG>(++m_refCount); }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP BindToHandler(IBindCtx*, REFGUID, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetPropertyStore(GETPROPERTYSTOREFLAGS, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetPropertyDescriptionList(REFPROPERTYKEY, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetAttributes(SIATTRIBFLAGS, SFGAOF, SFGAOF*) override { return E_NOTIMPL; }

            IFACEMETHODIMP GetCount(DWORD* pdwNumItems) override
            {
                if (!pdwNumItems)
                {
                    return E_POINTER;
                }
                *pdwNumItems = static_cast<DWORD>(m_itemAttrs.size());
                return S_OK;
            }

            IFACEMETHODIMP GetItemAt(DWORD dwIndex, IShellItem** ppsi) override
            {
                if (!ppsi)
                {
                    return E_POINTER;
                }
                if (dwIndex >= m_itemAttrs.size())
                {
                    *ppsi = nullptr;
                    return E_INVALIDARG;
                }
                *ppsi = new TrackingShellItem(m_itemAttrs[dwIndex], m_counters);
                return S_OK;
            }

            IFACEMETHODIMP EnumItems(IEnumShellItems** ppenumShellItems) override
            {
                if (!ppenumShellItems)
                {
                    return E_POINTER;
                }
                *ppenumShellItems = new TrackingEnumShellItems(m_itemAttrs, m_counters);
                return S_OK;
            }

        private:
            std::atomic<long> m_refCount{ 1 };
            std::vector<SFGAOF> m_itemAttrs;
            ComTrackingCounters& m_counters;
        };

        struct ScopedTempDir
        {
            std::filesystem::path dir;

            explicit ScopedTempDir(const wchar_t* prefix)
            {
                dir = std::filesystem::temp_directory_path() /
                      (std::wstring(prefix) + L"_" + std::to_wstring(GetCurrentProcessId()) + L"_" + CreateGuidStringWithoutBrackets());
                std::filesystem::create_directories(dir);
            }

            ~ScopedTempDir()
            {
                std::error_code ec;
                std::filesystem::remove_all(dir, ec);
            }
        };

        void WriteTextFile(const std::filesystem::path& path, const std::string& content)
        {
            std::ofstream out(path, std::ios::binary | std::ios::trunc);
            Assert::IsTrue(out.is_open());
            out << content;
            out.close();
        }
    }

    TEST_CLASS(ShellItemRenamableTests)
    {
    public:
        TEST_METHOD(ShellItemArray_FirstItemRenamable_ReturnsTrueAndZeroLeaks)
        {
            ComTrackingCounters counters;
            CComPtr<IShellItemArray> arr;
            arr.Attach(new TrackingShellItemArray({ SFGAO_CANRENAME, 0, SFGAO_CANRENAME }, counters));

            Assert::IsTrue(ShellItemArrayContainsRenamableItem(arr));
            Assert::AreEqual(1, counters.enumsCreated.load());
            Assert::AreEqual(1, counters.enumsDestroyed.load());
            Assert::AreEqual(0, counters.enumOutstandingRefs.load());
            Assert::AreEqual(1, counters.itemsCreated.load());
            Assert::AreEqual(1, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());
        }

        TEST_METHOD(ShellItemArray_LaterItemRenamable_ReturnsTrueAndZeroLeaks)
        {
            ComTrackingCounters counters;
            CComPtr<IShellItemArray> arr;
            arr.Attach(new TrackingShellItemArray({ 0, SFGAO_READONLY, SFGAO_CANRENAME, 0 }, counters));

            Assert::IsTrue(ShellItemArrayContainsRenamableItem(arr));
            Assert::AreEqual(1, counters.enumsCreated.load());
            Assert::AreEqual(1, counters.enumsDestroyed.load());
            Assert::AreEqual(0, counters.enumOutstandingRefs.load());
            Assert::AreEqual(3, counters.itemsCreated.load());
            Assert::AreEqual(3, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());
        }

        TEST_METHOD(ShellItemArray_NoItemRenamable_ReturnsFalseAndZeroLeaks)
        {
            ComTrackingCounters counters;
            CComPtr<IShellItemArray> arr;
            arr.Attach(new TrackingShellItemArray({ 0, SFGAO_READONLY, SFGAO_FOLDER }, counters));

            Assert::IsFalse(ShellItemArrayContainsRenamableItem(arr));
            Assert::AreEqual(1, counters.enumsCreated.load());
            Assert::AreEqual(1, counters.enumsDestroyed.load());
            Assert::AreEqual(0, counters.enumOutstandingRefs.load());
            Assert::AreEqual(3, counters.itemsCreated.load());
            Assert::AreEqual(3, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());
        }

        TEST_METHOD(ShellItemArray_EmptyOrNull_ReturnsFalseAndZeroLeaks)
        {
            Assert::IsFalse(ShellItemArrayContainsRenamableItem(nullptr));

            ComTrackingCounters counters;
            CComPtr<IShellItemArray> arr;
            arr.Attach(new TrackingShellItemArray({}, counters));

            Assert::IsFalse(ShellItemArrayContainsRenamableItem(arr));
            Assert::AreEqual(1, counters.enumsCreated.load());
            Assert::AreEqual(1, counters.enumsDestroyed.load());
            Assert::AreEqual(0, counters.enumOutstandingRefs.load());
            Assert::AreEqual(0, counters.itemsCreated.load());
            Assert::AreEqual(0, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());
        }

        TEST_METHOD(DataObjectContainsRenamableItem_MultipleItems_ZeroLeaks)
        {
            ComTrackingCounters counters;
            CComPtr<IShellItemArray> arr;
            arr.Attach(new TrackingShellItemArray({ 0, SFGAO_READONLY, SFGAO_CANRENAME }, counters));

            Assert::IsTrue(DataObjectContainsRenamableItem(arr));
            Assert::AreEqual(1, counters.enumsCreated.load());
            Assert::AreEqual(1, counters.enumsDestroyed.load());
            Assert::AreEqual(0, counters.enumOutstandingRefs.load());
            Assert::AreEqual(3, counters.itemsCreated.load());
            Assert::AreEqual(3, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());

            ComTrackingCounters noMatchCounters;
            CComPtr<IShellItemArray> nonRenamableArr;
            nonRenamableArr.Attach(new TrackingShellItemArray({ 0, SFGAO_READONLY }, noMatchCounters));

            Assert::IsFalse(DataObjectContainsRenamableItem(nonRenamableArr));
            Assert::AreEqual(1, noMatchCounters.enumsCreated.load());
            Assert::AreEqual(1, noMatchCounters.enumsDestroyed.load());
            Assert::AreEqual(0, noMatchCounters.enumOutstandingRefs.load());
            Assert::AreEqual(2, noMatchCounters.itemsCreated.load());
            Assert::AreEqual(2, noMatchCounters.itemsDestroyed.load());
            Assert::AreEqual(0, noMatchCounters.itemOutstandingRefs.load());
        }
    };

    TEST_CLASS(SettingsLazyFlagsTests)
    {
    public:
        TEST_METHOD(ConstructorDefersFlagsReadUntilGetFlags)
        {
            ScopedTempDir temp(L"PRSettingsLazy");
            auto generalPath = temp.dir / L"settings.json";
            auto moduleDir = temp.dir / L"PowerRename";
            std::filesystem::create_directories(moduleDir);
            auto moduleJsonPath = moduleDir / L"power-rename-settings.json";
            auto flagsPath = moduleDir / L"power-rename-ui-flags";

            WriteTextFile(generalPath, R"({"enabled":{"PowerRename":true}})");
            WriteTextFile(moduleJsonPath, R"({"ShowIcon":true,"ExtendedContextMenuOnly":false,"PersistState":true,"MRUEnabled":true,"MaxMRUSize":10,"UseBoostLib":false})");
            WriteTextFile(flagsPath, "123");

            // Hold an exclusive lock on the flags file during CSettings construction to prove it is not opened.
            HANDLE exclusiveHandle = CreateFileW(
                flagsPath.c_str(),
                GENERIC_READ | GENERIC_WRITE,
                0,
                nullptr,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                nullptr);
            Assert::IsTrue(exclusiveHandle != INVALID_HANDLE_VALUE);

            CSettings settings(generalPath.wstring(), moduleDir.wstring());
            Assert::IsTrue(settings.GetShowIconOnMenu());
            Assert::IsFalse(settings.GetExtendedContextMenuOnly());

            CloseHandle(exclusiveHandle);

            // Overwrite flags after construction, before first GetFlags() call.
            WriteTextFile(flagsPath, "456");
            Assert::AreEqual(456u, settings.GetFlags());

            // Subsequent GetFlags() returns cached value without re-reading disk.
            WriteTextFile(flagsPath, "789");
            Assert::AreEqual(456u, settings.GetFlags());
        }

        TEST_METHOD(LoadDefersFlagsReadUntilNextGetFlags)
        {
            ScopedTempDir temp(L"PRSettingsReload");
            auto generalPath = temp.dir / L"settings.json";
            auto moduleDir = temp.dir / L"PowerRename";
            std::filesystem::create_directories(moduleDir);
            auto moduleJsonPath = moduleDir / L"power-rename-settings.json";
            auto flagsPath = moduleDir / L"power-rename-ui-flags";

            WriteTextFile(generalPath, R"({"enabled":{"PowerRename":true}})");
            WriteTextFile(moduleJsonPath, R"({"ShowIcon":true,"ExtendedContextMenuOnly":false,"PersistState":true,"MRUEnabled":true,"MaxMRUSize":10,"UseBoostLib":false})");
            WriteTextFile(flagsPath, "111");

            CSettings settings(generalPath.wstring(), moduleDir.wstring());
            Assert::AreEqual(111u, settings.GetFlags());

            WriteTextFile(flagsPath, "222");
            settings.Load();

            // Overwrite again before GetFlags(): if Load() deferred reading, GetFlags() sees 333.
            WriteTextFile(flagsPath, "333");
            Assert::AreEqual(333u, settings.GetFlags());
        }

        TEST_METHOD(SetFlagsRoundTripsWithoutPriorGetFlags)
        {
            ScopedTempDir temp(L"PRSettingsRoundTrip");
            auto generalPath = temp.dir / L"settings.json";
            auto moduleDir = temp.dir / L"PowerRename";
            std::filesystem::create_directories(moduleDir);
            auto moduleJsonPath = moduleDir / L"power-rename-settings.json";

            WriteTextFile(generalPath, R"({"enabled":{"PowerRename":true}})");
            WriteTextFile(moduleJsonPath, R"({"ShowIcon":true,"ExtendedContextMenuOnly":false,"PersistState":true,"MRUEnabled":true,"MaxMRUSize":10,"UseBoostLib":false})");

            CSettings writer(generalPath.wstring(), moduleDir.wstring());
            writer.SetFlags(0x2A5u);
            Assert::AreEqual(0x2A5u, writer.GetFlags());

            CSettings reader(generalPath.wstring(), moduleDir.wstring());
            Assert::AreEqual(0x2A5u, reader.GetFlags());
        }

        TEST_METHOD(MissingFlagsFileDefaultsToZero)
        {
            ScopedTempDir temp(L"PRSettingsMissingFlags");
            auto generalPath = temp.dir / L"settings.json";
            auto moduleDir = temp.dir / L"PowerRename";
            std::filesystem::create_directories(moduleDir);
            auto moduleJsonPath = moduleDir / L"power-rename-settings.json";

            WriteTextFile(generalPath, R"({"enabled":{"PowerRename":true}})");
            WriteTextFile(moduleJsonPath, R"({"ShowIcon":true,"ExtendedContextMenuOnly":false,"PersistState":true,"MRUEnabled":true,"MaxMRUSize":10,"UseBoostLib":false})");

            CSettings settings(generalPath.wstring(), moduleDir.wstring());
            Assert::AreEqual(0u, settings.GetFlags());
        }
    };

    TEST_CLASS(WindowSizingTests)
    {
    public:
        TEST_METHOD(CalculateCenteredWindowRect_100PercentDpi_CentersWithoutScaling)
        {
            const auto rect = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                96u,
                0,
                0,
                1920,
                1040);

            Assert::AreEqual(260, rect.x);
            Assert::AreEqual(120, rect.y);
            Assert::AreEqual(1400, rect.width);
            Assert::AreEqual(800, rect.height);
        }

        TEST_METHOD(CalculateCenteredWindowRect_200PercentDpiOn4K_ScalesAndCenters)
        {
            const auto rect = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                192u,
                0,
                0,
                3840,
                2064);

            Assert::AreEqual(520, rect.x);
            Assert::AreEqual(232, rect.y);
            Assert::AreEqual(2800, rect.width);
            Assert::AreEqual(1600, rect.height);
        }

        TEST_METHOD(CalculateCenteredWindowRect_200PercentDpiOn1080p_ClampsToWorkArea)
        {
            const auto rect = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                192u,
                0,
                0,
                1920,
                1000);

            Assert::AreEqual(0, rect.x);
            Assert::AreEqual(0, rect.y);
            Assert::AreEqual(1920, rect.width);
            Assert::AreEqual(1000, rect.height);
        }

        TEST_METHOD(CalculateCenteredWindowRect_150PercentDpi_ClampsOrCentersByWorkArea)
        {
            const auto clamped = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                144u,
                0,
                0,
                1920,
                1020);

            Assert::AreEqual(0, clamped.x);
            Assert::AreEqual(0, clamped.y);
            Assert::AreEqual(1920, clamped.width);
            Assert::AreEqual(1020, clamped.height);

            const auto centered = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                144u,
                0,
                0,
                2560,
                1380);

            Assert::AreEqual(230, centered.x);
            Assert::AreEqual(90, centered.y);
            Assert::AreEqual(2100, centered.width);
            Assert::AreEqual(1200, centered.height);
        }

        TEST_METHOD(CalculateCenteredWindowRect_NegativeMonitorOrigin_PreservesOffset)
        {
            const auto rect = CalculateCenteredWindowRect(
                LastRunSettings::DEFAULT_WINDOW_WIDTH,
                LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                192u,
                -3840,
                0,
                3840,
                2064);

            Assert::AreEqual(-3320, rect.x);
            Assert::AreEqual(232, rect.y);
            Assert::AreEqual(2800, rect.width);
            Assert::AreEqual(1600, rect.height);
        }

        TEST_METHOD(CalculateCenteredWindowRect_ZeroOrNegativeInputs_FallsBackToDefaults)
        {
            const auto zeroAll = CalculateCenteredWindowRect(0, -100, 0u, 0, 0, 1920, 1040);
            Assert::AreEqual(260, zeroAll.x);
            Assert::AreEqual(120, zeroAll.y);
            Assert::AreEqual(1400, zeroAll.width);
            Assert::AreEqual(800, zeroAll.height);

            const auto zeroSizeHighDpi = CalculateCenteredWindowRect(-50, 0, 192u, 0, 0, 3840, 2064);
            Assert::AreEqual(520, zeroSizeHighDpi.x);
            Assert::AreEqual(232, zeroSizeHighDpi.y);
            Assert::AreEqual(2800, zeroSizeHighDpi.width);
            Assert::AreEqual(1600, zeroSizeHighDpi.height);
        }

        TEST_METHOD(PhysicalPixelsToDips_RoundTripAcrossDpisAndZeroFallback)
        {
            for (const unsigned int dpi : { 96u, 120u, 144u, 168u, 192u, 240u })
            {
                const auto defaultRect = CalculateCenteredWindowRect(
                    LastRunSettings::DEFAULT_WINDOW_WIDTH,
                    LastRunSettings::DEFAULT_WINDOW_HEIGHT,
                    dpi,
                    0,
                    0,
                    10000,
                    10000);
                const auto [defaultWidthDip, defaultHeightDip] = PhysicalPixelsToDips(defaultRect.width, defaultRect.height, dpi);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, defaultWidthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, defaultHeightDip);

                const auto customRect = CalculateCenteredWindowRect(1453, 837, dpi, 0, 0, 10000, 10000);
                const auto [customWidthDip, customHeightDip] = PhysicalPixelsToDips(customRect.width, customRect.height, dpi);
                Assert::AreEqual(1453, customWidthDip);
                Assert::AreEqual(837, customHeightDip);
            }

            const auto [fallbackWidth, fallbackHeight] = PhysicalPixelsToDips(1600, 900, 0u);
            Assert::AreEqual(1600, fallbackWidth);
            Assert::AreEqual(900, fallbackHeight);
        }
    };

    TEST_CLASS(LastRunSettingsTests)
    {
    public:
        TEST_METHOD(MissingFile_UsesDefaults)
        {
            ScopedTempDir temp(L"PRLastRunMissing");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";

            LastRunSettings settings(settingsPath.wstring());
            const auto [widthDip, heightDip] = settings.GetLastWindowSize();

            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            Assert::AreEqual(L"", settings.GetSearchText().c_str());
            Assert::AreEqual(L"", settings.GetReplaceText().c_str());
            Assert::IsFalse(std::filesystem::exists(settingsPath));
        }

        TEST_METHOD(LegacyPixelFile_PreservesTextAndFallsBackToDefaultDips)
        {
            ScopedTempDir temp(L"PRLastRunLegacy");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";

            WriteTextFile(
                settingsPath,
                R"({"SearchText":"photo","ReplaceText":"vacation","LastWindowWidth":2800,"LastWindowHeight":1600})");

            LastRunSettings settings(settingsPath.wstring());
            const auto [widthDip, heightDip] = settings.GetLastWindowSize();

            Assert::AreEqual(L"photo", settings.GetSearchText().c_str());
            Assert::AreEqual(L"vacation", settings.GetReplaceText().c_str());
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);

            // At 200% DPI on 4K, fallback DIPs scale cleanly to 2800x1600 px instead of double-scaling to the full work area.
            const auto rect = CalculateCenteredWindowRect(widthDip, heightDip, 192u, 0, 0, 3840, 2064);
            Assert::AreEqual(520, rect.x);
            Assert::AreEqual(232, rect.y);
            Assert::AreEqual(2800, rect.width);
            Assert::AreEqual(1600, rect.height);
        }

        TEST_METHOD(ValidDipFile_LoadsAndClampsToMinimumDefaults)
        {
            ScopedTempDir temp(L"PRLastRunValid");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";

            // Custom DIP dimensions above minimum defaults.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"find","ReplaceText":"replace","LastWindowWidthDip":1680,"LastWindowHeightDip":960})");

            LastRunSettings customSettings(settingsPath.wstring());
            {
                const auto [widthDip, heightDip] = customSettings.GetLastWindowSize();
                Assert::AreEqual(L"find", customSettings.GetSearchText().c_str());
                Assert::AreEqual(L"replace", customSettings.GetReplaceText().c_str());
                Assert::AreEqual(1680, widthDip);
                Assert::AreEqual(960, heightDip);
            }

            // Positive DIP dimensions smaller than defaults clamp up to minimums.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"small","ReplaceText":"window","LastWindowWidthDip":1000,"LastWindowHeightDip":600})");

            LastRunSettings smallSettings(settingsPath.wstring());
            {
                const auto [widthDip, heightDip] = smallSettings.GetLastWindowSize();
                Assert::AreEqual(L"small", smallSettings.GetSearchText().c_str());
                Assert::AreEqual(L"window", smallSettings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }

            // Fractional positive DIP dimensions round to nearest integer.
            WriteTextFile(
                settingsPath,
                R"({"LastWindowWidthDip":1600.6,"LastWindowHeightDip":900.4})");

            LastRunSettings fractionalSettings(settingsPath.wstring());
            {
                const auto [widthDip, heightDip] = fractionalSettings.GetLastWindowSize();
                Assert::AreEqual(1601, widthDip);
                Assert::AreEqual(900, heightDip);
            }

            // Mixed legacy pixel keys and valid DIP keys prefer DIP keys.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"mixed","ReplaceText":"keys","LastWindowWidth":2800,"LastWindowHeight":1600,"LastWindowWidthDip":1550,"LastWindowHeightDip":875})");

            LastRunSettings mixedSettings(settingsPath.wstring());
            {
                const auto [widthDip, heightDip] = mixedSettings.GetLastWindowSize();
                Assert::AreEqual(L"mixed", mixedSettings.GetSearchText().c_str());
                Assert::AreEqual(L"keys", mixedSettings.GetReplaceText().c_str());
                Assert::AreEqual(1550, widthDip);
                Assert::AreEqual(875, heightDip);
            }
        }

        TEST_METHOD(MissingPartialOrInvalidDipKeys_PreservesTextAndFallsBackToDefaults)
        {
            ScopedTempDir temp(L"PRLastRunInvalid");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";

            const std::vector<std::string> invalidPayloads = {
                // Partial DIP keys (including alongside legacy pixel keys).
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidth":2800,"LastWindowHeight":1600,"LastWindowWidthDip":1650})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowHeightDip":950})",
                // Wrong JSON value types.
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":"1650","LastWindowHeightDip":950})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":1650,"LastWindowHeightDip":false})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":null,"LastWindowHeightDip":950})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":{},"LastWindowHeightDip":[]})",
                // Non-positive, rounds-to-zero, or out-of-range numbers.
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":0,"LastWindowHeightDip":950})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":-1600,"LastWindowHeightDip":950})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":0.1,"LastWindowHeightDip":950})",
                R"({"SearchText":"keep","ReplaceText":"text","LastWindowWidthDip":1e20,"LastWindowHeightDip":950})",
            };

            for (const auto& payload : invalidPayloads)
            {
                WriteTextFile(settingsPath, payload);
                LastRunSettings settings(settingsPath.wstring());
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();

                Assert::AreEqual(L"keep", settings.GetSearchText().c_str());
                Assert::AreEqual(L"text", settings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }
        }

        TEST_METHOD(SaveAndRoundTrip_PersistsDipKeysAndCreatesMissingParentDirectory)
        {
            ScopedTempDir temp(L"PRLastRunSave");
            const auto settingsPath = temp.dir / L"nested" / L"PowerRename" / L"power-rename-last-run-data.json";
            const std::wstring settingsPathStr = settingsPath.wstring();

            LastRunSettings writer(settingsPathStr);
            writer.SetSearchText(L"photo");
            writer.SetReplaceText(L"image");
            writer.UpdateLastWindowSize(1720, 980);

            Assert::IsTrue(std::filesystem::exists(settingsPath));

            const auto parsed = json::from_file(settingsPathStr);
            Assert::IsTrue(parsed.has_value());
            Assert::IsTrue(json::has(*parsed, L"SearchText", json::JsonValueType::String));
            Assert::IsTrue(json::has(*parsed, L"ReplaceText", json::JsonValueType::String));
            Assert::IsTrue(json::has(*parsed, L"LastWindowWidthDip", json::JsonValueType::Number));
            Assert::IsTrue(json::has(*parsed, L"LastWindowHeightDip", json::JsonValueType::Number));
            Assert::IsFalse(parsed->HasKey(L"LastWindowWidth"));
            Assert::IsFalse(parsed->HasKey(L"LastWindowHeight"));
            Assert::AreEqual(L"photo", parsed->GetNamedString(L"SearchText").c_str());
            Assert::AreEqual(L"image", parsed->GetNamedString(L"ReplaceText").c_str());
            Assert::AreEqual(1720.0, parsed->GetNamedNumber(L"LastWindowWidthDip"));
            Assert::AreEqual(980.0, parsed->GetNamedNumber(L"LastWindowHeightDip"));

            LastRunSettings reader(settingsPathStr);
            const auto [widthDip, heightDip] = reader.GetLastWindowSize();
            Assert::AreEqual(L"photo", reader.GetSearchText().c_str());
            Assert::AreEqual(L"image", reader.GetReplaceText().c_str());
            Assert::AreEqual(1720, widthDip);
            Assert::AreEqual(980, heightDip);

            // Clamping below minimums also persists clamped default DIPs.
            writer.UpdateLastWindowSize(1000, 500);
            const auto [writerClampedWidthDip, writerClampedHeightDip] = writer.GetLastWindowSize();
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, writerClampedWidthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, writerClampedHeightDip);

            const auto parsedClamped = json::from_file(settingsPathStr);
            Assert::IsTrue(parsedClamped.has_value());
            Assert::IsTrue(json::has(*parsedClamped, L"LastWindowWidthDip", json::JsonValueType::Number));
            Assert::IsTrue(json::has(*parsedClamped, L"LastWindowHeightDip", json::JsonValueType::Number));
            Assert::AreEqual(static_cast<double>(LastRunSettings::DEFAULT_WINDOW_WIDTH), parsedClamped->GetNamedNumber(L"LastWindowWidthDip"));
            Assert::AreEqual(static_cast<double>(LastRunSettings::DEFAULT_WINDOW_HEIGHT), parsedClamped->GetNamedNumber(L"LastWindowHeightDip"));

            LastRunSettings clampedReader(settingsPathStr);
            const auto [clampedWidthDip, clampedHeightDip] = clampedReader.GetLastWindowSize();
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, clampedWidthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, clampedHeightDip);
        }

        TEST_METHOD(SetSearchOrReplaceAfterLegacyLoad_DoesNotPersistLegacyPixelsAsDips)
        {
            ScopedTempDir temp(L"PRLastRunMigrate");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";
            const std::wstring settingsPathStr = settingsPath.wstring();

            WriteTextFile(
                settingsPath,
                R"({"SearchText":"old","ReplaceText":"before","LastWindowWidth":2800,"LastWindowHeight":1600})");

            LastRunSettings settings(settingsPathStr);
            settings.SetSearchText(L"updated");

            const auto afterSearchSave = json::from_file(settingsPathStr);
            Assert::IsTrue(afterSearchSave.has_value());
            Assert::IsTrue(json::has(*afterSearchSave, L"LastWindowWidthDip", json::JsonValueType::Number));
            Assert::IsTrue(json::has(*afterSearchSave, L"LastWindowHeightDip", json::JsonValueType::Number));
            Assert::IsFalse(afterSearchSave->HasKey(L"LastWindowWidth"));
            Assert::IsFalse(afterSearchSave->HasKey(L"LastWindowHeight"));
            Assert::AreEqual(static_cast<double>(LastRunSettings::DEFAULT_WINDOW_WIDTH), afterSearchSave->GetNamedNumber(L"LastWindowWidthDip"));
            Assert::AreEqual(static_cast<double>(LastRunSettings::DEFAULT_WINDOW_HEIGHT), afterSearchSave->GetNamedNumber(L"LastWindowHeightDip"));

            settings.SetReplaceText(L"after");

            LastRunSettings reloaded(settingsPathStr);
            const auto [widthDip, heightDip] = reloaded.GetLastWindowSize();
            Assert::AreEqual(L"updated", reloaded.GetSearchText().c_str());
            Assert::AreEqual(L"after", reloaded.GetReplaceText().c_str());
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
        }

        TEST_METHOD(RepeatedLoad_ResetsStaleStateOnLegacyCorruptOrDeletedFile)
        {
            ScopedTempDir temp(L"PRLastRunReload");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";

            WriteTextFile(
                settingsPath,
                R"({"SearchText":"alpha","ReplaceText":"beta","LastWindowWidthDip":1800,"LastWindowHeightDip":1020})");

            LastRunSettings settings(settingsPath.wstring());
            {
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();
                Assert::AreEqual(L"alpha", settings.GetSearchText().c_str());
                Assert::AreEqual(L"beta", settings.GetReplaceText().c_str());
                Assert::AreEqual(1800, widthDip);
                Assert::AreEqual(1020, heightDip);
            }

            // Reloading a legacy file clears stale custom DIPs while loading legacy text.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"gamma","ReplaceText":"delta","LastWindowWidth":2800,"LastWindowHeight":1600})");
            settings.Load();
            {
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();
                Assert::AreEqual(L"gamma", settings.GetSearchText().c_str());
                Assert::AreEqual(L"delta", settings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }

            // Reloading malformed JSON resets all fields to defaults.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"alpha","ReplaceText":"beta","LastWindowWidthDip":1900,"LastWindowHeightDip":1100})");
            settings.Load();
            Assert::AreEqual(1900, std::get<0>(settings.GetLastWindowSize()));

            WriteTextFile(settingsPath, "{corrupt json");
            settings.Load();
            {
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();
                Assert::AreEqual(L"", settings.GetSearchText().c_str());
                Assert::AreEqual(L"", settings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }

            // Reloading non-object JSON resets all fields to defaults.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"alpha","ReplaceText":"beta","LastWindowWidthDip":1900,"LastWindowHeightDip":1100})");
            settings.Load();
            Assert::AreEqual(1900, std::get<0>(settings.GetLastWindowSize()));

            WriteTextFile(settingsPath, "[1, 2, 3]");
            settings.Load();
            {
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();
                Assert::AreEqual(L"", settings.GetSearchText().c_str());
                Assert::AreEqual(L"", settings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }

            // Reloading after file deletion resets all fields to defaults.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"alpha","ReplaceText":"beta","LastWindowWidthDip":1900,"LastWindowHeightDip":1100})");
            settings.Load();
            Assert::AreEqual(1900, std::get<0>(settings.GetLastWindowSize()));

            Assert::IsTrue(std::filesystem::remove(settingsPath));
            settings.Load();
            {
                const auto [widthDip, heightDip] = settings.GetLastWindowSize();
                Assert::AreEqual(L"", settings.GetSearchText().c_str());
                Assert::AreEqual(L"", settings.GetReplaceText().c_str());
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
                Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
            }
        }

        TEST_METHOD(DowngradeThenUpgrade_LegacySaveStripsDipKeysAndAvoidsDoubleScaling)
        {
            ScopedTempDir temp(L"PRLastRunDowngrade");
            const auto settingsPath = temp.dir / L"power-rename-last-run-data.json";
            const std::wstring settingsPathStr = settingsPath.wstring();

            LastRunSettings current(settingsPathStr);
            current.SetSearchText(L"first");
            current.SetReplaceText(L"second");
            current.UpdateLastWindowSize(1650, 920);

            // If a downgraded build never saves, upgrading back restores the saved DIP size.
            LastRunSettings afterNoSaveUpgrade(settingsPathStr);
            {
                const auto [widthDip, heightDip] = afterNoSaveUpgrade.GetLastWindowSize();
                Assert::AreEqual(1650, widthDip);
                Assert::AreEqual(920, heightDip);
            }

            // Simulate a downgraded build writing only the 4 legacy pixel keys.
            WriteTextFile(
                settingsPath,
                R"({"SearchText":"first","ReplaceText":"second","LastWindowWidth":2800,"LastWindowHeight":1600})");

            LastRunSettings afterLegacySaveUpgrade(settingsPathStr);
            const auto [widthDip, heightDip] = afterLegacySaveUpgrade.GetLastWindowSize();
            Assert::AreEqual(L"first", afterLegacySaveUpgrade.GetSearchText().c_str());
            Assert::AreEqual(L"second", afterLegacySaveUpgrade.GetReplaceText().c_str());
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_WIDTH, widthDip);
            Assert::AreEqual(LastRunSettings::DEFAULT_WINDOW_HEIGHT, heightDip);
        }
    };

    namespace
    {
        class FakeHDropDataObject final : public IDataObject
        {
        public:
            explicit FakeHDropDataObject(std::vector<std::wstring> paths) :
                m_paths(std::move(paths))
            {
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IDataObject)
                {
                    *ppv = static_cast<IDataObject*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override { return static_cast<ULONG>(++m_refCount); }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                const long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP GetData(FORMATETC* pformatetcIn, STGMEDIUM* pmedium) override
            {
                if (!pformatetcIn || !pmedium)
                {
                    return E_POINTER;
                }
                if (pformatetcIn->cfFormat != CF_HDROP || !(pformatetcIn->tymed & TYMED_HGLOBAL))
                {
                    return DV_E_FORMATETC;
                }

                size_t totalChars = 1; // Final double-null terminator
                for (const auto& path : m_paths)
                {
                    totalChars += path.size() + 1;
                }

                const size_t totalBytes = sizeof(DROPFILES) + totalChars * sizeof(wchar_t);
                HGLOBAL hGlobal = GlobalAlloc(GHND, totalBytes);
                if (!hGlobal)
                {
                    return E_OUTOFMEMORY;
                }

                auto* base = static_cast<BYTE*>(GlobalLock(hGlobal));
                if (!base)
                {
                    GlobalFree(hGlobal);
                    return E_OUTOFMEMORY;
                }

                auto* dropFiles = reinterpret_cast<DROPFILES*>(base);
                dropFiles->pFiles = sizeof(DROPFILES);
                dropFiles->fWide = TRUE;

                auto* cursor = reinterpret_cast<wchar_t*>(base + sizeof(DROPFILES));
                for (const auto& path : m_paths)
                {
                    std::memcpy(cursor, path.data(), path.size() * sizeof(wchar_t));
                    cursor += path.size();
                    *cursor++ = L'\0';
                }
                *cursor = L'\0';

                GlobalUnlock(hGlobal);

                pmedium->tymed = TYMED_HGLOBAL;
                pmedium->hGlobal = hGlobal;
                pmedium->pUnkForRelease = nullptr;
                return S_OK;
            }

            IFACEMETHODIMP GetDataHere(FORMATETC*, STGMEDIUM*) override { return E_NOTIMPL; }
            IFACEMETHODIMP QueryGetData(FORMATETC*) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetCanonicalFormatEtc(FORMATETC*, FORMATETC*) override { return E_NOTIMPL; }
            IFACEMETHODIMP SetData(FORMATETC*, STGMEDIUM*, BOOL) override { return E_NOTIMPL; }
            IFACEMETHODIMP EnumFormatEtc(DWORD, IEnumFORMATETC**) override { return E_NOTIMPL; }
            IFACEMETHODIMP DAdvise(FORMATETC*, DWORD, IAdviseSink*, DWORD*) override { return E_NOTIMPL; }
            IFACEMETHODIMP DUnadvise(DWORD) override { return E_NOTIMPL; }
            IFACEMETHODIMP EnumDAdvise(IEnumSTATDATA**) override { return E_NOTIMPL; }

        private:
            std::atomic<long> m_refCount{ 1 };
            std::vector<std::wstring> m_paths;
        };

        class PathShellItem final : public IShellItem
        {
        public:
            PathShellItem(std::wstring path, ComTrackingCounters& counters) :
                m_path(std::move(path)),
                m_counters(counters)
            {
                ++m_counters.itemsCreated;
                ++m_counters.itemOutstandingRefs;
            }

            ~PathShellItem()
            {
                ++m_counters.itemsDestroyed;
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IShellItem)
                {
                    *ppv = static_cast<IShellItem*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override
            {
                ++m_counters.itemOutstandingRefs;
                return static_cast<ULONG>(++m_refCount);
            }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                --m_counters.itemOutstandingRefs;
                const long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP BindToHandler(IBindCtx*, REFGUID, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetParent(IShellItem**) override { return E_NOTIMPL; }

            IFACEMETHODIMP GetDisplayName(SIGDN sigdnName, LPWSTR* ppszName) override
            {
                if (!ppszName)
                {
                    return E_POINTER;
                }
                if (sigdnName != SIGDN_FILESYSPATH)
                {
                    *ppszName = nullptr;
                    return E_INVALIDARG;
                }

                const size_t bytes = (m_path.size() + 1) * sizeof(wchar_t);
                auto* buffer = static_cast<LPWSTR>(CoTaskMemAlloc(bytes));
                if (!buffer)
                {
                    *ppszName = nullptr;
                    return E_OUTOFMEMORY;
                }
                std::memcpy(buffer, m_path.c_str(), bytes);
                *ppszName = buffer;
                return S_OK;
            }

            IFACEMETHODIMP GetAttributes(SFGAOF, SFGAOF*) override { return E_NOTIMPL; }
            IFACEMETHODIMP Compare(IShellItem*, SICHINTF, int*) override { return E_NOTIMPL; }

        private:
            std::atomic<long> m_refCount{ 1 };
            std::wstring m_path;
            ComTrackingCounters& m_counters;
        };

        class PathShellItemArray final : public IShellItemArray
        {
        public:
            PathShellItemArray(std::vector<std::wstring> paths, ComTrackingCounters& counters) :
                m_paths(std::move(paths)),
                m_counters(counters)
            {
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IShellItemArray)
                {
                    *ppv = static_cast<IShellItemArray*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override { return static_cast<ULONG>(++m_refCount); }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                const long ref = --m_refCount;
                if (ref == 0)
                {
                    delete this;
                }
                return static_cast<ULONG>(ref);
            }

            IFACEMETHODIMP BindToHandler(IBindCtx*, REFGUID, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetPropertyStore(GETPROPERTYSTOREFLAGS, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetPropertyDescriptionList(REFPROPERTYKEY, REFIID, void**) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetAttributes(SIATTRIBFLAGS, SFGAOF, SFGAOF*) override { return E_NOTIMPL; }

            IFACEMETHODIMP GetCount(DWORD* pdwNumItems) override
            {
                if (!pdwNumItems)
                {
                    return E_POINTER;
                }
                *pdwNumItems = static_cast<DWORD>(m_paths.size());
                return S_OK;
            }

            IFACEMETHODIMP GetItemAt(DWORD dwIndex, IShellItem** ppsi) override
            {
                if (!ppsi)
                {
                    return E_POINTER;
                }
                if (dwIndex >= m_paths.size())
                {
                    *ppsi = nullptr;
                    return E_INVALIDARG;
                }
                *ppsi = new PathShellItem(m_paths[dwIndex], m_counters);
                return S_OK;
            }

            IFACEMETHODIMP EnumItems(IEnumShellItems**) override { return E_NOTIMPL; }

        private:
            std::atomic<long> m_refCount{ 1 };
            std::vector<std::wstring> m_paths;
            ComTrackingCounters& m_counters;
        };

        std::wstring ReadAllWideFromPipe(HANDLE hReadPipe)
        {
            std::string rawBytes;
            char buffer[1024]{};
            DWORD bytesRead = 0;
            while (ReadFile(hReadPipe, buffer, sizeof(buffer), &bytesRead, nullptr) && bytesRead > 0)
            {
                rawBytes.append(buffer, bytesRead);
            }

            Assert::AreEqual<size_t>(0, rawBytes.size() % sizeof(wchar_t));
            std::wstring result(rawBytes.size() / sizeof(wchar_t), L'\0');
            if (!rawBytes.empty())
            {
                std::memcpy(result.data(), rawBytes.data(), rawBytes.size());
            }
            return result;
        }
    }

    TEST_CLASS(PowerRenameInvokeHelperTests)
    {
    public:
        TEST_METHOD(IsPowerRenameCommand_ValidatesAnsiAndUnicodeVerbs)
        {
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(nullptr));

            CMINVOKECOMMANDINFO ansiOffsetZero{};
            ansiOffsetZero.cbSize = sizeof(ansiOffsetZero);
            ansiOffsetZero.lpVerb = MAKEINTRESOURCEA(0);
            Assert::IsTrue(PowerRenameInvoke::IsPowerRenameCommand(&ansiOffsetZero));

            CMINVOKECOMMANDINFO ansiOffsetOne{};
            ansiOffsetOne.cbSize = sizeof(ansiOffsetOne);
            ansiOffsetOne.lpVerb = MAKEINTRESOURCEA(1);
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(&ansiOffsetOne));

            CMINVOKECOMMANDINFO ansiStringVerb{};
            ansiStringVerb.cbSize = sizeof(ansiStringVerb);
            ansiStringVerb.lpVerb = "properties";
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(&ansiStringVerb));

            CMINVOKECOMMANDINFOEX unicodeOffsetZero{};
            unicodeOffsetZero.cbSize = sizeof(unicodeOffsetZero);
            unicodeOffsetZero.fMask = CMIC_MASK_UNICODE;
            unicodeOffsetZero.lpVerb = MAKEINTRESOURCEA(0);
            unicodeOffsetZero.lpVerbW = MAKEINTRESOURCEW(0);
            Assert::IsTrue(PowerRenameInvoke::IsPowerRenameCommand(reinterpret_cast<LPCMINVOKECOMMANDINFO>(&unicodeOffsetZero)));

            CMINVOKECOMMANDINFOEX unicodeStringVerbWithNullAnsi{};
            unicodeStringVerbWithNullAnsi.cbSize = sizeof(unicodeStringVerbWithNullAnsi);
            unicodeStringVerbWithNullAnsi.fMask = CMIC_MASK_UNICODE;
            unicodeStringVerbWithNullAnsi.lpVerb = nullptr;
            unicodeStringVerbWithNullAnsi.lpVerbW = L"properties";
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(reinterpret_cast<LPCMINVOKECOMMANDINFO>(&unicodeStringVerbWithNullAnsi)));

            CMINVOKECOMMANDINFOEX unicodeOffsetOne{};
            unicodeOffsetOne.cbSize = sizeof(unicodeOffsetOne);
            unicodeOffsetOne.fMask = CMIC_MASK_UNICODE;
            unicodeOffsetOne.lpVerb = MAKEINTRESOURCEA(0);
            unicodeOffsetOne.lpVerbW = MAKEINTRESOURCEW(1);
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(reinterpret_cast<LPCMINVOKECOMMANDINFO>(&unicodeOffsetOne)));

            CMINVOKECOMMANDINFOEX unicodeAnsiMismatch{};
            unicodeAnsiMismatch.cbSize = sizeof(unicodeAnsiMismatch);
            unicodeAnsiMismatch.fMask = CMIC_MASK_UNICODE;
            unicodeAnsiMismatch.lpVerb = MAKEINTRESOURCEA(1);
            unicodeAnsiMismatch.lpVerbW = MAKEINTRESOURCEW(0);
            Assert::IsFalse(PowerRenameInvoke::IsPowerRenameCommand(reinterpret_cast<LPCMINVOKECOMMANDINFO>(&unicodeAnsiMismatch)));
        }

        TEST_METHOD(LaunchAndStreamInput_HDropItems_StreamsPathsAndReturnsOk)
        {
            CComPtr<IDataObject> dataObject;
            dataObject.Attach(new FakeHDropDataObject({ L"C:\\Temp\\alpha.txt", L"C:\\Temp\\beta.txt" }));

            DWORD handlesBefore = 0;
            Assert::IsTrue(GetProcessHandleCount(GetCurrentProcess(), &handlesBefore) != FALSE);

            constexpr int iterations = 64;
            for (int iter = 0; iter < iterations; ++iter)
            {
                std::wstring capturedCommandLine;
                DWORD capturedFlags = 0;
                WORD capturedShowWindow = 0;
                DWORD readPipeHandleFlags = 0;
                ATL::CHandle childReadPipe;

                const HRESULT hr = PowerRenameInvoke::LaunchAndStreamInput(
                    L"C:\\PowerToys\\PowerToys.PowerRename.exe",
                    SW_SHOWNORMAL,
                    dataObject,
                    nullptr,
                    [&](LPWSTR commandLine, LPSTARTUPINFOW startupInfo, LPPROCESS_INFORMATION processInfo) -> BOOL {
                        capturedCommandLine = commandLine;
                        capturedFlags = startupInfo->dwFlags;
                        capturedShowWindow = startupInfo->wShowWindow;
                        Assert::IsTrue(GetHandleInformation(startupInfo->hStdInput, &readPipeHandleFlags) != FALSE);

                        HANDLE duplicatedReadPipe = nullptr;
                        Assert::IsTrue(DuplicateHandle(
                                           GetCurrentProcess(),
                                           startupInfo->hStdInput,
                                           GetCurrentProcess(),
                                           &duplicatedReadPipe,
                                           0,
                                           FALSE,
                                           DUPLICATE_SAME_ACCESS) != FALSE);
                        childReadPipe.Attach(duplicatedReadPipe);

                        processInfo->hProcess = CreateEventW(nullptr, TRUE, FALSE, nullptr);
                        processInfo->hThread = CreateEventW(nullptr, TRUE, FALSE, nullptr);
                        Assert::IsNotNull(processInfo->hProcess);
                        Assert::IsNotNull(processInfo->hThread);
                        return TRUE;
                    });

                Assert::AreEqual(S_OK, hr);
                Assert::AreEqual(L"\"C:\\PowerToys\\PowerToys.PowerRename.exe\"", capturedCommandLine.c_str());
                Assert::AreEqual<DWORD>(STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES, capturedFlags);
                Assert::AreEqual<WORD>(SW_SHOWNORMAL, capturedShowWindow);
                Assert::AreEqual<DWORD>(HANDLE_FLAG_INHERIT, readPipeHandleFlags & HANDLE_FLAG_INHERIT);

                const std::wstring streamed = ReadAllWideFromPipe(childReadPipe);
                Assert::AreEqual(L"C:\\Temp\\alpha.txt?C:\\Temp\\beta.txt?", streamed.c_str());
            }

            DWORD handlesAfter = 0;
            Assert::IsTrue(GetProcessHandleCount(GetCurrentProcess(), &handlesAfter) != FALSE);
            Assert::IsTrue(handlesAfter < handlesBefore + 32);
        }

        TEST_METHOD(LaunchAndStreamInput_ShellItemArray_StreamsPathsAndReturnsOk)
        {
            ComTrackingCounters counters;
            CComPtr<IShellItemArray> itemArray;
            itemArray.Attach(new PathShellItemArray({ L"C:\\Folder\\one.png", L"C:\\Folder\\two.png" }, counters));

            ATL::CHandle childReadPipe;
            const HRESULT hr = PowerRenameInvoke::LaunchAndStreamInput(
                L"C:\\PowerToys\\PowerToys.PowerRename.exe",
                SW_SHOWMAXIMIZED,
                nullptr,
                itemArray,
                [&](LPWSTR, LPSTARTUPINFOW startupInfo, LPPROCESS_INFORMATION processInfo) -> BOOL {
                    HANDLE duplicatedReadPipe = nullptr;
                    Assert::IsTrue(DuplicateHandle(
                                       GetCurrentProcess(),
                                       startupInfo->hStdInput,
                                       GetCurrentProcess(),
                                       &duplicatedReadPipe,
                                       0,
                                       FALSE,
                                       DUPLICATE_SAME_ACCESS) != FALSE);
                    childReadPipe.Attach(duplicatedReadPipe);
                    processInfo->hProcess = nullptr;
                    processInfo->hThread = nullptr;
                    return TRUE;
                });

            Assert::AreEqual(S_OK, hr);
            Assert::AreEqual(L"C:\\Folder\\one.png?C:\\Folder\\two.png?", ReadAllWideFromPipe(childReadPipe).c_str());
            Assert::AreEqual(2, counters.itemsCreated.load());
            Assert::AreEqual(2, counters.itemsDestroyed.load());
            Assert::AreEqual(0, counters.itemOutstandingRefs.load());
        }

        TEST_METHOD(LaunchAndStreamInput_NullSelection_ReturnsOk)
        {
            ATL::CHandle childReadPipe;
            const HRESULT hr = PowerRenameInvoke::LaunchAndStreamInput(
                L"C:\\PowerToys\\PowerToys.PowerRename.exe",
                SW_SHOWNORMAL,
                nullptr,
                nullptr,
                [&](LPWSTR, LPSTARTUPINFOW startupInfo, LPPROCESS_INFORMATION processInfo) -> BOOL {
                    HANDLE duplicatedReadPipe = nullptr;
                    Assert::IsTrue(DuplicateHandle(
                                       GetCurrentProcess(),
                                       startupInfo->hStdInput,
                                       GetCurrentProcess(),
                                       &duplicatedReadPipe,
                                       0,
                                       FALSE,
                                       DUPLICATE_SAME_ACCESS) != FALSE);
                    childReadPipe.Attach(duplicatedReadPipe);
                    processInfo->hProcess = nullptr;
                    processInfo->hThread = nullptr;
                    return TRUE;
                });

            Assert::AreEqual(S_OK, hr);
            Assert::AreEqual(L"", ReadAllWideFromPipe(childReadPipe).c_str());
        }

        TEST_METHOD(LaunchAndStreamInput_CreateProcessFailure_PropagatesErrorAndAvoidsHandleLeaks)
        {
            DWORD handlesBefore = 0;
            Assert::IsTrue(GetProcessHandleCount(GetCurrentProcess(), &handlesBefore) != FALSE);

            constexpr int iterations = 64;
            for (int iter = 0; iter < iterations; ++iter)
            {
                const HRESULT hr = PowerRenameInvoke::LaunchAndStreamInput(
                    L"C:\\Missing\\PowerToys.PowerRename.exe",
                    SW_SHOWNORMAL,
                    nullptr,
                    nullptr,
                    [](LPWSTR, LPSTARTUPINFOW, LPPROCESS_INFORMATION processInfo) -> BOOL {
                        // Leave sentinel non-null values to verify CloseHandle is not called when CreateProcess fails.
                        processInfo->hProcess = INVALID_HANDLE_VALUE;
                        processInfo->hThread = INVALID_HANDLE_VALUE;
                        SetLastError(ERROR_FILE_NOT_FOUND);
                        return FALSE;
                    });

                Assert::AreEqual(HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND), hr);
            }

            const HRESULT fallbackHr = PowerRenameInvoke::LaunchAndStreamInput(
                L"C:\\Missing\\PowerToys.PowerRename.exe",
                SW_SHOWNORMAL,
                nullptr,
                nullptr,
                [](LPWSTR, LPSTARTUPINFOW, LPPROCESS_INFORMATION) -> BOOL {
                    SetLastError(ERROR_SUCCESS);
                    return FALSE;
                });
            Assert::AreEqual(E_FAIL, fallbackHr);

            DWORD handlesAfter = 0;
            Assert::IsTrue(GetProcessHandleCount(GetCurrentProcess(), &handlesAfter) != FALSE);
            Assert::IsTrue(handlesAfter < handlesBefore + 32);
        }

        TEST_METHOD(LaunchAndStreamInput_BrokenPipe_ReturnsErrorWithoutDeadlocking)
        {
            // Exceed the default anonymous pipe buffer (~4 KB) to verify the parent closed hReadPipe
            // immediately after CreateProcess; otherwise WriteFile would block indefinitely.
            std::vector<std::wstring> manyPaths;
            manyPaths.reserve(200);
            for (int idx = 0; idx < 200; ++idx)
            {
                manyPaths.push_back(L"C:\\VeryLongTestDirectoryNameForPipeBufferOverflowVerification\\item_" + std::to_wstring(idx) + L".txt");
            }

            CComPtr<IDataObject> dataObject;
            dataObject.Attach(new FakeHDropDataObject(std::move(manyPaths)));

            const HRESULT hr = PowerRenameInvoke::LaunchAndStreamInput(
                L"C:\\PowerToys\\PowerToys.PowerRename.exe",
                SW_SHOWNORMAL,
                dataObject,
                nullptr,
                [](LPWSTR, LPSTARTUPINFOW, LPPROCESS_INFORMATION processInfo) -> BOOL {
                    // Simulate a child process that never keeps the read end open.
                    processInfo->hProcess = nullptr;
                    processInfo->hThread = nullptr;
                    return TRUE;
                });

            Assert::AreEqual(HRESULT_FROM_WIN32(ERROR_NO_DATA), hr);
        }
    };
}
