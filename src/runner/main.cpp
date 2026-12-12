#include "pch.h"
#include <ShellScalingApi.h>
#include <lmcons.h>
#include <filesystem>
#include <sstream>
#include "tray_icon.h"
#include "powertoy_module.h"
#include "trace.h"
#include "general_settings.h"
#include "restart_elevated.h"
#include "elevation_decision.h"
#include "RestartManagement.h"
#include "Generated files/resource.h"
#include "settings_telemetry.h"
#include "sparse_package_reconcile.h"

#include <common/comUtils/comUtils.h>
#include <common/display/dpi_aware.h>
#include <common/Telemetry/EtwTrace/EtwTrace.h>
#include <common/notifications/notifications.h>
#include <common/notifications/dont_show_again.h>
#include <common/updating/updating.h>
#include <common/updating/updateState.h>
#include <common/utils/appMutex.h>
#include <common/utils/elevation.h>
#include <common/utils/os-detect.h>
#include <common/utils/processApi.h>
#include <common/utils/resources.h>
#include <common/utils/clean_video_conference.h>

#include "UpdateUtils.h"
#include "ActionRunnerUtils.h"

#include <winrt/Windows.System.h>

#include <Psapi.h>
#include <RestartManager.h>
#include <shellapi.h>
#include "centralized_kb_hook.h"
#include "centralized_hotkeys.h"
#include "quick_access_host.h"
#include "ai_detection.h"
#include <common/utils/package.h>

#if _DEBUG && _WIN64
#include "unhandled_exception_handler.h"
#endif
#include <common/logger/logger.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <runner/settings_window.h>
#include <common/utils/process_path.h>
#include <common/utils/winapi_error.h>
#include <common/utils/window.h>
#include <common/version/version.h>
#include <common/utils/string_utils.h>
#include <common/utils/gpo.h>

// disabling warning 4458 - declaration of 'identifier' hides class member
// to avoid warnings from GDI files - can't add winRT directory to external code
// in the Cpp.Build.props
#pragma warning(push)
#pragma warning(disable : 4458)
#include <gdiplus.h>
#pragma warning(pop)

