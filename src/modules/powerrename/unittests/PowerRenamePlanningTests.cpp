// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include <Helpers.h>
#include <PowerRenameItem.h>
#include <PowerRenameRegEx.h>
#include <Renaming.h>
#include "MockPowerRenameItem.h"
#include <clocale>
#include <initializer_list>
#include <locale>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace PowerRenamePlanningTests
{
    namespace
    {
        using Status = PowerRenameItemRenameStatus;

        class RecordingShellItem final : public IShellItem
        {
        public:
            explicit RecordingShellItem(SFGAOF attributes) :
                m_attributes(attributes)
            {
            }

            IFACEMETHODIMP QueryInterface(REFIID iid, void** result) override
            {
                if (!result)
                {
                    return E_POINTER;
                }
                *result = nullptr;
                if (iid == IID_IUnknown || iid == IID_IShellItem)
                {
                    *result = static_cast<IShellItem*>(this);
                    AddRef();
                    return S_OK;
                }
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG)
            AddRef() override
            {
                return InterlockedIncrement(&m_refCount);
            }

            IFACEMETHODIMP_(ULONG)
            Release() override
            {
                const ULONG count = InterlockedDecrement(&m_refCount);
                if (count == 0)
                {
                    delete this;
                }
                return count;
            }

            IFACEMETHODIMP BindToHandler(IBindCtx*, REFGUID, REFIID, void** result) override
            {
                ++unexpectedCalls;
                if (result)
                {
                    *result = nullptr;
                }
                return E_NOTIMPL;
            }

            IFACEMETHODIMP GetParent(IShellItem** result) override
            {
                ++unexpectedCalls;
                if (result)
                {
                    *result = nullptr;
                }
                return E_NOTIMPL;
            }

            IFACEMETHODIMP GetDisplayName(SIGDN name, PWSTR* result) override
            {
                ++displayNameCalls;
                requestedName = name;
                if (!result)
                {
                    return E_POINTER;
                }
                *result = nullptr;
                if (FAILED(displayNameResult))
                {
                    return displayNameResult;
                }
                const HRESULT hr = name == SIGDN_FILESYSPATH ? SHStrDup(L"C:\\fixtures\\archive.zip", result) : E_INVALIDARG;
                return FAILED(hr) ? hr : displayNameResult;
            }

            IFACEMETHODIMP GetAttributes(SFGAOF mask, SFGAOF* result) override
            {
                ++attributeCalls;
                requestedMask = mask;
                if (!result)
                {
                    return E_POINTER;
                }
                *result = 0;
                if (FAILED(attributesResult))
                {
                    return attributesResult;
                }
                *result = m_attributes;
                return attributesResult;
            }

            IFACEMETHODIMP Compare(IShellItem*, SICHINTF, int* result) override
            {
                ++unexpectedCalls;
                if (result)
                {
                    *result = 0;
                }
                return E_NOTIMPL;
            }

            int displayNameCalls = 0;
            int attributeCalls = 0;
            int unexpectedCalls = 0;
            SIGDN requestedName{};
            SFGAOF requestedMask = 0;
            HRESULT displayNameResult = S_OK;
            HRESULT attributesResult = S_OK;

        private:
            LONG m_refCount = 1;
            const SFGAOF m_attributes;
        };

        class RenamePermissionItem : public CPowerRenameItem
        {
        public:
            explicit RenamePermissionItem(bool canRename)
            {
                m_canRename = canRename;
            }
        };

        class CachedFileTimeItem : public CPowerRenameItem
        {
        public:
            CachedFileTimeItem(PowerRenameFlags source, const SYSTEMTIME& time)
            {
                m_isTimeParsed = true;
                m_parsedTimeType = source;
                m_time = time;
            }

            ~CachedFileTimeItem() override = default;
        };

        struct PlanningCase
        {
            PCWSTR id;
            PCWSTR original;
            bool folder;
            DWORD flags;
            PCWSTR search;
            PCWSTR replacement;
            PCWSTR candidate;
            Status status;
            bool planned;
            bool eligible;
            unsigned long index;
        };

        CComPtr<IPowerRenameItem> MakeItem(PCWSTR original, bool folder = false, UINT depth = 0, PCWSTR path = nullptr)
        {
            const std::wstring fixturePath = std::wstring(L"C:\\fixtures\\") + original;
            CComPtr<IPowerRenameItem> item;
            Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(path ? path : fixturePath.c_str(), original, depth, folder, SYSTEMTIME{}, &item));
            return item;
        }

        CComPtr<IPowerRenameRegEx> MakeEngine(bool useBoost, DWORD flags, PCWSTR search, PCWSTR replacement)
        {
            CComPtr<IPowerRenameRegEx> engine;
            Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(useBoost, &engine));
            Assert::AreEqual(S_OK, engine->PutFlags(flags));
            Assert::AreEqual(S_OK, engine->PutSearchTerm(search));
            Assert::AreEqual(S_OK, engine->PutReplaceTerm(replacement));
            return engine;
        }

        void AssertItem(CComPtr<IPowerRenameItem>& item, DWORD flags, PCWSTR candidate, Status status, bool eligible, PCWSTR context)
        {
            PWSTR actual = nullptr;
            Assert::AreEqual(S_OK, item->GetNewName(&actual), context);
            const bool matches = candidate ? actual && std::wstring(candidate) == actual : actual == nullptr;
            CoTaskMemFree(actual);
            Assert::IsTrue(matches, context);

            Status actualStatus = Status::Init;
            Assert::AreEqual(S_OK, item->GetStatus(&actualStatus), context);
            Assert::AreEqual(static_cast<int>(status), static_cast<int>(actualStatus), context);
            bool actualEligible = false;
            Assert::AreEqual(S_OK, item->ShouldRenameItem(flags, &actualEligible), context);
            Assert::AreEqual(eligible, actualEligible, context);
        }
    }

    TEST_CLASS (RealItemTests)
    {
        CComPtr<IPowerRenameItem> MakeRealItem(PCWSTR original)
        {
            CComPtr<IPowerRenameItem> item;
            Assert::AreEqual(S_OK, CPowerRenameItem::s_CreateInstance(nullptr, IID_PPV_ARGS(&item)));
            Assert::AreEqual(S_OK, item->PutOriginalName(original));
            return item;
        }

        void AssertDecision(IPowerRenameItem * item, DWORD flags, bool eligible, bool applicable, bool selected, PCWSTR id)
        {
            bool actual = !eligible;
            Assert::AreEqual(S_OK, item->ShouldRenameItem(flags, &actual), id);
            Assert::AreEqual(eligible, actual, id);
            struct FilterCase
            {
                DWORD filter;
                bool expected;
            };
            const FilterCase filters[] = {
                { PowerRenameFilters::None, true },
                { PowerRenameFilters::Selected, selected },
                { PowerRenameFilters::FlagsApplicable, applicable },
                { PowerRenameFilters::ShouldRename, eligible },
            };
            for (const auto& test : filters)
            {
                actual = !test.expected;
                Assert::AreEqual(S_OK, item->IsItemVisible(test.filter, flags, &actual), id);
                Assert::AreEqual(test.expected, actual, id);
            }
        }

    public:
        TEST_METHOD (SuppliedShellInitializationFailuresPreserveErrorAndReturnNoItem)
        {
            struct ShellCase
            {
                PCWSTR id;
                HRESULT displayNameResult;
                HRESULT attributesResult;
                HRESULT expectedResult;
                int attributeCalls;
            };
            const ShellCase cases[] = {
                { L"display-name-failure", E_ABORT, S_OK, E_ABORT, 0 },
                { L"attributes-failure", S_OK, E_ACCESSDENIED, E_ACCESSDENIED, 1 },
            };
            for (const auto& test : cases)
            {
                CComPtr<RecordingShellItem> shell;
                shell.Attach(new RecordingShellItem(SFGAO_CANRENAME));
                auto recording = shell.p;
                recording->displayNameResult = test.displayNameResult;
                recording->attributesResult = test.attributesResult;
                CComPtr<IPowerRenameItem> item;
                Assert::AreEqual(test.expectedResult, CPowerRenameItem::s_CreateInstance(shell, IID_PPV_ARGS(&item)), test.id);
                Assert::IsNull(item.p, test.id);
                Assert::AreEqual(1, recording->displayNameCalls, test.id);
                Assert::AreEqual(static_cast<int>(SIGDN_FILESYSPATH), static_cast<int>(recording->requestedName), test.id);
                Assert::AreEqual(test.attributeCalls, recording->attributeCalls, test.id);
                const SFGAOF expectedMask = test.attributeCalls ? SFGAO_STREAM | SFGAO_FOLDER | SFGAO_CANRENAME : 0;
                Assert::AreEqual(expectedMask, recording->requestedMask, test.id);
                Assert::AreEqual(0, recording->unexpectedCalls, test.id);
            }
        }

        TEST_METHOD (SuppliedShellRenamePermissionControlsEligibility)
        {
            struct ShellCase
            {
                PCWSTR id;
                SFGAOF attributes;
                bool allowed;
            };
            const ShellCase cases[] = {
                { L"shell-allows-rename", SFGAO_CANRENAME, true },
                { L"shell-denies-rename", 0, false },
            };
            for (const auto& test : cases)
            {
                CComPtr<RecordingShellItem> shell;
                shell.Attach(new RecordingShellItem(test.attributes));
                auto recording = shell.p;
                CComPtr<IPowerRenameItem> item;
                Assert::AreEqual(S_OK, CPowerRenameItem::s_CreateInstance(shell, IID_PPV_ARGS(&item)), test.id);
                Assert::IsNotNull(item.p, test.id);
                const auto assertRequests = [&]() {
                    Assert::AreEqual(1, recording->displayNameCalls, test.id);
                    Assert::AreEqual(static_cast<int>(SIGDN_FILESYSPATH), static_cast<int>(recording->requestedName), test.id);
                    Assert::AreEqual(1, recording->attributeCalls, test.id);
                    Assert::AreEqual(static_cast<SFGAOF>(SFGAO_STREAM | SFGAO_FOLDER | SFGAO_CANRENAME), recording->requestedMask, test.id);
                    Assert::AreEqual(0, recording->unexpectedCalls, test.id);
                };
                assertRequests();

                CComHeapPtr<WCHAR> original;
                Assert::AreEqual(S_OK, item->GetOriginalName(&original), test.id);
                Assert::AreEqual(L"archive.zip", static_cast<PCWSTR>(original), test.id);
                CComHeapPtr<WCHAR> path;
                Assert::AreEqual(S_OK, item->GetPath(&path), test.id);
                Assert::AreEqual(L"C:\\fixtures\\archive.zip", static_cast<PCWSTR>(path), test.id);
                bool folder = true;
                Assert::AreEqual(S_OK, item->GetIsFolder(&folder), test.id);
                Assert::IsFalse(folder, test.id);
                Assert::AreEqual(S_OK, item->PutNewName(L"done.zip"), test.id);
                Assert::AreEqual(S_OK, item->PutSelected(true), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename), test.id);
                Assert::AreEqual(S_OK, item->PutDepth(0), test.id);

                AssertDecision(item, 0, test.allowed, true, true, test.id);

                CComHeapPtr<WCHAR> candidate;
                Assert::AreEqual(S_OK, item->GetNewName(&candidate), test.id);
                Assert::AreEqual(L"done.zip", static_cast<PCWSTR>(candidate), test.id);
                Status status = Status::Init;
                Assert::AreEqual(S_OK, item->GetStatus(&status), test.id);
                Assert::AreEqual(static_cast<int>(Status::ShouldRename), static_cast<int>(status), test.id);
                bool selected = false;
                Assert::AreEqual(S_OK, item->GetSelected(&selected), test.id);
                Assert::IsTrue(selected, test.id);
                folder = true;
                Assert::AreEqual(S_OK, item->GetIsFolder(&folder), test.id);
                Assert::IsFalse(folder, test.id);
                assertRequests();
            }
        }

        TEST_METHOD (SuppliedPartialAttributeSuccessStillInitializesRenamePermission)
        {
            struct ShellCase
            {
                PCWSTR id;
                SFGAOF attributes;
                bool allowed;
            };
            const ShellCase cases[] = {
                { L"partial-allows-rename", SFGAO_CANRENAME, true },
                { L"partial-denies-rename", 0, false },
            };
            for (const auto& test : cases)
            {
                CComPtr<RecordingShellItem> shell;
                shell.Attach(new RecordingShellItem(test.attributes));
                auto recording = shell.p;
                recording->attributesResult = S_FALSE;
                CComPtr<IPowerRenameItem> item;
                Assert::AreEqual(S_OK, CPowerRenameItem::s_CreateInstance(shell, IID_PPV_ARGS(&item)), test.id);
                Assert::IsNotNull(item.p, test.id);
                const auto assertRequests = [&]() {
                    Assert::AreEqual(1, recording->displayNameCalls, test.id);
                    Assert::AreEqual(static_cast<int>(SIGDN_FILESYSPATH), static_cast<int>(recording->requestedName), test.id);
                    Assert::AreEqual(1, recording->attributeCalls, test.id);
                    Assert::AreEqual(static_cast<SFGAOF>(SFGAO_STREAM | SFGAO_FOLDER | SFGAO_CANRENAME), recording->requestedMask, test.id);
                    Assert::AreEqual(0, recording->unexpectedCalls, test.id);
                };
                assertRequests();

                CComHeapPtr<WCHAR> original;
                Assert::AreEqual(S_OK, item->GetOriginalName(&original), test.id);
                Assert::AreEqual(L"archive.zip", static_cast<PCWSTR>(original), test.id);
                CComHeapPtr<WCHAR> path;
                Assert::AreEqual(S_OK, item->GetPath(&path), test.id);
                Assert::AreEqual(L"C:\\fixtures\\archive.zip", static_cast<PCWSTR>(path), test.id);
                bool folder = true;
                Assert::AreEqual(S_OK, item->GetIsFolder(&folder), test.id);
                Assert::IsFalse(folder, test.id);
                Assert::AreEqual(S_OK, item->PutNewName(L"done.zip"), test.id);
                Assert::AreEqual(S_OK, item->PutSelected(true), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename), test.id);
                Assert::AreEqual(S_OK, item->PutDepth(0), test.id);

                AssertDecision(item, 0, test.allowed, true, true, test.id);

                CComHeapPtr<WCHAR> candidate;
                Assert::AreEqual(S_OK, item->GetNewName(&candidate), test.id);
                Assert::AreEqual(L"done.zip", static_cast<PCWSTR>(candidate), test.id);
                Status status = Status::Init;
                Assert::AreEqual(S_OK, item->GetStatus(&status), test.id);
                Assert::AreEqual(static_cast<int>(Status::ShouldRename), static_cast<int>(status), test.id);
                bool selected = false;
                Assert::AreEqual(S_OK, item->GetSelected(&selected), test.id);
                Assert::IsTrue(selected, test.id);
                folder = true;
                Assert::AreEqual(S_OK, item->GetIsFolder(&folder), test.id);
                Assert::IsFalse(folder, test.id);
                assertRequests();
            }
        }

        TEST_METHOD (SuppliedShellAttributesClassifyFoldersAndStreamsForExclusion)
        {
            struct ShellCase
            {
                PCWSTR id;
                SFGAOF attributes;
                bool folder;
                bool eligible[3];
                bool visible[3];
            };
            const ShellCase cases[] = {
                { L"folder-control", SFGAO_FOLDER | SFGAO_CANRENAME, true, { true, false, true }, { true, false, true } },
                { L"stream-overrides-folder", SFGAO_FOLDER | SFGAO_STREAM | SFGAO_CANRENAME, false, { true, true, false }, { true, true, false } },
            };
            const DWORD flags[] = { 0, ExcludeFolders, ExcludeFiles };
            for (const auto& test : cases)
            {
                CComPtr<RecordingShellItem> shell;
                shell.Attach(new RecordingShellItem(test.attributes));
                auto recording = shell.p;
                CComPtr<IPowerRenameItem> item;
                Assert::AreEqual(S_OK, CPowerRenameItem::s_CreateInstance(shell, IID_PPV_ARGS(&item)), test.id);
                Assert::IsNotNull(item.p, test.id);
                const auto assertRequests = [&]() {
                    Assert::AreEqual(1, recording->displayNameCalls, test.id);
                    Assert::AreEqual(static_cast<int>(SIGDN_FILESYSPATH), static_cast<int>(recording->requestedName), test.id);
                    Assert::AreEqual(1, recording->attributeCalls, test.id);
                    Assert::AreEqual(static_cast<SFGAOF>(SFGAO_STREAM | SFGAO_FOLDER | SFGAO_CANRENAME), recording->requestedMask, test.id);
                    Assert::AreEqual(0, recording->unexpectedCalls, test.id);
                };
                assertRequests();

                CComHeapPtr<WCHAR> original;
                Assert::AreEqual(S_OK, item->GetOriginalName(&original), test.id);
                Assert::AreEqual(L"archive.zip", static_cast<PCWSTR>(original), test.id);
                CComHeapPtr<WCHAR> path;
                Assert::AreEqual(S_OK, item->GetPath(&path), test.id);
                Assert::AreEqual(L"C:\\fixtures\\archive.zip", static_cast<PCWSTR>(path), test.id);
                bool folder = !test.folder;
                Assert::AreEqual(S_OK, item->GetIsFolder(&folder), test.id);
                Assert::AreEqual(test.folder, folder, test.id);
                Assert::AreEqual(S_OK, item->PutNewName(L"done.zip"), test.id);
                Assert::AreEqual(S_OK, item->PutSelected(true), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename), test.id);
                Assert::AreEqual(S_OK, item->PutDepth(0), test.id);
                for (size_t i = 0; i < ARRAYSIZE(flags); ++i)
                {
                    bool eligible = !test.eligible[i];
                    Assert::AreEqual(S_OK, item->ShouldRenameItem(flags[i], &eligible), test.id);
                    Assert::AreEqual(test.eligible[i], eligible, test.id);
                    bool visible = !test.visible[i];
                    Assert::AreEqual(S_OK, item->IsItemVisible(PowerRenameFilters::FlagsApplicable, flags[i], &visible), test.id);
                    Assert::AreEqual(test.visible[i], visible, test.id);
                }
                assertRequests();
            }
        }

        TEST_METHOD (GetTimeReturnsCachedTimestampForCreationDefaultAndSourcePrecedence)
        {
            struct CachedTimeCase
            {
                PCWSTR id;
                DWORD flags;
                PowerRenameFlags source;
            };
            const CachedTimeCase cases[] = {
                { L"ITEM-CP1.02/default-creation", 0, CreationTime },
                { L"ITEM-CP1.02/creation", CreationTime, CreationTime },
                { L"ITEM-CP1.02/unrelated-flags", CaseSensitive | MetadataSourceXMP, CreationTime },
                { L"ITEM-CP1.02/access", AccessTime, AccessTime },
                { L"ITEM-CP1.02/creation-access", CreationTime | AccessTime, AccessTime },
                { L"ITEM-CP1.02/modification", ModificationTime, ModificationTime },
                { L"ITEM-CP1.02/creation-modification", CreationTime | ModificationTime, ModificationTime },
                { L"ITEM-CP1.02/access-modification", AccessTime | ModificationTime, ModificationTime },
                { L"ITEM-CP1.02/all-sources", CreationTime | AccessTime | ModificationTime, ModificationTime },
            };
            const SYSTEMTIME expected = { 2011, 8, 4, 25, 14, 37, 52, 123 };
            for (const auto& test : cases)
            {
                CachedFileTimeItem item(test.source, expected);
                SYSTEMTIME actual{};
                Assert::AreEqual(S_OK, item.GetTime(test.flags, &actual), test.id);
                Assert::AreEqual(expected.wYear, actual.wYear, test.id);
                Assert::AreEqual(expected.wMonth, actual.wMonth, test.id);
                Assert::AreEqual(expected.wDayOfWeek, actual.wDayOfWeek, test.id);
                Assert::AreEqual(expected.wDay, actual.wDay, test.id);
                Assert::AreEqual(expected.wHour, actual.wHour, test.id);
                Assert::AreEqual(expected.wMinute, actual.wMinute, test.id);
                Assert::AreEqual(expected.wSecond, actual.wSecond, test.id);
                Assert::AreEqual(expected.wMilliseconds, actual.wMilliseconds, test.id);

                actual = { 2024, 1, 1, 1, 1, 1, 1, 1 };
                Assert::AreEqual(S_OK, item.GetTime(test.flags, &actual), test.id);
                Assert::AreEqual(expected.wYear, actual.wYear, test.id);
                Assert::AreEqual(expected.wMonth, actual.wMonth, test.id);
                Assert::AreEqual(expected.wDayOfWeek, actual.wDayOfWeek, test.id);
                Assert::AreEqual(expected.wDay, actual.wDay, test.id);
                Assert::AreEqual(expected.wHour, actual.wHour, test.id);
                Assert::AreEqual(expected.wMinute, actual.wMinute, test.id);
                Assert::AreEqual(expected.wSecond, actual.wSecond, test.id);
                Assert::AreEqual(expected.wMilliseconds, actual.wMilliseconds, test.id);
            }
        }

        TEST_METHOD (RealItemRenamePermissionControlsEligibilityAndRenameVisibility)
        {
            struct PermissionCase
            {
                PCWSTR id;
                bool canRename;
                bool eligible;
            };
            const PermissionCase cases[] = {
                { L"ITEM-CP1.13/permission-allowed", true, true },
                { L"ITEM-CP1.13/permission-denied", false, false },
            };
            for (const auto& test : cases)
            {
                CComPtr<IPowerRenameItem> item;
                item.Attach(new RenamePermissionItem(test.canRename));
                Assert::AreEqual(S_OK, item->PutOriginalName(L"report.txt"), test.id);
                Assert::AreEqual(S_OK, item->PutNewName(L"done.txt"), test.id);
                Assert::AreEqual(S_OK, item->PutSelected(true), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename), test.id);

                AssertDecision(item, 0, test.eligible, true, true, test.id);
                AssertItem(item, 0, L"done.txt", Status::ShouldRename, test.eligible, test.id);
            }
        }

        TEST_METHOD (RealItemCandidateStatusAndSelectionTransitions)
        {
            struct Transition
            {
                PCWSTR id;
                PCWSTR candidate;
                Status status;
                bool selected;
                bool eligible;
            };
            const Transition transitions[] = {
                { L"ITEM-V1-01/init-stale", L"done.txt", Status::Init, true, false },
                { L"ITEM-V1-02/ready", L"done.txt", Status::ShouldRename, true, true },
                { L"ITEM-V1-03/deselected", L"done.txt", Status::ShouldRename, false, false },
                { L"ITEM-V1-04/reselected", L"done.txt", Status::ShouldRename, true, true },
                { L"ITEM-V1-05/too-long", L"done.txt", Status::ItemNameTooLong, true, false },
                { L"ITEM-V1-06/invalid", L"done.txt", Status::ItemNameInvalidChar, true, false },
                { L"ITEM-V1-07/collision", L"done.txt", Status::ItemNameAlreadyExists, true, false },
                { L"ITEM-V1-08/recovered", L"done.txt", Status::ShouldRename, true, true },
                { L"ITEM-V1-09/identity", L"report.txt", Status::ShouldRename, true, false },
                { L"ITEM-V1-10/empty", L"", Status::ShouldRename, true, false },
                { L"ITEM-V1-11/no-candidate", nullptr, Status::ShouldRename, true, false },
                { L"ITEM-V1-12/unmatched-unselected", nullptr, Status::ShouldRename, false, false },
            };
            auto item = MakeRealItem(L"report.txt");
            for (const auto& test : transitions)
            {
                Assert::AreEqual(S_OK, item->PutNewName(test.candidate), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(test.status), test.id);
                Assert::AreEqual(S_OK, item->PutSelected(test.selected), test.id);
                AssertDecision(item, 0, test.eligible, true, test.selected, test.id);
            }
        }

        TEST_METHOD (RealItemFileExclusionAndDepthFilters)
        {
            struct Gate
            {
                PCWSTR id;
                int depth;
                DWORD flags;
                bool allowed;
            };
            const Gate gates[] = {
                { L"ITEM-V1-13/root", 0, 0, true },
                { L"ITEM-V1-14/exclude-files", 0, ExcludeFiles, false },
                { L"ITEM-V1-15/exclude-folders", 0, ExcludeFolders, true },
                { L"ITEM-V1-16/root-not-subfolder", 0, ExcludeSubfolders, true },
                { L"ITEM-V1-17/file-and-folder", 0, ExcludeFiles | ExcludeFolders, false },
                { L"ITEM-V1-18/file-and-subfolder", 0, ExcludeFiles | ExcludeSubfolders, false },
                { L"ITEM-V1-19/folder-and-subfolder-root", 0, ExcludeFolders | ExcludeSubfolders, true },
                { L"ITEM-V1-20/all-excludes", 0, ExcludeFiles | ExcludeFolders | ExcludeSubfolders, false },
                { L"ITEM-V1-21/nested-allowed", 1, 0, true },
                { L"ITEM-V1-22/nested-excluded", 1, ExcludeSubfolders, false },
                { L"ITEM-V1-23/deep-excluded", 3, ExcludeFolders | ExcludeSubfolders, false },
                { L"ITEM-V1-24/nested-file-unaffected-by-folder", 1, ExcludeFolders, true },
                { L"ITEM-V1-25/depth-restored", 0, ExcludeSubfolders, true },
            };
            auto item = MakeRealItem(L"report.txt");
            Assert::AreEqual(S_OK, item->PutNewName(L"done.txt"));
            Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename));
            for (const auto& test : gates)
            {
                Assert::AreEqual(S_OK, item->PutDepth(test.depth), test.id);
                AssertDecision(item, test.flags, test.allowed, test.allowed, true, test.id);
            }
        }

        TEST_METHOD (RealItemThreeRowVisibilityPreservesIdentityAndOrder)
        {
            const PCWSTR originals[] = { L"match1.txt", L"match2.txt", L"keepme.txt" };
            const PCWSTR candidates[] = { L"renamed1.txt", L"renamed2.txt", nullptr };
            std::vector<CComPtr<IPowerRenameItem>> items;
            for (size_t i = 0; i < ARRAYSIZE(originals); ++i)
            {
                auto item = MakeRealItem(originals[i]);
                Assert::AreEqual(S_OK, item->PutNewName(candidates[i]));
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename));
                items.push_back(item);
            }
            struct View
            {
                PCWSTR id;
                DWORD filter;
                std::vector<std::wstring> expected;
            };
            const View views[] = {
                { L"ITEM-V1-26/show-all", PowerRenameFilters::None, { L"match1.txt", L"match2.txt", L"keepme.txt" } },
                { L"ITEM-V1-27/rename-only", PowerRenameFilters::ShouldRename, { L"match1.txt", L"match2.txt" } },
                { L"ITEM-V1-28/show-all-again", PowerRenameFilters::None, { L"match1.txt", L"match2.txt", L"keepme.txt" } },
            };
            for (const auto& view : views)
            {
                std::vector<std::wstring> visible;
                for (const auto& item : items)
                {
                    bool show = false;
                    Assert::AreEqual(S_OK, item->IsItemVisible(view.filter, 0, &show), view.id);
                    if (show)
                    {
                        PWSTR original = nullptr;
                        Assert::AreEqual(S_OK, item->GetOriginalName(&original), view.id);
                        const std::wstring identity = original ? original : L"";
                        CoTaskMemFree(original);
                        visible.push_back(identity);
                    }
                }
                Assert::IsTrue(view.expected == visible, view.id);
            }
        }

        TEST_METHOD (RealItemResetClearsCandidateAndRestoresEligibilityAfterReplan)
        {
            auto item = MakeRealItem(L"report.txt");
            Assert::AreEqual(S_OK, item->PutNewName(L"done.txt"));
            Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename));
            AssertDecision(item, 0, true, true, true, L"ITEM-V1-29/before-reset");
            Assert::AreEqual(S_OK, item->Reset());
            PWSTR candidate = nullptr;
            Assert::AreEqual(S_OK, item->GetNewName(&candidate));
            const bool cleared = candidate == nullptr;
            CoTaskMemFree(candidate);
            Assert::IsTrue(cleared, L"ITEM-V1-30/reset-clears-candidate");
            AssertDecision(item, 0, false, true, true, L"ITEM-V1-30/after-reset");
            Assert::AreEqual(S_OK, item->PutNewName(L"replanned.txt"));
            AssertDecision(item, 0, true, true, true, L"ITEM-V1-31/replanned");
        }
    };

    TEST_CLASS (PlanningTests)
    {
    public:
#if defined(POWERRENAME_EN_US_CREATION_PREVIEW_TESTS)
        TEST_METHOD (CachedCreationTimePreviewReplacesStaleCandidatesOnBothEngines)
        {
            wchar_t userLocale[LOCALE_NAME_MAX_LENGTH]{};
            Assert::IsTrue(GetUserDefaultLocaleName(userLocale, ARRAYSIZE(userLocale)) > 0);
            Assert::AreEqual(L"en-US", static_cast<PCWSTR>(userLocale), L"This opt-in English preview test requires an existing en-US user locale.");

            const std::locale originalLocale;
            const char* cLocale = std::setlocale(LC_ALL, nullptr);
            Assert::IsNotNull(cLocale);
            const std::string originalCLocale(cLocale);
            {
                struct RestoreLocale
                {
                    std::locale saved;
                    ~RestoreLocale()
                    {
                        std::locale::global(saved);
                    }
                } restoreLocale;

                struct CreationPreviewCase
                {
                    PCWSTR id;
                    SYSTEMTIME creationTime;
                    PCWSTR expected;
                };
                const CreationPreviewCase cases[] = {
                    { L"L408.02/July", { 2026, 7, 4, 2, 11, 54, 54, 123 }, L"2026_July_02__11-54-54.txt" },
                    { L"L408.02/supplemental-March", { 2025, 3, 2, 4, 5, 6, 7, 456 }, L"2025_March_04__05-06-07.txt" },
                };
                for (const bool useBoost : { false, true })
                {
                    auto engine = MakeEngine(useBoost, UseRegularExpressions, L".*\\.txt$", L"$YYYY_$MMMM_$DD__$hh-$mm-$ss.txt");
                    for (const auto& test : cases)
                    {
                        const std::wstring context = std::wstring(test.id) + (useBoost ? L"/Boost" : L"/std");
                        CComPtr<IPowerRenameItem> item;
                        Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(L"C:\\fixtures\\orig.txt", L"orig.txt", 0, false, test.creationTime, &item), context.c_str());
                        Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate.txt"), context.c_str());
                        unsigned long index = 0;
                        Assert::IsTrue(DoRename(engine, index, item), context.c_str());
                        Assert::AreEqual(1UL, index, context.c_str());
                        AssertItem(item, UseRegularExpressions, test.expected, Status::ShouldRename, true, context.c_str());
                        const std::wstring verified = context + L": verified preview=" + test.expected + L"; planned=true; status=ShouldRename; eligible=true; index=1";
                        Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(verified.c_str());
                    }
                }
            }
            Assert::IsTrue(std::locale() == originalLocale, L"Restore the worker's C++ locale.");
            Assert::AreEqual(originalCLocale.c_str(), std::setlocale(LC_ALL, nullptr), L"Restore the worker's C locale.");
        }

        TEST_METHOD (DoRenameClearsFileTimeBeforeNextLiteralReplace)
        {
            wchar_t userLocale[LOCALE_NAME_MAX_LENGTH]{};
            Assert::IsTrue(GetUserDefaultLocaleName(userLocale, ARRAYSIZE(userLocale)) > 0);
            Assert::AreEqual(L"en-US", static_cast<PCWSTR>(userLocale), L"This opt-in English preview test requires an existing en-US user locale.");

            const std::locale originalLocale;
            const char* cLocale = std::setlocale(LC_ALL, nullptr);
            Assert::IsNotNull(cLocale);
            const std::string originalCLocale(cLocale);
            {
                struct RestoreLocale
                {
                    std::locale saved;
                    ~RestoreLocale()
                    {
                        std::locale::global(saved);
                    }
                } restoreLocale;

                const SYSTEMTIME julyCreationTime{ 2026, 7, 4, 2, 11, 54, 54, 123 };
                for (const bool useBoost : { false, true })
                {
                    const PCWSTR context = useBoost ? L"L408.02/reset/Boost" : L"L408.02/reset/std";
                    auto engine = MakeEngine(useBoost, 0, L"orig.txt", L"$YYYY_$MMMM_$DD__$hh-$mm-$ss.txt");
                    Assert::AreEqual(S_OK, engine->PutFileTime(julyCreationTime), context);
                    CComHeapPtr<wchar_t> activeName;
                    unsigned long activeIndex = 0;
                    Assert::AreEqual(S_OK, engine->Replace(L"orig.txt", &activeName, activeIndex), context);
                    Assert::AreEqual(L"2026_July_02__11-54-54.txt", static_cast<PCWSTR>(activeName), context);
                    Assert::AreEqual(1UL, activeIndex, context);

                    CComPtr<IPowerRenameItem> item;
                    Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(L"C:\\fixtures\\orig.txt", L"orig.txt", 0, false, julyCreationTime, &item), context);
                    unsigned long callerIndex = 0;
                    const bool planned = DoRename(engine, callerIndex, item);
                    CComHeapPtr<wchar_t> postCallerName;
                    unsigned long postCallerIndex = 0;
                    const HRESULT postCallerResult = engine->Replace(L"orig.txt", &postCallerName, postCallerIndex);

                    Assert::IsTrue(planned, context);
                    Assert::AreEqual(1UL, callerIndex, context);
                    AssertItem(item, 0, L"2026_July_02__11-54-54.txt", Status::ShouldRename, true, context);
                    Assert::AreEqual(S_OK, postCallerResult, context);
                    Assert::AreEqual(L"$YYYY_$MMMM_$DD__$hh-$mm-$ss.txt", static_cast<PCWSTR>(postCallerName), context);
                    Assert::AreEqual(1UL, postCallerIndex, context);
                    const std::wstring verified = std::wstring(context) + L": active=" + static_cast<PCWSTR>(activeName) + L"; caller=July/planned/ShouldRename/eligible/index1; next=" + static_cast<PCWSTR>(postCallerName) + L"; hr=S_OK; index=1";
                    Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(verified.c_str());
                }
            }
            Assert::IsTrue(std::locale() == originalLocale, L"Restore the worker's C++ locale.");
            Assert::AreEqual(originalCLocale.c_str(), std::setlocale(LC_ALL, nullptr), L"Restore the worker's C locale.");
        }
