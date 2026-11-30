// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameDependencyGraph.h"
#include "RenameBatchPlanner.h"

#include <algorithm>
#include <array>
#include <numeric>
#include <random>
#include <string>
#include <unordered_map>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::BatchPlanning;

namespace RenameDependencyGraphTests
{
    TEST_CLASS(DependencyScheduling)
    {
    private:
        static Candidate Move(std::wstring source, std::wstring target)
        {
            return { std::move(source), std::move(target), true };
        }

        static DependencyPlan Make(std::span<const Candidate> items)
        {
            return AnalyzeDependencies(Analyze(items));
        }

        static void AssertOrder(const DependencyPlan& actual, const std::vector<size_t>& expected)
        {
            Assert::AreEqual(expected.size(), actual.directExecutionOrder.size());
            for (size_t i = 0; i < expected.size(); ++i)
            {
                Assert::AreEqual(expected[i], actual.directExecutionOrder[i]);
            }
        }

    public:
        TEST_METHOD(EmptyInputHasEmptyExecutionPlan)
        {
            const std::vector<Candidate> items;
            const auto plan = Make(items);
            Assert::AreEqual(size_t{ 0 }, plan.directExecutionOrder.size());
            Assert::AreEqual(size_t{ 0 }, plan.blocked.size());
            Assert::AreEqual(size_t{ 0 }, plan.cycles.size());
            Assert::AreEqual(size_t{ 0 }, plan.rejectedCount);
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(OneIndependentRenameCanBeExecuted)
        {
            const std::vector<Candidate> items{ Move(L"C:\\dir\\a.txt", L"b.txt") };
            const auto plan = Make(items);
            AssertOrder(plan, { 0 });
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(IndependentRenamesUseDeterministicInputOrder)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a.txt", L"x.txt"),
                Move(L"C:\\dir\\b.txt", L"y.txt"),
                Move(L"C:\\dir\\c.txt", L"z.txt")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 0, 1, 2 });
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(OneDependencyRunsOccupantFirst)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a.txt", L"b.txt"),
                Move(L"C:\\dir\\b.txt", L"c.txt")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 1, 0 });
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(ThreeItemDependencyChainReversesOperationOrder)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a.txt", L"b.txt"),
                Move(L"C:\\dir\\b.txt", L"c.txt"),
                Move(L"C:\\dir\\c.txt", L"d.txt")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 2, 1, 0 });
        }

        TEST_METHOD(TwoIndependentChainsAreInterleavedDeterministically)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a.txt", L"b.txt"),
                Move(L"C:\\dir\\x.txt", L"y.txt"),
                Move(L"C:\\dir\\b.txt", L"c.txt"),
                Move(L"C:\\dir\\y.txt", L"z.txt")
            };
            const auto plan = Make(items);
            // Both leaves become ready at once: index 2 is processed before 3.
            AssertOrder(plan, { 2, 0, 3, 1 });
        }

        TEST_METHOD(RenameOfExactSameNameCreatesNoPlanItem)
        {
            const std::vector<Candidate> items{ Move(L"C:\\dir\\a.txt", L"a.txt") };
            const auto plan = Make(items);
            AssertOrder(plan, {});
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(CaseOnlyRenameCanBePerformedIndependently)
        {
            const std::vector<Candidate> items{ Move(L"C:\\dir\\A.txt", L"a.txt") };
            const auto plan = Make(items);
            AssertOrder(plan, { 0 });
        }

        TEST_METHOD(CaseOnlyRenameCannotVacateSameComparisonKey)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\A.txt", L"a.txt"),
                Move(L"C:\\dir\\b.txt", L"A.TXT")
            };
            const auto plan = Make(items);
            // Both targets canonicalize to the same path. The duplicate
            // detector rejects both before dependency scheduling.
            AssertOrder(plan, {});
            Assert::AreEqual(size_t{ 2 }, plan.rejectedCount);
            Assert::IsFalse(plan.canExecuteDirectly());
        }

        TEST_METHOD(TwoWaySwapIsIdentifiedAsOneCycle)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a.txt", L"b.txt"),
                Move(L"C:\\dir\\b.txt", L"a.txt")
            };
            const auto plan = Make(items);
            AssertOrder(plan, {});
            Assert::AreEqual(size_t{ 1 }, plan.cycles.size());
            Assert::AreEqual(size_t{ 2 }, plan.cycles[0].size());
            Assert::AreEqual(size_t{ 0 }, plan.cycles[0][0]);
            Assert::AreEqual(size_t{ 1 }, plan.cycles[0][1]);
            Assert::AreEqual(size_t{ 2 }, plan.blocked.size());
        }

        TEST_METHOD(ThreeWayRotationIsNotPretendedToBeDirectlyExecutable)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"b"),
                Move(L"C:\\dir\\b", L"c"),
                Move(L"C:\\dir\\c", L"a")
            };
            const auto plan = Make(items);
            AssertOrder(plan, {});
            Assert::AreEqual(size_t{ 1 }, plan.cycles.size());
            Assert::AreEqual(size_t{ 3 }, plan.cycles[0].size());
            Assert::AreEqual(size_t{ 3 }, plan.blocked.size());
        }

        TEST_METHOD(TwoIndependentSwapsAreDistinctCycles)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"b"),
                Move(L"C:\\dir\\b", L"a"),
                Move(L"C:\\dir\\c", L"d"),
                Move(L"C:\\dir\\d", L"c")
            };
            const auto plan = Make(items);
            Assert::AreEqual(size_t{ 2 }, plan.cycles.size());
            Assert::AreEqual(size_t{ 0 }, plan.cycles[0][0]);
            Assert::AreEqual(size_t{ 2 }, plan.cycles[1][0]);
            Assert::AreEqual(size_t{ 4 }, plan.blocked.size());
        }

        TEST_METHOD(UnrelatedCandidateExecutesAlongsideSwap)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"b"),
                Move(L"C:\\dir\\b", L"a"),
                Move(L"D:\\dir\\c", L"z")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 2 });
            Assert::AreEqual(size_t{ 1 }, plan.cycles.size());
            Assert::IsFalse(plan.canExecuteDirectly());
        }

        TEST_METHOD(TargetOwnedByUnselectedItemIsBlocked)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"b"),
                Candidate{ L"C:\\dir\\b", L"", false }
            };
            const auto plan = Make(items);
            AssertOrder(plan, {});
            Assert::AreEqual(size_t{ 1 }, plan.blocked.size());
            Assert::AreEqual(size_t{ 0 }, plan.blocked[0]);
        }

        TEST_METHOD(InvalidDestinationIsCountedAsRejected)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"NUL"),
                Move(L"C:\\dir\\b", L"ok")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 1 });
            Assert::AreEqual(size_t{ 1 }, plan.rejectedCount);
            Assert::IsFalse(plan.canExecuteDirectly());
        }

        TEST_METHOD(DuplicateDestinationIsRejectedBeforeDependencyScheduling)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\dir\\a", L"x"),
                Move(L"C:\\dir\\b", L"x"),
                Move(L"C:\\dir\\c", L"y")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 2 });
            Assert::AreEqual(size_t{ 2 }, plan.rejectedCount);
        }

        TEST_METHOD(NoNameComparisonOccursAcrossDirectories)
        {
            const std::vector<Candidate> items{
                Move(L"C:\\one\\a", L"b"),
                Move(L"C:\\two\\b", L"a")
            };
            const auto plan = Make(items);
            AssertOrder(plan, { 0, 1 });
            Assert::AreEqual(size_t{ 0 }, plan.cycles.size());
        }

        TEST_METHOD(LargeLinearChainUsesIterativeTraversal)
        {
            constexpr size_t count = 15000;
            std::vector<Candidate> items;
            items.reserve(count);
            for (size_t i = 0; i < count; ++i)
            {
                items.push_back(Move(L"C:\\stress\\entry" + std::to_wstring(i),
                                     L"entry" + std::to_wstring(i + 1)));
            }
            const auto plan = Make(items);
            Assert::AreEqual(count, plan.directExecutionOrder.size());
            Assert::AreEqual(count - 1, plan.directExecutionOrder.front());
            Assert::AreEqual(size_t{ 0 }, plan.directExecutionOrder.back());
            Assert::IsTrue(plan.canExecuteDirectly());
        }

        TEST_METHOD(LargeCycleUsesIterativeTraversal)
        {
            constexpr size_t count = 10000;
            std::vector<Candidate> items;
            items.reserve(count);
            for (size_t i = 0; i < count; ++i)
            {
                items.push_back(Move(L"C:\\stress\\entry" + std::to_wstring(i),
                                     L"entry" + std::to_wstring((i + 1) % count)));
            }
            const auto plan = Make(items);
            AssertOrder(plan, {});
            Assert::AreEqual(size_t{ 1 }, plan.cycles.size());
            Assert::AreEqual(count, plan.cycles[0].size());
            Assert::AreEqual(count, plan.blocked.size());
        }

        TEST_METHOD(DeterministicPlanForRandomPermutationOfIndependentNames)
        {
            std::mt19937 rng(0x6D7A);
            constexpr size_t count = 100;
            std::vector<Candidate> items;
            for (size_t i = 0; i < count; ++i)
            {
                items.push_back(Move(L"C:\\batch\\f" + std::to_wstring(i),
                                     L"target" + std::to_wstring(i)));
            }
            for (size_t trial = 0; trial < 50; ++trial)
            {
                std::shuffle(items.begin(), items.end(), rng);
                const auto plan = Make(items);
                Assert::AreEqual(count, plan.directExecutionOrder.size());
                for (size_t i = 0; i < count; ++i)
                {
                    Assert::AreEqual(i, plan.directExecutionOrder[i]);
                }
            }
        }
    };
}
