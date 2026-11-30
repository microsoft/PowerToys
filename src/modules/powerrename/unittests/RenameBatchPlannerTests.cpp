// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameBatchPlanner.h"

#include <algorithm>
#include <array>
#include <random>
#include <set>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::BatchPlanning;

namespace PowerRenameBatchPlannerTests
{
    TEST_CLASS(PathOperations)
    {
    public:
        TEST_METHOD(ExtractsPathLeafWithoutModifyingParent)
        {
            Assert::AreEqual(L"file.txt", std::wstring(LeafName(L"C:\\Files\\file.txt")).c_str());
            Assert::AreEqual(L"file.txt", std::wstring(LeafName(L"C:/Files/file.txt")).c_str());
            Assert::AreEqual(L"file.txt", std::wstring(LeafName(L"file.txt")).c_str());
            Assert::AreEqual(L"", std::wstring(LeafName(L"C:\\folder\\")).c_str());
        }

        TEST_METHOD(ReplacesOnlyFinalFilename)
        {
            Assert::AreEqual(L"C:\\A\\B\\new.txt", MakeTargetPath(L"C:\\A\\B\\old.txt", L"new.txt").c_str());
            Assert::AreEqual(L"C:/A/new.txt", MakeTargetPath(L"C:/A/old.txt", L"new.txt").c_str());
            Assert::AreEqual(L"new.txt", MakeTargetPath(L"old.txt", L"new.txt").c_str());
        }

        TEST_METHOD(PreservesUncPathsAndExtendedPathPrefixes)
        {
            Assert::AreEqual(L"\\\\server\\share\\new", MakeTargetPath(L"\\\\server\\share\\old", L"new").c_str());
            Assert::AreEqual(L"\\\\?\\C:\\root\\new", MakeTargetPath(L"\\\\?\\C:\\root\\old", L"new").c_str());
            Assert::AreEqual(L"\\\\?\\UNC\\server\\share\\new", MakeTargetPath(L"\\\\?\\UNC\\server\\share\\old", L"new").c_str());
        }

        TEST_METHOD(ComparisonKeysIgnoreAsciiCaseAndSlashDirection)
        {
            const auto left = MakeComparisonKey(L"C:/Folder/FILE.TXT");
            const auto right = MakeComparisonKey(L"c:\\folder\\file.txt");
            Assert::IsTrue(left == right);
        }

        TEST_METHOD(DoesNotFoldDistinctUnicodeCodePointsByAccident)
        {
            const auto left = MakeComparisonKey(L"C:\\Files\\\u03B1.txt");
            const auto right = MakeComparisonKey(L"C:\\Files\\\u03B2.txt");
            Assert::IsTrue(left != right);
        }
    };

    TEST_CLASS(PreviewConflictAnalysis)
    {
    private:
        static void ExpectReason(const Result& result, size_t index, Reason expected)
        {
            Assert::IsTrue(index < result.items.size());
            Assert::AreEqual(static_cast<int>(expected), static_cast<int>(result.items[index].reason));
        }

        static Candidate Change(std::wstring source, std::wstring target)
        {
            return { std::move(source), std::move(target), true };
        }

        static Candidate Unchanged(std::wstring source)
        {
            return { std::move(source), L"", false };
        }

    public:
        TEST_METHOD(EmptyBatchProducesEmptyResult)
        {
            const std::vector<Candidate> rows;
            const auto result = Analyze(rows);
            Assert::AreEqual(size_t{ 0 }, result.items.size());
            Assert::AreEqual(size_t{ 0 }, result.readyCount);
            Assert::AreEqual(size_t{ 0 }, result.duplicateCount);
            Assert::AreEqual(size_t{ 0 }, result.conflictCount);
        }

        TEST_METHOD(SimpleRenameIsReady)
        {
            const std::vector<Candidate> rows{ Change(L"C:\\src\\old.txt", L"new.txt") };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::Ready);
            Assert::AreEqual(size_t{ 1 }, result.readyCount);
            Assert::IsTrue(result.items[0].CanQueue());
        }

