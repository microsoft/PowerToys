// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Value types shared by the keystroke overlay. They have no WinRT or UI
// dependencies, so the formatter and processor can be unit tested.
#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <string>

namespace InputHighlighter
{
    // Indices into KeystrokeEvent::mods.
    enum ModifierIndex
    {
        Mod_Ctrl = 0,
        Mod_Alt = 1,
        Mod_Shift = 2,
        Mod_Win = 3,
    };

    using Modifiers = std::array<bool, 4>;

    enum class KeystrokeEventType : uint8_t
    {
        Down,
        Up,
    };

    // A key press or release, translated with the keyboard layout of the focused app.
    struct KeystrokeEvent
    {
        KeystrokeEventType type = KeystrokeEventType::Down;
        uint32_t vk = 0;

        // What the key types, for example "a", "!" or a space. Empty when it types
        // nothing; control characters such as Enter and Tab do not count.
        std::wstring text;

        // The character on the key itself, without modifiers. 0 when it has none.
        wchar_t keyLabel = 0;

        // Modifiers held after this event. AltGr is not reported when it only
        // selects a character, because 'text' already reflects it.
        Modifiers mods = { false, false, false, false };

        // The key belongs to a shortcut of this utility and must not be shown.
        bool isHidden = false;
    };

    // Stored in settings; do not renumber.
    enum class DisplayMode
    {
        RecentKeys = 0,
        TypedCharacters = 1,
        Shortcuts = 2,
        TextStream = 3,
    };

    inline constexpr int DisplayModeCount = 4;

    // Single-producer / single-consumer lock-free ring buffer, so that the
    // low-level keyboard hook never waits for another thread.
    template<typename T, size_t N>
    class SpscRing
    {
    public:
        bool try_push(const T& v)
        {
            const auto head = _head.load(std::memory_order_relaxed);
            const auto next = (head + 1) % N;
            if (next == _tail.load(std::memory_order_acquire))
            {
                return false; // full
            }
            _buf[head] = v;
            _head.store(next, std::memory_order_release);
            return true;
        }

        bool try_pop(T& out)
        {
            const auto tail = _tail.load(std::memory_order_relaxed);
            if (tail == _head.load(std::memory_order_acquire))
            {
                return false; // empty
            }
            out = _buf[tail];
            _tail.store((tail + 1) % N, std::memory_order_release);
            return true;
        }

    private:
        std::array<T, N> _buf{};
        std::atomic<size_t> _head{ 0 };
        std::atomic<size_t> _tail{ 0 };
    };
}