namespace
{
    // Every module Runner can load. Keep keys, defaults and policy callbacks in sync with the module interfaces.
    constexpr ModuleRegistration knownModules[] = {
        { L"FancyZones", L"PowerToys.FancyZonesModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredFancyZonesEnabledValue },
        { L"File Explorer", L"PowerToys.powerpreview.dll", DefaultEnabled::Yes },
        { L"Image Resizer", L"WinUI3Apps\\PowerToys.ImageResizerExt.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredImageResizerEnabledValue },
        { L"Keyboard Manager", L"PowerToys.KeyboardManager.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredKeyboardManagerEnabledValue },
        { L"PowerToys Run", L"PowerToys.Launcher.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredPowerLauncherEnabledValue },
        { L"PowerRename", L"WinUI3Apps\\PowerToys.PowerRenameExt.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredPowerRenameEnabledValue },
        { L"Shortcut Guide", L"WinUI3Apps\\PowerToys.ShortcutGuideModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredShortcutGuideEnabledValue },
        { L"ColorPicker", L"PowerToys.ColorPicker.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredColorPickerEnabledValue },
        { L"Awake", L"PowerToys.AwakeModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredAwakeEnabledValue },
        { L"FindMyMouse", L"PowerToys.FindMyMouse.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredFindMyMouseEnabledValue },
        { L"MouseHighlighter", L"PowerToys.MouseHighlighter.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredMouseHighlighterEnabledValue },
        { L"MouseJump", L"WinUI3Apps\\PowerToys.MouseJump.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredMouseJumpEnabledValue },
        { L"AlwaysOnTop", L"PowerToys.AlwaysOnTopModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredAlwaysOnTopEnabledValue },
        { L"MousePointerCrosshairs", L"PowerToys.MousePointerCrosshairs.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredMousePointerCrosshairsEnabledValue },
        { L"AutoHideCursor", L"PowerToys.AutoHideCursor.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredAutoHideCursorEnabledValue },
        { L"CursorWrap", L"PowerToys.CursorWrap.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredCursorWrapEnabledValue },
        { L"MouseButtonLock", L"PowerToys.MouseButtonLock.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredMouseButtonLockEnabledValue },
        { L"QuickAccent", L"PowerToys.PowerAccentModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredQuickAccentEnabledValue },
        { L"TextExtractor", L"PowerToys.PowerOCRModuleInterface.dll", DefaultEnabled::BeforeWindows11, powertoys_gpo::getConfiguredTextExtractorEnabledValue },
        { L"AdvancedPaste", L"PowerToys.AdvancedPasteModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredAdvancedPasteEnabledValue },
        { L"File Locksmith", L"WinUI3Apps\\PowerToys.FileLocksmithExt.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredFileLocksmithEnabledValue },
        { L"RegistryPreview", L"WinUI3Apps\\PowerToys.RegistryPreviewExt.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredRegistryPreviewEnabledValue },
        { L"Measure Tool", L"WinUI3Apps\\PowerToys.MeasureToolModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredScreenRulerEnabledValue },
        { L"NewPlus", L"WinUI3Apps\\PowerToys.NewPlus.ShellExtension.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredNewPlusEnabledValue },
        { L"Hosts", L"WinUI3Apps\\PowerToys.HostsModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredHostsFileEditorEnabledValue, L"Microsoft.PowerToys.Hosts", L"SparsePackages\\Hosts.msix" },
        { L"Peek", L"WinUI3Apps\\PowerToys.Peek.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredPeekEnabledValue },
        { L"EnvironmentVariables", L"WinUI3Apps\\PowerToys.EnvironmentVariablesModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredEnvironmentVariablesEnabledValue, L"Microsoft.PowerToys.EnvironmentVariables", L"SparsePackages\\EnvironmentVariables.msix" },
        { L"MouseWithoutBorders", L"PowerToys.MouseWithoutBordersModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredMouseWithoutBordersEnabledValue },
        { L"CropAndLock", L"PowerToys.CropAndLockModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredCropAndLockEnabledValue },
        { L"CmdNotFound", L"PowerToys.CmdNotFoundModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredCmdNotFoundEnabledValue },
        { L"Workspaces", L"PowerToys.WorkspacesModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredWorkspacesEnabledValue },
        { L"CmdPal", L"PowerToys.CmdPalModuleInterface.dll", DefaultEnabled::Yes, powertoys_gpo::getConfiguredCmdPalEnabledValue },
        { L"ZoomIt", L"PowerToys.ZoomItModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredZoomItEnabledValue },
        { L"LightSwitch", L"PowerToys.LightSwitchModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredLightSwitchEnabledValue },
        { L"PowerDisplay", L"PowerToys.PowerDisplayModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredPowerDisplayEnabledValue },
        { L"GrabAndMove", L"PowerToys.GrabAndMoveModuleInterface.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredGrabAndMoveEnabledValue },
        { L"AltWindowCycle", L"PowerToys.AltWindowCycle.dll", DefaultEnabled::No, powertoys_gpo::getConfiguredAltWindowCycleEnabledValue },
    };

    const wchar_t PT_URI_PROTOCOL_SCHEME[] = L"powertoys://";

    // "Local Settings" is the non-roaming part of HKCU, so the marker stays with the machine whose registrations were removed.
    const wchar_t VIDEO_CONFERENCE_CLEANUP_MARKER_KEY[] = L"Software\\Classes\\Local Settings\\Software\\Microsoft\\PowerToys";
    const wchar_t VIDEO_CONFERENCE_CLEANUP_DONE_VALUE[] = L"VideoConferenceMuteCleanupDone";

    bool is_video_conference_cleanup_done()
    {
        DWORD value = 0;
        DWORD size = sizeof(value);
        return RegGetValueW(HKEY_CURRENT_USER, VIDEO_CONFERENCE_CLEANUP_MARKER_KEY, VIDEO_CONFERENCE_CLEANUP_DONE_VALUE, RRF_RT_REG_DWORD, nullptr, &value, &size) == ERROR_SUCCESS && value == 1;
    }

    void mark_video_conference_cleanup_done()
    {
        const DWORD value = 1;
        const LSTATUS result = RegSetKeyValueW(HKEY_CURRENT_USER, VIDEO_CONFERENCE_CLEANUP_MARKER_KEY, VIDEO_CONFERENCE_CLEANUP_DONE_VALUE, REG_DWORD, &value, sizeof(value));
        if (result != ERROR_SUCCESS)
        {
            Logger::warn(L"Failed to record Video Conference Mute cleanup marker, error: {}", result);
        }
    }
}

std::span<const ModuleRegistration> known_modules()
{
    return knownModules;
}

void chdir_current_executable()
{
    // Change current directory to the path of the executable.
    WCHAR executable_path[MAX_PATH];
    GetModuleFileName(NULL, executable_path, MAX_PATH);
    PathRemoveFileSpec(executable_path);
    if (!SetCurrentDirectory(executable_path))
    {
        show_last_error_message(L"Change Directory to Executable Path", GetLastError(), L"PowerToys - runner");
    }
}

// Detect AI capabilities by calling ImageResizer in detection mode.
// This runs in a background thread to avoid blocking the main startup.
// ImageResizer writes the result to a cache file that it reads on normal startup.
void DetectAiCapabilitiesAsync(bool skipSettingsCheck)
{
    std::thread([skipSettingsCheck]() {
        try
        {
            // Check if ImageResizer module is enabled (skip if called from apply_general_settings)
            if (!skipSettingsCheck)
            {
                auto settings = PTSettingsHelper::load_general_settings();
                if (json::has(settings, L"enabled", json::JsonValueType::Object))
                {
                    auto enabledModules = settings.GetNamedObject(L"enabled");
                    if (json::has(enabledModules, L"Image Resizer", json::JsonValueType::Boolean))
                    {
                        bool isEnabled = enabledModules.GetNamedBoolean(L"Image Resizer", false);
                        if (!isEnabled)
                        {
                            Logger::info(L"ImageResizer module is disabled, skipping AI detection");
                            return;
                        }
                    }
                }
            }

            // Get ImageResizer.exe path (located in WinUI3Apps folder)
            std::wstring imageResizerPath = get_module_folderpath();
            imageResizerPath += L"\\WinUI3Apps\\PowerToys.ImageResizer.exe";

            if (!std::filesystem::exists(imageResizerPath))
            {
                Logger::warn(L"ImageResizer.exe not found at {}, skipping AI detection", imageResizerPath);
                return;
            }

            Logger::info(L"Starting AI capability detection via ImageResizer");

            // Call ImageResizer --detect-ai
            SHELLEXECUTEINFO sei = { sizeof(sei) };
            sei.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI;
            sei.lpFile = imageResizerPath.c_str();
            sei.lpParameters = L"--detect-ai";
            sei.nShow = SW_HIDE;

            if (ShellExecuteExW(&sei))
            {
                const wil::unique_handle process{ sei.hProcess };

                // Wait for detection to complete (with timeout)
                DWORD waitResult = WaitForSingleObject(process.get(), 30000); // 30 second timeout

                if (waitResult == WAIT_OBJECT_0)
                {
                    Logger::info(L"AI capability detection completed successfully");
                }
                else if (waitResult == WAIT_TIMEOUT)
                {
                    Logger::warn(L"AI capability detection timed out");
                }
                else
                {
                    Logger::warn(L"AI capability detection wait failed");
                }
            }
            else
            {
                Logger::warn(L"Failed to launch ImageResizer for AI detection, error: {}", GetLastError());
            }
        }
        catch (const std::exception& e)
        {
            Logger::error("Exception during AI capability detection: {}", e.what());
        }
        catch (...)
        {
            Logger::error("Unknown exception during AI capability detection");
        }
    }).detach();
}

inline wil::unique_mutex_nothrow create_msi_mutex()
{
    return createAppMutex(POWERTOYS_MSI_MUTEX_NAME);
}

void open_menu_from_another_instance(std::optional<std::string> settings_window)
{
    const HWND hwnd_main = FindWindowW(L"PToyTrayIconWindow", nullptr);
    LPARAM msg = static_cast<LPARAM>(ESettingsWindowNames::Dashboard);
    if (settings_window.has_value() && settings_window.value() != "")
    {
        msg = static_cast<LPARAM>(ESettingsWindowNames_from_string(settings_window.value()));
    }
    PostMessageW(hwnd_main, WM_COMMAND, ID_SETTINGS_MENU_COMMAND, msg);
    SetForegroundWindow(hwnd_main); // Bring the settings window to the front
}

int runner(bool isProcessElevated, bool openSettings, std::string settingsWindow, bool openOobe, bool openScoobe, bool showRestartNotificationAfterUpdate)
{
    Logger::info("Runner is starting. Elevated={} openOobe={} openScoobe={} showRestartNotificationAfterUpdate={}", isProcessElevated, openOobe, openScoobe, showRestartNotificationAfterUpdate);
    DPIAware::EnableDPIAwarenessForThisProcess();

#if _DEBUG && _WIN64
//Global error handlers to diagnose errors.
//We prefer this not to show any longer until there's a bug to diagnose.
//init_global_error_handlers();
#endif
    Trace::RegisterProvider();

    // Load settings from file before reading them
    load_general_settings();
    auto const settings = get_general_settings();
    start_tray_icon(isProcessElevated, settings.showThemeAdaptiveTrayIcon);

    if (settings.enableQuickAccess)
    {
        QuickAccessHost::start();
    }
    update_quick_access_hotkey(settings.enableQuickAccess, settings.quickAccessShortcut);
    set_tray_icon_visible(settings.showSystemTrayIcon);
    CentralizedKeyboardHook::Start();

    int result = -1;
    try
    {
        if (!openOobe && showRestartNotificationAfterUpdate)
        {
            std::thread{
                [] {
                    // Wait a bit, because Windows has a delay until it picks up toast notification registration in the registry
                    Sleep(10000);
                    Logger::info("Showing toast notification asking to restart PC");
                    notifications::show_toast(GET_RESOURCE_STRING(IDS_PT_VERSION_CHANGE_ASK_FOR_COMPUTER_RESTART).c_str(), L"PowerToys");
                }
            }.detach();
        }

        std::thread{ [] {
            PeriodicUpdateWorker();
        } }.detach();

        // Start AI capability detection in background (Windows 11+ only)
        // AI Super Resolution is not supported on Windows 10
        // This calls ImageResizer --detect-ai which writes result to cache file
        if (package::IsWin11OrGreater())
        {
            DetectAiCapabilitiesAsync();
        }
        else
        {
            Logger::info(L"AI capability detection skipped: Windows 10 does not support AI Super Resolution");
        }

        chdir_current_executable();

        // We deprecated a utility called Video Conference Mute, which registered itself as a video input device.
        // When running elevated, we try to clean up the device registration from previous installations.
        // A user-scope installer can't remove the HKCR / HKLM WOW6432Node registration due to lack of permissions,
        // and upgrades from 0.87 or older may still have it, so the elevated runner is the only place this reliably happens.
        // The marker is recorded only after every key is gone, so a failed cleanup is retried on the next elevated start.
        if (isProcessElevated && !is_video_conference_cleanup_done())
        {
            const LSTATUS cleanupResult = clean_video_conference();
            if (cleanupResult == ERROR_SUCCESS)
            {
                mark_video_conference_cleanup_done();
            }
            else
            {
                Logger::warn(L"Video Conference Mute cleanup failed, will retry on next elevated start, error: {}", cleanupResult);
            }
        }

        set_module_loading_allowed(true);
        set_sparse_package_reconcile_allowed(true);
        // Start initial powertoys
        start_enabled_powertoys();
        std::wstring product_version = get_product_version();
        Trace::EventLaunch(product_version, isProcessElevated);
        PTSettingsHelper::save_last_version_run(product_version);

        std::optional<std::wstring> window;
        if (!settingsWindow.empty())
        {
            window = winrt::to_hstring(settingsWindow);
        }

        // Settings saves runtime module state when it starts, so defer early opens
        // until initialization finishes. Explicit requests take precedence over
        // automatic onboarding, avoiding two Settings processes at startup.
        const auto settings_startup = complete_settings_window_startup(openSettings, std::move(window));
        if (!settings_startup.canceled)
        {
            if (settings_startup.request)
            {
                open_settings_window(settings_startup.request->page);
            }
            else if (openOobe)
            {
                if (open_oobe_window())
                {
                    PTSettingsHelper::save_oobe_opened_state();
                }
            }
            else if (openScoobe)
            {
                open_scoobe_window();
            }
        }

        settings_telemetry::init();
        start_settings_cli_server();
        auto stop_cli_server = wil::scope_exit([] { stop_settings_cli_server(); });
        result = run_message_loop();
    }
    catch (std::runtime_error& err)
    {
        std::string err_what = err.what();
        MessageBoxW(nullptr, std::wstring(err_what.begin(), err_what.end()).c_str(), GET_RESOURCE_STRING(IDS_ERROR).c_str(), MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
        result = -1;
    }
    Trace::UnregisterProvider();
    // When the full Windows session is ending, the OS reaps the Quick Access
    // host process in parallel, so its stop timeout is pure dead time against
    // the quiesce budget. User exits and Restart Manager ENDSESSION_CLOSEAPP
    // requests retain the full graceful cleanup.
    if (!is_system_session_ending())
    {
        QuickAccessHost::stop();
    }
    return result;
}

// If the PT runner is launched as part of some action and manually by a user, e.g. being activated as a COM server
// for background toast notification handling, we should execute corresponding code flow instead of the main code flow.
enum class SpecialMode
{
    None,
    Win32ToastNotificationCOMServer,
    ToastNotificationHandler,
    ReportSuccessfulUpdate
};

SpecialMode should_run_in_special_mode(const int n_cmd_args, LPWSTR* cmd_arg_list)
{
    for (size_t i = 1; i < n_cmd_args; ++i)
    {
        if (!wcscmp(notifications::TOAST_ACTIVATED_LAUNCH_ARG, cmd_arg_list[i]))
        {
            return SpecialMode::Win32ToastNotificationCOMServer;
        }
        else if (n_cmd_args == 2 && !wcsncmp(PT_URI_PROTOCOL_SCHEME, cmd_arg_list[i], wcslen(PT_URI_PROTOCOL_SCHEME)))
        {
            return SpecialMode::ToastNotificationHandler;
        }
        else if (n_cmd_args == 2 && !wcscmp(cmdArg::UPDATE_REPORT_SUCCESS, cmd_arg_list[i]))
        {
            return SpecialMode::ReportSuccessfulUpdate;
        }
    }

    return SpecialMode::None;
}

int win32_toast_notification_COM_server_mode()
{
    notifications::run_desktop_app_activator_loop();
    return 0;
}

enum class toast_notification_handler_result
{
    exit_success,
    exit_error
};

toast_notification_handler_result toast_notification_handler(const std::wstring_view param)
{
    const std::wstring_view cant_drag_elevated_disable = L"cant_drag_elevated_disable/";
    const std::wstring_view couldnt_toggle_powerpreview_modules_disable = L"couldnt_toggle_powerpreview_modules_disable/";
    const std::wstring_view open_settings = L"open_settings/";
    const std::wstring_view open_overview = L"open_overview/";
    const std::wstring_view update_now = L"update_now/";

    if (param == cant_drag_elevated_disable)
    {
        return notifications::disable_toast(notifications::ElevatedDontShowAgainRegistryPath) ? toast_notification_handler_result::exit_success : toast_notification_handler_result::exit_error;
    }
    else if (param.starts_with(update_now))
    {
        std::wstring args{ cmdArg::UPDATE_NOW_LAUNCH_STAGE1 };
        LaunchPowerToysUpdate(args.c_str());
        return toast_notification_handler_result::exit_success;
    }
    else if (param == couldnt_toggle_powerpreview_modules_disable)
    {
        return notifications::disable_toast(notifications::PreviewModulesDontShowAgainRegistryPath) ? toast_notification_handler_result::exit_success : toast_notification_handler_result::exit_error;
    }
    else if (param == open_settings)
    {
        open_menu_from_another_instance(std::nullopt);
        return toast_notification_handler_result::exit_success;
    }
    else if (param == open_overview)
    {
        open_menu_from_another_instance("Overview");
        return toast_notification_handler_result::exit_success;
    }
    else
    {
        return toast_notification_handler_result::exit_error;
    }
}

int WINAPI WinMain(HINSTANCE /*hInstance*/, HINSTANCE /*hPrevInstance*/, LPSTR lpCmdLine, int /*nCmdShow*/)
{
    Shared::Trace::ETWTrace trace{};
    trace.UpdateState(true);

    Gdiplus::GdiplusStartupInput gpStartupInput;
    ULONG_PTR gpToken;
    GdiplusStartup(&gpToken, &gpStartupInput, NULL);

    winrt::init_apartment();

    const wchar_t* securityDescriptor =
        L"O:BA" // Owner: Builtin (local) administrator
        L"G:BA" // Group: Builtin (local) administrator
        L"D:"
        L"(A;;0x7;;;PS)" // Access allowed on COM_RIGHTS_EXECUTE, _LOCAL, & _REMOTE for Personal self
        L"(A;;0x7;;;IU)" // Access allowed on COM_RIGHTS_EXECUTE for Interactive Users
        L"(A;;0x3;;;SY)" // Access allowed on COM_RIGHTS_EXECUTE, & _LOCAL for Local system
        L"(A;;0x7;;;BA)" // Access allowed on COM_RIGHTS_EXECUTE, _LOCAL, & _REMOTE for Builtin (local) administrator
        L"(A;;0x3;;;S-1-15-3-1310292540-1029022339-4008023048-2190398717-53961996-4257829345-603366646)" // Access allowed on COM_RIGHTS_EXECUTE, & _LOCAL for Win32WebViewHost package capability
        L"S:"
        L"(ML;;NX;;;LW)"; // Integrity label on No execute up for Low mandatory level
    initializeCOMSecurity(securityDescriptor);

    int n_cmd_args = 0;
    LPWSTR* cmd_arg_list = CommandLineToArgvW(GetCommandLineW(), &n_cmd_args);
    switch (should_run_in_special_mode(n_cmd_args, cmd_arg_list))
    {
    case SpecialMode::Win32ToastNotificationCOMServer:
        return win32_toast_notification_COM_server_mode();
    case SpecialMode::ToastNotificationHandler:
        switch (toast_notification_handler(cmd_arg_list[1] + wcslen(PT_URI_PROTOCOL_SCHEME)))
        {
        case toast_notification_handler_result::exit_error:
            return 1;
        case toast_notification_handler_result::exit_success:
            return 0;
        }
        [[fallthrough]];
    case SpecialMode::ReportSuccessfulUpdate:
    {
        notifications::remove_toasts_by_tag(notifications::UPDATING_PROCESS_TOAST_TAG);
        notifications::remove_all_scheduled_toasts();
        notifications::show_toast(GET_RESOURCE_STRING(IDS_PT_UPDATE_MESSAGE_BOX_TEXT),
                                  L"PowerToys",
                                  notifications::toast_params{ notifications::UPDATING_PROCESS_TOAST_TAG });
        break;
    }

    case SpecialMode::None:
        // continue as usual
        break;
    }

    std::filesystem::path logFilePath(PTSettingsHelper::get_root_save_folder_location());
    logFilePath.append(LogSettings::runnerLogPath);
    Logger::init(LogSettings::runnerLoggerName, logFilePath.wstring(), PTSettingsHelper::get_log_settings_file_location());

    const std::string cmdLine{ lpCmdLine };
    Logger::info("Running powertoys with cmd args: {}", cmdLine);

    auto open_settings_it = cmdLine.find("--open-settings");
    const bool open_settings = open_settings_it != std::string::npos;
    // Check if opening specific settings window
    open_settings_it = cmdLine.find("--open-settings=");
    std::string settings_window;
    if (open_settings_it != std::string::npos)
    {
        std::string rest_of_cmd_line{ cmdLine, open_settings_it + std::string{ "--open-settings=" }.size() };
        std::istringstream iss(rest_of_cmd_line);
        iss >> settings_window;
    }

    // Check if another instance is already running.
    wil::unique_mutex_nothrow msi_mutex = create_msi_mutex();
    if (!msi_mutex)
    {
        open_menu_from_another_instance(settings_window);
        return 0;
    }

    bool openOobe = false;
    try
    {
        openOobe = !PTSettingsHelper::get_oobe_opened_state();
    }
    catch (const std::exception& e)
    {
        Logger::error("Failed to get or save OOBE state with an exception: {}", e.what());
    }

    bool openScoobe = false;
    bool showRestartNotificationAfterUpdate = false;
    try
    {
        std::wstring last_version_run = PTSettingsHelper::get_last_version_run();
        const auto product_version = get_product_version();
        openScoobe = product_version != last_version_run;
        showRestartNotificationAfterUpdate = openScoobe;
        Logger::info(L"Scoobe: product_version={} last_version_run={}", product_version, last_version_run);
    }
    catch (const std::exception& e)
    {
        Logger::error("Failed to get last version with an exception: {}", e.what());
    }

    int result = 0;
    // Set when the elevation branch below already restarted this process.
    bool restarted_inline = false;
    try
    {
        // Singletons initialization order needs to be preserved, first events and
        // then modules to guarantee the reverse destruction order. The lock must outlive the map.
        modules_mutex();
        modules();

        // Join module workers before CRT exit holds the shared UCRT exit lock.
        // This guard runs before the settings CLI lock and instance mutex are released.
        auto shutdown_modules = wil::scope_exit([] {
            cancel_settings_window_startup();
            CentralizedKeyboardHook::Stop();

            // Take ownership under the lock, then destroy outside it: module teardown runs module code.
            set_module_loading_allowed(false);
            set_sparse_package_reconcile_allowed(false);
            std::map<std::wstring, PowertoyModule> unloading;
            {
                std::scoped_lock lock(modules_mutex());
                unloading.swap(modules());
            }
            for (const auto& module : unloading)
            {
                CentralizedKeyboardHook::ClearModuleHotkeys(module.first);
                CentralizedHotkeys::UnregisterHotkeysForModule(module.first);
            }

            Logger::info("Unloading {} modules before CRT exit", unloading.size());
            unloading.clear();
            Logger::info("Runner module shutdown completed");
        });

        std::thread{ [] {
            auto state = UpdateState::read();
            if (state.state == UpdateState::upToDate)
            {
                updating::cleanup_updates();
            }
        } }.detach();

        auto general_settings = load_general_settings();

        // Apply the general settings but don't save it as the modules() variable has not been loaded yet
        apply_general_settings(general_settings, false);
        const bool elevated = is_process_elevated();
        // Old shortcuts may still pass --dont-elevate. This build ignores it on purpose:
        // the saved run_elevated setting is what decides the elevation.
        const bool run_elevated_setting = general_settings.GetNamedBoolean(L"run_elevated", false);
        // Which restart started this process, if any. --restartedElevated also contains
        // --restarted, so check it first.
        const RestartOrigin restart_origin = cmdLine.find("--restartedElevated") != std::string::npos ? RestartOrigin::Elevated
                                             : cmdLine.find("--restarted") != std::string::npos   ? RestartOrigin::NonElevated
                                                                                                  : RestartOrigin::None;

        // Update scoobe behavior based on setting and gpo
        bool scoobeSettingDisabled = general_settings.GetNamedBoolean(L"show_whats_new_after_updates", true) == false;
        bool scoobeDisabledByGpo = powertoys_gpo::getDisableShowWhatsNewAfterUpdatesValue() == powertoys_gpo::gpo_rule_configured_enabled;
        if (openScoobe && (scoobeSettingDisabled || scoobeDisabledByGpo))
        {
            // Scoobe should show after an update, but is disabled by policy or setting
            Logger::info(L"Scoobe: Showing scoobe after updates is disabled by setting or by GPO.");
            openScoobe = false;
        }

        bool dataDiagnosticsDisabledByGpo = powertoys_gpo::getAllowDataDiagnosticsValue() == powertoys_gpo::gpo_rule_configured_disabled;
        if (dataDiagnosticsDisabledByGpo)
        {
            Logger::info(L"Data diagnostics: Data diagnostics is disabled by GPO.");
            PTSettingsHelper::save_data_diagnostics(false);
        }

        const auto run_here = [&] {
            return runner(elevated, open_settings, settings_window, openOobe, openScoobe, showRestartNotificationAfterUpdate);
        };

        // Restart from here rather than only at the end of WinMain, so a failed restart can keep
        // this process running in its current token instead of leaving the user without PowerToys.
        // The instance mutex is released first because the new process has to take it.
        const auto restart_now = [&](bool as_elevated) {
            if (as_elevated)
            {
                schedule_restart_as_elevated(open_settings);
            }
            else
            {
                schedule_restart_as_non_elevated(open_settings);
            }
            msi_mutex.reset(nullptr);
            if (restart_if_scheduled())
            {
                restarted_inline = true;
                return true;
            }

            // The launch failed. Take the mutex back and drop this attempt: the process keeps
            // running, and a restart scheduled later is still carried out on exit.
            msi_mutex = create_msi_mutex();
            cancel_scheduled_restart();
            return false;
        };

        const auto action = elevation_action(run_elevated_setting, elevated, restart_origin);
        if (action == ElevationAction::RunHere)
        {
            if (run_elevated_setting && !elevated)
            {
                // #19307: the elevated restart came back non-elevated. Running here stops the loop.
                Logger::info("Restart as elevated failed. Running non-elevated.");
            }
            else if (!run_elevated_setting && elevated)
            {
                // run_non_elevated() gives the child the shell token, so an elevated shell hands the
                // restart an elevated token again. Restarting forever would never fix that.
                Logger::warn(L"Non elevated restart still has an elevated token. Continuing in this process to avoid a restart loop.");
            }

            result = run_here();
        }
        else
        {
            const bool as_elevated = action == ElevationAction::RestartElevated;
            Logger::info(as_elevated ? "Scheduling restart as elevated"
                                     : "Elevated token but run_elevated is off. Scheduling restart as non elevated");

            if (restart_now(as_elevated))
            {
                result = 0;
            }
            else
            {
                // The prompt was cancelled or elevation is not possible. Starting here is better
                // than leaving the user without PowerToys.
                Logger::warn(as_elevated ? L"Could not restart PowerToys elevated. Continuing without administrator rights."
                                         : L"Could not restart PowerToys non elevated. Continuing in the current elevated process.");

                result = run_here();
            }
        }
    }
    catch (std::runtime_error& err)
    {
        std::string err_what = err.what();
        MessageBoxW(nullptr, std::wstring(err_what.begin(), err_what.end()).c_str(), GET_RESOURCE_STRING(IDS_ERROR).c_str(), MB_OK | MB_ICONERROR);
        result = -1;
    }

    trace.Flush();
    trace.UpdateState(false);

    // We need to release the mutexes to be able to restart the application
    if (msi_mutex)
    {
        msi_mutex.reset(nullptr);
    }

    if (!restarted_inline && is_restart_scheduled())
    {
        if (!restart_if_scheduled())
        {
            // If it's not possible to restart non-elevated due to some condition in the user's configuration, user should start PowerToys manually.
            Logger::warn("Scheduled restart failed. Couldn't restart non-elevated. PowerToys exits here because retrying it would just mean failing in a loop.");
        }
    }
    stop_tray_icon();

    return result;
}
