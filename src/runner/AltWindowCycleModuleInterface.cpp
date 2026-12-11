#include "pch.h"

#include "ModuleInterfaces.h"
#include <common/logger/logger.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/gpo.h>

#include <AltWindowCycle/AltWindowCycle.h>
#include <AltWindowCycle/AltWindowCycleLogic.h>
#include "trace.h"

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_WIN[] = L"win";
    const wchar_t JSON_KEY_ALT[] = L"alt";
    const wchar_t JSON_KEY_CTRL[] = L"ctrl";
    const wchar_t JSON_KEY_SHIFT[] = L"shift";
    const wchar_t JSON_KEY_CODE[] = L"code";
    const wchar_t JSON_KEY_NEXT_WINDOW_SHORTCUT[] = L"next_window_shortcut";
    const wchar_t JSON_KEY_PREVIOUS_WINDOW_SHORTCUT[] = L"previous_window_shortcut";

    // ` ~ key (VK_OEM_3) on US layouts.
    const unsigned char DEFAULT_BACKTICK_VK = 0xC0;

    // The configurable hotkeys stay in Settings UI order. Escape is handled by a
    // scoped low-level hook inside the module while the overlay is visible, so it
    // deliberately does not appear here.
    enum HotkeyId : size_t
    {
        HotkeyNext = 0,
        HotkeyPrevious,
        HotkeyCount
    };

    static unsigned int ModifierMaskFromHotkey(const PowertoyModuleIface::Hotkey& hotkey)
    {
        unsigned int modifiers = 0;
        if (hotkey.alt)
        {
            modifiers |= AltWindowCycleLogic::ModifierAlt;
        }
        if (hotkey.ctrl)
        {
            modifiers |= AltWindowCycleLogic::ModifierCtrl;
        }
        if (hotkey.shift)
        {
            modifiers |= AltWindowCycleLogic::ModifierShift;
        }
        if (hotkey.win)
        {
            modifiers |= AltWindowCycleLogic::ModifierWin;
        }

        return AltWindowCycleLogic::StableHoldModifiers(modifiers);
    }

    // The overlay commits when the held modifier is released, so a shortcut with no
    // modifier at all would flash the overlay and immediately dismiss it. Settings UI
    // won't produce one, but a hand-edited settings.json can.
    static bool HasModifier(const PowertoyModuleIface::Hotkey& hotkey)
    {
        return hotkey.win || hotkey.ctrl || hotkey.shift || hotkey.alt;
    }
}

// Implement the PowerToy Module Interface and all the required methods.
class AltWindowCycleModuleInterface : public PowertoyModuleIface
{
private:
    bool m_enabled = false;

    // Cycle to the next window of the focused app.
    PowertoyModuleIface::Hotkey m_nextHotkey;
    // Cycle to the previous window of the focused app.
    PowertoyModuleIface::Hotkey m_previousHotkey;

    void init_settings();
    void parse_settings(PowerToysSettings::PowerToyValues& settings);

    static void parse_hotkey(const winrt::Windows::Data::Json::JsonObject& properties,
                             const wchar_t* key,
                             PowertoyModuleIface::Hotkey& hotkey)
    {
        try
        {
            auto jsonHotkeyObject = properties.GetNamedObject(key);
            hotkey.win = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_WIN);
            hotkey.alt = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_ALT);
            hotkey.shift = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_SHIFT);
            hotkey.ctrl = jsonHotkeyObject.GetNamedBoolean(JSON_KEY_CTRL);
            hotkey.key = static_cast<unsigned char>(jsonHotkeyObject.GetNamedNumber(JSON_KEY_CODE));
        }
        catch (...)
        {
            Logger::error("Failed to initialize AltWindowCycle shortcut from settings");
        }
    }

