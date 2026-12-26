# Light Switch - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / key | `Light Switch`; parent enabled key `enabled.LightSwitch`; module key `LightSwitch` |
| Source | `src\modules\LightSwitch\` (`LightSwitchModuleInterface`, `LightSwitchService`, `LightSwitchLib`, `LightSwitch.Cli`), `src\settings-ui\Settings.UI\SettingsXAML\Views\LightSwitchPage.xaml*`, `src\settings-ui\Settings.UI\ViewModels\LightSwitchViewModel.cs` |
| Runtime | Resident native worker `LightSwitchService\PowerToys.LightSwitchService.exe` launched with `--pid <RunnerPID>` by `PowerToys.LightSwitchModuleInterface.dll` inside `PowerToys.exe`; CLI client `PowerToys.LightSwitch.Cli.exe` and `bin\PowerToys.LightSwitch.CLI.exe` |
| Lifecycle class | `Resident` — one `PowerToys.LightSwitchService.exe` process runs while `enabled.LightSwitch=true` (even when `scheduleMode="Off"`) and exits when disabled. Default shipped enabled state is `false` |
| Settings UI | WinUI 3 `PowerToys.Settings.exe`; navigation item `LightSwitchNavItem` under `SystemToolsNavItem` |
| Configuration & logs | `%LOCALAPPDATA%\Microsoft\PowerToys\LightSwitch\settings.json`; parent `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json`; logs under `%LOCALAPPDATA%\Microsoft\PowerToys\LightSwitch\ModuleInterface\Logs\v<version>\log_<yyyy-MM-dd>.log` and `...\LightSwitch\Service\Logs\v<version>\log_<yyyy-MM-dd>.log` |
| Windows state touched | `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` values `SystemUsesLightTheme`, `AppsUseLightTheme`, and `ColorPrevalence` (reset to `0` whenever Light Switch sets System theme to light), plus `WM_SETTINGCHANGE` (`"ImmersiveColorSet"`), `WM_THEMECHANGED`, and `WM_DWMCOLORIZATIONCOLORCHANGED` broadcasts; reads `HKCU\...\CloudStore\...\windows.data.bluelightreduction.bluelightreductionstate` (`Data`) for Follow Night Light |
| Default shortcut | `Win+Ctrl+Shift+D` (`properties.toggle-theme-hotkey.value`); read live configured binding from `LightSwitch\settings.json` or `Shortcut_LightSwitch` before testing |
| Shared events & IPC | Toggle event `LightSwitch.Toggle` (`Local\PowerToys-LightSwitch-ToggleEvent-d8dc2f29-8c94-4ca1-8c5f-3e2b1e3c4f5a`, created by `LightSwitchInterface` constructor and kept open while module DLL is loaded); outbound PowerDisplay notifications `LightSwitch.Light` and `LightSwitch.Dark`; CLI connects over a user-scoped named pipe hosted by `PowerToys.LightSwitchService.exe` |

Use the [Light Switch release checklist](../release-checklist/light-switch.md) for scenario expectations and acceptance criteria.

## Entry paths

Complete [pre-flight](../guides/pre-flight.md) and capture [baselines](#fixtures-and-restoration) before navigating or changing settings. Select the route that matches the assertion under test.

| Intent | Route / destination | What it establishes |
|---|---|---|
| Configure module & enablement | Select `LightSwitchNavItem` under `SystemToolsNavItem` in the preserved main Settings window (`Toggle_LightSwitch`, mode, times, location, offsets, targets, PowerDisplay bindings) | Settings UI bindings, IPC persistence, and `PowerToys.LightSwitchService.exe` lifecycle |
| Physical hotkey toggle | Focus an owned non-elevated foreground window (`New-PtNotepadFixture`) and send the configured chord via `Send-PtChord` | Runner hotkey registration, `LightSwitchInterface::on_hotkey`, toggle semaphore, and service theme application |
| Quick Access toggle | Open PowerToys Quick Access tray flyout (`PowerToys.QuickAccess.exe`) or Settings Dashboard Quick Access section and invoke the `Light Switch` item | Quick Access visibility gating and `LightSwitch.Toggle` event path |
| Named event downstream toggle | Signal `Invoke-PtSharedEvent -Name 'LightSwitch.Toggle'` while Light Switch is enabled | ModuleInterface toggle listener and service theme toggle (bypasses physical keyboard hooks; never substitutes for a physical-shortcut claim) |
| Command-line interface | Invoke installed `PowerToys.LightSwitch.Cli.exe` or `bin\PowerToys.LightSwitch.CLI.exe` (`status`, `light`, `dark`, `toggle`, `schedule enable [--mode ...]`, `schedule disable`, `--json`, `--help`, `--version`) | CLI argument parsing, named-pipe RPC, `manualOverride` observation, and service synchronization |
| External theme override | Write a Windows Personalize theme value externally (matching Windows Settings) and broadcast `WM_SETTINGCHANGE` (`"ImmersiveColorSet"`), then wait for the service's next minute tick | Service external-change detection and `manualOverride` activation |

## UI state-transition map

Settings and CLI/Quick Access surfaces can coexist. Landmarks identify surface readiness only; confirm persisted values, service status, and Windows registry state independently.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Any Settings page | Select `LightSwitchNavItem` (expand `SystemToolsNavItem` first if collapsed) | Settings / Light Switch page | `Toggle_LightSwitch` present; `LightSwitchNavItem` selected |
| Settings / disabled | Toggle `Toggle_LightSwitch` On (GPO not disabling) | Settings / enabled | `ModeSelection_LightSwitch` enabled; one `PowerToys.LightSwitchService.exe` process running |
| Settings / enabled | Toggle `Toggle_LightSwitch` Off | Settings / disabled | `ModeSelection_LightSwitch` disabled; zero `PowerToys.LightSwitchService.exe` processes |
| Settings / enabled | Select `Off` in `ModeSelection_LightSwitch` | Schedule / Off | `Scheduling is turned off.` InfoBar visible; `Timeline_LightSwitch` absent |
| Settings / enabled | Select `Fixed hours` in `ModeSelection_LightSwitch` | Schedule / Fixed hours | `DarkTimePicker`, `LightTimePicker`, and `Timeline_LightSwitch` visible |
| Settings / enabled | Select `Sunset to sunrise` with coordinates `0.0, 0.0` | Schedule / Sunset (location missing) | `SetLocationButton_LightSwitch`, `SunriseOffset_LightSwitch`, `SunsetOffset_LightSwitch`, and `Location required` InfoBar visible; `Timeline_LightSwitch` absent |
| Settings / enabled | Select `Sunset to sunrise` with valid non-zero coordinates | Schedule / Sunset (location set) | `SetLocationButton_LightSwitch`, offset spinners, and `Timeline_LightSwitch` visible; `Location required` InfoBar absent |
| Settings / enabled | Select `Follow Night Light` in `ModeSelection_LightSwitch` | Schedule / Follow Night Light | `Personalize your Night Light settings.` hyperlink visible; `Timeline_LightSwitch` absent |
| Schedule / Fixed hours | Invoke inner `Button` inside `DarkTimePicker` or `LightTimePicker` | TimePicker flyout open | Popup window owned by `PowerToys.Settings.exe` containing `HourLoopingSelector`, `MinuteLoopingSelector`, and `AcceptButton` |
| TimePicker flyout open | Invoke `AcceptButton` | Schedule / Fixed hours | `MinuteLoopingSelector` absent from UIA (Settings `PopupHost` can stay `Visible=True`); `darkTime` or `lightTime` updates |
| Schedule / Sunset (any) | Invoke `SetLocationButton_LightSwitch` | Location dialog open | `Select a location` `ContentDialog` with `LatitudeBox_LightSwitch`, `LongitudeBox_LightSwitch`, `SyncLocationButton_LightSwitch`, disabled `PrimaryButton` (`Save`), and enabled `SecondaryButton` (`Cancel`); no OS location consent prompt yet |
| Location dialog open | Enter valid non-zero latitude & longitude or complete `Detect location` | Location dialog valid | `SunriseText_LightSwitch` and `SunsetText_LightSwitch` populated; `PrimaryButton` (`Save`) enabled |
| Location dialog valid | Invoke `PrimaryButton` (`Save`) | Schedule / Sunset (location set) | Dialog closed; `Timeline_LightSwitch` visible and `Location required` InfoBar absent |
| Location dialog open | Invoke `SecondaryButton` (`Cancel`) or navigate to another Settings page | Settings / target page | Dialog closed cleanly without Settings crash; saved coordinates unchanged |
| Settings / enabled | Toggle `PowerDisplay` disabled in PowerDisplay settings (or initially disabled) | PowerDisplay warning visible | `Enable PowerDisplay module...` InfoBar and `Open PowerDisplay settings` link visible; `DarkModeProfileCheckBox` and `LightModeProfileCheckBox` disabled |

## Control locator and interaction index

The first column gives the English label as a human reading aid; re-resolve selectors after mode switches, dialog transitions, or navigation. `x:Uid` values and JSON property keys are not AutomationIds.

**Main Settings window (`PowerToys.Settings.exe`, Light Switch page).** Require a visible, non-minimized preserved Settings window selected on `LightSwitchNavItem`.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Light Switch navigation item | Settings nav rail > `ListItem` `AutomationId=LightSwitchNavItem` (expand `ListItem` `AutomationId=SystemToolsNavItem` via `ExpandCollapsePattern.Expand()` only if `LightSwitchNavItem` is absent) | Call `SelectionItemPattern.Select()` and wait for `(Read-PtSettingsUiState $hwnd).PageAutomationId -ceq 'LightSwitchNavItem'` and `Toggle_LightSwitch` readiness. |
| Enable Light Switch toggle | Light Switch page > `Button` `AutomationId=Toggle_LightSwitch` | Drive through `Get-PtModuleLifecycleSnapshot` / `Set-PtModuleEnabled` (`Model='Resident'`, `ProcessName='PowerToys.LightSwitchService'`). Commits immediately via Settings IPC and starts/stops the service. |
| Theme toggle shortcut | Light Switch page > `Group` `AutomationId=Shortcut_LightSwitch` > `Button` `AutomationId=EditButton` | Use [shortcut recorder helpers](../guides/shortcut-recorder.md) (`Get-PtShortcutSnapshot` with `-PageAutomationId LightSwitchNavItem`, `-PropertyPath @('properties','toggle-theme-hotkey','value')`, `-WithinAutomationId Shortcut_LightSwitch`, and `Set-PtShortcutBinding`). Avoid OS-reserved chords such as `Win+*L*` (`0x4C`), which the adapter rejects; use a non-reserved chord such as `Win+Ctrl+Shift+K` (`0x4B`). |
| Schedule mode selector | Enabled Light Switch page > `ComboBox` `AutomationId=ModeSelection_LightSwitch` | Use `Select-PtComboBoxItem -Hwnd $hwnd -AutomationId ModeSelection_LightSwitch -ItemName <caption or localized item>`. Items map to `Off`, `Fixed hours`, `Sunset to sunrise`, and `Follow Night Light`. Switching to `Fixed hours` resets `lightTime=360` and `darkTime=1080` in the ViewModel before saving. |
| Turn on / Turn off dark mode time pickers | Fixed hours mode > `Group` `AutomationId=DarkTimePicker` or `LightTimePicker` > unique descendant `Button` | Focus Settings, invoke the descendant `Button`, locate the Settings-owned popup window containing `MinuteLoopingSelector` / `HourLoopingSelector`, adjust via `SelectionItemPattern` or keyboard navigation while popup has foreground, then invoke `Button` `AutomationId=AcceptButton` and verify `MinuteLoopingSelector` is gone from UIA (do not wait for `PopupHost` `Visible=False`). |
| Set Location button | Sunset to sunrise mode > `Button` `AutomationId=SetLocationButton_LightSwitch` | Invoke to open the `Select a location` `ContentDialog`. Must not trigger Windows location consent until `SyncLocationButton_LightSwitch` is invoked. |
| Sunrise / Sunset offset spinners | Sunset to sunrise mode > `Spinner` `AutomationId=SunriseOffset_LightSwitch` / `SunsetOffset_LightSwitch` | Set via `winapp ui set-value <id> "<int>" -w $hwnd` (RangeValuePattern) or focus + edit + move focus to commit. Dynamic `Minimum`/`Maximum` bounds prevent crossing `00:00`/`23:59` or overlapping adjusted sunrise/sunset. |
| Timeline chart | Fixed hours or Sunset to sunrise (valid location) > `Custom` `AutomationId=Timeline_LightSwitch` | Read-only display control; poll `Resolve-PtUiElement -Hwnd $hwnd -AutomationId Timeline_LightSwitch -ControlType Custom` for non-empty `Current.HelpText`. |
| Personalize Night Light link | Follow Night Light mode > `Hyperlink` localized `Personalize your Night Light settings.` | Invoke opens `ms-settings:nightlight` via `StartProcessHelper.Start`; close any owned Windows Settings window afterward if opened for testing. |
| Apply dark mode to System / Apps | Enabled Light Switch page > `CheckBox` `AutomationId=ChangeSystemCheckbox_LightSwitch` / `ChangeAppsCheckbox_LightSwitch` | Check `ToggleState` (`On`/`Off`) before invoking; commits immediately via Settings IPC. Wait for service debounced settings reload (~3–4 s) before asserting downstream hotkey behavior. |
| PowerDisplay profile bindings | Enabled Light Switch page > `CheckBox` `AutomationId=DarkModeProfileCheckBox` / `LightModeProfileCheckBox`, and adjacent `ComboBox` labeled by each checkbox (`Name='Dark mode profile'` / `'Light mode profile'`) | Controls are enabled only when PowerDisplay is enabled and profile loading has finished; when PowerDisplay is disabled, inspect the warning InfoBar and `Hyperlink` (`Open PowerDisplay settings`). |

**`Select a location` dialog (`ContentDialog` inside `PowerToys.Settings.exe`).** Opened by invoking `SetLocationButton_LightSwitch`.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Latitude / Longitude fields | `Window` `Name='Select a location'` > `Spinner` `AutomationId=LatitudeBox_LightSwitch` / `LongitudeBox_LightSwitch` | Use `winapp ui set-value` with decimal/integer degrees (`[-90, 90]` and `[-180, 180]`, not both `0`). Valid non-zero values populate sun preview texts and enable `PrimaryButton`. |
| Detect location button | Location dialog > `Button` `AutomationId=SyncLocationButton_LightSwitch` | Requires Settings foreground for Windows consent prompts; runs `Geolocator.RequestAccessAsync()` with a 10 s timeout. When Windows pops up the `PickerHost.exe` consent prompt (`"Let Windows and apps access your location?"`, `Button1=Yes`, `Button0=No`), decline via `Button0` on unauthorized hosts rather than changing machine/user location privacy settings. |
| Sunrise / Sunset preview texts | Location dialog > `Text` `AutomationId=SunriseText_LightSwitch` / `SunsetText_LightSwitch` | Read-only preview values formatted in the current culture; become visible once valid coordinates are calculated. |
| Save / Cancel buttons | Location dialog > `Button` `AutomationId=PrimaryButton` (`Save`) / `SecondaryButton` (`Cancel`) | `PrimaryButton` starts disabled (`IsEnabled=False`) on dialog open, enables on valid coordinates/detection, saves `latitude`/`longitude`/`lightTime`/`darkTime`, and closes the dialog. `SecondaryButton` discards edits and closes without mutating settings. |

**Command-line interface (`PowerToys.LightSwitch.Cli.exe` and `bin\PowerToys.LightSwitch.CLI.exe`).** Resolved relative to the running `PowerToys.exe` install directory.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| CLI executable | Non-UI process target: `<RunnerDir>\PowerToys.LightSwitch.Cli.exe` (and `<RunnerDir>\bin\PowerToys.LightSwitch.CLI.exe`) | Invoke directly with explicit argument arrays (`status`, `light`, `dark`, `toggle`, `schedule enable --mode <fixed-hours\|sunset-to-sunrise\|follow-night-light>`, `schedule disable`, `--json`, `--help`, `-h`, `-?`, `--version`). `--help`/`--version` run locally without contacting the service; all control commands require `PowerToys.LightSwitchService.exe`. |

**Quick Access surface (Settings Dashboard Quick Access or `PowerToys.QuickAccess.exe`).** Only present when Light Switch is enabled.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Light Switch Quick Access button | Settings `DashboardNavItem` > Quick Access section (`QuickAccessItemsControl`) > `ControlType=Button` with `ClassName=Button` and `Name='Light Switch'` (or open `PowerToys.QuickAccess.exe` flyout) | Filter explicitly on `ClassName=Button` (do not match Dashboard's `SettingsCard` or `ToggleSwitch` controls, which also have `ControlType=Button` and `Name='Light Switch'` even when disabled). Confirm presence when `enabled.LightSwitch=true` and absence when `false`; invoking signals `LightSwitch.Toggle`. |

## How to observe the results

- **Persisted Light Switch settings (`%LOCALAPPDATA%\Microsoft\PowerToys\LightSwitch\settings.json`):** Read with `Read-PtSharedFileText`. Every property under `properties` uses a `.value` wrapper (`changeSystem`, `changeApps`, `lightTime`, `darkTime`, `sunrise_offset`, `sunset_offset`, `latitude`, `longitude`, `scheduleMode`, `toggle-theme-hotkey`, `enableDarkModeProfile`, `enableLightModeProfile`, `darkModeProfileId`, `lightModeProfileId`). Note `latitude` and `longitude` are strings; `lightTime` and `darkTime` are integer minutes after midnight (`0..1439`).
- **Windows theme state (authoritative runtime outcome):** Read `SystemUsesLightTheme`, `AppsUseLightTheme`, and `ColorPrevalence` (`REG_DWORD`, `1` = light, `0` = dark) under `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`. A successful Settings toggle, shortcut press, or CLI call does not establish theme application until the target DWORD(s) match the expected value. Allow up to 30–60 s on theme writes because `SendMessageTimeoutW(HWND_BROADCAST, ...)` waits up to 5 s per hung top-level window.
- **Service live state and `manualOverride`:** Run `<RunnerDir>\PowerToys.LightSwitch.Cli.exe status --json`. The JSON envelope returns `success`, `state.systemTheme` (`light`/`dark`/`unknown`), `state.appsTheme`, `state.changeSystem`, `state.changeApps`, `state.scheduleMode`, and `state.manualOverride` (`true`/`false`). Prefer this over log scraping for manual-override checks because per-tick skip logs were removed in PR #43572; note that `ToggleTheme()` (`OnManualOverrideLocked`) toggles `manualOverride` even when `scheduleMode="Off"` (unlike `SetTheme()`), and switching to an active schedule resets `manualOverride` on reload.
- **Service log markers (`*.log`):** Read the latest `.log` file under `%LOCALAPPDATA%\Microsoft\PowerToys\LightSwitch\Service\Logs\v<version>\log_<yyyy-MM-dd>.log` (extension `.log`, not `.txt`) via `Read-PtSharedFileBytes` from a pre-action byte offset. Confirmed markers: `[LightSwitchSettings] Settings file stabilized, notifying worker.`, `[LightSwitchStateManager] External theme change detected.`, `[LightSwitchService] Toggle failed: ...`, `[LightSwitchStateManager] Notifying PowerDisplay about theme change (isLight: true|false)`, and `[LightSwitchStateManager] Theme event signaled to PowerDisplay: Local\PowerToysLightSwitch-...`.
- **Timeline chart:** Read `Current.HelpText` on `Timeline_LightSwitch` (`ControlType=Custom`): `Start=<hh:mm:ss>;End=<hh:mm:ss>;Sunrise=<hh:mm:ss or empty>;Sunset=<hh:mm:ss or empty>`. Confirm `Start`/`End` match effective minutes (`lightTime + sunrise_offset`, `darkTime + sunset_offset` modulo 1440 in `SunsetToSunrise` mode, or raw `lightTime`/`darkTime` in `FixedHours`) separately from `Sunrise`/`Sunset` base markers.
- **Night Light state:** Read `HKCU\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate` value `Data` (`REG_BINARY`, length >= 25); Night Light is active iff `Data[23] == 0x10 && Data[24] == 0x00` (`ThemeHelper.cpp::ReadNightLightState`).
- **Debounced settings reload:** `LightSwitchSettings::InitFileWatcher` waits ~3 seconds after file edits before signaling the worker thread (`Settings file stabilized, notifying worker.`). Wait for this log line or poll CLI `status --json` before testing downstream service reactions to Settings edits.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| `LightSwitchNavItem` not found when navigating Settings | Check whether `SystemToolsNavItem` is collapsed (`ExpandCollapseState=Collapsed`); expand it only when `LightSwitchNavItem` is absent, then select via `SelectionItemPattern.Select()` rather than raw `winapp ui invoke`. | Calling `invoke SystemToolsNavItem` unconditionally collapses an already-expanded group and hides `LightSwitchNavItem`; that is a driver error, not a product defect. |
| `Timeline_LightSwitch` `HelpText` reads empty immediately after switching mode | Poll `Resolve-PtUiElement -Hwnd $hwnd -AutomationId Timeline_LightSwitch -ControlType Custom` for up to 5–8 s, and verify `SunsetToSunrise` has valid non-zero coordinates (`latitude != "0.0"` or `longitude != "0.0"`). | Empty `HelpText` at `0.0, 0.0` in `SunsetToSunrise` is expected (`TimelineCard` is collapsed and `LocationWarningBar` is shown). |
| `Detect location` shows `Location services unavailable...`, opens a Windows location consent dialog, or times out | Check foreground for `PickerHost.exe` (`"Let Windows and apps access your location?"`, `Button0=No`, `Button1=Yes`) and inspect `HKLM`/`HKCU` `SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location` plus `lfsvc` without altering machine policy. Decline `Button0` if unapproved consent appears so Settings regains foreground cleanly. | Machine-denied (`HKLM` `Value=Deny`), unapproved OS consent, or missing geolocation provider is an external environment limitation (`BLK-ENV`), not a product FAIL; confirm no premature prompt appeared on dialog open and that manual coordinates still work. |
| Dashboard Quick Access search matches `Light Switch` even when disabled | Inspect matched elements' `ClassName`: Dashboard's Modules list exposes `SettingsCard` and `ToggleSwitch` with `ControlType=Button` and `Name='Light Switch'`. Filter to `ClassName=Button` (the `FlyoutMenuButton` under `QuickAccessItemsControl`). | Matching `SettingsCard` or `ToggleSwitch` is an unscoped locator bug, not a Quick Access visibility defect. |
| Service log probe returns empty text during external-override or PowerDisplay checks | Verify the log reader searches `*.log` (not `*.txt`) under `%LOCALAPPDATA%\Microsoft\PowerToys\LightSwitch\Service\Logs\v<version>\`. | An empty excerpt from the wrong file extension is an observer error; cross-check `PowerToys.LightSwitch.Cli.exe status --json` and the `.log` file directly. |
| TimePicker flyout close wait times out after `AcceptButton` | Check that `MinuteLoopingSelector` is absent from UIA rather than waiting for the `PopupHost` native window to become invisible (`PopupHost` can stay `Visible=True`). | Persistent `PopupHost` visibility is standard WinUI popup host reuse, not a stuck flyout. |
| Re-enabling PowerDisplay on `PowerDisplayNavItem` hangs waiting for `enabled.PowerDisplay=true` | Check for PowerDisplay's confirmation `ContentDialog` (`PrimaryButton` = `Enable`) and invoke it; expand `InputOutputNavItem` first if `PowerDisplayNavItem` is absent. | The confirmation dialog is expected PowerDisplay behavior when toggling the module back on. |
| Theme change takes > 5 s after shortcut or CLI call | Wait up to 30–60 s for `HKCU\...\Personalize` readback without re-sending the toggle chord (a second chord reverses the first toggle). | Synchronous `WM_SETTINGCHANGE`/`WM_THEMECHANGED` broadcasts block up to 5 s per unresponsive top-level window; slow delivery is not a failed toggle unless the registry never updates. |
| Switching to `Fixed hours` changes `lightTime`/`darkTime` to `360`/`1080` | Check `LightSwitchViewModel.ScheduleMode` setter: selecting `FixedHours` resets `LightTime=360` (06:00) and `DarkTime=1080` (18:00) in the ViewModel. | Expected UI behavior when switching modes through the Settings ComboBox; preserve original `LightSwitch\settings.json` for rollback. |
| CLI returns `SERVICE_UNAVAILABLE` | Check `Get-PtModuleLifecycleState` for `PowerToys.LightSwitchService.exe` and `enabled.LightSwitch`. | Expected error when Light Switch is disabled; unexpected only if the service is running and responsive. |
| `PowerDisplay` profile checkboxes/ComboBoxes are disabled or ComboBoxes are empty | Verify `enabled.PowerDisplay` and `%LOCALAPPDATA%\Microsoft\PowerToys\PowerDisplay\profiles.json` for assigned profiles (`GetAssignedProfiles()`). | Disabled controls with `PowerDisplayDisabledWarningBar` visible is expected when PowerDisplay is off; empty dropdowns with PowerDisplay enabled indicate no assigned profiles exist on the host rather than a Light Switch defect. |
| `Remove-PtNotepadFixture` fails with `Pointer restore comparison failed` during late cleanup | Close the owned Notepad fixture inside the hotkey case's `try/finally` while the owned fixture context is still current rather than deferring across later Settings/lifecycle mutations. | Pointer mismatch after unrelated late desktop mutations is a fixture-lifetime/cleanup ordering issue, not a Light Switch failure. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Main Settings window (`PowerToys.Settings.exe`, `WinUIDesktopWin32WindowClass`) | All Settings UI cases | Borrowed; captured automatically by `templates/verification-run.ps1` (`Kind='Settings'`) before navigation | Template restores original page, expansion, scroll, placement, and desktop state | Template `Complete-PtResourceSession` fresh Settings readback |
| Light Switch service lifecycle (`enabled.LightSwitch`, `PowerToys.LightSwitchService.exe`) | All enabled/lifecycle cases | Borrowed; captured via `Get-PtModuleLifecycleSnapshot` (`Model='Resident'`, `ModuleKey='LightSwitch'`) | Quiesce (`Set-PtModuleEnabled -Enabled $false`) before file rollback, then `Restore-PtModuleLifecycleSnapshot` to original enabled state | `Get-PtModuleLifecycleState` matches `OriginalEnabled` and `SatisfiesNativeContract=$true` |
| `LightSwitch\settings.json` | Any Settings/CLI configuration mutation | Borrowed file; byte/hash snapshot via `Get-PtFileSnapshot` before first edit | While service is stopped (`Quiesce`), restore exact bytes via `Restore-PtFileSnapshot -ExpectedState` | Fresh `Get-PtFileSnapshot` matches original `Exists` and `Hash` |
| Windows theme registry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`: `SystemUsesLightTheme`, `AppsUseLightTheme`, `ColorPrevalence`) | Any theme toggle, schedule, or CLI theme case | Borrowed registry values; captured via `Get-PtRegistrySnapshot` (preserving existence, DWORD kind, and values) | `Restore-PtRegistrySnapshot -ExpectedState` after lifecycle restoration, followed by `WM_SETTINGCHANGE` (`"ImmersiveColorSet"`), `WM_THEMECHANGED`, and `WM_DWMCOLORIZATIONCOLORCHANGED` broadcast | Fresh `Get-PtRegistrySnapshot` matches every original value and existence flag |
| Non-elevated foreground Notepad (`New-PtNotepadFixture`) | Physical shortcut cases (`LS-SHORTCUT`, `LS-OVERRIDE-SHORTCUT`, `LS-OFF-AND-RESUME`) | Case-owned window/file; tracked by exact PID/HWND receipt | Close via `Remove-PtNotepadFixture` inside the case's `try/finally` (and verify absent in `CleanupPlan`) | Owned HWND/file absent; pre-existing user Notepad windows untouched |
| PowerDisplay enablement (`enabled.PowerDisplay`, `PowerDisplayNavItem`) | `LS-POWERDISPLAY` only if toggled | Borrowed; captured before changing PowerDisplay on `PowerDisplayNavItem` (under `InputOutputNavItem`) | Toggle back to original `enabled.PowerDisplay` state, answering the `PrimaryButton` (`Enable`) confirmation dialog when re-enabling | Fresh `(Get-PtSettings).enabled.PowerDisplay` matches original PowerDisplay state |

