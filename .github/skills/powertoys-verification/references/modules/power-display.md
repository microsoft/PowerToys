# Power Display - module verification profile

## Module facts

| Key | Value |
|---|---|
| Module/source | `PowerDisplay` / **Power Display**; `src\modules\powerdisplay` |
| GUI | `<install>\WinUI3Apps\PowerToys.PowerDisplay.exe`, WinUI 3; multiple same-class hidden hosts can coexist. Resolve the content host, not the first HWND |
| CLI | GUI directory's `PowerToys.PowerDisplay.Cli.exe`; shim `<install>\bin\PowerToys.PowerDisplay.CLI.exe` |
| Data root | `%LOCALAPPDATA%\Microsoft\PowerToys\PowerDisplay`; startup writes settings/profiles/monitor state |
| Recovery markers | `discovery.lock`, `crash_detected.flag`; preserve existing markers, stop ordinary launch |
| Shortcut | Default Win+Ctrl+Shift+P; discover current `properties.activation_shortcut` |
| Events | Shared catalog `PowerDisplay.Toggle`, `PowerDisplay.Terminate`; not physical-entry proof |
| Lifetime | Runner-resident or standalone; Escape/deactivation/window Close hide, not exit |

The [checklist](../release-checklist/power-display.md) owns expectations.
Entry, Settings, WMI brightness and owned-profile operations have observation-backed
recipes below. DDC/native-range, touch, multi-monitor and fault conditions still require
their own fixtures. UI, persisted data and independent hardware observations are distinct.

## Entry paths

