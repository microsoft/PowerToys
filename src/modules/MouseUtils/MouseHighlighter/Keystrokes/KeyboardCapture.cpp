// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "KeyboardCapture.h"

#include <algorithm>
#include <utility>

#include "KeystrokeFormatter.h"
#include "PasswordFieldDetector.h"

namespace InputHighlighter
{
    KeyboardCapture* KeyboardCapture::s_instance = nullptr;

    namespace
    {
        // Left Ctrl that Windows adds in front of right Alt on layouts with AltGr.
        constexpr DWORD AltGrScanCode = 0x21D;

        // Used by PowerToys for key events that must not be seen as input, see
        // centralized_kb_hook.cpp.
        constexpr DWORD DummyKey = 0xFF;

        // dwExtraInfo values of Keyboard Manager, see KeyboardManagerConstants.h.
        constexpr ULONG_PTR RemappedKeyFlag = 0x11;
        constexpr ULONG_PTR RemappedShortcutFlag = 0x101;
        constexpr ULONG_PTR SuppressFlag = 0x111;

        // How often to check whether focus has left a password field.
        constexpr DWORD PasswordCheckIntervalMs = 250;

        // GetKeyState only follows the focused app's input when this thread owns it.
        // GetAsyncKeyState reports the real state, but not yet for the key in the hook.
#pragma warning(suppress : 26497) // It can't be constexpr, because it reads the keyboard state.
        Modifiers GetModifiers(DWORD vk, bool isDown, bool isAltGr)
        {
            const auto isPressed = [&](int key) {
                return static_cast<DWORD>(key) == vk ? isDown : (GetAsyncKeyState(key) & 0x8000) != 0;
            };

            Modifiers mods{};
            mods[Mod_Ctrl] = (isPressed(VK_LCONTROL) && !isAltGr) || isPressed(VK_RCONTROL);
            mods[Mod_Alt] = isPressed(VK_LMENU) || isPressed(VK_RMENU);
            mods[Mod_Shift] = isPressed(VK_LSHIFT) || isPressed(VK_RSHIFT);
            mods[Mod_Win] = isPressed(VK_LWIN) || isPressed(VK_RWIN);
            return mods;
        }

        HKL GetFocusedLayout()
        {
            const HWND window = GetForegroundWindow();
            return GetKeyboardLayout(window ? GetWindowThreadProcessId(window, nullptr) : 0);
        }
    }

    KeyboardCapture::~KeyboardCapture()
    {
        Stop();
    }

    bool KeyboardCapture::Start(std::function<void()> notify)
    {
        if (IsRunning())
        {
            return true;
        }

        m_notify = std::move(notify);
        m_stopEvent.attach(CreateEventW(nullptr, TRUE, FALSE, nullptr));
        m_keysEvent.attach(CreateEventW(nullptr, FALSE, FALSE, nullptr));
        winrt::handle started{ CreateEventW(nullptr, TRUE, FALSE, nullptr) };
        if (!m_stopEvent || !m_keysEvent || !started || s_instance)
        {
            return false;
        }

        s_instance = this;
        m_hookThread = std::thread(&KeyboardCapture::HookThread, this, started.get());
        WaitForSingleObject(started.get(), INFINITE);

        if (!m_isHookInstalled)
        {
            m_hookThread.join();
            s_instance = nullptr;
            return false;
        }

        m_translateThread = std::thread(&KeyboardCapture::TranslateThread, this);
        return true;
    }

    void KeyboardCapture::Stop()
    {
        if (!IsRunning())
        {
            return;
        }

        PostThreadMessageW(m_hookThreadId, WM_QUIT, 0, 0);
        m_hookThread.join();
        s_instance = nullptr;

        SetEvent(m_stopEvent.get());
        m_translateThread.join();

        RawKey key;
        while (m_keys.try_pop(key))
        {
        }
        TakeEvents();
    }

    std::vector<KeystrokeEvent> KeyboardCapture::TakeEvents()
    {
        const std::scoped_lock lock(m_eventsMutex);
        return std::exchange(m_events, {});
    }

    void KeyboardCapture::HookThread(HANDLE started)
    {
        // Creates the message queue, so that Stop can always post to it.
        MSG msg;
        PeekMessageW(&msg, nullptr, WM_USER, WM_USER, PM_NOREMOVE);

        m_hookThreadId = GetCurrentThreadId();
        m_isAltGr = false;

        const HHOOK hook = SetWindowsHookExW(WH_KEYBOARD_LL, HookProc, GetModuleHandleW(nullptr), 0);
        m_isHookInstalled = hook != nullptr;
        SetEvent(started);
        if (!hook)
        {
            return;
        }

        while (GetMessageW(&msg, nullptr, 0, 0) > 0)
        {
            DispatchMessageW(&msg);
        }

        UnhookWindowsHookEx(hook);
    }

