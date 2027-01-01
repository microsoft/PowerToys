#pragma once

#include "../utils/timeutil.h"

namespace notifications
{
    const inline wchar_t ElevatedDontShowAgainRegistryPath[] = LR"(SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\DontShowMeThisDialogAgain\{e16ea82f-6d94-4f30-bb02-d6d911588afd})";

    const inline wchar_t PreviewModulesDontShowAgainRegistryPath[] = LR"(SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\DontShowMeThisDialogAgain\{7e29e2b2-b31c-4dcd-b7b0-79c078b02430})";
    const inline int64_t PreviewModulesDisableIntervalInDays = 30;

    bool disable_toast(const wchar_t* registry_path);
    // Forgets an earlier dismissal, so the toast can be shown again.
    void enable_toast(const wchar_t* registry_path);
    // True if the toast was dismissed less than disable_interval_in_days ago.
    bool is_toast_disabled(const wchar_t* registry_path, const int64_t disable_interval_in_days);
    // True if the toast was ever dismissed. The dismissal does not expire.
    bool is_toast_permanently_disabled(const wchar_t* registry_path);
}
