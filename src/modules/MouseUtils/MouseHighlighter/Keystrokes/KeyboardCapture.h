// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Captures the keys pressed in any app, translated to KeystrokeEvents. Text typed in
// password fields is left out.
//
// A low-level keyboard hook only records keys. A second thread translates them and
// checks for password fields, which can take a while because it calls the focused app.
#pragma once

#include <atomic>
#include <functional>
#include <mutex>
#include <thread>
#include <vector>

#include <Windows.h>

#include <winrt/base.h>

#include "KeystrokeTranslator.h"
#include "KeystrokeTypes.h"

namespace InputHighlighter
{
    // Use from a single thread. Only one instance can run at a time.
    class KeyboardCapture
    {
    public:
        KeyboardCapture() = default;
        ~KeyboardCapture();

        KeyboardCapture(const KeyboardCapture&) = delete;
        KeyboardCapture& operator=(const KeyboardCapture&) = delete;

        // 'notify' is called on another thread when events are ready for TakeEvents.
        // Returns false when the hook can't be installed.
        bool Start(std::function<void()> notify);
        void Stop();
        bool IsRunning() const { return m_hookThread.joinable(); }

        std::vector<KeystrokeEvent> TakeEvents();

        // Hides the key that is being pressed. Call it from the PowerToys keyboard hook,
        // which runs while this one waits for the next hook.
        void HideCurrentKey() { m_isOwnShortcut = true; }

    private:
        static LRESULT CALLBACK HookProc(int nCode, WPARAM wParam, LPARAM lParam) noexcept;
        void Record(const KBDLLHOOKSTRUCT& key, bool isDown, const Modifiers& mods);
        void HookThread(HANDLE started);
        void TranslateThread();
        void Publish(std::vector<KeystrokeEvent> events);

        static KeyboardCapture* s_instance;

        std::function<void()> m_notify;
        std::thread m_hookThread;
        std::thread m_translateThread;
        DWORD m_hookThreadId = 0;
        bool m_isHookInstalled = false;
        winrt::handle m_stopEvent;
        winrt::handle m_keysEvent;

        // Hook thread only.
        bool m_isAltGr = false;
        bool m_sawRemappedKey = false;

        // Set from the PowerToys keyboard hook.
        std::atomic<bool> m_isOwnShortcut = false;

        SpscRing<RawKey, 1024> m_keys;

        std::mutex m_eventsMutex;
        std::vector<KeystrokeEvent> m_events;
    };
}