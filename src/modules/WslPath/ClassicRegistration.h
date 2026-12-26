#pragma once

#include <Windows.h>
#include <ShlObj.h>

namespace wsl_path
{
    inline constexpr wchar_t inproc_server_key[] =
        LR"(Software\Classes\CLSID\{EB90D805-6197-484D-8F9D-A16148D901F7}\InprocServer32)";
    inline constexpr wchar_t clsid_key[] =
        LR"(Software\Classes\CLSID\{EB90D805-6197-484D-8F9D-A16148D901F7})";
    inline constexpr PCWSTR verb_keys[] = {
        LR"(Software\Classes\*\shell\PowerToys.WslPath)",
        LR"(Software\Classes\Directory\shell\PowerToys.WslPath)",
        LR"(Software\Classes\Directory\Background\shell\PowerToys.WslPath)",
    };

    inline LSTATUS unregister_classic_verb()
    {
        LSTATUS result = ERROR_SUCCESS;
        bool removed = false;
        const auto remove = [&result, &removed](PCWSTR key) {
            const auto status = RegDeleteTreeW(HKEY_CURRENT_USER, key);
            if (status == ERROR_SUCCESS)
            {
                removed = true;
            }
            else if (status != ERROR_FILE_NOT_FOUND && status != ERROR_PATH_NOT_FOUND)
            {
                result = status;
            }
        };
        for (auto key : verb_keys)
        {
            remove(key);
        }
        remove(clsid_key);
        if (removed)
        {
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
        }
        return result;
    }
}
