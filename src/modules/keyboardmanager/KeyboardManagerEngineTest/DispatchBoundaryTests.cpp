#include "pch.h"

#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include "MockedInput.h"
#include "TestHelpers.h"
#include <keyboardmanager/KeyboardManagerEngineLibrary/KeyboardEventHandlers.h>
#include <keyboardmanager/common/Helpers.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (DispatchBoundaryTests)
    {
        KeyboardManagerInput::MockedInput input;
        State state;
        std::vector<std::vector<INPUT>> batches;

        static Shortcut Chord(DWORD action)
        {
            Shortcut shortcut;
            shortcut.SetKey(VK_LCONTROL);
            shortcut.SetKey(action);
            return shortcut;
        }

        void Reset()
        {
            TestHelpers::ResetTestEnv(input, state);
            state.ClearAllAloneKeyState();
            batches.clear();
            input.SetHookProc([this](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::DispatchRemappingEvent(input, data, state);
            });
            input.SetSendVirtualInputShouldFail([this](const std::vector<INPUT>& events) {
                batches.push_back(events);
                return false;
            });
        }

        void Send(WORD key, bool down = true, ULONG_PTR extraInfo = 0)
        {
            Assert::IsTrue(input.SendVirtualInput({
                { .type = INPUT_KEYBOARD, .ki = { .wVk = key, .dwFlags = down ? 0UL : KEYEVENTF_KEYUP, .dwExtraInfo = extraInfo } },
            }));
        }

        size_t UnicodeDowns() const
        {
            size_t result = 0;
            for (const auto& batch : batches)
            {
                for (const auto& event : batch)
                {
                    if ((event.ki.dwFlags & (KEYEVENTF_UNICODE | KEYEVENTF_KEYUP)) == KEYEVENTF_UNICODE)
                    {
                        ++result;
                    }
                }
            }
            return result;
        }

        void AllReleased()
        {
            for (int key = 0; key < 256; ++key)
            {
                Assert::IsFalse(input.GetVirtualKeyState(key));
            }
        }

    public:
        TEST_METHOD (SuppressFlag_PrecedesAloneAndAllRemapping)
        {
            Reset();
            state.AddSingleKeyAloneRemap('A', static_cast<DWORD>('B'));
            state.AddSingleKeyRemap('A', static_cast<DWORD>('C'));
            state.AddSingleKeyToTextRemap('A', L"wrong");
            for (const bool down : { true, false })
            {
                Send('A', down, KeyboardManagerConstants::KEYBOARDMANAGER_SUPPRESS_FLAG);
                Assert::IsFalse(state.HasPendingAloneKeys());
                AllReleased();
            }
            Assert::AreEqual(size_t{ 2 }, batches.size());
            Assert::AreEqual(size_t{ 0 }, UnicodeDowns());
        }

        TEST_METHOD (Alone_PrecedesUnconditionalSingleKeyAndText)
        {
            Reset();
            state.AddSingleKeyAloneRemap('A', static_cast<DWORD>('B'));
            state.AddSingleKeyRemap('A', static_cast<DWORD>('C'));
            state.AddSingleKeyToTextRemap('A', L"wrong");
            Send('A');
            Assert::IsTrue(state.IsAlonePending('A'));
            Assert::AreEqual(size_t{ 1 }, batches.size());
            AllReleased();
            Send('A', false);
            Assert::IsFalse(state.HasPendingAloneKeys());
            Assert::AreEqual(size_t{ 3 }, batches.size());
            Assert::AreEqual(WORD{ 'B' }, batches.back()[0].ki.wVk);
            Assert::AreEqual(WORD{ 'B' }, batches.back()[1].ki.wVk);
            Assert::AreEqual(size_t{ 0 }, UnicodeDowns());
            AllReleased();
        }

        TEST_METHOD (SingleKey_PrecedesAppTextAndGlobal_ForPhysicalSource)
        {
            Reset();
            state.AddSingleKeyRemap('A', static_cast<DWORD>('B'));
            state.AddAppSpecificShortcut(L"target.exe", Chord('A'), static_cast<DWORD>('C'));
            state.AddSingleKeyToTextRemap('A', L"wrong");
            state.AddOSLevelShortcut(Chord('A'), static_cast<DWORD>('D'));
            input.SetForegroundProcess(L"target.exe");
            Send(VK_LCONTROL);
            Send('A');
            Assert::IsTrue(input.GetVirtualKeyState('B'));
            Assert::IsFalse(input.GetVirtualKeyState('A'));
            Assert::IsFalse(input.GetVirtualKeyState('C'));
            Assert::IsFalse(input.GetVirtualKeyState('D'));
            Assert::AreEqual(size_t{ 0 }, UnicodeDowns());
            Send('A', false);
            Send(VK_LCONTROL, false);
            AllReleased();
        }

        TEST_METHOD (AppThenTextThenGlobal_PriorityForCompetingMappings)
        {
            for (int winner = 0; winner < 3; ++winner)
            {
                Logger::WriteMessage((L"Dispatch winner app/text/global: " + std::to_wstring(winner)).c_str());
                Reset();
                if (winner == 0)
                {
                    state.AddAppSpecificShortcut(L"target.exe", Chord('A'), static_cast<DWORD>('B'));
                }
                if (winner < 2)
                {
                    state.AddSingleKeyToTextRemap('A', L"x");
                }
                state.AddOSLevelShortcut(Chord('A'), static_cast<DWORD>('C'));
                input.SetForegroundProcess(L"target.exe");
                Send(VK_LCONTROL);
                Send('A');
                Assert::AreEqual(winner == 0, input.GetVirtualKeyState('B'));
                Assert::AreEqual(winner == 2, input.GetVirtualKeyState('C'));
                Assert::AreEqual(winner == 1 ? size_t{ 1 } : size_t{ 0 }, UnicodeDowns());
                Send('A', false);
                Send(VK_LCONTROL, false);
                AllReleased();
            }
        }

        TEST_METHOD (SingleKeyGeneratedInput_CanInvokeShortcutButNotKeyAloneOrText)
        {
            Reset();
            state.AddSingleKeyRemap('A', static_cast<DWORD>('B'));
            state.AddSingleKeyRemap('B', static_cast<DWORD>('C'));
            state.AddSingleKeyAloneRemap('B', static_cast<DWORD>('D'));
            state.AddSingleKeyToTextRemap('B', L"wrong");
            state.AddAppSpecificShortcut(L"target.exe", Chord('B'), static_cast<DWORD>('E'));
            state.AddOSLevelShortcut(Chord('B'), static_cast<DWORD>('F'));
            input.SetForegroundProcess(L"target.exe");
            Send(VK_LCONTROL);
            Send('A');
            Assert::IsTrue(input.GetVirtualKeyState('E'));
            for (const int key : { 'A', 'B', 'C', 'D', 'F' })
            {
                Assert::IsFalse(input.GetVirtualKeyState(key));
            }
            Assert::IsFalse(state.HasPendingAloneKeys());
            Assert::AreEqual(size_t{ 0 }, UnicodeDowns());
            Send('A', false);
            Send(VK_LCONTROL, false);
            AllReleased();
        }

        TEST_METHOD (ShortcutGeneratedInput_DoesNotRecursivelyRemap)
        {
            Reset();
            state.AddOSLevelShortcut(Chord('A'), Chord('B'));
            state.AddOSLevelShortcut(Chord('B'), static_cast<DWORD>('C'));
            state.AddAppSpecificShortcut(L"target.exe", Chord('B'), static_cast<DWORD>('D'));
            state.AddSingleKeyRemap('B', static_cast<DWORD>('E'));
            state.AddSingleKeyAloneRemap('B', static_cast<DWORD>('F'));
            state.AddSingleKeyToTextRemap('B', L"wrong");
            input.SetForegroundProcess(L"target.exe");
            Send(VK_LCONTROL);
            Send('A');
            Assert::IsTrue(input.GetVirtualKeyState('B'));
            for (const int key : { 'A', 'C', 'D', 'E', 'F' })
            {
                Assert::IsFalse(input.GetVirtualKeyState(key));
            }
            Assert::IsFalse(state.HasPendingAloneKeys());
            Assert::AreEqual(size_t{ 0 }, UnicodeDowns());
            Send('A', false);
            Send(VK_LCONTROL, false);
            AllReleased();
        }

        TEST_METHOD (MouseClassification_PromotesButtonsAndWheelsButNotMoveOrRelease)
        {
            const WPARAM messages[] = {
                WM_LBUTTONDOWN, WM_RBUTTONDOWN, WM_MBUTTONDOWN, WM_XBUTTONDOWN, WM_MOUSEWHEEL, WM_MOUSEHWHEEL,
                WM_MOUSEMOVE, WM_LBUTTONUP, WM_RBUTTONUP, WM_MBUTTONUP, WM_XBUTTONUP, WM_LBUTTONDBLCLK, WM_NULL,
            };
            for (size_t row = 0; row < ARRAYSIZE(messages); ++row)
            {
                Logger::WriteMessage((L"Mouse message: " + std::to_wstring(messages[row])).c_str());
                Reset();
                state.AddSingleKeyAloneRemap(VK_RCONTROL, static_cast<DWORD>('B'));
                Send(VK_RCONTROL);
                const bool combination = KeyboardEventHandlers::IsMouseCombinationEvent(messages[row]);
                Assert::AreEqual(row < 6, combination);
                if (combination)
                {
                    KeyboardEventHandlers::PromotePendingAloneKeysToCombination(input, state);
                }
                Assert::AreEqual(combination, input.GetVirtualKeyState(VK_RCONTROL));
                Assert::AreEqual(!combination, state.IsAlonePending(VK_RCONTROL));
                Send(VK_RCONTROL, false);
                Assert::AreEqual(combination ? WORD{ VK_RCONTROL } : WORD{ 'B' }, batches.back().front().ki.wVk);
                AllReleased();
            }
        }

        TEST_METHOD (AltToBackspace_EmitsSuppressedModifierResetBeforeReplacement)
        {
            for (const WORD source : { WORD{ VK_LMENU }, WORD{ VK_RMENU } })
            {
                Logger::WriteMessage((L"Alt reset: " + std::to_wstring(source)).c_str());
                Reset();
                state.AddSingleKeyRemap(source, static_cast<DWORD>(VK_BACK));
                Send(source);
                Assert::AreEqual(size_t{ 3 }, batches.size());
                const auto& reset = batches[1][0].ki;
                Assert::AreEqual(source, reset.wVk);
                Assert::IsTrue((reset.dwFlags & KEYEVENTF_KEYUP) != 0);
                Assert::AreEqual(KeyboardManagerConstants::KEYBOARDMANAGER_SUPPRESS_FLAG, reset.dwExtraInfo);
                Assert::AreEqual(WORD{ VK_BACK }, batches[2][0].ki.wVk);
                Assert::AreEqual(KeyboardManagerConstants::KEYBOARDMANAGER_SINGLEKEY_FLAG, batches[2][0].ki.dwExtraInfo);
                Assert::IsTrue(input.GetVirtualKeyState(VK_BACK));
                Assert::IsFalse(input.GetVirtualKeyState(source));
                Send(source, false);
                Assert::IsTrue((batches.back()[0].ki.dwFlags & KEYEVENTF_KEYUP) != 0);
                AllReleased();
            }
        }

        TEST_METHOD (SendTextInput_EmitsExactUnicodePairsAndShiftEnterBatches)
        {
            struct Row
            {
                std::wstring text;
                std::wstring normalized;
            };
            const Row rows[] = {
                { L"", L"" }, { L"aaa", L"aaa" }, { L" \t  ", L" \t  " },
                { L"\u4e2d\u00e9\xd83d\xde00", L"\u4e2d\u00e9\xd83d\xde00" },
                { L"\r", L"\n" }, { L"\n", L"\n" }, { L"\r\n", L"\n" },
                { L"a\r\nb\rc\n\n", L"a\nb\nc\n\n" },
            };
            for (const auto& row : rows)
            {
                Logger::WriteMessage((L"Text UTF-16 units: " + std::to_wstring(row.text.size())).c_str());
                Reset();
                Helpers::SendTextInput(row.text, input);
                Assert::AreEqual(row.normalized.size(), batches.size());
                for (size_t i = 0; i < row.normalized.size(); ++i)
                {
                    const auto& batch = batches[i];
                    const bool newline = row.normalized[i] == L'\n';
                    Assert::AreEqual(newline ? size_t{ 4 } : size_t{ 2 }, batch.size());
                    for (size_t event = 0; event < batch.size(); ++event)
                    {
                        const auto& actual = batch[event];
                        Assert::AreEqual(DWORD{ INPUT_KEYBOARD }, actual.type);
                        Assert::AreEqual(KeyboardManagerConstants::KEYBOARDMANAGER_SHORTCUT_FLAG, actual.ki.dwExtraInfo);
                        if (newline)
                        {
                            const WORD key = event == 0 || event == 3 ? VK_SHIFT : VK_RETURN;
                            Assert::AreEqual(key, actual.ki.wVk);
                            Assert::AreEqual(static_cast<WORD>(MapVirtualKeyW(key, MAPVK_VK_TO_VSC)), actual.ki.wScan);
                            Assert::AreEqual(event >= 2 ? DWORD{ KEYEVENTF_KEYUP } : DWORD{ 0 }, actual.ki.dwFlags);
                        }
                        else
                        {
                            Assert::AreEqual(WORD{ 0 }, actual.ki.wVk);
                            Assert::AreEqual(static_cast<WORD>(row.normalized[i]), actual.ki.wScan);
                            Assert::AreEqual(DWORD{ KEYEVENTF_UNICODE } | (event == 1 ? KEYEVENTF_KEYUP : 0), actual.ki.dwFlags);
                        }
                    }
                }
                AllReleased();
            }
        }
    };
}