### Helper boundaries

- `Get-PtRegistrySnapshot` / `Restore-PtRegistrySnapshot` restores exact registry values and kinds, but does **not** broadcast Windows theme change messages; the caller must broadcast `WM_SETTINGCHANGE` (`"ImmersiveColorSet"`), `WM_THEMECHANGED`, and `WM_DWMCOLORIZATIONCOLORCHANGED` after restoring so Explorer and running apps repaint to the original theme.
- `LightSwitch.Toggle` (`Local\PowerToys-LightSwitch-ToggleEvent-...`) is created in `LightSwitchInterface`'s constructor and remains present after `disable()`; configure the lifecycle profile event rule with `WhenEnabled='Present'; WhenDisabled='Ignore'`.
- `Restore-PtFileSnapshot` should run while `PowerToys.LightSwitchService.exe` is stopped (Quiesce phase) so the service's file watcher and debounced writeback do not race or re-apply stale sun times over the restored file.
- `Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot` handles `Shortcut_LightSwitch` recording and restoration; it does not test whether the physical chord actually triggers the service (observe HKCU theme change and service/Runner logs independently).

### Restoration order

1. **Windows / Case fixtures (`Windows` or per-case `finally`):** Close any case-owned Notepad or Windows Settings (`ms-settings:nightlight`) windows and release any held keys.
2. **Quiesce (`Quiesce`):** Navigate to `LightSwitchNavItem` and disable Light Switch via `Set-PtModuleEnabled -Enabled $false` until `PowerToys.LightSwitchService.exe` exits cleanly.
3. **Files (`Files`, depends on `Quiesce`):** Restore `LightSwitch\settings.json` to its exact pre-run byte snapshot via `Restore-PtFileSnapshot`.
4. **Lifecycle (`Lifecycle`, depends on `Files`):** Restore original `enabled.LightSwitch` (and `enabled.PowerDisplay` if modified) via `Restore-PtModuleLifecycleSnapshot`.
5. **Theme registry & broadcast (`Verify`, depends on `Lifecycle`):** Restore `SystemUsesLightTheme`, `AppsUseLightTheme`, and `ColorPrevalence` via `Restore-PtRegistrySnapshot` and broadcast theme change notifications.
6. **Settings UI & desktop (template automatic completion):** Let `templates/verification-run.ps1` restore borrowed Settings navigation/placement/scroll and run `Complete-PtResourceSession`.

