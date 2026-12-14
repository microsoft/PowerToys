#pragma once

#include <common/SettingsAPI/FileWatcher.h>

namespace notifications
{
    class NotificationUtil
    {
    public:
        NotificationUtil();
        ~NotificationUtil();

        // module_name selects the module icon shown on the toast, e.g. L"FancyZones".
        void WarnIfElevationIsRequired(std::wstring title, std::wstring message, std::wstring button1, std::wstring button2, std::wstring_view module_name = {});

    private:
        std::unique_ptr<FileWatcher> m_settingsFileWatcher;
        bool m_warningsElevatedApps;
        bool m_warningShown = false;

        void ReadSettings();
    };
}
