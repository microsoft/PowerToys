// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"

#include "KeystrokeFormatter.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace InputHighlighter;

namespace
{
    constexpr Modifiers None{};
    constexpr Modifiers Ctrl{ true, false, false, false };
    constexpr Modifiers Alt{ false, true, false, false };
    constexpr Modifiers Shift{ false, false, true, false };
    constexpr Modifiers CtrlAltShiftWin{ true, true, true, true };

    KeystrokeEvent Typed(uint32_t vk, const wchar_t* text, const Modifiers& mods = None)
    {
        return { KeystrokeEventType::Down, vk, text, 0, mods };
    }

    KeystrokeEvent Key(uint32_t vk, const Modifiers& mods = None, wchar_t keyLabel = 0)
    {
        return { KeystrokeEventType::Down, vk, L"", keyLabel, mods };
    }
}

namespace MouseHighlighterUnitTests
{
    TEST_CLASS (KeystrokeFormatterTests)
    {
    public:
        TEST_METHOD (TypedCharacterDoesNotRepeatShift)
        {
            Assert::AreEqual(L"A", Formatter::Format(Typed('A', L"A", Shift)).c_str());
            Assert::AreEqual(L"!", Formatter::Format(Typed('1', L"!", Shift)).c_str());
        }

        TEST_METHOD (SpaceIsShownByName)
        {
            Assert::AreEqual(L"Space", Formatter::Format(Typed(VK_SPACE, L" ")).c_str());
            Assert::AreEqual(L"Shift + Space", Formatter::Format(Typed(VK_SPACE, L" ", Shift)).c_str());
        }

        TEST_METHOD (CombinationListsModifiersInSettingsOrder)
        {
            Assert::AreEqual(L"Win + Ctrl + Alt + Shift + K", Formatter::Format(Key('K', CtrlAltShiftWin, L'K')).c_str());
            Assert::AreEqual(L"Shift + Tab", Formatter::Format(Key(VK_TAB, Shift)).c_str());
        }

        TEST_METHOD (UnknownKeyAndKeyUpShowNothing)
        {
            Assert::AreEqual(L"", Formatter::Format(Key(0xE8, Ctrl)).c_str());

            auto up = Typed('A', L"a");
            up.type = KeystrokeEventType::Up;
            Assert::AreEqual(L"", Formatter::Format(up).c_str());
        }

        TEST_METHOD (ShortcutExcludesOrdinaryTyping)
        {
            Assert::IsFalse(Formatter::IsShortcut(Typed('A', L"A", Shift)));
            Assert::IsFalse(Formatter::IsShortcut(Typed(VK_SPACE, L" ")));
            Assert::IsFalse(Formatter::IsShortcut(Key(VK_RETURN)));
            Assert::IsFalse(Formatter::IsShortcut(Key(VK_BACK, Shift)));

            Assert::IsTrue(Formatter::IsShortcut(Key('C', Ctrl, L'C')));
            Assert::IsTrue(Formatter::IsShortcut(Key(VK_RETURN, Ctrl)));
            Assert::IsTrue(Formatter::IsShortcut(Key(VK_F5)));
            Assert::IsTrue(Formatter::IsShortcut(Key(VK_TAB, Shift)));
        }

        TEST_METHOD (PasswordIsNotRevealed)
        {
            Assert::IsTrue(Formatter::RevealsPassword(Typed('A', L"a")));
            Assert::IsTrue(Formatter::RevealsPassword(Typed(VK_SPACE, L" ")));
            Assert::IsTrue(Formatter::RevealsPassword(Key(VK_LSHIFT, Shift)));
            Assert::IsTrue(Formatter::RevealsPassword(Key(VK_CAPITAL)));
            Assert::IsTrue(Formatter::RevealsPassword(Key(VK_NUMPAD4, Alt)));

            Assert::IsFalse(Formatter::RevealsPassword(Key('V', Ctrl, L'V')));
            Assert::IsFalse(Formatter::RevealsPassword(Key(VK_TAB)));
        }
    };
}
