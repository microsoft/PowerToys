// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"

#include "KeystrokeProcessor.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace InputHighlighter;

namespace
{
    constexpr uint64_t Duration = 1000;

    // Presses keys the way the translator reports them, and keeps track of modifiers and time.
    class Keyboard
    {
    public:
        explicit Keyboard(DisplayMode mode = DisplayMode::RecentKeys)
        {
            processor.SetDisplayMode(mode);
            processor.SetDuration(Duration);
        }

        void Down(uint32_t vk, const std::wstring& text = L"")
        {
            SetModifier(vk, true);
            const bool isCommand = mods[Mod_Ctrl] || mods[Mod_Alt] || mods[Mod_Win];
            const bool isLetter = vk >= 'A' && vk <= 'Z';
            processor.Process({ KeystrokeEventType::Down, vk, isCommand ? L"" : text, isCommand && isLetter ? static_cast<wchar_t>(vk) : L'\0', mods }, now);
        }

        void Up(uint32_t vk)
        {
            SetModifier(vk, false);
            processor.Process({ KeystrokeEventType::Up, vk, L"", 0, mods }, now);
        }

        void Press(uint32_t vk, const std::wstring& text = L"")
        {
            Down(vk, text);
            Up(vk);
        }

        void Type(const std::wstring& text)
        {
            for (const wchar_t c : text)
            {
                Press(c == L' ' ? VK_SPACE : static_cast<uint32_t>(towupper(c)), std::wstring(1, c));
            }
        }

        void Wait(uint64_t ms)
        {
            now += ms;
            processor.Tick(now);
        }

        // Visible entries separated by "|".
        std::wstring Shown() const
        {
            std::wstring result;
            for (const auto& entry : processor.Entries())
            {
                result += (result.empty() ? L"" : L"|") + entry.DisplayText();
            }
            return result;
        }

        KeystrokeProcessor processor;
        uint64_t now = 10000;
        Modifiers mods{};

    private:
        void SetModifier(uint32_t vk, bool isDown)
        {
            switch (vk)
            {
            case VK_LCONTROL:
                mods[Mod_Ctrl] = isDown;
                break;
            case VK_LMENU:
                mods[Mod_Alt] = isDown;
                break;
            case VK_LSHIFT:
                mods[Mod_Shift] = isDown;
                break;
            case VK_LWIN:
                mods[Mod_Win] = isDown;
                break;
            default:
                break;
            }
        }
    };

    void ShowsText(const wchar_t* expected, const Keyboard& keyboard)
    {
        Assert::AreEqual(expected, keyboard.Shown().c_str());
    }
}

