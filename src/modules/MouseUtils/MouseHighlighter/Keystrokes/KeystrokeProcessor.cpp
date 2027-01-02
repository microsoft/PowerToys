// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "KeystrokeProcessor.h"

#include <algorithm>
#include <utility>

#include <Windows.h>

#include "KeystrokeFormatter.h"

namespace InputHighlighter
{
    namespace
    {
        constexpr wchar_t Ellipsis = L'\u2026';

        bool Erase(std::vector<uint32_t>& keys, uint32_t vk)
        {
            return std::erase(keys, vk) > 0;
        }

        void RemoveLastCharacter(std::wstring& text)
        {
            const bool isPair = text.size() >= 2 && IS_SURROGATE_PAIR(text[text.size() - 2], text.back());
            text.resize(text.size() - (isPair ? 2 : 1));
        }

        void LimitLength(std::wstring& text, size_t maxLength)
        {
            if (text.size() <= maxLength)
            {
                return;
            }

            size_t start = text.size() - (maxLength - 1);
            if (IS_LOW_SURROGATE(text[start]))
            {
                ++start;
            }
            text = Ellipsis + text.substr(start);
        }
    }

    std::wstring KeystrokeEntry::DisplayText() const
    {
        return count > 1 ? text + L" \u00D7" + std::to_wstring(count) : text;
    }

    void KeystrokeProcessor::SetDisplayMode(DisplayMode mode)
    {
        if (m_mode != mode)
        {
            m_mode = mode;
            Clear();
        }
    }

    void KeystrokeProcessor::Clear()
    {
        m_entries.clear();
        m_chordKeys.clear();
        m_chord = {};
        m_chordUsed = false;
    }

    size_t KeystrokeProcessor::MaxEntries() const
    {
        return m_mode == DisplayMode::TextStream ? 8 : 5;
    }

    bool KeystrokeProcessor::Process(const KeystrokeEvent& e, uint64_t now)
    {
        // Entries that expired while no one called Tick must not be extended.
        bool changed = Tick(now);

        if (e.type == KeystrokeEventType::Up)
        {
            changed |= OnKeyUp(e, now);
        }
        else if (Formatter::IsModifierKey(e.vk))
        {
            changed |= OnModifierDown(e, now);
        }
        else
        {
            changed |= OnKeyDown(e, now);
        }

        return changed;
    }

    bool KeystrokeProcessor::OnModifierDown(const KeystrokeEvent& e, uint64_t now)
    {
        if (std::find(m_chordKeys.begin(), m_chordKeys.end(), e.vk) != m_chordKeys.end())
        {
            return false; // auto-repeat
        }

        if (m_chordKeys.empty())
        {
            m_chord = {};
            m_chordUsed = false;
            m_chordStartedAt = now;
        }

        m_chordKeys.push_back(e.vk);
        for (size_t i = 0; i < m_chord.size(); ++i)
        {
            m_chord[i] = m_chord[i] || e.mods[i];
        }

        auto* entry = ModifiersEntry();
        if (!entry)
        {
            return false;
        }

        entry->text = Formatter::FormatModifiers(m_chord);
        Hold(*entry, e.vk, now);
        return true;
    }

    bool KeystrokeProcessor::OnKeyDown(const KeystrokeEvent& e, uint64_t now)
    {
        bool changed = false;
        m_chordUsed = true;
        m_reusableId = 0;

        if (const auto* entry = ModifiersEntry())
        {
            m_reusableId = entry->id;
            m_entries.pop_back();
            changed = true;
        }

        if (e.isHidden || !IsVisibleInMode(e))
        {
            return changed;
        }

        if (m_mode == DisplayMode::TextStream)
        {
            if (e.vk == VK_BACK && !Formatter::IsShortcut(e) && CurrentWord())
            {
                return EraseFromWord(now) || changed;
            }

            if (e.vk == VK_SPACE && !Formatter::IsShortcut(e))
            {
                if (auto* word = CurrentWord())
                {
                    word->isWord = false;
                }
                return changed;
            }

            if (Formatter::IsTextInput(e))
            {
                return AppendToWord(e, now) || changed;
            }
        }

        return ShowText(e, Formatter::Format(e), now) || changed;
    }

    bool KeystrokeProcessor::OnKeyUp(const KeystrokeEvent& e, uint64_t now)
    {
        bool changed = false;
        for (auto& entry : m_entries)
        {
            if (Erase(entry.heldKeys, e.vk) && !entry.IsHeld())
            {
                entry.expiresAt = now + m_durationMs;
                changed = true;
            }
        }

        if (Erase(m_chordKeys, e.vk) && m_chordKeys.empty())
        {
            // A modifier that was tapped on its own, such as Win to open Start.
            if (!m_chordUsed && m_mode != DisplayMode::TypedCharacters && !ModifiersEntry())
            {
                m_reusableId = 0;
                changed |= ShowText(KeystrokeEvent{ KeystrokeEventType::Up }, Formatter::FormatModifiers(m_chord), now);
            }

            // The next key combination starts a new entry.
            if (auto* entry = ModifiersEntry())
            {
                entry->isModifiersOnly = false;
            }
            m_chordUsed = true;
        }

        return changed;
    }