        TEST_METHOD(RenameToExactSameNameIsUnchanged)
        {
            const std::vector<Candidate> rows{ Change(L"C:\\src\\file.txt", L"file.txt") };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::Unchanged);
            Assert::AreEqual(size_t{ 0 }, result.readyCount);
        }

        TEST_METHOD(CaseOnlyRenameOfSameFileIsReady)
        {
            const std::vector<Candidate> rows{ Change(L"C:\\src\\FILE.txt", L"file.txt") };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::Ready);
            Assert::IsTrue(result.items[0].sourceKey == result.items[0].destinationKey);
        }

        TEST_METHOD(IneligibleItemsDoNotCreateProposedTargets)
        {
            const std::vector<Candidate> rows{ { L"C:\\src\\old.txt", L"new.txt", false } };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::Unchanged);
            Assert::AreEqual(size_t{ 0 }, result.readyCount);
        }

        TEST_METHOD(InvalidLeafIsNotAValidTarget)
        {
            for (const std::wstring& name : { L"", L"NUL", L"CON.txt", L"name?.txt", L"a/b", L"x\\y", L"name." })
            {
                const std::vector<Candidate> rows{ Change(L"C:\\src\\old.txt", name) };
                const auto result = Analyze(rows);
                ExpectReason(result, 0, Reason::InvalidDestination);
            }
        }

        TEST_METHOD(EmptySourcePathCannotBeRenamed)
        {
            const std::vector<Candidate> rows{ Change(L"", L"valid.txt") };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::InvalidSource);
        }

        TEST_METHOD(TrailingSeparatorCannotBeRenamedAsFile)
        {
            const std::vector<Candidate> rows{ Change(L"C:\\dir\\", L"valid.txt") };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::InvalidSource);
        }

        TEST_METHOD(IdenticalTargetsInOneDirectoryAreBlocked)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\one.txt", L"same.txt"),
                Change(L"C:\\src\\two.txt", L"same.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::DuplicateDestination);
            ExpectReason(result, 1, Reason::DuplicateDestination);
            Assert::AreEqual(size_t{ 2 }, result.duplicateCount);
            Assert::AreEqual(size_t{ 0 }, result.readyCount);
            Assert::AreEqual(size_t{ 1 }, result.items[0].relatedIndex);
            Assert::AreEqual(size_t{ 0 }, result.items[1].relatedIndex);
        }

        TEST_METHOD(CaseInsensitiveDestinationCollision)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\A.txt", L"FOO.txt"),
                Change(L"c:/SRC/B.txt", L"foo.TXT")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::DuplicateDestination);
            ExpectReason(result, 1, Reason::DuplicateDestination);
        }

        TEST_METHOD(ThreeWayDuplicateBlocksAllContenders)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"x.txt"),
                Change(L"C:\\src\\b.txt", L"x.txt"),
                Change(L"C:\\src\\c.txt", L"x.txt")
            };
            const auto result = Analyze(rows);
            for (size_t i = 0; i < rows.size(); ++i)
            {
                ExpectReason(result, i, Reason::DuplicateDestination);
                Assert::IsFalse(result.items[i].CanQueue());
            }
            Assert::AreEqual(size_t{ 3 }, result.duplicateCount);
        }

        TEST_METHOD(SameFilenameInDifferentFoldersIsNotCollision)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\one\\a.txt", L"same.txt"),
                Change(L"C:\\two\\b.txt", L"same.txt"),
                Change(L"D:\\one\\c.txt", L"same.txt")
            };
            const auto result = Analyze(rows);
            Assert::AreEqual(size_t{ 3 }, result.readyCount);
            Assert::AreEqual(size_t{ 0 }, result.duplicateCount);
        }

        TEST_METHOD(UnselectedSourceCanOccupyDestination)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"b.txt"),
                Unchanged(L"C:\\src\\b.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::OccupiedByUnchangedInput);
            ExpectReason(result, 1, Reason::Unchanged);
            Assert::AreEqual(size_t{ 1 }, result.conflictCount);
        }

        TEST_METHOD(SelectedButSameNameStillOccupiesDestination)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"b.txt"),
                Change(L"C:\\src\\b.txt", L"b.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::OccupiedByUnchangedInput);
            ExpectReason(result, 1, Reason::Unchanged);
        }

        TEST_METHOD(SourceOwnedByAnotherPendingRenameNeedsStaging)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"b.txt"),
                Change(L"C:\\src\\b.txt", L"c.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::OccupiedByPendingRename);
            ExpectReason(result, 1, Reason::Ready);
        }

        TEST_METHOD(SwappingTwoNamesRequiresStaging)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"b.txt"),
                Change(L"C:\\src\\b.txt", L"a.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::OccupiedByPendingRename);
            ExpectReason(result, 1, Reason::OccupiedByPendingRename);
        }

        TEST_METHOD(DuplicateSourceIsDetectedBeforeTargetRouting)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"b.txt"),
                Change(L"c:/SRC/A.TXT", L"c.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::DuplicateSource);
            ExpectReason(result, 1, Reason::DuplicateSource);
        }

        TEST_METHOD(IndependentCandidatesContinueWhenAnotherConflicts)
        {
            const std::vector<Candidate> rows{
                Change(L"C:\\src\\a.txt", L"x.txt"),
                Change(L"C:\\src\\b.txt", L"x.txt"),
                Change(L"C:\\other\\c.txt", L"clean.txt")
            };
            const auto result = Analyze(rows);
            ExpectReason(result, 0, Reason::DuplicateDestination);
            ExpectReason(result, 1, Reason::DuplicateDestination);
            ExpectReason(result, 2, Reason::Ready);
            Assert::AreEqual(size_t{ 1 }, result.readyCount);
        }

        TEST_METHOD(DestinationKeysAreStoredForDiagnostics)
        {
            const std::vector<Candidate> rows{ Change(L"C:\\folder\\file", L"new.txt") };
            const auto result = Analyze(rows);
            Assert::AreEqual(L"C:\\FOLDER\\FILE", result.items[0].sourceKey.c_str());
            Assert::AreEqual(L"C:\\FOLDER\\NEW.TXT", result.items[0].destinationKey.c_str());
        }

        TEST_METHOD(DeterministicResultsForUniqueMassBatch)
        {
            std::vector<Candidate> rows;
            rows.reserve(8000);
            for (size_t i = 0; i < 8000; ++i)
            {
                rows.push_back(Change(L"C:\\tests\\source_" + std::to_wstring(i) + L".txt",
                                      L"target_" + std::to_wstring(i) + L".txt"));
            }
            const auto result = Analyze(rows);
            Assert::AreEqual(size_t{ 8000 }, result.readyCount);
            Assert::AreEqual(size_t{ 0 }, result.duplicateCount);
            Assert::AreEqual(size_t{ 0 }, result.conflictCount);
        }

        TEST_METHOD(DetectsRandomizedCollisionGroups)
        {
            std::mt19937 rng(0xA10EB1u);
            for (int trial = 0; trial < 100; ++trial)
            {
                std::vector<Candidate> rows;
                const int count = 10 + (rng() % 70);
                for (int i = 0; i < count; ++i)
                {
                    const unsigned group = rng() % 18;
                    rows.push_back(Change(L"C:\\batch\\source_" + std::to_wstring(i) + L".txt",
                                          L"result_" + std::to_wstring(group) + L".txt"));
                }

                const auto result = Analyze(rows);
                for (size_t i = 0; i < rows.size(); ++i)
                {
                    const auto countOfTarget = static_cast<size_t>(std::count_if(
                        rows.begin(), rows.end(), [&](const Candidate& candidate) {
                            return candidate.targetName == rows[i].targetName;
                        }));
                    const Reason expected = countOfTarget > 1 ? Reason::DuplicateDestination : Reason::Ready;
                    ExpectReason(result, i, expected);
                }
            }
        }

        TEST_METHOD(DuplicateSetIsIndependentOfInputOrder)
        {
            const std::array<Candidate, 4> input{
                Change(L"C:\\batch\\a.txt", L"one.txt"),
                Change(L"C:\\batch\\b.txt", L"two.txt"),
                Change(L"C:\\batch\\c.txt", L"one.txt"),
                Change(L"C:\\batch\\d.txt", L"three.txt"),
            };
            std::array<size_t, 4> permutation{ 0, 1, 2, 3 };
            do
            {
                std::vector<Candidate> rows;
                for (size_t index : permutation)
                {
                    rows.push_back(input[index]);
                }
                const auto result = Analyze(rows);
                for (size_t i = 0; i < rows.size(); ++i)
                {
                    const Reason expected = rows[i].targetName == L"one.txt" ?
                                                Reason::DuplicateDestination : Reason::Ready;
                    ExpectReason(result, i, expected);
                }
            } while (std::next_permutation(permutation.begin(), permutation.end()));
        }
    };
}
