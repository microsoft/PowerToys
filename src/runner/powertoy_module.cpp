#include "pch.h"
#include "powertoy_module.h"
#include "centralized_kb_hook.h"
#include "centralized_hotkeys.h"
#include <common/logger/logger.h>
#include <common/utils/package.h>
#include <common/utils/winapi_error.h>
#include <cwchar>

namespace
{
    bool loadingAllowed = false; // Guarded by modules_mutex().
}

bool ModuleRegistration::enabled_by_default() const
{
    if (defaultEnabledOverride)
    {
        return defaultEnabledOverride();
    }

    switch (defaultEnabled)
    {
    case DefaultEnabled::Yes:
        return true;
    case DefaultEnabled::BeforeWindows11:
        return !package::IsWin11OrGreater();
    default:
        return false;
    }
}

const ModuleRegistration* find_known_module(std::wstring_view key)
{
    for (const auto& registration : known_modules())
    {
        if (registration.key == key || registration.settings_key() == key)
        {
            return &registration;
        }
    }
    return nullptr;
}

std::mutex& modules_mutex()
{
    static std::mutex mutex;
    return mutex;
}

std::map<std::wstring, PowertoyModule>& modules()
{
    static std::map<std::wstring, PowertoyModule> modules;
    return modules;
}

void set_module_loading_allowed(bool allowed)
{
    std::scoped_lock lock(modules_mutex());
    loadingAllowed = allowed;
}

PowertoyModule* find_loaded_module(const std::wstring& key)
{
    std::scoped_lock lock(modules_mutex());
    const auto loaded = modules().find(key);
    return loaded != modules().end() ? &loaded->second : nullptr;
}

PowertoyModule* load_known_module(const std::wstring& key, [[maybe_unused]] bool showLoadError)
{
    const auto* registration = find_known_module(key);
    if (!registration)
    {
        return nullptr;
    }
    const std::wstring runtimeKey{ registration->key };
    {
        std::scoped_lock lock(modules_mutex());
        if (const auto loaded = modules().find(runtimeKey); loaded != modules().end())
        {
            return &loaded->second;
        }
        if (!loadingAllowed)
        {
            return nullptr;
        }
    }

    // Load outside the lock: module construction runs third-party code, and the failure
    // dialog pumps messages that can re-enter Runner on this thread.
    const auto path = registration->dllPath;
    try
    {
        auto module = load_powertoy(path);
        std::scoped_lock lock(modules_mutex());
        return &modules().emplace(runtimeKey, std::move(module)).first->second;
    }
    catch (const winrt::hresult_error& error)
    {
        Logger::error(L"Failed to load {}: {}", path, error.message());
    }
    catch (const std::exception& error)
    {
        Logger::error("Failed to load {}: {}", winrt::to_string(path), error.what());
    }

#ifndef _DEBUG
    if (showLoadError)
    {
        const std::wstring message = L"Failed to load " + std::wstring(path);
        MessageBoxW(nullptr, message.c_str(), L"PowerToys", MB_OK | MB_ICONERROR);
    }
#endif
    return nullptr;
}

PowertoyModule* get_module_for_enabled_state(const std::wstring& key, bool& enabled, bool showLoadError)
{
    const auto* registration = find_known_module(key);
    if (!registration)
    {
        return nullptr;
    }
    enabled = registration->apply_policy(enabled);
    if (auto* loaded = find_loaded_module(std::wstring{ registration->key }))
    {
        return loaded;
    }
    return enabled ? load_known_module(key, showLoadError) : nullptr;
}

json::JsonObject get_module_state_snapshot(const StartupModulePlan& startupPlan)
{
    json::JsonObject states;
    for (const auto& registration : known_modules())
    {
        const bool enabled = std::find(startupPlan.enabledModules.begin(), startupPlan.enabledModules.end(), &registration) != startupPlan.enabledModules.end();
        states.SetNamedValue(std::wstring{ registration.key }, json::value(enabled));
    }
    return states;
}

PowertoyModule load_powertoy(const std::wstring_view filename)
{
    auto handle = winrt::check_pointer(LoadLibraryW(filename.data()));
    auto create = reinterpret_cast<powertoy_create_func>(GetProcAddress(handle, "powertoy_create"));
    if (!create)
    {
        FreeLibrary(handle);
        winrt::throw_last_error();
    }
    auto pt_module = create();
    if (!pt_module)
    {
        FreeLibrary(handle);
        winrt::throw_hresult(winrt::hresult(E_POINTER));
    }
    return PowertoyModule(pt_module, handle);
}

