// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"

#include <algorithm>

#include "KeystrokeTranslator.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace InputHighlighter;

namespace
{
    constexpr Modifiers None{};
    constexpr Modifiers Ctrl{ true, false, false, false };
    constexpr Modifiers Alt{ false, true, false, false };
    constexpr Modifiers Shift{ false, false, true, false };

    // A layout that is unloaded again unless the user already had it.
    class Layout
    {
    public:
        explicit Layout(const wchar_t* id)
        {
            std::vector<HKL> before(GetKeyboardLayoutList(0, nullptr));
            GetKeyboardLayoutList(static_cast<int>(before.size()), before.data());

            handle = LoadKeyboardLayoutW(id, KLF_NOTELLSHELL);
            Assert::IsNotNull(handle);
            m_isLoadedHere = std::find(before.begin(), before.end(), handle) == before.end();
        }

        ~Layout()
        {
            if (m_isLoadedHere)
            {
                UnloadKeyboardLayout(handle);
            }
        }

        RawKey Press(DWORD vk, const Modifiers& mods = None) const
        {
            return { vk, MapVirtualKeyExW(vk, MAPVK_VK_TO_VSC, handle), true, false, false, mods };
        }

        HKL handle = nullptr;

    private:
        bool m_isLoadedHere = false;
    };

    RawKey Packet(wchar_t unit)
    {
        return { VK_PACKET, unit, true };
    }
}

namespace MouseHighlighterUnitTests
{
    TEST_CLASS (KeystrokeTranslatorTests)
    {
    public:
        TEST_METHOD (ShiftAndCapsLockSelectTheCharacter)
        {
            const Layout us(L"00000409");
            KeystrokeTranslator translator;

            Assert::AreEqual(L"a", translator.Translate(us.Press('A'), us.handle).text.c_str());
            Assert::AreEqual(L"!", translator.Translate(us.Press('1', Shift), us.handle).text.c_str());

            auto capsLock = us.Press('A');
            capsLock.isCapsLockOn = true;
            Assert::AreEqual(L"A", translator.Translate(capsLock, us.handle).text.c_str());
        }

        TEST_METHOD (CombinationUsesTheKeyInsteadOfAControlCharacter)
        {
            const Layout us(L"00000409");
            KeystrokeTranslator translator;

            const auto e = translator.Translate(us.Press('C', Ctrl), us.handle);
            Assert::AreEqual(L"", e.text.c_str());
            Assert::AreEqual(L'C', e.keyLabel);
        }

        TEST_METHOD (AltGrCharacterIsTextWithoutModifiers)
        {
            const Layout german(L"00000407");
            KeystrokeTranslator translator;

            auto key = german.Press('Q', Alt);
            key.isAltGr = true;
            const auto e = translator.Translate(key, german.handle);
            Assert::AreEqual(L"@", e.text.c_str());
            Assert::IsFalse(e.mods[Mod_Alt]);
        }

        TEST_METHOD (DeadKeyIsCombinedWithTheNextCharacter)
        {
            const Layout usInternational(L"00020409");
            KeystrokeTranslator translator;

            Assert::AreEqual(L"", translator.Translate(usInternational.Press(VK_OEM_7), usInternational.handle).text.c_str());
            Assert::AreEqual(L"\u00E9", translator.Translate(usInternational.Press('E'), usInternational.handle).text.c_str());
            Assert::AreEqual(L"e", translator.Translate(usInternational.Press('E'), usInternational.handle).text.c_str());
        }

        TEST_METHOD (TranslatingLeavesTheDeadKeyForTheFocusedApp)
        {
            const Layout usInternational(L"00020409");
            KeystrokeTranslator translator;
            const auto accent = usInternational.Press(VK_OEM_7);
            const auto e = usInternational.Press('E');

            // What the focused app does when it receives the accent.
            BYTE state[256]{};
            wchar_t buffer[8]{};
            Assert::AreEqual(-1, ToUnicodeEx(accent.vk, accent.scanCode, state, buffer, ARRAYSIZE(buffer), 0, usInternational.handle));

            translator.Translate(accent, usInternational.handle);
            translator.Translate(e, usInternational.handle);

            Assert::AreEqual(1, ToUnicodeEx(e.vk, e.scanCode, state, buffer, ARRAYSIZE(buffer), 0, usInternational.handle));
            Assert::AreEqual(L'\u00E9', buffer[0]);
        }

        TEST_METHOD (CombineDeadKeyHandlesExceptions)
        {
            Assert::AreEqual(L"\u00E7", CombineDeadKey(L'\'', L"c").c_str());
            Assert::AreEqual(L"~", CombineDeadKey(L'~', L" ").c_str());
            Assert::AreEqual(L"^x", CombineDeadKey(L'^', L"x").c_str());
        }

        TEST_METHOD (InjectedSurrogatesAreJoined)
        {
            KeystrokeTranslator translator;
            Assert::AreEqual(L"", translator.Translate(Packet(0xD83D), nullptr).text.c_str());
            Assert::AreEqual(L"\U0001F600", translator.Translate(Packet(0xDE00), nullptr).text.c_str());
            Assert::AreEqual(L"", translator.Translate(Packet(0xDE00), nullptr).text.c_str());
        }
    };
}
