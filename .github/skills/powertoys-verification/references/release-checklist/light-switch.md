# Light Switch - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - ordinary-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session, policy fixture, or dedicated hibernation-authorized host.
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
- Restore all modified registry values with a theme broadcast and verify original files, enablement,
  service process state, and Settings UI state afterward.
- Geolocation detection depends on Windows Location Services and user/machine location consent;
  hibernation and GPO checks require dedicated authorized hosts/policies and must not be forced on a
  shared desktop.

## Light Switch (18 items)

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
  In `Sunset to sunrise` mode, open `Select a location` (`SetLocationButton_LightSwitch`), enter valid
  manual latitude and longitude coordinates, observe calculated sunrise and sunset preview times, and
  save. Verify `latitude`, `longitude`, `lightTime`, `darkTime`, the location summary, and the timeline
  chart reflect the calculated solar times. Separately reopen the dialog and verify Cancel or navigating
  away from the Light Switch page closes it cleanly without crashing Settings or overwriting saved coordinates.
  - **LS-LOCATION-MANUAL.calculate-save**: Valid manual coordinates display calculated sunrise/sunset times, enable Save, persist coordinates and sun times, and update the timeline chart.
  - **LS-LOCATION-MANUAL.cancel-unload**: Canceling the dialog or navigating away while the dialog is open leaves saved coordinates unchanged and keeps Settings stable without crash.

- [ ] **Geolocation detection and consent gating** [ID: LS-LOCATION-GEO] [ADMIN: NO]
  In `Sunset to sunrise` mode, open `Select a location` and confirm no Windows location consent prompt
  appears merely from opening the dialog. Then invoke `Detect location` (`SyncLocationButton_LightSwitch`).
  When Windows location services and a provider are available, verify coordinates and accurate sunrise/sunset
  times populate and save; when machine/user location services are disabled, denied, or time out, verify
  the dialog stays responsive and displays the unavailable/timeout error message.
  - **LS-LOCATION-GEO.no-premature-prompt**: Opening the location dialog does not trigger Windows location consent or start geolocation before `Detect location` is invoked.
  - **LS-LOCATION-GEO.detect**: With available Windows location services, `Detect location` populates valid coordinates and sunrise/sunset times that save to settings and timeline (requires enabled OS location provider).
  - **LS-LOCATION-GEO.unavailable-error**: When Windows location services are unavailable, consent is denied, or detection times out, the dialog stays responsive and displays the corresponding unavailable/timeout error message without crashing Settings.

- [ ] **Sunrise and sunset offsets and dynamic bounds** [ID: LS-SUN-OFFSETS] [ADMIN: NO]
  In `Sunset to sunrise` mode with valid coordinates saved, modify `SunriseOffset_LightSwitch` and
  `SunsetOffset_LightSwitch` independently. Verify each offset persists (`sunrise_offset`, `sunset_offset`)
  and shifts only its corresponding timeline boundary (`Start` or `End`) without moving the base solar
  markers. Reset both offsets to `0` before testing normal dynamic edit bounds (because saved out-of-range
  offsets from prior solar dates are intentionally retained without auto-rewriting until edited back into
  range), then verify dynamic min/max bounds prevent sunrise from crossing midnight or overlapping adjusted
  sunset, and prevent sunset from overlapping adjusted sunrise or crossing `23:59`.
  - **LS-SUN-OFFSETS.update**: Changing sunrise and sunset offsets persists each value and moves only the matching timeline start/end boundary.
  - **LS-SUN-OFFSETS.bounds**: Starting from both offsets at `0`, dynamic offset bounds clamp sunrise/sunset offsets against midnight (`00:00`/`23:59`) and against crossing each other, while saved out-of-range offsets are not auto-rewritten on load.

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

### Schedule overrides, Night Light and PowerDisplay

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