std::optional<json::JsonObject> PowertoyModule::json_config() const
{
    if (!pt_module)
    {
        return std::nullopt;
    }

    int required_size = 0;
    pt_module->get_config(nullptr, &required_size);

    constexpr int max_attempts = 4;
    for (int attempt = 0; attempt < max_attempts; ++attempt)
    {
        if (required_size <= 1)
        {
            return std::nullopt;
        }

        const size_t capacity = static_cast<size_t>(required_size);
        // Use a raw buffer with one extra sentinel null character (instead of std::wstring)
        // so the parsed view is always null-terminated (required by C++/WinRT hstring views)
        // and Debug CRT wcscpy_s fill bytes stay strictly within capacity.
        std::vector<wchar_t> buffer(capacity + 1, L'\0');
        int buffer_size = required_size;
        if (pt_module->get_config(buffer.data(), &buffer_size))
        {
            buffer[capacity] = L'\0';
            const size_t length = wcsnlen(buffer.data(), capacity);
            if (length == 0)
            {
                return std::nullopt;
            }

            return json::JsonObject::Parse(std::wstring_view(buffer.data(), length));
        }

        if (buffer_size <= required_size)
        {
            return std::nullopt;
        }

        required_size = buffer_size;
    }

    return std::nullopt;
}

PowertoyModule::PowertoyModule(PowertoyModuleIface* pt_module, HMODULE handle) :
    handle(handle), pt_module(pt_module), hkmng(HotkeyConflictDetector::HotkeyConflictManager::GetInstance())
{
    if (!pt_module)
    {
        throw std::runtime_error("Module not initialized");
    }

    remove_hotkey_records();
    update_hotkeys();
    UpdateHotkeyEx();
}

void PowertoyModule::update_hotkeys()
{
    CentralizedKeyboardHook::ClearModuleHotkeys(pt_module->get_key());

    size_t hotkeyCount = pt_module->get_hotkeys(nullptr, 0);
    std::vector<PowertoyModuleIface::Hotkey> hotkeys(hotkeyCount);
    pt_module->get_hotkeys(hotkeys.data(), hotkeyCount);

    auto modulePtr = pt_module.get();

    for (size_t i = 0; i < hotkeyCount; i++)
    {
        if (hotkeys[i].isShown)
        {
            hkmng.AddHotkey(hotkeys[i], pt_module->get_key(), static_cast<int>(i), pt_module->is_enabled());

            CentralizedKeyboardHook::SetHotkeyAction(pt_module->get_key(), hotkeys[i], [modulePtr, i] {
                Logger::trace(L"{} hotkey is invoked from Centralized keyboard hook", modulePtr->get_key());
                return modulePtr->on_hotkey(i);
            });
        }
    }
}

void PowertoyModule::UpdateHotkeyEx()
{
    CentralizedHotkeys::UnregisterHotkeysForModule(pt_module->get_key());
    CentralizedKeyboardHook::ClearPressedKeyActions(pt_module->get_key());

    auto container = pt_module->GetHotkeyEx();
    if (container.has_value() && pt_module->is_enabled())
    {
        hkmng.RemoveHotkeyByModule(pt_module->get_key());

        auto hotkey = container.value();
        auto modulePtr = pt_module.get();
        auto action = [modulePtr](WORD /*modifiersMask*/, WORD /*vkCode*/) {
            Logger::trace(L"{} hotkey Ex is invoked from Centralized keyboard hook", modulePtr->get_key());
            modulePtr->OnHotkeyEx();
        };

        HotkeyConflictDetector::Hotkey _hotkey = HotkeyConflictDetector::ShortcutToHotkey({ hotkey.modifiersMask, hotkey.vkCode });
        hkmng.AddHotkey(_hotkey, pt_module->get_key(), 0, pt_module->is_enabled()); // This is the only one activation hotkey, so we use "0" as the name.

        CentralizedHotkeys::AddHotkeyAction({ hotkey.modifiersMask, hotkey.vkCode }, { pt_module->get_key(), action });
    }

    // HACK:
    // Just for enabling the shortcut guide legacy behavior of pressing the Windows Key.
    // This is not the sort of behavior we'd like to have generalized on other modules.
    // But this was a way to bring back the long windows key behavior that the community wanted back while maintaining the separate process.
    if (pt_module->is_enabled() && pt_module->keep_track_of_pressed_win_key())
    {
        auto modulePtr = pt_module.get();
        auto action = [modulePtr] {
            if (modulePtr->is_enabled())
            {
                return modulePtr->on_hotkey(PowertoyModuleIface::WIN_KEY_HOLD_HOTKEY_ID);
            }

            return false;
        };
        CentralizedKeyboardHook::AddPressedKeyAction(pt_module->get_key(), VK_LWIN, pt_module->milliseconds_win_key_must_be_pressed(), action);
        CentralizedKeyboardHook::AddPressedKeyAction(pt_module->get_key(), VK_RWIN, pt_module->milliseconds_win_key_must_be_pressed(), action);
    }
}
