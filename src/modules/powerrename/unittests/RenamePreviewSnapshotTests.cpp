// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#include "pch.h"
#include "RenamePreviewSnapshot.h"
#include <algorithm>
#include <random>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerRenameLib::PreviewSnapshots;

namespace PowerRenamePreviewSnapshotTests
{
    TEST_CLASS(SnapshotComparisonTests)
    {
        static Snapshot One(std::wstring path = L"C:\\dir\\old.txt",
                            std::wstring target = L"new.txt")
        {
            Snapshot result;
            result.items.push_back({ std::move(path), std::move(target), ItemStatus::Ready, true, false });
            return result;
        }

    public:
        TEST_METHOD(EmptySnapshotsAreEqual)
        {
            const Snapshot a, b;
            Assert::IsTrue(Compare(a, b).isUnchanged());
            Assert::IsTrue(IsSafeToReuse(a, b));
        }

        TEST_METHOD(SameContentCanReusePreview)
        {
            const auto a = One();
            const auto b = One();
            Assert::IsTrue(IsSafeToReuse(a, b));
            Assert::AreEqual(Fingerprint(a), Fingerprint(b));
        }

        TEST_METHOD(AddingAnItemIsDetected)
        {
            const Snapshot old;
            const auto current = One();
            const auto result = Compare(old, current);
            Assert::AreEqual(size_t{ 1 }, result.added);
            Assert::IsTrue((result.changes[0].bits & Added) != 0);
        }

        TEST_METHOD(RemovingAnItemIsDetected)
        {
            const auto old = One();
            const Snapshot now;
            const auto result = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, result.removed);
            Assert::IsTrue((result.changes[0].bits & Removed) != 0);
        }

