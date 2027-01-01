# Awake - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / source | `Awake`; `src\modules\awake` |
| Runtime | `PowerToys.Awake.exe` beside installed Runner; native tray menu and flyout, one thread with a message loop |
| Settings UI | WinUI `PowerToys.Settings.exe`; `AwakeNavItem` under `SystemToolsNavItem` |
| Preferences | `%LOCALAPPDATA%\Microsoft\PowerToys\Awake\settings.json`; parent `settings.json`: `enabled.Awake` |
| Log | `%LOCALAPPDATA%\Microsoft\PowerToys\Awake\Logs\awake-log_<date>.log`, also for Runner's side of Awake |
| Lifecycle | Enabled: resident even when passive. Disabled: exits. Integrated and standalone share a singleton mutex; a later start without `--pid`, `--use-parent-pid` or `--use-pt-config` changes the mode of the running one and returns |
| Entry distinction | Integrated: Settings/tray, or the activation shortcut that Runner registers, Win+Ctrl+Shift+A by default. Standalone: arguments, or `--use-pt-config` to watch preferences |
| Exit signal | `Local\PowerToysAwakeExitEvent-c0d5e305-35fc-4fb5-83ec-f6070cfaf7fe`: shutdown only; never use on borrowed integrated Awake to create a CLI fixture |

Discovery-stage guidance, not acceptance. Use the [checklist](../release-checklist/awake.md); source-derived routes still need live confirmation.

## Entry paths

