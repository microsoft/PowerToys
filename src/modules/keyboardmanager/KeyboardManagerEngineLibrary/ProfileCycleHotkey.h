#pragma once

#include <atomic>
#include <cmath>
#include <functional>
#include <optional>
#include <thread>

#include <Windows.h>

#include <common/utils/json.h>

// Registers a global hotkey (on its own hidden-window thread) that cycles the active per-keyboard
// profile. The hotkey definition comes from deviceProfiles.json ("cycleHotkey"); when absent the
// hotkey is unregistered and the feature is inert. RegisterHotKey needs a thread with a message
// loop, and the engine's main loop is thread-message-only, so this owns a window like the tracker.
class ProfileCycleHotkey
{
public:
    using Callback = std::function<void()>;

    explicit ProfileCycleHotkey(Callback callback);
    ~ProfileCycleHotkey();

    ProfileCycleHotkey(const ProfileCycleHotkey&) = delete;
    ProfileCycleHotkey& operator=(const ProfileCycleHotkey&) = delete;

    // Starts the listener thread. Safe to call once; subsequent calls are ignored.
    void Start();

    // Signals the listener thread to exit and joins it. Safe to call multiple times.
    void Stop();

    // Applies a new hotkey (fsModifiers per RegisterHotKey semantics; vk == 0 unregisters).
    // Thread-safe; takes effect on the listener thread.
    void Update(UINT modifiers, UINT vk);

    // A hotkey in the form RegisterHotKey takes.
    struct Hotkey
    {
        UINT modifiers = 0;
        UINT vk = 0;
    };

    // A hotkey as one value, so that Update can publish the modifiers and the key together and the
    // listener thread reads both from the same Update. Read apart, a registration that runs while
    // Update(0, 0) is turning the hotkey off could pair the old key with the new, empty modifiers and
    // register the bare key for every program, until the next registration a moment later.
    static constexpr uint64_t PackHotkey(const UINT modifiers, const UINT vk) noexcept
    {
        return (static_cast<uint64_t>(modifiers) << 32) | vk;
    }

    static constexpr Hotkey UnpackHotkey(const uint64_t packed) noexcept
    {
        return Hotkey{ static_cast<UINT>(packed >> 32), static_cast<UINT>(packed & 0xFFFFFFFFu) };
    }

    // Checks a "cycleHotkey" entry of deviceProfiles.json and returns the hotkey it stands for, or
    // nothing when it must not be registered. The entry is only ever written by hand, so it can hold
    // anything. `code` is the JSON number as read: it has to be a whole number that is the virtual
    // key of a keyboard key (up to 0xFE; not a mouse button) and not a modifier. At least one of
    // Win, Ctrl and Alt is required: RegisterHotKey accepts a key with no modifier, or with Shift
    // alone, and would then take a plain key (a letter) away from every program until the file is
    // corrected.
    static std::optional<Hotkey> ParseHotkey(const double code, const bool win, const bool ctrl, const bool alt, const bool shift) noexcept
    {
        // The range is checked on the number as read: converting a double that the target type cannot
        // hold is undefined. Written so that NaN, which compares false with everything, is refused.
        if (!(code >= 1 && code <= 0xFE) || code != std::floor(code))
        {
            return std::nullopt;
        }

        if (!win && !ctrl && !alt)
        {
            return std::nullopt;
        }

        // Not a key a hotkey can end in: a mouse button (1, 2, 4, 5, 6; 3 is the Break key and 7 is
        // reserved), or a modifier, which would make a hotkey of modifiers alone (Ctrl+Shift) that is
        // pressed on the way to others.
        const UINT vk = static_cast<UINT>(code);
        const bool mouseButtonOrReserved = vk < VK_BACK && vk != VK_CANCEL;
        const bool modifierKey = vk == VK_SHIFT || vk == VK_CONTROL || vk == VK_MENU || vk == VK_LWIN || vk == VK_RWIN || (vk >= VK_LSHIFT && vk <= VK_RMENU);
        if (mouseButtonOrReserved || modifierKey)
        {
            return std::nullopt;
        }

        Hotkey hotkey;
        hotkey.vk = vk;
        hotkey.modifiers = (win ? MOD_WIN : 0u) | (ctrl ? MOD_CONTROL : 0u) | (alt ? MOD_ALT : 0u) | (shift ? MOD_SHIFT : 0u);
        return hotkey;
    }

    // The same for the "cycleHotkey" object as it stands in the file: { "code": 80, "ctrl": true, ... }.
    // "code" has to be a number. win, ctrl, alt and shift may be left out (false) but have to be true
    // or false when they are there: "ctrl": "true" is refused, not read as false, so that no other
    // combination than the one written is registered. Nothing is thrown for a member of the wrong
    // type; the caller would otherwise discard the keyboard assignments read from the same file.
    static std::optional<Hotkey> ParseHotkeyEntry(const json::JsonObject& entry) noexcept
    {
        try
        {
            const auto code = entry.TryLookup(L"code");
            if (!code || code.ValueType() != json::JsonValueType::Number)
            {
                return std::nullopt;
            }

            bool flags[4] = {};
            const wchar_t* const names[4] = { L"win", L"ctrl", L"alt", L"shift" };
            for (int i = 0; i < 4; ++i)
            {
                const auto flag = entry.TryLookup(names[i]);
                if (!flag)
                {
                    continue;
                }

                if (flag.ValueType() != json::JsonValueType::Boolean)
                {
                    return std::nullopt;
                }

                flags[i] = flag.GetBoolean();
            }

            return ParseHotkey(code.GetNumber(), flags[0], flags[1], flags[2], flags[3]);
        }
        catch (...)
        {
            return std::nullopt;
        }
    }

private:
    static const inline UINT ApplyHotkeyMessage = WM_APP + 2;
    static const inline int HotkeyId = 1;

    static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam);

    void ThreadMain();
    void ApplyPendingRegistration(HWND hwnd);

    Callback m_callback;
    std::thread m_thread;
    std::atomic<HWND> m_hwnd{ nullptr };
    std::atomic<DWORD> m_threadId{ 0 };
    std::atomic_bool m_started{ false };
    std::atomic<uint64_t> m_pendingHotkey{ 0 }; // PackHotkey(modifiers, vk); vk == 0: no hotkey
    bool m_registered = false; // listener-thread only

    // Manual-reset event the worker sets once its message queue exists (after CreateWindowExW),
    // or once it has bailed out. Stop() waits on it (bounded) before PostThreadMessageW, so that
    // normally WM_QUIT is not posted before the thread has a queue. A worker slower than that wait
    // checks m_started once its queue exists and skips its message loop (see ThreadMain).
    HANDLE m_readyEvent{ nullptr };
};
