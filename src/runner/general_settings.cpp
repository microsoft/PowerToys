#include "pch.h"
#include "general_settings.h"
#include "general_settings_reader.h"
#include "general_settings_writer.h"
#include "auto_start_helper.h"
#include "tray_icon.h"
#include "quick_access_host.h"
#include "Generated files/resource.h"
#include "hotkey_conflict_detector.h"
#include "sparse_package_reconcile.h"

#include <common/SettingsAPI/settings_helpers.h>
#include "powertoy_module.h"
#include <common/themes/windows_colors.h>

#include "trace.h"
#include "ai_detection.h"
#include <ShlObj.h>
#include <common/utils/elevation.h>
#include <common/utils/modulesRegistry.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>
#include <common/version/version.h>
#include <common/utils/resources.h>

namespace
{
    json::JsonValue create_empty_shortcut_array_value()
    {
        return json::JsonValue::Parse(L"[]");
    }

    void ensure_ignored_conflict_properties_shape(json::JsonObject& obj)
    {
        if (!json::has(obj, L"ignored_shortcuts", json::JsonValueType::Array))
        {
            obj.SetNamedValue(L"ignored_shortcuts", create_empty_shortcut_array_value());
        }
    }

    // target_enabled must already have GPO applied (get_module_for_enabled_state does that).
    void reconcile_sparse_package(const std::wstring& name, bool target_enabled)
    {
        if (const auto* registration = find_known_module(name))
        {
            request_sparse_package_reconcile(*registration, target_enabled);
        }
    }

    void unapply_registry_preview_shell_verb_if_present()
    {
        wil::unique_hkey key;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Classes\\regfile\\shell\\preview", 0, KEY_READ, key.put()) != ERROR_SUCCESS)
        {
            return;
        }
        key.reset();

        if (!getRegistryPreviewChangeSet(get_module_folderpath(), true).unApply())
        {
            Logger::error(L"Failed to unapply Registry Preview shell verb registry changes");
        }
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
    }

    json::JsonObject create_default_ignored_conflict_properties()
    {
        json::JsonObject obj;
        ensure_ignored_conflict_properties_shape(obj);
        return obj;
    }

    DashboardSortOrder parse_dashboard_sort_order(const json::JsonObject& obj, DashboardSortOrder fallback)
    {
        if (json::has(obj, L"dashboard_sort_order", json::JsonValueType::Number))
        {
            const auto raw_value = static_cast<int>(obj.GetNamedNumber(L"dashboard_sort_order", static_cast<double>(static_cast<int>(fallback))));
            return raw_value == static_cast<int>(DashboardSortOrder::ByStatus) ? DashboardSortOrder::ByStatus : DashboardSortOrder::Alphabetical;
        }

        if (json::has(obj, L"dashboard_sort_order", json::JsonValueType::String))
        {
            const auto raw = obj.GetNamedString(L"dashboard_sort_order");
            if (raw == L"ByStatus")
            {
                return DashboardSortOrder::ByStatus;
            }

            if (raw == L"Alphabetical")
            {
                return DashboardSortOrder::Alphabetical;
            }
        }

        return fallback;
    }

    std::optional<json::JsonObject> load_general_settings_checked()
    {
        return general_settings::load_from_file_checked(PTSettingsHelper::get_powertoys_general_save_file_location());
    }
}

// TODO: would be nice to get rid of these globals, since they're basically cached json settings
static std::wstring settings_theme = L"system";
static bool show_tray_icon = true;
static bool show_theme_adaptive_tray_icon = false;
static bool show_tray_icon_update_badge = true;
static bool run_as_elevated = false;
static bool show_new_updates_toast_notification = true;
static bool download_updates_automatically = true;
static bool include_prerelease_updates = false;
static bool show_whats_new_after_updates = true;
static bool enable_experimentation = true;
static bool enable_warnings_elevated_apps = true;
static bool enable_quick_access = true;
static PowerToysSettings::HotkeyObject quick_access_shortcut;
static DashboardSortOrder dashboard_sort_order = DashboardSortOrder::Alphabetical;
static json::JsonObject ignored_conflict_properties = create_default_ignored_conflict_properties();