Complete [preflight](../guides/pre-flight.md) and [preservation](#fixtures-and-restoration)
**before navigation**. Choose the route required by the assertion.

| Intent | Route / destination |
|---|---|
| Settings | Invoke `AwakeNavItem`; expand System Tools if needed |
| Notification area | Physically click Awake's icon, not Runner's |
| Activation shortcut | Send the physical chord, Win+Ctrl+Shift+A by default |
| CLI | Disable integrated Awake and confirm absence before resident CLI launch; help/error parsing needs no disable |
| Command Palette | Preserve palette/provider state; use shipped PowerToys extension commands |

## UI state-transition map

Settings and tray/console surfaces can coexist. Landmarks do not prove effective power requests.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Settings / disabled | Enable, policy permits | Settings / enabled | Usable behavior controls; resident process |
| Settings / enabled | Disable | Settings / disabled | Disabled behavior controls; process exits |
| Settings / enabled | Select passive | Passive integrated | Screen disabled; duration/date hidden |
| Settings / enabled | Select indefinite | Indefinite integrated | Usable mode/screen controls |
| Settings / enabled | Select interval | Timed integrated | Hours/Minutes card |
| Settings / enabled | Select expiration | Expiration integrated | Date/time picker cards |
| Passive integrated | Scheduled time begins | Expiration integrated | Date/time picker cards with the scheduled end |
| Passive integrated | A listed app runs; Awake looks once a minute | App integrated | Mode `Keep awake while an app runs` |
| Timed integrated | Countdown completes | Passive integrated | Passive selector; process stays resident |
| Expiration integrated | Deadline completes | Passive integrated | Passive selector; process stays resident |
| Settings / enabled | Left-click Awake icon | Flyout | Awake-owned `Awake.Flyout` window in the foreground |
| Settings / enabled | Activation shortcut | Flyout | The same window at the end of the taskbar; `Start` or `Stop` has the focus |
| Flyout | `Custom duration`, `Until a time of day`, `While an app runs` or `When done` | Page of the flyout | `Back` button and the heading of the page |
| Flyout | Escape on the first page, the activation shortcut, a click elsewhere or on the icon | Settings / enabled | Flyout window absent |
| Settings / enabled | Right-click Awake icon | Integrated tray menu | Awake-owned `#32768`; screen disabled when passive |
| Integrated tray menu | Select mode / guarded Escape | Settings / enabled | Menu absent |
| No Awake process | Owned valid CLI launch | Standalone active | Owned process; mode-dependent console/tray |
| Standalone active | Timer/deadline/target ends or user Exit | No Awake process | Exact generation gone |

## Control locator and interaction index

The first column identifies the control for a human; English labels are localization hints,
not locale-independent selectors. Use [shared helpers](../guides/helper-workflow.md), exact HWNDs
and fresh localized selectors; `x:Uid` is not an AutomationId, and persistence is not
runtime evidence. `>` describes a scoped search, not executable CSS or a guaranteed
direct-child relationship; require a unique match and re-resolve after transitions.

**Settings window (Awake page & expiration pickers).** Start on the preserved main Settings
window (`AwakeNavItem` under `SystemToolsNavItem`). Dependent controls require Awake to be
enabled; keep tray menus closed before changing enablement.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Awake navigation item | Preserved main Settings rail > `SystemToolsNavItem` > `AutomationId=AwakeNavItem`. | Expand System Tools if needed, Invoke, and wait for `AwakeEnableSettingsCard`. |
| Awake - enable switch | Awake page (menus closed) > `AwakeEnableSettingsCard` > `ClassName=ToggleSwitch`, `Name=Awake`. | Toggle explicitly on/off using the Resident lifecycle adapter and verify fresh process identity. |
| Mode | Enabled Awake page > `AwakeModeSettingsCard` > `ControlType=ComboBox`, `Name=Mode`. | Use `Select-PtComboBoxItem` with `-Hwnd`, `-ControlName Mode`, `-WithinAutomationId AwakeModeSettingsCard`, and `-ItemName` from live options. |
| Activation shortcut | Enabled Awake page > `AwakeActivationShortcutSettingsCard` > `EditButton`; dialog > `PrimaryButton` / `CloseButton`. | Change it with the [shortcut recorder](../guides/shortcut-recorder.md) and the property segments `@('properties','activationShortcut')`. That refuses a shortcut that is not in the settings file yet, or empty: record it with guarded keys then, and Save. `Reset` restores Win+Ctrl+Shift+A, and `Clear` leaves no shortcut. |
| Keep screen on | Enabled, non-passive Awake page > `ClassName=ToggleSwitch`, `Name=Keep screen on`. | Use scoped `--action toggle-on` / `toggle-off` and reread state. |
| When done | Enabled Awake page > `AwakeEndActionSettingsCard` > `ClassName=ComboBox`. | Select by item name. Anything but "Use the selected power plan" signs out, sleeps, shuts down or restarts the computer when an interval or date ends: only on a dedicated recoverable fixture. One minute before, the tray icon shows a notification; selecting it turns Awake off. |
| Allow sleep on battery power | Enabled Awake page > `AwakeAllowSleepOnBatterySettingsCard` > `ClassName=ToggleSwitch`. Only on a computer with a battery. | Use scoped `--action toggle-on` / `toggle-off`. Shows an effect only on hardware that runs on battery. |
| Keep awake when the lid is closed | Enabled Awake page > `AwakeKeepAwakeWithLidClosedSettingsCard` > `ClassName=ToggleSwitch`. Only on a computer with a lid, and not where a policy says what closing it does. | Use scoped `--action toggle-on` / `toggle-off`. While Awake is on, `powercfg /qh SCHEME_CURRENT SUB_BUTTONS LIDACTION` then reads 0 twice, or only for the plugged-in computer with "Allow sleep on battery power" on. Awake keeps the original actions in the value `AwakeLidActions` of `HKCU\Software\Microsoft\PowerToys`. While "Allow sleep on battery power" is off, there is a warning below; its button "Allow sleep on battery" turns that on. |
| Turn off when Windows restarts | Enabled Awake page > `AwakeTurnOffAtRestartSettingsCard` > `ClassName=ToggleSwitch`. | Use scoped `--action toggle-on` / `toggle-off`. Awake notes the Windows session in the volatile key `HKCU\Software\Microsoft\PowerToys\AwakeSession`; without the key, its next start is the first one after signing in. |
| Interval Hours / Minutes | Timed integrated mode > `AwakeIntervalSettingsCard` > NumberBox edits matched by Hours / Minutes labels. | Use supported SetValue and focus the other edit to commit; resolve numeric readback separately. |
| Show system tray icon | Enabled Awake page > `AwakeShowTrayIconSettingsCard` > `ClassName=ToggleSwitch`. | Use scoped `--action toggle-on` / `toggle-off`; open the tray overflow before concluding that there is no icon. |
| Turn on or off with a left-click | Enabled Awake page > `AwakeToggleOnLeftClickSettingsCard` > `ClassName=ToggleSwitch`. | Needs a visible tray icon. Use scoped `--action toggle-on` / `toggle-off`; afterwards only a right-click opens the tray menu. |
| Interval presets | Enabled Awake page > `AwakeTrayTimesSettingsExpander` > `AddTrayTimeButton`; its flyout has Hours / Minutes edits and `AddTrayTimeConfirmButton`. | Commit each edit by focusing the other one, then Invoke. The delete buttons share a name; their HelpText is the interval. |
| Schedule | Enabled Awake page > `AwakeScheduleSettingsExpander` > `ClassName=ToggleSwitch`, `Name=Schedule`. | Use scoped `--action toggle-on` / `toggle-off`; turning it on also opens the expander. During a scheduled time, that starts Awake at once. |
| Schedule start / end picker button | Expanded schedule, turned on > `AwakeScheduleStartSettingsCard` / `AwakeScheduleEndSettingsCard` > unique `AutomationId=FlyoutButton`. | As for the expiration time. |
| Schedule day | Expanded schedule, turned on > `AwakeScheduleDaysSettingsCard` > `ClassName=ToggleButton` with the full name of the day. | Toggle; the state is in `ToggleState`. |
| Apps | Enabled Awake page > `AwakeAppsSettingsExpander` > `AddAppButton`; its flyout has the editable combo box `NewApp` and `AddAppConfirmButton`. | Set the text of `EditableText` or select a running app, then Invoke. The delete buttons share a name; their HelpText is the app. |
| Expiration date / time picker button | Expiration mode (rollback proven) > `AwakeExpirationSettingsExpanderDate` / `AwakeExpirationSettingsExpanderTime` > unique `AutomationId=FlyoutButton`. | Invoke and rediscover the owned date/time popup. |
| Expiration date / time popup | Owned date/time popup > `YearLoopingSelector` / `HourLoopingSelector` (`Class=LoopingSelectorItem`) and `AcceptButton`. | Discover day/month/minute parts, select, verify `IsSelected`, and Accept (source-derived; confirm live). |

**Notification area, flyout & tray menu.** Target Awake's own icon, `Awake.Flyout` window and `#32768` menu, never Runner's.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Awake tray icon | `Shell_TrayWnd` / `TopLevelWindowForOverflowXamlIsland` > `ControlType=Button`, Name starting `PowerToys Awake`. | Locate via `Find-PtRunnerTrayControl` without `-RunnerIcon`; open overflow chevron only if needed. |
| Open Awake flyout | Visible unoccluded Awake tray icon > exact Name/owner and Awake generation. | Use a scoped left click and await the Awake-owned visible `Awake.Flyout` window. A second click closes it. |
| Flyout mode / interval | `Awake.Flyout` > `ControlType=RadioButton` with current caption; the state follows the chosen tile, as in `1 hour: Awake, Until 6:40 PM`. | Physical click or Space/Enter. Intervals act at once; `Custom duration`, `Until a time of day` and `While an app runs` open a page. |
| Flyout options | `Awake.Flyout` > `ControlType=CheckBox`, Name starting with the text below it, such as `Screen on: `. | Physical click or Space. The screen options are disabled while passive. |
| Flyout wheels | Page of the flyout > `ControlType=Button`, Name starting with the current value, such as `1 hour, `. | Up/Down, the mouse wheel, digits or a click on a row; Enter starts. The Name changes with the value: re-resolve. |
| Flyout `Start` / `Stop` / `Settings` / `Back` / `When done` | `Awake.Flyout` > `ControlType=Button` with current caption; the state follows the first two, as in `Start: Off`, and the chosen action the last one. | `Start` is indefinite. Re-resolve after every page change. |
| Turn off screen now | `Awake.Flyout` > `ControlType=Button` with that Name, or the entry of the tray menu. | Enabled while Awake keeps the computer awake. The screen goes off a second after the last input; any further input, also from automation, turns it on again. |
| Flyout tooltip | Awake-owned visible `ControlType=ToolTip`, by its text. | Appears while the mouse rests on a button without a text, on an option or on `When done`. |
| Open Awake tray menu | Visible unoccluded Awake tray icon > exact Name/owner and Awake generation. | Use `Invoke-PtRunnerTrayRightClick` and await the Awake-owned `#32768` menu. |
| Tray menu / submenu item | Awake-owned `#32768` menu/submenu > `ControlType=MenuItem` with current caption. | Use guarded physical click (native Invoke failed in testing); rediscover submenus and never send `WM_COMMAND`. |
| Dismiss tray menu | Run-opened menu with same-generation foreground > exact foreground HWND and owned visible `#32768`. | Guard both, recheck foreground before `Send-PtChord -Key 0x1B` (never activate hidden owner), verify absence, close owned overflow, and restore desktop. |

**CLI, power-request observation & external integration.** Ensure integrated Awake is
disabled and absent before resident standalone CLI launches.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Awake CLI executable | Installed `PowerToys.Awake.exe`, or `bin\PowerToys.Awake.CLI.exe`, which waits for it, with actual token (resident singleton absent; readable owned terminal for text assertions). | Run with explicit arguments and distinguish direct vs. indirect tracking per fixture limits. |
| System power requests | Controlled inactive/active states > native power query (not UIA). | Call `Get-PtAwakePowerObservation -ProcessIdentity` for live Awake; omit `-ProcessIdentity` only when absence is established. |
| PowerToys extension commands | PowerToys Command Palette page > Awake Settings / status / mode commands. | Invoke, refresh, and compare Settings and runtime separately; no service/JSON substitute. |

## How to observe the results

- `Read-PtSharedFileText` preserves writer sharing. Plain fields under `properties` are `mode`,
  `keepDisplayOn`, `intervalHours`, `intervalMinutes`, `expirationDateTime`, `customTrayTimes`,
  `useSchedule`, `scheduleStart`, `scheduleEnd` (minutes after midnight), `scheduleDays` (Sunday 1,
  Monday 2, Tuesday 4 and so on), `scheduleSkippedUntil` (after a choice during a scheduled time) and
  `apps`; there are no `.value` wrappers. Modes: passive 0, indefinite 1, timed 2, expiration 3, app 4.
- Tray text advertises state; flags are **system-wide**. Controlled inactive/active differences,
  not unrelated requests, support attribution. Neither proves physical sleep/display prevention.
- `powercfg /query` compares the power plan; `/requests` needs elevation.
- Timestamp commit/toggle/completion separately; do not reset the clock after toggling.
  Keep Settings/tray paths distinct. Integrated expiry stays resident.
- Capture scoped surfaces, menus passively (`-WindowIdentity`); check occlusion.
  Images are evidence candidates, not accepted visual references.
- An `Edit Hours`/`Minutes` numeric query can return Missing despite successful editing.
  Preserve that error; fresh readable Settings pixels plus file/runtime observations can establish
  the displayed duration, not a successful UIA read or an unperformed edit.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| CLI exits immediately | A running Awake has taken over the mode, or rejected a process binding; disable integrated through Settings for a standalone one | Neither is evidence for the standalone modes |
| Indefinite, app or screen controls stay disabled | Settings then says that some settings are managed. Read `AllowAwakeIndefiniteMode` and `AllowAwakeKeepScreenOn` below `Software\Policies\PowerToys` of the computer and of the user | A policy on the machine is no product defect |
| Native menu Invoke fails | Resolve fresh row bounds; verify menu/foreground generation and native hit-test to menu. Recheck identities, bounds, pointer, hit-test and held buttons before down/up; release in `finally`. On `0.103.3431.0`, integrated Awake exposes `Keep awake indefinitely`, `Off (keep using the selected power plan)`, `Keep screen on`, and `Allow screen to turn off while locked` as **direct top-level items** (no `Mode` submenu), while default durations (`30 minutes`, `1 hour`, `2 hours`) live under the **`Keep awake on interval`** submenu. | Proven integrated row/submenu path; querying a non-existent `Mode` or `Keep awake temporarily` parent is a driver bug. |
| Menu / hidden-target refusal | The hidden owner has the foreground while the menu is open; use guarded Escape above, not Settings focus | Stop input if exact identity/foreground changes |
| Config CLI controls disabled | Behavior binds to `ViewModel.IsEnabled`; standalone cannot enable it | Known checklist reload conflict; no JSON/singleton bypass |
| `ES_DISPLAY_REQUIRED` absent while `keepDisplayOn=true` | Verify session attachment (`pt-session-diagnose.ps1`): on a disconnected RDP session (`STATE=Disc`, `Display WinDisc`), Windows/Awake suppresses `ES_DISPLAY_REQUIRED` (`Flags=1` instead of `3`) while keeping `ES_SYSTEM_REQUIRED`. Retest `DisplayRequired=True` (`Flags=3`) on an attached interactive desktop. | Suppressed display flag on `WinDisc` is `BLK-ENV`, not a product defect. |
| Screen toggle moves deadline | Compare recorded commit/toggle/completion with untouched countdown. | Eventual expiry is insufficient; timer reset/extension on display toggle is a genuine product defect. |
| Files match but UI differs | State-dependent UI restoration below, then guarded bytes/cache readback | No borrowed-window restart loop |
| Picker loses seconds/offset | Prove exact file/cache rollback before editing | Missing restoration support; do not normalize originals |
| Passive flags remain set | Check independent baseline/other owners where permitted | Global flags are not per-process |
| Missing lock/resume/hardware | Preserve conditions; continue independent cases | Do not lock/suspend/detach shared desktop |
| Unknown provider lifetime | Establish installation/ownership before activation | No toast-only PASS or CmdPal recycling |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Settings ResourcePlan | Navigation | Original ownership/page/expansion/scroll/placement | Shared adapter; never close borrowed app | Fresh UI comparison |
| Awake snapshot | Preference edits | Private bytes; attributed post-state | UI, then `Restore-PtFileSnapshot -ExpectedState` | Bytes and UI/cache/runtime |
| General/lifecycle | Enablement, CLI | Original file/enabled map | Restore Awake only; reject unrelated changes | Original map and declared file comparison |
| Desktop/popups | Input | Original desktop; absent popup/overflow | Owned popups only; pointer before foreground | Absence and desktop match |
| Owned CLI/PID | CLI | Direct record or supported indirect scope; siblings | User exit/natural exit; `Stop-PtOwnedProcess` confirms | Owned generations gone; integrated restored |
| Plan/requests | Runtime | Read-only plan/differential baseline | End owned requests; no timeout writes | Original plan/active state |
| Conditional fixtures | Policy/diagnostics/hardware | Authorized originals; independent recovery | Exact approved rollback | Independent comparison |

### Helper boundaries

Use the [recorder](../guides/recording-workflow.md), [resources](../guides/session-safety.md) and
[lifecycle](../guides/module-lifecycle.md) contracts. `scripts\pt-awake.ps1` is read-only, not a
driver/restorer.
Existing-file rollback cannot restore absence: use [directory/selected-file preservation](../guides/directory-snapshots.md)
instead of pre-creating files. Include indirect startup writes; keep backups private and do not roll back logs.

Current CLI fixture limits:
- `Start-PtOwnedProcess` direct tracking does not establish parent-shell activation.
  `Invoke-PtOwnedProcessActivation` scopes require original generations to survive and reject
  untracked replacements, conflicting with integrated disable/restore. Parent binding needs a
  supported lifecycle composition; never delete scopes or rewrite baselines.
- Visible help/error assertions require an owned readable console frontend, not a zero-size
  `PseudoConsoleWindow` or redirected text. Headless lifetime observations cannot discharge them.
- Record the standalone token. Integrated tray success does not establish standalone Exit:
  elevated standalone menu entry remained unconfirmed, and non-elevated behavior was not tested.
  Exact-owned exit-event cleanup is not a passing user-facing Exit assertion.

### Restoration order

1. Release input, dismiss owned popups and settle drafts.
2. End owned CLI/target processes and verify singleton absence before re-enabling integrated Awake.
3. Restore changed preferences through usable Settings controls. If disabled, first restore original
   enablement or use explicitly planned temporary enablement. If neither is permitted, reject the
   preference-mutating case before it starts. Unchanged preferences need no temporary enablement.
4. Restore the original enabled flag after UI edits; account for startup/IPC writes, then normalize
   only attributed file changes with the guard. Verify bytes, timestamp precision and live cache/
   effective state (or process absence when originally disabled); file equality alone is insufficient.
5. Restore borrowed Settings and pointer/foreground; complete resource comparisons. Retain all failures.

### Restoration verification

Require declared file equality, enabled-map preservation, original mode/display readback,
owned-resource absence and borrowed UI/desktop comparisons. A new PID after an enable cycle is expected.
Retain conflicts and recovery copies; never turn a helper return count into restoration success.

## References

- [Awake checklist](../release-checklist/awake.md).
- [Official Awake usage](https://learn.microsoft.com/windows/powertoys/awake).
- Source: `Awake.CommandLine.BuildCommand`,
  `Awake.Core.Manager.ProcessSettings` / `SetTimedKeepAwake` / `OnTimeIsUp`,
  `Awake.Core.TrayMenu`, `Awake.Core.ConsoleView`, `AwakePage.OnSettingsChanged`; freeze source/build identities per run.
- Disabled controls: `src\settings-ui\Settings.UI\SettingsXAML\Views\AwakePage.xaml`,
  Behavior `SettingsGroup.IsEnabled`. Process scopes: `scripts\pt-session-safety.ps1`,
  `Invoke-PtOwnedProcessActivation` and `Complete-PtResourceSession`.
