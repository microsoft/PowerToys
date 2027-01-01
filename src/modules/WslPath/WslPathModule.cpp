#include <Windows.h>

#include <common/SettingsAPI/settings_objects.h>
#include <common/logger/logger.h>
#include <common/utils/logger_helper.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>
#include <common/utils/resources.h>
#include <modules/interface/powertoy_module_interface.h>

#include "ClassicRegistration.h"
#include "Generated Files/resource.h"
#include "WslPathResources.h"

namespace
{
    LSTATUS set_string(PCWSTR key, PCWSTR name, const std::wstring& value)
    {
        return RegSetKeyValueW(HKEY_CURRENT_USER, key, name, REG_SZ, value.c_str(), static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    }

    LSTATUS register_classic_verb()
    {
        const auto binary = get_module_filename(wsl_path::module_handle());
        if (binary.empty())
        {
            return ERROR_FILE_NOT_FOUND;
        }

        const auto caption = L"@" + binary + L",-" + std::to_wstring(IDS_WSL_PATH_COMMAND);
        auto result = set_string(wsl_path::inproc_server_key, nullptr, binary);
        if (result == ERROR_SUCCESS)
        {
            result = set_string(wsl_path::inproc_server_key, L"ThreadingModel", L"Apartment");
        }
        for (auto key : wsl_path::verb_keys)
        {
            if (result == ERROR_SUCCESS)
            {
                result = set_string(key, L"MUIVerb", caption);
            }
            if (result == ERROR_SUCCESS)
            {
                result = set_string(key, L"MultiSelectModel", L"Player");
            }
            if (result == ERROR_SUCCESS)
            {
                result = set_string(key, L"ExplorerCommandHandler", wsl_path::command_clsid);
            }
        }

        if (result == ERROR_SUCCESS)
        {
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
        }
        else if (const auto cleanup = wsl_path::unregister_classic_verb(); cleanup != ERROR_SUCCESS)
        {
            Logger::error(L"WSL Path: failed to remove partial Explorer registration ({})", cleanup);
        }
        return result;
    }

    class WslPathModule final : public PowertoyModuleIface
    {
    public:
        WslPathModule()
        {
            LoggerHelpers::init_logger(wsl_path::module_key, L"ModuleInterface", "WslPath");
        }

        const wchar_t* get_name() override
        {
            static const auto name = GET_RESOURCE_STRING_FALLBACK(IDS_WSL_PATH_NAME, L"WSL Path");
            return name.c_str();
        }

        const wchar_t* get_key() override { return wsl_path::module_key; }

        bool get_config(wchar_t* buffer, int* buffer_size) override
        {
            PowerToysSettings::Settings settings(wsl_path::module_handle(), get_name());
            return settings.serialize_to_buffer(buffer, buffer_size);
        }

        void set_config(const wchar_t* config) override
        {
            try
            {
                // Explorer reads this file each time a distribution is chosen.
                auto values = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
                values.save_to_settings_file();
            }
            catch (...)
            {
                Logger::error(L"WSL Path: failed to save settings");
            }
        }

        void enable() override
        {
            // Runner manages the sparse package on Windows 11.
            if (!package::IsWin11OrGreater())
            {
                const auto status = register_classic_verb();
                if (status != ERROR_SUCCESS)
                {
                    Logger::error(L"WSL Path: failed to register the Explorer command ({})", status);
                    return;
                }
            }
            m_enabled = true;
        }

        void disable() override
        {
            if (!package::IsWin11OrGreater())
            {
                const auto status = wsl_path::unregister_classic_verb();
                if (status != ERROR_SUCCESS)
                {
                    Logger::error(L"WSL Path: failed to unregister the Explorer command ({})", status);
                }
            }
            m_enabled = false;
        }

        bool is_enabled() override { return m_enabled; }
        bool is_enabled_by_default() const override { return false; }

        powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
        {
            return powertoys_gpo::getConfiguredWslPathEnabledValue();
        }

        void destroy() override { delete this; }

    private:
        bool m_enabled = false;
    };
}

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new WslPathModule();
}
