// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Turns keystroke events into the text shown in the overlay.
#pragma once

#include <string>

#include "KeystrokeTypes.h"

namespace InputHighlighter::Formatter
{
    bool IsModifierKey(uint32_t vk);

    // True when the key press types text: it produces a character and neither
    // Ctrl, Alt nor Win is held.
    bool IsTextInput(const KeystrokeEvent& e);

    // True for everything that isn't part of ordinary typing: key combinations,
    // function keys, navigation keys, Esc and so on.
    bool IsShortcut(const KeystrokeEvent& e);

    // True when showing the event while a password field has focus would reveal
    // something about the password.
    bool RevealsPassword(const KeystrokeEvent& e);

    // Name of a key that doesn't type a character, or empty when it has no name.
    std::wstring GetKeyName(uint32_t vk);

    // "Ctrl + Shift", or empty when no modifier is held.
    std::wstring FormatModifiers(const Modifiers& mods);

    // "a", "Space", "Ctrl + C", ... Empty when there is nothing to show.
    std::wstring Format(const KeystrokeEvent& e);
}