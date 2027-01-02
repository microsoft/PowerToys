#pragma once

#include <common/SettingsAPI/FileWatcher.h>

namespace notifications
{
    class NotificationUtil
    {
    public:
        NotificationUtil();
        ~NotificationUtil();

        // module_name selects the module icon and the Notification Center header, e.g. L"FancyZones".
        // It must also be a Settings page name, because clicking the header opens that page.
        // When module_name is set, title is shown as the header instead of as the toast title.
        void WarnIfElevationIsRequired(std::wstring title, std::wstring message, std::wstring button1, std::wstring button2, std::wstring_view module_name = {});

    private:
        std::unique_ptr<FileWatcher> m_settingsFileWatcher;
        bool m_warningsElevatedApps;
        bool m_warningShown = false;

        void ReadSettings();
    };
}
