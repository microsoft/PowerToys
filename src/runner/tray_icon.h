#pragma once
#include <optional>
#include <string>
#include <common/SettingsAPI/settings_objects.h>

// Start the Tray Icon
void start_tray_icon(bool isProcessElevated, bool theme_adaptive, bool show_update_badge_setting);
// Change the Tray Icon visibility
void set_tray_icon_visible(bool shouldIconBeVisible);
// Enable or disable theme adaptive tray icon at runtime
void set_tray_icon_theme_adaptive(bool theme_adaptive);
// Show or hide the update-available badge on the tray icon
void set_tray_icon_update_available(bool available);
// Allow or suppress the update-available badge on the tray icon (user setting)
void set_tray_icon_update_badge_enabled(bool enabled);
// Stop the Tray Icon
void stop_tray_icon();
// True after the runner observed that the full Windows session is ending.
// ENDSESSION_CLOSEAPP is excluded because child processes still need cleanup.
bool is_system_session_ending();
// Open the Settings Window
void open_settings_window(std::optional<std::wstring> settings_window);
// Update Quick Access Hotkey
void update_quick_access_hotkey(bool enabled, PowerToysSettings::HotkeyObject hotkey);
// Callback type to be called by the tray icon loop
typedef void (*main_loop_callback_function)(PVOID);
// Calls a callback in _callback
bool dispatch_run_on_main_ui_thread(main_loop_callback_function _callback, PVOID data);

// Must be the same as: settings-ui/Settings.UI/Views/ShellPage.xaml.cs -> ExitPTItem_Tapped() -> const string ptTrayIconWindowClass
const inline wchar_t* pt_tray_icon_window_class = L"PToyTrayIconWindow";