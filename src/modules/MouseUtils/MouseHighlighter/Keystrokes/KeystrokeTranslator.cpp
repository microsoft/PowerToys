// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "KeystrokeTranslator.h"

#include <array>
#include <cwctype>
#include <utility>

#include "KeystrokeFormatter.h"

namespace InputHighlighter
{
    namespace
    {
        // Leaves the keyboard state alone. Without it, ToUnicodeEx consumes the dead key
        // the user just typed and accents stop working in the focused app.
        constexpr UINT DoNotChangeKeyboardState = 0x4;

        wchar_t CombiningMark(wchar_t deadKey)
        {
            switch (deadKey)
            {
            case L'`':
                return L'\u0300';
            case L'\'':
            case L'\u00B4':
                return L'\u0301';
            case L'^':
                return L'\u0302';
            case L'~':
                return L'\u0303';
            case L'\u00AF':
                return L'\u0304';
            case L'\u02D8':
                return L'\u0306';
            case L'\u02D9':
                return L'\u0307';
            case L'"':
            case L'\u00A8':
                return L'\u0308';
            case L'\u00B0':
            case L'\u02DA':
                return L'\u030A';
            case L'\u02DD':
                return L'\u030B';
            case L'\u02C7':
                return L'\u030C';
            case L'\u00B8':
                return L'\u0327';
            case L'\u02DB':
                return L'\u0328';
            default:
                return 0;
            }
        }

        wchar_t GetKeyLabel(DWORD vk, HKL layout)
        {
            // Shortcuts are named after the virtual key for letters and digits, also on
            // layouts where the key types something else (Cyrillic, AZERTY digits).
            if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9'))
            {
                return static_cast<wchar_t>(vk);
            }

            const auto label = static_cast<wchar_t>(MapVirtualKeyExW(vk, MAPVK_VK_TO_CHAR, layout) & 0xFFFF);
            return std::iswgraph(label) ? label : L'\0';
        }
    }

    std::wstring CombineDeadKey(wchar_t deadKey, const std::wstring& text)
    {
        if (text == L" ")
        {
            return std::wstring(1, deadKey);
        }

        const wchar_t mark = CombiningMark(deadKey);
        if (mark != 0 && text.size() == 1)
        {
            // The US-International layout types c-cedilla for an apostrophe followed by c.
            if (deadKey == L'\'' && (text == L"c" || text == L"C"))
            {
                return text == L"c" ? L"\u00E7" : L"\u00C7";
            }

            const wchar_t decomposed[] = { text.front(), mark };
            std::array<wchar_t, 8> composed{};
            const int length = FoldStringW(MAP_PRECOMPOSED, decomposed, ARRAYSIZE(decomposed), composed.data(), static_cast<int>(composed.size()));
            if (length == 1)
            {
                return std::wstring(1, composed[0]);
            }
        }

        return deadKey + text;
    }

    std::wstring KeystrokeTranslator::GetText(const RawKey& key, HKL layout)
    {
        // Touch keyboards, emoji panels and text injection send characters directly,
        // one UTF-16 unit at a time.
        if (key.vk == VK_PACKET)
        {
            const auto unit = static_cast<wchar_t>(key.scanCode);
            if (IS_HIGH_SURROGATE(unit))
            {
                m_highSurrogate = unit;
                return std::wstring();
            }

            const wchar_t high = std::exchange(m_highSurrogate, L'\0');
            if (IS_LOW_SURROGATE(unit))
            {
                return high != 0 ? std::wstring{ high, unit } : std::wstring();
            }
            return std::iswcntrl(unit) ? std::wstring() : std::wstring(1, unit);
        }

        std::array<BYTE, 256> state{};
        const auto press = [&state](int vk) { state[vk] = 0x80; };
        if (key.mods[Mod_Shift])
        {
            press(VK_SHIFT);
        }
        if (key.mods[Mod_Ctrl] || key.isAltGr)
        {
            press(VK_CONTROL);
        }
        if (key.mods[Mod_Alt])
        {
            press(VK_MENU);
        }
        state[VK_CAPITAL] = key.isCapsLockOn ? 1 : 0;

        std::array<wchar_t, 8> buffer{};
        const int length = ToUnicodeEx(key.vk, key.scanCode, state.data(), buffer.data(), static_cast<int>(buffer.size()), DoNotChangeKeyboardState, layout);
        if (length < 0)
        {
            // The accent shows up as part of the character that follows. Two in a row
            // are typed as they are.
            const wchar_t deadKey = std::exchange(m_deadKey, L'\0');
            if (deadKey != 0)
            {
                return std::wstring{ deadKey, buffer[0] };
            }
            m_deadKey = buffer[0];
            return std::wstring();
        }

        const wchar_t deadKey = std::exchange(m_deadKey, L'\0');
        if (length == 0 || std::iswcntrl(buffer[0]))
        {
            return std::wstring();
        }

        const std::wstring text(buffer.data(), length);
        return deadKey != 0 ? CombineDeadKey(deadKey, text) : text;
    }

    KeystrokeEvent KeystrokeTranslator::Translate(const RawKey& key, HKL layout)
    {
        KeystrokeEvent e;
        e.type = key.isDown ? KeystrokeEventType::Down : KeystrokeEventType::Up;
        e.vk = key.vk;
        e.mods = key.mods;
        e.isHidden = key.isHidden;

        if (!key.isDown || Formatter::IsModifierKey(key.vk))
        {
            return e;
        }

        const bool isCommand = (key.mods[Mod_Ctrl] || key.mods[Mod_Alt] || key.mods[Mod_Win]) && !key.isAltGr;
        if (isCommand)
        {
            m_deadKey = 0;
            e.keyLabel = GetKeyLabel(key.vk, layout);
            return e;
        }

        e.text = GetText(key, layout);
        if (!e.text.empty())
        {
            if (key.isAltGr)
            {
                e.mods[Mod_Alt] = false;
            }
        }
        else if (m_deadKey == 0)
        {
            e.keyLabel = GetKeyLabel(key.vk, layout);
        }

        return e;
    }
}