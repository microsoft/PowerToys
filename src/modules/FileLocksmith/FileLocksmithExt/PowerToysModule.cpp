#include "pch.h"

#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/logger/logger.h>
#include <common/logger/logger_settings.h>
#include <common/utils/logger_helper.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>
#include <optional>

#include "FileLocksmithLib/Constants.h"
#include "FileLocksmithLib/Settings.h"
#include "FileLocksmithLib/Trace.h"
#include "RuntimeRegistration.h"

#include "dllmain.h"
#include "Generated Files/resource.h"

class FileLocksmithModule : public PowertoyModuleIface
{
private:
    // Update registration based on enabled state
    void UpdateRegistration(bool enabled)
    {
        if (enabled)
        {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
            FileLocksmithRuntimeRegistration::EnsureRegistered();
            Logger::info(L"File Locksmith context menu registered");
#endif
        }
        else
        {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
            FileLocksmithRuntimeRegistration::Unregister();
            Logger::info(L"File Locksmith context menu unregistered");
#endif
        }
    }

    // Update Win11 sparse MSIX package registration based on whether top-level Win11 menu should be active
    void UpdateWin11PackageRegistration(bool shouldBeRegistered)
    {
        if (!package::IsWin11OrGreater())
        {
            return;
        }

        if (shouldBeRegistered)
        {
            std::wstring path = get_module_folderpath(globals::instance);
            std::wstring packageUri = path + L"\\FileLocksmithContextMenuPackage.msix";
            if (!package::IsPackageRegisteredWithPowerToysVersion(constants::nonlocalizable::ContextMenuPackageName))
            {
                package::RegisterSparsePackage(path, packageUri);
            }
        }
        else
        {
            package::UnRegisterPackage(constants::nonlocalizable::ContextMenuPackageName);
        }
    }

public:
    FileLocksmithModule()
    {
        LoggerHelpers::init_logger(constants::nonlocalizable::PowerToyName, L"ModuleInterface", LogSettings::fileLocksmithLoggerName);
        init_settings();
    }

    virtual const wchar_t* get_name() override
    {
        static WCHAR buffer[128];
        LoadStringW(globals::instance, IDS_FILELOCKSMITH_POWERTOYNAME, buffer, ARRAYSIZE(buffer));
        return buffer;
    }

    virtual const wchar_t* get_key() override
    {
        return constants::nonlocalizable::PowerToyKey;
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredFileLocksmithEnabledValue();
    }

    // Return JSON with the configuration options.
    // These are the settings shown on the settings page along with their current values.
    virtual bool get_config(_Out_ PWSTR buffer, _Out_ int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

        // Create a Settings object.
        PowerToysSettings::Settings settings(hinstance, get_name());

        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    // Passes JSON with the configuration settings for the powertoy.
    // This is called when the user hits Save on the settings page.
    virtual void set_config(PCWSTR config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            // Read both values first: value() throws if bool_show_extended_menu is missing or not a bool.
            const bool extended_only = values.get_bool_value(L"bool_show_extended_menu").value();
            const bool confirm_only_for_others = values.get_bool_value(L"bool_confirm_only_for_others").value_or(false);

            m_confirm_only_for_others = confirm_only_for_others;
            // Saves both values once and keeps the Win11 menu package in sync.
            toggle_extended_only(extended_only);
        }
        catch (std::exception& e)
        {
            Logger::error("Configuration parsing failed: {}", std::string{ e.what() });
        }
    }

    virtual void enable() override
    {
        Logger::info(L"File Locksmith enabled");

        m_enabled = true;
        m_extended_only = FileLocksmithSettingsInstance().GetShowInExtendedContextMenu();
        UpdateWin11PackageRegistration(m_enabled && !m_extended_only);
        UpdateRegistration(m_enabled);
    }

    virtual void disable() override
    {
        Logger::info(L"File Locksmith disabled");
        m_enabled = false;
        UpdateWin11PackageRegistration(false);
        UpdateRegistration(m_enabled);
    }

    virtual bool is_enabled() override
    {
        return m_enabled;
    }

    virtual void toggle_extended_only(bool extended_only)
    {
        Logger::info(L"File Locksmith toggle extended only");
        const bool changed = (m_extended_only != extended_only);
        m_extended_only = extended_only;
        save_settings();
        if (changed)
        {
            UpdateWin11PackageRegistration(m_enabled && !m_extended_only);
        }
    }

    virtual bool is_extended_only()
    {
        return m_extended_only;
    }

    virtual void destroy() override
    {
        delete this;
    }

private:
    bool m_enabled = false;
    bool m_extended_only = false;
    bool m_confirm_only_for_others{ false };

    void init_settings()
    {
        m_enabled = FileLocksmithSettingsInstance().GetEnabled();
        m_extended_only = FileLocksmithSettingsInstance().GetShowInExtendedContextMenu();
        m_confirm_only_for_others = FileLocksmithSettingsInstance().GetConfirmOnlyForOthers();
        UpdateRegistration(m_enabled);
        Trace::EnableFileLocksmith(m_enabled);
    }

    void save_settings()
    {
        auto& settings = FileLocksmithSettingsInstance();
        m_enabled = FileLocksmithSettingsInstance().GetEnabled();
        settings.SetExtendedContextMenuOnly(m_extended_only);
        settings.SetConfirmOnlyForOthers(m_confirm_only_for_others);

        settings.Save();
        Trace::EnableFileLocksmith(m_enabled);
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new FileLocksmithModule();
}