#endif

        TEST_METHOD (FilenameOnlyDateAndEnumerationPreview)
        {
            const DWORD flags = UseRegularExpressions | EnumerateItems | NameOnly;
            const struct
            {
                PCWSTR original;
                SYSTEMTIME time;
                PCWSTR expected;
            } cases[] = {
                { L"first.JPG", { 2026, 12, 0, 15, 11, 0, 0, 0 }, L"2026-12-15_000.JPG" },
                { L"second.jpg", { 2025, 1, 0, 2, 11, 0, 0, 0 }, L"2025-01-02_001.jpg" },
            };
            for (const bool useBoost : { false, true })
            {
                auto engine = MakeEngine(useBoost, flags, L"^.*$", L"$YYYY-$MM-$DD_${padding=3}");
                unsigned long index = 0;
                for (const auto& test : cases)
                {
                    CComPtr<IPowerRenameItem> item;
                    Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(L"C:\\fixtures\\image.jpg", test.original, 0, false, test.time, &item));
                    Assert::IsTrue(DoRename(engine, index, item), test.original);
                    AssertItem(item, flags, test.expected, Status::ShouldRename, true, test.original);
                }
                Assert::AreEqual(2UL, index);
            }
        }

        TEST_METHOD (TokenDetectionUsesOriginalReplacementExpression)
        {
            using PowerRenameLib::MetadataType;
            Assert::IsFalse(isFileTimeUsed(L"$DATE_TAKEN_YYYY", EnumerateItems));
            Assert::IsFalse(isFileTimeUsed(L"$HEIGHT", EnumerateItems));
            Assert::IsFalse(isFileTimeUsed(L"${foo$YYYY}", EnumerateItems));
            Assert::IsFalse(isFileTimeUsed(L"${start=1${$YYYY}}", EnumerateItems));
            Assert::IsTrue(isFileTimeUsed(L"${start=1${$YYYY", EnumerateItems));
            Assert::IsTrue(isFileTimeUsed(L"${open_${}_$YYYY", EnumerateItems));
            Assert::IsFalse(isFileTimeUsed(L"$$YYYY", EnumerateItems));
            Assert::IsTrue(isFileTimeUsed(L"$$$YYYY", EnumerateItems));
            Assert::IsTrue(isFileTimeUsed(L"$Y${}YYY", EnumerateItems));
            Assert::IsTrue(isFileTimeUsed(L"$YYYY-$MM-$DD_${padding=3}", EnumerateItems));

            Assert::IsFalse(isMetadataUsed(L"$CAMERA_${}MAKE", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsFalse(isMetadataUsed(L"${$CAMERA_MAKE}", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsFalse(isMetadataUsed(L"${start=1${$CAMERA_MAKE}}", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsTrue(isMetadataUsed(L"${open_${}_$CAMERA_MAKE", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsFalse(isMetadataUsed(L"$$CAMERA_MAKE", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsTrue(isMetadataUsed(L"$$$CAMERA_MAKE", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsTrue(isMetadataUsed(L"$CAMERA_MAKE_${}", MetadataType::EXIF, L"photo.jpg", false, EnumerateItems));
            Assert::IsTrue(isMetadataUsed(L"${$CAMERA_MAKE}", MetadataType::EXIF, L"photo.jpg", false, 0));
        }

        TEST_METHOD (MixedExifAndXmpTokensExpandOnlyActiveSource)
        {
            using PowerRenameLib::MetadataType;
            const PowerRenameLib::MetadataPatternMap exifPatterns{ { L"CAMERA_MAKE", L"Canon" } };
            const PowerRenameLib::MetadataPatternMap xmpPatterns{ { L"TITLE", L"Sunset" } };

            auto xmpEngine = MakeEngine(false, MetadataSourceXMP, L"photo", L"$TITLE_$CAMERA_MAKE");
            Assert::AreEqual(S_OK, xmpEngine->PutMetadataPatterns(xmpPatterns));
            Assert::IsTrue(isMetadataUsed(L"$TITLE_$CAMERA_MAKE", MetadataType::XMP, L"photo.jpg", false, MetadataSourceXMP));
            Assert::IsFalse(isMetadataUsed(L"$CAMERA_MAKE", MetadataType::XMP, L"photo.jpg", false, MetadataSourceXMP));
            unsigned long index = 0;
            CComHeapPtr<wchar_t> xmpResult;
            Assert::AreEqual(S_OK, xmpEngine->Replace(L"photo.jpg", &xmpResult, index));
            Assert::AreEqual(L"Sunset_$CAMERA_MAKE.jpg", static_cast<PCWSTR>(xmpResult));

            auto exifEngine = MakeEngine(false, MetadataSourceEXIF, L"photo", L"$TITLE_$CAMERA_MAKE");
            Assert::AreEqual(S_OK, exifEngine->PutMetadataPatterns(exifPatterns));
            Assert::IsTrue(isMetadataUsed(L"$TITLE_$CAMERA_MAKE", MetadataType::EXIF, L"photo.jpg", false, MetadataSourceEXIF));
            Assert::IsFalse(isMetadataUsed(L"$TITLE", MetadataType::EXIF, L"photo.jpg", false, MetadataSourceEXIF));
            CComHeapPtr<wchar_t> exifResult;
            Assert::AreEqual(S_OK, exifEngine->Replace(L"photo.jpg", &exifResult, index));
            Assert::AreEqual(L"$TITLE_Canon.jpg", static_cast<PCWSTR>(exifResult));
        }

        TEST_METHOD (AdvancedEnumerationPreviewRetainsIndexAcrossNoMatch)
        {
            struct EnumerationPreviewCase
            {
                PCWSTR id;
                PCWSTR original;
                PCWSTR candidate;
                bool planned;
                bool eligible;
                unsigned long expectedIndex;
            };
            const EnumerationPreviewCase cases[] = {
                { L"L402.01/caller", L"file1", L"item_0010", true, true, 1 },
                { L"L402.02/caller", L"file2", L"item_0012", true, true, 2 },
                { L"L402/control/keepme", L"keepme", nullptr, false, false, 2 },
                { L"L402.03/caller", L"file3", L"item_0014", true, true, 3 },
                { L"L402.04/caller", L"file4", L"item_0016", true, true, 4 },
                { L"L402.05/caller", L"file5", L"item_0018", true, true, 5 },
            };
            const DWORD flags = UseRegularExpressions | EnumerateItems;
            for (const bool useBoost : { false, true })
            {
                auto engine = MakeEngine(useBoost, flags, L"^file[1-5]$", L"item_${start=10,increment=2,padding=4}");
                unsigned long index = 0;
                for (const auto& test : cases)
                {
                    const std::wstring context = std::wstring(test.id) + (useBoost ? L"/Boost" : L"/std");
                    auto item = MakeItem(test.original);
                    Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"), context.c_str());
                    Assert::AreEqual(test.planned, DoRename(engine, index, item), context.c_str());
                    Assert::AreEqual(test.expectedIndex, index, context.c_str());
                    AssertItem(item, flags, test.candidate, Status::ShouldRename, test.eligible, context.c_str());
                    const std::wstring verified = context + L": original=" + test.original + L"; candidate=" + (test.candidate ? test.candidate : L"<null>") +
                                                  L"; planned=" + (test.planned ? L"true" : L"false") + L"; index=" + std::to_wstring(index) +
                                                  L"; status=ShouldRename; eligible=" + (test.eligible ? L"true" : L"false");
                    Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(verified.c_str());
                }
            }
        }

        TEST_METHOD (BoostLookbehindPreviewClearsStaleCandidateWhenUnchanged)
        {
            struct LookbehindPreviewCase
            {
                PCWSTR id;
                PCWSTR original;
                PCWSTR candidate;
                bool planned;
                bool eligible;
                unsigned long index;
            };
            const LookbehindPreviewCase cases[] = {
                { L"L409.02/caller/test.txt", L"test.txt", L"tX.txt", true, true, 1 },
                { L"L409.03/caller/nest.txt", L"nest.txt", nullptr, false, false, 0 },
            };
            auto engine = MakeEngine(true, UseRegularExpressions, L"(?<=t)est", L"X");
            for (const auto& test : cases)
            {
                auto item = MakeItem(test.original);
                Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"), test.id);
                unsigned long index = 0;
                Assert::AreEqual(test.planned, DoRename(engine, index, item), test.id);
                Assert::AreEqual(test.index, index, test.id);
                AssertItem(item, UseRegularExpressions, test.candidate, Status::ShouldRename, test.eligible, test.id);
                const std::wstring verified = std::wstring(test.id) + L": candidate=" + (test.candidate ? test.candidate : L"<null>") +
                                              L"; planned=" + (test.planned ? L"true" : L"false") + L"; index=" + std::to_wstring(index) +
                                              L"; status=ShouldRename; eligible=" + (test.eligible ? L"true" : L"false");
                Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(verified.c_str());
            }
        }

        TEST_METHOD (RegexDisabledLiteralDollarReplacesStaleCandidate)
        {
            for (const bool useBoost : { false, true })
            {
                const PCWSTR context = useBoost ? L"L407.04/caller/Boost" : L"L407.04/caller/std";
                auto engine = MakeEngine(useBoost, 0, L"IMG_001", L"$1");
                auto item = MakeItem(L"IMG_001.png");
                Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"), context);
                unsigned long index = 0;
                Assert::IsTrue(DoRename(engine, index, item), context);
                Assert::AreEqual(1UL, index, context);
                AssertItem(item, 0, L"$1.png", Status::ShouldRename, true, context);
                const std::wstring verified = std::wstring(context) + L": candidate=$1.png; planned=true; index=1; status=ShouldRename; eligible=true";
                Microsoft::VisualStudio::CppUnitTestFramework::Logger::WriteMessage(verified.c_str());
            }
        }

        TEST_METHOD (TrimmedFileNameRemovesWhitespaceAndTrailingDotsButKeepsLeadingDot)
        {
            struct TrimCase
            {
                PCWSTR id;
                PCWSTR source;
                PCWSTR expected;
            };
            const TrimCase cases[] = {
                { L"CP2.01/whitespace-and-trailing-dots", L"\t  report.txt...  ", L"report.txt" },
                { L"CP2.01/retained-leading-dot", L" .report.txt ", L".report.txt" },
            };
            for (const auto& test : cases)
            {
                wchar_t result[MAX_PATH] = {};
                Assert::AreEqual(S_OK, GetTrimmedFileName(result, ARRAYSIZE(result), test.source), test.id);
                Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.id);
            }
        }

        TEST_METHOD (TrimmedReplacementReplacesStaleCandidateBeforeValidation)
        {
            for (const bool useBoost : { false, true })
            {
                const PCWSTR context = useBoost ? L"CP2.01/prevalidation/Boost" : L"CP2.01/prevalidation/std";
                auto engine = MakeEngine(useBoost, 0, L"aaa.txt", L"  done.txt...  ");
                auto item = MakeItem(L"aaa.txt");
                Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"), context);
                unsigned long index = 0;
                Assert::IsTrue(DoRename(engine, index, item), context);
                Assert::AreEqual(1UL, index, context);
                AssertItem(item, 0, L"done.txt", Status::ShouldRename, true, context);
            }
        }

        TEST_METHOD (ScopeCaseAndNoMatchTuples)
        {
            const PlanningCase cases[] = {
                { L"PLAN-02/full", L"aaa.aaa", false, MatchAllOccurrences, L"aaa", L"zzz", L"zzz.zzz", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/name", L"aaa.aaa", false, NameOnly | MatchAllOccurrences, L"aaa", L"zzz", L"zzz.aaa", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/extension", L"aaa.aaa", false, ExtensionOnly | MatchAllOccurrences, L"aaa", L"zzz", L"aaa.zzz", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/extensionless-name", L"report", false, NameOnly, L"report", L"done", L"done", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/extensionless-extension", L"report", false, ExtensionOnly, L"report", L"done", nullptr, Status::ShouldRename, false, false, 0 },
                { L"PLAN-02/dotted-folder-name", L"aaa.aaa", true, NameOnly | MatchAllOccurrences, L"aaa", L"zzz", L"zzz.zzz", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/dotted-folder-extension", L"aaa.aaa", true, ExtensionOnly, L"aaa", L"zzz", nullptr, Status::Init, false, false, 0 },
                { L"PLAN-02/multiple-dot-name", L"aaa.aaa.txt", false, NameOnly | MatchAllOccurrences, L"aaa", L"zzz", L"zzz.zzz.txt", Status::ShouldRename, true, true, 1 },
                { L"PLAN-02/multiple-dot-extension", L"aaa.aaa.txt", false, ExtensionOnly, L"txt", L"log", L"aaa.aaa.log", Status::ShouldRename, true, true, 1 },
                { L"PLAN-03/upper", L"Hi World.txt", false, Uppercase, L"Hi World", L"Hi World", L"HI WORLD.TXT", Status::ShouldRename, true, true, 1 },
                { L"PLAN-03/lower", L"Hi World.txt", false, Lowercase, L"Hi World", L"Hi World", L"hi world.txt", Status::ShouldRename, true, true, 1 },
                { L"PLAN-03/title-identity", L"Hi World.txt", false, Titlecase, L"Hi World", L"Hi World", nullptr, Status::ShouldRename, false, false, 1 },
                { L"PLAN-03/title-changed", L"hI wORLD.txt", false, Titlecase, L"hI wORLD", L"Hi World", L"Hi World.txt", Status::ShouldRename, true, true, 1 },
                { L"PLAN-04/sensitive-no-match", L"MixedCase.txt", false, CaseSensitive, L"mixed", L"XXX", nullptr, Status::ShouldRename, false, false, 0 },
                { L"PLAN-04/insensitive-match", L"MixedCase.txt", false, 0, L"mixed", L"XXX", L"XXXCase.txt", Status::ShouldRename, true, true, 1 },
            };

            // These literal fixtures have the same contract on both engines, not regex-dialect equivalence.
            for (const bool useBoost : { false, true })
            {
                for (const auto& test : cases)
                {
                    const std::wstring context = std::wstring(test.id) + (useBoost ? L"/Boost" : L"/std");
                    auto engine = MakeEngine(useBoost, test.flags, test.search, test.replacement);
                    auto item = MakeItem(test.original, test.folder);
                    unsigned long index = 0;
                    Assert::AreEqual(test.planned, DoRename(engine, index, item), context.c_str());
                    Assert::AreEqual(test.index, index, context.c_str());
                    AssertItem(item, test.flags, test.candidate, test.status, test.eligible, context.c_str());
                }
            }
        }

        TEST_METHOD (EmptySearchCaseFallbackReplacesStaleCandidateWithoutConsumingIndex)
        {
            // GetTransformedFileName changes the process-global C++ locale.
            struct RestoreLocale
            {
                std::locale saved;
                ~RestoreLocale()
                {
                    std::locale::global(saved);
                }
            } restoreLocale;

            const PlanningCase cases[] = {
                { L"PLAN-S1/capitalized", L"wAR aND pEACE.TxT", false, Capitalized, L"", L"", L"War And Peace.TxT", Status::ShouldRename, true, true, 0 },
                { L"PLAN-S1/titlecase", L"wAR aND pEACE.TxT", false, Titlecase, L"", L"", L"War and Peace.TxT", Status::ShouldRename, true, true, 0 },
                { L"PLAN-S1/capitalized-name", L"wAR aND pEACE.TxT", false, Capitalized | NameOnly, L"", L"", L"War And Peace.TxT", Status::ShouldRename, true, true, 0 },
                { L"PLAN-S1/capitalized-extension-identity", L"wAR aND pEACE.TxT", false, Capitalized | ExtensionOnly, L"", L"", nullptr, Status::ShouldRename, false, false, 0 },
            };
            for (const bool useBoost : { false, true })
            {
                for (const auto& test : cases)
                {
                    const std::wstring context = std::wstring(test.id) + (useBoost ? L"/Boost" : L"/std");
                    auto engine = MakeEngine(useBoost, test.flags, test.search, test.replacement);
                    auto item = MakeItem(test.original, test.folder);
                    Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"), context.c_str());
                    unsigned long index = 0;
                    Assert::AreEqual(test.planned, DoRename(engine, index, item), context.c_str());
                    Assert::AreEqual(test.index, index, context.c_str());
                    AssertItem(item, test.flags, test.candidate, test.status, test.eligible, context.c_str());
                }
            }
        }

        TEST_METHOD (FolderPathLengthBoundaryRetainsRejectedCandidate)
        {
            struct FolderPathCase
            {
                PCWSTR id;
                size_t originalPathLength;
                Status status;
                bool planned;
                bool eligible;
            };
            const FolderPathCase cases[] = {
                { L"PLAN-S5/folder-result-247", 246, Status::ShouldRename, true, true },
                { L"PLAN-S5/folder-result-248", 247, Status::ItemNameTooLong, false, false },
            };
            for (const bool useBoost : { false, true })
            {
                for (const auto& test : cases)
                {
                    const std::wstring context = std::wstring(test.id) + (useBoost ? L"/Boost" : L"/std");
                    // Lengths exclude the terminator, matching DoRename's lstrlen comparison.
                    const std::wstring path = std::wstring(L"C:\\") +
                                              std::wstring(test.originalPathLength - 7, L'd') + L"\\aaa";
                    auto engine = MakeEngine(useBoost, 0, L"aaa", L"bbbb");
                    auto item = MakeItem(L"aaa", true, 0, path.c_str());
                    unsigned long index = 0;
                    Assert::AreEqual(test.planned, DoRename(engine, index, item), context.c_str());
                    Assert::AreEqual(1UL, index, context.c_str());
                    AssertItem(item, 0, L"bbbb", test.status, test.eligible, context.c_str());
                }
            }
        }

        TEST_METHOD (FolderFlagsApplicableUsesFolderAndDepthExclusions)
        {
            struct FolderGate
            {
                PCWSTR id;
                UINT depth;
                DWORD flags;
                bool applicable;
                bool eligible;
            };
            const FolderGate cases[] = {
                { L"PLAN-S5/root", 0, 0, true, true },
                { L"PLAN-S5/root-exclude-folders", 0, ExcludeFolders, false, false },
                { L"PLAN-S5/root-exclude-files", 0, ExcludeFiles, true, true },
                { L"PLAN-S5/root-exclude-subfolders", 0, ExcludeSubfolders, true, true },
                { L"PLAN-S5/nested-allowed", 1, 0, true, true },
                { L"PLAN-S5/nested-excluded", 1, ExcludeSubfolders, false, false },
            };
            for (const auto& test : cases)
            {
                auto item = MakeItem(L"aaa", true, test.depth);
                Assert::AreEqual(S_OK, item->PutNewName(L"bbbb"), test.id);
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename), test.id);
                bool visible = !test.applicable;
                Assert::AreEqual(S_OK, item->IsItemVisible(PowerRenameFilters::FlagsApplicable, test.flags, &visible), test.id);
                Assert::AreEqual(test.applicable, visible, test.id);
                AssertItem(item, test.flags, L"bbbb", Status::ShouldRename, test.eligible, test.id);
            }
        }

        TEST_METHOD (IncludeCombinationsClearStaleCandidatesWithoutConsumingIndex)
        {
            struct Includes
            {
                DWORD flags;
                bool allowed[3];
            };
            const Includes combinations[] = {
                { 0, { true, true, true } },
                { ExcludeFiles, { false, true, false } },
                { ExcludeFolders, { true, false, true } },
                { ExcludeSubfolders, { true, true, false } },
                { ExcludeFiles | ExcludeFolders, { false, false, false } },
                { ExcludeFiles | ExcludeSubfolders, { false, true, false } },
                { ExcludeFolders | ExcludeSubfolders, { true, false, false } },
                { ExcludeFiles | ExcludeFolders | ExcludeSubfolders, { false, false, false } },
            };
            const PCWSTR originals[] = { L"aaa_file.txt", L"aaa_folder", L"aaa_inner.txt" };
            const PCWSTR candidates[] = { L"zzz_file.txt", L"zzz_folder", L"zzz_inner.txt" };
            const bool folders[] = { false, true, false };
            const UINT depths[] = { 0, 0, 1 };

            for (const bool useBoost : { false, true })
            {
                for (const auto& combination : combinations)
                {
                    for (size_t i = 0; i < ARRAYSIZE(originals); ++i)
                    {
                        const std::wstring context = std::wstring(L"PLAN-01/") + originals[i] +
                                                     L"/flags=" + std::to_wstring(combination.flags) +
                                                     (useBoost ? L"/Boost" : L"/std");
                        auto engine = MakeEngine(useBoost, combination.flags, L"aaa", L"zzz");
                        auto item = MakeItem(originals[i], folders[i], depths[i]);
                        Assert::AreEqual(S_OK, item->PutNewName(L"stale-candidate"));
                        unsigned long index = 7;
                        const bool allowed = combination.allowed[i];
                        Assert::AreEqual(allowed, DoRename(engine, index, item), context.c_str());
                        Assert::AreEqual(allowed ? 8UL : 7UL, index, context.c_str());
                        AssertItem(item, combination.flags, allowed ? candidates[i] : nullptr, allowed ? Status::ShouldRename : Status::Init, allowed, context.c_str());
                    }
                }
            }
        }

        TEST_METHOD (EligibilityTracksCandidateStatusAndSelectionWithoutReplanning)
        {
            const Status statuses[] = {
                Status::Init, Status::ShouldRename, Status::ItemNameTooLong, Status::ItemNameInvalidChar, Status::ItemNameAlreadyExists
            };
            struct Candidate
            {
                PCWSTR name;
                bool eligible;
            };
            const Candidate candidates[] = {
                { L"done.txt", true }, { L"report.txt", false }, { L"", false }, { nullptr, false }
            };

            for (const auto status : statuses)
            {
                for (const auto& candidate : candidates)
                {
                    auto item = MakeItem(L"report.txt");
                    Assert::AreEqual(S_OK, item->PutNewName(candidate.name));
                    Assert::AreEqual(S_OK, item->PutStatus(status));
                    const bool expected = status == Status::ShouldRename && candidate.eligible;
                    AssertItem(item, 0, candidate.name, status, expected, L"PLAN-05/selected");
                    Assert::AreEqual(S_OK, item->PutSelected(false));
                    AssertItem(item, 0, candidate.name, status, false, L"PLAN-05/unselected");
                    Assert::AreEqual(S_OK, item->PutSelected(true));
                    AssertItem(item, 0, candidate.name, status, expected, L"PLAN-05/reselected");
                }
            }

            struct Exclusion
            {
                bool folder;
                UINT depth;
                DWORD excluded;
                DWORD allowed;
            };
            const Exclusion exclusions[] = {
                { false, 0, ExcludeFiles, ExcludeFolders | ExcludeSubfolders },
                { true, 0, ExcludeFolders, ExcludeFiles | ExcludeSubfolders },
                { false, 1, ExcludeSubfolders, ExcludeFolders },
                { true, 1, ExcludeSubfolders, ExcludeFiles },
            };
            for (const auto& test : exclusions)
            {
                auto item = MakeItem(L"report.txt", test.folder, test.depth);
                Assert::AreEqual(S_OK, item->PutNewName(L"done.txt"));
                Assert::AreEqual(S_OK, item->PutStatus(Status::ShouldRename));
                AssertItem(item, 0, L"done.txt", Status::ShouldRename, true, L"PLAN-05/before-exclusion");
                AssertItem(item, test.excluded, L"done.txt", Status::ShouldRename, false, L"PLAN-05/excluded");
                AssertItem(item, test.allowed, L"done.txt", Status::ShouldRename, true, L"PLAN-05/unrelated-exclusions");
            }
        }

        TEST_METHOD (InvalidCandidatesRemainVisibleButIneligible)
        {
            struct InvalidCase
            {
                PCWSTR id;
                PCWSTR replacement;
                Status status;
            };
            const InvalidCase cases[] = {
                { L"PLAN-06/invalid-character", L"bad<name", Status::ItemNameInvalidChar },
                { L"PLAN-06/too-long", L"abcdefghijklmnopqrst", Status::ItemNameTooLong },
            };
            // The long path is only fixture text; no directory or shell item is created.
            const std::wstring longPath = std::wstring(L"C:\\") + std::wstring(234, L'd') + L"\\aaa.txt";
            for (const bool useBoost : { false, true })
            {
                for (const auto& test : cases)
                {
                    auto engine = MakeEngine(useBoost, 0, L"aaa", test.replacement);
                    auto item = MakeItem(L"aaa.txt", false, 0, test.status == Status::ItemNameTooLong ? longPath.c_str() : nullptr);
                    unsigned long index = 0;
                    Assert::IsFalse(DoRename(engine, index, item), test.id);
                    Assert::AreEqual(1UL, index, test.id);
                    const std::wstring candidate = std::wstring(test.replacement) + L".txt";
                    AssertItem(item, 0, candidate.c_str(), test.status, false, test.id);
                }
            }
        }
    };
}
