#include "pch.h"

#include "ModuleInterfaces.h"
#include "Generated Files/resource.h"
#include "trace.h"

#include <common/logger/logger.h>
#include <common/utils/resources.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>

#include <imageresizer/ImageResizerLib/ImageResizerConstants.h>
#include <imageresizer/ImageResizerLib/Settings.h>
#include <imageresizer/dll/RuntimeRegistration.h>

class ImageResizerModuleInterface : public PowertoyModuleIface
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
            ImageResizerRuntimeRegistration::EnsureRegistered();
            Logger::info(L"ImageResizer context menu registered");
#endif
        }
        else
        {
#if defined(ENABLE_REGISTRATION) || defined(NDEBUG)
            ImageResizerRuntimeRegistration::Unregister();
            Logger::info(L"ImageResizer context menu unregistered");
#endif
        }
    }

    // Update Win11 sparse MSIX package registration based on enabled state
    void UpdateWin11PackageRegistration(bool shouldBeRegistered)
    {
        if (!package::IsWin11OrGreater())
        {
            return;
        }

        if (shouldBeRegistered)
        {
            std::wstring path = get_module_folderpath() + L"\\WinUI3Apps";
            std::wstring packageUri = path + L"\\ImageResizerContextMenuPackage.msix";
            if (!package::IsPackageRegisteredWithPowerToysVersion(ImageResizerConstants::ModulePackageDisplayName))
            {
                package::RegisterSparsePackage(path, packageUri);
            }
        }
        else
        {
            package::UnRegisterPackage(ImageResizerConstants::ModulePackageDisplayName);
        }
    }

public:
    // Constructor
    ImageResizerModuleInterface()
    {
        app_name = GET_RESOURCE_STRING(IDS_IMAGERESIZER_IMAGERESIZER);
        app_key = ImageResizerConstants::ModuleKey;
        m_enabled = ImageResizerSettingsInstance().GetEnabled();
        UpdateRegistration(m_enabled);
    };

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        delete this;
    }

    // Return the localized display name of the powertoy
    virtual const wchar_t* get_name() override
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
        return powertoys_gpo::getConfiguredImageResizerEnabledValue();
    }

    // Signal from the Settings editor to call a custom action.
    // This can be used to spawn more complex editors.
    virtual void call_custom_action(const wchar_t* /*action*/) override {}

    // Called by the runner to pass the updated settings values as a serialized JSON.
    virtual void set_config(const wchar_t* /*config*/) override {}

    // Enable the powertoy
    virtual void enable() override
    {
        m_enabled = true;

        UpdateWin11PackageRegistration(true);
        UpdateRegistration(m_enabled);
        Trace::ImageResizer::EnableImageResizer(m_enabled);
    }

    // Disable the powertoy
    virtual void disable() override
    {
        m_enabled = false;
        UpdateWin11PackageRegistration(false);
        UpdateRegistration(m_enabled);
        Trace::ImageResizer::EnableImageResizer(m_enabled);
    }

    // Returns if the powertoys is enabled
    virtual bool is_enabled() override
    {
        return m_enabled;
    }
};

PowertoyModuleIface* CreateImageResizerModule()
{
    return new ImageResizerModuleInterface();
}