namespace MouseHighlighterUnitTests
{
    TEST_CLASS (KeystrokeProcessorTests)
    {
    public:
        TEST_METHOD (HiddenShortcutLeavesNoTrace)
        {
            Keyboard keyboard;
            keyboard.Press('A', L"a");
            keyboard.Down(VK_LWIN);
            keyboard.Wait(KeystrokeProcessor::ModifierDelayMs);
            ShowsText(L"a|Win", keyboard);

            keyboard.processor.Process({ .type = KeystrokeEventType::Down, .vk = 'K', .keyLabel = L'K', .mods = keyboard.mods, .isHidden = true }, keyboard.now);
            ShowsText(L"a", keyboard);

            keyboard.Up('K');
            keyboard.Up(VK_LWIN);
            ShowsText(L"a", keyboard);
        }

        TEST_METHOD (RecentKeysKeepsTheLastFive)
        {
            Keyboard keyboard;
            keyboard.Type(L"abcdef");
            ShowsText(L"b|c|d|e|f", keyboard);
        }

        TEST_METHOD (RepeatedKeyIsCounted)
        {
            Keyboard keyboard;
            keyboard.Down(VK_BACK);
            keyboard.Down(VK_BACK);
            keyboard.Down(VK_BACK);
            ShowsText(L"Backspace \u00D73", keyboard);
        }

        TEST_METHOD (HeldKeyStaysUntilTheDurationAfterRelease)
        {
            Keyboard keyboard;
            keyboard.Down(VK_F5);
            keyboard.Wait(Duration * 5);
            ShowsText(L"F5", keyboard);

            keyboard.Up(VK_F5);
            keyboard.Wait(Duration - 1);
            ShowsText(L"F5", keyboard);
            keyboard.Wait(1);
            ShowsText(L"", keyboard);
            Assert::IsFalse(keyboard.processor.NextDeadline(keyboard.now).has_value());
        }

        TEST_METHOD (MissedKeyUpIsReleased)
        {
            Keyboard keyboard;
            keyboard.Down(VK_LWIN);
            keyboard.Down('L');
            keyboard.processor.ReleaseKeys([](uint32_t) { return false; }, keyboard.now);
            keyboard.Wait(Duration);
            ShowsText(L"", keyboard);
            Assert::IsFalse(keyboard.processor.NextDeadline(keyboard.now).has_value());
        }

        TEST_METHOD (ModifierShowsAfterDelayAndBecomesTheCombination)
        {
            Keyboard keyboard;
            keyboard.Down(VK_LCONTROL);
            ShowsText(L"", keyboard);

            keyboard.Wait(KeystrokeProcessor::ModifierDelayMs);
            ShowsText(L"Ctrl", keyboard);
            const auto id = keyboard.processor.Entries().front().id;

            keyboard.Down(VK_LSHIFT);
            ShowsText(L"Ctrl + Shift", keyboard);

            keyboard.Press('P');
            ShowsText(L"Ctrl + Shift + P", keyboard);
            Assert::AreEqual(id, keyboard.processor.Entries().front().id);
        }

        TEST_METHOD (ModifierUsedForTypingIsNotShown)
        {
            Keyboard keyboard;
            keyboard.Down(VK_LSHIFT);
            keyboard.Press('A', L"A");
            keyboard.Up(VK_LSHIFT);
            keyboard.Wait(KeystrokeProcessor::ModifierDelayMs);
            ShowsText(L"A", keyboard);
        }

        TEST_METHOD (TappedModifierIsShownAndCounted)
        {
            Keyboard keyboard(DisplayMode::Shortcuts);
            keyboard.Press(VK_LWIN);
            ShowsText(L"Win", keyboard);
            keyboard.Press(VK_LWIN);
            ShowsText(L"Win \u00D72", keyboard);
        }

        TEST_METHOD (TypedCharactersShowsOnlyText)
        {
            Keyboard keyboard(DisplayMode::TypedCharacters);
            keyboard.Type(L"a ");
            keyboard.Press(VK_F5);
            keyboard.Press(VK_LWIN);
            keyboard.Down(VK_LCONTROL);
            keyboard.Press('C');
            keyboard.Wait(KeystrokeProcessor::ModifierDelayMs);
            ShowsText(L"a|Space", keyboard);
        }

        TEST_METHOD (ShortcutsLeavesOutTyping)
        {
            Keyboard keyboard(DisplayMode::Shortcuts);
            keyboard.Type(L"hi there");
            keyboard.Press(VK_RETURN);
            ShowsText(L"", keyboard);

            keyboard.Down(VK_LCONTROL);
            keyboard.Press('S');
            ShowsText(L"Ctrl + S", keyboard);
        }

        TEST_METHOD (TextStreamGroupsWords)
        {
            Keyboard keyboard(DisplayMode::TextStream);
            keyboard.Type(L"hello big");
            keyboard.Press(VK_RETURN);
            keyboard.Type(L"ok");
            ShowsText(L"hello|big|Enter|ok", keyboard);
        }

        TEST_METHOD (TextStreamBackspaceEditsTheWord)
        {
            Keyboard keyboard(DisplayMode::TextStream);
            keyboard.Type(L"ab");
            keyboard.Press(VK_PACKET, L"\U0001F600");
            keyboard.Press(VK_BACK);
            ShowsText(L"ab", keyboard);

            keyboard.Press(VK_BACK);
            keyboard.Press(VK_BACK);
            ShowsText(L"", keyboard);

            keyboard.Press(VK_BACK);
            ShowsText(L"Backspace", keyboard);
        }

        TEST_METHOD (TextStreamCutsTheStartOfLongWords)
        {
            Keyboard keyboard(DisplayMode::TextStream);
            keyboard.Type(std::wstring(KeystrokeProcessor::MaxWordLength, L'x') + L"yz");

            const auto& text = keyboard.processor.Entries().front().text;
            Assert::AreEqual(KeystrokeProcessor::MaxWordLength, text.size());
            Assert::AreEqual(L'\u2026', text.front());
            Assert::AreEqual(L'z', text.back());
        }

        TEST_METHOD (ExpiredWordIsNotContinued)
        {
            Keyboard keyboard(DisplayMode::TextStream);
            keyboard.Type(L"old");
            keyboard.now += Duration;
            keyboard.Type(L"new");
            ShowsText(L"new", keyboard);
        }

        TEST_METHOD (ChangingModeClearsEntriesOnlyWhenItChanges)
        {
            Keyboard keyboard;
            keyboard.Type(L"a");
            keyboard.processor.SetDisplayMode(DisplayMode::RecentKeys);
            ShowsText(L"a", keyboard);
            keyboard.processor.SetDisplayMode(DisplayMode::Shortcuts);
            ShowsText(L"", keyboard);
        }
    };
}