- [ ] **External Windows theme change triggers manual override** [ID: LS-OVERRIDE-EXTERNAL] [ADMIN: NO]
  With an active `Fixed hours` schedule and no manual override (well away from a boundary), change the
  Windows theme externally (matching a Windows Settings theme edit) so an enabled target diverges from the
  schedule. Wait for the next minute tick: verify the service detects the external change, activates
  `manualOverride`, and preserves the external choice instead of reverting it.
  - **LS-OVERRIDE-EXTERNAL.detect**: On the next minute tick after an external Windows theme change, the service logs external detection and sets `manualOverride=true`.
  - **LS-OVERRIDE-EXTERNAL.hold**: The externally chosen Windows theme is preserved across the tick rather than overwritten by the schedule.

- [ ] **Shortcut while schedule is Off and schedule resume** [ID: LS-OFF-AND-RESUME] [ADMIN: NO]
  Set schedule mode to `Off` while Light Switch is enabled and press the physical shortcut: verify the
  Windows theme toggles immediately. Then switch schedule mode back to an active schedule (`Fixed hours`):
  verify any prior override clears on mode change and the schedule immediately resumes and applies the
  expected scheduled theme for the current time.
  - **LS-OFF-AND-RESUME.shortcut-when-off**: With mode set to `Off`, the physical shortcut toggles the configured Windows themes.
  - **LS-OFF-AND-RESUME.resume-schedule**: Starting from an active override established in `Off` mode (via physical shortcut) and a theme diverging from the target schedule, re-enabling `Fixed hours` clears `manualOverride` to `false` in fresh CLI status and aligns Windows themes with the current time window.

- [ ] **Follow Night Light mode synchronization and link** [ID: LS-NIGHT-LIGHT] [ADMIN: NO]
  Select `Follow Night Light` mode. Verify the Night Light settings link opens Windows Night Light settings
  (or dispatches its URI cleanly). Confirm Light Switch aligns enabled theme targets with the current Windows
  Night Light state (Night Light off -> light theme, Night Light on -> dark theme). Where Night Light state
  can be safely toggled and restored, verify manual override holds until a real Night Light state transition
  occurs and then clears and follows the new state.
  - **LS-NIGHT-LIGHT.settings-link**: Invoking the `Personalize your Night Light settings.` link in the Follow Night Light card opens the Windows Settings Night Light window (or produces an independently observed URI launch outcome).
  - **LS-NIGHT-LIGHT.sync**: Entering `Follow Night Light` aligns enabled theme targets with the live Windows Night Light registry state (light when inactive, dark when active).
  - **LS-NIGHT-LIGHT.override-and-transition**: A manual theme override persists until Windows Night Light actually transitions state, at which point Light Switch clears the override and applies the matching theme.

- [ ] **PowerDisplay monitor profile integration** [ID: LS-POWERDISPLAY] [ADMIN: NO]
  Inspect the `Apply monitor settings to` section on the Light Switch Settings page. With PowerDisplay
  disabled, verify the informational warning bar and `Open PowerDisplay settings` link appear and profile
  controls are disabled. With PowerDisplay enabled and two distinct owned monitor profiles available on a
  hardware-capable display with safe restoration, verify dark/light profile checkboxes and ComboBoxes are
  enabled, persist `enableDarkModeProfile`, `enableLightModeProfile`, `darkModeProfileId`, and
  `lightModeProfileId`, and verify successive light/dark theme transitions signal `LightSwitch.Light` /
  `LightSwitch.Dark` and apply each selected PowerDisplay profile (confirmed by independent monitor readback;
  record a hardware block when compatible monitor/profile hardware or safe restoration is unavailable).
  - **LS-POWERDISPLAY.disabled-warning**: When PowerDisplay is disabled, the warning InfoBar and navigation link are visible and profile controls are disabled.
  - **LS-POWERDISPLAY.profile-selection**: When PowerDisplay is enabled with assigned profiles, selecting dark/light profile bindings persists canonical profile IDs and checkboxes.
  - **LS-POWERDISPLAY.theme-notify**: Consecutive Light Switch light/dark theme transitions signal `LightSwitch.Light` / `LightSwitch.Dark` and, with two distinct owned PowerDisplay profiles on a hardware-capable monitor, apply each bound profile as confirmed by independent monitor readback (otherwise report the missing monitor/profile hardware prerequisite).

