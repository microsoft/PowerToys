#include "pch.h"

// Suppressing 26466 - Don't use static_cast downcasts - in CppUnitTest.h
#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include "MockedInput.h"
#include "TestHelpers.h"
#include <common/interop/shared_constants.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/KeyboardEventHandlers.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/KeyboardManager.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/State.h>
#include <keyboardmanager/common/KeyboardManagerConstants.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (EngineSuspensionTests)
    {
    private:
        KeyboardManagerInput::MockedInput mockedInputHandler;
        State testState;

        static std::wstring MakeUniqueEventName(const wchar_t* suffix)
        {
            static std::atomic<uint64_t> counter{ 0 };
            return L"PowerToys_KeyboardManager_EngineTest_" + std::wstring(suffix) + L"_" +
                   std::to_wstring(GetCurrentProcessId()) + L"_" +
                   std::to_wstring(++counter);
        }

        void SendKey(WORD vk, bool keyUp)
        {
            std::vector<INPUT> inputs{
                { .type = INPUT_KEYBOARD, .ki = { .wVk = vk, .dwFlags = keyUp ? static_cast<DWORD>(KEYEVENTF_KEYUP) : 0 } },
            };
            mockedInputHandler.SendVirtualInput(inputs);
        }

    public:
        TEST_METHOD_INITIALIZE(InitializeTestEnv)
        {
            TestHelpers::ResetTestEnv(mockedInputHandler, testState);
        }

        TEST_METHOD (IsEditorSuspended_ShouldPreserveSuspensionAcrossOverlappingWinUIOwners)
        {
            const std::wstring suspendEventName = MakeUniqueEventName(L"OverlapWinUI");
            const std::wstring classicEventName = MakeUniqueEventName(L"ClassicUnused");
            HANDLE classicEvent = CreateEventW(nullptr, TRUE, FALSE, classicEventName.c_str());
            Assert::IsNotNull(classicEvent);

            Assert::IsFalse(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            HANDLE owner1 = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(owner1);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            HANDLE owner2 = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(owner2);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            // Closing the first owner must leave the engine suspended while the second owner stays open.
            CloseHandle(owner1);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            // Closing the final owner destroys the named kernel object and resumes the engine.
            CloseHandle(owner2);
            Assert::IsFalse(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            CloseHandle(classicEvent);
        }

        TEST_METHOD (IsEditorSuspended_ShouldPreserveClassicAndWinUIOwnersIndependently)
        {
            const std::wstring suspendEventName = MakeUniqueEventName(L"WinUICoexist");
            const std::wstring classicEventName = MakeUniqueEventName(L"ClassicCoexist");
            HANDLE classicEvent = CreateEventW(nullptr, TRUE, FALSE, classicEventName.c_str());
            Assert::IsNotNull(classicEvent);

            // Classic editor active + WinUI editor acquires and releases: engine stays suspended.
            SetEvent(classicEvent);
            HANDLE winUiOwner = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(winUiOwner);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            CloseHandle(winUiOwner);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            // WinUI editor active + classic editor resets: engine still stays suspended.
            winUiOwner = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(winUiOwner);
            ResetEvent(classicEvent);
            Assert::IsTrue(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            // Closing the WinUI handle resumes the engine.
            CloseHandle(winUiOwner);
            Assert::IsFalse(KeyboardManager::IsEditorSuspended(classicEvent, suspendEventName));

            CloseHandle(classicEvent);
        }

        TEST_METHOD (SingleKeyRemap_HeldAcrossSuspendBoundary_ShouldReleaseRemappedModifierOnKeyUp)
        {
            // Remap F1 -> Left Ctrl
            testState.AddSingleKeyRemap(VK_F1, static_cast<DWORD>(VK_LCONTROL));

            const std::wstring suspendEventName = MakeUniqueEventName(L"SuspendBoundary");
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                const bool suspended = KeyboardManager::IsEditorSuspended(nullptr, suspendEventName);
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Press F1 while active -> Left Ctrl goes down, raw F1 stays up.
            SendKey(VK_F1, false);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // Open a WinUI suspend handle (simulating opening the remap dialog while F1 is held).
            HANDLE suspendOwner = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(suspendOwner);

            // Auto-repeat of F1 while suspended must not leak an unmatched raw F1 key-down.
            SendKey(VK_F1, false);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // Releasing F1 while suspended must release the remapped Left Ctrl instead of leaving it stuck down.
            SendKey(VK_F1, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // A subsequent F1 press while still suspended passes through raw.
            SendKey(VK_F1, false);
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            SendKey(VK_F1, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));

            CloseHandle(suspendOwner);
        }

        TEST_METHOD (SingleKeyRemapToShortcut_HeldAcrossSuspendBoundary_ShouldReleaseAllTargetKeys)
        {
            // Remap A -> Left Ctrl + V
            Shortcut targetShortcut;
            targetShortcut.SetKey(VK_LCONTROL);
            targetShortcut.SetKey('V');
            testState.AddSingleKeyRemap('A', targetShortcut);

            bool suspended = false;
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            SendKey('A', false);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState('A'));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState('V'));

            suspended = true;
            SendKey('A', true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState('A'));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState('V'));
        }

        TEST_METHOD (SingleKeyRemap_RawKeyHeldAcrossResumeBoundary_ShouldPassMatchingKeyUpThrough)
        {
            // Remap F1 -> Left Ctrl
            testState.AddSingleKeyRemap(VK_F1, static_cast<DWORD>(VK_LCONTROL));

            const std::wstring suspendEventName = MakeUniqueEventName(L"ResumeBoundary");
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                const bool suspended = KeyboardManager::IsEditorSuspended(nullptr, suspendEventName);
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Suspend engine and press F1 raw.
            HANDLE suspendOwner = CreateEventW(nullptr, TRUE, FALSE, suspendEventName.c_str());
            Assert::IsNotNull(suspendOwner);

            SendKey(VK_F1, false);
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // Resume engine while F1 is still held.
            CloseHandle(suspendOwner);

            // Auto-repeat while still held continues passing raw without firing Left Ctrl.
            SendKey(VK_F1, false);
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // Releasing F1 after resume must pass raw F1 key-up through so F1 is not left stuck down.
            SendKey(VK_F1, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            // A fresh F1 press after release remaps to Left Ctrl normally.
            SendKey(VK_F1, false);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            SendKey(VK_F1, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
        }

        TEST_METHOD (SingleKeyRemap_StaleSuspendedPassthroughMarker_ShouldRecoverWhenKeyAlreadyUp)
        {
            testState.AddSingleKeyRemap(VK_F1, static_cast<DWORD>(VK_LCONTROL));

            bool suspended = true;
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Raw F1 down while suspended.
            SendKey(VK_F1, false);
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_F1));

            // Simulate key-up being consumed elsewhere before our hook saw it, then resume.
            mockedInputHandler.ResetKeyboardState();
            suspended = false;

            // A fresh F1 press should detect F1 is no longer down, drop the stale marker, and remap normally.
            SendKey(VK_F1, false);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_F1));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            SendKey(VK_F1, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
        }

        TEST_METHOD (AloneRemap_HeldAcrossSuspendBoundary_ShouldDrainPendingAndCombinationCleanly)
        {
            // Remap Right Ctrl (alone) -> Escape
            testState.AddSingleKeyAloneRemap(VK_RCONTROL, static_cast<DWORD>(VK_ESCAPE));

            bool suspended = false;
            int escapeInjectedCount = 0;
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                if (data->lParam->vkCode == VK_ESCAPE && (data->wParam == WM_KEYDOWN || data->wParam == WM_SYSKEYDOWN))
                {
                    ++escapeInjectedCount;
                }
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Case 1: Pending alone key held across suspension -> release while suspended clears state without firing Escape.
            SendKey(VK_RCONTROL, false);
            Assert::IsTrue(testState.IsAlonePending(VK_RCONTROL));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_RCONTROL));

            suspended = true;
            SendKey(VK_RCONTROL, true);
            Assert::IsFalse(testState.IsAlonePending(VK_RCONTROL));
            Assert::AreEqual(0, escapeInjectedCount);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_RCONTROL));

            // Case 2: Promoted combination alone key held across suspension -> release while suspended injects Right Ctrl key-up.
            suspended = false;
            SendKey(VK_RCONTROL, false);
            SendKey('A', false);
            SendKey('A', true);
            Assert::IsTrue(testState.IsAloneCombination(VK_RCONTROL));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_RCONTROL));

            suspended = true;
            SendKey(VK_RCONTROL, true);
            Assert::IsFalse(testState.IsAloneCombination(VK_RCONTROL));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_RCONTROL));
        }

        TEST_METHOD (ShortcutRemap_InvokedAcrossSuspendBoundary_ShouldReleaseTargetKeysOnKeyUp)
        {
            // Remap Left Ctrl + A -> Left Alt + B
            Shortcut src;
            src.SetKey(VK_LCONTROL);
            src.SetKey('A');
            Shortcut dest;
            dest.SetKey(VK_LMENU);
            dest.SetKey('B');
            testState.AddOSLevelShortcut(src, dest);

            bool suspended = false;
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Invoke shortcut while active.
            SendKey(VK_LCONTROL, false);
            SendKey('A', false);
            Assert::IsTrue(testState.CheckShortcutRemapInvoked(std::nullopt));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LMENU));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState('B'));

            // Suspend while shortcut is still held, then release A and Left Ctrl.
            suspended = true;
            SendKey('A', true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState('B'));

            SendKey(VK_LCONTROL, true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LMENU));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            Assert::IsFalse(testState.CheckShortcutRemapInvoked(std::nullopt));
        }

        TEST_METHOD (ModifierHeldWhileSuspended_ThenUsedInShortcutAfterResume_ShouldReleaseShortcutCleanly)
        {
            // Remap Left Ctrl + A -> Left Alt + B
            Shortcut src;
            src.SetKey(VK_LCONTROL);
            src.SetKey('A');
            Shortcut dest;
            dest.SetKey(VK_LMENU);
            dest.SetKey('B');
            testState.AddOSLevelShortcut(src, dest);

            bool suspended = true;
            mockedInputHandler.SetHookProc([&](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::HandleKeyboardHookEvent(mockedInputHandler, data, testState, suspended);
            });

            // Hold Left Ctrl while suspended, then resume and press A to invoke the shortcut.
            SendKey(VK_LCONTROL, false);
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));

            suspended = false;
            SendKey('A', false);
            Assert::IsTrue(testState.CheckShortcutRemapInvoked(std::nullopt));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState(VK_LMENU));
            Assert::IsTrue(mockedInputHandler.GetVirtualKeyState('B'));

            // Releasing Left Ctrl must still reach the invoked shortcut handler and release Alt + B.
            SendKey(VK_LCONTROL, true);
            SendKey('A', true);
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LMENU));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState('B'));
            Assert::IsFalse(mockedInputHandler.GetVirtualKeyState(VK_LCONTROL));
            Assert::IsFalse(testState.CheckShortcutRemapInvoked(std::nullopt));
        }
    };
}
