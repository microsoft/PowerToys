// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Translates raw key presses into KeystrokeEvents using a keyboard layout.
#pragma once

#include <string>

#include <Windows.h>

#include "KeystrokeTypes.h"

namespace InputHighlighter
{
    // What the keyboard hook records. Translating and filtering it happens later,
    // on another thread, to keep the hook fast.
    struct RawKey
    {
        DWORD vk = 0;
        DWORD scanCode = 0;
        bool isDown = false;
        bool isCapsLockOn = false;

        // AltGr is held. Windows reports it as left Ctrl + right Alt.
        bool isAltGr = false;
        Modifiers mods = { false, false, false, false };

        // See KeystrokeEvent::isHidden.
        bool isHidden = false;
    };

    // Returns 'text' with the accent of a preceding dead key applied, or the accent
    // followed by 'text' when they don't combine.
    std::wstring CombineDeadKey(wchar_t deadKey, const std::wstring& text);

    class KeystrokeTranslator
    {
    public:
        KeystrokeEvent Translate(const RawKey& key, HKL layout);

    private:
        std::wstring GetText(const RawKey& key, HKL layout);

        wchar_t m_deadKey = 0;
        wchar_t m_highSurrogate = 0;
    };
}