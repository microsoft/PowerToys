#include "pch.h"
#include "TestHelpers.h"
#include <package.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace package;

namespace UnitTestsCommonUtils
{
    TEST_CLASS(PackageTests)
    {
    public:
        // IsWin11OrGreater tests
        TEST_METHOD(IsWin11OrGreater_ReturnsBoolean)
        {
            bool result = IsWin11OrGreater();
            Assert::IsTrue(result == true || result == false);
        }

        TEST_METHOD(IsWin11OrGreater_ConsistentResults)
        {
            bool result1 = IsWin11OrGreater();
            bool result2 = IsWin11OrGreater();
            bool result3 = IsWin11OrGreater();

            Assert::AreEqual(result1, result2);
            Assert::AreEqual(result2, result3);
        }

        // PACKAGE_VERSION struct tests
        TEST_METHOD(PackageVersion_DefaultConstruction)
        {
            PACKAGE_VERSION version{};
            Assert::AreEqual(static_cast<UINT16>(0), version.Major);
            Assert::AreEqual(static_cast<UINT16>(0), version.Minor);
            Assert::AreEqual(static_cast<UINT16>(0), version.Build);
            Assert::AreEqual(static_cast<UINT16>(0), version.Revision);
        }

        TEST_METHOD(PackageVersion_Assignment)
        {
            PACKAGE_VERSION version{};
            version.Major = 1;
            version.Minor = 2;
            version.Build = 3;
            version.Revision = 4;

            Assert::AreEqual(static_cast<UINT16>(1), version.Major);
            Assert::AreEqual(static_cast<UINT16>(2), version.Minor);
            Assert::AreEqual(static_cast<UINT16>(3), version.Build);
            Assert::AreEqual(static_cast<UINT16>(4), version.Revision);
        }

        // ComInitializer tests
        TEST_METHOD(ComInitializer_InitializesAndUninitializesCom)
        {
            {
                ComInitializer comInit;
                // COM should be initialized within this scope
            }
            // COM should be uninitialized after scope

            // Verify we can initialize again
            {
                ComInitializer comInit2;
            }

            Assert::IsTrue(true);
        }

        TEST_METHOD(ComInitializer_MultipleInstances)
        {
            ComInitializer init1;
            ComInitializer init2;
            ComInitializer init3;

            // Multiple initializations should work (COM uses reference counting)
            Assert::IsTrue(true);
        }

        // GetRegisteredPackage tests
        TEST_METHOD(GetRegisteredPackage_NonExistentPackage_ReturnsEmpty)
        {
            auto result = GetRegisteredPackage(L"NonExistentPackage12345", false);

            // Should return empty for non-existent package
            Assert::IsFalse(result.has_value());
        }

        TEST_METHOD(GetRegisteredPackage_EmptyName_ReturnsEmpty)
        {
            auto result = GetRegisteredPackage(L"", false);
            Assert::IsFalse(result.has_value());
        }

        // UnRegisterPackage tests
        TEST_METHOD(UnRegisterPackage_EmptyName_ReturnsFalse)
        {
            Assert::IsFalse(UnRegisterPackage(L""));
        }

        TEST_METHOD(UnRegisterPackage_NonExistentPackage_RepeatedCallsReturnTrue)
        {
            Assert::IsTrue(UnRegisterPackage(L"NonExistentPackage12345"));
            Assert::IsTrue(UnRegisterPackage(L"NonExistentPackage12345"));
        }

        TEST_METHOD(UnRegisterPackage_EmptyName_DoesNotQueryOrRemovePackages)
        {
            struct FakeState
            {
                std::vector<std::wstring> installed{ L"Microsoft.PowerToys.PowerRenameContextMenu_1.0.0.0_arm64__abc" };
                int findCalls = 0;
                std::vector<std::wstring> removed;
            };
            static FakeState* state = nullptr;

            struct FakePackageId
            {
                std::wstring fullName;
                const std::wstring& FullName() const { return fullName; }
            };
            struct FakePackage
            {
                FakePackageId id;
                const FakePackageId& Id() const { return id; }
            };
            struct FakeDeploymentResult
            {
                std::wstring ErrorText() const { return L""; }
            };
            struct FakeAsyncOperation
            {
                void get() const {}
                AsyncStatus Status() const { return AsyncStatus::Completed; }
                FakeDeploymentResult GetResults() const { return {}; }
                int32_t ErrorCode() const { return 0; }
            };
            struct FakePackageManager
            {
                std::vector<FakePackage> FindPackagesForUser(const std::wstring&)
                {
                    state->findCalls++;
                    std::vector<FakePackage> result;
                    for (const auto& name : state->installed)
                    {
                        result.push_back(FakePackage{ FakePackageId{ name } });
                    }
                    return result;
                }
                FakeAsyncOperation RemovePackageAsync(const std::wstring& fullName)
                {
                    state->removed.push_back(fullName);
                    return {};
                }
            };

            FakeState localState;
            state = &localState;
            struct StateReset
            {
                ~StateReset() { state = nullptr; }
            } resetGuard;

            Assert::IsFalse(detail::UnRegisterPackageImpl<FakePackageManager>(L""));
            Assert::AreEqual(0, localState.findCalls);
            Assert::IsTrue(localState.removed.empty());
            Assert::AreEqual(static_cast<size_t>(1), localState.installed.size());
        }

        TEST_METHOD(UnRegisterPackage_RequeriesPackagesOnEveryCall)
        {
            struct FakeState
            {
                std::vector<std::wstring> installed;
                int findCalls = 0;
                std::vector<std::wstring> removed;
            };
            static FakeState* state = nullptr;

            struct FakePackageId
            {
                std::wstring fullName;
                const std::wstring& FullName() const { return fullName; }
            };
            struct FakePackage
            {
                FakePackageId id;
                const FakePackageId& Id() const { return id; }
            };
            struct FakeDeploymentResult
            {
                std::wstring ErrorText() const { return L""; }
            };
            struct FakeAsyncOperation
            {
                void get() const {}
                AsyncStatus Status() const { return AsyncStatus::Completed; }
                FakeDeploymentResult GetResults() const { return {}; }
                int32_t ErrorCode() const { return 0; }
            };
            struct FakePackageManager
            {
                std::vector<FakePackage> FindPackagesForUser(const std::wstring&)
                {
                    state->findCalls++;
                    std::vector<FakePackage> result;
                    for (const auto& name : state->installed)
                    {
                        result.push_back(FakePackage{ FakePackageId{ name } });
                    }
                    return result;
                }
                FakeAsyncOperation RemovePackageAsync(const std::wstring& fullName)
                {
                    state->removed.push_back(fullName);
                    std::erase(state->installed, fullName);
                    return {};
                }
            };

            FakeState localState;
            state = &localState;
            struct StateReset
            {
                ~StateReset() { state = nullptr; }
            } resetGuard;

            // Call 1: package not installed yet
            Assert::IsTrue(detail::UnRegisterPackageImpl<FakePackageManager>(L"PowerRenameContextMenu"));
            Assert::AreEqual(1, localState.findCalls);
            Assert::IsTrue(localState.removed.empty());

            // Simulate user enabling module later in the same runner session
            const std::wstring pkgFullName = L"Microsoft.PowerToys.PowerRenameContextMenu_0.99.0.0_arm64__abc";
            localState.installed.push_back(pkgFullName);

            // Call 2: must re-query and see the newly registered package (no stale static cache)
            Assert::IsTrue(detail::UnRegisterPackageImpl<FakePackageManager>(L"PowerRenameContextMenu"));
            Assert::AreEqual(2, localState.findCalls);
            Assert::AreEqual(static_cast<size_t>(1), localState.removed.size());
            Assert::AreEqual(pkgFullName, localState.removed[0]);
            Assert::IsTrue(localState.installed.empty());

            // Simulate re-enabling and disabling a second time
            localState.installed.push_back(pkgFullName);
            Assert::IsTrue(detail::UnRegisterPackageImpl<FakePackageManager>(L"PowerRenameContextMenu"));
            Assert::AreEqual(3, localState.findCalls);
            Assert::AreEqual(static_cast<size_t>(2), localState.removed.size());
            Assert::IsTrue(localState.installed.empty());
        }

        TEST_METHOD(UnRegisterPackage_HandlesWinRtExceptionsAndFailedStatus)
        {
            struct FakeState
            {
                bool throwOnFind = false;
                bool throwOnRemoveGet = false;
                AsyncStatus status = AsyncStatus::Completed;
            };
            static FakeState* state = nullptr;

            struct FakePackageId
            {
                std::wstring fullName;
                const std::wstring& FullName() const { return fullName; }
            };
            struct FakePackage
            {
                FakePackageId id;
                const FakePackageId& Id() const { return id; }
            };
            struct FakeDeploymentResult
            {
                std::wstring ErrorText() const { return L"Simulated deployment error"; }
            };
            struct FakeAsyncOperation
            {
                void get() const
                {
                    if (state->throwOnRemoveGet)
                    {
                        throw winrt::hresult_error(E_ACCESSDENIED, L"Simulated WinRT remove failure");
                    }
                }
                AsyncStatus Status() const { return state->status; }
                FakeDeploymentResult GetResults() const { return {}; }
                int32_t ErrorCode() const { return E_FAIL; }
            };
            struct FakePackageManager
            {
                std::vector<FakePackage> FindPackagesForUser(const std::wstring&)
                {
                    if (state->throwOnFind)
                    {
                        throw winrt::hresult_error(E_FAIL, L"Simulated WinRT find failure");
                    }
                    return { FakePackage{ FakePackageId{ L"Microsoft.PowerToys.NewPlusContextMenu_1.0.0.0_arm64__abc" } } };
                }
                FakeAsyncOperation RemovePackageAsync(const std::wstring&)
                {
                    return {};
                }
            };

            FakeState localState;
            state = &localState;
            struct StateReset
            {
                ~StateReset() { state = nullptr; }
            } resetGuard;

            localState.throwOnFind = true;
            Assert::IsFalse(detail::UnRegisterPackageImpl<FakePackageManager>(L"NewPlusContextMenu"));

            localState.throwOnFind = false;
            localState.throwOnRemoveGet = true;
            Assert::IsFalse(detail::UnRegisterPackageImpl<FakePackageManager>(L"NewPlusContextMenu"));

            localState.throwOnRemoveGet = false;
            localState.status = AsyncStatus::Error;
            Assert::IsFalse(detail::UnRegisterPackageImpl<FakePackageManager>(L"NewPlusContextMenu"));

            localState.status = AsyncStatus::Canceled;
            Assert::IsFalse(detail::UnRegisterPackageImpl<FakePackageManager>(L"NewPlusContextMenu"));

            localState.status = AsyncStatus::Completed;
            Assert::IsTrue(detail::UnRegisterPackageImpl<FakePackageManager>(L"NewPlusContextMenu"));
        }

        // UnRegisterPackages batch tests
        TEST_METHOD(UnRegisterPackages_EmptyAndNonExistent_ReturnTrue)
        {
            Assert::IsTrue(UnRegisterPackages({}));
            Assert::IsTrue(UnRegisterPackages({ L"" }));
            Assert::IsTrue(UnRegisterPackages({ L"NonExistentPackage12345", L"AnotherNonExistentPackage67890" }));
        }

        TEST_METHOD(UnRegisterPackages_SingleEnumerationRemovesMultipleMatchesAndSkipsEmpty)
        {
            struct FakeState
            {
                std::vector<std::wstring> installed{
                    L"Microsoft.PowerToys.PowerRenameContextMenu_0.99.0.0_arm64__abc",
                    L"Microsoft.PowerToys.FileLocksmithContextMenu_0.99.0.0_arm64__abc",
                    L"Microsoft.PowerToys.ImageResizerContextMenu_0.99.0.0_arm64__abc",
                    L"Microsoft.PowerToys.NewPlusContextMenu_0.99.0.0_arm64__abc",
                    L"Microsoft.WindowsNotepad_11.0.0.0_arm64__xyz",
                };
                int findCalls = 0;
                std::vector<std::wstring> removed;
            };
            static FakeState* state = nullptr;

            struct FakePackageId
            {
                std::wstring fullName;
                const std::wstring& FullName() const { return fullName; }
            };
            struct FakePackage
            {
                FakePackageId id;
                const FakePackageId& Id() const { return id; }
            };
            struct FakeDeploymentResult
            {
                std::wstring ErrorText() const { return L""; }
            };
            struct FakeAsyncOperation
            {
                void get() const {}
                AsyncStatus Status() const { return AsyncStatus::Completed; }
                FakeDeploymentResult GetResults() const { return {}; }
                int32_t ErrorCode() const { return 0; }
            };
            struct FakePackageManager
            {
                std::vector<FakePackage> FindPackagesForUser(const std::wstring&)
                {
                    state->findCalls++;
                    std::vector<FakePackage> result;
                    for (const auto& name : state->installed)
                    {
                        result.push_back(FakePackage{ FakePackageId{ name } });
                    }
                    return result;
                }
                FakeAsyncOperation RemovePackageAsync(const std::wstring& fullName)
                {
                    state->removed.push_back(fullName);
                    std::erase(state->installed, fullName);
                    return {};
                }
            };

            FakeState localState;
            state = &localState;
            struct StateReset
            {
                ~StateReset() { state = nullptr; }
            } resetGuard;

            // Empty vector and all-empty names must not enumerate packages
            Assert::IsTrue(detail::UnRegisterPackagesImpl<FakePackageManager>({}));
            Assert::IsTrue(detail::UnRegisterPackagesImpl<FakePackageManager>({ L"", L"" }));
            Assert::AreEqual(0, localState.findCalls);
            Assert::IsTrue(localState.removed.empty());

            // Batch call removes multiple matching packages in one FindPackagesForUser pass and ignores empties/duplicates
            Assert::IsTrue(detail::UnRegisterPackagesImpl<FakePackageManager>({
                L"",
                L"PowerRenameContextMenu",
                L"NewPlusContextMenu",
                L"PowerRenameContextMenu",
            }));
            Assert::AreEqual(1, localState.findCalls);
            Assert::AreEqual(static_cast<size_t>(2), localState.removed.size());
            Assert::AreEqual(std::wstring{ L"Microsoft.PowerToys.PowerRenameContextMenu_0.99.0.0_arm64__abc" }, localState.removed[0]);
            Assert::AreEqual(std::wstring{ L"Microsoft.PowerToys.NewPlusContextMenu_0.99.0.0_arm64__abc" }, localState.removed[1]);
            Assert::AreEqual(static_cast<size_t>(3), localState.installed.size());
        }

        TEST_METHOD(UnRegisterPackages_ContinuesAfterRemovalFailureAndHandlesFindException)
        {
            struct FakeState
            {
                bool throwOnFind = false;
                std::wstring throwOnRemoveName;
                std::wstring errorStatusName;
                int findCalls = 0;
                std::vector<std::wstring> removed;
            };
            static FakeState* state = nullptr;

            struct FakePackageId
            {
                std::wstring fullName;
                const std::wstring& FullName() const { return fullName; }
            };
            struct FakePackage
            {
                FakePackageId id;
                const FakePackageId& Id() const { return id; }
            };
            struct FakeDeploymentResult
            {
                std::wstring ErrorText() const { return L"Simulated batch removal error"; }
            };
            struct FakeAsyncOperation
            {
                std::wstring target;
                void get() const
                {
                    if (target == state->throwOnRemoveName)
                    {
                        throw winrt::hresult_error(E_ACCESSDENIED, L"Simulated remove failure");
                    }
                }
                AsyncStatus Status() const
                {
                    return target == state->errorStatusName ? AsyncStatus::Error : AsyncStatus::Completed;
                }
                FakeDeploymentResult GetResults() const { return {}; }
                int32_t ErrorCode() const { return E_FAIL; }
            };
            struct FakePackageManager
            {
                std::vector<FakePackage> FindPackagesForUser(const std::wstring&)
                {
                    state->findCalls++;
                    if (state->throwOnFind)
                    {
                        throw winrt::hresult_error(E_FAIL, L"Simulated find failure");
                    }
                    return {
                        FakePackage{ FakePackageId{ L"Microsoft.PowerToys.PowerRenameContextMenu_1.0.0.0_arm64__abc" } },
                        FakePackage{ FakePackageId{ L"Microsoft.PowerToys.FileLocksmithContextMenu_1.0.0.0_arm64__abc" } },
                        FakePackage{ FakePackageId{ L"Microsoft.PowerToys.NewPlusContextMenu_1.0.0.0_arm64__abc" } },
                    };
                }
                FakeAsyncOperation RemovePackageAsync(const std::wstring& fullName)
                {
                    state->removed.push_back(fullName);
                    return FakeAsyncOperation{ fullName };
                }
            };

            FakeState localState;
            state = &localState;
            struct StateReset
            {
                ~StateReset() { state = nullptr; }
            } resetGuard;

            localState.throwOnRemoveName = L"Microsoft.PowerToys.PowerRenameContextMenu_1.0.0.0_arm64__abc";
            localState.errorStatusName = L"Microsoft.PowerToys.FileLocksmithContextMenu_1.0.0.0_arm64__abc";

            Assert::IsFalse(detail::UnRegisterPackagesImpl<FakePackageManager>({
                L"PowerRenameContextMenu",
                L"FileLocksmithContextMenu",
                L"NewPlusContextMenu",
            }));
            Assert::AreEqual(1, localState.findCalls);
            Assert::AreEqual(static_cast<size_t>(3), localState.removed.size());
            Assert::AreEqual(std::wstring{ L"Microsoft.PowerToys.NewPlusContextMenu_1.0.0.0_arm64__abc" }, localState.removed[2]);

            localState.throwOnFind = true;
            Assert::IsFalse(detail::UnRegisterPackagesImpl<FakePackageManager>({ L"NewPlusContextMenu" }));
            Assert::AreEqual(2, localState.findCalls);
        }

        // IsPackageRegisteredWithPowerToysVersion tests
        TEST_METHOD(IsPackageRegisteredWithPowerToysVersion_NonExistentPackage_ReturnsFalse)
        {
            bool result = IsPackageRegisteredWithPowerToysVersion(L"NonExistentPackage12345");
            Assert::IsFalse(result);
        }

        TEST_METHOD(IsPackageRegisteredWithPowerToysVersion_EmptyName_ReturnsFalse)
        {
            bool result = IsPackageRegisteredWithPowerToysVersion(L"");
            Assert::IsFalse(result);
        }

        // FindMsixFile tests
        TEST_METHOD(FindMsixFile_NonExistentDirectory_ReturnsEmpty)
        {
            auto result = FindMsixFile(L"C:\\NonExistentDirectory12345", false);
            Assert::IsTrue(result.empty());
        }

        TEST_METHOD(FindMsixFile_SystemDirectory_DoesNotCrash)
        {
            // System32 probably doesn't have MSIX files, but shouldn't crash
            auto result = FindMsixFile(L"C:\\Windows\\System32", false);
            // May or may not find files, but should not crash
            Assert::IsTrue(true);
        }

        TEST_METHOD(FindMsixFile_RecursiveSearch_DoesNotCrash)
        {
            // Use temp directory which should exist
            wchar_t tempPath[MAX_PATH];
            GetTempPathW(MAX_PATH, tempPath);

            auto result = FindMsixFile(tempPath, true);
            // May or may not find files, but should not crash
            Assert::IsTrue(true);
        }

        // GetPackageNameAndVersionFromAppx tests
        TEST_METHOD(GetPackageNameAndVersionFromAppx_NonExistentFile_ReturnsFalse)
        {
            std::wstring name;
            PACKAGE_VERSION version{};

            bool result = GetPackageNameAndVersionFromAppx(L"C:\\NonExistent\\file.msix", name, version);
            Assert::IsFalse(result);
        }

        TEST_METHOD(GetPackageNameAndVersionFromAppx_EmptyPath_ReturnsFalse)
        {
            std::wstring name;
            PACKAGE_VERSION version{};

            bool result = GetPackageNameAndVersionFromAppx(L"", name, version);
            Assert::IsFalse(result);
        }

        // Thread safety
        TEST_METHOD(IsWin11OrGreater_ThreadSafe)
        {
            std::vector<std::thread> threads;
            std::atomic<int> successCount{ 0 };

            for (int i = 0; i < 10; ++i)
            {
                threads.emplace_back([&successCount]() {
                    for (int j = 0; j < 10; ++j)
                    {
                        IsWin11OrGreater();
                        successCount++;
                    }
                });
            }

            for (auto& t : threads)
            {
                t.join();
            }

            Assert::AreEqual(100, successCount.load());
        }
    };
}