### Restoration verification

- Confirm `Get-PtFileSnapshot` hash of `LightSwitch\settings.json` equals the run's pre-mutation snapshot.
- Confirm `Get-PtModuleLifecycleState` reports `ConfiguredEnabled` equal to original `enabled.LightSwitch`, `SatisfiesNativeContract=$true`, and `0` service processes when originally disabled (or `1` when originally enabled).
- Confirm `Get-PtRegistrySnapshot` for `SystemUsesLightTheme`, `AppsUseLightTheme`, and `ColorPrevalence` matches the pre-run baseline exactly.
- Confirm zero run-owned Notepad fixtures remain open and template `Complete-PtResourceSession` reports PASS.

### Execution notes

- Group `LS-CLI-LOCAL` and `LS-CLI-CONTROL.errors` (`SERVICE_UNAVAILABLE`) while Light Switch is disabled (or during a single disable window) to minimize lifecycle transitions.
- For `LS-OVERRIDE-SHORTCUT` (2-minute boundary test) and `LS-OVERRIDE-EXTERNAL` (1-minute tick test), align start timing with the local wall-clock second (`Get-Date`) so `Fixed hours` boundary placement (`now + 2 min`) gives a clean first non-boundary tick (`+1 min`) and clean boundary clearance (`+2 min`) without racing `:58`–`:02` second wraparound.
- Run `LS-FIXED-TIMES` and `LS-LOCATION-MANUAL`/`LS-SUN-OFFSETS` before `LS-SHORTCUT` so mode-switching resets do not disturb shortcut or override checks.

