#include "pch.h"

#include "ModuleInterfaces.h"
#include "Generated Files/resource.h"
#include "trace.h"

#include <common/logger/logger.h>
#include <common/utils/resources.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/interop/shared_constants.h>
#include <common/utils/EventWaiter.h>
#include <common/utils/modulesRegistry.h>
#include <common/utils/process_path.h>
#include <common/utils/winapi_error.h>
#include <registrypreview/RegistryPreviewExt/Constants.h>
#include <ShlObj.h>
#include <shellapi.h>

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_ENABLED[] = L"enabled";
    const wchar_t JSON_KEY_DEFAULT_APP[] = L"default_reg_app";
}

class RegistryPreviewModuleInterface : public PowertoyModuleIface
{
private:
    // Both the runner and the named-event listener can change the active process.
    std::mutex m_processMutex;
    bool m_enabled = false;
    bool m_default_app = false;

    wil::unique_handle m_hProcess;

    EventWaiter triggerEventWaiter;

    bool is_process_running()
    {
        return m_hProcess && WaitForSingleObject(m_hProcess.get(), 0) == WAIT_TIMEOUT;
    }

    void launch_process()
    {
        if (m_enabled)
        {
            Logger::trace(L"Starting Registry Preview process");
            unsigned long powertoys_pid = GetCurrentProcessId();

            std::wstring executable_args = L"";
            executable_args.append(std::to_wstring(powertoys_pid));

            SHELLEXECUTEINFOW sei{ sizeof(sei) };
            sei.fMask = { SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI };
            const auto executable = get_module_folderpath() + L"\\WinUI3Apps\\PowerToys.RegistryPreview.exe";
            sei.lpFile = executable.c_str();
            sei.nShow = SW_SHOWNORMAL;
            sei.lpParameters = executable_args.data();
            if (ShellExecuteExW(&sei))
            {
                Logger::trace("Successfully started the Registry Preview process");
            }
            else
            {
                Logger::error(L"Registry Preview failed to start. {}", get_last_error_or_default(GetLastError()));
            }

            m_hProcess.reset(sei.hProcess);
        }
    }

    void terminate_process()
    {
        if (m_hProcess)
        {
            TerminateProcess(m_hProcess.get(), 1);
            m_hProcess.reset();
        }
    }

    void parse_default_app_settings(PowerToysSettings::PowerToyValues settings)
    {
        const std::wstring installationDir = get_module_folderpath();
        auto changeSet = getRegistryPreviewSetDefaultAppChangeSet(installationDir, true);

        auto settingsObject = settings.get_raw_json();
        if (settingsObject.GetView().Size())
        {
            auto default_app = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedBoolean(JSON_KEY_DEFAULT_APP);

            if (default_app != m_default_app)
            {
                m_default_app = default_app;
                auto result = default_app ? changeSet.apply() : changeSet.unApply();

                if (!result)
                {
                    Logger::error(L"Failed to {} default app registry change set.", default_app ? L"apply" : L"unapply");
                }

                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, NULL, NULL);
            }
        }
        else
        {
            Logger::info("Registry Preview settings are empty");
        }
    }

    // Load the settings file.
    void init_settings()
    {
        try
        {
            // Load and parse the settings file for this PowerToy.
            PowerToysSettings::PowerToyValues settings =
                PowerToysSettings::PowerToyValues::load_from_settings_file(get_key());

            auto enabled = settings.get_bool_value(JSON_KEY_ENABLED);
            auto result = true;
            const std::wstring installationDir = get_module_folderpath();
            auto enabledChangeSet = getRegistryPreviewChangeSet(installationDir, true);

            result = enabled ? enabledChangeSet.apply() : enabledChangeSet.unApply();
            if (!result)
            {
                Logger::error(L"Failed to {} enabled registry change set.", enabled ? L"apply" : L"unapply");
            }

            parse_default_app_settings(settings);
        }
        catch (std::exception&)
        {
            Logger::error("Invalid json when trying to load the Registry Preview settings json from file.");
        }
    }

