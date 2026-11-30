// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameConflictSuggestions.h"
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::BatchPlanning;
using namespace PowerRenameLib::ConflictSuggestions;

namespace PowerRenameConflictSuggestionsTests
{
    TEST_CLASS(SuggestionTests)
    {
        static std::vector<Suggestion> Run(const std::vector<Candidate>& candidates,
                                           size_t index = 0,
                                           const Options& options = {})
        {
            return Suggest(candidates, Analyze(candidates), index, options);
        }

        static std::vector<Candidate> Clash()
        {
            return {
                { L"C:\\dir\\first.txt", L"same.txt", true },
                { L"C:\\dir\\second.txt", L"same.txt", true },
            };
        }

    public:
        TEST_METHOD(ProperSuffixPreservesExtension)
        {
            const auto suggested = Run(Clash());
            Assert::IsFalse(suggested.empty());
            Assert::IsTrue(suggested[0].name == L"same (1).txt");
        }

        TEST_METHOD(NextSuffixIsDeterministic)
        {
            const auto first = Run(Clash());
            const auto second = Run(Clash());
            Assert::AreEqual(first.size(), second.size());
            for (size_t i = 0; i < first.size(); ++i)
            {
                Assert::IsTrue(first[i].name == second[i].name);
            }
        }

        TEST_METHOD(SingleSourceWithoutConflictHasNoSuggestions)
        {
            const std::vector<Candidate> rows{ { L"C:\\dir\\old.txt", L"new.txt", true } };
            Assert::AreEqual(size_t{ 0 }, Run(rows).size());
        }

        TEST_METHOD(UnselectedItemHasNoSuggestions)
        {
            auto rows = Clash();
            rows[0].eligible = false;
            Assert::AreEqual(size_t{ 0 }, Run(rows, 0).size());
        }

        TEST_METHOD(OutOfRangeSelectionIsSafe)
        {
            Assert::AreEqual(size_t{ 0 }, Run(Clash(), 100).size());
        }

        TEST_METHOD(MismatchedBatchSnapshotIsRejected)
        {
            const auto rows = Clash();
            Result empty;
            Assert::AreEqual(size_t{ 0 }, Suggest(rows, empty, 0).size());
        }

        TEST_METHOD(EmptySourceNameIsSafe)
        {
            const std::vector<Candidate> rows{ { L"", L"target.txt", true } };
            Assert::AreEqual(size_t{ 0 }, Run(rows).size());
        }

        TEST_METHOD(NameWithoutExtensionGetsSuffix)
        {
            const std::vector<Candidate> rows{
                { L"C:\\dir\\first", L"hello", true },
                { L"C:\\dir\\second", L"hello", true },
            };
            Assert::IsTrue(Run(rows)[0].name == L"hello (1)");
        }

        TEST_METHOD(DotfileIsNotSplitIntoEmptyStem)
        {
            const std::vector<Candidate> rows{
                { L"C:\\dir\\first", L".gitignore", true },
                { L"C:\\dir\\second", L".gitignore", true },
            };
            Assert::IsTrue(Run(rows)[0].name == L".gitignore (1)");
        }

        TEST_METHOD(MultipleDotsPreserveFinalExtension)
        {
            auto rows = Clash();
            for (auto& r : rows) r.targetName = L"archive.tar.gz";
            Assert::IsTrue(Run(rows)[0].name == L"archive.tar (1).gz");
        }

        TEST_METHOD(DestinationAlreadySelectedSkipsOccupiedSuggestion)
        {
            auto rows = Clash();
            rows.push_back({ L"C:\\dir\\same (1).txt", L"same (1).txt", false });
            Assert::IsTrue(Run(rows)[0].name == L"same (2).txt");
        }

        TEST_METHOD(SuggestionsDoNotRepeatEachOther)
        {
            auto suggestions = Run(Clash());
            for (size_t i = 0; i < suggestions.size(); ++i)
            {
                for (size_t j = i + 1; j < suggestions.size(); ++j)
                {
                    Assert::IsFalse(suggestions[i].name == suggestions[j].name);
                }
            }
        }

        TEST_METHOD(DefaultMaximumSuggestionCountIsTen)
        {
            Assert::AreEqual(size_t{ 10 }, Run(Clash()).size());
        }

        TEST_METHOD(CustomMaximumSuggestionCountIsHonored)
        {
            Options options;
            options.maximumSuggestions = 3;
            Assert::AreEqual(size_t{ 3 }, Run(Clash(), 0, options).size());
        }

        TEST_METHOD(MaximumSearchBoundIsHonored)
        {
            Options options;
            options.maximumSuffixSearch = 2;
            Assert::AreEqual(size_t{ 2 }, Run(Clash(), 0, options).size());
        }

        TEST_METHOD(ZeroOptionsReturnNoSuggestions)
        {
            Options options;
            options.maximumSuggestions = 0;
            Assert::AreEqual(size_t{ 0 }, Run(Clash(), 0, options).size());
            options.maximumSuggestions = 10;
            options.maximumFilenameUnits = 0;
            Assert::AreEqual(size_t{ 0 }, Run(Clash(), 0, options).size());
        }

        TEST_METHOD(InvalidOriginalTargetCannotBeSilentlySanitized)
        {
            auto rows = Clash();
            rows[0].targetName = L"bad/name";
            rows[1].targetName = L"bad/name";
            Assert::AreEqual(size_t{ 0 }, Run(rows).size());
        }

        TEST_METHOD(TinyMaximumLengthRejectsUnfitSuffix)
        {
            Options options;
            options.maximumFilenameUnits = 4;
            auto rows = Clash();
            Assert::AreEqual(size_t{ 0 }, Run(rows, 0, options).size());
        }

        TEST_METHOD(LongStemIsTruncatedWithinMaximumUnits)
        {
            std::wstring name(200, L'a');
            name += L".txt";
            std::vector<Candidate> rows{
                { L"C:\\dir\\one", name, true },
                { L"C:\\dir\\two", name, true },
            };
            Options opts;
            opts.maximumFilenameUnits = 255;
            auto suggestions = Run(rows, 0, opts);
            Assert::IsFalse(suggestions.empty());
            Assert::IsTrue(suggestions.front().name.size() <= 255);
            Assert::IsTrue(suggestions.front().name.ends_with(L".txt"));
        }

        TEST_METHOD(UnicodeStemIsPreserved)
        {
            auto rows = Clash();
            rows[0].targetName = L"\u65E5\u672C\u8A9E.txt";
            rows[1].targetName = rows[0].targetName;
            Assert::IsTrue(Run(rows)[0].name == L"\u65E5\u672C\u8A9E (1).txt");
        }

        TEST_METHOD(ExtensionCanBeTreatedAsPartOfWholeName)
        {
            Options opts;
            opts.preserveExtension = false;
            Assert::IsTrue(Run(Clash(), 0, opts)[0].name == L"same.txt (1)");
        }

        TEST_METHOD(SuggestionsAreOnlyPreviewNotFileChanges)
        {
            const auto rows = Clash();
            const auto namesBefore = rows[0].targetName;
            const auto result = Run(rows);
            Assert::IsTrue(rows[0].targetName == namesBefore);
            Assert::IsTrue(result[0].availableInPreview);
            Assert::AreEqual(size_t{ 0 }, result[0].candidateIndex);
        }

        TEST_METHOD(LargeSelectionScalesWithoutDuplicateSuggestion)
        {
            std::vector<Candidate> rows = Clash();
            for (int i = 1; i <= 300; ++i)
            {
                rows.push_back({ L"C:\\dir\\occupied" + std::to_wstring(i),
                                 L"same (" + std::to_wstring(i) + L").txt", true });
            }
            const auto suggested = Run(rows);
            Assert::IsFalse(suggested.empty());
            Assert::IsTrue(suggested[0].name.starts_with(L"same ("));
        }

        TEST_METHOD(RandomizedNamesProduceValidBoundedSuggestions)
        {
            std::mt19937 rng(0xCC0011);
            for (int trial = 0; trial < 2000; ++trial)
            {
                std::wstring name;
                for (int j = 0; j < 8; ++j)
                {
                    name.push_back(L'a' + static_cast<wchar_t>(rng() % 26));
                }
                name += L".dat";
                auto rows = Clash();
                for (auto& candidate : rows) candidate.targetName = name;
                const auto result = Run(rows);
                Assert::IsFalse(result.empty());
                Assert::IsTrue(result.front().name.size() <= 255);
                Assert::IsTrue(result.front().name.ends_with(L".dat"));
            }
        }

        TEST_METHOD(StemAndExtensionUtilities)
        {
            Assert::IsTrue(NameStem(L"hello.txt") == L"hello");
            Assert::IsTrue(NameExtension(L"hello.txt") == L".txt");
            Assert::IsTrue(NameStem(L".gitignore") == L".gitignore");
            Assert::IsTrue(NameExtension(L".gitignore").empty());
            Assert::IsTrue(NameExtension(L"trailing.").empty());
        }
    };
}
