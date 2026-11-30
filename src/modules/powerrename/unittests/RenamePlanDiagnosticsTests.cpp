// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenamePlanDiagnostics.h"

#include <algorithm>
#include <array>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::BatchPlanning;
using namespace PowerRenameLib::PlanningDiagnostics;

namespace PowerRenamePlanDiagnosticsTests
{
    TEST_CLASS(AnalysisTests)
    {
    private:
        static Report Check(std::span<const Candidate> candidates)
        {
            const auto batch = Analyze(candidates);
            const auto dependency = AnalyzeDependencies(batch);
            return Inspect(candidates, batch, dependency);
        }

    public:
        TEST_METHOD(NoItemsProducesEmptyReport)
        {
            const std::vector<Candidate> candidates;
            const Report report = Check(candidates);
            Assert::AreEqual(size_t{ 0 }, report.rows.size());
            Assert::AreEqual(size_t{ 0 }, report.summary.analyzedRows);
            Assert::IsTrue(report.canApplyDirectly());
        }

        TEST_METHOD(SingleValidRenameIsReady)
        {
            const std::vector<Candidate> rows{ { L"C:\\folder\\old.txt", L"new.txt", true } };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.readyRows);
            Assert::IsTrue(report.rows[0].code == Code::Ready);
            Assert::IsTrue(report.rows[0].proposedPath == L"C:\\folder\\new.txt");
        }