Establish [ownership/baselines](#fixtures-and-restoration) before activation.
Check recovery markers and `restore_settings_on_startup` / `max_compatibility_mode`
before launch. Read Boolean scalars or legacy Boolean `.value` fields; missing is not
false. If startup could probe aggressively or replay values, establish hardware recovery
first. Do not change preferences to bypass the prerequisite.

| Intent | Route |
|---|---|
| Settings | Snapshot before navigation; realize/select `PowerDisplayNavItem`, then use the module switch/warning or **Open Power Display** button. |
| Quick Access | Actual module entry with Runner active, not direct launch. |
| Shortcut | Compatible foreground, current chord, observed visibility change. |
| Tray | Exact Power Display Button in taskbar/overflow; click and verify foreground. |
| Standalone | Absent instance, owned GUI launch without arguments; no Runner startup. |
| Diagnosis | `PowerDisplay.Toggle`, not a physical-entry substitute. |
| CLI | Installed executable/current help; unavailable provider is not auto-started. |

### Settings and process ownership

- Preserve the actual Runner and Settings identities, integrity, placement, navigation
  and module visibility. A brokered launcher's PID is not necessarily the main HWND's
  process. Expand `InputOutputNavItem`, then select `PowerDisplayNavItem`. Reacquire
  physical bounds after any reversible resizing or scrolling.
- For ordinary focus checks, create an [owned Explorer window](../guides/owned-fixtures.md#explorer)
  from a stable foreground **before** Settings navigation, not a transient WinUI input site.
  `New-PtExplorerFixture` owns the folder window, not the shared Explorer process.
- Snapshot the Resident lifecycle with `Get-PtModuleLifecycleSnapshot`. Explicitly
  answer the enable warning before `Wait-PtModuleLifecycle`; a generic toggle-and-wait
  cannot answer it. Account for intentional process replacement separately from borrowed
  window preservation. Hide only a flyout opened by the run.
- For standalone checks only, require the GUI initially absent. Declare its absolute
  executable path as an owned `Process` with `Quiesce` cleanup, then use `Start-PtOwnedProcess`
  and register created siblings. Do not launch into a borrowed singleton. Wrap actual
  tray Exit in `Stop-PtOwnedProcess` and verify process and service absence. A termination
  event can support authorized cleanup, not a tray Exit or final-save assertion.

## UI state-transition map

Settings can coexist independently. `Visible flyout` includes settled empty/monitor content;
`Resident` means hidden, not exited. Observe each destination; this is not a fixed sequence.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Exited | Standalone launch, permitted startup | Scanning | Owned WinUI host, progress/scanning content |
| Resident | Tray click/current shortcut/toggle route | Visible flyout | Visible uncloaked host, content and footer |
| Visible flyout | Open refresh chevron | Refresh menu | MenuItems within the flyout popup |
| Refresh menu | Invoke Refresh | Scanning | `ScanningMonitorsTextBlock`/ProgressBar |
| Scanning | Discovery completes after the host lost activation | Resident | Same process; hidden host, settled discovery readable through CLI |
| Scanning | Discovery finishes with no available controls | Empty flyout | `NoMonitorsInfoBar`, footer buttons |
| Scanning | Discovery finishes with available monitors | Monitor flyout | Monitor cards and applicable controls |
| Visible flyout | Escape, deactivation or window Close | Resident | Host hidden, same process still present |
| Visible flyout | Open saved-profile switcher | Profile picker | Profile ListView in popup |
| Profile picker | Select a profile; host stays visible | Visible flyout | Picker closes; re-resolved visible content host |
| Profile picker | Select a profile; host loses activation | Resident | Picker closes; same process, hidden host |
| Resident | Right-click actual tray icon | Tray menu | Module-owned native `#32768` menu |
| Tray menu | Invoke Exit | Exited | Exact process and native siblings disappear |
| Settings page | Request protected enablement | Warning dialog | Modal warning with Enable/Cancel |
| Warning dialog | Enable | Settings page | Dialog dismissed, page operable |
| Warning dialog | Cancel | Settings page | Dialog dismissed, page operable |
| Settings page | Add/edit profile or custom mapping | Editor draft | Modal named fields and Save/Cancel |
| Editor draft | Save valid draft | Settings page | Dialog closes, owning list available |
| Editor draft | Cancel | Settings page | Dialog closes without committing draft |
| Settings page | More > Delete on an owned row | Delete confirmation | Mapping Yes/No or profile Delete/Cancel modal |
| Delete confirmation | Confirm owned row | Settings page | Dialog closes, owning list available |
| Delete confirmation | Cancel | Settings page | Dialog closes, owning list available |
| Settings page | Welcome footer; no pre-existing secondary | Welcome window | New same-process HWND with module navigation |
| Welcome window | Select Power Display | Welcome window | Module content and Open Power Display button |

## Control locator and interaction index

The first column identifies the control for a human; English names below are observed
localization examples, not locale-independent selectors. Use recorded inspect/search and
`Get-PtUiElements`, rejecting incomplete or ambiguous matches, and confirm runtime IDs,
types and patterns; `x:Uid` is not an AutomationId. `>` describes a scoped search, not
executable CSS or a guaranteed direct-child relationship; re-resolve after transitions.

**Power Display flyout & tray icon.** Resolve the settled content host HWND (not a hidden
same-class owner) and guard foreground before physical input.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Open refresh menu | Settled flyout host > right footer > `Button` immediately left of `SettingsBtn`, not `LinkLevelsToggle` or `ProfilesButton`. | Confirm glyph/tooltip and non-overlapping bounds; Invoke and resolve `RefreshButton` in the popup. |
| Refresh monitors | Open refresh menu > `MenuItem` `AutomationId=RefreshButton`. | Invoke once and observe settled discovery. Reopen a hidden resident host without repeating Refresh. |
| Identify monitors | Open refresh menu (with hardware) > `MenuItem` `AutomationId=IdentifyButton`. | Invoke and observe monitor overlays separately. |
| Dismiss flyout | Actual foreground flyout > exact HWND. | Guard foreground, send `Send-PtChord -Hwnd $hwnd -Key 0x1B`, and verify hidden/resident state. |
| Open flyout from tray | Taskbar / owned overflow > `Button` `Name=Power Display`. | Locate with `Find-PtRunnerTrayControl`, physically click, and verify foreground. |
| Open tray context menu | Visible tray icon (flyout not covering it) > fresh `Button`. | Guarded right-click; resolve the module-owned `#32768` menu. |
| Tray Exit | Owned native `#32768` menu > `MenuItem` `Name=Exit`. | Use supported Invoke inside `Stop-PtOwnedProcess` after registering sibling windows. |
| Open Settings from flyout | Flyout footer > `Button` `AutomationId=SettingsBtn`. | Declare ownership and side effects before invoking. |
| Monitor feature slider | Exact eligible monitor card > local feature `Slider`. | Focus and use a guarded arrow, or drag and release for mouse coverage. RangeValue is not physical input. Check [hardware](#hardware-readback). |
| Monitor discrete feature | Enabled monitor feature > local `Button` > `ListItem`. | Open and Select only with physical recovery and hardware readback. |
| Link / individual / exclude controls | Eligible monitor cards > `LinkLevelsToggle`, `IndividualDisplaysToggle`, local exclude `ToggleButton`. | Confirm patterns; toggle or expand the exact monitor card. |

**Settings window — Power Display page & monitor configuration.** Start on
`PowerDisplayNavItem` with module enablement and warning dialogs accounted for.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Power Display - enable switch | Selected Power Display page > `Button` `Enable Power Display` (TogglePattern). | Toggle, answer the Enable/Cancel warning dialog, and wait for the lifecycle transition. |
| Flyout visibility checkboxes | Settings flyout options > `CheckBoxes` `Show system tray icon`, `Show profile switcher button`, `Show identify monitors button`. | Toggle and compare file/UI and actual tray/menu separately (profile switcher requires a saved profile). |
| Mouse wheel options | Settings flyout options > `ComboBoxes` `Mouse wheel increment`, `Tray icon mouse wheel mode` > exact ListItem (`1` is not `10`). | Deduplicate by runtime identity, click the scoped option and compare `Get-PtComboBoxSelection` with the saved value. Select then Collapse can change only the label. |
| Activation shortcut | Activation card > `Button` `AutomationId=EditButton` (disambiguate by HelpText). | Use the [shortcut recorder](../guides/shortcut-recorder.md) with `PowerDisplayNavItem` and segments `properties`, `activation_shortcut`; drive physical chords separately. |
| Monitor control visibility | Exact expanded monitor card > local `CheckBox`. | Toggle and handle any warning; hiding a monitor is not disconnecting it. |
| Startup restoration | Prepared hardware/lifecycle > Startup restore `CheckBox` (paired with entry/Exit). | Compare [saved and physical values](#startup-restoration) for both settings. |
| Copy VCP capabilities | Exact Settings monitor card > Details / Copy `Buttons`. | Guard the Settings writer and compare the copied VCP list privately before policy cleanup. This is not diagnostics copy. |

**Settings window — Profiles & Custom VCP mappings.** Resolve profile and mapping rows by
their owned numeric ID or current full label, never by a bare name or ordinal.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Create profile | Settings Profiles (real monitors) > Add profile `Button` > modal `Edit` `ProfileNameTextBox`. | Verify the name, select the exact monitor, toggle feature inclusion separately and set the enabled slider. Save via `PrimaryButton` or cancel via `CloseButton`. |
| Apply profile | Exact owned profile ID > Settings row `ProfileApplyButton` or flyout popup `ProfilesListView` `ListItem`. | Invoke Apply or Select the exact popup item (no extra Save) and independently read hardware. |
| Edit profile | Owned profile row > More > Edit `MenuItem` > name `Edit`. | Check prefilled values, Save or Cancel, then re-resolve by ID. |
| Delete profile | Owned profile row > More > Delete `MenuItem` > profile Delete/Cancel modal. | Confirm caption and selected ID; do not reuse mapping Yes/No locators. |
| Reorder profile | `ProfilesList` > middle of three owned rows > Move up/down `MenuItems` or row drag handle. | Menus commit immediately. Drag by live handle bounds to a realized destination. Elevated menu-only checks do not prove ordinary drag. |
| Open custom mapping editor | `Custom name mappings` Group > `Add mapping` `Text` ancestor `Button`. | Expand/scroll, Invoke, and wait for enabled Edit fields. |
| Fill custom mapping dialog | Owned mapping editor > `VcpCodeComboBox`, `ValueComboBox`, `CustomValueTextBox`, `CustomNameTextBox`. | Select/fill, read back, and Save or Cancel (manual values need no monitor). |
| Edit / delete custom mapping | Current header `Text` (`0xNN` arrow owned name) > bounded two-`Button` Group. | Group Name can be stale after rename. Match action Name/HelpText or corroborate left Edit/right Delete with scoped pixels; stop on ambiguity. Delete uses Yes/No. |

**CLI, Welcome, Light Switch & theme surfaces.** Keep companion and external Windows
surfaces tracked separately from Power Display's own windows.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Power Display CLI | Installed `PowerToys.PowerDisplay.Cli.exe` / shim > native path and current help (not UIA). | Record stdout, stderr and exit code separately; validate typed JSON and sanitized data. |
| Welcome (OOBE) entry | Settings footer > `OOBENavItem` > owned secondary `Power Display` `ListItem`. | Select, wait for Open button, and inspect shortcut pixels rather than assuming a `HotkeyActivation` ID. |
| Light Switch disabled warning | Light Switch page (Power Display disabled) > `InfoBar` `Text` starting `Enable PowerDisplay module`. | Resolve unique full caption and actual visibility; do not make a profile-apply claim. |
| Light Switch profile association | Apply monitor settings expander > each Light/Dark `CheckBox` and adjacent `ComboBox`. | Associate [owned profiles](#light-switch-and-themes) and drive physical shortcut transitions. |
| Theme surfaces | Prepared theme fixture > General Settings / Windows Personalization. | Compare Settings, flyout and both editors separately on existing and freshly opened surfaces. |

## How to observe the results

- Read `settings.json` with `Read-PtSharedFileText` and strict JSON. Under `properties`
  compare `mouse_wheel_increment`, `mouse_wheel_control_mode`, `show_system_tray_icon`,
  `show_profile_switcher`, `show_identify_monitors_button`, `linked_levels_active`,
  `excluded_from_sync_monitor_ids`, `monitors` and `custom_vcp_mappings` as applicable.
  Null/unread is not zero. A manual mapping can be saved without a monitor; observing
  its display name on hardware requires the corresponding capability.
- In `profiles.json`, attribute one new positive `id` from the before/after diff. Use
  `Get-PtPowerDisplayOwnedProfile` with the recorded owned IDs. Match `Name (#id)` and
  row HelpText on `ProfileApplyButton` or `ProfileMoreButton`; re-resolve after edits.
  Preserve `nextId`, `createdDate`, `monitorSettings` and **array order**. Check order
  independently on reopen, in the flyout, CLI `profiles` and both Light Switch pickers.
- Compare each included and omitted profile field independently on the target hardware.
  A saved preference, cached CLI value or UI slider is not hardware evidence.
- [CLI matrices](../release-checklist/power-display.md#command-line) distinguish parse,
  target, capability and confirmation-guard failures; retain stdout/stderr/exit separately.
- CLI `list --json` can return `[]`. Distinguish unavailable provider, missing target
  and parse errors; target resolution may precede range validation. Retain both flag
  positions for missing option values and inspect stderr as well as exit status.

### Condition recording

Poll structural readiness separately from expected results. Missing a fast scanning state
is not proof of failure. Use [passive scoped capture](../guides/helper-workflow.md) for flyouts.
Record each checklist matrix row under the existing child ID with `Add-PtVerificationObservation`:
put dimensions, monitor alias, before/action/after readings, observer, limitations and
evidence in `-Detail`. Review all rows before judgment. One WMI result cannot cover
DDC/CI, different input routes or other displays.

### Hardware readback

Before activation, privately match the CLI and UI monitor to the complete WMI instance
in `root\WMI` (`WmiMonitorBrightness`), using `ConvertTo-PtPowerDisplayMonitorId` when
the app is stopped. Model/EDID alone is insufficient. `Get-PtPowerDisplayWmiBrightness`
returns brightness, levels and time; use `-ExpectedInstanceName` on subsequent reads.
Zero is valid. Reject ambiguous, inactive or missing targets. Report aliases, not device IDs.

Choose a safe distinct advertised level and account for linked/excluded panels. Sample
after one completed gesture, retaining actual timed readings even if unchanged. Restore
through the UI and independently reread the same instance before releasing controls.
DDC, native ranges and other features need their own independent observer and recovery
route. Never risk the only remote-control display or simulate support by editing JSON.

### Startup restoration

For each restore setting, choose a safe value A through Power Display. Verify hardware,
then the matching `monitor_state.json` entry. Use tray Exit and verify process exit.
Change hardware to B via Windows brightness or an authorized physical OSD while the app
is stopped; confirm the file still says A. Start normally and sample hardware through
discovery. Keep the run's original value separate. For final-save coverage, exit directly
after the edit without waiting for debounce. Failed reads and fault injection need isolated fixtures.

### Light Switch and themes

Preserve companion lifetime, schedule, binding, Windows app/system themes, PowerToys
theme and hardware. Isolate competing schedules only with authorization. Associate two
owned IDs with different safe levels. Check `enableDarkModeProfile`, `enableLightModeProfile`,
`darkModeProfileId` and `lightModeProfileId` under `properties` (`.value`), not legacy names.
Observe theme and hardware after each physical shortcut transition. Recheck after renaming
or moving a profile. Delete only an owned association target and observe reference clearing.
Restore associations before deleting remaining fixtures. Theme restoration may itself
apply a profile; recheck hardware afterward. Locale testing requires a separately safe
[Runner restart](../guides/module-lifecycle.md#full-powertoys-restart).

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| No process/monitor/editor | Check entry scope, recovery markers and actual capability. Add profile needs monitor rows. | Enabled state is not readiness; never seed support in JSON. |
| Input guard or navigation fails | Check [Settings identity](#settings-and-process-ownership), foreground integrity and fresh physical bounds. | No forced activation/elevation or assumed RDP cause. |
| Tray popup has zero foreground | Preserve physical refusal; inspect native owned MenuItem separately. | Invoke may work, but is not physical input proof. |
| Stale tray entries | Retain counts, bounded product-only hover, re-enumerate; allow ~2s settle after toggling `Show system tray icon` before checking tray absence. | Stale duplicates alone do not prove a lifecycle defect. |
| Refresh MenuFlyout invisible under `-a` | `RefreshMenuButton` opens `RefreshButton`/`IdentifyButton` in a separate popup HWND owned by `PowerToys.PowerDisplay.exe`; enumerate all visible HWNDs of that PID rather than `-a PowerToys.PowerDisplay` (which can pick a hidden host). | Missing match on `-a` is a multi-HWND target bug, not a missing menu. |
| Navigation item or OOBE footer lookup fails | Expand `InputOutputNavItem` before resolving `PowerDisplayNavItem`; activate footer `OOBENavItem` via `click` (no InvokePattern). | Collapsed nav groups and display-only footer items are WinUI patterns, not missing pages. |
| CLI `--json` after missing option value | On `0.103.3431.0`, `set --brightness --json` lets `--brightness` consume `--json` and emits plain human stderr text (`exit 7`) instead of JSON Lines (`PD-CLI-JSON.parse-error`). | Product CLI defect; keep both flag positions distinct rather than averaging with `--json set --brightness`. |
| UI/file/hardware disagree | Keep all readings; use committed choices and exact target/observer. | Accepted input/cache values are not hardware success; do not repeat until favorable. |
| Refresh/picker hides parent | Same-process visibility check, ordinary reopen, fresh controls. | Hidden is not exited or failed discovery. |
| Duplicate/stale row name | Resolve current owned numeric ID/full label and row HelpText. | Bare name, ordinal or recycled Group.Name is not identity. |
| Disabled shortcut editor at cleanup | Restore/verify before disable; no redundant late UI restore. | JSON equality alone does not certify UI restoration. |
| Snapshot/restore fails | Check [selected files](#resource-inventory), attributed writers and original receipts. | No live-log shutdown, conflict overwrite or retrospective PASS. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Owned process | Standalone | Exact launch/sibling receipt | Tracked tray Exit | Exact process/icon/service gone |
| Selected files/global state | Before launch/edit | Module `settings.json`, `profiles.json`, `monitor_state.json`, general settings and affected `LightSwitch\settings.json` | Quiescent guarded rollback | Original bytes/existence/enablement |
| Settings/desktop | Any UI | Borrowed snapshots before navigation/input | Existing paired restore; close only owned windows | Original identity/page/placement/pointer |
| Owned Explorer | Focus/hotkeys | Stable creation-time foreground before WinUI interaction | `Remove-PtExplorerFixture` | Both creation/run desktop baselines; owned folder/window absent |
| Hardware | Hardware cases | [Independent pre-startup values](#hardware-readback) and recovery route | Restore while controls live | Same instance's original readings |
| Profiles/mappings | CRUD/application | Owned IDs, original order/references | Associations before owned-row deletion; guarded file restore | Original semantics/bytes/hardware |
| Light Switch/theme | Integration | [Companion baseline](#light-switch-and-themes) | Restore bindings/schedule/IDs/themes/lifetime | Original state and final hardware |
| Layout receipt | Input | Persist `Get-PtKeyboardLayoutSnapshot` for the original foreground before input | Guarded restore after desktop | Same target and layout; no IME composition claim |
| Clipboard | Capability copy | [Shared clipboard policy](../guides/clipboard-guard.md) | Complete before provider release | Verify the declared disposition |

### Helper boundaries

Keep original receipts private outside the archive. Use `Get-PtFileSetSnapshot` and
`Restore-PtFileSetSnapshot` for [selected paths](../guides/directory-snapshots.md#selected-file-preservation)
when live logs share the root. Include absence and known owned post-state; never treat
recovery markers or logs as owned changes. On resume load the original plan and receipts.
File rollback cannot restore hardware; the WMI helper is read-only.

### Restoration order

1. Cancel drafts. Restore hardware while controls are available, then profile associations,
   order and options. Use `Restore-PtShortcutSnapshot` and check HelpText and activation
   before disabling the editor. Complete clipboard cleanup before releasing its provider.
2. Exit only owned writers, retain attributed post-state, restore guarded files and
   original lifetime/enablement. Account for all final startup and theme writes.
3. Restore [borrowed Settings](../guides/session-safety.md#borrow-settings-before-navigation),
   the pointer before owned fixture closure, and the original desktop. Verify the template's
   later Settings restore is a no-op. Use `Restore-PtKeyboardLayoutSnapshot` only for
   known owned post-layouts and profiles; never replace a missing original.

### Restoration verification

Compare every touched resource against its original baseline after the final writer:
files/existence, enablement, hardware, process/popups, borrowed identities and desktop.
Separate retained logs; preserve conflicts rather than replacing the baseline.

## References

- `scripts\pt-power-display.ps1` supplies WMI readings and owned profile selection.
- [Session safety](../guides/session-safety.md), [module lifecycle](../guides/module-lifecycle.md)
  and [recording workflow](../guides/recording-workflow.md).
