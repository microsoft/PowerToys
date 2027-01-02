// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Decides which keystrokes are visible, and for how long. Time is passed in, so
// the behavior can be tested without a clock.
#pragma once

#include <cstdint>
#include <functional>
#include <optional>
#include <string>
#include <vector>

#include "KeystrokeTypes.h"

namespace InputHighlighter
{
    // One item in the overlay.
    struct KeystrokeEntry
    {
        uint64_t id = 0;
        std::wstring text;
        uint32_t count = 1;

        // Keys of this entry that are still down. The entry stays while there are any.
        std::vector<uint32_t> heldKeys;
        uint64_t expiresAt = 0;

        // The entry is a word that following characters are appended to.
        bool isWord = false;

        // The entry shows modifiers that haven't been combined with a key yet.
        bool isModifiersOnly = false;

        bool IsHeld() const { return !heldKeys.empty(); }

        // Text including the repeat count, for example "Backspace ×4".
        std::wstring DisplayText() const;
    };

    class KeystrokeProcessor
    {
    public:
        // How long modifiers are held on their own before they are shown. This keeps
        // Shift from flashing in front of every capital letter.
        static constexpr uint64_t ModifierDelayMs = 250;

        // How often to check that keys shown as held are still down.
        static constexpr uint64_t HeldKeyCheckMs = 500;

        // Longest word in the text stream, in UTF-16 units. The start is cut off.
        static constexpr size_t MaxWordLength = 32;

        // Changing the mode clears the visible entries.
        void SetDisplayMode(DisplayMode mode);
        DisplayMode GetDisplayMode() const { return m_mode; }

        // Applies to keys that are pressed or released from now on.
        void SetDuration(uint64_t durationMs) { m_durationMs = durationMs; }

        // Returns true when the visible entries changed.
        bool Process(const KeystrokeEvent& e, uint64_t now);

        // Shows pending modifiers and removes expired entries. Returns true when the
        // visible entries changed.
        bool Tick(uint64_t now);

        // Releases keys whose key-up was never seen, which happens when the session is
        // locked or another hook swallows it. Returns true when an entry changed.
        bool ReleaseKeys(const std::function<bool(uint32_t vk)>& isDown, uint64_t now);

        // When Tick should be called next, if at all.
        std::optional<uint64_t> NextDeadline(uint64_t now) const;

        void Clear();

        // Oldest first.
        const std::vector<KeystrokeEntry>& Entries() const { return m_entries; }

    private:
        bool OnModifierDown(const KeystrokeEvent& e, uint64_t now);
        bool OnKeyDown(const KeystrokeEvent& e, uint64_t now);
        bool OnKeyUp(const KeystrokeEvent& e, uint64_t now);

        bool ShowText(const KeystrokeEvent& e, std::wstring text, uint64_t now);
        bool AppendToWord(const KeystrokeEvent& e, uint64_t now);
        bool EraseFromWord(uint64_t now);
        bool IsVisibleInMode(const KeystrokeEvent& e) const;

        KeystrokeEntry& Add(std::wstring text, uint64_t now);
        void Hold(KeystrokeEntry& entry, uint32_t vk, uint64_t now);
        KeystrokeEntry* CurrentWord();
        KeystrokeEntry* ModifiersEntry();
        size_t MaxEntries() const;

        DisplayMode m_mode = DisplayMode::RecentKeys;
        uint64_t m_durationMs = 3000;
        uint64_t m_nextId = 1;

        // Set while a modifiers-only entry is being replaced, so the key combination
        // takes its place instead of appearing next to it.
        uint64_t m_reusableId = 0;

        std::vector<KeystrokeEntry> m_entries;

        // Modifiers pressed since all of them were last up.
        Modifiers m_chord = { false, false, false, false };
        std::vector<uint32_t> m_chordKeys;
        uint64_t m_chordStartedAt = 0;
        bool m_chordUsed = false;
    };
}