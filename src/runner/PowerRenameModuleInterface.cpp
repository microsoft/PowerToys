#include "pch.h"

#include "ModuleInterfaces.h"
#include "Generated Files/resource.h"
#include "trace.h"

#include <common/logger/logger.h>
#include <common/utils/resources.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>

#include <powerrename/dll/PowerRenameConstants.h>
#include <powerrename/dll/RuntimeRegistration.h>
#include <powerrename/lib/Settings.h>

class PowerRenameModuleInterface : public PowertoyModuleIface
{
private:
    // Enabled by default
    bool m_enabled = false;
    std::wstring app_name;
    //contains the non localized key of the powertoy
    std::wstring app_key;

    // Update registration based on enabled state
    void UpdateRegistration(bool enabled)
    {
        if (enabled)
        {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
            PowerRenameRuntimeRegistration::EnsureRegistered();
            Logger::info(L"PowerRename context menu registered");
#endif
        }
        else
        {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
            PowerRenameRuntimeRegistration::Unregister();
            Logger::info(L"PowerRename context menu unregistered");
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
            std::wstring path = get_module_folderpath() + L"\\WinUI3Apps";
            std::wstring packageUri = path + L"\\PowerRenameContextMenuPackage.msix";
            if (!package::IsPackageRegisteredWithPowerToysVersion(PowerRenameConstants::ModulePackageDisplayName))
            {
                package::RegisterSparsePackage(path, packageUri);
            }
        }
        else
        {
            package::UnRegisterPackage(PowerRenameConstants::ModulePackageDisplayName);
        }
    }

public:
    // Return the localized display name of the powertoy
    virtual PCWSTR get_name() override
    {
        return app_name.c_str();
    }

    // Return the non localized key of the powertoy, this will be cached by the runner
    virtual const wchar_t* get_key() override
    {
        return app_key.c_str();
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredPowerRenameEnabledValue();
    }

    // Enable the powertoy
    virtual void enable() override
    {
        Logger::info(L"PowerRename enabled");
        m_enabled = true;

        UpdateWin11PackageRegistration(m_enabled && !CSettingsInstance().GetExtendedContextMenuOnly());
        UpdateRegistration(m_enabled);
    }

    // Disable the powertoy
    virtual void disable() override
    {
        m_enabled = false;
        Logger::info(L"PowerRename disabled");
        UpdateWin11PackageRegistration(false);
        UpdateRegistration(m_enabled);
    }

    // Returns if the powertoy is enabled
    virtual bool is_enabled() override
    {
        return m_enabled;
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

            auto& settings = CSettingsInstance();
            const bool prevExtendedOnly = settings.GetExtendedContextMenuOnly();
            const bool extendedOnly = values.get_bool_value(L"bool_show_extended_menu").value();

            settings.SetPersistState(values.get_bool_value(L"bool_persist_input").value());
            settings.SetMRUEnabled(values.get_bool_value(L"bool_mru_enabled").value());
            settings.SetMaxMRUSize(values.get_int_value(L"int_max_mru_size").value());
            settings.SetShowIconOnMenu(values.get_bool_value(L"bool_show_icon_on_menu").value());
            settings.SetExtendedContextMenuOnly(extendedOnly);
            settings.SetUseBoostLib(values.get_bool_value(L"bool_use_boost_lib").value());
            settings.Save();

            if (prevExtendedOnly != extendedOnly)
            {
                UpdateWin11PackageRegistration(m_enabled && !extendedOnly);
            }

            Trace::PowerRename::SettingsChanged(settings.GetEnabled(),
                                               settings.GetShowIconOnMenu(),
                                               settings.GetExtendedContextMenuOnly(),
                                               settings.GetPersistState(),
                                               settings.GetMRUEnabled(),
                                               settings.GetMaxMRUSize(),
                                               settings.GetUseBoostLib(),
                                               settings.GetFlags());
        }
        catch (std::exception& e)
        {
            Logger::error("Configuration parsing failed: {}", std::string{ e.what() });
        }
    }

    // Signal from the Settings editor to call a custom action.
    // This can be used to spawn more complex editors.
    virtual void call_custom_action(const wchar_t* /*action*/) override
    {
    }

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        delete this;
    }

    void init_settings()
    {
        m_enabled = CSettingsInstance().GetEnabled();
        UpdateRegistration(m_enabled);
        Trace::PowerRename::EnablePowerRename(m_enabled);
    }

    PowerRenameModuleInterface()
    {
        app_name = GET_RESOURCE_STRING(IDS_POWERRENAME_POWERRENAME_APP_NAME);
        app_key = PowerRenameConstants::ModuleKey;
        init_settings();
    }
};

PowertoyModuleIface* CreatePowerRenameModule()
{
    return new PowerRenameModuleInterface();
}
