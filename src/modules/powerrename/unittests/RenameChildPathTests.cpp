// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenameChildPath.h"

#include <algorithm>
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::ChildPaths;

namespace PowerRenameChildPathTests
{
    TEST_CLASS(ChildRebaseTests)
    {
        static void Expect(std::wstring_view oldPath, size_t length,
                           std::wstring_view newParent, RebaseResult status,
                           std::wstring_view expected = L"")
        {
            std::wstring output = L"sentinel";
            const auto observed = TryRebase(oldPath, length, newParent, output);
            Assert::IsTrue(observed == status);
            if (observed == RebaseResult::Rebased)
            {
                Assert::IsTrue(output == expected);
            }
            else
            {
                Assert::AreEqual(L"sentinel", output.c_str());
            }
        }

    public:
        TEST_METHOD(SingleLevelChild)
        {
            Expect(L"C:\\before\\a.txt", 9, L"C:\\after", RebaseResult::Rebased, L"C:\\after\\a.txt");
        }

        TEST_METHOD(NestedChild)
        {
            Expect(L"C:\\before\\inner\\a.txt", 9, L"C:\\after", RebaseResult::Rebased, L"C:\\after\\inner\\a.txt");
        }

        TEST_METHOD(ExactParentIsNotDescendant)
        {
            Expect(L"C:\\before", 9, L"C:\\after", RebaseResult::NotDescendant);
        }

        TEST_METHOD(PartialPrefixMatchDoesNotAffectSibling)
        {
            Expect(L"C:\\before_backup\\a.txt", 9, L"C:\\after", RebaseResult::NotDescendant);
        }

        TEST_METHOD(PathWithForwardSlashes)
        {
            Expect(L"C:/before/a.txt", 9, L"C:/after", RebaseResult::Rebased, L"C:/after/a.txt");
        }

        TEST_METHOD(MixedSeparatorAtBoundary)
        {
            Expect(L"C:\\before/a.txt", 9, L"D:\\moved", RebaseResult::Rebased, L"D:\\moved/a.txt");
        }

        TEST_METHOD(CaseOnlyRenameOfParent)
        {
            Expect(L"C:\\Before\\one.txt", 9, L"C:\\before", RebaseResult::Rebased, L"C:\\before\\one.txt");
        }

        TEST_METHOD(ZeroPrefixIsInvalid)
        {
            Expect(L"C:\\before\\a", 0, L"C:\\after", RebaseResult::InvalidPrefix);
        }

        TEST_METHOD(ExcessivePrefixLength)
        {
            Expect(L"C:\\before\\a", 40000, L"C:\\after", RebaseResult::InvalidPrefix);
        }

        TEST_METHOD(EmptyDestinationIsInvalid)
        {
            Expect(L"C:\\before\\a", 9, L"", RebaseResult::InvalidDestination);
        }

        TEST_METHOD(ParentContainingTraversalIsRejected)
        {
            Expect(L"C:\\before\\a", 9, L"C:\\safe\\..\\escape", RebaseResult::InvalidDestination);
        }

        TEST_METHOD(ChildContainingTraversalIsRejected)
        {
            Expect(L"C:\\before\\..\\a", 9, L"C:\\safe", RebaseResult::InvalidPrefix);
        }

        TEST_METHOD(NulInChildIsRejected)
        {
            std::wstring oldPath = L"C:\\before\\child";
            oldPath.insert(oldPath.begin() + 10, wchar_t{ 0 });
            Expect(oldPath, 9, L"C:\\after", RebaseResult::InvalidPrefix);
        }

        TEST_METHOD(NulInParentIsRejected)
        {
            std::wstring newParent = L"C:\\after";
            newParent.insert(newParent.begin() + 2, wchar_t{ 0 });
            Expect(L"C:\\before\\a", 9, newParent, RebaseResult::InvalidDestination);
        }

        TEST_METHOD(RootDestinationAvoidsDuplicateSeparator)
        {
            Expect(L"C:\\before\\a", 9, L"D:\\", RebaseResult::Rebased, L"D:\\a");
        }

        TEST_METHOD(SlashAtPrefixBoundaryIsRequired)
        {
            Expect(L"C:\\before-a", 9, L"C:\\after", RebaseResult::NotDescendant);
        }

        TEST_METHOD(DestinationLengthLimitIsEnforced)
        {
            std::wstring oldPath = L"C:\\before\\inner\\file";
            std::wstring output = L"preserve";
            auto result = TryRebase(oldPath, 9, std::wstring(18, L'y'), output, 20);
            Assert::IsTrue(result == RebaseResult::TooLong);
            Assert::AreEqual(L"preserve", output.c_str());
        }

        TEST_METHOD(TooSmallMaximumUnitsIsInvalid)
        {
            std::wstring out = L"original";
            auto r = TryRebase(L"C:\\before\\a", 9, L"C:\\after", out, 1);
            Assert::IsTrue(r == RebaseResult::InvalidPrefix);
            Assert::AreEqual(L"original", out.c_str());
        }

        TEST_METHOD(MissingChangeDoesNotClaimRebase)
        {
            Expect(L"C:\\before\\a", 9, L"C:\\before", RebaseResult::NotDescendant);
        }

        TEST_METHOD(UnselectedRecordsStayUntouched)
        {
            std::vector<ChildRecord> children{
                { L"C:\\before\\a.txt", 9, true },
                { L"C:\\before\\b.txt", 9, false },
                { L"C:\\other\\c.txt", 8, true },
            };
            const auto result = Preflight(children, L"C:\\after");
            Assert::AreEqual(size_t{ 3 }, result.size());
            Assert::IsTrue(result[0].result == RebaseResult::Rebased);
            Assert::IsTrue(result[1].result == RebaseResult::NotDescendant);
            Assert::IsTrue(result[1].proposedPath.empty());
            Assert::AreEqual(size_t{ 2 }, result[2].originalIndex);
        }

        TEST_METHOD(BatchPreservesInputOrder)
        {
            std::vector<ChildRecord> children;
            for (size_t i = 0; i < 1000; ++i)
            {
                children.push_back({ L"C:\\before\\file" + std::to_wstring(i), 9, true });
            }
            auto results = Preflight(children, L"C:\\after");
            for (size_t i = 0; i < results.size(); ++i)
            {
                Assert::AreEqual(i, results[i].originalIndex);
                Assert::IsTrue(results[i].proposedPath.ends_with(std::to_wstring(i)));
            }
        }

        TEST_METHOD(RandomizedRebasingRetainsSuffix)
        {
            std::mt19937 generator(0xA51C);
            for (size_t i = 0; i < 8000; ++i)
            {
                std::wstring suffix;
                for (size_t j = 0; j < 8 + (generator() % 12); ++j)
                {
                    suffix.push_back(L'a' + static_cast<wchar_t>(generator() % 26));
                }
                std::wstring oldPath = L"C:\\before\\" + suffix;
                std::wstring result;
                const auto outcome = TryRebase(oldPath, 9, L"C:\\after", result);
                Assert::IsTrue(outcome == RebaseResult::Rebased);
                Assert::IsTrue(result.ends_with(suffix));
                Assert::IsTrue(result.starts_with(L"C:\\after\\"));
            }
        }
    };
}