public:
    AltWindowCycleModuleInterface()
    {
        init_settings();
    }

    virtual void destroy() override
    {
        // Join the UI thread before the runner releases module state.
        ShutdownAltWindowCycle(true); // idempotent
        delete this;
    }

    virtual const wchar_t* get_name() override
    {
        return L"AltWindowCycle";
    }

    virtual const wchar_t* get_key() override
    {
        return L"AltWindowCycle";
    }

    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredAltWindowCycleEnabledValue();
    }

    virtual void call_custom_action(const wchar_t* /*action*/) override
    {
    }

    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            parse_settings(values);
            values.save_to_settings_file();
        }
        catch (std::exception&)
        {
            // Improper JSON.
        }
    }

    virtual void enable() override
    {
        m_enabled = InitializeAltWindowCycle(GetModuleHandleW(nullptr));
        if (m_enabled)
        {
            Trace::AltWindowCycle::Enable(true);
        }
    }

    virtual void disable() override
    {
        m_enabled = false;
        Trace::AltWindowCycle::Enable(false);

        // disable() runs on the runner thread that services the centralized
        // low-level keyboard hook, so it must never block on the UI thread.
        ShutdownAltWindowCycle(false);
    }

    virtual bool is_enabled() override
    {
        return m_enabled;
    }

    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    virtual size_t get_hotkeys(Hotkey* hotkeys, size_t buffer_size) override
    {
        if (hotkeys && buffer_size >= HotkeyCount)
        {
            hotkeys[HotkeyNext] = m_nextHotkey;
            hotkeys[HotkeyPrevious] = m_previousHotkey;
        }

        return HotkeyCount;
    }

    virtual bool on_hotkey(size_t hotkeyId) override
    {
        if (!m_enabled)
        {
            return false;
        }

        if (hotkeyId == HotkeyNext)
        {
            Trace::AltWindowCycle::CycleWindow(true);
            return HandleAltWindowCycleHotkey(true, ModifierMaskFromHotkey(m_nextHotkey));
        }

        if (hotkeyId == HotkeyPrevious)
        {
            Trace::AltWindowCycle::CycleWindow(false);
            return HandleAltWindowCycleHotkey(false, ModifierMaskFromHotkey(m_previousHotkey));
        }

        return false;
    }
};

void AltWindowCycleModuleInterface::init_settings()
{
    try
    {
        PowerToysSettings::PowerToyValues settings =
            PowerToysSettings::PowerToyValues::load_from_settings_file(AltWindowCycleModuleInterface::get_key());
        parse_settings(settings);
    }
    catch (std::exception&)
    {
        // Error while loading from the settings file. Let default values stay as they are.
    }
}

void AltWindowCycleModuleInterface::parse_settings(PowerToysSettings::PowerToyValues& settings)
{
    // Reset to defaults before parsing so removed/invalid values fall back cleanly.
    m_nextHotkey = PowertoyModuleIface::Hotkey{};
    m_previousHotkey = PowertoyModuleIface::Hotkey{};

    auto settingsObject = settings.get_raw_json();
    if (settingsObject.GetView().Size() && settingsObject.HasKey(JSON_KEY_PROPERTIES))
    {
        auto properties = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES);
        if (properties.HasKey(JSON_KEY_NEXT_WINDOW_SHORTCUT))
        {
            parse_hotkey(properties, JSON_KEY_NEXT_WINDOW_SHORTCUT, m_nextHotkey);
        }
        if (properties.HasKey(JSON_KEY_PREVIOUS_WINDOW_SHORTCUT))
        {
            parse_hotkey(properties, JSON_KEY_PREVIOUS_WINDOW_SHORTCUT, m_previousHotkey);
        }
    }
    else
    {
        Logger::info("AltWindowCycle settings are empty");
    }

    // Default: Alt+` cycles to the next window of the focused app.
    if (!m_nextHotkey.key || !HasModifier(m_nextHotkey))
    {
        m_nextHotkey.win = false;
        m_nextHotkey.ctrl = false;
        m_nextHotkey.shift = false;
        m_nextHotkey.alt = true;
        m_nextHotkey.key = DEFAULT_BACKTICK_VK;
    }

    // Default: Shift+Alt+` cycles to the previous window of the focused app.
    if (!m_previousHotkey.key || !HasModifier(m_previousHotkey))
    {
        m_previousHotkey.win = false;
        m_previousHotkey.ctrl = false;
        m_previousHotkey.shift = true;
        m_previousHotkey.alt = true;
        m_previousHotkey.key = DEFAULT_BACKTICK_VK;
    }
}

PowertoyModuleIface* CreateAltWindowCycleModule()
{
    return new AltWindowCycleModuleInterface();
}
