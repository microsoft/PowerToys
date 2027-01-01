// dllmain.cpp : Defines the entry point for the DLL application.
#include "pch.h"

#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/gpo.h>

#include "Dimmer.h"
#include "trace.h"

extern "C" IMAGE_DOS_HEADER __ImageBase;

BOOL APIENTRY DllMain(HMODULE /*hModule*/, DWORD ul_reason_for_call, LPVOID /*lpReserved*/)
{
    switch (ul_reason_for_call)
    {
    case DLL_PROCESS_ATTACH:
        Trace::RegisterProvider();
        break;
    case DLL_THREAD_ATTACH:
    case DLL_THREAD_DETACH:
        break;
    case DLL_PROCESS_DETACH:
        Trace::UnregisterProvider();
        break;
    }
    return TRUE;
}

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_WIN[] = L"win";
    const wchar_t JSON_KEY_ALT[] = L"alt";
    const wchar_t JSON_KEY_CTRL[] = L"ctrl";
    const wchar_t JSON_KEY_SHIFT[] = L"shift";
    const wchar_t JSON_KEY_CODE[] = L"code";
    const wchar_t JSON_KEY_ACTIVATION_SHORTCUT[] = L"activation_shortcut";

    const wchar_t MODULE_NAME[] = L"Dimmer";
    const wchar_t MODULE_DESC[] = L"Darken everything except the window you are using.";
}

// Implement the PowerToy Module Interface and all the required methods.
class DimmerModule : public PowertoyModuleIface
{
private:
    // Exists only while the module is enabled.
    std::unique_ptr<Dimmer> m_dimmer;
    DimmerSettings m_settings;

    // Default: Win+Shift+D
    Hotkey m_hotkey{ .win = true, .ctrl = false, .shift = true, .alt = false, .key = 'D' };

    void parse_settings(PowerToysSettings::PowerToyValues& values)
    {
        m_settings.strength = values.get_int_value(L"strength").value_or(m_settings.strength);
        m_settings.extraDesktopDimming = values.get_int_value(L"extraDesktopDimming").value_or(m_settings.extraDesktopDimming);
        m_settings.extraTaskbarDimming = values.get_int_value(L"extraTaskbarDimming").value_or(m_settings.extraTaskbarDimming);
        m_settings.taskbarDimming = static_cast<TaskbarDimming>(std::clamp(
            values.get_int_value(L"taskbarDimming").value_or(static_cast<int>(m_settings.taskbarDimming)),
            static_cast<int>(TaskbarDimming::Always),
            static_cast<int>(TaskbarDimming::Never)));
        m_settings.alwaysDimDesktop = values.get_bool_value(L"alwaysDimDesktop").value_or(m_settings.alwaysDimDesktop);
        m_settings.doNotActivateOnGameMode = values.get_bool_value(L"doNotActivateOnGameMode").value_or(m_settings.doNotActivateOnGameMode);

        try
        {
            const auto properties = values.get_raw_json().GetNamedObject(JSON_KEY_PROPERTIES);
            if (properties.HasKey(JSON_KEY_ACTIVATION_SHORTCUT))
            {
                const auto shortcut = properties.GetNamedObject(JSON_KEY_ACTIVATION_SHORTCUT);
                Hotkey hotkey;
                hotkey.win = shortcut.GetNamedBoolean(JSON_KEY_WIN);
                hotkey.alt = shortcut.GetNamedBoolean(JSON_KEY_ALT);
                hotkey.shift = shortcut.GetNamedBoolean(JSON_KEY_SHIFT);
                hotkey.ctrl = shortcut.GetNamedBoolean(JSON_KEY_CTRL);
                hotkey.key = static_cast<unsigned char>(shortcut.GetNamedNumber(JSON_KEY_CODE));
                m_hotkey = hotkey;
            }
        }
        catch (...)
        {
            Logger::warn("Failed to read the Dimmer activation shortcut from settings");
        }
    }

public:
    DimmerModule()
    {
        LoggerHelpers::init_logger(MODULE_NAME, L"ModuleInterface", LogSettings::dimmerLoggerName);

        try
        {
            auto values = PowerToysSettings::PowerToyValues::load_from_settings_file(MODULE_NAME);
            parse_settings(values);
        }
        catch (std::exception&)
        {
            // Error while loading from the settings file. Let default values stay as they are.
        }
    }

    virtual void destroy() override
    {
        // Joins the overlay thread before the runner unloads this DLL.
        m_dimmer.reset();
        delete this;
    }

    virtual const wchar_t* get_name() override
    {
        return MODULE_NAME;
    }

    virtual const wchar_t* get_key() override
    {
        return MODULE_NAME;
    }

    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredDimmerEnabledValue();
    }

    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        PowerToysSettings::Settings settings(hinstance, get_name());
        settings.set_description(MODULE_DESC);
        settings.set_overview_link(L"https://aka.ms/PowerToysOverview_Dimmer");

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            auto values = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
            parse_settings(values);
            values.save_to_settings_file();
            Logger::info("Received new Dimmer settings");

            if (m_dimmer)
            {
                m_dimmer->UpdateSettings(m_settings);
            }
        }
        catch (std::exception&)
        {
            Logger::error("Failed to apply the Dimmer configuration");
        }
    }

    virtual void enable() override
    {
        if (!m_dimmer)
        {
            m_dimmer = std::make_unique<Dimmer>(reinterpret_cast<HINSTANCE>(&__ImageBase), m_settings);
            m_dimmer->Toggle(); // enabling the module turns dimming on right away
            Trace::EnableDimmer(true);
        }
    }

    virtual void disable() override
    {
        if (m_dimmer)
        {
            m_dimmer.reset();
            Trace::EnableDimmer(false);
        }
    }

    virtual bool is_enabled() override
    {
        return m_dimmer != nullptr;
    }

    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    virtual size_t get_hotkeys(Hotkey* hotkeys, size_t buffer_size) override
    {
        if (hotkeys && buffer_size >= 1)
        {
            hotkeys[0] = m_hotkey;
        }

        return 1;
    }

    virtual bool on_hotkey(size_t /*hotkeyId*/) override
    {
        if (!m_dimmer)
        {
            return false;
        }

        m_dimmer->Toggle();
        return true;
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new DimmerModule();
}