json::JsonObject GeneralSettings::to_json()
{
    json::JsonObject result;

    auto ignoredProps = ignoredConflictProperties;
    ensure_ignored_conflict_properties_shape(ignoredProps);

    result.SetNamedValue(L"startup", json::value(isStartupEnabled));
    if (!startupDisabledReason.empty())
    {
        result.SetNamedValue(L"startup_disabled_reason", json::value(startupDisabledReason));
    }

    json::JsonObject enabled;
    for (const auto& [name, isEnabled] : isModulesEnabledMap)
    {
        enabled.SetNamedValue(name, json::value(isEnabled));
    }
    result.SetNamedValue(L"enabled", std::move(enabled));

    result.SetNamedValue(L"show_tray_icon", json::value(showSystemTrayIcon));
    result.SetNamedValue(L"show_theme_adaptive_tray_icon", json::value(showThemeAdaptiveTrayIcon));
    result.SetNamedValue(L"show_tray_icon_update_badge", json::value(showTrayIconUpdateBadge));
    result.SetNamedValue(L"is_elevated", json::value(isElevated));
    result.SetNamedValue(L"run_elevated", json::value(isRunElevated));
    result.SetNamedValue(L"show_new_updates_toast_notification", json::value(showNewUpdatesToastNotification));
    result.SetNamedValue(L"download_updates_automatically", json::value(downloadUpdatesAutomatically));
    result.SetNamedValue(L"include_prerelease_updates", json::value(includePrereleaseUpdates));
    result.SetNamedValue(L"show_whats_new_after_updates", json::value(showWhatsNewAfterUpdates));
    result.SetNamedValue(L"enable_experimentation", json::value(enableExperimentation));
    result.SetNamedValue(L"dashboard_sort_order", json::value(static_cast<int>(dashboardSortOrder)));
    result.SetNamedValue(L"is_admin", json::value(isAdmin));
    result.SetNamedValue(L"enable_warnings_elevated_apps", json::value(enableWarningsElevatedApps));
    result.SetNamedValue(L"enable_quick_access", json::value(enableQuickAccess));
    result.SetNamedValue(L"quick_access_shortcut", quickAccessShortcut.get_json());
    result.SetNamedValue(L"theme", json::value(theme));
    result.SetNamedValue(L"system_theme", json::value(systemTheme));
    result.SetNamedValue(L"powertoys_version", json::value(powerToysVersion));
    result.SetNamedValue(L"ignored_conflict_properties", json::value(ignoredProps));

    return result;
}

json::JsonObject load_general_settings()
{
    auto loaded_opt = load_general_settings_checked();
    if (!loaded_opt.has_value())
    {
        Logger::warn(L"load_general_settings: Skipping global state update due to transient read error on settings.json.");
        return json::JsonObject{};
    }
    auto loaded = std::move(loaded_opt).value();
    settings_theme = loaded.GetNamedString(L"theme", L"system");
    if (settings_theme != L"dark" && settings_theme != L"light")
    {
        settings_theme = L"system";
    }
    show_tray_icon = loaded.GetNamedBoolean(L"show_tray_icon", true);
    show_theme_adaptive_tray_icon = loaded.GetNamedBoolean(L"show_theme_adaptive_tray_icon", false);
    show_tray_icon_update_badge = loaded.GetNamedBoolean(L"show_tray_icon_update_badge", true);
    run_as_elevated = loaded.GetNamedBoolean(L"run_elevated", false);
    show_new_updates_toast_notification = loaded.GetNamedBoolean(L"show_new_updates_toast_notification", true);
    download_updates_automatically = loaded.GetNamedBoolean(L"download_updates_automatically", true) && check_user_is_admin();
    include_prerelease_updates = loaded.GetNamedBoolean(L"include_prerelease_updates", false);
    show_whats_new_after_updates = loaded.GetNamedBoolean(L"show_whats_new_after_updates", true);
    enable_experimentation = loaded.GetNamedBoolean(L"enable_experimentation", true);
    enable_warnings_elevated_apps = loaded.GetNamedBoolean(L"enable_warnings_elevated_apps", true);
    enable_quick_access = loaded.GetNamedBoolean(L"enable_quick_access", true);
    if (json::has(loaded, L"quick_access_shortcut", json::JsonValueType::Object))
    {
        quick_access_shortcut = PowerToysSettings::HotkeyObject::from_json(loaded.GetNamedObject(L"quick_access_shortcut"));
    }
    dashboard_sort_order = parse_dashboard_sort_order(loaded, dashboard_sort_order);

    if (json::has(loaded, L"ignored_conflict_properties", json::JsonValueType::Object))
    {
        ignored_conflict_properties = loaded.GetNamedObject(L"ignored_conflict_properties");
    }
    else
    {
        ignored_conflict_properties = create_default_ignored_conflict_properties();
    }

    ensure_ignored_conflict_properties_shape(ignored_conflict_properties);

    return loaded;
}