### Command-line interface

- [ ] **CLI local help, version and argument validation** [ID: LS-CLI-LOCAL] [ADMIN: NO]
  Run `PowerToys.LightSwitch.Cli.exe` (and the `bin\PowerToys.LightSwitch.CLI.exe` shim) with no arguments,
  `--json` alone, `--help`, `-h`, `-?`, `--version`, `--help --json`, and `--version --json` without
  requiring the service. Also run unknown or incomplete commands (such as `bogus` or `schedule` without a
  subcommand) and unknown schedule modes (plain and `--json`). Confirm expected exit codes and envelopes.
  - **LS-CLI-LOCAL.help-version**: Empty input (no arguments or `--json` alone), help flags, and version flags succeed with exit code 0 in both text and `--json` formats without requiring Light Switch to be enabled.
  - **LS-CLI-LOCAL.invalid-args**: Unknown or incomplete commands (such as `schedule` without a subcommand) and invalid `--mode` values return nonzero with `INVALID_ARGUMENT` errors in text and `--json` output.

- [ ] **CLI service status, theme, schedule and error handling** [ID: LS-CLI-CONTROL] [ADMIN: NO]
  With Light Switch enabled, run `status`, `light`, `dark`, `toggle`, `schedule enable --mode fixed-hours`,
  `schedule enable --mode follow-night-light`, and `schedule disable` (including `--json`). Confirm returned
  state matches live HKCU themes, `settings.json`, and Settings UI. Confirm error codes when both targets
  are disabled (`NO_TARGETS`), when `schedule enable` omits `--mode` while `Off` (`INVALID_ARGUMENT`), and
  when Light Switch is disabled (`SERVICE_UNAVAILABLE`).
  - **LS-CLI-CONTROL.status-and-theme**: `status`, `light`, `dark`, and `toggle` return valid state envelopes and synchronize HKCU themes and `manualOverride`.
  - **LS-CLI-CONTROL.schedule**: `schedule enable --mode ...` and `schedule disable` persist `scheduleMode` and synchronize Settings UI and service scheduling.
  - **LS-CLI-CONTROL.errors**: `NO_TARGETS`, missing-mode `INVALID_ARGUMENT`, and disabled-service `SERVICE_UNAVAILABLE` return expected nonzero exit codes and structured error codes.

### Hibernation and policy

- [ ] **Hibernation catch-up and override flush** [ID: LS-HIBERNATE] [ADMIN: YES]
  On an authorized dedicated host where system hibernation (`shutdown /h`) and timed wake are permitted,
  schedule a `Fixed hours` boundary 2 minutes ahead, hibernate before the boundary, and wake after it has
  passed: confirm Light Switch catches up to the expected theme. Repeat with a manual override triggered
  before hibernation: confirm the override is flushed and the schedule resumes after wake. Never hibernate
  a shared desktop.
  - **LS-HIBERNATE.catchup**: After waking from hibernation past a scheduled boundary, Light Switch catches up and applies the missed scheduled theme.
  - **LS-HIBERNATE.override-flush**: After waking from hibernation past a boundary with a prior manual override, the override is flushed and the schedule resumes.

- [ ] **Group Policy (GPO) enforcement** [ID: LS-GPO] [ADMIN: YES]
  On an authorized elevated policy fixture, capture the original HKLM/HKCU `Software\Policies\PowerToys`
  Light Switch values (including existence and value kind), then verify GPO enforcement across `Enabled`,
  `Disabled`, and `Not configured` states. Restore the original policy values before lifecycle cleanup and
  verify the original effective policy afterward. Do not modify system policy keys on an unauthorized shared host.
  - **LS-GPO.enabled-disabled**: GPO `Enabled` forces Light Switch on with the policy notice while allowing settings edits; GPO `Disabled` forces it off with the policy notice and prevents starting the service or editing settings.
  - **LS-GPO.not-configured**: GPO `Not configured` removes the policy notice and restores full user control over the enable switch, with original policy values restored and verified afterward.