public:
    RegistryPreviewModuleInterface()
    {
        Logger::info("Registry Preview object is constructing");

        init_settings();

        triggerEventWaiter.start(CommonSharedConstants::REGISTRY_PREVIEW_TRIGGER_EVENT, [this](DWORD) {
            on_hotkey(0);
        });
    }

    ~RegistryPreviewModuleInterface()
    {
        triggerEventWaiter.stop();
        if (m_enabled)
        {
            terminate_process();
        }
        m_enabled = false;
    }

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        delete this;
    }

    // Return the localized display name of the powertoy
    virtual const wchar_t* get_name() override
    {
        static const std::wstring name = GET_RESOURCE_STRING_FALLBACK(IDS_REGISTRYPREVIEW_REGISTRYPREVIEW_NAME, L"RegistryPreview");
        return name.c_str();
    }

    // Return the non localized key of the powertoy, this will be cached by the runner
    virtual const wchar_t* get_key() override
    {
        return RegistryPreviewConstants::ModuleKey.c_str();
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredRegistryPreviewEnabledValue();
    }

    // Returns whether the PowerToys should be enabled by default
    virtual bool is_enabled_by_default() const override
    {
        return false;
    }

    // Pop open the app, if the OOBE page asks it to
    virtual void call_custom_action(const wchar_t* action) override
    {
        try
        {
            PowerToysSettings::CustomActionObject action_object =
                PowerToysSettings::CustomActionObject::from_json_string(action);

            if (action_object.get_name() == L"Launch")
            {
                std::scoped_lock lock(m_processMutex);
                launch_process();
                Trace::RegistryPreview::ActivateEditor();
            }
        }
        catch (std::exception&)
        {
            Logger::error(L"Failed to parse action. {}", action);
        }
    }

    // Called by the runner to pass the updated settings values as a serialized JSON.
    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            parse_default_app_settings(values);

            values.save_to_settings_file();
        }
        catch (std::exception&)
        {
            Logger::error(L"Invalid json when trying to parse Registry Preview settings json.");
        }
    }

    // Enable the powertoy
    virtual void enable() override
    {
        std::scoped_lock lock(m_processMutex);
        const std::wstring installationDir = get_module_folderpath();

        if (!getRegistryPreviewChangeSet(installationDir, true).apply())
        {
            Logger::error(L"Applying registry changes failed");
        }

        m_enabled = true;
        Trace::RegistryPreview::EnableRegistryPreview(true);
    };

    virtual void disable() override
    {
        std::scoped_lock lock(m_processMutex);
        if (m_enabled)
        {
            terminate_process();

            Trace::RegistryPreview::EnableRegistryPreview(false);
            Logger::trace(L"Disabling Registry Preview...");

            // Remove the Registry setting so preview doesn't work anymore
            const std::wstring installationDir = get_module_folderpath();

            if (!getRegistryPreviewChangeSet(installationDir, true).unApply())
            {
                Logger::error(L"Unapplying registry changes failed");
            }

            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, NULL, NULL);
        }

        m_enabled = false;
    }

    // Returns if the powertoys is enabled
    virtual bool is_enabled() override
    {
        std::scoped_lock lock(m_processMutex);
        return m_enabled;
    }

    // Respond to a "click" from the launcher
    virtual bool on_hotkey(size_t /*hotkeyId*/) override
    {
        std::scoped_lock lock(m_processMutex);
        if (m_enabled)
        {
            Logger::trace(L"Registry Preview hotkey pressed");
            if (is_process_running())
            {
                terminate_process();
            }
            else
            {
                launch_process();
            }

            return true;
        }

        return false;
    }
};

PowertoyModuleIface* CreateRegistryPreviewModule()
{
    return new RegistryPreviewModuleInterface();
}
