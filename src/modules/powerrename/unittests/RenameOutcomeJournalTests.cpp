// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameOutcomeJournal.h"
#include <string>
#include <vector>
#include <random>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::OutcomeJournal;

namespace PowerRenameOutcomeJournalTests
{
    TEST_CLASS(JournalLifecycleTests)
    {
        static uint64_t Start(Journal& journal, size_t index = 0,
                              std::wstring_view original = L"C:\\dir\\old.txt",
                              std::wstring_view proposed = L"C:\\dir\\new.txt")
        {
            const uint64_t token = journal.Begin(index, original, proposed);
            Assert::IsTrue(token != 0);
            return token;
        }

    public:
        TEST_METHOD(EmptyJournalIsResolved)
        {
            Journal j;
            Assert::IsTrue(j.AllResolved());
            Assert::AreEqual(size_t{ 0 }, j.GetSummary().started);
        }

        TEST_METHOD(BeginDoesNotClaimSuccessfulRename)
        {
            Journal j;
            Start(j);
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().pending);
            Assert::AreEqual(size_t{ 0 }, j.GetSummary().succeeded);
            Assert::IsFalse(j.AllResolved());
        }

        TEST_METHOD(ExplicitSuccessRecordsObservedDestination)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, true, L"C:\\dir\\new.txt"));
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().succeeded);
            Assert::IsTrue(j.Entries()[0].observedPath == L"C:\\dir\\new.txt");
        }

        TEST_METHOD(FailureCarriesNativeError)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, false, L"", 5));
            Assert::AreEqual(uint32_t{ 5 }, j.Entries()[0].error);
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().failed);
        }

        TEST_METHOD(SuccessCannotHaveEmptyObservedPath)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsFalse(j.Finish(id, true, L""));
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().pending);
        }

        TEST_METHOD(SuccessDoesNotKeepErrorCode)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, true, L"C:\\dir\\new.txt", 123));
            Assert::AreEqual(uint32_t{ 0 }, j.Entries()[0].error);
        }

        TEST_METHOD(FinishCannotBeRepeated)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, false, L"", 1));
            Assert::IsFalse(j.Finish(id, true, L"C:\\dir\\new.txt"));
            Assert::AreEqual(size_t{ 0 }, j.GetSummary().succeeded);
        }

        TEST_METHOD(CancelPendingOperation)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Cancel(id));
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().cancelled);
            Assert::IsTrue(j.AllResolved());
        }

        TEST_METHOD(CancelTwiceFailsWithoutChangingState)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Cancel(id));
            Assert::IsFalse(j.Cancel(id));
        }

        TEST_METHOD(CompletionAfterCancellationCannotSucceed)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Cancel(id));
            Assert::IsFalse(j.Finish(id, true, L"C:\\dir\\new.txt"));
        }

        TEST_METHOD(UnknownTokenNeverChangesJournal)
        {
            Journal j;
            Start(j);
            Assert::IsFalse(j.Finish(999, true, L"C:\\dir\\new.txt"));
            Assert::IsFalse(j.Cancel(999));
            Assert::AreEqual(size_t{ 1 }, j.GetSummary().pending);
        }

        TEST_METHOD(ZeroTokenIsInvalid)
        {
            Journal j;
            Assert::IsFalse(j.Finish(0, true, L"C:\\dir\\new.txt"));
            Assert::IsFalse(j.Cancel(0));
        }

        TEST_METHOD(EmptySourceIsRejected)
        {
            Journal j;
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, L"", L"new"));
            Assert::AreEqual(size_t{ 0 }, j.GetSummary().started);
        }

        TEST_METHOD(EmptyProposedPathIsRejected)
        {
            Journal j;
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, L"old", L""));
        }

        TEST_METHOD(EmbeddedNulInSourceIsRejected)
        {
            Journal j;
            std::wstring invalid = L"C:\\dir\\old";
            invalid.insert(invalid.begin() + 3, wchar_t{ 0 });
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, invalid, L"new"));
        }

        TEST_METHOD(EmbeddedNulInDestinationIsRejected)
        {
            Journal j;
            std::wstring invalid = L"new";
            invalid.push_back(L'\0');
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, L"old", invalid));
        }

        TEST_METHOD(OverlongPathIsRejected)
        {
            Journal j;
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, std::wstring(32769, L'x'), L"new"));
        }

        TEST_METHOD(EntryLimitIsEnforced)
        {
            Journal j(2);
            Start(j, 0);
            Start(j, 1);
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(2, L"old", L"new"));
            Assert::AreEqual(size_t{ 2 }, j.Entries().size());
        }

        TEST_METHOD(ZeroEntryLimitRefusesAll)
        {
            Journal j(0);
            Assert::AreEqual(uint64_t{ 0 }, j.Begin(0, L"old", L"new"));
        }

        TEST_METHOD(TokensIncreaseWithoutReuse)
        {
            Journal j;
            auto a = Start(j, 0);
            auto b = Start(j, 1);
            auto c = Start(j, 2);
            Assert::IsTrue(a < b && b < c);
            Assert::IsTrue(j.Cancel(b));
            Assert::AreEqual(size_t{ 3 }, j.Entries().size());
        }

        TEST_METHOD(MixedOutcomesHaveCorrectTotals)
        {
            Journal j;
            const auto a = Start(j, 0);
            const auto b = Start(j, 1);
            const auto c = Start(j, 2);
            const auto d = Start(j, 3);
            Assert::IsTrue(j.Finish(a, true, L"first"));
            Assert::IsTrue(j.Finish(b, false, L"", 2));
            Assert::IsTrue(j.Cancel(c));
            const auto s = j.GetSummary();
            Assert::AreEqual(size_t{ 4 }, s.started);
            Assert::AreEqual(size_t{ 1 }, s.succeeded);
            Assert::AreEqual(size_t{ 1 }, s.failed);
            Assert::AreEqual(size_t{ 1 }, s.cancelled);
            Assert::AreEqual(size_t{ 1 }, s.pending);
            Assert::IsTrue(j.Cancel(d));
            Assert::IsTrue(j.AllResolved());
        }

        TEST_METHOD(ExportIncludesActualOutcomeAndStatus)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, true, L"C:\\dir\\new.txt"));
            std::string csv;
            Assert::IsTrue(j.ExportCsv(csv));
            Assert::IsTrue(csv.find("Succeeded") != std::string::npos);
            Assert::IsTrue(csv.find("C:\\dir\\new.txt") != std::string::npos);
        }

        TEST_METHOD(ExportPendingItemDoesNotPretendCompletion)
        {
            Journal j;
            Start(j);
            std::string csv;
            Assert::IsTrue(j.ExportCsv(csv));
            Assert::IsTrue(csv.find("Pending") != std::string::npos);
            Assert::IsFalse(csv.find("Succeeded") != std::string::npos);
        }

        TEST_METHOD(ExportEscapesCommasQuotesAndNewlines)
        {
            Journal j;
            const auto id = Start(j, 0, L"C:\\foo,bar\"", L"C:\\new\nname");
            Assert::IsTrue(j.Cancel(id));
            std::string csv;
            Assert::IsTrue(j.ExportCsv(csv));
            Assert::IsTrue(csv.find("foo,bar\"\"") != std::string::npos);
            Assert::IsTrue(csv.find("new\nname") != std::string::npos);
        }

        TEST_METHOD(ExportProtectsSpreadsheetFormulaPrefix)
        {
            Journal j;
            Start(j, 0, L"=HYPERLINK(foo)", L"@target");
            std::string csv;
            Assert::IsTrue(j.ExportCsv(csv));
            Assert::IsTrue(csv.find("'=HYPERLINK(foo)") != std::string::npos);
            Assert::IsTrue(csv.find("'@target") != std::string::npos);
        }

        TEST_METHOD(ExportUnicodeIsUtf8)
        {
            Journal j;
            Start(j, 0, L"\u65E5\u672C\u8A9E.txt", L"\u0915\u093F\u0924\u093E\u092C.txt");
            std::string csv;
            Assert::IsTrue(j.ExportCsv(csv));
            Assert::IsTrue(csv.find("\xE6\x97\xA5") != std::string::npos);
        }

        TEST_METHOD(TooSmallCsvLimitLeavesOutputUnchanged)
        {
            Journal j;
            Start(j);
            std::string csv = "unchanged";
            Assert::IsFalse(j.ExportCsv(csv, 12));
            Assert::AreEqual("unchanged", csv.c_str());
        }

        TEST_METHOD(InvalidUnicodeLeavesOutputUnchanged)
        {
            Journal j;
            Start(j, 0, std::wstring(1, static_cast<wchar_t>(0xD800)), L"new");
            std::string csv = "unchanged";
            Assert::IsFalse(j.ExportCsv(csv));
            Assert::AreEqual("unchanged", csv.c_str());
        }

        TEST_METHOD(RepeatedExportIsDeterministic)
        {
            Journal j;
            Start(j, 0);
            Start(j, 1);
            std::string a, b;
            Assert::IsTrue(j.ExportCsv(a));
            Assert::IsTrue(j.ExportCsv(b));
            Assert::AreEqual(a, b);
        }

        TEST_METHOD(RandomizedLifecycleCannotInventSuccess)
        {
            std::mt19937 rng(0x071219);
            Journal j;
            size_t expectedSuccess = 0;
            for (size_t i = 0; i < 5000; ++i)
            {
                const uint64_t id = Start(j, i);
                if (rng() % 3 == 0)
                {
                    Assert::IsTrue(j.Finish(id, true, L"C:\\dir\\new.txt"));
                    ++expectedSuccess;
                }
                else if (rng() % 3 == 0)
                {
                    Assert::IsTrue(j.Cancel(id));
                }
                else
                {
                    Assert::IsTrue(j.Finish(id, false, L"", 5));
                }
            }
            Assert::AreEqual(expectedSuccess, j.GetSummary().succeeded);
            Assert::IsTrue(j.AllResolved());
        }
        TEST_METHOD(JsonExportHasSchemaAndNoImplicitSuccess)
        {
            Journal j;
            Start(j);
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\"schemaVersion\": 1") != std::string::npos);
            Assert::IsTrue(json.find("PowerRenameOperationJournal") != std::string::npos);
            Assert::IsTrue(json.find("\"outcome\": \"Pending\"") != std::string::npos);
            Assert::IsFalse(json.find("\"outcome\": \"Succeeded\"") != std::string::npos);
        }

        TEST_METHOD(JsonSuccessIncludesOnlyConfirmedDestination)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, true, L"C:\\dir\\confirmed.txt"));
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("confirmed.txt") != std::string::npos);
            Assert::IsTrue(json.find("\"outcome\": \"Succeeded\"") != std::string::npos);
        }

        TEST_METHOD(JsonFailedOperationPreservesNativeError)
        {
            Journal j;
            const auto id = Start(j);
            Assert::IsTrue(j.Finish(id, false, L"", 1234));
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\"nativeError\": 1234") != std::string::npos);
            Assert::IsTrue(json.find("\"outcome\": \"Failed\"") != std::string::npos);
        }

        TEST_METHOD(JsonEscapesQuotesBackslashesAndControls)
        {
            Journal j;
            Start(j, 0, L"C:\\a\"b\n.txt", L"C:\\new\tfile");
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\\\"b") != std::string::npos);
            Assert::IsTrue(json.find("a\\\"b\\u000A.txt") != std::string::npos);
            Assert::IsTrue(json.find("new\\u0009file") != std::string::npos);
        }

        TEST_METHOD(JsonPreservesUnicodeAsUtf8)
        {
            Journal j;
            Start(j, 0, L"\u65E5\u672C\u8A9E.txt", L"\U0001F680.txt");
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\xE6\x97\xA5") != std::string::npos);
            Assert::IsTrue(json.find("\xF0\x9F\x9A\x80") != std::string::npos);
        }

        TEST_METHOD(JsonDoesNotInsertSpreadsheetFormulaPrefix)
        {
            Journal j;
            Start(j, 0, L"=HYPERLINK(X)", L"@new");
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("=HYPERLINK(X)") != std::string::npos);
            Assert::IsFalse(json.find("'=HYPERLINK(X)") != std::string::npos);
        }

        TEST_METHOD(JsonSmallLimitNeverOverwritesOutput)
        {
            Journal j;
            Start(j);
            std::string json = "original";
            Assert::IsFalse(j.ExportJson(json, 10));
            Assert::AreEqual("original", json.c_str());
        }

        TEST_METHOD(JsonInvalidUnicodeNeverOverwritesOutput)
        {
            Journal j;
            Start(j, 0, std::wstring(1, static_cast<wchar_t>(0xD800)), L"new");
            std::string json = "original";
            Assert::IsFalse(j.ExportJson(json));
            Assert::AreEqual("original", json.c_str());
        }

        TEST_METHOD(JsonRepeatedExportIsDeterministic)
        {
            Journal j;
            Start(j, 0);
            Start(j, 1);
            std::string first, second;
            Assert::IsTrue(j.ExportJson(first));
            Assert::IsTrue(j.ExportJson(second));
            Assert::AreEqual(first, second);
        }

        TEST_METHOD(JsonMultipleRowsIncludeDistinctTokens)
        {
            Journal j;
            Start(j, 0);
            Start(j, 1);
            Start(j, 2);
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\"token\": 1") != std::string::npos);
            Assert::IsTrue(json.find("\"token\": 2") != std::string::npos);
            Assert::IsTrue(json.find("\"token\": 3") != std::string::npos);
        }

        TEST_METHOD(EmptyJsonJournalHasNoEntries)
        {
            Journal j;
            std::string json;
            Assert::IsTrue(j.ExportJson(json));
            Assert::IsTrue(json.find("\"entries\": [") != std::string::npos);
            Assert::IsFalse(json.find("\"token\":") != std::string::npos);
        }
    };
}
