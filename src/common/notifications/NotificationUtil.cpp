#include "pch.h"
#include "NotificationUtil.h"

#include <common/notifications/notifications.h>
#include <common/notifications/dont_show_again.h>
#include <common/utils/resources.h>
#include <common/SettingsAPI/settings_helpers.h>

// Non-Localizable strings
namespace NonLocalizable
{
    const wchar_t RunAsAdminInfoPage[] = L"https://aka.ms/powertoysDetectedElevatedHelp";
    const wchar_t ToastNotificationButtonUrl[] = L"powertoys://cant_drag_elevated_disable/";
}

namespace notifications
{
    NotificationUtil::NotificationUtil()
    {
        ReadSettings();
        auto settingsFileName = PTSettingsHelper::get_powertoys_general_save_file_location();

        m_settingsFileWatcher = std::make_unique<FileWatcher>(settingsFileName, [this]() {
            ReadSettings();
        });
    }

    NotificationUtil::~NotificationUtil()
    {
        m_settingsFileWatcher.reset();
    }

    void NotificationUtil::WarnIfElevationIsRequired(std::wstring title, std::wstring message, std::wstring button1, std::wstring button2, std::wstring_view module_name)
    {
        if (m_warningsElevatedApps && !m_warningShown && !is_toast_disabled(ElevatedDontShowAgainRegistryPath, ElevatedDisableIntervalInDays))
        {
            std::vector<action_t> actions = {
                link_button{ button1, NonLocalizable::RunAsAdminInfoPage },
                link_button{ button2, NonLocalizable::ToastNotificationButtonUrl }
            };

            toast_params params;
            std::wstring toast_title = title;
            if (!module_name.empty())
            {
                params.app_logo = module_icon_path(module_name);
                params.header = module_header(module_name, title, module_name);
                // The header already shows the module name, so don't repeat it as the toast title.
                toast_title.clear();
            }

            show_toast_with_activations(message,
                                        toast_title,
                                        {},
                                        std::move(actions),
                                        std::move(params));

            m_warningShown = true;
        }
    }

    void NotificationUtil::ReadSettings()
    {
        auto settings = PTSettingsHelper::load_general_settings();
        m_warningsElevatedApps = settings.GetNamedBoolean(L"enable_warnings_elevated_apps", true);
    }
}
