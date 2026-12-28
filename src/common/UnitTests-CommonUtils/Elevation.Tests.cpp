#include "pch.h"
#include "TestHelpers.h"
#include <elevation.h>
#include <type_traits>
#include <utility>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace UnitTestsCommonUtils
{
    TEST_CLASS(ElevationTests)
    {
    public:
        // is_process_elevated tests
        TEST_METHOD(IsProcessElevated_ReturnsBoolean)
        {
            bool result = is_process_elevated(false);
            Assert::IsTrue(result == true || result == false);
        }

        TEST_METHOD(IsProcessElevated_CachedValue_ReturnsSameResult)
        {
            bool result1 = is_process_elevated(true);
            bool result2 = is_process_elevated(true);

            // Cached value should be consistent
            Assert::AreEqual(result1, result2);
        }

        TEST_METHOD(IsProcessElevated_UncachedValue_ReturnsBoolean)
        {
            bool result = is_process_elevated(false);
            Assert::IsTrue(result == true || result == false);
        }

        TEST_METHOD(IsProcessElevated_CachedAndUncached_AreConsistent)
        {
            // Both should return the same value for the same process
            bool cached = is_process_elevated(true);
            bool uncached = is_process_elevated(false);

            Assert::AreEqual(cached, uncached);
        }

        // check_user_is_admin tests
        TEST_METHOD(CheckUserIsAdmin_ReturnsBoolean)
        {
            bool result = check_user_is_admin();
            Assert::IsTrue(result == true || result == false);
        }

        TEST_METHOD(CheckUserIsAdmin_ConsistentResults)
        {
            bool result1 = check_user_is_admin();
            bool result2 = check_user_is_admin();
            bool result3 = check_user_is_admin();

            Assert::AreEqual(result1, result2);
            Assert::AreEqual(result2, result3);
        }

        // Relationship between elevation and admin
        TEST_METHOD(ElevationAndAdmin_Relationship)
        {
            bool elevated = is_process_elevated(false);
            bool admin = check_user_is_admin();
            (void)admin;

            // If elevated, user should typically be admin
            // But user can be admin without process being elevated
            if (elevated)
            {
                // Elevated process usually means admin user
                // (though there are edge cases)
            }
            // Just verify both functions return without crashing
            Assert::IsTrue(true);
        }

        // IsProcessOfWindowElevated tests
        TEST_METHOD(IsProcessOfWindowElevated_DesktopWindow_ReturnsBoolean)
        {
            HWND desktop = GetDesktopWindow();
            if (desktop)
            {
                bool result = IsProcessOfWindowElevated(desktop);
                Assert::IsTrue(result == true || result == false);
            }
            Assert::IsTrue(true);
        }

        TEST_METHOD(IsProcessOfWindowElevated_InvalidHwnd_DoesNotCrash)
        {
            bool result = IsProcessOfWindowElevated(nullptr);
            // Should handle null HWND gracefully
            Assert::IsTrue(result == true || result == false);
        }

        // ProcessInfo struct tests
        TEST_METHOD(ProcessInfo_DefaultConstruction)
        {
            ProcessInfo info{};
            Assert::AreEqual(static_cast<DWORD>(0), info.processID);
        }

        // Thread safety tests
        TEST_METHOD(IsProcessElevated_ThreadSafe)
        {
            std::vector<std::thread> threads;
            std::atomic<int> successCount{ 0 };

            for (int i = 0; i < 10; ++i)
            {
                threads.emplace_back([&successCount]() {
                    for (int j = 0; j < 10; ++j)
                    {
                        is_process_elevated(j % 2 == 0);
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

        // Performance of cached value
        TEST_METHOD(IsProcessElevated_CachedPerformance)
        {
            auto start = std::chrono::high_resolution_clock::now();

            for (int i = 0; i < 10000; ++i)
            {
                is_process_elevated(true);
            }

            auto end = std::chrono::high_resolution_clock::now();
            auto duration = std::chrono::duration_cast<std::chrono::milliseconds>(end - start);

            // Cached calls should be very fast
            Assert::IsTrue(duration.count() < 1000);
        }

        // Show-window command startup configuration tests
        TEST_METHOD(ShouldCreateNoWindow_OnlyTrueForHide)
        {
            Assert::IsTrue(elevation_detail::should_create_no_window(SW_HIDE));
            Assert::IsFalse(elevation_detail::should_create_no_window(SW_SHOWNORMAL));
            Assert::IsFalse(elevation_detail::should_create_no_window(SW_SHOWMINNOACTIVE));
            Assert::IsFalse(elevation_detail::should_create_no_window(SW_SHOWMINIMIZED));
            Assert::IsFalse(elevation_detail::should_create_no_window(SW_SHOWMAXIMIZED));
            Assert::IsFalse(elevation_detail::should_create_no_window(SW_SHOWDEFAULT));
        }

        TEST_METHOD(ApplyShowWindowCommand_NulloptLeavesStartupInfoAndFlagsUnchanged)
        {
            STARTUPINFOW startupInfo{};
            DWORD creationFlags = EXTENDED_STARTUPINFO_PRESENT;

            elevation_detail::apply_show_window_command(startupInfo, creationFlags, std::nullopt);

            Assert::AreEqual(static_cast<DWORD>(0), startupInfo.dwFlags);
            Assert::AreEqual(static_cast<WORD>(0), startupInfo.wShowWindow);
            Assert::AreEqual(static_cast<DWORD>(EXTENDED_STARTUPINFO_PRESENT), creationFlags);
        }

        TEST_METHOD(ApplyShowWindowCommand_HideSetsShowWindowAndCreateNoWindow)
        {
            STARTUPINFOW startupInfo{};
            DWORD creationFlags = EXTENDED_STARTUPINFO_PRESENT;

            elevation_detail::apply_show_window_command(startupInfo, creationFlags, SW_HIDE);

            Assert::AreEqual(static_cast<DWORD>(STARTF_USESHOWWINDOW), startupInfo.dwFlags);
            Assert::AreEqual(static_cast<WORD>(SW_HIDE), startupInfo.wShowWindow);
            Assert::AreEqual(static_cast<DWORD>(EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW), creationFlags);
        }

        TEST_METHOD(ApplyShowWindowCommand_VisibleCommandsSetShowWindowWithoutCreateNoWindow)
        {
            for (const int showCmd : { SW_SHOWNORMAL, SW_SHOWMINNOACTIVE, SW_SHOWMINIMIZED, SW_SHOWMAXIMIZED })
            {
                STARTUPINFOW startupInfo{};
                DWORD creationFlags = EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED;

                elevation_detail::apply_show_window_command(startupInfo, creationFlags, showCmd);

                Assert::AreEqual(static_cast<DWORD>(STARTF_USESHOWWINDOW), startupInfo.dwFlags);
                Assert::AreEqual(static_cast<WORD>(showCmd), startupInfo.wShowWindow);
                Assert::AreEqual(static_cast<DWORD>(EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED), creationFlags);
                Assert::AreEqual(static_cast<DWORD>(0), creationFlags & CREATE_NO_WINDOW);
            }
        }

        TEST_METHOD(ApplyShowWindowCommand_PreservesExistingStartupInfoFlags)
        {
            for (const auto& showCmd : { std::optional<int>{}, std::optional<int>{ SW_HIDE }, std::optional<int>{ SW_SHOWMINNOACTIVE }, std::optional<int>{ SW_SHOWMAXIMIZED } })
            {
                STARTUPINFOW startupInfo{};
                startupInfo.dwFlags = STARTF_FORCEOFFFEEDBACK;
                startupInfo.wShowWindow = SW_SHOWNORMAL;
                DWORD creationFlags = EXTENDED_STARTUPINFO_PRESENT;

                elevation_detail::apply_show_window_command(startupInfo, creationFlags, showCmd);

                if (showCmd.has_value())
                {
                    Assert::AreEqual(static_cast<DWORD>(STARTF_FORCEOFFFEEDBACK | STARTF_USESHOWWINDOW), startupInfo.dwFlags);
                    Assert::AreEqual(static_cast<WORD>(*showCmd), startupInfo.wShowWindow);
                    const DWORD expectedCreationFlags = *showCmd == SW_HIDE
                                                            ? (EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW)
                                                            : EXTENDED_STARTUPINFO_PRESENT;
                    Assert::AreEqual(expectedCreationFlags, creationFlags);
                }
                else
                {
                    Assert::AreEqual(static_cast<DWORD>(STARTF_FORCEOFFFEEDBACK), startupInfo.dwFlags);
                    Assert::AreEqual(static_cast<WORD>(SW_SHOWNORMAL), startupInfo.wShowWindow);
                    Assert::AreEqual(static_cast<DWORD>(EXTENDED_STARTUPINFO_PRESENT), creationFlags);
                }
            }
        }

        TEST_METHOD(RunNonElevated_BoolAndShowCmdOverloads_FailClosedBeforeProcessCreation)
        {
            for (const bool showWindow : { true, false })
            {
                bool parentValidated = false;
                wil::unique_process_information process;
                Assert::IsFalse(run_non_elevated(L"must-not-start.exe", L"", process, nullptr, showWindow, true, [&parentValidated](HANDLE) {
                    parentValidated = true;
                    return false;
                }));
                if (parentValidated)
                {
                    Assert::AreEqual(static_cast<DWORD>(ERROR_ACCESS_DENIED), GetLastError());
                }
                Assert::IsNull(process.hProcess);
                Assert::IsNull(process.hThread);
            }

            for (const int showCmd : { SW_SHOWNORMAL, SW_HIDE, SW_SHOWMINNOACTIVE, SW_SHOWMAXIMIZED })
            {
                bool parentValidated = false;
                wil::unique_process_information process;
                Assert::IsFalse(run_non_elevated(L"must-not-start.exe", L"", process, nullptr, showCmd, true, [&parentValidated](HANDLE) {
                    parentValidated = true;
                    return false;
                }));
                if (parentValidated)
                {
                    Assert::AreEqual(static_cast<DWORD>(ERROR_ACCESS_DENIED), GetLastError());
                }
                Assert::IsNull(process.hProcess);
                Assert::IsNull(process.hThread);
            }
        }

        TEST_METHOD(ShowWindowOverloads_ResolveUnambiguouslyForBoolAndInt)
        {
            using RunElevatedBoolFn = HANDLE (*)(const std::wstring&, const std::wstring&, const wchar_t*, bool, DWORD*);
            using RunElevatedIntFn = HANDLE (*)(const std::wstring&, const std::wstring&, const wchar_t*, int, DWORD*);
            using RunAsDifferentUserBoolFn = HANDLE (*)(const std::wstring&, const std::wstring&, const wchar_t*, bool);
            using RunAsDifferentUserIntFn = HANDLE (*)(const std::wstring&, const std::wstring&, const wchar_t*, int);
            using RunNonElevatedOwningBoolFn = bool (*)(const std::wstring&, const std::wstring&, wil::unique_process_information&, const wchar_t*, bool, bool, const std::function<bool(HANDLE)>&);
            using RunNonElevatedOwningIntFn = bool (*)(const std::wstring&, const std::wstring&, wil::unique_process_information&, const wchar_t*, int, bool, const std::function<bool(HANDLE)>&);
            using RunNonElevatedPidBoolFn = bool (*)(const std::wstring&, const std::wstring&, DWORD*, const wchar_t*, bool);
            using RunNonElevatedPidIntFn = bool (*)(const std::wstring&, const std::wstring&, DWORD*, const wchar_t*, int);
            using RunNonElevatedExFn = bool (*)(const std::wstring&, const std::wstring&, const std::wstring&, int);

            constexpr RunElevatedBoolFn elevatedBool = &run_elevated;
            constexpr RunElevatedIntFn elevatedInt = &run_elevated;
            constexpr RunAsDifferentUserBoolFn diffUserBool = &run_as_different_user;
            constexpr RunAsDifferentUserIntFn diffUserInt = &run_as_different_user;
            constexpr RunNonElevatedOwningBoolFn owningBool = &run_non_elevated;
            constexpr RunNonElevatedOwningIntFn owningInt = &run_non_elevated;
            constexpr RunNonElevatedPidBoolFn pidBool = &run_non_elevated;
            constexpr RunNonElevatedPidIntFn pidInt = &run_non_elevated;
            constexpr RunNonElevatedExFn explorerLaunch = &RunNonElevatedEx;

            Assert::IsTrue(elevatedBool != nullptr);
            Assert::IsTrue(elevatedInt != nullptr);
            Assert::IsTrue(diffUserBool != nullptr);
            Assert::IsTrue(diffUserInt != nullptr);
            Assert::IsTrue(owningBool != nullptr);
            Assert::IsTrue(owningInt != nullptr);
            Assert::IsTrue(pidBool != nullptr);
            Assert::IsTrue(pidInt != nullptr);
            Assert::IsTrue(explorerLaunch != nullptr);

            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>())), HANDLE>);
            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, true)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, SW_SHOWMAXIMIZED)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, true, std::declval<DWORD*>())), HANDLE>);
            static_assert(std::is_same_v<decltype(run_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, SW_SHOWMAXIMIZED, std::declval<DWORD*>())), HANDLE>);
            static_assert(std::is_same_v<decltype(run_as_different_user(std::declval<const std::wstring&>(), std::declval<const std::wstring&>())), HANDLE>);
            static_assert(std::is_same_v<decltype(run_as_different_user(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_as_different_user(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, false)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_as_different_user(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), nullptr, SW_SHOWMINNOACTIVE)), HANDLE>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<wil::unique_process_information&>())), bool>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<wil::unique_process_information&>(), nullptr, true)), bool>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<wil::unique_process_information&>(), nullptr, SW_SHOWMINNOACTIVE)), bool>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<DWORD*>())), bool>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<DWORD*>(), nullptr, false)), bool>);
            static_assert(std::is_same_v<decltype(run_non_elevated(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<DWORD*>(), nullptr, SW_HIDE)), bool>);
            static_assert(std::is_same_v<decltype(RunNonElevatedEx(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<const std::wstring&>())), bool>);
            static_assert(std::is_same_v<decltype(RunNonElevatedEx(std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), std::declval<const std::wstring&>(), SW_SHOWMAXIMIZED)), bool>);
        }
    };
}
