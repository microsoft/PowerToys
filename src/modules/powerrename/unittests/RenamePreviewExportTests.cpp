// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenamePreviewExport.h"

#include <algorithm>
#include <array>
#include <random>
#include <string>
#include <string_view>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::PreviewExport;

namespace PowerRenamePreviewExportTests
{
    TEST_CLASS(ExportSerializationTests)
    {
    private:
        static Row Example(std::wstring oldName, std::wstring newName)
        {
            return { std::move(oldName), std::move(newName), Status::Ready, false, true };
        }

        static std::string Write(std::span<const Row> rows, Format format = Format::Csv)
        {
            Options options;
            options.format = format;
            std::string output;
            Assert::IsTrue(Serialize(rows, output, options));
            return output;
        }

        static void Contains(std::string_view text, std::string_view needle)
        {
            Assert::IsTrue(text.find(needle) != std::string_view::npos);
        }

    public:
        TEST_METHOD(EmptyCsvHasBomAndHeader)
        {
            const std::vector<Row> rows;
            const std::string output = Write(rows);
            Assert::IsTrue(output.starts_with("\xEF\xBB\xBF"));
            Contains(output, "\"Original path\",\"Proposed name\",\"Status\",\"Selected\",\"Type\"\r\n");
        }

        TEST_METHOD(EmptyJsonIsVersionedAndExplicitlyPreviewOnly)
        {
            const std::vector<Row> rows;
            const std::string output = Write(rows, Format::Json);
            Contains(output, "\"schemaVersion\": 1");
            Contains(output, "\"kind\": \"PowerRenamePreview\"");
            Contains(output, "\"rows\": [");
            Assert::IsFalse(output.starts_with("\xEF\xBB\xBF"));
        }

        TEST_METHOD(SingleCsvRowPreservesNamesAndStatus)
        {
            const std::vector<Row> rows{ Example(L"C:\\Data\\before.txt", L"after.txt") };
            const std::string output = Write(rows);
            Contains(output, "\"C:\\Data\\before.txt\",\"after.txt\",\"Ready\",\"Yes\",\"File\"\r\n");
        }

        TEST_METHOD(FolderRowsHaveFolderType)
        {
            std::vector<Row> rows{ Example(L"C:\\Data\\folder", L"new-folder") };
            rows[0].isFolder = true;
            const std::string output = Write(rows);
            Contains(output, "\"Folder\"\r\n");
        }

        TEST_METHOD(UnselectedRowRemainsVisibleInExport)
        {
            std::vector<Row> rows{ Example(L"C:\\Data\\file.txt", L"") };
            rows[0].selected = false;
            rows[0].status = Status::NotSelected;
            const std::string output = Write(rows);
            Contains(output, "\"Not selected\",\"No\",\"File\"");
        }

        TEST_METHOD(CsvCommasAreKeptInsideQuotedFields)
        {
            const std::vector<Row> rows{ Example(L"C:\\Data\\a,b.txt", L"a,b-new.txt") };
            const std::string output = Write(rows);
            Contains(output, "\"C:\\Data\\a,b.txt\",\"a,b-new.txt\"");
        }

        TEST_METHOD(CsvQuotesAreEscapedByDoubling)
        {
            const std::vector<Row> rows{ Example(L"C:\\Data\\a\"b.txt", L"new\"name") };
            const std::string output = Write(rows);
            Contains(output, "\"C:\\Data\\a\"\"b.txt\",\"new\"\"name\"");
        }

        TEST_METHOD(CsvNewlinesRemainWithinQuotedCell)
        {
            const std::vector<Row> rows{ Example(L"C:\\Data\\first\r\nsecond", L"final\nname") };
            const std::string output = Write(rows);
            Contains(output, "\"C:\\Data\\first\r\nsecond\",\"final\nname\"");
        }

        TEST_METHOD(CsvEscapesPotentialFormulaCells)
        {
            const std::vector<Row> rows{
                Example(L"=1+2", L"@bad"),
                Example(L"+SUM(A1:A2)", L"-danger"),
                Example(L"    =A1", L"\t@import")
            };
            const std::string output = Write(rows);
            Contains(output, "\"'=1+2\",\"'@bad\"");
            Contains(output, "\"'+SUM(A1:A2)\",\"'-danger\"");
            Contains(output, "\"'    =A1\",\"'\t@import\"");
        }

        TEST_METHOD(FormulaEscapingCanBeExplicitlyDisabled)
        {
            const std::vector<Row> rows{ Example(L"=1+2", L"@name") };
            Options options;
            options.protectSpreadsheetFormulas = false;
            std::string output;
            Assert::IsTrue(Serialize(rows, output, options));
            Contains(output, "\"=1+2\",\"@name\"");
            Assert::IsFalse(output.find("\"'=1+2\"") != std::string::npos);
        }

        TEST_METHOD(CsvDoesNotEscapeOrdinaryDrivePaths)
        {
            const std::vector<Row> rows{ Example(L"C:\\Project\\build", L"ok.txt") };
            const std::string output = Write(rows);
            Contains(output, "\"C:\\Project\\build\"");
            Assert::IsFalse(output.find("\"'C:\\Project") != std::string::npos);
        }

        TEST_METHOD(JsonDoesNotAlterFormulaLookingValues)
        {
            const std::vector<Row> rows{ Example(L"=1+2", L"+SUM(A1:A2)") };
            const std::string output = Write(rows, Format::Json);
            Contains(output, "\"originalPath\": \"=1+2\"");
            Contains(output, "\"proposedName\": \"+SUM(A1:A2)\"");
        }

        TEST_METHOD(JsonQuotesAndBackslashesAreEscaped)
        {
            const std::vector<Row> rows{ Example(L"C:\\quoted\"name", L"x\\y") };
            const std::string output = Write(rows, Format::Json);
            Contains(output, "C:\\\\quoted\\\"name");
            Contains(output, "x\\\\y");
        }

        TEST_METHOD(JsonControlCharactersUseUnicodeEscapes)
        {
            const std::vector<Row> rows{ Example(L"first\nsecond", L"one\ttwo\rthree") };
            const std::string output = Write(rows, Format::Json);
            Contains(output, "first\\u000Asecond");
            Contains(output, "one\\u0009two\\u000Dthree");
        }

        TEST_METHOD(CsvUtf8EncodesGreekJapaneseAndHindiNames)
        {
            const std::vector<Row> rows{ Example(L"C:\\\u03C0\\\u65E5\u672C\u8A9E", L"\u0928\u092E\u0938\u094D\u0924\u0947") };
            const std::string output = Write(rows);
            Contains(output, "\xCF\x80");
            Contains(output, "\xE6\x97\xA5");
            Contains(output, "\xE0\xA4\xA8");
        }

        TEST_METHOD(NonBmpCharacterGetsFourByteUtf8Encoding)
        {
            const std::vector<Row> rows{ Example(L"test\U0001F680.txt", L"rocket\U0001F680.txt") };
            const std::string output = Write(rows);
            Contains(output, "\xF0\x9F\x9A\x80");
        }

        TEST_METHOD(NulByteInsideNameIsEscapedInJson)
        {
            const std::wstring withNul = std::wstring(L"before") + wchar_t{ 0 } + L"after";
            const std::vector<Row> rows{ Example(withNul, L"target") };
            const std::string output = Write(rows, Format::Json);
            Contains(output, "before\\u0000after");
        }

        TEST_METHOD(InvalidUnicodeScalarRejectsExportWithoutPartialOutput)
        {
            std::vector<Row> rows;
            rows.push_back(Example(L"good", L"ok"));
            rows.push_back(Example(std::wstring(1, wchar_t{ 0xD800 }), L"bad"));
            std::string output = "previous-data";
            Assert::IsFalse(Serialize(rows, output));
            Assert::AreEqual("previous-data", output.c_str());
        }

        TEST_METHOD(TightByteLimitFailsWithoutOverwritingOutput)
        {
            const std::vector<Row> rows{ Example(L"C:\\Data\\file.txt", L"target.txt") };
            Options options;
            options.maxBytes = 10;
            std::string output = "unchanged";
            Assert::IsFalse(Serialize(rows, output, options));
            Assert::AreEqual("unchanged", output.c_str());
        }

        TEST_METHOD(LargeButBoundedOutputCanBeProduced)
        {
            std::vector<Row> rows;
            for (int i = 0; i < 1500; ++i)
            {
                rows.push_back(Example(L"C:\\Data\\old_" + std::to_wstring(i),
                                       L"new_" + std::to_wstring(i)));
            }
            const std::string output = Write(rows);
            Contains(output, "old_1499");
            Contains(output, "new_1499");
            Assert::IsTrue(output.size() < 16u * 1024u * 1024u);
        }

        TEST_METHOD(OverlongFieldIsRejectedWithoutPartialOutput)
        {
            const std::vector<Row> rows{ Example(std::wstring(32769, L'x'), L"target") };
            std::string output = "old";
            Assert::IsFalse(Serialize(rows, output));
            Assert::AreEqual("old", output.c_str());
        }

        TEST_METHOD(LargeMaxBytesCannotOverflowWhenAppending)
        {
            std::string output = "seed";
            const std::string original = output;
            Assert::IsFalse(AppendUtf8(L"this-is-too-long", output, 5));
            Assert::AreEqual(original, output);
        }

        TEST_METHOD(NullAndMaxCodepointsBehaveAsExpected)
        {
            std::string output;
            Assert::IsTrue(AppendUtf8(std::wstring(1, L'\0'), output, 10));
            Assert::AreEqual(size_t{ 1 }, output.size());
            Assert::IsTrue(output[0] == '\0');
            output.clear();
            Assert::IsTrue(AppendUtf8(L"\U0010FFFF", output, 10));
            Assert::AreEqual(size_t{ 4 }, output.size());
        }

        TEST_METHOD(AllStatusValuesHaveStableHumanReadableNames)
        {
            Assert::AreEqual("Unchanged", StatusName(Status::Unchanged));
            Assert::AreEqual("Ready", StatusName(Status::Ready));
            Assert::AreEqual("Invalid name", StatusName(Status::InvalidName));
            Assert::AreEqual("Path too long", StatusName(Status::TooLong));
            Assert::AreEqual("Destination occupied", StatusName(Status::DestinationOccupied));
            Assert::AreEqual("Not selected", StatusName(Status::NotSelected));
        }

        TEST_METHOD(UnknownStatusIsNotInterpretedAsSuccess)
        {
            Assert::AreEqual("Unknown", StatusName(static_cast<Status>(255)));
        }

        TEST_METHOD(UnknownFormatIsRejectedWithoutOutputMutation)
        {
            Options options;
            options.format = static_cast<Format>(255);
            std::vector<Row> rows{ Example(L"old", L"new") };
            std::string output = "unchanged";
            Assert::IsFalse(Serialize(rows, output, options));
            Assert::AreEqual("unchanged", output.c_str());
        }

        TEST_METHOD(CsvBomCanBeDisabledForMachineReaders)
        {
            Options options;
            options.writeUtf8Bom = false;
            const std::vector<Row> rows{ Example(L"old", L"new") };
            std::string output;
            Assert::IsTrue(Serialize(rows, output, options));
            Assert::IsFalse(output.starts_with("\xEF\xBB\xBF"));
            Assert::IsTrue(output.starts_with("\"Original path\""));
        }

        TEST_METHOD(RepeatedSerializationIsDeterministic)
        {
            std::vector<Row> rows{ Example(L"C:\\one", L"two"), Example(L"C:\\three", L"four") };
            for (Format format : { Format::Csv, Format::Json })
            {
                const auto a = Write(rows, format);
                const auto b = Write(rows, format);
                Assert::AreEqual(a, b);
            }
        }

        TEST_METHOD(RandomizedUnicodePreviewRowsStayBounded)
        {
            std::mt19937 rng(0xAD10CEu);
            constexpr std::wstring_view letters = L"abc XYZ123\u03C0\u65E5\u0915\U0001F680";
            for (int trial = 0; trial < 2500; ++trial)
            {
                std::wstring source;
                std::wstring target;
                for (int j = 0; j < 30; ++j)
                {
                    source.push_back(letters[rng() % letters.size()]);
                    target.push_back(letters[rng() % letters.size()]);
                }
                std::vector<Row> rows{ Example(source, target) };
                const auto csv = Write(rows, Format::Csv);
                const auto json = Write(rows, Format::Json);
                Assert::IsTrue(csv.size() < 5000);
                Assert::IsTrue(json.size() < 5000);
            }
        }

        TEST_METHOD(SerializationNeverClaimsCompletedRename)
        {
            const std::vector<Row> rows{ Example(L"old", L"new") };
            for (Format format : { Format::Csv, Format::Json })
            {
                const std::string output = Write(rows, format);
                Assert::IsFalse(output.find("Successfully renamed") != std::string::npos);
                Assert::IsFalse(output.find("Operation completed") != std::string::npos);
            }
        }
    };
}