## References

- [Light Switch release checklist](../release-checklist/light-switch.md)
- [Pre-flight and state hygiene](../guides/pre-flight.md)
- [Session safety and resource plans](../guides/session-safety.md)
- [Module lifecycle helper](../guides/module-lifecycle.md)
- [Shortcut recorder helper](../guides/shortcut-recorder.md)
- [Owned fixtures](../guides/owned-fixtures.md)
- Source citations:
  - `src\modules\LightSwitch\LightSwitchModuleInterface\dllmain.cpp` (`LightSwitchInterface::enable`, `disable`, `on_hotkey`, `ToggleTheme`, `StartToggleListener`)
  - `src\modules\LightSwitch\LightSwitchService\LightSwitchService.cpp` (`RunServiceWorker`, CLI pipe commands, minute tick loop)
  - `src\modules\LightSwitch\LightSwitchService\LightSwitchStateManager.cpp` (`OnTick`, `OnSettingsChanged`, `OnNightLightChange`, `SetTheme`, `ToggleTheme`, `DetectExternalThemeChangeLocked`, `NotifyPowerDisplayThemeChanged`)
  - `src\modules\LightSwitch\LightSwitchService\LightSwitchSettings.cpp` (`InitFileWatcher`, 3 s debounce, `TrySetScheduleMode`)
  - `src\modules\LightSwitch\LightSwitchLib\ThemeHelper.cpp` (`WritePersonalizationTheme`, `ColorPrevalence` reset, `BroadcastThemeChange`, `ReadNightLightState`)
  - `src\modules\LightSwitch\LightSwitch.Cli\CliCommandLine.cs`, `CliApplication.cs` (CLI commands, `--json` envelope, exit codes)
  - `src\settings-ui\Settings.UI\SettingsXAML\Views\LightSwitchPage.xaml`, `LightSwitchPage.xaml.cs` (`LocationDialogController`, `DetectGeoLocationAsync`, `ModeSelector_SelectionChanged`)
  - `src\settings-ui\Settings.UI\ViewModels\LightSwitchViewModel.cs` (`ScheduleMode`, dynamic offset bounds, PowerDisplay profile IDs)
  - `src\settings-ui\Settings.UI\SettingsXAML\Controls\Timeline\Timeline.xaml.cs`, `TimelineAutomationPeer.cs` (`HelpText` and `Name` format)
  - `src\settings-ui\Settings.UI.Controls\QuickAccess\QuickAccessLauncher.cs` (`ModuleType.LightSwitch` -> `LightSwitchToggleEvent`)
  - `src\modules\LightSwitch\Tests\LightSwitch.UITests\LightSwitchTests.cs`, `TestHelper.cs`, `TestState.cs`
