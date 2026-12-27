# Light Switch - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - ordinary-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Preserve the original `LightSwitch\settings.json`, parent `enabled.LightSwitch`, Windows theme
  registry values (`SystemUsesLightTheme`, `AppsUseLightTheme`, and `ColorPrevalence` under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`, including absence and value kind),
  PowerDisplay enablement if touched, Settings window navigation/placement, foreground, and pointer.
  Use the shared [session safety](../guides/session-safety.md),
  [paired snapshots](../guides/helper-workflow.md), and the
  [Light Switch module profile](../modules/light-switch.md) for interaction and restoration details.
  Never overwrite user settings with a seeded UI-test configuration or kill PowerToys processes as
  routine cleanup.
- Light Switch broadcasts synchronous Windows theme notifications (`WM_SETTINGCHANGE`, `WM_THEMECHANGED`,
  and `WM_DWMCOLORIZATIONCOLORCHANGED` when setting System to light); allow sufficient observation time
  for theme writes and debounced (~3 s) settings reload without re-sending inputs.
- Restore all modified registry values with a theme broadcast while the service is quiesced and verify
  original files, enablement, service process state, and Settings UI state afterward.

## Light Switch (12 items)

### Settings, lifecycle and modes

- [ ] **Module enablement and service lifecycle** [ID: LS-ENABLE] [ADMIN: NO]
  Enable Light Switch through its Settings toggle: `PowerToys.LightSwitchService.exe` starts,
  `enabled.LightSwitch` persists as `true`, and page behavior controls become enabled. Disable Light Switch
  through the same toggle: the service process stops (shipped `LightSwitchInterface::disable()` waits
  1500 ms and terminates the worker because no cross-process stop event is signaled), `enabled.LightSwitch`
  persists as `false`, and behavior controls become disabled. Other modules' enabled flags remain unchanged.
  - **LS-ENABLE.on**: Enabling through Settings starts one `PowerToys.LightSwitchService.exe` instance, persists `enabled.LightSwitch=true`, and enables page controls.
  - **LS-ENABLE.off**: Disabling through Settings stops `PowerToys.LightSwitchService.exe` (leaving zero instances running and `PowerToys.LightSwitch.Cli.exe status --json` returning `SERVICE_UNAVAILABLE`), persists `enabled.LightSwitch=false`, and disables page controls.
  - **LS-ENABLE.isolation**: Both enablement transitions leave unrelated modules' `enabled` values unchanged.

- [ ] **Schedule mode switching and mode-specific UI** [ID: LS-MODES] [ADMIN: NO]
  With Light Switch enabled, switch the Mode selector across all four modes (`Off`, `Fixed hours`,
  `Sunset to sunrise`, and `Follow Night Light`) and observe both persisted `scheduleMode` and visible cards.
  - **LS-MODES.off**: Selecting `Off` persists `scheduleMode="Off"`, displays the scheduling-off informational card, and hides time, location, offset, timeline, and Night Light cards.
  - **LS-MODES.fixed-hours**: Selecting `Fixed hours` persists `scheduleMode="FixedHours"`, shows `Turn on dark mode`, `Turn off dark mode`, and the timeline chart, and hides location, offset, off, and Night Light cards.
  - **LS-MODES.sunset-to-sunrise**: Selecting `Sunset to sunrise` persists `scheduleMode="SunsetToSunrise"`, shows `Location` and `Offset (in minutes)` cards, and displays the timeline chart when both saved coordinate strings differ from `"0.0"` or the location-required warning bar when either `latitude` or `longitude` is `"0.0"`.
  - **LS-MODES.follow-night-light**: Selecting `Follow Night Light` persists `scheduleMode="FollowNightLight"`, shows the Night Light informational card with its Windows settings link, and hides time, location, offset, off, and timeline cards.

- [ ] **Stop and restart module persistence** [ID: LS-RESTART] [ADMIN: NO]
  Configure non-default Light Switch settings (such as schedule mode, target checkboxes, or custom times),
  disable Light Switch through Settings until `PowerToys.LightSwitchService.exe` exits, then re-enable it
  through Settings. Verify settings are not reset and the restarted service honors the persisted state.
  - **LS-RESTART.settings-preserved**: Disabling and re-enabling Light Switch preserves configured `LightSwitch\settings.json` values without resetting them to defaults.
  - **LS-RESTART.service-behavior**: Exactly one restarted `PowerToys.LightSwitchService.exe` instance runs; fresh `PowerToys.LightSwitch.Cli.exe status --json` configuration fields (`scheduleMode`, `changeSystem`, `changeApps`) match preserved settings, reported theme fields (`systemTheme`, `appsTheme`) match the live `HKCU\...\Themes\Personalize` registry values, and when an active schedule is configured, enabled theme targets align with that schedule.

### Fixed hours and solar schedule

- [ ] **Fixed hours time editing and timeline synchronization** [ID: LS-FIXED-TIMES] [ADMIN: NO]
  In `Fixed hours` mode, edit `Turn on dark mode` (`DarkTimePicker`) and `Turn off dark mode`
  (`LightTimePicker`) independently through their picker flyouts. Verify each edit persists to
  `darkTime`/`lightTime`, updates only the corresponding endpoint on `Timeline_LightSwitch`, and causes
  the service to apply the scheduled theme once settings stabilize.
  - **LS-FIXED-TIMES.dark**: Editing `DarkTimePicker` persists `darkTime` and moves only the timeline's `End` time.
  - **LS-FIXED-TIMES.light**: Editing `LightTimePicker` persists `lightTime` and moves only the timeline's `Start` time.
  - **LS-FIXED-TIMES.apply**: After the debounced settings reload, the service aligns enabled Windows theme targets with the configured fixed-hours window.

- [ ] **Manual coordinate entry and dialog lifecycle** [ID: LS-LOCATION-MANUAL] [ADMIN: NO]
  In `Sunset to sunrise` mode, open `Select a location` (`SetLocationButton_LightSwitch`) and confirm no
  Windows location consent prompt appears merely from opening the dialog. Enter valid manual latitude and
  longitude coordinates, observe calculated sunrise and sunset preview times, and save. Verify `latitude`,
  `longitude`, `lightTime`, `darkTime`, the location summary, and the timeline chart reflect the calculated
  solar times. Separately reopen the dialog and verify Cancel or navigating away from the Light Switch page
  closes it cleanly without crashing Settings or overwriting saved coordinates.
  - **LS-LOCATION-MANUAL.no-premature-prompt**: Opening `Select a location` does not trigger Windows location consent or start geolocation before `Detect location` is invoked.
  - **LS-LOCATION-MANUAL.calculate-save**: Valid manual coordinates display calculated sunrise/sunset times, enable Save, persist coordinates and sun times, and update the timeline chart.
  - **LS-LOCATION-MANUAL.cancel-unload**: Canceling the dialog or navigating away while the dialog is open leaves saved coordinates unchanged and keeps Settings stable without crash.

- [ ] **Sunrise and sunset offset timeline update** [ID: LS-SUN-OFFSETS] [ADMIN: NO]
  In `Sunset to sunrise` mode with valid coordinates saved, modify `SunriseOffset_LightSwitch` and
  `SunsetOffset_LightSwitch` independently. Verify each offset persists (`sunrise_offset`, `sunset_offset`)
  and shifts only its corresponding timeline boundary (`Start` or `End`) without moving the base solar markers.
  - **LS-SUN-OFFSETS.update**: Changing sunrise and sunset offsets persists each value and moves only the matching timeline start/end boundary without shifting the base `Sunrise`/`Sunset` markers.

### Theme targets, shortcut and Quick Access

- [ ] **Theme toggle shortcut, target checkboxes and custom binding** [ID: LS-SHORTCUT] [ADMIN: NO]
  With Light Switch enabled in `Off` mode and an owned non-elevated foreground window, press the physical
  theme-toggle shortcut (`Win+Ctrl+Shift+D` by default) to verify System and Apps themes both toggle.
  Separately test target combinations (`System` only, `Apps` only, and both unchecked) to confirm only
  checked targets change and unchecked-both performs no theme write. Customize the shortcut via
  `Shortcut_LightSwitch`, verify the new binding triggers toggle and the old binding does not, then restore.
  - **LS-SHORTCUT.toggle-both**: Physical shortcut toggles both `SystemUsesLightTheme` and `AppsUseLightTheme` when both target checkboxes are checked.
  - **LS-SHORTCUT.targets**: Enabling only `System` or only `Apps` causes a toggle to change exclusively the checked Windows theme target.
  - **LS-SHORTCUT.no-targets**: Unchecking both `System` and `Apps` leaves both Windows themes unchanged on shortcut press while keeping the service running.
  - **LS-SHORTCUT.custom-binding**: After re-enabling at least one theme target (`System` and/or `Apps`) and waiting for the service to reload settings, saving a custom binding through `Shortcut_LightSwitch` persists it and makes the new physical chord toggle the enabled theme target(s) while the old chord no longer triggers a toggle.

- [ ] **Quick Access button visibility and theme toggle** [ID: LS-QUICK-ACCESS] [ADMIN: NO]
  Inspect the Settings Dashboard / Quick Access surface with Light Switch enabled and disabled. Confirm the
  Light Switch Quick Access entry appears only when Light Switch is enabled, and clicking it while enabled
  toggles the configured Windows theme targets via the module's toggle event.
  - **LS-QUICK-ACCESS.visibility**: The Light Switch Quick Access entry is shown when Light Switch is enabled and hidden when disabled.
  - **LS-QUICK-ACCESS.toggle**: Invoking the Quick Access Light Switch button toggles the enabled Windows theme targets.

### Schedule loop, integrations and CLI

- [ ] **Shortcut manual override, boundary clearance and schedule resume** [ID: LS-OVERRIDE-SHORTCUT] [ADMIN: NO]
  Configure `Fixed hours` with two nearby future boundaries (for example, dark boundary at `+2 minutes`
  and light boundary at `+3 minutes`) and confirm the current scheduled theme is applied. Trigger the
  physical toggle shortcut to flip away from the schedule: verify `manualOverride` becomes active and the
  first subsequent minute tick (`+1 minute`) does not revert the theme. Allow the first boundary (`+2 minutes`)
  to pass: verify `manualOverride` clears to `false`. Then allow the second boundary (`+3 minutes`) to pass
  without another manual input or settings edit: verify the schedule automatically applies the new theme.
  - **LS-OVERRIDE-SHORTCUT.block**: Pressing the shortcut during an active schedule flips the theme, sets `manualOverride=true`, and holds through the next non-boundary minute tick.
  - **LS-OVERRIDE-SHORTCUT.boundary-clear**: Crossing the first scheduled boundary clears `manualOverride` to `false`.
  - **LS-OVERRIDE-SHORTCUT.resume**: At a subsequent scheduled boundary without manual input or settings edits, the service automatically transitions the enabled Windows theme target(s) to the new scheduled theme.

- [ ] **Follow Night Light mode synchronization and link** [ID: LS-NIGHT-LIGHT] [ADMIN: NO]
  Select `Follow Night Light` mode. Verify the Night Light settings link opens Windows Night Light settings
  (or dispatches its URI cleanly), and confirm Light Switch aligns enabled theme targets with the current
  Windows Night Light registry state (Night Light off -> light theme, Night Light on -> dark theme).
  - **LS-NIGHT-LIGHT.settings-link**: Invoking the `Personalize your Night Light settings.` link in the Follow Night Light card opens the Windows Settings Night Light window (or produces an independently observed URI launch outcome).
  - **LS-NIGHT-LIGHT.sync**: Entering `Follow Night Light` aligns enabled theme targets with the live Windows Night Light registry state (light when inactive, dark when active).

- [ ] **PowerDisplay warning bar and theme event notifications** [ID: LS-POWERDISPLAY] [ADMIN: NO]
  Inspect the `Apply monitor settings to` section on the Light Switch Settings page. With PowerDisplay
  disabled, verify the informational warning bar and `Open PowerDisplay settings` link appear and profile
  controls are disabled. With PowerDisplay enabled, verify consecutive light/dark theme transitions each
  signal `LightSwitch.Light` / `LightSwitch.Dark` notifications to PowerDisplay.
  - **LS-POWERDISPLAY.disabled-warning**: When PowerDisplay is disabled, the warning InfoBar and navigation link are visible and profile controls are disabled.
  - **LS-POWERDISPLAY.theme-notify**: Consecutive Light Switch light/dark theme transitions each signal the corresponding `LightSwitch.Light` / `LightSwitch.Dark` notification to PowerDisplay.

- [ ] **CLI service status, theme, schedule and error handling** [ID: LS-CLI-CONTROL] [ADMIN: NO]
  Verify `PowerToys.LightSwitch.Cli.exe --version` (and `bin\PowerToys.LightSwitch.CLI.exe --version`)
  returns the installed version. With Light Switch enabled, run `status`, `light`, `dark`, `toggle`,
  `schedule enable --mode fixed-hours`, `schedule enable --mode follow-night-light`, and `schedule disable`
  (including `--json`). Confirm returned state matches live HKCU themes, `settings.json`, and Settings UI.
  Confirm error codes when both targets are disabled (`NO_TARGETS`), when `schedule enable` omits `--mode`
  while `Off` (`INVALID_ARGUMENT`), and when Light Switch is disabled (`SERVICE_UNAVAILABLE`).
  - **LS-CLI-CONTROL.status-and-theme**: `--version` (both binaries) matches the installed build, and `status`, `light`, `dark`, and `toggle` return valid state envelopes and synchronize HKCU themes and `manualOverride`.
  - **LS-CLI-CONTROL.schedule**: `schedule enable --mode ...` and `schedule disable` persist `scheduleMode` and synchronize Settings UI and service scheduling.
  - **LS-CLI-CONTROL.errors**: `NO_TARGETS`, missing-mode `INVALID_ARGUMENT`, and disabled-service `SERVICE_UNAVAILABLE` return expected nonzero exit codes and structured error codes.