GeneralSettings get_general_settings()
{
    const bool is_user_admin = check_user_is_admin();
    GeneralSettings settings
    {
        .showSystemTrayIcon = show_tray_icon,
        .showThemeAdaptiveTrayIcon = show_theme_adaptive_tray_icon,
        .showTrayIconUpdateBadge = show_tray_icon_update_badge,
        .isElevated = is_process_elevated(),
        .isRunElevated = run_as_elevated,
        .isAdmin = is_user_admin,
        .enableWarningsElevatedApps = enable_warnings_elevated_apps,
        .enableQuickAccess = enable_quick_access,
        .quickAccessShortcut = quick_access_shortcut,
        .showNewUpdatesToastNotification = show_new_updates_toast_notification,
        .downloadUpdatesAutomatically = download_updates_automatically && is_user_admin,
        .includePrereleaseUpdates = include_prerelease_updates,
        .showWhatsNewAfterUpdates = show_whats_new_after_updates,
        .enableExperimentation = enable_experimentation,
    .dashboardSortOrder = dashboard_sort_order,
        .theme = settings_theme,
        .systemTheme = WindowsColors::is_dark_mode() ? L"dark" : L"light",
        .powerToysVersion = get_product_version(),
        .ignoredConflictProperties = ignored_conflict_properties
    };

    ensure_ignored_conflict_properties_shape(settings.ignoredConflictProperties);

    settings.isStartupEnabled = is_auto_start_task_active_for_this_user();

    // Initialize module enabled map from durable settings.json so all modules, including
    // those which are missing or which failed to load, are represented.
    try
    {
        auto loaded_opt = load_general_settings_checked();
        if (!loaded_opt.has_value())
        {
            settings.isDataLoadedSuccessfully = false;
        }
        else
        {
            const json::JsonObject& loaded = *loaded_opt;

            if (json::has(loaded, L"enabled", json::JsonValueType::Object))
            {
                auto enabled_obj = loaded.GetNamedObject(L"enabled");
                for (const auto& elem : enabled_obj)
                {
                    if (elem.Value().ValueType() == json::JsonValueType::Boolean)
                    {
                        settings.isModulesEnabledMap[std::wstring{ elem.Key() }] = elem.Value().GetBoolean();
                    }
                }
            }
        }
    }
    catch (...)
    {
        settings.isDataLoadedSuccessfully = false;
    }

    // Unloaded known modules are not running, so represent them explicitly instead of letting
    // Settings fall back to its own defaults. This may run on update threads, so read under the lock.
    std::scoped_lock lock(modules_mutex());
    for (const auto& registration : known_modules())
    {
        const std::wstring name{ registration.key };
        const std::wstring preferenceName{ registration.settings_key() };
        if (name != preferenceName)
        {
            if (const auto legacy = settings.isModulesEnabledMap.find(name); legacy != settings.isModulesEnabledMap.end())
            {
                settings.isModulesEnabledMap.try_emplace(preferenceName, legacy->second);
                settings.isModulesEnabledMap.erase(legacy);
            }
        }
        if (!modules().contains(name))
        {
            const auto saved = settings.isModulesEnabledMap.find(preferenceName);
            settings.isModulesEnabledMap[preferenceName] = registration.unloaded_state(saved != settings.isModulesEnabledMap.end() ? std::optional<bool>{ saved->second } : std::nullopt);
        }
    }

    // Overlay the active runtime states from loaded modules.
    for (auto& [name, powertoy] : modules())
    {
        const auto* registration = find_known_module(name);
        settings.isModulesEnabledMap[registration ? std::wstring{ registration->settings_key() } : name] = powertoy->is_enabled();
    }

    return settings;
}

