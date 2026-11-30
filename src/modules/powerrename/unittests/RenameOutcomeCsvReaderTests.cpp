// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameOutcomeCsvReader.h"
#include <algorithm>
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::OutcomeJournal;

namespace PowerRenameOutcomeCsvReaderTests
{
    TEST_CLASS(ImportValidationTests)
    {
        static std::string Export(Journal& journal)
        {
            std::string csv;
            Assert::IsTrue(journal.ExportCsv(csv));
            return csv;
        }

        static std::string OnePending()
        {
            Journal journal;
            Assert::IsTrue(journal.Begin(7, L"C:\\dir\\old.txt", L"C:\\dir\\new.txt") != 0);
            return Export(journal);
        }

        static ParseResult Load(std::string_view csv, std::vector<Entry>& entries)
        {
            return ParseCsv(csv, entries);
        }

    public:
        TEST_METHOD(EmptyJournalImportsAsEmptyArray)
        {
            Journal j;
            const auto csv = Export(j);
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).ok());
            Assert::IsTrue(out.empty());
        }

        TEST_METHOD(PendingEntryRoundTrips)
        {
            const auto csv = OnePending();
            std::vector<Entry> records;
            const auto outcome = Load(csv, records);
            Assert::IsTrue(outcome.ok());
            Assert::AreEqual(size_t{ 1 }, records.size());
            Assert::AreEqual(size_t{ 7 }, records[0].previewIndex);
            Assert::IsTrue(records[0].state == State::Pending);
            Assert::IsTrue(records[0].originalPath == L"C:\\dir\\old.txt");
        }

        TEST_METHOD(SuccessfulEntryRequiresObservedPath)
        {
            Journal j;
            const auto token = j.Begin(0, L"old", L"new");
            Assert::IsTrue(j.Finish(token, true, L"actual"));
            std::vector<Entry> records;
            Assert::IsTrue(Load(Export(j), records).ok());
            Assert::IsTrue(records[0].state == State::Succeeded);
            Assert::IsTrue(records[0].observedPath == L"actual");
        }

        TEST_METHOD(FailurePreservesNativeErrorCode)
        {
            Journal j;
            const auto token = j.Begin(0, L"old", L"new");
            Assert::IsTrue(j.Finish(token, false, L"", 12345));
            std::vector<Entry> records;
            Assert::IsTrue(Load(Export(j), records).ok());
            Assert::AreEqual(uint32_t{ 12345 }, records[0].error);
        }

        TEST_METHOD(CancelledEntryDoesNotBecomeSuccessful)
        {
            Journal j;
            const auto token = j.Begin(0, L"old", L"new");
            Assert::IsTrue(j.Cancel(token));
            std::vector<Entry> records;
            Assert::IsTrue(Load(Export(j), records).ok());
            Assert::IsTrue(records[0].state == State::Cancelled);
        }

        TEST_METHOD(NoBomIsAlsoAccepted)
        {
            auto csv = OnePending();
            Assert::IsTrue(csv.starts_with("\xEF\xBB\xBF"));
            csv.erase(0, 3);
            std::vector<Entry> records;
            Assert::IsTrue(Load(csv, records).ok());
        }

        TEST_METHOD(EmptyInputRejectsHeader)
        {
            std::vector<Entry> records;
            Assert::IsTrue(Load("", records).error == ParseError::InvalidHeader);
        }

        TEST_METHOD(UnrelatedCsvFileIsRejected)
        {
            std::vector<Entry> records;
            Assert::IsTrue(Load("a,b,c\r\n1,2,3\r\n", records).error == ParseError::InvalidHeader);
        }

        TEST_METHOD(HeaderIsCaseSensitive)
        {
            auto csv = OnePending();
            const auto position = csv.find("Token");
            csv.replace(position, 5, "token");
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidHeader);
        }

        TEST_METHOD(HeaderMustEndWithCrLf)
        {
            auto csv = OnePending();
            const auto first = csv.find("\r\n");
            csv.erase(first, 1);
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidHeader);
        }

        TEST_METHOD(MissingColumnIsRejected)
        {
            auto csv = OnePending();
            csv.erase(csv.find("Pending"), 7);
            std::vector<Entry> out;
            Assert::IsFalse(Load(csv, out).ok());
        }

        TEST_METHOD(MissingCsvQuoteIsRejected)
        {
            auto csv = OnePending();
            csv.erase(csv.find("\"C:\\dir\\old.txt\""), 1);
            std::vector<Entry> out;
            Assert::IsFalse(Load(csv, out).ok());
        }

        TEST_METHOD(UnclosedQuoteIsRejected)
        {
            auto csv = OnePending();
            csv += "\"unfinished";
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidCsv);
        }

        TEST_METHOD(UnexpectedTrailingCommaIsRejected)
        {
            auto csv = OnePending();
            csv += "not,a,real,row,";
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidCsv);
        }

        TEST_METHOD(InvalidUnicodeSequenceIsRejected)
        {
            auto csv = OnePending();
            const auto position = csv.find("old.txt");
            csv.replace(position, 3, "\xC0\xAFx");
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidUtf8);
        }

        TEST_METHOD(TruncatedUtf8SequenceIsRejected)
        {
            auto csv = OnePending();
            const auto position = csv.find("old.txt");
            csv.replace(position, 3, "\xF0\x9F\x92");
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidUtf8);
        }

        TEST_METHOD(UnicodeStringsRoundTrip)
        {
            Journal j;
            Assert::IsTrue(j.Begin(3, L"C:\\\u65E5\u672C\u8A9E", L"C:\\\u092D\u093E\u0937\u093E") != 0);
            std::vector<Entry> out;
            Assert::IsTrue(Load(Export(j), out).ok());
            Assert::IsTrue(out[0].originalPath == L"C:\\\u65E5\u672C\u8A9E");
            Assert::IsTrue(out[0].proposedPath == L"C:\\\u092D\u093E\u0937\u093E");
        }

        TEST_METHOD(EmojiRoundTrip)
        {
            Journal j;
            Assert::IsTrue(j.Begin(3, L"\U0001F680", L"\U0001F680-new") != 0);
            std::vector<Entry> out;
            Assert::IsTrue(Load(Export(j), out).ok());
            Assert::IsTrue(out[0].originalPath == L"\U0001F680");
        }

        TEST_METHOD(EmbeddedNewlinesAndQuotesRoundTrip)
        {
            Journal j;
            Assert::IsTrue(j.Begin(3, L"C:\\old\"name\r\nline", L"C:\\new, name") != 0);
            std::vector<Entry> out;
            Assert::IsTrue(Load(Export(j), out).ok());
            Assert::IsTrue(out[0].originalPath == L"C:\\old\"name\r\nline");
            Assert::IsTrue(out[0].proposedPath == L"C:\\new, name");
        }

        TEST_METHOD(FormulaEscapingIsKeptLiteral)
        {
            Journal j;
            Assert::IsTrue(j.Begin(1, L"=1+2", L"@target") != 0);
            std::vector<Entry> out;
            Assert::IsTrue(Load(Export(j), out).ok());
            Assert::IsTrue(out[0].originalPath == L"'=1+2");
            Assert::IsTrue(out[0].proposedPath == L"'@target");
        }

        TEST_METHOD(OriginalOutputIsUnchangedAfterFailure)
        {
            auto csv = OnePending();
            csv += "\"unterminated";
            std::vector<Entry> out{ Entry{ 999, 9, L"existing", L"existing", L"", State::Pending, 0 } };
            const auto failed = Load(csv, out);
            Assert::IsFalse(failed.ok());
            Assert::AreEqual(size_t{ 1 }, out.size());
            Assert::AreEqual(uint64_t{ 999 }, out[0].id);
        }

        TEST_METHOD(ZeroTokenCannotBeImported)
        {
            auto csv = OnePending();
            const auto at = csv.find("\r\n") + 2;
            csv[at] = '0';
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidNumber);
        }

        TEST_METHOD(NonnumericTokenIsRejected)
        {
            auto csv = OnePending();
            const auto at = csv.find("\r\n") + 2;
            csv[at] = 'x';
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidNumber);
        }

        TEST_METHOD(OverflowingErrorNumberIsRejected)
        {
            auto csv = OnePending();
            const auto ending = csv.rfind(",0\r\n");
            csv.replace(ending, 4, ",99999999999999\r\n");
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidNumber);
        }

        TEST_METHOD(UnknownOutcomeNameIsRejected)
        {
            auto csv = OnePending();
            const auto pos = csv.find("Pending");
            csv.replace(pos, 7, "Success");
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).error == ParseError::InvalidState);
        }

        TEST_METHOD(TooManyRowsIsRejected)
        {
            Journal j;
            Assert::IsTrue(j.Begin(0, L"old", L"new") != 0);
            Assert::IsTrue(j.Begin(1, L"old2", L"new2") != 0);
            std::vector<Entry> out;
            Assert::IsTrue(ParseCsv(Export(j), out, 1).error == ParseError::TooManyRows);
        }

        TEST_METHOD(MultipleRowsRemainOrdered)
        {
            Journal j;
            for (int i = 0; i < 200; ++i)
            {
                Assert::IsTrue(j.Begin(i, L"old" + std::to_wstring(i), L"new" + std::to_wstring(i)) != 0);
            }
            std::vector<Entry> out;
            Assert::IsTrue(Load(Export(j), out).ok());
            for (size_t i = 0; i < out.size(); ++i)
            {
                Assert::AreEqual(i, out[i].previewIndex);
                Assert::AreEqual(static_cast<uint64_t>(i + 1), out[i].id);
            }
        }

        TEST_METHOD(SecondImportReplacesEarlierData)
        {
            std::vector<Entry> out;
            Assert::IsTrue(Load(OnePending(), out).ok());
            Journal empty;
            Assert::IsTrue(Load(Export(empty), out).ok());
            Assert::IsTrue(out.empty());
        }

        TEST_METHOD(RandomizedNamesPreserveUnicode)
        {
            std::mt19937 rng(0x9191);
            Journal j;
            constexpr std::wstring_view alphabet = L"abcdefghij012345\u65E5\u092C\u03C0";
            for (int i = 0; i < 1000; ++i)
            {
                std::wstring source;
                for (int k = 0; k < 20; ++k) source.push_back(alphabet[rng() % alphabet.size()]);
                Assert::IsTrue(j.Begin(i, source, L"renamed" + std::to_wstring(i)) != 0);
            }
            const auto csv = Export(j);
            std::vector<Entry> out;
            Assert::IsTrue(Load(csv, out).ok());
            Assert::AreEqual(size_t{ 1000 }, out.size());
            Assert::AreEqual(j.Entries()[500].originalPath, out[500].originalPath);
        }
    };
}
