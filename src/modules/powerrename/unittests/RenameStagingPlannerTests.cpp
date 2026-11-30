// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameStagingPlanner.h"
#include <algorithm>
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::BatchPlanning;
using namespace PowerRenameLib::StagingPlanner;

namespace PowerRenameStagingPlannerTests
{
    TEST_CLASS(CyclePlanningTests)
    {
        static StagingPlan Check(const std::vector<Candidate>& candidates, size_t limit = 4096)
        {
            auto preview = Analyze(candidates);
            auto dep = AnalyzeDependencies(preview);
            return Propose(candidates, preview, dep, limit);
        }

        static std::vector<Candidate> Swap()
        {
            return {
                { L"C:\\dir\\a.txt", L"b.txt", true },
                { L"C:\\dir\\b.txt", L"a.txt", true },
            };
        }

    public:
        TEST_METHOD(EmptyBatchProducesNoSteps)
        {
            Assert::IsTrue(Check({}).steps.empty());
        }

        TEST_METHOD(IndependentRenameRequiresNoTemporary)
        {
            std::vector<Candidate> rows{ { L"C:\\dir\\a.txt", L"fresh.txt", true } };
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 1 }, plan.steps.size());
            Assert::IsTrue(plan.steps[0].phase == Phase::Direct);
            Assert::AreEqual(size_t{ 0 }, plan.cyclesStaged);
        }

        TEST_METHOD(TwoFileSwapNeedsExactlyThreeSteps)
        {
            const auto plan = Check(Swap());
            Assert::AreEqual(size_t{ 3 }, plan.steps.size());
            Assert::AreEqual(size_t{ 1 }, plan.cyclesStaged);
            Assert::IsTrue(plan.steps[0].phase == Phase::SaveTemporary);
            Assert::IsTrue(plan.steps[1].phase == Phase::MoveWithinCycle);
            Assert::IsTrue(plan.steps[2].phase == Phase::RestoreTemporary);
        }

        TEST_METHOD(SwapUsesTemporaryWithinSameFolder)
        {
            const auto plan = Check(Swap());
            Assert::IsTrue(plan.steps[0].destinationPath.starts_with(L"C:\\dir\\"));
            Assert::IsTrue(plan.steps[0].destinationPath.find(L"PowerRename-stage") != std::wstring::npos);
        }

        TEST_METHOD(SwapMovesIntoVacatedName)
        {
            const auto plan = Check(Swap());
            Assert::IsTrue(plan.steps[1].destinationPath == L"C:\\dir\\a.txt");
            Assert::IsTrue(plan.steps[2].destinationPath == L"C:\\dir\\b.txt");
        }

        TEST_METHOD(ThreeFileCycleNeedsFourSteps)
        {
            std::vector<Candidate> rows{
                { L"C:\\dir\\a.txt", L"b.txt", true },
                { L"C:\\dir\\b.txt", L"c.txt", true },
                { L"C:\\dir\\c.txt", L"a.txt", true },
            };
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 4 }, plan.steps.size());
            Assert::IsTrue(plan.isComplete());
        }

        TEST_METHOD(ThreeCycleStepOrderIsCollisionFreeWithinSelectedFiles)
        {
            std::vector<Candidate> rows{
                { L"C:\\dir\\a.txt", L"b.txt", true },
                { L"C:\\dir\\b.txt", L"c.txt", true },
                { L"C:\\dir\\c.txt", L"a.txt", true },
            };
            const auto plan = Check(rows);
            Assert::IsTrue(plan.steps[1].sourcePath == L"C:\\dir\\c.txt");
            Assert::IsTrue(plan.steps[2].sourcePath == L"C:\\dir\\b.txt");
            Assert::IsTrue(plan.steps[3].destinationPath == L"C:\\dir\\b.txt");
        }

        TEST_METHOD(ExistingTemporaryNameIsSkipped)
        {
            auto rows = Swap();
            rows.push_back({ L"C:\\dir\\.PowerRename-stage-1.tmp", L"", false });
            auto plan = Check(rows);
            Assert::IsTrue(plan.steps[0].destinationPath.ends_with(L"stage-2.tmp"));
        }

        TEST_METHOD(MaximumTemporaryAttemptsCanBlockCycle)
        {
            auto rows = Swap();
            rows.push_back({ L"C:\\dir\\.PowerRename-stage-1.tmp", L"", false });
            auto plan = Check(rows, 1);
            Assert::AreEqual(size_t{ 0 }, plan.cyclesStaged);
            Assert::AreEqual(size_t{ 2 }, plan.unresolved.size());
        }

        TEST_METHOD(ZeroAttemptBudgetNeverInventsTemporaryName)
        {
            const auto plan = Check(Swap(), 0);
            Assert::AreEqual(size_t{ 0 }, plan.temporaryNamesReserved);
            Assert::IsFalse(plan.isComplete());
        }

        TEST_METHOD(TwoIndependentCyclesGetDifferentTemporaryNames)
        {
            auto rows = Swap();
            rows.push_back({ L"C:\\dir\\x.txt", L"y.txt", true });
            rows.push_back({ L"C:\\dir\\y.txt", L"x.txt", true });
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 2 }, plan.cyclesStaged);
            Assert::AreEqual(size_t{ 6 }, plan.steps.size());
            Assert::IsFalse(plan.steps[0].destinationPath == plan.steps[3].destinationPath);
        }

        TEST_METHOD(InvalidFilenameRemainsUnresolved)
        {
            std::vector<Candidate> rows{ { L"C:\\dir\\a.txt", L"bad/name", true } };
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 1 }, plan.unresolved.size());
            Assert::IsTrue(plan.steps.empty());
        }

        TEST_METHOD(AbsentSourceRemainsUnresolved)
        {
            std::vector<Candidate> rows{ { L"", L"renamed", true } };
            Assert::IsFalse(Check(rows).isComplete());
        }

        TEST_METHOD(UnselectedItemsProduceNoOperations)
        {
            std::vector<Candidate> rows{ { L"C:\\dir\\a.txt", L"renamed.txt", false } };
            const auto plan = Check(rows);
            Assert::IsTrue(plan.steps.empty());
            Assert::IsTrue(plan.unresolved.empty());
        }

        TEST_METHOD(SameNameProducesNoOperation)
        {
            std::vector<Candidate> rows{ { L"C:\\dir\\a.txt", L"a.txt", true } };
            const auto plan = Check(rows);
            Assert::IsTrue(plan.steps.empty());
            Assert::IsTrue(plan.isComplete());
        }

        TEST_METHOD(DependencyChainExecutesFromFarEnd)
        {
            std::vector<Candidate> rows{
                { L"C:\\dir\\a.txt", L"b.txt", true },
                { L"C:\\dir\\b.txt", L"c.txt", true },
                { L"C:\\dir\\c.txt", L"available.txt", true },
            };
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 3 }, plan.steps.size());
            Assert::AreEqual(size_t{ 2 }, plan.steps[0].candidateIndex);
            Assert::AreEqual(size_t{ 1 }, plan.steps[1].candidateIndex);
            Assert::AreEqual(size_t{ 0 }, plan.steps[2].candidateIndex);
        }

        TEST_METHOD(PlanCarriesExternalFilesystemCaveat)
        {
            Assert::IsTrue(Check(Swap()).needsExternalFilesystemCheck);
        }

        TEST_METHOD(FailedPlanningNeverMutatesInputs)
        {
            auto rows = Swap();
            auto original = rows[0].sourcePath;
            auto plan = Check(rows);
            Assert::AreEqual(original, rows[0].sourcePath);
            Assert::AreEqual(size_t{ 3 }, plan.steps.size());
        }

        TEST_METHOD(TemporaryNameIsNeverAChosenTarget)
        {
            auto rows = Swap();
            rows.push_back({ L"C:\\dir\\z.txt", L".PowerRename-stage-1.tmp", true });
            const auto plan = Check(rows);
            bool foundTemporary = false;
            for (const auto& step : plan.steps)
            {
                if (step.phase == Phase::SaveTemporary)
                {
                    foundTemporary = step.destinationPath.ends_with(L"stage-2.tmp");
                }
            }
            Assert::IsTrue(foundTemporary);
        }

        TEST_METHOD(MismatchedPreviewCountsRejectEverything)
        {
            auto rows = Swap();
            Result wrong;
            const DependencyPlan dep;
            const auto plan = Propose(rows, wrong, dep);
            Assert::AreEqual(size_t{ 2 }, plan.unresolved.size());
            Assert::IsTrue(plan.steps.empty());
        }

        TEST_METHOD(AllOperationsStayInsideParentDirectory)
        {
            auto rows = Swap();
            const auto plan = Check(rows);
            for (const auto& step : plan.steps)
            {
                Assert::IsTrue(step.sourcePath.starts_with(L"C:\\dir\\"));
                Assert::IsTrue(step.destinationPath.starts_with(L"C:\\dir\\"));
            }
        }

        TEST_METHOD(FourFileCycleHasFiveSteps)
        {
            std::vector<Candidate> rows;
            for (int i = 0; i < 4; ++i)
            {
                rows.push_back({ L"C:\\dir\\" + std::to_wstring(i) + L".txt",
                                 std::to_wstring((i + 1) % 4) + L".txt", true });
            }
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 5 }, plan.steps.size());
            Assert::AreEqual(size_t{ 1 }, plan.cyclesStaged);
        }

        TEST_METHOD(LargeCycleDoesNotExhaustStack)
        {
            std::vector<Candidate> rows;
            for (int i = 0; i < 3500; ++i)
            {
                rows.push_back({ L"C:\\dir\\file" + std::to_wstring(i),
                                 L"file" + std::to_wstring((i + 1) % 3500), true });
            }
            const auto plan = Check(rows);
            Assert::AreEqual(size_t{ 3501 }, plan.steps.size());
        }

        TEST_METHOD(RepeatedPlanningIsDeterministic)
        {
            const auto rows = Swap();
            const auto a = Check(rows);
            const auto b = Check(rows);
            Assert::AreEqual(a.steps.size(), b.steps.size());
            for (size_t i = 0; i < a.steps.size(); ++i)
            {
                Assert::IsTrue(a.steps[i].sourcePath == b.steps[i].sourcePath);
                Assert::IsTrue(a.steps[i].destinationPath == b.steps[i].destinationPath);
            }
        }
    };
}
