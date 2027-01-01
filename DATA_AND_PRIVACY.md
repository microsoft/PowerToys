# PowerToys data & privacy

## Overview

PowerToys diagnostic data is completely optional for users and is off by default in v0.86 and beyond. Our team believes in transparency and trust. As PowerToys is open source, all of our diagnostic data events are in the codebase.

Additionally, this document aims to list each diagnostic data event individually and describe their purpose clearly.

For more information, please read the [Microsoft privacy statement](https://privacy.microsoft.com/privacystatement).

## What does PowerToys collect?

1. **Usage**: Understanding usage and frequency rates for utilities and settings helps us make decisions on where to focus our time and energy. This data also helps us better understand what and how to move well-loved features directly into Windows!
2. **Stability**: Monitoring bugs and system crashes, as well as analyzing GitHub issue reports, assists us in prioritizing the most urgent issues.
3. **Performance**: Assessing the performance of PowerToys features to load and execute gives us an understanding of what surfaces are causing slowdowns. This supports our commitment to providing you with tools that are both speedy and effective.

Managed diagnostic events include fixed metadata that identifies the product and classifies the event as client diagnostic data.
These values do not identify a user or device. Diagnostic data remains optional and off by default.

### Success story: Fixing FancyZones bugs with your help

FancyZones had numerous bug reports related to virtual desktop interactions. Initially, these were considered lower priority, since the assumption was that virtual desktops were not widely used, so we chose to focus on more urgent issues. However, the volume of bug reports suggested otherwise, prompting us to add additional diagnostics to see virtual desktop usage with FancyZones. We discovered that virtual desktop usage was much higher among FancyZones users. This new understanding led us to prioritize this class of bugs and get them fixed.

## Transparency and public sharing

As much as possible, we aim to share the results of diagnostic data publicly.

We hope this document provides clarity on why and how we collect diagnostic data to improve PowerToys for our users. If you have any questions or concerns, please feel free to reach out to us.

Thank you for using PowerToys!

## List of diagnostic data events

> [!NOTE]
> We're in the process of updating this section with more events and their descriptions. We aim to keep this list current by adding any new diagnostic data events as they become available.
>
> If you want to find diagnostic data events in the source code, these two links will be good starting points based on the source code's language:

- [C# events](https://github.com/search?q=repo%3Amicrosoft/PowerToys%20EventBase&type=code)
- [C++ events](https://github.com/search?q=repo%3Amicrosoft%2FPowerToys+ProjectTelemetryPrivacyDataTag&type=code)

### General

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.DebugEvent | Logs debugging information for diagnostics and troubleshooting. |
| Microsoft.PowerToys.GeneralSettingsChanged | Logs changes made to general settings within PowerToys. |
| Microsoft.PowerToys.Install_Fail | Triggered when the PowerToys installation process encounters an error and fails to complete. |
| Microsoft.PowerToys.PowerToys_ModuleLaunchedFromSettings | Logs when a module editor is launched from the Settings UI or Quick Access panel, including which module was launched. |
| Microsoft.PowerToys.Repair_Cancel | Triggered when a PowerToys repair operation is cancelled by the user before completion. |
| Microsoft.PowerToys.Repair_Fail | Triggered when the PowerToys repair operation fails to complete successfully due to an error. |
| Microsoft.PowerToys.Runner_Launch | Indicates when the PowerToys Runner is launched. |
| Microsoft.PowerToys.Runner_ModuleStateSnapshot | Logs all known modules' resolved enabled states once at startup, when diagnostic data is enabled. Includes PowerToys `Version`, `SchemaVersion` (1), and `ModuleStates` (a JSON object keyed by built-in module identifiers with `true`/`false` values). Startup resolution reflects saved preferences, native/OS defaults for missing preferences, and policy overrides. Does not reflect runtime module load or initialization failures, intentional invocation, or successful child-process launch, and does not include user-defined settings keys or configuration contents. |
| Microsoft.PowerToys.ScoobeStartedEvent | Triggered when SCOOBE (Secondary Out-of-box experience) starts. |
| Microsoft.PowerToys.Settings_CLICommand | Triggered when the Settings CLI is invoked, logging only a fixed command category and success status. Module names, settings values, and other arguments are not collected. |
| Microsoft.PowerToys.SettingsBootEvent | Triggered when PowerToys settings are initialized at startup. |
| Microsoft.PowerToys.SettingsEnabledEvent | Indicates that the PowerToys settings have been enabled. |
| Microsoft.PowerToys.ShortcutConflictControlClickedEvent | Triggered when a user clicks on the Shortcut Conflict Control button in the PowerToys Settings UI Dashboard. |
| Microsoft.PowerToys.ShortcutConflictDetectedEvent | Triggered when keyboard shortcut conflicts are detected in the PowerToys Settings UI Dashboard. |
| Microsoft.PowerToys.ShortcutConflictResolvedEvent | Triggered when a keyboard shortcut conflict is resolved in the PowerToys Settings UI. |
| Microsoft.PowerToys.TrayFlyoutActivatedEvent | Indicates when the tray flyout menu is activated. |
| Microsoft.PowerToys.TrayFlyoutModuleRunEvent | Logs when a utility from the tray flyout menu is run. |
| Microsoft.PowerToys.UnInstall_Cancel | Triggered when the PowerToys uninstallation process is cancelled by the user before completion. |
| Microsoft.PowerToys.UnInstall_Fail | Triggered when the PowerToys uninstallation process fails to complete successfully due to an error. |
| Microsoft.PowerToys.Uninstall_Success | Logs when PowerToys is successfully uninstalled (who would do such a thing!). |
| Microsoft.PowerToys.UpdateCheck_Completed | Logs when an auto-update check completes, including success status, whether an update is available, and version information. |
| Microsoft.PowerToys.UpdateDownload_Completed | Logs when an update download completes, including success status and version. |

### OOBE (Out-of-box experience)

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.OobeModuleRunEvent | Triggered when a user clicks to run or launch a PowerToys module directly from the OOBE (out-of-box experience) interface. |
| Microsoft.PowerToys.OobeSectionEvent | Occurs when OOBE is shown to the user. |
| Microsoft.PowerToys.OobeSettingsEvent | Triggers when a Settings page is opened from an OOBE page. |
| Microsoft.PowerToys.OobeStartedEvent | Indicates when the out-of-box experience has been initiated. |
| Microsoft.PowerToys.OobeVariantAssignmentEvent | This event logs A/B testing assignments for experimental features, helping track which users are in control or alternate groups for feature experiments. |

### Advanced Paste

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.AdvancedPaste_EnableAdvancedPaste | Triggered when Advanced Paste is enabled. |
| Microsoft.PowerToys.AdvancedPaste_Error | Occurs when an error is encountered during the Advanced Paste process. |
| Microsoft.PowerToys.AdvancedPaste_InvokeAdvancedPaste | Activated when Advanced Paste is called by the user. |
| Microsoft.PowerToys.AdvancedPaste_Settings | Triggered when settings for Advanced Paste are accessed or modified. |
| Microsoft.PowerToys.AdvancedPasteClipboardItemClicked | Occurs when a clipboard item is selected from the Advanced Paste menu. |
| Microsoft.PowerToys.AdvancedPasteClipboardItemDeletedEvent | Triggered when an item is removed from the Advanced Paste clipboard history. |
| Microsoft.PowerToys.AdvancedPaste_CLICommand | Triggered when an Advanced Paste CLI command is executed, logging only the bounded command name and success status. |
| Microsoft.PowerToys.AdvancedPasteCustomActionErrorEvent | Records provider, model, and status details when a custom action fails. |
| Microsoft.PowerToys.AdvancedPasteCustomFormatOutputThumbUpDownEvent | Triggered when a user gives feedback on a custom format output (thumb up/down). |
| Microsoft.PowerToys.AdvancedPasteEndpointUsageEvent | Logs the AI provider, model, and processing duration for each endpoint call. |
| Microsoft.PowerToys.AdvancedPasteFormatClickedEvent | Occurs when a specific paste format is clicked in the Advanced Paste menu. |
| Microsoft.PowerToys.AdvancedPasteGenerateCustomErrorEvent | Triggered when an error occurs while generating a custom paste format. |
| Microsoft.PowerToys.AdvancedPasteGenerateCustomFormatEvent | Occurs when a custom paste format is successfully generated. |
| Microsoft.PowerToys.AdvancedPasteInAppKeyboardShortcutEvent | Triggered when a keyboard shortcut is used within the Advanced Paste interface. |
| Microsoft.PowerToys.AdvancedPasteSemanticKernelErrorEvent | Occurs when the Semantic Kernel workflow encounters an error. |
| Microsoft.PowerToys.AdvancedPasteSemanticKernelFormatEvent | Triggered when Advanced Paste leverages the Semantic Kernel. |

### Always on Top

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.AlwaysOnTop_EnableAlwaysOnTop | Triggered when Always on Top is enabled. |
| Microsoft.PowerToys.AlwaysOnTop_PinWindow | Occurs when a window is pinned to stay on top of other windows. |
| Microsoft.PowerToys.AlwaysOnTop_UnpinWindow | Triggered when a pinned window is unpinned, allowing it to be behind other windows. |

### CursorHide

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.AutoHideCursor_EnableAutoHideCursor | Records whether CursorHide is enabled or disabled (`Enabled` boolean) to understand utility usage. Does not include keystrokes, typed text, or cursor positions. |

### Awake

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.Awake_EnableAwake | Triggered when Awake is enabled. |
| Microsoft.PowerToys.AwakeExpirableKeepAwakeEvent | Occurs when the system is kept awake for a temporary, expirable duration. |
| Microsoft.PowerToys.AwakeIndefinitelyKeepAwakeEvent | Triggered when the system is set to stay awake indefinitely. |
| Microsoft.PowerToys.AwakeNoKeepAwakeEvent | Occurs when Awake is turned off, allowing the computer to enter sleep mode. |
| Microsoft.PowerToys.AwakeTimedKeepAwakeEvent | Triggered when the system is kept awake for a specified time duration. |
| Microsoft.PowerToys.Awake_CLICommand | Triggered when an Awake CLI command is executed, logging the command name and success status. |

### Color Picker

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.ColorPicker_EnableColorPicker | Triggered when Color Picker is enabled. |
| Microsoft.PowerToys.ColorPicker_Session | Occurs during a Color Picker usage session. |
| Microsoft.PowerToys.ColorPicker_Settings | Triggered when the settings for the Color Picker are accessed or modified. |

### Command Not Found

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.CmdNotFound_EnableCmdNotFound | Triggered when Command Not Found is enabled or disabled. |
| Microsoft.PowerToys.CmdNotFoundInstallEvent | Triggered when a Command Not Found is installed. |
| Microsoft.PowerToys.CmdNotFoundUninstallEvent | Triggered when Command Not Found is uninstalled after being previously installed. |

### Command Palette

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.CmdPal_BeginInvoke | Triggered when the Command Palette is launched by the user. |
| Microsoft.PowerToys.CmdPal_ColdLaunch | Occurs when Command Palette starts for the first time (cold start). |
| Microsoft.PowerToys.CmdPal_DockConfiguration | Tracks dock configuration at startup including whether the dock is enabled, dock side (top, bottom, left, or right), and the list of extension commands pinned to the start, center, and end sections of the dock. |
| Microsoft.PowerToys.CmdPal_ExtensionInvoked | Tracks command and page invocations by provider ID, with command details, success status, and execution time. Commands from the current installed-app catalog use `AllApps` when no provider is known. Other unattributed commands use `unknown`. |
| Microsoft.PowerToys.CmdPal_GenericLogEvent | Records only the event name when Run reports an unrecognized event. |
| Microsoft.PowerToys.CmdPal_Heartbeat | Records process health and performance metrics when built-in extensions load, external extensions load, and every 30 minutes. Includes the trigger, process uptime, loaded extension count, working set size, private memory size, and managed heap size. |
| Microsoft.PowerToys.CmdPal_OpenPage | Triggered when a page is opened within the Command Palette, tracking navigation depth. |
| Microsoft.PowerToys.CmdPal_OpenUri | For a URI opened from Run history, records whether it uses HTTP or HTTPS and whether the launch succeeded. The URI field stays empty. |
| Microsoft.PowerToys.CmdPal_ReactivateInstance | Triggered when an existing Command Palette instance is reactivated. |
| Microsoft.PowerToys.CmdPal_RunCommand | Records `Source` (`RunPage`, `Fallback`, `History`, `PathSuggestion`, or `Unspecified`), `RunAs` (`Normal`, `Administrator`, or `OtherUser`), and whether the launch succeeded (`Success`). For compatibility, `Command` stays empty and `AsAdmin` is true only for `Administrator`. |
| Microsoft.PowerToys.CmdPal_RunQuery | Records the result count and duration of a Run query. The query field stays empty. The Run extension does not currently emit this event. |
| Microsoft.PowerToys.CmdPal_Run_BuildItemsForDirectory | Counts the files and folders returned for a directory. |
| Microsoft.PowerToys.CmdPal_Run_BuildListPathResolution | Records whether the input started with a tilde, whether parsing completed, whether the path identified a file, the result code, and elapsed time. |
| Microsoft.PowerToys.CmdPal_Run_CreatePathItemsFiltered | Counts the suggestions that match the current filter. |
| Microsoft.PowerToys.CmdPal_Run_LoadHistory | Records how many history entries Run tried to load, how many it loaded, and the elapsed time. |
| Microsoft.PowerToys.CmdPal_Run_LoadHistoryItem | Records the result type, whether the item is a URI, timeout status, parsing result code, and parsing and total load times. |
| Microsoft.PowerToys.CmdPal_SessionDuration | Logs session metrics from launch to dismissal including duration, commands executed, pages visited, search queries, navigation depth, and errors. |
| Microsoft.PowerToys.CmdPalDismissedOnEsc | Occurs when the Command Palette is dismissed by pressing the Escape key. |
| Microsoft.PowerToys.CmdPalDismissedOnLostFocus | Triggered when the Command Palette is dismissed due to losing focus. |
| Microsoft.PowerToys.CmdPalHotkeySummoned | Logs when the Command Palette is summoned via hotkey, distinguishing between global and context-specific hotkeys. |
| Microsoft.PowerToys.CmdPalInvokeResult | Records the result type of a Command Palette invocation. |
| Microsoft.PowerToys.CmdPalProcessStarted | Triggered when the Command Palette process is started. |
| Microsoft.PowerToys.CmdPal_SearchResults | Triggered when a search is triggered on the main list, including query length, result count, and duration. |
| Microsoft.PowerToys.CmdPal_SearchResultSelected | Triggered when a search result is selected, including query length, selection index, and result tier. |

### Crop and lock

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.CropAndLock_ActivateReparent | Triggered when the cropping interface is activated for reparenting the cropped content. |
| Microsoft.PowerToys.CropAndLock_ActivateScreenshot | Triggered when the screenshot mode is activated in Crop and Lock. |
| Microsoft.PowerToys.CropAndLock_ActivateThumbnail | Occurs when the thumbnail view for cropped content is activated. |
| Microsoft.PowerToys.CropAndLock_CreateReparentWindow | Triggered when a reparent window is created in Crop and Lock mode. |
| Microsoft.PowerToys.CropAndLock_CreateScreenshotWindow | Triggered when a screenshot window is created in Crop and Lock mode. |
| Microsoft.PowerToys.CropAndLock_CreateThumbnailWindow | Triggered when a thumbnail window is created in Crop and Lock mode. |
| Microsoft.PowerToys.CropAndLock_EnableCropAndLock | Triggered when Crop and Lock is enabled. |
| Microsoft.PowerToys.CropAndLock_Settings | Occurs when settings related to Crop and Lock are modified. |

### Cursor Wrap

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.CursorWrap_EnableCursorWrap | Triggered when Cursor Wrap is enabled or disabled. |

### Environment Variables

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.EnvironmentVariables_Activate | Triggered when Environment Variables is launched. |
| Microsoft.PowerToys.EnvironmentVariables_EnableEnvironmentVariables | Occurs when Environment Variables is enabled. |
| Microsoft.PowerToys.EnvironmentVariablesOpenedEvent | Triggered when the Environment Variables interface is opened. |
| Microsoft.PowerToys.EnvironmentVariablesProfileEnabledEvent | Occurs when an environment variable profile is enabled. |
| Microsoft.PowerToys.EnvironmentVariablesVariableChangedEvent | Triggered when an environment variable is added, modified, or deleted. |

### FancyZones

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.FancyZones_CLICommand | Triggered when a FancyZones CLI command is executed, logging the command name and success status. |
| Microsoft.PowerToys.FancyZones_CycleActiveZoneSet | Triggered when the active zone set is cycled through. |
| Microsoft.PowerToys.FancyZones_EditorLaunch | Occurs when the FancyZones editor is launched. |
| Microsoft.PowerToys.FancyZones_EnableFancyZones | Occurs when FancyZones is enabled. |
| Microsoft.PowerToys.FancyZones_Error | Triggered when an error occurs within the FancyZones module. This event logs critical errors to help diagnose and troubleshoot issues with FancyZones functionality, such as failures to set up Windows hooks or other system-level operations required for window management. |
| Microsoft.PowerToys.FancyZones_KeyboardSnapWindowToZone | Triggered when a window is snapped to a zone using the keyboard. |
| Microsoft.PowerToys.FancyZones_MoveOrResizeEnded | Occurs when a window move or resize action has completed. |
| Microsoft.PowerToys.FancyZones_MoveOrResizeStarted | Triggered when a window move or resize action is initiated. |
| Microsoft.PowerToys.FancyZones_OnKeyDown | Triggered when a key is pressed down while interacting with zones. |
| Microsoft.PowerToys.FancyZones_QuickLayoutSwitch | Occurs when a quick switch between zone layouts is performed. |
| Microsoft.PowerToys.FancyZones_Settings | Triggered when FancyZones settings are accessed or modified. |
| Microsoft.PowerToys.FancyZones_SnapNewWindowIntoZone | Triggered when a new window is snapped into a zone. |
| Microsoft.PowerToys.FancyZones_VirtualDesktopChanged | Occurs when the virtual desktop changes, affecting zone layout. |
| Microsoft.PowerToys.FancyZones_ZoneSettingsChanged | Triggered when the settings for specific zones are altered. |
| Microsoft.PowerToys.FancyZones_ZoneWindowKeyUp | Occurs when a key is released while interacting with zones. |
| Microsoft.PowerToys.FancyZonesEditorStartEvent | Triggered when the FancyZones Editor application starts. This logs the initialization of the editor UI, which is used to create and configure custom zone layouts. |
| Microsoft.PowerToys.FancyZonesEditorStartFinishEvent | Triggered when the FancyZones Editor has completed loading and is ready for user interaction. |

### File Locksmith

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.FileLocksmith_EnableFileLocksmith | Triggered when File Locksmith is enabled. |
| Microsoft.PowerToys.FileLocksmith_Invoked | Occurs when File Locksmith is invoked. |
| Microsoft.PowerToys.FileLocksmith_InvokedRet | Triggered when File Locksmith invocation returns a result. |
| Microsoft.PowerToys.FileLocksmith_QueryContextMenuError | Occurs when there is an error querying the context menu for File Locksmith. |
| Microsoft.PowerToys.FileLocksmith_ServicingWindowInitialization | Records the HRESULT result of initializing the servicing window for the packaged File Locksmith context-menu surrogate. |
| Microsoft.PowerToys.FileLocksmith_CLICommand | Triggered when a File Locksmith CLI command is executed, logging the operation mode (query, kill, query-wait, query-json, help, version, or unknown) and success status. |

### FileExplorerAddOns

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.BgcodeFileHandlerLoaded | Triggered when a Binary G-code file handler is loaded. |
| Microsoft.PowerToys.BgcodeFilePreviewed | Occurs when a Binary G-code file is previewed in File Explorer. |
| Microsoft.PowerToys.BgcodeFilePreviewError | Triggered when there is an error previewing a Binary G-code file. |
| Microsoft.PowerToys.GcodeFileHandlerLoaded | Triggered when a G-code file handler is loaded. |
| Microsoft.PowerToys.GcodeFilePreviewed | Occurs when a G-code file is previewed in File Explorer. |
| Microsoft.PowerToys.GcodeFilePreviewError | Triggered when there is an error previewing a G-code file. |
| Microsoft.PowerToys.MarkdownFileHandlerLoaded | Occurs when a Markdown file handler is loaded. |
| Microsoft.PowerToys.MarkdownFilePreviewed | Triggered when a Markdown file is previewed in File Explorer. |
| Microsoft.PowerToys.MarkdownFilePreviewError | Triggered when there is an error previewing a Markdown file in File Explorer. |
| Microsoft.PowerToys.PdfFileHandlerLoaded | Occurs when a PDF file handler is loaded. |
| Microsoft.PowerToys.PdfFilePreviewed | Triggered when a PDF file is previewed in File Explorer. |
| Microsoft.PowerToys.PdfFilePreviewError | Triggered when there is an error previewing a PDF file in File Explorer. |
| Microsoft.PowerToys.PowerPreview_Enabled | Occurs when preview is enabled. |
| Microsoft.PowerToys.PowerPreview_TweakUISettings_Destroyed | Triggered when the Tweak UI settings for Power Preview are destroyed. |
| Microsoft.PowerToys.PowerPreview_TweakUISettings_FailedUpdatingSettings | Occurs when updating Tweak UI settings fails. |
| Microsoft.PowerToys.PowerPreview_TweakUISettings_InitSet__ErrorLoadingFile | Triggered when there is an error loading a file during Tweak UI settings initialization. |
| Microsoft.PowerToys.PowerPreview_TweakUISettings_SetConfig__InvalidJSONGiven | Triggered when invalid JSON is provided to the Power Preview settings configuration. |
| Microsoft.PowerToys.PowerPreview_TweakUISettings_SuccessfullyUpdatedSettings | Occurs when the Tweak UI settings for Power Preview are successfully updated. |
| Microsoft.PowerToys.QoiFilePreviewed | Triggered when a QOI file is previewed in File Explorer. |
| Microsoft.PowerToys.QoiFilePreviewError | Triggered when there is an error previewing a QOI (Quite OK Image) file in File Explorer. |
| Microsoft.PowerToys.SvgFileHandlerLoaded | Occurs when an SVG file handler is loaded. |
| Microsoft.PowerToys.SvgFilePreviewed | Triggered when an SVG file is previewed in File Explorer. |
| Microsoft.PowerToys.SvgFilePreviewError | Occurs when there is an error previewing an SVG file. |

### Find My Mouse

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.FindMyMouse_EnableFindMyMouse | Triggered when Find My Mouse is enabled. |
| Microsoft.PowerToys.FindMyMouse_MousePointerFocused | Occurs when the mouse pointer is focused using Find My Mouse, including the activation method (double-tap left/right Ctrl, shake mouse, or shortcut). |

### Grab And Move

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.GrabAndMove_EnableGrabAndMove | Triggered when Grab And Move is enabled or disabled. |
| Microsoft.PowerToys.GrabAndMove_ShortcutUse | Logs an attempt to move or resize a window via the Alt+Drag shortcut, including whether it succeeded, the action type (move or resize), and the reason (e.g., started, blocked by game mode). |

### Hosts File Editor

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.HostEditorStartEvent | Triggered when the Hosts File Editor application starts. This logs the initialization of the Hosts File Editor UI with a timestamp. |
| Microsoft.PowerToys.HostEditorStartFinishEvent | Triggered when the Hosts File Editor has completed loading and is ready for user interaction. |
| Microsoft.PowerToys.HostsFileEditor_Activate | Triggered when Hosts File Editor is activated. |
| Microsoft.PowerToys.HostsFileEditor_EnableHostsFileEditor | Occurs when Hosts File Editor is enabled. |
| Microsoft.PowerToys.HostsFileEditorOpenedEvent | Fires when Hosts File Editor is opened. |

### Image Resizer

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.ImageResizer_EnableImageResizer | Triggered when Image Resizer is enabled. |
| Microsoft.PowerToys.ImageResizer_Invoked | Occurs when Image Resizer is invoked by the user. |
| Microsoft.PowerToys.ImageResizer_InvokedRet | Fires when the Image Resizer operation is completed and returns a result. |
| Microsoft.PowerToys.ImageResizer_QueryContextMenuError | Triggered when there is an error querying the context menu for Image Resizer. |
| Microsoft.PowerToys.ImageResizer_ServicingWindowInitialization | Records the HRESULT result of initializing the servicing window for the packaged Image Resizer context-menu surrogate. |
| Microsoft.PowerToys.ImageResizer_CLICommand | Triggered when an Image Resizer CLI command is executed, logging the command name and success status. |

### Keyboard Manager

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.KeyboardManager_AppSpecificShortcutRemapConfigurationLoaded | Indicates that the application-specific shortcut remap configuration has been successfully loaded. |
| Microsoft.PowerToys.KeyboardManager_AppSpecificShortcutRemapCount | Logs the number of application-specific shortcut remaps configured by the user. |
| Microsoft.PowerToys.KeyboardManager_AppSpecificShortcutToKeyRemapInvoked | Logs each instance when an application-specific shortcut-to-key remap is used. |
| Microsoft.PowerToys.KeyboardManager_AppSpecificShortcutToShortcutRemapInvoked | Logs each instance when an application-specific shortcut-to-shortcut remap is used. |
| Microsoft.PowerToys.KeyboardManager_DailyAppSpecificShortcutToKeyRemapInvoked | Logs the daily count of application-specific shortcut-to-key remaps executed by the user. |
| Microsoft.PowerToys.KeyboardManager_DailyAppSpecificShortcutToShortcutRemapInvoked | Logs the daily count of application-specific shortcut-to-shortcut remaps executed by the user. |
| Microsoft.PowerToys.KeyboardManager_DailyKeyToKeyRemapInvoked | Logs the daily count of key-to-key remaps used by the user. |
| Microsoft.PowerToys.KeyboardManager_DailyKeyToShortcutRemapInvoked | Logs the daily count of key-to-shortcut remaps used by the user. |
| Microsoft.PowerToys.KeyboardManager_DailyShortcutToKeyRemapInvoked | Logs the daily count of shortcut-to-key remaps used by the user. |
| Microsoft.PowerToys.KeyboardManager_DailyShortcutToShortcutRemapInvoked | Logs the daily count of shortcut-to-shortcut remaps used by the user. |
| Microsoft.PowerToys.KeyboardManager_EnableKeyboardManager | Indicates that the Keyboard Manager has been enabled in PowerToys settings. |
| Microsoft.PowerToys.KeyboardManager_Error | Triggered when an error occurs in Keyboard Manager. This logs the error code, error message, and the method name where the error occurred. |
| Microsoft.PowerToys.KeyboardManager_ErrorSendingKeyAndShortcutRemapLoadedConfiguration | Triggered when there is an error sending remapping configuration telemetry. This occurs when Keyboard Manager fails to report the loaded key and shortcut remap configurations. |
| Microsoft.PowerToys.KeyboardManager_KeyRemapConfigurationLoaded | Indicates that the key remap configuration has been successfully loaded. |
| Microsoft.PowerToys.KeyboardManager_KeyRemapCount | Logs the number of individual key remaps configured by the user. |
| Microsoft.PowerToys.KeyboardManager_KeyToKeyRemapInvoked | Logs each instance of a key-to-key remap being used. |
| Microsoft.PowerToys.KeyboardManager_KeyToShortcutRemapInvoked | Logs each instance of a key-to-shortcut remap being used. |
| Microsoft.PowerToys.KeyboardManager_LaunchEditor | Logs when the Keyboard Manager editor is launched, including whether it was opened via hotkey or through settings. |
| Microsoft.PowerToys.KeyboardManager_OSLevelShortcutRemapCount | Logs the total number of OS-level shortcut remaps configured by the user. |
| Microsoft.PowerToys.KeyboardManager_OSLevelShortcutToKeyRemapInvoked | Logs each instance of an OS-level shortcut-to-key remap being used. |
| Microsoft.PowerToys.KeyboardManager_OSLevelShortcutToShortcutRemapInvoked | Logs each instance of an OS-level shortcut-to-shortcut remap being used. |
| Microsoft.PowerToys.KeyboardManager_ShortcutRemapConfigurationLoaded | Indicates that the shortcut remap configuration has been successfully loaded. |

### Light Switch

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.LightSwitch_CLICommand | Triggered when the Light Switch CLI is invoked, logging only a fixed command category and success status based on the final exit code. Raw arguments, schedule values, and file paths are not collected. |
| Microsoft.PowerToys.LightSwitch_EnableLightSwitch | Triggered when Light Switch is enabled or disabled. |
| Microsoft.PowerToys.LightSwitch_ScheduleModeToggled | Occurs when a new schedule mode is selected for Light Switch. |
| Microsoft.PowerToys.LightSwitch_ShortcutInvoked | Occurs when the shortcut for Light Switch is invoked. |
| Microsoft.PowerToys.LightSwitch_ThemeTargetChanged | Occurs when the options for targeting the system or apps is updated. |

### Mouse Button Lock

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MouseButtonLock_EnableMouseButtonLock | Triggered when Mouse Button Lock is enabled or disabled. |

### Mouse Highlighter

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MouseHighlighter_EnableMouseHighlighter | Triggered when Mouse Highlighter is enabled. |
| Microsoft.PowerToys.MouseHighlighter_StartHighlightingSession | Occurs when a new highlighting session is started. |
| Microsoft.PowerToys.MouseHighlighter_StartSpotlightSession | Triggered when a spotlight session is started in Mouse Highlighter. This occurs when the user activates the spotlight mode. |

### Mouse Jump

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MouseJump_EnableJumpTool | Triggered when Mouse Jump is enabled. |
| Microsoft.PowerToys.MouseJump_InvokeJumpTool | Occurs when Mouse Jump is invoked. |
| Microsoft.PowerToys.MouseJumpShowEvent | Triggered when the Mouse Jump display is shown. |
| Microsoft.PowerToys.MouseJumpTeleportCursorEvent | Occurs when the cursor is teleported to a new location. |

### Mouse Pointer Crosshairs

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MousePointerCrosshairs_EnableMousePointerCrosshairs | Triggered when Mouse Pointer Crosshairs is enabled. |
| Microsoft.PowerToys.MousePointerCrosshairs_StartDrawingCrosshairs | Occurs when the crosshairs are drawn around the mouse pointer. |

### Mouse Without Borders

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MouseWithoutBorders_Activate | Triggered when Mouse Without Borders is activated. |
| Microsoft.PowerToys.MouseWithoutBorders_AddFirewallRule | Occurs when a firewall rule is added for Mouse Without Borders. |
| Microsoft.PowerToys.MouseWithoutBorders_EnableMouseWithoutBorders | Triggered when Mouse Without Borders is enabled. |
| Microsoft.PowerToys.MouseWithoutBorders_ToggleServiceRegistration | Occurs when the service registration for Mouse Without Borders is toggled. |
| Microsoft.PowerToys.MouseWithoutBordersClipboardFileTransferEvent | Triggered during a clipboard file transfer between computers. |
| Microsoft.PowerToys.MouseWithoutBordersDragAndDropEvent | Occurs during a drag-and-drop operation between computers. |
| Microsoft.PowerToys.MouseWithoutBordersMultipleModeEvent | Triggered when multiple modes are enabled in Mouse Without Borders. |
| Microsoft.PowerToys.MouseWithoutBordersOldUIOpenedEvent | Occurs when the old user interface for Mouse Without Borders is opened. |
| Microsoft.PowerToys.MouseWithoutBordersOldUIQuitEvent | Triggered when the old user interface for Mouse Without Borders is closed. |
| Microsoft.PowerToys.MouseWithoutBordersOldUIReconfigureEvent | Occurs when the old user interface for Mouse Without Borders is reconfigured. |
| Microsoft.PowerToys.MouseWithoutBordersStartedEvent | Triggered when Mouse Without Borders is started. |

### New+

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.NewPlus_ChangedTemplateLocation | Triggered when the template folder location is changed. |
| Microsoft.PowerToys.NewPlus_EventCopyTemplate | Triggered when an item from New+ is created (copied to the current directory). |
| Microsoft.PowerToys.NewPlus_EventCopyTemplateResult | Logs the success of item creation (copying). |
| Microsoft.PowerToys.NewPlus_EventOpenTemplates | Triggered when the templates folder is opened. |
| Microsoft.PowerToys.NewPlus_EventShowTemplateItems | Triggered when the New+ context menu flyout is displayed. |
| Microsoft.PowerToys.NewPlus_EventToggleOnOff | Triggered when New+ is enabled or disabled. |
| Microsoft.PowerToys.NewPlus_ServicingWindowInitialization | Records the HRESULT result of initializing the servicing window for the packaged New+ context-menu surrogate. |

### Peek

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.Peek_Closed | Triggered when Peek is closed. |
| Microsoft.PowerToys.Peek_EnablePeek | Occurs when Peek is enabled. |
| Microsoft.PowerToys.Peek_Error | Triggered when an error occurs for Peek. |
| Microsoft.PowerToys.Peek_InvokePeek | Occurs when Peek is invoked. |
| Microsoft.PowerToys.Peek_Opened | Triggered when a Peek window is opened. |
| Microsoft.PowerToys.Peek_OpenWith | Occurs when an item is opened with Peek. |
| Microsoft.PowerToys.Peek_Settings | Triggered when the settings for Peek are modified. |
| Microsoft.PowerToys.Peek_SpaceModeEnabled | Triggered when the Space key activation mode is enabled or disabled in Peek. |

### Power Display

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.PowerDisplay_CLICommand | Triggered when the PowerDisplay CLI is invoked, logging only a fixed command category and success status based on the final exit code. Raw arguments, monitor IDs, profile values, and file paths are not collected. |
| Microsoft.PowerToys.PowerDisplay_EnablePowerDisplay | Triggered when Power Display is enabled or disabled. |
| Microsoft.PowerToys.PowerDisplay_Activate | Triggered when Power Display is activated via hotkey or tray toggle. |
| Microsoft.PowerToys.PowerDisplay_Start | Triggered when the Power Display application process starts. |
| Microsoft.PowerToys.PowerDisplay_Settings | Periodic snapshot of Power Display settings, including whether the hotkey and tray icon are enabled, the number of detected monitors, and the number of saved profiles. |

### PowerRename

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.PowerRename_EnablePowerRename | Triggered when PowerRename is enabled. |
| Microsoft.PowerToys.PowerRename_Invoked | Occurs when PowerRename is invoked. |
| Microsoft.PowerToys.PowerRename_InvokedRet | Triggered when the invocation of PowerRename returns a result. |
| Microsoft.PowerToys.PowerRename_RenameOperation | Triggered during the rename operation within PowerRename. |
| Microsoft.PowerToys.PowerRename_ServicingWindowInitialization | Records the HRESULT result of initializing the servicing window for the packaged PowerRename context-menu surrogate. |
| Microsoft.PowerToys.PowerRename_SettingsChanged | Occurs when the settings for PowerRename are changed. |
| Microsoft.PowerToys.PowerRename_UIShownRet | Triggered when the PowerRename user interface is shown. |

### PowerToys Run

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.LauncherBootEvent | Triggered when PowerToys Run is initialized on boot. |
| Microsoft.PowerToys.LauncherColdStateHotkeyEvent | Occurs when the hotkey is pressed in the cold state (not yet initialized). |
| Microsoft.PowerToys.LauncherFirstDeleteEvent | Triggered when the first deletion action is performed in PowerToys Run. |
| Microsoft.PowerToys.LauncherHideEvent | Occurs when PowerToys Run is hidden. |
| Microsoft.PowerToys.LauncherQueryEvent | Triggered when a query is made in PowerToys Run. |
| Microsoft.PowerToys.LauncherResultActionEvent | Occurs when an action is taken on a result in PowerToys Run. |
| Microsoft.PowerToys.LauncherShowEvent | Triggered when PowerToys Run is shown. |
| Microsoft.PowerToys.LauncherWarmStateHotkeyEvent | Occurs when the hotkey is pressed in the warm state (initialized). |
| Microsoft.PowerToys.RunPluginsSettingsEvent | Triggered when the settings for PowerToys Run plugins are accessed or modified. |

### Quick Accent

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.PowerAccent_EnablePowerAccent | Triggered when Quick Accent is enabled. |
| Microsoft.PowerToys.PowerAccentShowAccentMenuEvent | Occurs when the accent menu is displayed. |

### Registry Preview

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.RegistryPreview_Activate | Triggered when Registry Preview is activated. |
| Microsoft.PowerToys.RegistryPreview_EnableRegistryPreview | Occurs when Registry Preview is enabled. |
| Microsoft.PowerToys.RegistryPreviewEditorStartEvent | Triggered when the Registry Preview application starts. This logs the initialization of the Registry Preview UI with a timestamp. |
| Microsoft.PowerToys.RegistryPreviewEditorStartFinishEvent | Triggered when the Registry Preview application has completed loading and is ready for user interaction. |

### Screen Ruler

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.MeasureTool_BoundsToolActivated | Triggered when Screen Ruler's Bounds tool is activated. |
| Microsoft.PowerToys.MeasureTool_EnableMeasureTool | Occurs when Screen Ruler is enabled. |
| Microsoft.PowerToys.MeasureTool_MeasureToolActivated | Triggered when Screen Ruler's Measure tool is activated. |

### Shortcut Guide

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.ShortcutGuide_GuideSession | Logs a Shortcut Guide session including duration and how it was closed. |
| Microsoft.PowerToys.ShortcutGuide_Settings | Indicates a change in the settings related to the Shortcut Guide. |

### Text Extractor

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.PowerOCR_EnablePowerOCR | Triggered when the Text Extractor (OCR) feature is enabled. |
| Microsoft.PowerToys.PowerOCRCancelledEvent | Occurs when the text extraction process is cancelled. |
| Microsoft.PowerToys.PowerOCRCaptureEvent | Occurs when the user has created a capture for text extraction. |
| Microsoft.PowerToys.PowerOCRInvokedEvent | Triggered when Text Extractor is invoked. |

### Workspaces

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.Workspaces_CLICommand | Triggered once per Workspaces CLI invocation when optional diagnostics are enabled. Records only a fixed command category (list, launch, help, version, none, or unknown) and success status. Workspace names and IDs, application paths, arguments, and error text are not collected. |
| Microsoft.PowerToys.Workspaces_CreateEvent | Triggered when a new workspace is created. |
| Microsoft.PowerToys.Workspaces_DeleteEvent | Triggered when a workspace is deleted. |
| Microsoft.PowerToys.Workspaces_EditEvent | Triggered when a workspace is edited or modified. |
| Microsoft.PowerToys.Workspaces_Enable | Indicates that Workspaces is enabled. |
| Microsoft.PowerToys.Workspaces_LaunchEvent | Triggered when a workspace is launched. |
| Microsoft.PowerToys.WorkspacesEditorStartEvent | Triggered when the Workspaces Editor application starts. This logs the initialization of the Workspaces Editor UI with a timestamp. |
| Microsoft.PowerToys.WorkspacesEditorStartFinishEvent | Triggered when the Workspaces Editor has completed loading and is ready for user interaction. |

### ZoomIt

| Event Name | Description |
| --- | --- |
| Microsoft.PowerToys.ZoomIt_ActivateBreak | Triggered when the Break mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateDemoType | Triggered when the DemoType mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateDraw | Triggered when the Draw mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateLiveZoom | Triggered when the Live Zoom mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateRecord | Triggered when the Record mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateSnip | Triggered when the Snip mode is entered. |
| Microsoft.PowerToys.ZoomIt_ActivateZoom | Triggered when the Zoom mode is entered. |
| Microsoft.PowerToys.ZoomIt_EnableZoomIt | Triggered when ZoomIt is enabled/disabled. |
| Microsoft.PowerToys.ZoomIt_Started | Triggered when the ZoomIt process starts. |

<!-- back up of table

| Event Name | Description |
| --- | --- |
| x | x |
| x | x |
| x | x |

-->