void apply_module_status_update(const json::JsonObject& module_config, bool save, bool strict)
{
    Logger::info(L"apply_module_status_update: {}", std::wstring{ module_config.ToString() });

    // Expected format: {"ModuleName": true/false} - only one module per update
    auto iter = module_config.First();
    if (!iter.HasCurrent())
    {
        Logger::warn(L"apply_module_status_update: Empty module config");
        return;
    }

    const auto& element = iter.Current();
    const auto value = element.Value();
    if (value.ValueType() != json::JsonValueType::Boolean)
    {
        Logger::warn(L"apply_module_status_update: Invalid value type for module status");
        return;
    }

    const std::wstring requestedName{ element.Key().c_str() };
    bool target_enabled = value.GetBoolean();

    const auto* registration = find_known_module(requestedName);
    const std::wstring name{ registration ? registration->key : requestedName };
    if (strict && !registration)
    {
        throw std::runtime_error("Module is not available in the running PowerToys instance; no settings were changed.");
    }
    if (strict && registration->gpoPolicy)
    {
        const auto rule = registration->gpoPolicy();
        if (rule == powertoys_gpo::gpo_rule_configured_enabled || rule == powertoys_gpo::gpo_rule_configured_disabled)
        {
            throw std::runtime_error("Module is controlled by Group Policy and cannot be modified.");
        }
    }
    if (strict && !target_enabled && registration->has_required_preview_handler())
    {
        throw std::runtime_error("A File Explorer handler is enabled by Group Policy; the module cannot be disabled.");
    }
    if (strict && save && !load_general_settings_checked().has_value())
    {
        throw std::runtime_error("Cannot read settings.json; no module state was changed.");
    }
    auto* loaded = get_module_for_enabled_state(name, target_enabled, !strict);
    reconcile_sparse_package(name, target_enabled);
    if (loaded)
    {
        PowertoyModule& powertoy = *loaded;
        const bool module_inst_enabled = powertoy->is_enabled();

        if (module_inst_enabled != target_enabled)
        {
            if (target_enabled)
            {
                Logger::info(L"apply_module_status_update: Enabling powertoy {}", name);
                powertoy->enable();
                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                hkmng.EnableHotkeyByModule(name);

                // Trigger AI capability detection when ImageResizer is enabled
                if (name == L"Image Resizer")
                {
                    Logger::info(L"ImageResizer enabled, triggering AI capability detection");
                    DetectAiCapabilitiesAsync(true);  // Skip settings check since we know it's being enabled
                }
            }
            else
            {
                Logger::info(L"apply_module_status_update: Disabling powertoy {}", name);
                powertoy->disable();
                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                hkmng.DisableHotkeyByModule(name);
            }
            // Sync the hotkey state with the module state, so it can be removed for disabled modules.
            powertoy.UpdateHotkeyEx();
        }
        if (strict && powertoy->is_enabled() != target_enabled)
        {
            throw std::runtime_error("Module did not reach the requested state.");
        }
    }
    else
    {
        if (strict && target_enabled)
        {
            throw std::runtime_error("Module could not be loaded by the running PowerToys instance; no settings were changed.");
        }
        if (!target_enabled && name == L"RegistryPreview")
        {
            unapply_registry_preview_shell_verb_if_present();
        }
        Logger::info(L"apply_module_status_update: Module {} not loaded in memory; updating configuration only", name);
    }

    if (save)
    {
        // Load existing settings and only update the specific module's enabled state.
        auto loaded_opt = load_general_settings_checked();
        if (!loaded_opt.has_value())
        {
            if (strict)
            {
                throw std::runtime_error("Cannot read settings.json to persist the module state.");
            }
            Logger::warn(L"apply_module_status_update: Skipping save due to transient read error on settings.json.");
            return;
        }

        // Use the successful read as the base for the update, or create a new settings
        // object if the file doesn't exist.
        json::JsonObject current_settings = std::move(loaded_opt).value();

        json::JsonObject enabled;
        if (current_settings.HasKey(L"enabled"))
        {
            enabled = current_settings.GetNamedObject(L"enabled");
        }

        const bool changed = registration ? registration->update_saved_state(enabled, target_enabled) :
                                            !json::has(enabled, name, json::JsonValueType::Boolean) || enabled.GetNamedBoolean(name, !target_enabled) != target_enabled;

        if (changed)
        {
            // Update only this module's enabled state.
            if (!registration)
            {
                enabled.SetNamedValue(name, json::value(target_enabled));
            }
            current_settings.SetNamedValue(L"enabled", enabled);

            if (strict)
            {
                try
                {
                    general_settings::save_to_file_atomic(PTSettingsHelper::get_powertoys_general_save_file_location(), winrt::to_string(current_settings.Stringify()));
                }
                catch (...)
                {
                    throw std::runtime_error("Failed to persist settings.json; the previous file was retained. The runtime state may have changed. Check status before retrying.");
                }
            }
            else
            {
                PTSettingsHelper::save_general_settings(current_settings);
            }

            GeneralSettings settings_for_trace = get_general_settings();
            Trace::SettingsChanged(settings_for_trace);
        }
    }
}

