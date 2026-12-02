#pragma once

#include <atomic>
#include <cmath>
#include <functional>
#include <optional>
#include <thread>

#include <Windows.h>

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

    // Checks a "cycleHotkey" entry of deviceProfiles.json and returns the hotkey it stands for, or
    // nothing when it must not be registered. The entry is only ever written by hand, so it can hold
    // anything. `code` is the JSON number as read: it has to be a whole number that is a virtual key
    // (1 to 0xFE). At least one of Win, Ctrl and Alt is required: RegisterHotKey accepts a key with
    // no modifier, or with Shift alone, and would then take a plain key (a letter) away from every
    // program until the file is corrected.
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

        Hotkey hotkey;
        hotkey.vk = static_cast<UINT>(code);
        hotkey.modifiers = (win ? MOD_WIN : 0u) | (ctrl ? MOD_CONTROL : 0u) | (alt ? MOD_ALT : 0u) | (shift ? MOD_SHIFT : 0u);
        return hotkey;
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
    std::atomic<UINT> m_pendingModifiers{ 0 };
    std::atomic<UINT> m_pendingVk{ 0 };
    bool m_registered = false; // listener-thread only

    // Manual-reset event the worker sets once its message queue exists (after CreateWindowExW),
    // or once it has bailed out. Stop() waits on it before PostThreadMessageW so WM_QUIT is never
    // posted before the thread has a queue (which would lose the quit and block join() forever).
    HANDLE m_readyEvent{ nullptr };
};