    LRESULT CALLBACK KeyboardCapture::HookProc(int nCode, WPARAM wParam, LPARAM lParam) noexcept
    {
        auto* self = s_instance;
        if (nCode != HC_ACTION || !self)
        {
            return CallNextHookEx(nullptr, nCode, wParam, lParam);
        }

        const auto key = *reinterpret_cast<const KBDLLHOOKSTRUCT*>(lParam);
        const bool isDown = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;

        if (key.vkCode == DummyKey || key.dwExtraInfo == SuppressFlag)
        {
            return CallNextHookEx(nullptr, nCode, wParam, lParam);
        }

        if (key.vkCode == VK_LCONTROL && key.scanCode == AltGrScanCode)
        {
            self->m_isAltGr = isDown;
            return CallNextHookEx(nullptr, nCode, wParam, lParam);
        }

        // The release is missed when the session is locked.
        if (key.vkCode != VK_RMENU && (GetAsyncKeyState(VK_RMENU) & 0x8000) == 0)
        {
            self->m_isAltGr = false;
        }

        const Modifiers mods = GetModifiers(key.vkCode, isDown, self->m_isAltGr);

        if (key.dwExtraInfo == RemappedKeyFlag || key.dwExtraInfo == RemappedShortcutFlag)
        {
            const LRESULT result = CallNextHookEx(nullptr, nCode, wParam, lParam);
            self->m_sawRemappedKey = true;
            self->Record(key, isDown, mods);
            return result;
        }

        // When Keyboard Manager remaps a key, it swallows the original and sends the new
        // one from inside its own hook. Show only the new one. Keys that are swallowed
        // for other reasons, such as shortcuts of other utilities, are shown.
        self->m_sawRemappedKey = false;
        self->m_isOwnShortcut = false;
        const LRESULT result = CallNextHookEx(nullptr, nCode, wParam, lParam);
        if (result == 0 || !self->m_sawRemappedKey)
        {
            self->Record(key, isDown, mods);
        }
        return result;
    }

    void KeyboardCapture::Record(const KBDLLHOOKSTRUCT& key, bool isDown, const Modifiers& mods)
    {
        RawKey raw;
        raw.vk = key.vkCode;
        raw.scanCode = key.scanCode;
        raw.isDown = isDown;
        raw.isCapsLockOn = (GetKeyState(VK_CAPITAL) & 1) != 0;
        raw.isAltGr = m_isAltGr;
        raw.mods = mods;
        raw.isHidden = isDown && m_isOwnShortcut;

        if (m_keys.try_push(raw))
        {
            SetEvent(m_keysEvent.get());
        }
    }

    void KeyboardCapture::TranslateThread()
    {
        winrt::init_apartment(winrt::apartment_type::multi_threaded);
        {
            PasswordFieldDetector detector;
            KeystrokeTranslator translator;
            bool wasPasswordField = false;

            const HANDLE handles[] = { m_stopEvent.get(), m_keysEvent.get() };
            for (;;)
            {
                const DWORD wait = WaitForMultipleObjects(ARRAYSIZE(handles), handles, FALSE, wasPasswordField ? PasswordCheckIntervalMs : INFINITE);
                if (wait == WAIT_TIMEOUT)
                {
                    wasPasswordField = detector.IsPasswordFieldFocused();
                    continue;
                }
                if (wait != WAIT_OBJECT_0 + 1)
                {
                    break;
                }

                const HKL layout = GetFocusedLayout();
                std::vector<KeystrokeEvent> events;
                RawKey key;
                while (m_keys.try_pop(key))
                {
                    events.push_back(translator.Translate(key, layout));
                }

                if (std::any_of(events.begin(), events.end(), Formatter::RevealsPassword))
                {
                    // Focus may have moved since the keys were pressed, for example because
                    // the last one submitted the password. Hide them in both cases.
                    const bool isPasswordField = detector.IsPasswordFieldFocused();
                    if (isPasswordField || wasPasswordField)
                    {
                        std::erase_if(events, Formatter::RevealsPassword);
                    }
                    wasPasswordField = isPasswordField;
                }

                Publish(std::move(events));
            }
        }
        winrt::uninit_apartment();
    }

    void KeyboardCapture::Publish(std::vector<KeystrokeEvent> events)
    {
        if (events.empty())
        {
            return;
        }

        bool wasEmpty;
        {
            const std::scoped_lock lock(m_eventsMutex);
            wasEmpty = m_events.empty();
            m_events.insert(m_events.end(), std::make_move_iterator(events.begin()), std::make_move_iterator(events.end()));
        }

        if (wasEmpty)
        {
            m_notify();
        }
    }
}