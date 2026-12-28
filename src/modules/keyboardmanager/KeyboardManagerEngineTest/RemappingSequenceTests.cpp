#include "pch.h"

#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include "MockedInput.h"
#include "TestHelpers.h"
#include <common/interop/shared_constants.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/KeyboardEventHandlers.h>
#include <keyboardmanager/KeyboardManagerEngineLibrary/State.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RemappingLogicTests
{
    TEST_CLASS (RemappingSequenceTests)
    {
        struct KeyEvent
        {
            DWORD key;
            bool down;
        };

        KeyboardManagerInput::MockedInput input;
        State state;
        std::vector<KeyEvent> generated;

        static Shortcut Chord(DWORD modifier, DWORD action)
        {
            Shortcut result;
            result.SetKey(modifier);
            result.SetKey(action);
            return result;
        }

        void Reset()
        {
            TestHelpers::ResetTestEnv(input, state);
            generated.clear();
            input.SetSendVirtualInputTestHandler([this](LowlevelKeyboardEvent* data) {
                const auto flag = data->lParam->dwExtraInfo;
                if (flag == KeyboardManagerConstants::KEYBOARDMANAGER_SINGLEKEY_FLAG ||
                    flag == KeyboardManagerConstants::KEYBOARDMANAGER_SHORTCUT_FLAG)
                {
                    generated.push_back({ data->lParam->vkCode, data->wParam == WM_KEYDOWN || data->wParam == WM_SYSKEYDOWN });
                }
                return false;
            });
            input.SetHookProc([this](LowlevelKeyboardEvent* data) {
                return KeyboardEventHandlers::DispatchRemappingEvent(input, data, state);
            });
        }

        void Send(WORD key, bool down = true)
        {
            Assert::IsTrue(input.SendVirtualInput({
                { .type = INPUT_KEYBOARD, .ki = { .wVk = key, .dwFlags = down ? 0UL : KEYEVENTF_KEYUP } },
            }));
        }

        void KeyState(DWORD key, bool down)
        {
            const auto message = L"Unexpected state for VK " + std::to_wstring(key);
            Assert::AreEqual(down, input.GetVirtualKeyState(key), message.c_str());
        }

        void AllReleased()
        {
            for (int key = 0; key < 256; ++key)
            {
                KeyState(key, false);
            }
        }

        void Sequence(const std::vector<KeyEvent>& expected)
        {
            size_t next = 0;
            for (const auto& event : generated)
            {
                if (next < expected.size() && event.key == expected[next].key && event.down == expected[next].down)
                {
                    ++next;
                }
            }
            const auto message = L"Missing ordered generated event at index " + std::to_wstring(next);
            Assert::AreEqual(expected.size(), next, message.c_str());
        }

        void EventCount(DWORD key, bool down, int expected)
        {
            int count = 0;
            for (const auto& event : generated)
            {
                if (event.key == key && event.down == down)
                {
                    ++count;
                }
            }
            Assert::AreEqual(expected, count);
        }

        void ExactSequence(const std::vector<KeyEvent>& expected)
        {
            Assert::AreEqual(expected.size(), generated.size());
            for (size_t index = 0; index < expected.size(); ++index)
            {
                const auto message = L"Unexpected generated event at index " + std::to_wstring(index);
                Assert::AreEqual(expected[index].key, generated[index].key, message.c_str());
                Assert::AreEqual(expected[index].down, generated[index].down, message.c_str());
            }
        }

        void Release(WORD modifier, WORD action, bool modifierFirst)
        {
            Send(modifierFirst ? modifier : action, false);
            Send(modifierFirst ? action : modifier, false);
        }

        void Row(const std::wstring& name)
        {
            Logger::WriteMessage(name.c_str());
        }

    public:
        TEST_METHOD (ExactManualAppMappings_MatchAndPassThrough_WithRepeatsAndBothReleaseOrders)
        {
            const WORD rows[][4] = {
                { VK_LCONTROL, 'A', VK_LCONTROL, 'V' },
                { VK_LWIN, 'A', VK_LCONTROL, 'V' },
                { VK_LCONTROL, 'V', VK_LWIN, 'A' },
                { VK_LWIN, 'A', VK_LWIN, 'F' },
                { VK_LCONTROL, 'A', 0, 'B' },
                { VK_LCONTROL, 'A', 0, VK_LWIN },
                { VK_LWIN, 'A', 0, 'B' },
            };
            for (const auto& app : { L"msedge.exe", L"windowsterminal.exe" })
            {
                for (const auto& row : rows)
                {
                    for (const bool matching : { false, true })
                    {
                        for (const bool modifierFirst : { false, true })
                        {
                            for (const bool repeat : { false, true })
                            {
                                Row(std::wstring{ L"Exact app " } + app + L" " + std::to_wstring(row[0]) + L"+" +
                                    std::to_wstring(row[1]) + L" -> " + std::to_wstring(row[2]) + L"+" +
                                    std::to_wstring(row[3]) + L", matching " + std::to_wstring(matching) +
                                    L", modifier first " + std::to_wstring(modifierFirst) + L", repeat " + std::to_wstring(repeat));
                                Reset();
                                if (row[2] == 0)
                                {
                                    state.AddAppSpecificShortcut(app, Chord(row[0], row[1]), static_cast<DWORD>(row[3]));
                                }
                                else
                                {
                                    state.AddAppSpecificShortcut(app, Chord(row[0], row[1]), Chord(row[2], row[3]));
                                }
                                input.SetForegroundProcess(matching ? app : L"unrelated.exe");
                                Send(row[0]);
                                Send(row[1]);
                                if (repeat)
                                {
                                    Send(row[1]);
                                }
                                KeyState(row[1], !matching);
                                KeyState(row[3], matching);
                                if (matching)
                                {
                                    if (row[2] != 0)
                                    {
                                        KeyState(row[2], true);
                                    }
                                    EventCount(row[3], true, repeat ? 2 : 1);
                                }
                                else
                                {
                                    KeyState(row[0], true);
                                    Assert::IsTrue(generated.empty());
                                }
                                Release(row[0], row[1], modifierFirst);
                                if (matching)
                                {
                                    Sequence({ { row[3], true }, { row[3], false } });
                                    EventCount(row[3], false, 1);
                                }
                                else
                                {
                                    Assert::IsTrue(generated.empty());
                                }
                                AllReleased();
                            }
                        }
                    }
                }
            }
        }

        TEST_METHOD (SingleKey_ModifierAndWindowsMappings_PreserveRepeatsAndRelease)
        {
            // A -> B already has a complete down/up characterization in SingleKeyRemappingTests.
            const WORD rows[][2] = {
                { VK_LCONTROL, 'A' },
                { 'A', VK_LCONTROL },
                { VK_LWIN, 'B' },
                { 'B', VK_LWIN },
            };
            for (const auto& row : rows)
            {
                Row(L"Single key " + std::to_wstring(row[0]) + L" -> " + std::to_wstring(row[1]));
                Reset();
                state.AddSingleKeyRemap(row[0], static_cast<DWORD>(row[1]));
                Send(row[0]);
                KeyState(row[0], false);
                KeyState(row[1], true);
                Send(row[0]);
                KeyState(row[1], true);
                EventCount(row[1], true, 2);
                Send(row[0], false);
                Sequence({ { row[1], true }, { row[1], true }, { row[1], false } });
                AllReleased();
            }
        }

        TEST_METHOD (DisabledKeys_SuppressDownRepeatAndUp)
        {
            for (const WORD source : { static_cast<WORD>('A'), static_cast<WORD>(VK_LWIN) })
            {
                Row(L"Disabled key " + std::to_wstring(source));
                Reset();
                state.AddSingleKeyRemap(source, CommonSharedConstants::VK_DISABLED);
                Send(source);
                KeyState(source, false);
                Send(source);
                KeyState(source, false);
                Send(source, false);
                Assert::IsTrue(generated.empty());
                AllReleased();
            }
        }

        TEST_METHOD (KeyToShortcut_EmitsModifierBeforeActionAndReleasesInReverse)
        {
            const WORD rows[][3] = {
                { 'A', VK_LCONTROL, 'V' },
                { 'B', VK_LWIN, 'A' },
            };
            for (const auto& row : rows)
            {
                for (const bool repeat : { false, true })
                {
                    Row(L"Key to shortcut " + std::to_wstring(row[0]) + L", repeat " + std::to_wstring(repeat));
                    Reset();
                    state.AddSingleKeyRemap(row[0], Chord(row[1], row[2]));
                    const int downCount = repeat ? 3 : 1;
                    std::vector<KeyEvent> expected;
                    for (int down = 0; down < downCount; ++down)
                    {
                        Send(row[0]);
                        KeyState(row[0], false);
                        KeyState(row[1], true);
                        KeyState(row[2], true);
                        expected.push_back({ row[1], true });
                        expected.push_back({ row[2], true });
                        EventCount(row[1], true, down + 1);
                        EventCount(row[2], true, down + 1);
                        EventCount(row[1], false, 0);
                        EventCount(row[2], false, 0);
                    }
                    Send(row[0], false);
                    expected.push_back({ row[2], false });
                    expected.push_back({ row[1], false });
                    ExactSequence(expected);
                    EventCount(row[0], true, 0);
                    EventCount(row[0], false, 0);
                    EventCount(row[1], true, downCount);
                    EventCount(row[2], true, downCount);
                    EventCount(row[2], false, 1);
                    EventCount(row[1], false, 1);
                    AllReleased();
                }
            }
        }

        TEST_METHOD (ShortcutToShortcut_EmitsCompleteChord_ForBothReleaseOrders)
        {
            const WORD rows[][4] = {
                { VK_LCONTROL, 'A', VK_LCONTROL, 'V' },
                { VK_LWIN, 'A', VK_LCONTROL, 'V' },
                { VK_LCONTROL, 'V', VK_LWIN, 'A' },
                { VK_LWIN, 'A', VK_LWIN, VK_F12 },
            };
            for (const auto& row : rows)
            {
                for (const bool modifierFirst : { false, true })
                {
                    Row(L"Shortcut " + std::to_wstring(row[0]) + L"+" + std::to_wstring(row[1]) +
                        L" -> " + std::to_wstring(row[2]) + L"+" + std::to_wstring(row[3]) +
                        L", modifier first " + std::to_wstring(modifierFirst));
                    Reset();
                    state.AddOSLevelShortcut(Chord(row[0], row[1]), Chord(row[2], row[3]));
                    Send(row[0]);
                    Send(row[1]);
                    KeyState(row[1], false);
                    KeyState(row[2], true);
                    KeyState(row[3], true);
                    if (row[0] != row[2])
                    {
                        KeyState(row[0], false);
                        Sequence({ { row[2], true }, { row[3], true } });
                    }
                    Release(row[0], row[1], modifierFirst);
                    Sequence({ { row[3], true }, { row[3], false }, { row[2], false } });
                    EventCount(row[3], true, 1);
                    EventCount(row[3], false, 1);
                    AllReleased();
                }
            }
        }

        TEST_METHOD (ShortcutToKey_ReleasesTarget_ForBothReleaseOrders)
        {
            const WORD rows[][3] = {
                { VK_LCONTROL, 'A', 'B' },
                { VK_LCONTROL, 'A', VK_LWIN },
                { VK_LWIN, 'A', 'B' },
            };
            for (const auto& row : rows)
            {
                for (const bool modifierFirst : { false, true })
                {
                    Row(L"Shortcut to key " + std::to_wstring(row[0]) + L" -> " + std::to_wstring(row[2]) +
                        L", modifier first " + std::to_wstring(modifierFirst));
                    Reset();
                    state.AddOSLevelShortcut(Chord(row[0], row[1]), static_cast<DWORD>(row[2]));
                    Send(row[0]);
                    Send(row[1]);
                    KeyState(row[0], false);
                    KeyState(row[1], false);
                    KeyState(row[2], true);
                    Release(row[0], row[1], modifierFirst);
                    Sequence({ { row[2], true }, { row[2], false } });
                    EventCount(row[2], true, 1);
                    EventCount(row[2], false, 1);
                    AllReleased();
                }
            }
        }

        TEST_METHOD (HeldModifier_SwitchesMappingsAndRepeatsWithoutReleasingTargetModifier)
        {
            for (const WORD modifier : { static_cast<WORD>(VK_LCONTROL), static_cast<WORD>(VK_LWIN) })
            {
                Row(L"Held modifier " + std::to_wstring(modifier));
                Reset();
                state.AddOSLevelShortcut(Chord(modifier, 'D'), Chord(VK_LCONTROL, 'A'));
                state.AddOSLevelShortcut(Chord(modifier, 'E'), Chord(VK_LCONTROL, 'V'));
                Send(modifier);
                for (const auto& row : { std::pair<WORD, WORD>{ 'D', 'A' }, { 'E', 'V' } })
                {
                    Send(row.first);
                    KeyState(row.first, false);
                    KeyState(VK_LCONTROL, true);
                    KeyState(row.second, true);
                    Send(row.first);
                    EventCount(row.second, true, 2);
                    KeyState(row.second, true);
                    Send(row.first, false);
                    KeyState(row.second, false);
                    KeyState(VK_LCONTROL, true);
                    EventCount(VK_LCONTROL, false, 0);
                }
                Send(modifier, false);
                Sequence({ { 'A', true }, { 'A', true }, { 'A', false }, { 'V', true }, { 'V', true }, { 'V', false }, { VK_LCONTROL, false } });
                AllReleased();
            }
        }

        TEST_METHOD (ScopedShortcuts_MatchPassThroughOrFallBack_ForBothReleaseOrders)
        {
            // Global only, app only, and the same source in both tables.
            for (int scope = 0; scope < 3; ++scope)
            {
                for (const bool matching : { false, true })
                {
                    // Key, shortcut and disabled target.
                    for (int target = 0; target < 3; ++target)
                    {
                        if (scope == 0 && target != 0)
                        {
                            continue;
                        }
                        for (const bool modifierFirst : { false, true })
                        {
                            Row(L"Scope " + std::to_wstring(scope) + L", matching " + std::to_wstring(matching) +
                                L", target " + std::to_wstring(target) + L", modifier first " + std::to_wstring(modifierFirst));
                            Reset();
                            const auto source = Chord(VK_LCONTROL, 'U');
                            if (scope != 1)
                            {
                                state.AddOSLevelShortcut(source, static_cast<DWORD>('C'));
                            }
                            if (scope != 0)
                            {
                                if (target == 1)
                                {
                                    state.AddAppSpecificShortcut(L"fixture.exe", source, Chord(VK_LMENU, 'B'));
                                }
                                else
                                {
                                    state.AddAppSpecificShortcut(L"fixture.exe", source, target == 0 ? static_cast<DWORD>('B') : CommonSharedConstants::VK_DISABLED);
                                }
                            }
                            input.SetForegroundProcess(matching ? L"fixture.exe" : L"other.exe");
                            const bool app = scope != 0 && matching;
                            const bool global = !app && scope != 1;
                            const bool remapped = app || global;
                            Send(VK_LCONTROL);
                            Send('U');
                            KeyState(VK_LCONTROL, !remapped);
                            KeyState('U', !remapped);
                            KeyState('B', app && target != 2);
                            KeyState(VK_LMENU, app && target == 1);
                            KeyState('C', global);
                            Release(VK_LCONTROL, 'U', modifierFirst);
                            if (!remapped)
                            {
                                Assert::IsTrue(generated.empty());
                            }
                            if (app && target != 2)
                            {
                                Sequence({ { 'B', true }, { 'B', false } });
                                if (target == 1)
                                {
                                    Sequence({ { VK_LMENU, true }, { 'B', true }, { 'B', false }, { VK_LMENU, false } });
                                }
                            }
                            EventCount('B', true, app && target != 2 ? 1 : 0);
                            EventCount('B', false, app && target != 2 ? 1 : 0);
                            EventCount('C', true, global ? 1 : 0);
                            EventCount('C', false, global ? 1 : 0);
                            if (global)
                            {
                                Sequence({ { 'C', true }, { 'C', false } });
                            }
                            Assert::AreEqual(std::wstring(KeyboardManagerConstants::NoActivatedApp), state.GetActivatedApp());
                            AllReleased();
                        }
                    }
                }
            }
        }
    };
}
