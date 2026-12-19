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
Check recovery markers and startup flags: launch itself can probe/restore hardware.

| Intent | Route |
|---|---|
| Settings | Snapshot before navigation; realize/select `PowerDisplayNavItem`, then use the module switch/warning or **Open Power Display** button. |
| Quick Access | Actual module entry with Runner active, not direct launch. |
| Shortcut | Compatible foreground, current chord, observed visibility change. |
| Tray | Exact Power Display Button in taskbar/overflow; click and verify foreground. |
| Standalone | Absent instance, owned GUI launch without arguments; no Runner startup. |
| Diagnosis | `PowerDisplay.Toggle`, not a physical-entry substitute. |
| CLI | Installed executable/current help; unavailable provider is not auto-started. |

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
See [Settings readiness](../power-display-fixtures.md#borrowed-runner-and-settings) for
native geometry, brokered ownership, foreground integrity and adaptive navigation.

**Power Display flyout & tray icon.** Resolve the settled content host HWND (not a hidden
same-class owner) and guard foreground before physical input.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Open refresh menu | Settled flyout host > right footer > `Button` left of `SettingsBtn` (not Link or Profile controls). | Follow the [footer recipe](../power-display-fixtures.md#flyout-footer-and-hidden-owner) with scoped Invoke. |
| Refresh monitors | Open refresh menu > `MenuItem` `AutomationId=RefreshButton`. | Invoke once and observe settled discovery. Reopen a hidden resident host without repeating Refresh. |
| Identify monitors | Open refresh menu (with hardware) > `MenuItem` `AutomationId=IdentifyButton`. | Invoke and observe monitor overlays separately. |
| Dismiss flyout | Actual foreground flyout > exact HWND. | Guard foreground, send `Send-PtChord -Hwnd $hwnd -Key 0x1B`, and verify hidden/resident state. |
| Open flyout from tray | Taskbar / owned overflow > `Button` `Name=Power Display`. | Locate with `Find-PtRunnerTrayControl`, physically click, and verify foreground. |
| Open tray context menu | Visible tray icon (flyout not covering it) > fresh `Button`. | Guarded right-click; resolve the module-owned `#32768` menu. |
| Tray Exit | Owned native `#32768` menu > `MenuItem` `Name=Exit`. | Use supported Invoke inside `Stop-PtOwnedProcess` after registering sibling windows. |
| Open Settings from flyout | Flyout footer > `Button` `AutomationId=SettingsBtn`. | Declare ownership and side effects before invoking. |
| Monitor feature slider | Exact monitor card (linking accounted for) > local feature `Slider`. | Follow the [WMI recipe](../power-display-fixtures.md#wmi-brightness) with physical input and independent hardware readback. |
| Monitor discrete feature | Enabled monitor feature > local `Button` > `ListItem`. | Open and Select only with physical recovery and hardware readback. |
| Link / individual / exclude controls | Eligible monitor cards > `LinkLevelsToggle`, `IndividualDisplaysToggle`, local exclude `ToggleButton`. | Confirm patterns; toggle or expand the exact monitor card. |

**Settings window — Power Display page & monitor configuration.** Start on
`PowerDisplayNavItem` with module enablement and warning dialogs accounted for.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Power Display - enable switch | Selected Power Display page > `Button` `Enable Power Display` (TogglePattern). | Toggle, answer the Enable/Cancel warning dialog, and wait for the lifecycle transition. |
| Flyout visibility checkboxes | Settings flyout options > `CheckBoxes` `Show system tray icon`, `Show profile switcher button`, `Show identify monitors button`. | Toggle and compare file/UI and actual tray/menu separately (profile switcher requires a saved profile). |
| Mouse wheel options | Settings flyout options > `ComboBoxes` `Mouse wheel increment`, `Tray icon mouse wheel mode`. | Follow the [committed-choice recipe](../power-display-fixtures.md#committing-settings-choices), not selection-only readback. |
| Activation shortcut | Activation card > `Button` `AutomationId=EditButton` (disambiguate by HelpText). | Use the [shortcut recorder](../shortcut-recorder.md) with `PowerDisplayNavItem` and segments `properties`, `activation_shortcut`; drive physical chords separately. |
| Monitor control visibility | Exact expanded monitor card > local `CheckBox`. | Toggle and handle any warning; hiding a monitor is not disconnecting it. |
| Startup restoration | Prepared hardware/lifecycle > Startup restore `CheckBox` (paired with entry/Exit). | Follow the [differential recipe](../power-display-fixtures.md#differential-startup-restoration), comparing saved value A versus physical value B. |
| Copy VCP capabilities | Exact Settings monitor card > Details / Copy `Buttons`. | Use the complete clipboard guard; this copies the VCP list, not diagnostics. |

**Settings window — Profiles & Custom VCP mappings.** Resolve profile and mapping rows by
their owned numeric ID or current full label, never by a bare name or ordinal.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Create profile | Settings Profiles (real monitors) > Add profile `Button` > modal `Edit` `ProfileNameTextBox`. | Follow the [editor recipe](../power-display-fixtures.md#owned-monitor-profiles), then Save or Cancel. |
| Apply profile | Exact owned profile ID > Settings row `ProfileApplyButton` or flyout popup `ProfilesListView` `ListItem`. | Invoke Apply or Select the exact popup item (no extra Save) and independently read hardware. |
| Edit profile | Owned profile row > More > Edit `MenuItem` > name `Edit`. | Follow the editor recipe, Save or Cancel, and re-resolve by ID. |
| Delete profile | Owned profile row > More > Delete `MenuItem` > profile Delete/Cancel modal. | Confirm caption and selected ID; do not reuse mapping Yes/No locators. |
| Reorder profile | `ProfilesList` > owned row by current display name/ID > Move up/down `MenuItems` or row drag handle. | Follow the [ordering recipe](../power-display-fixtures.md#profile-order-and-consumers); menus commit immediately, drag uses live bounds. |
| Open custom mapping editor | `Custom name mappings` Group > `Add mapping` `Text` ancestor `Button`. | Expand/scroll, Invoke, and wait for enabled Edit fields. |
| Fill custom mapping dialog | Owned mapping editor > `VcpCodeComboBox`, `ValueComboBox`, `CustomValueTextBox`, `CustomNameTextBox`. | Select/fill, read back, and Save or Cancel (manual values need no monitor). |
| Edit / delete custom mapping | Exact owned current mapping card > header `Text` > bounded two-`Button` Group. | Follow the [card recipe](../power-display-fixtures.md#resolving-owned-mapping-cards); Delete uses Yes/No, not editor Save/Cancel. |

**CLI, Welcome, Light Switch & theme surfaces.** Keep companion and external Windows
surfaces tracked separately from Power Display's own windows.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Power Display CLI | Installed `PowerToys.PowerDisplay.Cli.exe` / shim > native path and current help (not UIA). | Record stdout, stderr and exit code separately; validate typed JSON and sanitized data. |
| Welcome (OOBE) entry | Settings footer > `OOBENavItem` > owned secondary `Power Display` `ListItem`. | Select, wait for Open button, and inspect shortcut pixels rather than assuming a `HotkeyActivation` ID. |
| Light Switch disabled warning | Light Switch page (Power Display disabled) > `InfoBar` `Text` starting `Enable PowerDisplay module`. | Resolve unique full caption and actual visibility; do not make a profile-apply claim. |
| Light Switch profile association | Prepared Light Switch companion > Light/Dark `ComboBoxes` and `CheckBoxes`. | Follow the [integration recipe](../power-display-fixtures.md#light-switch-integration) with owned IDs and actual shortcut transitions. |
| Theme surfaces | Prepared theme fixture > General Settings / Windows Personalization. | Follow the [surface recipe](../power-display-fixtures.md#theme-surfaces), observing each actual surface separately. |

## How to observe the results

- Read live files with `Read-PtSharedFileText` and strict JSON; [field shapes](../power-display-fixtures.md#module-data-read-outs)
  are data paths, not UI selectors. Null/unread is not zero.
- Profiles use positive `id`, `createdDate`, `monitorSettings` and **array order**,
  not a per-profile `order` property. The owned-ID helper never selects by name/position.
- WMI reads use complete canonical monitor identity, not EDID/model alone. Keep IDs
  private and project only owned aliases, numeric values and timestamps into evidence.
- [CLI matrices](../release-checklist/power-display.md#command-line) distinguish parse,
  target, capability and confirmation-guard failures; retain stdout/stderr/exit separately.
- Configuration, cached CLI state, pixels and independent hardware are separate observations.
  Theme sources and each actual surface also require separate read-outs.

### Observation rules

Poll structural readiness separately from expected results. Missing a fast scanning state
is not proof of failure. Use the [condition recording recipe](../power-display-fixtures.md#condition-recording)
to retain each matrix row without adding inventory fields or auto-generating verdicts.
[Passive scoped capture](../helper-workflow.md) avoids refocusing popups; check
foreground/geometry before and after. Images remain candidates until accepted.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| No process/monitor/editor | Check entry scope, recovery markers and actual capability. Add profile needs monitor rows. | Enabled state is not readiness; never seed support in JSON. |
| Input guard or navigation fails | Use [Settings readiness](../power-display-fixtures.md#borrowed-runner-and-settings) and fresh physical bounds. | No forced activation/elevation or assumed RDP cause. |
| Tray popup has zero foreground | Preserve physical refusal; inspect native owned MenuItem separately. | Invoke may work, but is not physical input proof. |
| Stale tray entries | Retain counts, bounded product-only hover, re-enumerate; allow ~2s settle after toggling `Show system tray icon` before checking tray absence. | Stale duplicates alone do not prove a lifecycle defect. |
| Refresh MenuFlyout invisible under `-a` | `RefreshMenuButton` opens `RefreshButton`/`IdentifyButton` in a separate popup HWND owned by `PowerToys.PowerDisplay.exe`; enumerate all visible HWNDs of that PID rather than `-a PowerToys.PowerDisplay` (which can pick a hidden host). | Missing match on `-a` is a multi-HWND target bug, not a missing menu. |
| Navigation item or OOBE footer lookup fails | Expand `InputOutputNavItem` before resolving `PowerDisplayNavItem`; activate footer `OOBENavItem` via `click` (no InvokePattern). | Collapsed nav groups and display-only footer items are WinUI patterns, not missing pages. |
| CLI `--json` after missing option value | On `0.103.3431.0`, `set --brightness --json` lets `--brightness` consume `--json` and emits plain human stderr text (`exit 7`) instead of JSON Lines (`PD-CLI-JSON.parse-error`). | Product CLI defect; keep both flag positions distinct rather than averaging with `--json set --brightness`. |
| UI/file/hardware disagree | Keep all readings; use committed choices and exact target/observer. | Accepted input/cache values are not hardware success; do not repeat until favorable. |
| Refresh/picker hides parent | Same-process visibility check, ordinary reopen, fresh controls. | Hidden is not exited or failed discovery. |
| Duplicate/stale row name | Resolve current owned numeric ID/full label and row HelpText. | Bare name, ordinal or recycled Group.Name is not identity. |
| Disabled shortcut editor at cleanup | Restore/verify before disable; no redundant late UI restore. | JSON equality alone does not certify UI restoration. |
| Snapshot/restore fails | [Selected paths](../power-display-fixtures.md#files-and-hardware), attributed writers and original receipts. | No live-log shutdown, conflict overwrite or retrospective PASS. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Owned process | Standalone | Exact launch/sibling receipt | Tracked tray Exit | Exact process/icon/service gone |
| Selected files/global state | Launch/edit | [Private originals](../power-display-fixtures.md#files-and-hardware), existence and owned effects | Quiescent guarded rollback | Original bytes/existence/enablement |
| Settings/desktop | Any UI | Borrowed snapshots before navigation/input | Existing paired restore; close only owned windows | Original identity/page/placement/pointer |
| Owned Explorer | Focus/hotkeys | Stable creation-time foreground before WinUI interaction | `Remove-PtExplorerFixture` | Both creation/run desktop baselines; owned folder/window absent |
| Hardware | Hardware cases | [Independent pre-startup values](../power-display-fixtures.md#wmi-brightness) | Restore while controls live | Same instance's original readings |
| Profiles/mappings | CRUD/application | Owned IDs, original order/references | Associations before owned-row deletion; guarded file restore | Original semantics/bytes/hardware |
| Light Switch/theme | Integration | [Companion baseline](../power-display-fixtures.md#light-switch-integration) | Restore bindings/schedule/IDs/themes/lifetime | Original state and final hardware |
| Layout receipt | Input | [Persisted original](../power-display-fixtures.md#module-restoration-receipts) | Guarded restore after desktop | Same target/numeric layout; no IME claim |
| Clipboard keeper | Capability copy | Complete original formats | Shared keeper before release | Every original format |

### Helper boundaries

Use the [fixture guide](../power-display-fixtures.md) and unchanged shared resource APIs.
The module adapter only reads WMI/selects owned IDs; it neither writes hardware nor owns
resources. File rollback cannot restore physical values. No fault/OSD rescue is supplied.

### Restoration order

1. Restore hardware, associations/order, shortcut/UI and options while controls are enabled;
   cancel drafts and restore clipboard.
2. Quiesce authorized writers, retain attributed post-state, guardedly restore files and
   original lifetime/enablement; account for final startup/theme writes.
3. Explicitly restore registered Settings and desktop, then the persisted original layout
   from known owned post-layouts. Require the template's later Settings restore to be a
   checked no-op. Follow [release order](../power-display-fixtures.md#release-and-verify).

### Restoration verification

Compare every touched resource against its original baseline after the final writer:
files/existence, enablement, hardware, process/popups, borrowed identities and desktop.
Separate retained logs; preserve conflicts rather than replacing the baseline.