        TEST_METHOD(UnselectedItemIsUnchanged)
        {
            const std::vector<Candidate> rows{ { L"C:\\folder\\old.txt", L"new.txt", false } };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.noChangeRows);
            Assert::IsTrue(report.rows[0].code == Code::NoChange);
        }

        TEST_METHOD(ExactSameTargetNameIsUnchanged)
        {
            const std::vector<Candidate> rows{ { L"C:\\folder\\old.txt", L"old.txt", true } };
            Assert::AreEqual(size_t{ 1 }, Check(rows).summary.noChangeRows);
        }

        TEST_METHOD(InvalidDestinationIsBlocker)
        {
            const std::vector<Candidate> rows{ { L"C:\\folder\\old.txt", L"new/name.txt", true } };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.blockedRows);
            Assert::IsTrue(report.rows[0].code == Code::InvalidTarget);
        }

        TEST_METHOD(EmptySourceIsBlocker)
        {
            const std::vector<Candidate> rows{ { L"", L"new.txt", true } };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.blockedRows);
            Assert::IsTrue(report.rows[0].code == Code::InvalidSource);
        }

        TEST_METHOD(DuplicateDestinationBlocksAllContenders)
        {
            const std::vector<Candidate> rows{
                { L"C:\\folder\\a.txt", L"both.txt", true },
                { L"C:\\folder\\b.txt", L"both.txt", true },
            };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 2 }, report.summary.blockedRows);
            Assert::IsTrue(report.rows[0].code == Code::DuplicateDestination);
            Assert::IsTrue(report.rows[1].code == Code::DuplicateDestination);
        }

        TEST_METHOD(DifferentDirectoriesAllowSameLeaf)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"result.txt", true },
                { L"C:\\two\\b.txt", L"result.txt", true },
            };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 2 }, report.summary.readyRows);
        }

        TEST_METHOD(DuplicateSourceBlocksRepeatedItem)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"first.txt", true },
                { L"C:\\one\\a.txt", L"second.txt", true },
            };
            const auto report = Check(rows);
            Assert::IsFalse(report.canApplyDirectly());
            Assert::IsTrue(report.summary.blockedRows >= 1);
        }

        TEST_METHOD(OccupiedByUnchangedNameBlocksRename)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"b.txt", true },
                { L"C:\\one\\b.txt", L"b.txt", false },
            };
            const auto report = Check(rows);
            Assert::IsTrue(report.summary.blockedRows >= 1);
        }

        TEST_METHOD(ChainCanBeEvaluatedWithoutCycle)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"b.txt", true },
                { L"C:\\one\\b.txt", L"c.txt", true },
                { L"C:\\one\\c.txt", L"d.txt", true },
            };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 0 }, report.summary.cycleGroups);
            Assert::AreEqual(size_t{ 3 }, report.summary.analyzedRows);
        }

        TEST_METHOD(TwoFileSwapIsReportedAsCycle)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"b.txt", true },
                { L"C:\\one\\b.txt", L"a.txt", true },
            };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.cycleGroups);
            Assert::AreEqual(size_t{ 2 }, report.summary.blockedRows);
            Assert::IsTrue(report.rows[0].code == Code::DependencyCycle);
        }

        TEST_METHOD(ThreeFileCycleIsGrouped)
        {
            const std::vector<Candidate> rows{
                { L"C:\\one\\a.txt", L"b.txt", true },
                { L"C:\\one\\b.txt", L"c.txt", true },
                { L"C:\\one\\c.txt", L"a.txt", true },
            };
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.summary.cycleGroups);
            Assert::AreEqual(size_t{ 3 }, report.summary.blockedRows);
        }

        TEST_METHOD(CodeNamesAreStableAndNonEmpty)
        {
            for (Code code : { Code::Ready, Code::NoChange, Code::InvalidSource,
                               Code::InvalidTarget, Code::DuplicateSource,
                               Code::DuplicateDestination, Code::OccupiedByUnchanged,
                               Code::OccupiedByPending, Code::DependencyCycle,
                               Code::DependencyBlocked, Code::UnsupportedCombination })
            {
                Assert::IsFalse(CodeName(code).empty());
                Assert::IsFalse(Advisory(code).empty());
            }
        }

        TEST_METHOD(InvalidEnumHasSafeFallbackText)
        {
            Assert::IsTrue(CodeName(static_cast<Code>(999)) == "unknown");
            Assert::IsFalse(Advisory(static_cast<Code>(999)).empty());
        }

        TEST_METHOD(InformationIsNonBlocking)
        {
            Assert::IsTrue(SeverityFor(Code::Ready) == Severity::Information);
            Assert::IsTrue(SeverityFor(Code::NoChange) == Severity::Information);
        }

        TEST_METHOD(OccupiedPendingIsWarning)
        {
            Assert::IsTrue(SeverityFor(Code::OccupiedByPending) == Severity::Warning);
        }

        TEST_METHOD(InvalidTargetIsBlocker)
        {
            Assert::IsTrue(SeverityFor(Code::InvalidTarget) == Severity::Blocker);
        }

        TEST_METHOD(MismatchedBatchSizesCannotBeApplied)
        {
            const std::vector<Candidate> candidates{
                { L"C:\\one\\a.txt", L"b.txt", true },
                { L"C:\\one\\b.txt", L"c.txt", true },
            };
            Result brokenBatch;
            const auto dep = AnalyzeDependencies(brokenBatch);
            const auto report = Inspect(candidates, brokenBatch, dep);
            Assert::AreEqual(size_t{ 2 }, report.summary.blockedRows);
            Assert::AreEqual(size_t{ 2 }, report.rows.size());
            Assert::IsFalse(report.canApplyDirectly());
        }

        TEST_METHOD(InvalidForeignCycleIndicesAreIgnored)
        {
            const std::vector<Candidate> candidates{ { L"C:\\one\\a.txt", L"b.txt", true } };
            const auto batch = Analyze(candidates);
            DependencyPlan plan;
            plan.cycles.push_back({ 250, 1000 });
            plan.blocked = { 300, 1000000 };
            const auto report = Inspect(candidates, batch, plan);
            Assert::AreEqual(size_t{ 1 }, report.summary.analyzedRows);
            Assert::IsTrue(report.rows[0].code == Code::Ready);
        }

        TEST_METHOD(MultipleRowsRemainOrderedByInput)
        {
            std::vector<Candidate> rows;
            for (int i = 0; i < 200; ++i)
            {
                rows.push_back({ L"C:\\one\\file" + std::to_wstring(i) + L".txt",
                                 L"new" + std::to_wstring(i) + L".txt", true });
            }
            const auto report = Check(rows);
            Assert::AreEqual(rows.size(), report.rows.size());
            for (size_t i = 0; i < rows.size(); ++i)
            {
                Assert::AreEqual(i, report.rows[i].row);
                Assert::IsTrue(report.rows[i].sourcePath == rows[i].sourcePath);
            }
        }

        TEST_METHOD(ReportDoesNotChangeCallerInput)
        {
            std::vector<Candidate> rows{ { L"C:\\one\\a.txt", L"new.txt", true } };
            const auto original = rows;
            const auto report = Check(rows);
            Assert::AreEqual(size_t{ 1 }, report.rows.size());
            Assert::IsTrue(rows[0].sourcePath == original[0].sourcePath);
            Assert::IsTrue(rows[0].targetName == original[0].targetName);
        }
    };
}
