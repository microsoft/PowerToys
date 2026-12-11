// Header-only runtime registration for New+ Win10 context menu.
#pragma once

#include <windows.h>
#include <string>
#include <common/utils/shell_ext_registration.h>

namespace NewPlusRuntimeRegistration
{
    namespace {
        inline runtime_shell_ext::Spec BuildSpec()
        {
            runtime_shell_ext::Spec spec;
            spec.clsid = L"{FF90D477-E32A-4BE8-8CC5-A502A97F5401}";
            spec.sentinelKey = L"Software\\Microsoft\\PowerToys\\NewPlus";
            spec.sentinelValue = L"ContextMenuRegisteredWin10";
            spec.dllFileCandidates = { L"WinUI3Apps\\PowerToys.NewPlus.ShellExtension.win10.dll" };
            spec.contextMenuHandlerKeyPaths = { L"Software\\Classes\\Directory\\background\\ShellEx\\ContextMenuHandlers\\NewPlusShellExtensionWin10" };
            spec.friendlyName = L"NewPlus Shell Extension Win10";
            return spec;
        }
    }

    inline bool EnsureRegisteredWin10()
    {
        return runtime_shell_ext::EnsureRegistered(BuildSpec(), nullptr);
    }

    inline void Unregister()
    {
        runtime_shell_ext::Unregister(BuildSpec());
    }

    constexpr wchar_t built_in_new_registry_path[] = LR"(Software\Classes\Directory\Background\ShellEx\ContextMenuHandlers\New)";
    constexpr wchar_t built_in_new_registry_disabled_value_prefix[] = L"disabled_";

    inline bool disable_built_in_new_via_registry()
    {
        // This is implemented to support where New+ GPO is configured to
        // hide the built-in New context menu but Settings UI hasn't been launched
        // Mirrors the logic in DisableBuiltInNewViaRegistry in .cs

        HKEY key{};

        if (RegCreateKeyExW(HKEY_CURRENT_USER,
                            built_in_new_registry_path,
                            0,
                            nullptr,
                            REG_OPTION_NON_VOLATILE,
                            KEY_ALL_ACCESS,
                            nullptr,
                            &key,
                            nullptr) != ERROR_SUCCESS)
        {
            return false;
        }

        // REG_SZ data is specified in bytes and includes the terminating null character
        const DWORD built_in_new_registry_disabled_value_size = static_cast<DWORD>((lstrlenW(built_in_new_registry_disabled_value_prefix) + 1) * sizeof(wchar_t));

        const LONG set_result = RegSetValueExW(key, nullptr, 0, REG_SZ, reinterpret_cast<const BYTE*>(built_in_new_registry_disabled_value_prefix), built_in_new_registry_disabled_value_size);

        RegCloseKey(key);
        return set_result == ERROR_SUCCESS;
    }

    inline bool enable_built_in_new_via_registry()
    {
        // This is implemented to support where New+ GPO is configured to
        // display the built-in New context menu but Settings UI hasn't been launched
        // Mirrors the logic in EnableBuiltInNewViaRegistry in .cs

        HKEY key{};

        const LONG open_result = RegOpenKeyExW(HKEY_CURRENT_USER,
                                               built_in_new_registry_path,
                                               0,
                                               KEY_ALL_ACCESS,
                                               &key);
        if (open_result != ERROR_SUCCESS)
        {
            // A missing key means the built-in New handler is already enabled
            return open_result == ERROR_FILE_NOT_FOUND;
        }

        const LONG delete_result = RegDeleteValueW(key, nullptr);

        RegCloseKey(key);

        // A missing default value means the built-in New handler is already enabled
        return delete_result == ERROR_SUCCESS || delete_result == ERROR_FILE_NOT_FOUND;
    }
}