    bool KeystrokeProcessor::IsVisibleInMode(const KeystrokeEvent& e) const
    {
        switch (m_mode)
        {
        case DisplayMode::TypedCharacters:
            return Formatter::IsTextInput(e);
        case DisplayMode::Shortcuts:
            return Formatter::IsShortcut(e);
        default:
            return true;
        }
    }

    bool KeystrokeProcessor::ShowText(const KeystrokeEvent& e, std::wstring text, uint64_t now)
    {
        if (text.empty())
        {
            return false;
        }

        if (auto* word = CurrentWord())
        {
            word->isWord = false;
        }

        const bool isRepeat = !m_entries.empty() && !m_entries.back().isModifiersOnly && m_entries.back().text == text;
        auto& entry = isRepeat ? m_entries.back() : Add(std::move(text), now);
        if (isRepeat)
        {
            ++entry.count;
            entry.expiresAt = now + m_durationMs;
        }

        if (e.type == KeystrokeEventType::Down)
        {
            Hold(entry, e.vk, now);
        }
        return true;
    }

    bool KeystrokeProcessor::AppendToWord(const KeystrokeEvent& e, uint64_t now)
    {
        auto* word = CurrentWord();
        if (!word)
        {
            word = &Add(std::wstring(), now);
            word->isWord = true;
        }

        word->text += e.text;
        LimitLength(word->text, MaxWordLength);
        Hold(*word, e.vk, now);
        return true;
    }

    bool KeystrokeProcessor::EraseFromWord(uint64_t now)
    {
        auto* word = CurrentWord();
        RemoveLastCharacter(word->text);
        word->expiresAt = now + m_durationMs;

        if (word->text.empty() || (word->text.size() == 1 && word->text.front() == Ellipsis))
        {
            m_entries.pop_back();
        }
        return true;
    }

    KeystrokeEntry& KeystrokeProcessor::Add(std::wstring text, uint64_t now)
    {
        KeystrokeEntry entry;
        entry.id = m_reusableId != 0 ? std::exchange(m_reusableId, 0) : m_nextId++;
        entry.text = std::move(text);
        entry.expiresAt = now + m_durationMs;
        m_entries.push_back(std::move(entry));

        if (m_entries.size() > MaxEntries())
        {
            m_entries.erase(m_entries.begin());
        }
        return m_entries.back();
    }

    void KeystrokeProcessor::Hold(KeystrokeEntry& entry, uint32_t vk, uint64_t now)
    {
        // A key that is pressed again belongs to the newest entry only.
        for (auto& other : m_entries)
        {
            if (Erase(other.heldKeys, vk) && !other.IsHeld())
            {
                other.expiresAt = now + m_durationMs;
            }
        }
        entry.heldKeys.push_back(vk);
    }

    KeystrokeEntry* KeystrokeProcessor::CurrentWord()
    {
        return !m_entries.empty() && m_entries.back().isWord ? &m_entries.back() : nullptr;
    }

    KeystrokeEntry* KeystrokeProcessor::ModifiersEntry()
    {
        return !m_entries.empty() && m_entries.back().isModifiersOnly ? &m_entries.back() : nullptr;
    }

    bool KeystrokeProcessor::Tick(uint64_t now)
    {
        bool changed = false;

        if (!m_chordKeys.empty() && !m_chordUsed && m_mode != DisplayMode::TypedCharacters && !ModifiersEntry() && now >= m_chordStartedAt + ModifierDelayMs)
        {
            m_reusableId = 0;
            auto& entry = Add(Formatter::FormatModifiers(m_chord), now);
            entry.isModifiersOnly = true;
            entry.heldKeys = m_chordKeys;
            changed = true;
        }

        changed |= std::erase_if(m_entries, [now](const KeystrokeEntry& entry) {
                       return !entry.IsHeld() && now >= entry.expiresAt;
                   }) > 0;
        return changed;
    }

    bool KeystrokeProcessor::ReleaseKeys(const std::function<bool(uint32_t vk)>& isDown, uint64_t now)
    {
        bool changed = false;
        for (auto& entry : m_entries)
        {
            const auto released = std::erase_if(entry.heldKeys, [&](uint32_t vk) { return !isDown(vk); });
            if (released > 0 && !entry.IsHeld())
            {
                entry.expiresAt = now + m_durationMs;
                entry.isModifiersOnly = false;
                changed = true;
            }
        }

        std::erase_if(m_chordKeys, [&](uint32_t vk) { return !isDown(vk); });
        return changed;
    }

    std::optional<uint64_t> KeystrokeProcessor::NextDeadline(uint64_t now) const
    {
        std::optional<uint64_t> next;
        const auto consider = [&next](uint64_t time) {
            next = next ? (std::min)(*next, time) : time;
        };

        if (!m_chordKeys.empty())
        {
            const bool isPending = !m_chordUsed && m_mode != DisplayMode::TypedCharacters &&
                                   (m_entries.empty() || !m_entries.back().isModifiersOnly);
            consider(isPending ? m_chordStartedAt + ModifierDelayMs : now + HeldKeyCheckMs);
        }

        for (const auto& entry : m_entries)
        {
            consider(entry.IsHeld() ? now + HeldKeyCheckMs : entry.expiresAt);
        }

        return next;
    }
}