#pragma once

#include <common/Telemetry/TraceBase.h>
#include <interface/powertoy_module_interface.h>

struct GeneralSettings;
struct Settings;

class Trace : public telemetry::TraceBase
{
public:
    static void EventLaunch(const std::wstring& versionNumber, bool isProcessElevated);
    static void SettingsChanged(const GeneralSettings& settings);

    // Auto-update telemetry
    static void UpdateCheckCompleted(bool success, bool updateAvailable, const std::wstring& fromVersion, const std::wstring& toVersion);
    static void UpdateDownloadCompleted(bool success, const std::wstring& version);

    // Tray icon interaction telemetry
    static void TrayIconLeftClick(bool quickAccessEnabled);
    static void TrayIconDoubleClick(bool quickAccessEnabled);
    static void TrayIconRightClick(bool quickAccessEnabled);
    class AlwaysOnTop : public telemetry::TraceBase
    {
    public:
        static void Enable(bool enabled) noexcept;
        static void PinWindow() noexcept;
        static void UnpinWindow() noexcept;
    };

    class AdvancedPaste : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void Invoked(std::wstring mode) noexcept;
        static void Error(const DWORD errorCode, std::wstring errorMessage, std::wstring methodName) noexcept;
        static void SettingsTelemetry(const PowertoyModuleIface::Hotkey& pastePlainHotkey,
                              const PowertoyModuleIface::Hotkey& advancedPasteUIHotkey,
                              const PowertoyModuleIface::Hotkey& pasteMarkdownHotkey,
                              const PowertoyModuleIface::Hotkey& pasteJsonHotkey,
                              const bool is_advanced_ai_enabled,
                              const bool preview_custom_format_output,
                              const std::unordered_map<std::wstring, PowertoyModuleIface::Hotkey>& additionalActionsHotkeys) noexcept;
    };

    class CropAndLock
    {
    public:
        static void ActivateReparent() noexcept;
        static void ActivateScreenshot() noexcept;
        static void ActivateThumbnail() noexcept;
        static void Enable(bool enabled) noexcept;
        static void SettingsTelemetry(PowertoyModuleIface::Hotkey& reparentHotkey, PowertoyModuleIface::Hotkey& thumbnailHotkey, PowertoyModuleIface::Hotkey& screenshotHotkey) noexcept;
    };

    class EnvironmentVariables
    {
    public:
        static void ActivateEnvironmentVariables() noexcept;
        static void EnableEnvironmentVariables(const bool enabled) noexcept;
    };

    class GrabAndMove
    {
    public:
        static void Enable(bool enabled) noexcept;
    };

    class Hosts
    {
    public:
        static void ActivateEditor() noexcept;
        static void EnableHostsFileEditor(const bool enabled) noexcept;
    };

    class LightSwitch
    {
    public:
        static void Enable(bool enabled) noexcept;
        static void ShortcutInvoked() noexcept;
    };

    class MeasureTool
    {
    public:
        static void EnableMeasureTool(const bool enabled) noexcept;
    };

    class MouseWithoutBorders
    {
    public:
        static void Activate() noexcept;
        static void AddFirewallRule() noexcept;
        static void Enable(bool enabled) noexcept;
        static void ToggleServiceRegistration(bool enabled) noexcept;
    };

    class TextExtractor
    {
    public:
        static void EnablePowerOCR(const bool enabled) noexcept;
    };

    class Workspaces
    {
    public:
        static void Enable(bool enabled) noexcept;
    };

    class ZoomIt
    {
    public:
        static void EnableZoomIt(const bool enabled) noexcept;
    };

    class Awake
    {
    public:
        static void EnableAwake(const bool enabled) noexcept;
    };

    class CmdNotFound
    {
    public:
        static void EnableCmdNotFoundGpo(const bool enabled) noexcept;
    };

    class ColorPicker
    {
    public:
        static void EnableColorPicker(const bool enabled) noexcept;
    };

    class FancyZones
    {
    public:
        static void EnableFancyZones(bool enabled) noexcept;
        static void SettingsTelemetry(const Settings& settings) noexcept;
    };

    class KeyboardManager
    {
    public:
        static void EnableKeyboardManager(const bool enabled) noexcept;
        static void LaunchEditor(const bool viaHotkey) noexcept;
    };

    class Peek
    {
    public:
        static void EnablePeek(const bool enabled) noexcept;
        static void PeekInvoked() noexcept;
        static void SettingsTelemetry(PowertoyModuleIface::Hotkey& hotkey) noexcept;
        static void SpaceModeEnabled(bool enabled) noexcept;
    };

    class QuickAccent
    {
    public:
        static void EnablePowerAccent(const bool enabled) noexcept;
    };

    class PowerDisplay
    {
    public:
        static void ActivatePowerDisplay() noexcept;
        static void EnablePowerDisplay(_In_ bool enabled) noexcept;
    };

    class ImageResizer : public telemetry::TraceBase
    {
    public:
        static void EnableImageResizer(bool enabled) noexcept;
    };

    class PowerRename : public telemetry::TraceBase
    {
    public:
        static void EnablePowerRename(bool enabled) noexcept;
        static void SettingsChanged(bool enabled, bool showIcon, bool extendedOnly, bool persistState, bool mruEnabled, unsigned int maxMruSize, bool useBoostLib, unsigned int flags) noexcept;
    };

    class FileLocksmith : public telemetry::TraceBase
    {
    public:
        static void EnableFileLocksmith(bool enabled) noexcept;
    };

    class RegistryPreview : public telemetry::TraceBase
    {
    public:
        static void EnableRegistryPreview(bool enabled) noexcept;
        static void ActivateEditor() noexcept;
    };

    class NewPlus : public telemetry::TraceBase
    {
    public:
        static void EventToggleOnOff(const bool enabled) noexcept;
        static void EventChangedTemplateLocation() noexcept;
    };

    class FileExplorer : public telemetry::TraceBase
    {
    public:
        static void EnabledPowerPreview(bool enabled);
        static void PowerPreviewSettingsUpdated(LPCWSTR SettingsName, bool oldState, bool newState, bool globalState);
        static void PowerPreviewSettingsUpdateFailed(LPCWSTR SettingsName, bool oldState, bool newState, bool globalState);
        static void SetConfigInvalidJSON(const char* exceptionMessage);
        static void Destroyed();
        static void InitSetErrorLoadingFile(const char* exceptionMessage);
    };

    class AutoHideCursor : public telemetry::TraceBase
    {
    public:
        static void Enable(bool enabled) noexcept;
    };

    class CursorWrap : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
    };

    class FindMyMouse : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void MousePointerFocused(const int activationMethod) noexcept;
    };

    class MouseButtonLock : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
    };

    class MouseHighlighter : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void StartHighlightingSession() noexcept;
        static void StartSpotlightSession() noexcept;
    };

    class MouseJump : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void InvokeJumpTool() noexcept;
    };

    class MousePointerCrosshairs : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void StartDrawingCrosshairs() noexcept;
    };

    class AltWindowCycle : public telemetry::TraceBase
    {
    public:
        static void Enable(const bool enabled) noexcept;
        static void CycleWindow(const bool forward) noexcept;
    };
};