        TEST_METHOD(TargetNameChangeIsDetected)
        {
            const auto old = One();
            const auto now = One(L"C:\\dir\\old.txt", L"changed.txt");
            const auto result = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, result.modified);
            Assert::IsTrue((result.changes[0].bits & TargetChanged) != 0);
        }

        TEST_METHOD(SelectionChangeIsDetected)
        {
            auto old = One();
            auto now = old;
            now.items[0].selected = false;
            Assert::IsTrue((Compare(old, now).changes[0].bits & SelectionChanged) != 0);
        }

        TEST_METHOD(StatusChangeIsDetected)
        {
            auto old = One();
            auto now = old;
            now.items[0].status = ItemStatus::Invalid;
            Assert::IsTrue((Compare(old, now).changes[0].bits & StatusChanged) != 0);
        }

        TEST_METHOD(FileToFolderChangeIsDetected)
        {
            auto old = One();
            auto now = old;
            now.items[0].folder = true;
            Assert::IsTrue((Compare(old, now).changes[0].bits & TypeChanged) != 0);
        }

        TEST_METHOD(AllFieldChangesCanCoexist)
        {
            auto old = One();
            auto now = old;
            now.items[0].destinationLeaf = L"newer.txt";
            now.items[0].selected = false;
            now.items[0].status = ItemStatus::Occupied;
            now.items[0].folder = true;
            const auto bits = Compare(old, now).changes[0].bits;
            Assert::IsTrue((bits & TargetChanged) != 0);
            Assert::IsTrue((bits & SelectionChanged) != 0);
            Assert::IsTrue((bits & StatusChanged) != 0);
            Assert::IsTrue((bits & TypeChanged) != 0);
        }

        TEST_METHOD(ChangingOnlyRevisionInvalidatesPreviewReuse)
        {
            auto old = One();
            auto now = old;
            now.revision++;
            Assert::IsTrue(Compare(old, now).isUnchanged());
            Assert::IsFalse(IsSafeToReuse(old, now));
            Assert::IsFalse(Fingerprint(old) == Fingerprint(now));
        }

        TEST_METHOD(OrderOnlyDoesNotCreateFalseDifferences)
        {
            auto old = One();
            old.items.push_back({ L"C:\\dir\\two.txt", L"next.txt", ItemStatus::Ready, true, false });
            auto now = old;
            std::swap(now.items[0], now.items[1]);
            Assert::IsTrue(Compare(old, now).isUnchanged());
        }

        TEST_METHOD(FingerprintChangesWithOrdering)
        {
            auto old = One();
            old.items.push_back({ L"C:\\dir\\two.txt", L"next.txt", ItemStatus::Ready, true, false });
            auto now = old;
            std::swap(now.items[0], now.items[1]);
            Assert::IsFalse(Fingerprint(old) == Fingerprint(now));
        }

        TEST_METHOD(DifferentFilenameCasingUsesWindowsComparisonKey)
        {
            const auto old = One(L"C:\\DIR\\OLD.txt");
            const auto now = One(L"c:\\dir\\old.txt");
            Assert::IsTrue(Compare(old, now).isUnchanged());
        }

        TEST_METHOD(MissingItemAndNewItemAreDistinctChanges)
        {
            const auto old = One(L"C:\\dir\\old.txt");
            const auto now = One(L"C:\\dir\\new.txt");
            const auto result = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, result.added);
            Assert::AreEqual(size_t{ 1 }, result.removed);
        }

        TEST_METHOD(DuplicateSourcePathsAreMatchedInStableOrder)
        {
            auto old = One();
            old.items.push_back(old.items[0]);
            old.items[1].destinationLeaf = L"another.txt";
            auto now = old;
            now.items[1].destinationLeaf = L"changed.txt";
            const auto report = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, report.modified);
            Assert::AreEqual(size_t{ 1 }, report.changes[0].previousIndex);
        }

        TEST_METHOD(RemovingOneOfRepeatedSourcesIsDetected)
        {
            auto old = One();
            old.items.push_back(old.items[0]);
            auto now = One();
            const auto report = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, report.removed);
        }

        TEST_METHOD(InsertedDuplicateCreatesAddition)
        {
            auto old = One();
            auto now = old;
            now.items.push_back(old.items[0]);
            const auto report = Compare(old, now);
            Assert::AreEqual(size_t{ 1 }, report.added);
        }

        TEST_METHOD(AllKnownFieldBitsAffectExecution)
        {
            for (uint32_t bits : { Added, Removed, TargetChanged, SelectionChanged,
                                   StatusChanged, TypeChanged })
            {
                Change c;
                c.bits = bits;
                Assert::IsTrue(c.affectsExecution());
            }
            Change empty;
            Assert::IsFalse(empty.affectsExecution());
        }

        TEST_METHOD(ChangesAreOrderedCurrentFirstThenRemovals)
        {
            Snapshot previous;
            previous.items.push_back({ L"C:\\data\\a", L"b", ItemStatus::Ready, true, false });
            previous.items.push_back({ L"C:\\data\\c", L"d", ItemStatus::Ready, true, false });
            Snapshot current;
            current.items.push_back({ L"C:\\data\\new", L"other", ItemStatus::Ready, true, false });
            const auto result = Compare(previous, current);
            Assert::AreEqual(size_t{ 3 }, result.changes.size());
            Assert::IsTrue((result.changes[0].bits & Added) != 0);
            Assert::IsTrue((result.changes[1].bits & Removed) != 0);
            Assert::IsTrue((result.changes[2].bits & Removed) != 0);
        }

        TEST_METHOD(EmptyNameIsNotSilentlyDropped)
        {
            auto previous = One(L"", L"a");
            auto current = One(L"", L"b");
            Assert::AreEqual(size_t{ 1 }, Compare(previous, current).modified);
        }

        TEST_METHOD(LongUnicodeNameIsComparedWithoutLoss)
        {
            auto previous = One(L"C:\\\U0001F680\u65E5", L"first.txt");
            auto current = previous;
            current.items[0].destinationLeaf = L"second.txt";
            Assert::AreEqual(size_t{ 1 }, Compare(previous, current).modified);
        }

        TEST_METHOD(FingerprintIncludesEachField)
        {
            const auto baseline = One();
            for (int field = 0; field < 5; ++field)
            {
                auto different = baseline;
                if (field == 0) different.items[0].sourcePath += L"2";
                if (field == 1) different.items[0].destinationLeaf += L"2";
                if (field == 2) different.items[0].selected = false;
                if (field == 3) different.items[0].folder = true;
                if (field == 4) different.items[0].status = ItemStatus::Invalid;
                Assert::IsFalse(Fingerprint(baseline) == Fingerprint(different));
            }
        }

        TEST_METHOD(LargeSnapshotChangesOnlyTwoItems)
        {
            Snapshot before;
            for (int i = 0; i < 2500; ++i)
            {
                before.items.push_back({ L"C:\\dir\\f" + std::to_wstring(i),
                                         L"n" + std::to_wstring(i), ItemStatus::Ready, true, false });
            }
            auto after = before;
            after.items[125].destinationLeaf = L"updated";
            after.items[2499].selected = false;
            const auto report = Compare(before, after);
            Assert::AreEqual(size_t{ 2 }, report.modified);
            Assert::AreEqual(size_t{ 2 }, report.changes.size());
        }

        TEST_METHOD(RandomizedNoopComparisonsAlwaysMatch)
        {
            std::mt19937 random(0x5A101);
            for (int trial = 0; trial < 400; ++trial)
            {
                Snapshot snapshot;
                for (int j = 0; j < 60; ++j)
                {
                    std::wstring name;
                    for (int k = 0; k < 12; ++k)
                    {
                        name.push_back(L'a' + static_cast<wchar_t>(random() % 26));
                    }
                    snapshot.items.push_back({ L"C:\\dir\\" + name, L"other", ItemStatus::Ready, true, false });
                }
                Assert::IsTrue(Compare(snapshot, snapshot).isUnchanged());
                Assert::AreEqual(Fingerprint(snapshot), Fingerprint(snapshot));
            }
        }
    };
}
