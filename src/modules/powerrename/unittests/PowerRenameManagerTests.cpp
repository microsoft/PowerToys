#include "pch.h"
#include <PowerRenameInterfaces.h>
#include <PowerRenameManager.h>
#include <PowerRenameItem.h>
#include "MockPowerRenameItem.h"
#include "MockPowerRenameManagerEvents.h"
#include "TestFileHelper.h"
#include "Helpers.h"
#include "Renaming.h"
#include "PowerRenameRegEx.h"

#define DEFAULT_FLAGS 0

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

EXTERN_C IMAGE_DOS_HEADER __ImageBase;

#define HINST_THISCOMPONENT ((HINSTANCE)&__ImageBase)

HINSTANCE g_hostHInst = HINST_THISCOMPONENT;

namespace PowerRenameManagerTests
{
    TEST_CLASS (SimpleTests)
    {
    public:
        struct rename_pairs
        {
            std::wstring originalName;
            std::wstring newName;
            bool isFile;
            bool shouldRename;
            int depth;
        };

        void RenameHelper(_In_ rename_pairs * renamePairs, _In_ int numPairs, _In_ std::wstring searchTerm, _In_ std::wstring replaceTerm, SYSTEMTIME fileTime, _In_ DWORD flags)
        {
            // Create a single item (in a temp directory) and verify rename works as expected
            CTestFileHelper testFileHelper;
            for (int i = 0; i < numPairs; i++)
            {
                if (renamePairs[i].isFile)
                {
                    Assert::IsTrue(testFileHelper.AddFile(renamePairs[i].originalName));
                }
                else
                {
                    Assert::IsTrue(testFileHelper.AddFolder(renamePairs[i].originalName));
                }
            }

            CComPtr<IPowerRenameManager> mgr;
            Assert::IsTrue(CPowerRenameManager::s_CreateInstance(&mgr) == S_OK);
            CMockPowerRenameManagerEvents* mockMgrEvents = new CMockPowerRenameManagerEvents();
            CComPtr<IPowerRenameManagerEvents> mgrEvents;
            Assert::IsTrue(mockMgrEvents->QueryInterface(IID_PPV_ARGS(&mgrEvents)) == S_OK);
            DWORD cookie = 0;
            Assert::IsTrue(mgr->Advise(mgrEvents, &cookie) == S_OK);

            for (int i = 0; i < numPairs; i++)
            {
                CComPtr<IPowerRenameItem> item;
                CMockPowerRenameItem::CreateInstance(testFileHelper.GetFullPath(renamePairs[i].originalName).c_str(),
                                                     renamePairs[i].originalName.c_str(),
                                                     renamePairs[i].depth,
                                                     !renamePairs[i].isFile,
                                                     fileTime,
                                                     &item);

                int itemId = 0;
                Assert::IsTrue(item->GetId(&itemId) == S_OK);
                mgr->AddItem(item);
            }

            // TODO: Setup match and replace parameters
            CComPtr<IPowerRenameRegEx> renRegEx;
            Assert::IsTrue(mgr->GetRenameRegEx(&renRegEx) == S_OK);
            renRegEx->PutFlags(flags);
            renRegEx->PutSearchTerm(searchTerm.c_str());
            renRegEx->PutReplaceTerm(replaceTerm.c_str());

            // Perform the rename
            bool replaceSuccess = false;
            for (int step = 0; step < 20; step++)
            {
                replaceSuccess = mgr->Rename(0, true) == S_OK;
                if (replaceSuccess)
                {
                    break;
                }
                Sleep(10);
            }

            Assert::IsTrue(replaceSuccess);

            std::vector<std::wstring> shouldRename = { L"not ", L"" };

            // Verify the rename occurred
            for (int i = 0; i < numPairs; i++)
            {
                Assert::IsTrue(testFileHelper.PathExistsCaseSensitive(renamePairs[i].originalName) == !renamePairs[i].shouldRename, 
                               (std::wstring(L"The path: [" +  renamePairs[i].originalName + L"] should ") + shouldRename[!renamePairs[i].shouldRename] + L"exist.").c_str());
                Assert::IsTrue(testFileHelper.PathExistsCaseSensitive(renamePairs[i].newName) == renamePairs[i].shouldRename,
                               (std::wstring(L"The path: [" + renamePairs[i].newName + L"] should ") + shouldRename[renamePairs[i].shouldRename] + L"exist.").c_str());
            }

            Assert::IsTrue(mgr->Shutdown() == S_OK);

            mockMgrEvents->Release();
        }
        TEST_METHOD (CreateTest)
        {
            CComPtr<IPowerRenameManager> mgr;
            Assert::IsTrue(CPowerRenameManager::s_CreateInstance(&mgr) == S_OK);
        }

        TEST_METHOD (CreateAndShutdownTest)
        {
            CComPtr<IPowerRenameManager> mgr;
            Assert::IsTrue(CPowerRenameManager::s_CreateInstance(&mgr) == S_OK);
            Assert::IsTrue(mgr->Shutdown() == S_OK);
        }

        TEST_METHOD (AddItemTest)
        {
            CComPtr<IPowerRenameManager> mgr;
            Assert::IsTrue(CPowerRenameManager::s_CreateInstance(&mgr) == S_OK);
            CComPtr<IPowerRenameItem> item;
            CMockPowerRenameItem::CreateInstance(L"foo", L"foo", 0, false, SYSTEMTIME{ 0 }, &item);
            mgr->AddItem(item);
            Assert::IsTrue(mgr->Shutdown() == S_OK);
        }

        TEST_METHOD (VerifyRenameManagerEvents)
        {
            CComPtr<IPowerRenameManager> mgr;
            Assert::IsTrue(CPowerRenameManager::s_CreateInstance(&mgr) == S_OK);
            CMockPowerRenameManagerEvents* mockMgrEvents = new CMockPowerRenameManagerEvents();
            CComPtr<IPowerRenameManagerEvents> mgrEvents;
            Assert::IsTrue(mockMgrEvents->QueryInterface(IID_PPV_ARGS(&mgrEvents)) == S_OK);
            DWORD cookie = 0;
            Assert::IsTrue(mgr->Advise(mgrEvents, &cookie) == S_OK);
            CComPtr<IPowerRenameItem> item;
            CMockPowerRenameItem::CreateInstance(L"foo", L"foo", 0, false, SYSTEMTIME{ 0 }, &item);
            int itemId = 0;
            Assert::IsTrue(item->GetId(&itemId) == S_OK);
            mgr->AddItem(item);

            Assert::IsTrue(mgr->Shutdown() == S_OK);

            mockMgrEvents->Release();
        }

        TEST_METHOD (VerifySingleRename)
        {
            // Create a single item and verify rename works as expected
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"bar.txt", true, true }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }

        TEST_METHOD (VerifyMultiRename)
        {
            // Create a single item and verify rename works as expected
            rename_pairs renamePairs[] = {
                { L"foo1.txt", L"bar1.txt", true, true, 0 },
                { L"foo2.txt", L"bar2.txt", true, true, 0 },
                { L"foo3.txt", L"bar3.txt", true, true, 0 },
                { L"foo4.txt", L"bar4.txt", true, true, 0 },
                { L"foo5.txt", L"bar5.txt", true, true, 0 },
                { L"baa.txt", L"baa_norename.txt", true, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }

        TEST_METHOD (VerifyLinguisticallyEqualNameRename)
        {
            // "ß" and "ss" compare equal linguistically but are different names. A name that is only
            // canonically equivalent to the original (NFD vs. NFC) must still not be renamed.
            rename_pairs renamePairs[] = {
                { L"Ma\u00DF.txt", L"Mass.txt", true, true, 0 },
                { L"Test\u0438\u0306.txt", L"Test\u0439.txt", true, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"\u00DF", L"ss", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }

        TEST_METHOD (VerifyFilesOnlyRename)
        {
            // Verify only files are renamed when folders match too
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"bar.txt", true, true, 0 },
                { L"foo", L"foo_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | ExcludeFolders);
        }

        TEST_METHOD (VerifyFoldersOnlyRename)
        {
            // Verify only folders are renamed when files match too
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"foo_norename.txt", true, false, 0 },
                { L"foo", L"bar", false, true, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | ExcludeFiles);
        }

        TEST_METHOD (VerifyFileNameOnlyRename)
        {
            // Verify only file name is renamed, not extension
            rename_pairs renamePairs[] = {
                { L"foo.foo", L"bar.foo", true, true, 0 },
                { L"test.foo", L"test.foo_norename", true, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | NameOnly);
        }

        TEST_METHOD (VerifyFileExtensionOnlyRename)
        {
            // Verify only file extension is renamed, not name
            rename_pairs renamePairs[] = {
                { L"foo.foo", L"foo.bar", true, true, 0 },
                { L"test.foo", L"test.bar", true, true, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | ExtensionOnly);
        }

        TEST_METHOD (VerifySubFoldersRename)
        {
            // Verify subfolders do not get renamed
            rename_pairs renamePairs[] = {
                { L"foo1", L"bar1", false, true, 0 },
                { L"foo2", L"foo2_norename", false, false, 1 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | ExcludeSubfolders);
        }

        TEST_METHOD(InvalidReplacementPathRejectedDuringTitleCase)
        {
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"draft/report.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"draft/report", SYSTEMTIME{}, Titlecase);
        }

        TEST_METHOD(InvalidReplacementPathRejectedDuringCapitalizeEachWord)
        {
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"draft/report.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"draft/report", SYSTEMTIME{}, Capitalized);
        }

        TEST_METHOD(InvalidBackslashInReplacementIsNotSilentlyDiscarded)
        {
            rename_pairs renamePairs[] = {
                { L"foo.txt", L"draft\\report.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"draft\\report", SYSTEMTIME{}, Capitalized);
        }

        TEST_METHOD(NameOnlyTitleCasePreservesOriginalExtensionAfterEmptyReplacement)
        {
            rename_pairs renamePairs[] = {
                { L"foo.TXT", L".TXT", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"", SYSTEMTIME{}, NameOnly | Titlecase);
        }

        TEST_METHOD(NameOnlyCapitalizedPreservesOriginalExtensionAfterEmptyReplacement)
        {
            rename_pairs renamePairs[] = {
                { L"foo.TXT", L".TXT", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"", SYSTEMTIME{}, NameOnly | Capitalized);
        }

        TEST_METHOD(NameOnlyTitleCasePreservesMixedCaseExtension)
        {
            rename_pairs renamePairs[] = {
                { L"foo.TXt", L"New.TXt", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"new", SYSTEMTIME{}, NameOnly | Titlecase);
        }

        TEST_METHOD(NameOnlyCapitalizeEachWordPreservesMixedCaseExtension)
        {
            rename_pairs renamePairs[] = {
                { L"foo.TXt", L"New.TXt", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"new", SYSTEMTIME{}, NameOnly | Capitalized);
        }

        TEST_METHOD(FormattingOnlyTitleCasePreservesLeadingUnicodeWhitespace)
        {
            rename_pairs renamePairs[] = {
                { L"\u3000123.txt", L"123.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"", L"", SYSTEMTIME{}, Titlecase);
        }

        TEST_METHOD(FormattingOnlyCapitalizePreservesLeadingUnicodeWhitespace)
        {
            rename_pairs renamePairs[] = {
                { L"\u3000123.txt", L"123.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"", L"", SYSTEMTIME{}, Capitalized);
        }

        TEST_METHOD(FormattingOnlyExtensionModeDoesNotTrimLeadingUnicodeWhitespace)
        {
            rename_pairs renamePairs[] = {
                { L"\u3000123.txt", L"123.txt", true, false, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"", L"", SYSTEMTIME{}, ExtensionOnly | Titlecase);
        }

        TEST_METHOD(FormattingOnlyTitleCaseTransformsLettersWithoutTrimmingWhitespace)
        {
            rename_pairs renamePairs[] = {
                { L"\u3000hello.txt", L"\u3000Hello.txt", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"", L"", SYSTEMTIME{}, Titlecase);
        }

        TEST_METHOD(ExtensionOnlyLowercaseDoesNotTouchTheStem)
        {
            rename_pairs renamePairs[] = {
                { L"MiXeD.TXT", L"MiXeD.txt", true, true, 0 },
            };
            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"TXT", L"TXT", SYSTEMTIME{}, ExtensionOnly | Lowercase);
        }

        TEST_METHOD (VerifyUppercaseTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo", L"BAR", true, true, 0 },
                { L"foo.test", L"BAR.TEST", true, true, 0 },
                { L"TEST", L"TEST_norename", true, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Uppercase);
        }

        TEST_METHOD (VerifyLowercaseTransform)
        {
            rename_pairs renamePairs[] = {
                { L"Foo", L"bar", false, true, 0 },
                { L"Foo.teST", L"bar.test", false, true, 0 },
                { L"test", L"test_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Lowercase);
        }

        TEST_METHOD (VerifyTitlecaseTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo And The To", L"Bar and the To", false, true, 0 },
                { L"foo And The To.txt", L"Bar and the To.txt", true, true, 0 },
                { L"Test", L"Test_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Titlecase);
        }      

        TEST_METHOD (VerifyTitlecaseWithApostropheTransform)
        {
            rename_pairs renamePairs[] = {
                { L"the foo i'll and i've you're dogs' the i'd it's i'm don't to y'all", L"The Bar I'll and I've You're Dogs' the I'd It's I'm Don't to Y'all", false, true, 0 },
                { L"'the 'foo' 'i'll' and i've you're dogs' the 'i'd' it's i'm don't to y'all.txt", L"'The 'Bar' 'I'll' and I've You're Dogs' the 'I'd' It's I'm Don't to Y'all.txt", true, true, 0 },
                { L"Test", L"Test_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Titlecase);
        }

        TEST_METHOD (VerifyCapitalizedTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo and the to", L"Bar And The To", false, true, 0 },
                { L"Test", L"Test_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Capitalized);
        }

        TEST_METHOD (VerifyCapitalizedWithApostropheTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo i'll and i've you're dogs' the i'd it's i'm don't to y'all", L"Bar I'll And I've You're Dogs' The I'd It's I'm Don't To Y'all", false, true, 0 },
                { L"'foo i'll 'and' i've you're dogs' the i'd it's i'm don't to y'all.txt", L"'Bar I'll 'And' I've You're Dogs' The I'd It's I'm Don't To Y'all.txt", true, true, 0 },
                { L"Test", L"Test_norename", false, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Capitalized);
        }

        TEST_METHOD (VerifyNameOnlyTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo.foo", L"BAR.foo", true, true, 0 },
                { L"foo.txt", L"BAR.TXT", false, true, 0 },
                { L"TEST", L"TEST_norename", false, false, 1 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Uppercase | NameOnly);
        }

        TEST_METHOD (VerifyExtensionOnlyTransform)
        {
            rename_pairs renamePairs[] = {
                { L"foo.FOO", L"foo.bar", true, true, 0 },
                { L"bar.FOO", L"bar.FOO_norename", false, false, 0 },
                { L"foo.bar", L"foo.bar_norename", true, false, 0 }
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS | Lowercase | ExtensionOnly);
        }

        struct PreviewExpectation
        {
            const wchar_t* original;
            const wchar_t* search;
            const wchar_t* replacement;
            DWORD flags;
            bool isFolder;
            const wchar_t* expectedName;
            PowerRenameItemRenameStatus expectedStatus;
            bool expectedWouldRename;
        };

        static void VerifyPreview(const PreviewExpectation& expectation)
        {
            CComPtr<IPowerRenameRegEx> expression;
            Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(&expression));
            Assert::AreEqual(S_OK, expression->PutFlags(expectation.flags));
            Assert::AreEqual(S_OK, expression->PutSearchTerm(expectation.search));
            Assert::AreEqual(S_OK, expression->PutReplaceTerm(expectation.replacement));

            CComPtr<IPowerRenameItem> item;
            const std::wstring path = std::wstring(L"C:\\PowerRenameTests\\") + expectation.original;
            Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(path.c_str(),
                                                                         expectation.original,
                                                                         0,
                                                                         expectation.isFolder,
                                                                         SYSTEMTIME{},
                                                                         &item));

            unsigned long index = 0;
            const bool wouldRename = DoRename(expression, index, item);
            Assert::AreEqual(expectation.expectedWouldRename, wouldRename);

            PowerRenameItemRenameStatus status = PowerRenameItemRenameStatus::Init;
            Assert::AreEqual(S_OK, item->GetStatus(&status));
            Assert::AreEqual(expectation.expectedStatus, status);

            PWSTR newName = nullptr;
            Assert::AreEqual(S_OK, item->GetNewName(&newName));
            if (expectation.expectedName == nullptr)
            {
                Assert::IsNull(newName);
            }
            else
            {
                Assert::IsNotNull(newName);
                Assert::AreEqual(expectation.expectedName, newName);
            }

            CoTaskMemFree(newName);
        }

        TEST_METHOD(PreviewRejectsPathSeparatorsAndForbiddenCharacters)
        {
            // A previously observed regression silently converted draft/report
            // into Report after filesystem::path::stem removed the prefix.
            // Every forbidden Win32 filename character should remain invalid.
            constexpr wchar_t invalidCharacters[] = L"<>:\"/\\|?*";
            for (const wchar_t* c = invalidCharacters; *c != L'\0'; ++c)
            {
                const std::wstring replacement = std::wstring(L"draft") + *c + L"report";
                const std::wstring expectedName = replacement + L".txt";
                for (DWORD flags : { DWORD{ 0 }, DWORD{ Titlecase }, DWORD{ Capitalized }, DWORD{ Uppercase }, DWORD{ Lowercase } })
                {
                    VerifyPreview({ L"foo.txt", L"foo", replacement.c_str(), flags, false,
                                    expectedName.c_str(), PowerRenameItemRenameStatus::ItemNameInvalidChar, false });
                }
            }
        }

        TEST_METHOD(PreviewRejectsControlCharacters)
        {
            // Invalid control codes must be rejected before any attempt to use
            // filesystem path manipulation or rename operations.
            for (wchar_t control = 1; control < 32; ++control)
            {
                const std::wstring replacement = std::wstring(L"bad") + control + L"name";
                const std::wstring expectedName = replacement + L".txt";
                for (const DWORD flags : { DWORD{ Titlecase }, DWORD{ Capitalized }, DWORD{ Uppercase } })
                {
                    VerifyPreview({ L"foo.txt", L"foo", replacement.c_str(), flags, false,
                                    expectedName.c_str(), PowerRenameItemRenameStatus::ItemNameInvalidChar, false });
                }
            }
        }

        TEST_METHOD(PreviewPreservesExtensionAcrossNameOnlyCaseFormats)
        {
            // These cases cover replacement of the entire stem, replacement
            // by an empty stem, and mixed-case extension preservation.
            const PreviewExpectation scenarios[] = {
                { L"foo.TxT", L"foo", L"hello", NameOnly | Uppercase, false,
                  L"HELLO.TxT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"foo.TxT", L"foo", L"HELLO", NameOnly | Lowercase, false,
                  L"hello.TxT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"foo.TxT", L"foo", L"hello WORLD", NameOnly | Titlecase, false,
                  L"Hello World.TxT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"foo.TxT", L"foo", L"hello WORLD", NameOnly | Capitalized, false,
                  L"Hello World.TxT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"foo.TXT", L"foo", L"", NameOnly | Titlecase, false,
                  L".TXT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"foo.TXT", L"foo", L"", NameOnly | Capitalized, false,
                  L".TXT", PowerRenameItemRenameStatus::ShouldRename, true },
            };

            for (const auto& scenario : scenarios)
            {
                VerifyPreview(scenario);
            }
        }

        TEST_METHOD(PreviewDoesNotAlterStemInExtensionOnlyMode)
        {
            const PreviewExpectation scenarios[] = {
                { L"MiXeD.TXT", L"TXT", L"TXT", ExtensionOnly | Lowercase, false,
                  L"MiXeD.txt", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"MiXeD.txt", L"txt", L"txt", ExtensionOnly | Uppercase, false,
                  L"MiXeD.TXT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"MiXeD.txt", L"txt", L"txt", ExtensionOnly | Titlecase, false,
                  nullptr, PowerRenameItemRenameStatus::ShouldRename, false },
                { L"MiXeD.txt", L"txt", L"txt", ExtensionOnly | Capitalized, false,
                  nullptr, PowerRenameItemRenameStatus::ShouldRename, false },
            };

            for (const auto& scenario : scenarios)
            {
                VerifyPreview(scenario);
            }
        }

        TEST_METHOD(FormattingOnlyPreservesExistingUnicodeWhitespace)
        {
            const PreviewExpectation scenarios[] = {
                { L"\u3000123.txt", L"", L"", Titlecase, false,
                  nullptr, PowerRenameItemRenameStatus::ShouldRename, false },
                { L"\u3000123.txt", L"", L"", Capitalized, false,
                  nullptr, PowerRenameItemRenameStatus::ShouldRename, false },
                { L"\u3000123.txt", L"", L"", ExtensionOnly | Titlecase, false,
                  nullptr, PowerRenameItemRenameStatus::ShouldRename, false },
                { L"\u3000hello.txt", L"", L"", Titlecase, false,
                  L"\u3000Hello.txt", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"\u3000hello.txt", L"", L"", Capitalized, false,
                  L"\u3000Hello.txt", PowerRenameItemRenameStatus::ShouldRename, true },
            };

            for (const auto& scenario : scenarios)
            {
                VerifyPreview(scenario);
            }
        }

        TEST_METHOD(UnicodeCasingPreservesFilenameScope)
        {
            const PreviewExpectation scenarios[] = {
                { L"\u03A6\u03A9\u03A3.TXT", L"", L"", Lowercase | NameOnly, false,
                  L"\u03C6\u03C9\u03C2.TXT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"\U00010428 TEST.TXT", L"", L"", Uppercase | NameOnly, false,
                  L"\U00010400 TEST.TXT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"stra\u00DFe.TxT", L"", L"", Uppercase | NameOnly, false,
                  L"STRASSE.TxT", PowerRenameItemRenameStatus::ShouldRename, true },
                { L"MiXeD.\u03A3\u03A3", L"", L"", Lowercase | ExtensionOnly, false,
                  L"MiXeD.\u03C3\u03C2", PowerRenameItemRenameStatus::ShouldRename, true },
            };

            for (const auto& scenario : scenarios)
            {
                VerifyPreview(scenario);
            }
        }
        // Exercise the item-path update logic without invoking Shell file operations.
        // These tests guard the parent/child bookkeeping used when the UI stays open.
        struct TreeEntry
        {
            const wchar_t* path;
            const wchar_t* name;
            UINT depth;
            bool folder;
        };

        static void CheckChildPath(IPowerRenameItem* item, PCWSTR expected)
        {
            PWSTR actual = nullptr;
            Assert::AreEqual(S_OK, item->GetPath(&actual));
            Assert::IsNotNull(actual);
            Assert::AreEqual(expected, actual);
            CoTaskMemFree(actual);
        }

        static void VerifyUpdatedTree(const TreeEntry* entries, size_t count,
                                      PCWSTR renamedParent, const wchar_t* const* expectedPaths)
        {
            CComPtr<IPowerRenameManager> manager;
            Assert::AreEqual(S_OK, CPowerRenameManager::s_CreateInstance(&manager));

            std::vector<CComPtr<IPowerRenameItem>> items;
            items.reserve(count);
            for (size_t i = 0; i < count; ++i)
            {
                CComPtr<IPowerRenameItem> item;
                Assert::AreEqual(S_OK, CMockPowerRenameItem::CreateInstance(
                    entries[i].path, entries[i].name, entries[i].depth, entries[i].folder,
                    SYSTEMTIME{}, &item));
                Assert::AreEqual(S_OK, manager->AddItem(item));
                items.push_back(std::move(item));
            }

            int parentId = -1;
            Assert::AreEqual(S_OK, items.front()->GetId(&parentId));
            Assert::AreEqual(S_OK, items.front()->PutPath(renamedParent));
            Assert::AreEqual(S_OK, manager->UpdateChildrenPath(parentId, wcslen(entries[0].path)));

            for (size_t i = 0; i < count; ++i)
            {
                CheckChildPath(items[i], expectedPaths[i]);
            }

            Assert::AreEqual(S_OK, manager->Shutdown());
        }

        TEST_METHOD(UpdateChildrenPathUpdatesDirectChild)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\old", L"old", 0, true },
                { L"C:\\demo\\old\\child.txt", L"child.txt", 1, false }
            };
            const wchar_t* expected[] = { L"C:\\demo\\renamed", L"C:\\demo\\renamed\\child.txt" };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\renamed", expected);
        }

        TEST_METHOD(UpdateChildrenPathUpdatesNestedSubfolder)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\old", L"old", 0, true },
                { L"C:\\demo\\old\\level-one", L"level-one", 1, true },
                { L"C:\\demo\\old\\level-one\\level-two.txt", L"level-two.txt", 2, false }
            };
            const wchar_t* expected[] = {
                L"C:\\demo\\renamed", L"C:\\demo\\renamed\\level-one",
                L"C:\\demo\\renamed\\level-one\\level-two.txt"
            };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\renamed", expected);
        }

        TEST_METHOD(UpdateChildrenPathKeepsUnrelatedSiblingUnchanged)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\old", L"old", 0, true },
                { L"C:\\demo\\old\\first.txt", L"first.txt", 1, false },
                { L"C:\\demo\\old\\second.txt", L"second.txt", 1, false },
                { L"C:\\demo\\another", L"another", 0, true },
                { L"C:\\demo\\another\\unrelated.txt", L"unrelated.txt", 1, false }
            };
            const wchar_t* expected[] = {
                L"C:\\demo\\renamed", L"C:\\demo\\renamed\\first.txt",
                L"C:\\demo\\renamed\\second.txt", L"C:\\demo\\another",
                L"C:\\demo\\another\\unrelated.txt"
            };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\renamed", expected);
        }

        TEST_METHOD(UpdateChildrenPathCanHandleLongerNewParentName)
        {
            const TreeEntry inputs[] = {
                { L"C:\\d\\a", L"a", 0, true },
                { L"C:\\d\\a\\child.txt", L"child.txt", 1, false }
            };
            const wchar_t* expected[] = {
                L"C:\\d\\new-longer-name", L"C:\\d\\new-longer-name\\child.txt"
            };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\d\\new-longer-name", expected);
        }

        TEST_METHOD(UpdateChildrenPathCanHandleShorterNewParentName)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\old-long-name", L"old-long-name", 0, true },
                { L"C:\\demo\\old-long-name\\child.txt", L"child.txt", 1, false }
            };
            const wchar_t* expected[] = {
                L"C:\\demo\\short", L"C:\\demo\\short\\child.txt"
            };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\short", expected);
        }

        TEST_METHOD(UpdateChildrenPathPreservesUnicodeInChildPaths)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\\u03A6\u03A9\u03A3", L"\u03A6\u03A9\u03A3", 0, true },
                { L"C:\\demo\\\u03A6\u03A9\u03A3\\\U00010428.txt", L"\U00010428.txt", 1, false }
            };
            const wchar_t* expected[] = {
                L"C:\\demo\\\u03A6\u03C9\u03C2", L"C:\\demo\\\u03A6\u03C9\u03C2\\\U00010428.txt"
            };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\\u03A6\u03C9\u03C2", expected);
        }

        TEST_METHOD(UpdateChildrenPathDoesNotChangeParentOnlySelection)
        {
            const TreeEntry inputs[] = {
                { L"C:\\demo\\old", L"old", 0, true }
            };
            const wchar_t* expected[] = { L"C:\\demo\\renamed" };
            VerifyUpdatedTree(inputs, ARRAYSIZE(inputs), L"C:\\demo\\renamed", expected);
        }
        TEST_METHOD (VerifyFileAttributesNoPadding)
        {
            rename_pairs renamePairs[] = {
                { L"foo", L"bar20-7-22-15-6-42-4", true, true, 0 },
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar$YY-$M-$D-$h-$m-$s-$f", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }

        TEST_METHOD (VerifyFileAttributesPadding)
        {
            rename_pairs renamePairs[] = {
                { L"foo", L"bar2020-07-22-15-06-42-453", true, true, 0 },
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar$YYYY-$MM-$DD-$hh-$mm-$ss-$fff", SYSTEMTIME{ 2020, 7, 3, 22, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }

        TEST_METHOD (VerifyFileAttributesMonthAndDayNames)
        {
            std::locale::global(std::locale(""));
            SYSTEMTIME fileTime = { 2020, 1, 3, 1, 15, 6, 42, 453 };
            wchar_t localeName[LOCALE_NAME_MAX_LENGTH];
            wchar_t result[MAX_PATH] = L"bar";
            wchar_t formattedDate[MAX_PATH];
            if (GetUserDefaultLocaleName(localeName, LOCALE_NAME_MAX_LENGTH) == 0)
                StringCchCopy(localeName, LOCALE_NAME_MAX_LENGTH, L"en_US");

            GetDateFormatEx(localeName, NULL, &fileTime, L"MMM", formattedDate, MAX_PATH, NULL);
            formattedDate[0] = towupper(formattedDate[0]);
            StringCchPrintf(result, MAX_PATH, TEXT("%s%s"), result, formattedDate);

            GetDateFormatEx(localeName, NULL, &fileTime, L"MMMM", formattedDate, MAX_PATH, NULL);
            formattedDate[0] = towupper(formattedDate[0]);
            StringCchPrintf(result, MAX_PATH, TEXT("%s-%s"), result, formattedDate);

            GetDateFormatEx(localeName, NULL, &fileTime, L"ddd", formattedDate, MAX_PATH, NULL);
            formattedDate[0] = towupper(formattedDate[0]);
            StringCchPrintf(result, MAX_PATH, TEXT("%s-%s"), result, formattedDate);

            GetDateFormatEx(localeName, NULL, &fileTime, L"dddd", formattedDate, MAX_PATH, NULL);
            formattedDate[0] = towupper(formattedDate[0]);
            StringCchPrintf(result, MAX_PATH, TEXT("%s-%s"), result, formattedDate);

            rename_pairs renamePairs[] = {
                { L"foo", result, true, true, 0 },
            };

            RenameHelper(renamePairs, ARRAYSIZE(renamePairs), L"foo", L"bar$MMM-$MMMM-$DDD-$DDDD", SYSTEMTIME{ 2020, 1, 3, 1, 15, 6, 42, 453 }, DEFAULT_FLAGS);
        }
    };
}
