#include "pch.h"

#include "ModuleInterfaces.h"
#include "Generated Files/resource.h"
#include "trace.h"

#include <common/logger/logger.h>
#include <common/utils/resources.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>

#include <NewPlus/NewShellExtensionContextMenu/RuntimeRegistration.h>
#include <NewPlus/NewShellExtensionContextMenu/constants.h>
#include <NewPlus/NewShellExtensionContextMenu/settings.h>

class NewPlusModuleInterface : public PowertoyModuleIface
{
private:
    // Update registration based on enabled state
    void UpdateRegistration(bool enabled)
    {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
        if (enabled && !package::IsWin11OrGreater())
        {
            NewPlusRuntimeRegistration::EnsureRegisteredWin10();
            Logger::info(L"New+ context menu registered");
        }
        else
        {
            NewPlusRuntimeRegistration::Unregister();
            Logger::info(L"New+ context menu unregistered");
        }
#else
        UNREFERENCED_PARAMETER(enabled);
#endif
    }

public:
    NewPlusModuleInterface()
    {
        init_settings();
    }

    virtual const wchar_t* get_name() override
    {
        static const std::wstring localized_context_menu_item =
            GET_RESOURCE_STRING_FALLBACK(IDS_NEWPLUS_CONTEXT_MENU_ITEM_NEW, L"New+");

        return localized_context_menu_item.c_str();
    }

    virtual const wchar_t* get_key() override
    {
        // This setting key must match EnabledModules.cs [JsonPropertyName("NewPlus")]
        return newplus::constants::non_localizable::powertoy_key;
    }

    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredNewPlusEnabledValue();
    }

    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            values.save_to_settings_file();
            settings.Load();

            auto templateValue = values.get_string_value(newplus::constants::non_localizable::settings_json_key_template_location);
            if (templateValue.has_value())
            {
                const auto latest_location_value = templateValue.value();
                const auto existing_location_value = settings.GetTemplateLocation();
                if (_wcsicmp(latest_location_value.c_str(), existing_location_value.c_str()) != 0)
                {
                    Trace::NewPlus::EventChangedTemplateLocation();
                }
            }
        }
        catch (std::exception& e)
        {
            Logger::error("Configuration parsing failed: {}", std::string{ e.what() });
        }
    }

    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    virtual void enable() override
    {
        Logger::info("New+ enabled via Settings UI");

        // Log telemetry
        Trace::NewPlus::EventToggleOnOff(true);
        if (package::IsWin11OrGreater())
        {
            using namespace newplus::constants::non_localizable;
            if (!package::IsPackageRegisteredWithPowerToysVersion(context_menu_package_name))
            {
                const auto directory = get_module_folderpath() + L"\\WinUI3Apps";
                package::RegisterSparsePackage(directory, directory + L"\\" + msix_package_name);
            }
        }

        powertoy_new_enabled = true;
        UpdateRegistration(powertoy_new_enabled);
    }

    virtual void disable() override
    {
        Logger::info("New+ disabled via Settings UI");
        if (package::IsWin11OrGreater())
        {
            package::UnRegisterPackage(newplus::constants::non_localizable::context_menu_package_name);
        }
        Disable(true);
    }

    virtual bool is_enabled() override
    {
        return powertoy_new_enabled;
    }

    virtual void destroy() override
    {
        Disable(false);
        delete this;
    }

private:
    NewSettings settings{ IDS_NEWPLUS_DEFAULT_TEMPLATE_SUB_FOLDER_NAME_WHERE_TEMPLATES_ARE_STORED };
    bool powertoy_new_enabled = false;

    void Disable(bool const traceEvent)
    {
        // Log telemetry
        if (traceEvent)
        {
            Trace::NewPlus::EventToggleOnOff(false);
        }
        powertoy_new_enabled = false;
        UpdateRegistration(powertoy_new_enabled);
    }

    void init_settings()
    {
        powertoy_new_enabled = settings.GetEnabled();

        UpdateRegistration(powertoy_new_enabled);

        if (powertoy_new_enabled)
        {
            if (settings.GetHideBuiltInNew())
            {
                NewPlusRuntimeRegistration::disable_built_in_new_via_registry();
            }
            else
            {
                NewPlusRuntimeRegistration::enable_built_in_new_via_registry();
            }
        }
    }
};

PowertoyModuleIface* CreateNewPlusModule()
{
    return new NewPlusModuleInterface();
}