void apply_general_settings(const json::JsonObject& general_configs, bool save)
{
    if (general_configs.Size() == 0)
    {
        Logger::warn(L"apply_general_settings: Empty configuration provided; skipping application.");
        return;
    }

    std::wstring old_settings_json_string;
    if (save)
    {
        old_settings_json_string = get_general_settings().to_json().Stringify().c_str();
    }

    Logger::info(L"apply_general_settings: {}", std::wstring{ general_configs.ToString() });
    run_as_elevated = general_configs.GetNamedBoolean(L"run_elevated", false);

    enable_warnings_elevated_apps = general_configs.GetNamedBoolean(L"enable_warnings_elevated_apps", true);

    bool new_enable_quick_access = general_configs.GetNamedBoolean(L"enable_quick_access", true);
    Logger::info(L"apply_general_settings: enable_quick_access={}, new_enable_quick_access={}", enable_quick_access, new_enable_quick_access);

    PowerToysSettings::HotkeyObject new_quick_access_shortcut;
    if (json::has(general_configs, L"quick_access_shortcut", json::JsonValueType::Object))
    {
        new_quick_access_shortcut = PowerToysSettings::HotkeyObject::from_json(general_configs.GetNamedObject(L"quick_access_shortcut"));
    }

    auto hotkey_equals = [](const PowerToysSettings::HotkeyObject& a, const PowerToysSettings::HotkeyObject& b) {
        return a.get_code() == b.get_code() &&
               a.get_modifiers() == b.get_modifiers();
    };

    if (enable_quick_access != new_enable_quick_access || !hotkey_equals(quick_access_shortcut, new_quick_access_shortcut))
    {
        enable_quick_access = new_enable_quick_access;
        quick_access_shortcut = new_quick_access_shortcut;

        if (enable_quick_access)
        {
            QuickAccessHost::start();
        }
        else
        {
            QuickAccessHost::stop();
        }
        update_quick_access_hotkey(enable_quick_access, quick_access_shortcut);
    }

    show_new_updates_toast_notification = general_configs.GetNamedBoolean(L"show_new_updates_toast_notification", true);

    download_updates_automatically = general_configs.GetNamedBoolean(L"download_updates_automatically", true);
    include_prerelease_updates = general_configs.GetNamedBoolean(L"include_prerelease_updates", false);
    show_whats_new_after_updates = general_configs.GetNamedBoolean(L"show_whats_new_after_updates", true);

    enable_experimentation = general_configs.GetNamedBoolean(L"enable_experimentation", true);
    dashboard_sort_order = parse_dashboard_sort_order(general_configs, dashboard_sort_order);

    // apply_general_settings is called by the runner's WinMain, so we can just force the run at startup gpo rule here.
    auto gpo_run_as_startup = powertoys_gpo::getConfiguredRunAtStartupValue();

    if (json::has(general_configs, L"startup", json::JsonValueType::Boolean))
    {
        bool startup = general_configs.GetNamedBoolean(L"startup");

        if (gpo_run_as_startup == powertoys_gpo::gpo_rule_configured_enabled)
        {
            startup = true;
        }
        else if (gpo_run_as_startup == powertoys_gpo::gpo_rule_configured_disabled)
        {
            startup = false;
        }

        if (startup)
        {
            if (is_process_elevated())
            {
                delete_auto_start_task_for_this_user();
                create_auto_start_task_for_this_user(run_as_elevated);
            }
            else
            {
                if (!is_auto_start_task_active_for_this_user())
                {
                    delete_auto_start_task_for_this_user();
                    create_auto_start_task_for_this_user(false);

                    run_as_elevated = false;
                }
                else if (!general_configs.GetNamedBoolean(L"run_elevated", false))
                {
                    delete_auto_start_task_for_this_user();
                    create_auto_start_task_for_this_user(false);
                }
            }
        }
        else
        {
            delete_auto_start_task_for_this_user();
        }
    }
    else
    {
        delete_auto_start_task_for_this_user();
        if (gpo_run_as_startup == powertoys_gpo::gpo_rule_configured_enabled || gpo_run_as_startup == powertoys_gpo::gpo_rule_configured_not_configured)
        {
            create_auto_start_task_for_this_user(run_as_elevated);
        }
    }

    if (json::has(general_configs, L"enabled"))
    {
        for (const auto& enabled_element : general_configs.GetNamedObject(L"enabled"))
        {
            const auto value = enabled_element.Value();
            if (value.ValueType() != json::JsonValueType::Boolean)
            {
                continue;
            }
            const std::wstring requestedName{ enabled_element.Key().c_str() };
            const auto* registration = find_known_module(requestedName);
            const std::wstring name{ registration ? registration->key : requestedName };
            bool target_enabled = value.GetBoolean();
            auto* loaded = get_module_for_enabled_state(name, target_enabled);
            reconcile_sparse_package(name, target_enabled);
            if (!loaded)
            {
                if (!target_enabled && name == L"RegistryPreview")
                {
                    unapply_registry_preview_shell_verb_if_present();
                }
                continue;
            }
            PowertoyModule& powertoy = *loaded;
            const bool module_inst_enabled = powertoy->is_enabled();

            if (module_inst_enabled == target_enabled)
            {
                continue;
            }
            if (target_enabled)
            {
                Logger::info(L"apply_general_settings: Enabling powertoy {}", name);
                powertoy->enable();
                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                hkmng.EnableHotkeyByModule(name);

                // Trigger AI capability detection when ImageResizer is enabled
                if (name == L"Image Resizer")
                {
                    Logger::info(L"ImageResizer enabled, triggering AI capability detection");
                    DetectAiCapabilitiesAsync(true);  // Skip settings check since we know it's being enabled
                }
            }
            else
            {
                Logger::info(L"apply_general_settings: Disabling powertoy {}", name);
                powertoy->disable();
                auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
                hkmng.DisableHotkeyByModule(name);
            }
            // Sync the hotkey state with the module state, so it can be removed for disabled modules.
            powertoy.UpdateHotkeyEx();
        }
    }

    if (json::has(general_configs, L"theme", json::JsonValueType::String))
    {
        settings_theme = general_configs.GetNamedString(L"theme");
    }

    if (json::has(general_configs, L"show_tray_icon", json::JsonValueType::Boolean))
    {
        show_tray_icon = general_configs.GetNamedBoolean(L"show_tray_icon");
        set_tray_icon_visible(show_tray_icon);
    }

    if (json::has(general_configs, L"show_theme_adaptive_tray_icon", json::JsonValueType::Boolean))
    {
        bool new_theme_adaptive = general_configs.GetNamedBoolean(L"show_theme_adaptive_tray_icon");
        Logger::info(L"apply_general_settings: show_theme_adaptive_tray_icon current={}, new={}",
                     show_theme_adaptive_tray_icon, new_theme_adaptive);
        if (show_theme_adaptive_tray_icon != new_theme_adaptive)
        {
            show_theme_adaptive_tray_icon = new_theme_adaptive;
            set_tray_icon_theme_adaptive(show_theme_adaptive_tray_icon);
        }
        else
        {
            Logger::info(L"apply_general_settings: show_theme_adaptive_tray_icon unchanged, skipping update");
        }
    }
    else
    {
        Logger::warn(L"apply_general_settings: show_theme_adaptive_tray_icon not found in config");
    }

    if (json::has(general_configs, L"show_tray_icon_update_badge", json::JsonValueType::Boolean))
    {
        bool new_show_update_badge = general_configs.GetNamedBoolean(L"show_tray_icon_update_badge");
        if (show_tray_icon_update_badge != new_show_update_badge)
        {
            show_tray_icon_update_badge = new_show_update_badge;
            set_tray_icon_update_badge_enabled(show_tray_icon_update_badge);
        }
    }

    if (json::has(general_configs, L"ignored_conflict_properties", json::JsonValueType::Object))
    {
        ignored_conflict_properties = general_configs.GetNamedObject(L"ignored_conflict_properties");
        ensure_ignored_conflict_properties_shape(ignored_conflict_properties);
    }

    if (save)
    {
        GeneralSettings save_settings = get_general_settings();

        if (!save_settings.isDataLoadedSuccessfully)
        {
            Logger::warn(L"apply_general_settings: Skipping save due to transient read error on settings.json.");
            return;
        }

        // Ensure any unloaded module enabled states are preserved in the saved settings.
        if (json::has(general_configs, L"enabled", json::JsonValueType::Object))
        {
            for (const auto& enabled_element : general_configs.GetNamedObject(L"enabled"))
            {
                const auto value = enabled_element.Value();
                if (value.ValueType() != json::JsonValueType::Boolean)
                {
                    continue; // Skip malformed entries
                }

                const std::wstring requestedName{ enabled_element.Key().c_str() };
                const auto* registration = find_known_module(requestedName);
                const std::wstring name{ registration ? registration->key : requestedName };
                const std::wstring preferenceName{ registration ? registration->settings_key() : requestedName };

                if (!find_loaded_module(name))
                {
                    const bool target_enabled = registration ? registration->apply_policy(value.GetBoolean()) : value.GetBoolean();
                    const auto saved_state = save_settings.isModulesEnabledMap.find(preferenceName);
                    if (saved_state == save_settings.isModulesEnabledMap.end() || saved_state->second != target_enabled)
                    {
                        Logger::info(L"apply_general_settings: Module {} not loaded; updating saved configuration to {}", name, target_enabled);
                        save_settings.isModulesEnabledMap[preferenceName] = target_enabled;
                    }
                }
            }
        }

        std::wstring new_settings_json_string = save_settings.to_json().Stringify().c_str();
        if (old_settings_json_string != new_settings_json_string)
        {
            PTSettingsHelper::save_general_settings(save_settings.to_json());
            Trace::SettingsChanged(save_settings);
        }
    }
}

