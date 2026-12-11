#include "pch.h"
#include "trace.h"

#include "general_settings.h"
#include <FancyZonesLib/Settings.h>

#include <common/Telemetry/TraceBase.h>

TRACELOGGING_DEFINE_PROVIDER(
    g_hProvider,
    "Microsoft.PowerToys",
    // {38e8889b-9731-53f5-e901-e8a7c1753074}
    (0x38e8889b, 0x9731, 0x53f5, 0xe9, 0x01, 0xe8, 0xa7, 0xc1, 0x75, 0x30, 0x74),
    TraceLoggingOptionProjectTelemetry());

void Trace::EventLaunch(const std::wstring& versionNumber, bool isProcessElevated)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Runner_Launch",
        TraceLoggingWideString(versionNumber.c_str(), "Version"),
        TraceLoggingBoolean(isProcessElevated, "Elevated"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::SettingsChanged(const GeneralSettings& settings)
{
    std::wstring enabledModules;
    for (const auto& [name, isEnabled] : settings.isModulesEnabledMap)
    {
        if (isEnabled)
        {
            if (!enabledModules.empty())
            {
                enabledModules += L", ";
            }

            enabledModules += name;
        }
    }

    TraceLoggingWriteWrapper(
        g_hProvider,
        "GeneralSettingsChanged",
        TraceLoggingBoolean(settings.isStartupEnabled, "RunAtStartup"),
        TraceLoggingBoolean(settings.enableWarningsElevatedApps, "EnableWarningsElevatedApps"),
        TraceLoggingWideString(settings.startupDisabledReason.c_str(), "StartupDisabledReason"),
        TraceLoggingWideString(enabledModules.c_str(), "ModulesEnabled"),
        TraceLoggingBoolean(settings.isRunElevated, "AlwaysRunElevated"),
        TraceLoggingBoolean(settings.downloadUpdatesAutomatically, "DownloadUpdatesAutomatically"),
        TraceLoggingBoolean(settings.includePrereleaseUpdates, "IncludePrereleaseUpdates"),
        TraceLoggingBoolean(settings.enableExperimentation, "EnableExperimentation"),
        TraceLoggingWideString(settings.theme.c_str(), "Theme"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::UpdateCheckCompleted(bool success, bool updateAvailable, const std::wstring& fromVersion, const std::wstring& toVersion)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "UpdateCheck_Completed",
        TraceLoggingBoolean(success, "Success"),
        TraceLoggingBoolean(updateAvailable, "UpdateAvailable"),
        TraceLoggingWideString(fromVersion.c_str(), "FromVersion"),
        TraceLoggingWideString(toVersion.c_str(), "ToVersion"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::UpdateDownloadCompleted(bool success, const std::wstring& version)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "UpdateDownload_Completed",
        TraceLoggingBoolean(success, "Success"),
        TraceLoggingWideString(version.c_str(), "Version"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::TrayIconLeftClick(bool quickAccessEnabled)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "TrayIcon_LeftClick",
        TraceLoggingBoolean(quickAccessEnabled, "QuickAccessEnabled"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::TrayIconDoubleClick(bool quickAccessEnabled)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "TrayIcon_DoubleClick",
        TraceLoggingBoolean(quickAccessEnabled, "QuickAccessEnabled"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::TrayIconRightClick(bool quickAccessEnabled)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "TrayIcon_RightClick",
        TraceLoggingBoolean(quickAccessEnabled, "QuickAccessEnabled"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

#define EventEnableAlwaysOnTopKey "AlwaysOnTop_EnableAlwaysOnTop"
#define EventPinWindowKey "AlwaysOnTop_PinWindow"
#define EventUnpinWindowKey "AlwaysOnTop_UnpinWindow"
#define EventEnabledKey "Enabled"

void Trace::AlwaysOnTop::Enable(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        EventEnableAlwaysOnTopKey,
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, EventEnabledKey));
}

void Trace::AlwaysOnTop::PinWindow() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        EventPinWindowKey,
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::AlwaysOnTop::UnpinWindow() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        EventUnpinWindowKey,
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

// Log if the user has AdvancedPaste enabled or disabled
void Trace::AdvancedPaste::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AdvancedPaste_EnableAdvancedPaste",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

// Log if the user has invoked AdvancedPaste
void Trace::AdvancedPaste::Invoked(std::wstring mode) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AdvancedPaste_InvokeAdvancedPaste",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingValue(mode.c_str(), "Mode"));
}

// Log if an error occurs in AdvancedPaste
void Trace::AdvancedPaste::Error(const DWORD errorCode, std::wstring errorMessage, std::wstring methodName) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AdvancedPaste_Error",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingValue(methodName.c_str(), "MethodName"),
        TraceLoggingValue(errorCode, "ErrorCode"),
        TraceLoggingValue(errorMessage.c_str(), "ErrorMessage"));
}

// Event to send settings telemetry.
void Trace::AdvancedPaste::SettingsTelemetry(const PowertoyModuleIface::Hotkey& pastePlainHotkey,
                              const PowertoyModuleIface::Hotkey& advancedPasteUIHotkey,
                              const PowertoyModuleIface::Hotkey& pasteMarkdownHotkey,
                              const PowertoyModuleIface::Hotkey& pasteJsonHotkey,
                              const bool is_advanced_ai_enabled,
                              const bool preview_custom_format_output,
                              const std::unordered_map<std::wstring, PowertoyModuleIface::Hotkey>& additionalActionsHotkeys) noexcept
{
    const auto getHotKeyStr = [](const PowertoyModuleIface::Hotkey& hotKey)
    {
        return std::wstring(hotKey.win ? L"Win + " : L"") +
               std::wstring(hotKey.ctrl ? L"Ctrl + " : L"") +
               std::wstring(hotKey.shift ? L"Shift + " : L"") +
               std::wstring(hotKey.alt ? L"Alt + " : L"") +
               std::wstring(L"VK ") + std::to_wstring(hotKey.key);
    };

    std::vector<std::wstring> hotkeyStrs;
    const auto getHotkeyCStr = [&](const PowertoyModuleIface::Hotkey& hotkey)
    {
        hotkeyStrs.push_back(getHotKeyStr(hotkey)); // Probably unnecessary, but offers protection against the macro TraceLoggingWideString expanding to something that would invalidate the pointer
        return hotkeyStrs.back().c_str();
    };

    const auto getAdditionalActionHotkeyCStr = [&](const std::wstring& name)
    {
        const auto it = additionalActionsHotkeys.find(name);
        return it != additionalActionsHotkeys.end() ? getHotkeyCStr(it->second) : L"";
    };

    TraceLoggingWriteWrapper(
        g_hProvider,
        "AdvancedPaste_Settings",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingWideString(getHotkeyCStr(pastePlainHotkey), "PastePlainHotkey"),
        TraceLoggingWideString(getHotkeyCStr(advancedPasteUIHotkey), "AdvancedPasteUIHotkey"),
        TraceLoggingWideString(getHotkeyCStr(pasteMarkdownHotkey), "PasteMarkdownHotkey"),
        TraceLoggingWideString(getHotkeyCStr(pasteJsonHotkey), "PasteJsonHotkey"),
        TraceLoggingBoolean(is_advanced_ai_enabled, "IsAdvancedAIEnabled"),
        TraceLoggingBoolean(preview_custom_format_output, "ShowCustomPreview"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"ImageToText"), "ImageToTextHotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"PasteAsTxtFile"), "PasteAsTxtFileHotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"PasteAsPngFile"), "PasteAsPngFileHotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"PasteAsJpgFile"), "PasteAsJpgFileHotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"PasteAsHtmlFile"), "PasteAsHtmlFileHotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"TranscodeToMp3"), "TranscodeToMp3Hotkey"),
        TraceLoggingWideString(getAdditionalActionHotkeyCStr(L"TranscodeToMp4"), "TranscodeToMp4Hotkey")
    );
}

void Trace::CropAndLock::ActivateReparent() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CropAndLock_ActivateReparent",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::CropAndLock::ActivateScreenshot() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CropAndLock_ActivateScreenshot",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::CropAndLock::ActivateThumbnail() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CropAndLock_ActivateThumbnail",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::CropAndLock::Enable(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CropAndLock_EnableCropAndLock",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::CropAndLock::SettingsTelemetry(PowertoyModuleIface::Hotkey& reparentHotkey, PowertoyModuleIface::Hotkey& thumbnailHotkey, PowertoyModuleIface::Hotkey& screenshotHotkey) noexcept
{
    std::wstring hotKeyStrReparent =
        std::wstring(reparentHotkey.win ? L"Win + " : L"") +
        std::wstring(reparentHotkey.ctrl ? L"Ctrl + " : L"") +
        std::wstring(reparentHotkey.shift ? L"Shift + " : L"") +
        std::wstring(reparentHotkey.alt ? L"Alt + " : L"") +
        std::wstring(L"VK ") + std::to_wstring(reparentHotkey.key);

    std::wstring hotKeyStrThumbnail =
        std::wstring(thumbnailHotkey.win ? L"Win + " : L"") +
        std::wstring(thumbnailHotkey.ctrl ? L"Ctrl + " : L"") +
        std::wstring(thumbnailHotkey.shift ? L"Shift + " : L"") +
        std::wstring(thumbnailHotkey.alt ? L"Alt + " : L"") +
        std::wstring(L"VK ") + std::to_wstring(thumbnailHotkey.key);

    std::wstring hotKeyStrScreenshot =
        std::wstring(screenshotHotkey.win ? L"Win + " : L"") +
        std::wstring(screenshotHotkey.ctrl ? L"Ctrl + " : L"") +
        std::wstring(screenshotHotkey.shift ? L"Shift + " : L"") +
        std::wstring(screenshotHotkey.alt ? L"Alt + " : L"") +
        std::wstring(L"VK ") + std::to_wstring(screenshotHotkey.key);

    TraceLoggingWriteWrapper(
        g_hProvider,
        "CropAndLock_Settings",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingWideString(hotKeyStrReparent.c_str(), "ReparentHotKey"),
        TraceLoggingWideString(hotKeyStrThumbnail.c_str(), "ThumbnailHotkey"),
        TraceLoggingWideString(hotKeyStrScreenshot.c_str(), "ScreenshotHotkey"));
}

void Trace::EnvironmentVariables::ActivateEnvironmentVariables() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "EnvironmentVariables_Activate",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::EnvironmentVariables::EnableEnvironmentVariables(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "EnvironmentVariables_EnableEnvironmentVariables",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::GrabAndMove::Enable(bool enabled) noexcept
{
    TraceLoggingWrite(
        g_hProvider,
        "GrabAndMove_EnableGrabAndMove",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::Hosts::ActivateEditor() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "HostsFileEditor_Activate",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::Hosts::EnableHostsFileEditor(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "HostsFileEditor_EnableHostsFileEditor",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::LightSwitch::Enable(bool enabled) noexcept
{
    TraceLoggingWrite(
        g_hProvider,
        "LightSwitch_EnableLightSwitch",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::LightSwitch::ShortcutInvoked() noexcept
{
    TraceLoggingWrite(
        g_hProvider,
        "LightSwitch_ShortcutInvoked",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MeasureTool::EnableMeasureTool(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MeasureTool_EnableMeasureTool",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::MouseWithoutBorders::Activate() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseWithoutBorders_Activate",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MouseWithoutBorders::AddFirewallRule() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseWithoutBorders_AddFirewallRule",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MouseWithoutBorders::Enable(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseWithoutBorders_EnableMouseWithoutBorders",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, EventEnabledKey));
}

void Trace::MouseWithoutBorders::ToggleServiceRegistration(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseWithoutBorders_ToggleServiceRegistration",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, EventEnabledKey));
}

void Trace::TextExtractor::EnablePowerOCR(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerOCR_EnablePowerOCR",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::Workspaces::Enable(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Workspaces_Enable",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::ZoomIt::EnableZoomIt(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "ZoomIt_EnableZoomIt",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::Awake::EnableAwake(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Awake_EnableAwake",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::CmdNotFound::EnableCmdNotFoundGpo(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CmdNotFound_EnableCmdNotFound",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::ColorPicker::EnableColorPicker(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "ColorPicker_EnableColorPicker",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

static std::wstring HotKeyToString(const PowerToysSettings::HotkeyObject& hotkey)
{
    return L"alt:" + std::to_wstring(hotkey.alt_pressed())
        + L", ctrl:" + std::to_wstring(hotkey.ctrl_pressed())
        + L", shift:" + std::to_wstring(hotkey.shift_pressed())
        + L", win:" + std::to_wstring(hotkey.win_pressed())
        + L", code:" + std::to_wstring(hotkey.get_code())
        + L", keyFromCode:" + hotkey.get_key();
}

void Trace::FancyZones::EnableFancyZones(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "FancyZones_EnableFancyZones",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::FancyZones::SettingsTelemetry(const Settings& settings) noexcept
{
    auto editorHotkeyStr = HotKeyToString(settings.editorHotkey);
    auto nextTabHotkeyStr = HotKeyToString(settings.nextTabHotkey);
    auto prevTabHotkeyStr = HotKeyToString(settings.prevTabHotkey);

    TraceLoggingWriteWrapper(
        g_hProvider,
        "FancyZones_Settings",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(settings.shiftDrag, "ShiftDrag"),
        TraceLoggingBoolean(settings.mouseSwitch, "MouseSwitch"),
        TraceLoggingBoolean(settings.mouseWheelLayoutSwitch, "MouseWheelLayoutSwitch"),
        TraceLoggingBoolean(settings.displayOrWorkAreaChange_moveWindows, "MoveWindowsOnDisplayChange"),
        TraceLoggingBoolean(settings.zoneSetChange_flashZones, "FlashZonesOnZoneSetChange"),
        TraceLoggingBoolean(settings.zoneSetChange_moveWindows, "MoveWindowsOnZoneSetChange"),
        TraceLoggingBoolean(settings.overrideSnapHotkeys, "OverrideSnapHotKeys"),
        TraceLoggingBoolean(settings.moveWindowAcrossMonitors, "MoveWindowAcrossMonitors"),
        TraceLoggingBoolean(settings.moveWindowsBasedOnPosition, "MoveWindowsBasedOnPosition"),
        TraceLoggingBoolean(settings.appLastZone_moveWindows, "MoveWindowsToLastZoneOnAppOpening"),
        TraceLoggingBoolean(settings.openWindowOnActiveMonitor, "OpenWindowOnActiveMonitor"),
        TraceLoggingBoolean(settings.restoreSize, "RestoreSize"),
        TraceLoggingBoolean(settings.quickLayoutSwitch, "QuickLayoutSwitch"),
        TraceLoggingBoolean(settings.flashZonesOnQuickSwitch, "FlashZonesOnQuickSwitch"),
        TraceLoggingBoolean(settings.use_cursorpos_editor_startupscreen, "UseCursorPosOnEditorStartup"),
        TraceLoggingBoolean(settings.showZonesOnAllMonitors, "ShowZonesOnAllMonitors"),
        TraceLoggingBoolean(settings.spanZonesAcrossMonitors, "SpanZonesAcrossMonitors"),
        TraceLoggingBoolean(settings.makeDraggedWindowTransparent, "MakeDraggedWindowTransparent"),
        TraceLoggingBoolean(settings.allowSnapChildWindows, "AllowSnapChildWindows"),
        TraceLoggingBoolean(settings.disableRoundCorners, "DisableRoundCornersOnSnapping"),
        TraceLoggingWideString(settings.zoneColor.c_str(), "ZoneColor"),
        TraceLoggingWideString(settings.zoneBorderColor.c_str(), "ZoneBorderColor"),
        TraceLoggingWideString(settings.zoneHighlightColor.c_str(), "ZoneHighlightColor"),
        TraceLoggingInt32(settings.zoneHighlightOpacity, "ZoneHighlightOpacity"),
        TraceLoggingInt32((int)settings.overlappingZonesAlgorithm, "OverlappingZonesAlgorithm"),
        TraceLoggingWideString(editorHotkeyStr.c_str(), "EditorHotkey"),
        TraceLoggingBoolean(settings.windowSwitching, "WindowSwitchingToggle"),
        TraceLoggingWideString(nextTabHotkeyStr.c_str(), "NextTabHotkey"),
        TraceLoggingWideString(prevTabHotkeyStr.c_str(), "PrevTabHotkey"),
        TraceLoggingInt32(static_cast<int>(settings.excludedAppsArray.size()), "ExcludedAppsCount"));
}

void Trace::KeyboardManager::EnableKeyboardManager(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "KeyboardManager_EnableKeyboardManager",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::KeyboardManager::LaunchEditor(const bool viaHotkey) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "KeyboardManager_LaunchEditor",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(viaHotkey, "ViaHotkey"));
}

void Trace::Peek::EnablePeek(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Peek_EnablePeek",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::Peek::PeekInvoked() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Peek_InvokePeek",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::Peek::SettingsTelemetry(PowertoyModuleIface::Hotkey& hotkey) noexcept
{
    std::wstring hotKeyStr =
        std::wstring(hotkey.win ? L"Win + " : L"") +
        std::wstring(hotkey.ctrl ? L"Ctrl + " : L"") +
        std::wstring(hotkey.shift ? L"Shift + " : L"") +
        std::wstring(hotkey.alt ? L"Alt + " : L"") +
        std::wstring(L"VK ") + std::to_wstring(hotkey.key);

    TraceLoggingWriteWrapper(
        g_hProvider,
        "Peek_Settings",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingWideString(hotKeyStr.c_str(), "HotKey"));
}

void Trace::Peek::SpaceModeEnabled(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "Peek_SpaceModeEnabled",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::QuickAccent::EnablePowerAccent(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerAccent_EnablePowerAccent",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::PowerDisplay::ActivatePowerDisplay() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerDisplay_Activate",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::PowerDisplay::EnablePowerDisplay(_In_ bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerDisplay_EnablePowerDisplay",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::ImageResizer::EnableImageResizer(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "ImageResizer_EnableImageResizer",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::PowerRename::EnablePowerRename(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerRename_EnablePowerRename",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::PowerRename::SettingsChanged(bool enabled, bool showIcon, bool extendedOnly, bool persistState, bool mruEnabled, unsigned int maxMruSize, bool useBoostLib, unsigned int flags) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerRename_SettingsChanged",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "IsEnabled"),
        TraceLoggingBoolean(showIcon, "ShowIconOnMenu"),
        TraceLoggingBoolean(extendedOnly, "ExtendedContextMenuOnly"),
        TraceLoggingBoolean(persistState, "PersistState"),
        TraceLoggingBoolean(mruEnabled, "IsMRUEnabled"),
        TraceLoggingUInt64(maxMruSize, "MaxMRUSize"),
        TraceLoggingBoolean(useBoostLib, "UseBoostLib"),
        TraceLoggingUInt64(flags, "Flags"));
}

void Trace::FileLocksmith::EnableFileLocksmith(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "FileLocksmith_EnableFileLocksmith",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::RegistryPreview::EnableRegistryPreview(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "RegistryPreview_EnableRegistryPreview",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::RegistryPreview::ActivateEditor() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "RegistryPreview_Activate",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::NewPlus::EventToggleOnOff(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "NewPlus_EventToggleOnOff",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::NewPlus::EventChangedTemplateLocation() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "NewPlus_ChangedTemplateLocation",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::EnabledPowerPreview(bool enabled)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_Enabled",
        TraceLoggingBoolean(enabled, "Enabled"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::PowerPreviewSettingsUpdated(LPCWSTR SettingsName, bool oldState, bool newState, bool globalState)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_TweakUISettings_SuccessfullyUpdatedSettings",
        TraceLoggingWideString(SettingsName, "Previewer_Settings_Name"),
        TraceLoggingBoolean(oldState, "Old_Settings_State"),
        TraceLoggingBoolean(newState, "New_Settings_State"),
        TraceLoggingBoolean(globalState, "Global_File_Explorer_Settings_State"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::PowerPreviewSettingsUpdateFailed(LPCWSTR SettingsName, bool oldState, bool newState, bool globalState)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_TweakUISettings_FailedUpdatingSettings",
        TraceLoggingWideString(SettingsName, "Previewer_Settings_Name"),
        TraceLoggingBoolean(oldState, "Old_Settings_State"),
        TraceLoggingBoolean(newState, "New_Settings_State"),
        TraceLoggingBoolean(globalState, "Global_File_Explorer_Settings_State"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::SetConfigInvalidJSON(const char* exceptionMessage)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_TweakUISettings_SetConfig__InvalidJSONGiven",
        TraceLoggingString(exceptionMessage, "ExceptionMessage"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::Destroyed()
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_TweakUISettings_Destroyed",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::FileExplorer::InitSetErrorLoadingFile(const char* exceptionMessage)
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "PowerPreview_TweakUISettings_InitSet__ErrorLoadingFile",
        TraceLoggingString(exceptionMessage, "ExceptionMessage"),
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingBoolean(TRUE, "UTCReplace_AppSessionGuid"),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::AutoHideCursor::Enable(bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AutoHideCursor_EnableAutoHideCursor",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::CursorWrap::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "CursorWrap_EnableCursorWrap",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::FindMyMouse::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "FindMyMouse_EnableFindMyMouse",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::FindMyMouse::MousePointerFocused(const int activationMethod) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "FindMyMouse_MousePointerFocused",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingInt32(activationMethod, "ActivationMethod"));
}

void Trace::MouseButtonLock::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseButtonLock_EnableMouseButtonLock",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::MouseHighlighter::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseHighlighter_EnableMouseHighlighter",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::MouseHighlighter::StartHighlightingSession() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseHighlighter_StartHighlightingSession",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MouseHighlighter::StartSpotlightSession() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseHighlighter_StartSpotlightSession",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MouseJump::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseJump_EnableJumpTool",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::MouseJump::InvokeJumpTool() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MouseJump_InvokeJumpTool",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::MousePointerCrosshairs::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MousePointerCrosshairs_EnableMousePointerCrosshairs",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::MousePointerCrosshairs::StartDrawingCrosshairs() noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "MousePointerCrosshairs_StartDrawingCrosshairs",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE));
}

void Trace::AltWindowCycle::Enable(const bool enabled) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AltWindowCycle_EnableAltWindowCycle",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(enabled, "Enabled"));
}

void Trace::AltWindowCycle::CycleWindow(const bool forward) noexcept
{
    TraceLoggingWriteWrapper(
        g_hProvider,
        "AltWindowCycle_CycleWindow",
        ProjectTelemetryPrivacyDataTag(ProjectTelemetryTag_ProductAndServicePerformance),
        TraceLoggingKeyword(PROJECT_KEYWORD_MEASURE),
        TraceLoggingBoolean(forward, "Forward"));
}
