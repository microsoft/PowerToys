// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "KeystrokeFormatter.h"

#include <cwctype>

#include <Windows.h>

namespace InputHighlighter::Formatter
{
    namespace
    {
        constexpr wchar_t Separator[] = L" + ";

        void Append(std::wstring& result, const std::wstring& part)
        {
            if (!result.empty())
            {
                result += Separator;
            }
            result += part;
        }

        bool HasCommandModifier(const Modifiers& mods)
        {
            return mods[Mod_Ctrl] || mods[Mod_Alt] || mods[Mod_Win];
        }
    }

    bool IsModifierKey(uint32_t vk)
    {
        switch (vk)
        {
        case VK_SHIFT:
        case VK_LSHIFT:
        case VK_RSHIFT:
        case VK_CONTROL:
        case VK_LCONTROL:
        case VK_RCONTROL:
        case VK_MENU:
        case VK_LMENU:
        case VK_RMENU:
        case VK_LWIN:
        case VK_RWIN:
            return true;
        default:
            return false;
        }
    }

    bool IsTextInput(const KeystrokeEvent& e)
    {
        return !e.text.empty() && !HasCommandModifier(e.mods);
    }

    bool IsShortcut(const KeystrokeEvent& e)
    {
        if (HasCommandModifier(e.mods))
        {
            return true;
        }

        switch (e.vk)
        {
        case VK_SPACE:
        case VK_RETURN:
        case VK_BACK:
        case VK_CAPITAL:
            return false;
        default:
            return !IsTextInput(e);
        }
    }

    bool RevealsPassword(const KeystrokeEvent& e)
    {
        if (e.type == KeystrokeEventType::Up)
        {
            return false;
        }

        switch (e.vk)
        {
        case VK_SHIFT:
        case VK_LSHIFT:
        case VK_RSHIFT:
        case VK_CAPITAL:
            return true;
        default:
            break;
        }

        // Alt+numpad types a character by its code.
        const bool isAltCode = e.mods[Mod_Alt] && e.vk >= VK_NUMPAD0 && e.vk <= VK_NUMPAD9;
        return isAltCode || IsTextInput(e);
    }

    std::wstring GetKeyName(uint32_t vk)
    {
        if (vk >= VK_F1 && vk <= VK_F24)
        {
            return L"F" + std::to_wstring(vk - VK_F1 + 1);
        }

        if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9)
        {
            return L"Num " + std::to_wstring(vk - VK_NUMPAD0);
        }

        switch (vk)
        {
        case VK_SPACE:
            return L"Space";
        case VK_RETURN:
            return L"Enter";
        case VK_BACK:
            return L"Backspace";
        case VK_TAB:
            return L"Tab";
        case VK_ESCAPE:
            return L"Esc";
        case VK_DELETE:
            return L"Delete";
        case VK_INSERT:
            return L"Insert";
        case VK_HOME:
            return L"Home";
        case VK_END:
            return L"End";
        case VK_PRIOR:
            return L"PgUp";
        case VK_NEXT:
            return L"PgDn";
        case VK_LEFT:
            return L"\u2190";
        case VK_UP:
            return L"\u2191";
        case VK_RIGHT:
            return L"\u2192";
        case VK_DOWN:
            return L"\u2193";
        case VK_CAPITAL:
            return L"Caps Lock";
        case VK_NUMLOCK:
            return L"Num Lock";
        case VK_SCROLL:
            return L"Scroll Lock";
        case VK_SNAPSHOT:
            return L"Print Screen";
        case VK_PAUSE:
            return L"Pause";
        case VK_CANCEL:
            return L"Break";
        case VK_CLEAR:
            return L"Clear";
        case VK_APPS:
            return L"Menu";
        case VK_ADD:
            return L"Num +";
        case VK_SUBTRACT:
            return L"Num -";
        case VK_MULTIPLY:
            return L"Num *";
        case VK_DIVIDE:
            return L"Num /";
        case VK_DECIMAL:
            return L"Num .";
        case VK_VOLUME_MUTE:
            return L"Mute";
        case VK_VOLUME_DOWN:
            return L"Volume Down";
        case VK_VOLUME_UP:
            return L"Volume Up";
        case VK_MEDIA_NEXT_TRACK:
            return L"Next Track";
        case VK_MEDIA_PREV_TRACK:
            return L"Previous Track";
        case VK_MEDIA_STOP:
            return L"Stop";
        case VK_MEDIA_PLAY_PAUSE:
            return L"Play/Pause";
        case VK_BROWSER_BACK:
            return L"Browser Back";
        case VK_BROWSER_FORWARD:
            return L"Browser Forward";
        case VK_BROWSER_REFRESH:
            return L"Browser Refresh";
        default:
            return std::wstring();
        }
    }

    std::wstring FormatModifiers(const Modifiers& mods)
    {
        // Same order as the shortcuts shown in Settings.
        std::wstring result;
        if (mods[Mod_Win])
        {
            Append(result, L"Win");
        }
        if (mods[Mod_Ctrl])
        {
            Append(result, L"Ctrl");
        }
        if (mods[Mod_Alt])
        {
            Append(result, L"Alt");
        }
        if (mods[Mod_Shift])
        {
            Append(result, L"Shift");
        }
        return result;
    }

    std::wstring Format(const KeystrokeEvent& e)
    {
        if (e.type == KeystrokeEventType::Up || IsModifierKey(e.vk))
        {
            return std::wstring();
        }

        // The typed character already shows the effect of Shift ("A", "!").
        if (IsTextInput(e) && !std::iswspace(e.text.front()))
        {
            return e.text;
        }

        std::wstring key = GetKeyName(e.vk);
        if (key.empty() && e.keyLabel != 0)
        {
            key = e.keyLabel;
        }

        if (key.empty())
        {
            return std::wstring();
        }

        std::wstring result = FormatModifiers(e.mods);
        Append(result, key);
        return result;
    }
}