void start_enabled_powertoys()
{
    const auto general_settings = load_general_settings();
    const auto startup_plan = plan_startup_modules(known_modules(), general_settings);
    for (const auto& registration : known_modules())
    {
        if (registration.has_sparse_package())
        {
            const bool enabled = std::ranges::find(startup_plan.enabledModules, &registration) != startup_plan.enabledModules.end();
            request_sparse_package_reconcile(registration, enabled);
        }
    }

    for (const auto* registration : startup_plan.enabledModules)
    {
        const std::wstring name{ registration->key };
        if (auto* loaded = load_known_module(name))
        {
            auto& powertoy = *loaded;
            Logger::info(L"start_enabled_powertoys: Enabling powertoy {}", name);
            powertoy->enable();
            auto& hkmng = HotkeyConflictDetector::HotkeyConflictManager::GetInstance();
            hkmng.EnableHotkeyByModule(name);
            powertoy.UpdateHotkeyEx();
        }
    }

    if (!startup_plan.disabledWin11ContextMenuPackages.empty() && package::IsWin11OrGreater())
    {
        package::UnRegisterPackages(startup_plan.disabledWin11ContextMenuPackages);
    }

    if (startup_plan.unapplyDisabledRegistryPreviewShellVerb)
    {
        unapply_registry_preview_shell_verb_if_present();
    }
}
