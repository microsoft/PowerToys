# Mouse Without Borders - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / key | `Mouse Without Borders`; parent enabled key `enabled.MouseWithoutBorders`; module key `MouseWithoutBorders` |
| Source | `src\modules\MouseWithoutBorders\ModuleInterface\dllmain.cpp`, `src\modules\MouseWithoutBorders\App\` (`Class\Program.cs`, `Class\Setting.cs`, `Class\InputHook.cs`, `Core\CommandEventHandler.cs`, `Core\InitAndCleanup.cs`, `Core\SessionPolicy.cs`, `Form\frmScreen.cs`), `src\settings-ui\Settings.UI\SettingsXAML\Views\MouseWithoutBordersPage.xaml*`, `src\settings-ui\Settings.UI\ViewModels\MouseWithoutBordersViewModel.cs`, `src\settings-ui\Settings.UI.Library\MouseWithoutBordersProperties.cs` |
| Runtime | Dedicated WinForms worker executable `PowerToys.MouseWithoutBorders.exe` resolved alongside the verified current-session `PowerToys.exe` Runner (plus `PowerToys.MouseWithoutBordersService.exe` registered as Windows service `PowerToys.MWB.Service` when `UseService=true`, and `PowerToys.MouseWithoutBordersHelper.exe` launched on active console sessions for drag-and-drop / clipboard handoff). |
| Lifecycle class | `Resident` — `PowerToys.MouseWithoutBorders.exe` starts when `enabled.MouseWithoutBorders=true` and exits when disabled (`dllmain.cpp`). Default shipped enabled state is `false`. |
| Settings UI | WinUI 3 `PowerToys.Settings.exe`; navigation item `MouseWithoutBordersNavItem` under `InputOutputNavItem` (`Input / Output`); Runner deep link `--open-settings=MouseWithoutBorders`; Welcome (OOBE) page `OobeMouseWithoutBorders`. |
| Configuration & logs | `%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\settings.json`; parent `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json`; app logs under `%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\Logs\<version>\Log_<yyyy-MM-dd>.log`; module-interface logs under `%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\ModuleInterface\Logs\v<version>\`. |
| Default shortcuts | Turn Easy Mouse on or off (`properties.ToggleEasyMouseShortcut`): `Win+Ctrl+Alt+E` (`0x45`); Lock all machines (`properties.LockMachineShortcut`): `Win+Ctrl+Alt+L` (`0x4C`); Try reconnecting (`properties.ReconnectShortcut`): `Win+Ctrl+Alt+R` (`0x52`); Control all computers at once (`properties.Switch2AllPCShortcut`): disabled (`code=0`); Switching between machines (`properties.HotKeySwitchMachine.value`): `Ctrl+Alt+F1..F4` (`112`, or `49` for `1..4`, `0` for Disabled). Read live values from `MouseWithoutBorders\settings.json` before testing. |
| Named events & IPC | Named events (`src\common\interop\shared_constants.h`, registered by `CommandEventHandler.StartListening()`): `MWB.ToggleEasyMouse` (`Local\PowerToysMWB-ToggleEasyMouseEvent-a9c8d7b6-e5f4-3c2a-1b0d-9e8f7a6b5c4d`) and `MWB.Reconnect` (`Local\PowerToysMWB-ReconnectEvent-b8d7c6a5-f4e3-2b1c-0a9d-8e7f6a5b4c3d`). Settings UI communicates with the worker via a per-session verified named pipe (`SettingsSync`: `GenerateNewKey`, `GetCurrentPairingKey`, `ConnectToMachine`, `Reconnect`, `RequestMachineSocketStateAsync`, `Shutdown`). |
| Console-session policy | Shipping Release binaries enforce `Process.SessionId == WTSGetActiveConsoleSessionId()` (`SessionPolicy.cs`, `frmScreen.cs`). In a non-console RDP session, `SettingsSync`, `CommandEventHandler` named events, Settings file watching, and `ShowOriginalUI` work normally, while `InitAndCleanup.InitDone` stays `false`, so `InputHook` (`WH_KEYBOARD_LL`/`WH_MOUSE_LL`), TCP listeners `15100`/`15101`, and `PowerToys.MouseWithoutBordersHelper.exe` remain inactive. |
| GPO policies | `Software\Policies\PowerToys`: `ConfigureEnabledUtilityMouseWithoutBorders`, `MwbAllowServiceMode`, `MwbClipboardSharingEnabled`, `MwbFileTransferEnabled`, `MwbUseOriginalUserInterface`, `MwbDisallowBlockingScreensaver`, `MwbSameSubnetOnly`, `MwbValidateRemoteIp`, `MwbDisableUserDefinedIpMappingRules`, `MwbPolicyDefinedIpMappingRules`. |

Use the [Mouse Without Borders release checklist](../release-checklist/mouse-without-borders.md) for scenario expectations and acceptance criteria. Scenario A runs for Mouse Without Borders are aligned module runs requiring `templates\verification-run.ps1` with `-ResourcePlan` and `-CleanupPlan` (see [mandatory wiring](../guides/session-safety.md#mandatory-wiring-for-aligned-module-runs)).

## Entry paths

Complete [pre-flight](../guides/pre-flight.md), check session console policy with `Get-PtMwbSessionPolicyState`, confirm matching integrity between shell, `PowerToys.exe`, `PowerToys.Settings.exe`, and `PowerToys.MouseWithoutBorders.exe`, and capture [baselines](#fixtures-and-restoration) before navigating. Take `Get-PtModuleLifecycleSnapshot` only after selecting `MouseWithoutBordersNavItem` and before toggling enablement.

| Intent | Route / destination | What it establishes |
|---|---|---|
| Configure module, toggles & pairing UI | Restore minimized Settings if needed (`Assert-PtWindowIdentity` + `[PtDesktop]::ShowWindow($hwnd, 9)`), expand `InputOutputNavItem` if `MouseWithoutBordersNavItem` is absent, and select `MouseWithoutBordersNavItem` (`Resolve-PtUiElement -ControlType ListItem`) | Settings UI bindings, `SettingsSync` RPC (`New key`, `Connect`, `Refresh connections`), control gating, JSON persistence, and non-elevated service gating |
| Module enable / disable lifecycle | Drive via `Get-PtModuleLifecycleSnapshot` / `Set-PtModuleEnabled` using the `Resident` profile declared in [Control locator and interaction index](#control-locator-and-interaction-index) | `PowerToys.MouseWithoutBorders.exe` exit/launch, named-event disappearance/re-registration, Settings group gating, and `enabled.MouseWithoutBorders` persistence |
| Named-event runtime (`Easy Mouse` / `Reconnect`) | Call `Invoke-PtSharedEvent -Name 'MWB.ToggleEasyMouse'` or `Invoke-PtSharedEvent -Name 'MWB.Reconnect'` while `PowerToys.MouseWithoutBorders.exe` is running | Downstream `CommandEventHandler` execution and JSON/log effects in both console and RDP sessions; bypasses `InputHook` and does not prove physical keyboard bindings |
| Physical global shortcuts (`ToggleEasyMouse`, `Reconnect`, `Switch`) | Requires active physical console session (`(Get-PtMwbSessionPolicyState).IsConsoleSession -eq $true`) with matching integrity; send the configured binding via `Send-PtChord` with `-ModifierDelayMilliseconds 40 -KeyDownMilliseconds 60` | End-to-end `InputHook` (`WH_KEYBOARD_LL`) delivery; report `BLK-ENV` when running in a non-console RDP session where `InitAndCleanup.InitDone` is `false` |
| Shortcut customization | Expand `Shortcuts` under `MouseWithoutBordersKeyboardShortcutsGroup`, scroll target card into view, and use `Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot` for non-empty, non-`Win+L` bindings (`ToggleEasyMouseShortcut`, `ReconnectShortcut`); see [Helper boundaries](#helper-boundaries) for `LockMachineShortcut` and `Switch2AllPCShortcut` | Shipped WinUI `ShortcutControl` Save/Cancel dialog and six-field JSON persistence |
| Elevated service mode, firewall & GPO (`[ADMIN: YES]`) | Authorized elevated session only; toggle `Use Service`, invoke `Uninstall service` / `Add a firewall rule`, or test `HKLM\Software\Policies\PowerToys` with `AllowRunnerRestart=$true` and `Restart-PtRunner` | `PowerToys.MWB.Service` / `LocalSystem` vs. non-elevated helper identity, DPAPI `mwb-v...` key encryption, firewall rule creation, and GPO enforcement |
| Two-PC pairing, remote input, clipboard & drag-and-drop | Two to four networked PCs running installed PowerToys on active physical console sessions | Cross-PC TCP transport (`15100`/`15101`), green/red tile borders, remote pointer/keyboard/horizontal-scroll delivery, clipboard/file transfer, and drag-and-drop |

## UI state-transition map

Main Settings, the resident `PowerToys.MouseWithoutBorders.exe` worker, and optional classic tray UI (`ShowOriginalUI=true`) coexist. Landmarks identify surface readiness only; confirm persisted JSON, process/event state, and log entries independently.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Any Settings page | Select `MouseWithoutBordersNavItem` (expand `InputOutputNavItem` first if collapsed) | Settings / Mouse Without Borders page | `MouseWithoutBordersNavItem` selected; `MouseWithoutBordersToggleEnable` card and `KeySettingsGroup` present |
| Settings / disabled | Toggle `Mouse Without Borders` On (`UseService=false`, GPO not disabling) | Settings / enabled (worker running) | Dependent groups (`KeySettingsGroup`, `BehaviorSettingsGroup`, etc.) `IsEnabled=True`; `PowerToys.MouseWithoutBorders.exe` running; both `MWB.*` named events present |
| Settings / enabled (worker running) | Toggle `Mouse Without Borders` Off | Settings / disabled | Dependent groups `IsEnabled=False`; zero `PowerToys.MouseWithoutBorders.exe` processes; both `MWB.*` named events absent |
| Settings / enabled, pairing idle | Invoke `New key` inside `MouseWithoutBordersSecurityKey` | Pairing pending (`_isPairingPending=true`) | `MouseWithoutBordersSecurityKey` and `MouseWithoutBordersShowConnectFieldsButton` temporarily `IsEnabled=False` while `GenerateNewKey` + `Reconnect` RPC runs (~2 s) |
| Pairing pending | `GenerateNewKey` RPC completes | Settings / enabled, pairing idle | `MouseWithoutBordersShowConnectFieldsButton` returns to `IsEnabled=True`; read-only `Security key` Edit updated; `settings.json` has new key and `EasyMouse=1` |
| Settings / enabled, Connect collapsed | Invoke `MouseWithoutBordersShowConnectFieldsButton` (`Connect`) | Connect fields expanded | `MouseWithoutBordersShowConnectFieldsButton` hidden; `ConnectSecurityKeyTextBox`, `ConnectPCNameTextBox`, and `MouseWithoutBordersConnectButton` visible and enabled |
| Connect fields expanded | Invoke `MouseWithoutBordersConnectButton` with empty/whitespace or invalid-format inputs | Connect fields expanded (pairing error) | `PairingUpdateFailed` InfoBar visible (`Pairing could not be loaded or updated. Try again.`); persisted key unchanged; inputs retained |
| Connect fields expanded | Navigate away from Mouse Without Borders page | Any other Settings page | `ClearPairingUI()` resets `ConnectFieldsVisible=false` and clears both Connect text boxes |
| Settings / enabled, Easy Mouse `Disabled` (`0`) | Select `Enabled` (`1`), `Ctrl` (`2`), or `Shift` (`3`) in Easy Mouse ComboBox | Settings / enabled, Easy Mouse active | `MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen` becomes `IsEnabled=True` |
| Settings / enabled, Easy Mouse active | Select `Disabled` (`0`) in Easy Mouse ComboBox | Settings / enabled, Easy Mouse `Disabled` | `MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen` and `Ignored fullscreen applications` expander become `IsEnabled=False` |
| Settings / enabled, `Share clipboard` On | Toggle `MouseWithoutBordersShareClipboardToggle` Off | Settings / enabled, `Share clipboard` Off | Nested `MouseWithoutBordersTransferFile` card/CheckBox becomes `IsEnabled=False` while retaining stored `TransferFile` boolean |
| Settings / enabled, Shortcuts collapsed | Expand `Shortcuts` under `MouseWithoutBordersKeyboardShortcutsGroup` | Shortcuts expanded | Four `ShortcutControl` cards (`ToggleEasyMouse`, `LockMachines`, `Switch2AllPc`, `Reconnect`) and `SwitchBetweenMachineShortcut` ComboBox exposed |
| Shortcuts expanded | Invoke `EditButton` inside a shortcut card | Shortcut `ContentDialog` open | Modal `Popup` (`Activation shortcut`) with `PrimaryButton` (Save), `CloseButton` (Cancel), and `ResetBtn` |
| Shortcut `ContentDialog` open | Capture valid chord and invoke `PrimaryButton` (Save) | Shortcuts expanded | Dialog closed; card `EditButton.HelpText` and `MouseWithoutBorders\settings.json` updated |
| Shortcut `ContentDialog` open | Invoke `CloseButton` (Cancel) | Shortcuts expanded | Dialog closed; displayed binding and `MouseWithoutBorders\settings.json` unchanged |
| Settings / enabled, standard user (`UseService=false`) | Inspect `ServiceSettingsGroup` | Service controls gated | `ServiceSettingsGroup`, `MouseWithoutBordersUseService`, and `MouseWithoutBordersUninstallService` `IsEnabled=False`; `RunAsAdminText` InfoBar visible |

## Control locator and interaction index

The first column gives the English label as a reading aid; re-resolve controls after navigation, enable/disable, or expander toggle. `SettingsGroup` elements expose `ControlType=Custom`, `SettingsCard`/`SettingsExpander` expose `ControlType=Group` (except clickable action cards such as `Add a firewall rule`, which expose `ControlType=Button`). `x:Uid` keys and JSON property names are not AutomationIds.

**Main Settings window (`PowerToys.Settings.exe`, Mouse Without Borders page).** Require a visible, non-minimized preserved Settings window selected on `MouseWithoutBordersNavItem`.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Mouse Without Borders navigation item | Settings nav rail > `ListItem` `AutomationId=MouseWithoutBordersNavItem` (expand `ListItem` `AutomationId=InputOutputNavItem` first if absent) | `SelectionItemPattern.Select()`; wait until `Group` `AutomationId=MouseWithoutBordersToggleEnable` resolves. |
| Enable Mouse Without Borders toggle | `Group` `AutomationId=MouseWithoutBordersToggleEnable` > `Button` (`ClassName=ToggleSwitch`, `Name='Mouse Without Borders'`) | Drive via `Get-PtModuleLifecycleSnapshot` / `Set-PtModuleEnabled` with the `Resident` lifecycle profile below. Commits via Settings IPC and starts/stops `PowerToys.MouseWithoutBorders.exe`. If scrolled down to lower sections (e.g., Troubleshooting), call `ScrollItemPattern.ScrollIntoView()` directly on the `Mouse Without Borders` `ToggleSwitch` `Button` (and wait for `IsOffscreen=False`) before invoking `Set-PtModuleEnabled`. |
| Security key expander & read-only key field | `Custom` `AutomationId=KeySettingsGroup` > `Group` `AutomationId=MouseWithoutBordersSecurityKey` > `Edit` `Name='Security key'` | Read-only (`IsReadOnly=True`). Never log or print raw `ValuePattern.Value`; hash immediately in memory via `Get-PtReportHash`. |
| New key button | `Group` `AutomationId=MouseWithoutBordersSecurityKey` > `Button` `Name='New key'` | `InvokePattern.Invoke()`; sends `GenerateNewKey` RPC over `SettingsSync`. Wait for both `settings.json` key-hash change AND `MouseWithoutBordersShowConnectFieldsButton.Current.IsEnabled -eq $true` (~2 s `Reconnect` completion) before further pairing clicks. |
| Show Connect fields button | `Group` `AutomationId=MouseWithoutBordersSecurityKey` > `Button` `AutomationId=MouseWithoutBordersShowConnectFieldsButton` (`Name='Connect'`) | `InvokePattern.Invoke()`; expands `MouseWithoutBordersSecurityKey` and hides itself while expanded. |
| Connect peer/key inputs & submit button | Expanded `MouseWithoutBordersSecurityKey` > `Edit` `AutomationId=ConnectSecurityKeyTextBox`, `Edit` `AutomationId=ConnectPCNameTextBox`, `Button` `AutomationId=MouseWithoutBordersConnectButton` | Set via `ValuePattern.SetValue` (after both inputs are enabled) and submit via `InvokePattern.Invoke()`. Invalid/empty inputs open the `PairingUpdateFailed` InfoBar without mutating `settings.json`. |
| Copy machine name button | `Group` `AutomationId=MouseWithoutBordersThisMachineNameLabel` > `Button` `Name='Copy machine name'` | Wrap `InvokePattern.Invoke()` in `Invoke-PtClipboardWrite` with a `Preserve` clipboard session; observe via `Get-Clipboard -Raw` (works in MTA `pwsh`, whereas WinForms `Clipboard.GetText()` returns empty in MTA). |
| Refresh connections button | `Custom` `AutomationId=DeviceLayoutSettingsGroup` > `Button` `Name='Refresh connections'` | `InvokePattern.Invoke()`; executes `SettingsSync.Reconnect()`. Verify `SettingsSyncErrorInfoBar` remains absent/closed. |
| Devices in a single row toggle | `Group` `AutomationId=MouseWithoutBordersMatrixOneRow` > `Button` (`ClassName=ToggleSwitch`, `Name='Devices in a single row'`) | `TogglePattern.Toggle()`; persists `properties.MatrixOneRow.value` immediately. |
| Service mode toggle & Uninstall service card | `Custom` `AutomationId=ServiceSettingsGroup` > `Group` `AutomationId=MouseWithoutBordersUseService` > `Button` (`ClassName=ToggleSwitch`, `Name='Use Service'`); expanded child `MouseWithoutBordersUninstallService` | `MouseWithoutBordersUseService` exposes two `Button` descendants named `'Use Service'` (`Expander` and `ToggleSwitch`); filter by `ClassName='ToggleSwitch'` rather than name alone. Disabled (`IsEnabled=False`) when non-elevated with `UseService=false`, showing `RunAsAdminText` InfoBar. In an elevated session (`[ADMIN: YES]`), toggling `Use Service` restarts `PowerToys.MouseWithoutBorders.exe` and switches service registration. |
| Mouse behavior expander & 5 checkboxes | `Custom` `AutomationId=BehaviorSettingsGroup` > `Button` (`ClassName=Microsoft.UI.Xaml.Controls.Expander`, `Name='Mouse behavior'`) -> child `Group` cards (`MouseWithoutBordersWrapMouse`, `MouseWithoutBordersMoveMouseRelatively`, `MouseWithoutBordersBlockMouseAtScreenCorners`, `MouseWithoutBordersHideMouseAtScreenEdge`, `MouseWithoutBordersDrawMouseCursor`) > `CheckBox` | Expand `Mouse behavior` (`ExpandCollapsePattern.Expand()`), scroll each card into view, and toggle each child `CheckBox` via `TogglePattern.Toggle()`. Persists immediately to `settings.json`; pause ~300 ms and re-resolve the control before toggling back so `OnConfigFileUpdate()` does not race with a cached UIA reference. |
| Share clipboard toggle & Transfer files checkbox | `Group` `AutomationId=MouseWithoutBordersShareClipboard` > `Button` `AutomationId=MouseWithoutBordersShareClipboardToggle`; nested `Group` `AutomationId=MouseWithoutBordersTransferFile` > `CheckBox` | `MouseWithoutBordersShareClipboard` is expanded by default. Turning `Share clipboard` off disables `MouseWithoutBordersTransferFile` without clearing its stored boolean; turning it on re-enables `TransferFile`. |
| Behavior network & status toggles | `Group` cards `MouseWithoutBordersValidateRemoteMachineIP`, `MouseWithoutBordersSameSubnetOnly`, `MouseWithoutBordersBlockScreenSaverOnOtherMachines`, `MouseWithoutBordersShowClipboardAndNetworkStatusMessages` > child `Button` (`ClassName=ToggleSwitch`) | Scroll into view and toggle via `TogglePattern.Toggle()`; persists each boolean immediately to `settings.json`. |
| Easy Mouse mode ComboBox & fullscreen toggle | `ComboBox` `Name='Easy Mouse: move between machines by moving the mouse pointer to the screen edges'` (inside Easy Mouse `SettingsExpander`) and expanded child `Group` `AutomationId=MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen` > `Button` (`ClassName=ToggleSwitch`) | Drive ComboBox via `Select-PtComboBoxItem` (`Disabled`, `Enabled`, `Ctrl`, `Shift`). Expand the `Easy Mouse: ...` expander `Button` to access the fullscreen toggle (disabled when Easy Mouse is `Disabled`). |
| Ignored fullscreen applications expander & TextBox | `Group` `AutomationId=MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen_Expander` > expander `Button` `Name='Ignored fullscreen applications'` -> child `Group` `AutomationId=MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreenExcludedApps` > `Edit` | Enabled only when Easy Mouse is not `Disabled` AND fullscreen blocking is On. Expand, scroll into view, and set lines via `ValuePattern.SetValue` (CR-separated lines map to the `EasyMouseFullscreenSwitchBlockExcludedApps.value` string array). |
| Shortcuts expander, 4 ShortcutControls & Switch ComboBox | `Custom` `AutomationId=MouseWithoutBordersKeyboardShortcutsGroup` > `Button` `Name='Shortcuts'` -> `Group` cards `MouseWithoutBordersToggleEasyMouseShortcut`, `MouseWithoutBordersLockMachinesShortcut`, `MouseWithoutBordersSwitch2AllPcShortcut`, `MouseWithoutBordersReconnectShortcut` (`Button` `AutomationId=EditButton`) and `Group` `AutomationId=MouseWithoutBordersSwitchBetweenMachineShortcut` > `ComboBox` | Expand `Shortcuts` (`ExpandCollapsePattern.Expand()`) and scroll target card into view before opening `EditButton` or expanding the `Switching between machines` ComboBox. Inspect all 3 `ListItem` labels directly and collapse the ComboBox in `finally` (if option[2] renders blank `""` due to a missing `.resw` string, `Select-PtComboBoxItem -ItemName 'Disabled'` will time out and leave the popup open). |
| IP address mapping TextBox | `Group` `AutomationId=MouseWithoutBordersIPAddressMapping` (expanded by default) > `Edit` | Scroll into view and set disposable `Host IP` lines via `ValuePattern.SetValue` (`UpdateSourceTrigger=PropertyChanged`, persists CRLF-delimited `properties.Name2IP.value` immediately). |
| Add a firewall rule & Show original UI | `Custom` `AutomationId=TroubleshootingGroup` > clickable `Button` `AutomationId=MouseWithoutBordersAddFirewallRuleButtonControl` (`[ADMIN: YES]`, invokes UAC `runas` `netsh`) and `Group` `AutomationId=MouseWithoutBordersShowOriginalUI` > `Button` (`ClassName=ToggleSwitch`, `Name='Show the original Mouse Without Borders UI'`) | Do not invoke `Add a firewall rule` in a standard-user session. Toggle `ShowOriginalUI` via `TogglePattern.Toggle()`; applying runtime tray-icon changes requires restarting MWB (module disable/enable). |

**Non-UI runtime targets (`PowerToys.MouseWithoutBorders.exe`).** Observed via `scripts\pt-mouse-without-borders.ps1`, `scripts\pt-shared-events.ps1`, and MWB logs.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Resident worker & named events | Non-UI process `PowerToys.MouseWithoutBorders.exe`; kernel events `MWB.ToggleEasyMouse` and `MWB.Reconnect` | Observe process/session/TCP state via `Get-PtMwbSessionPolicyState`; signal events via `Invoke-PtSharedEvent`. |

Declare the `Resident` lifecycle profile for `pt-module-lifecycle.ps1` (resolve `$mwbExe` from the verified current-session Runner directory):

```powershell
$mwbLifecycleProfile = @{
    Id                 = 'mouse-without-borders'
    ModuleKey          = 'MouseWithoutBorders'
    PageAutomationId   = 'MouseWithoutBordersNavItem'
    ToggleName         = 'Mouse Without Borders'
    WithinAutomationId = 'MouseWithoutBordersToggleEnable'
    Model              = 'Resident'
    ProcessName        = 'PowerToys.MouseWithoutBorders'
    ProcessPath        = $mwbExe
    Events             = @(
        @{ Name = 'MWB.ToggleEasyMouse'; WhenEnabled = 'Present'; WhenDisabled = 'Absent' }
        @{ Name = 'MWB.Reconnect';       WhenEnabled = 'Present'; WhenDisabled = 'Absent' }
    )
}
```

## How to observe the results

- **Redacted settings persistence (`%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\settings.json`):** Always read via `Get-PtMwbRedactedSettings` (backed by `Read-PtSharedFileText`). It returns `SecurityKeyLen`, `SecurityKeySha256Prefix`, and `SecurityKeyIsEncrypted` (`mwb-v...` prefix check) without ever exposing raw pairing keys. Note the exact JSON shapes — do not assume uniform `.value` wrappers:
  - Boolean/int/string properties with `.value`: `UseService`, `ShowOriginalUI`, `WrapMouse`, `ShareClipboard`, `TransferFile`, `HideMouseAtScreenEdge`, `DrawMouseCursor`, `ValidateRemoteMachineIP`, `SameSubnetOnly`, `BlockScreenSaverOnOtherMachines`, `MoveMouseRelatively`, `BlockMouseAtScreenCorners`, `ShowClipboardAndNetworkStatusMessages`, `MatrixOneRow`, `EasyMouse`, `DisableEasyMouseWhenForegroundWindowIsFullscreen`, `HotKeySwitchMachine`, `Name2IP`, `SecurityKey`.
  - Array with `.value`: `properties.EasyMouseFullscreenSwitchBlockExcludedApps.value` (`string[]`).
  - Direct array (no `.value` wrapper): `properties.MachineMatrixString` (4-element `string[]`).
  - Direct six-field objects (no `.value` wrapper): `properties.ToggleEasyMouseShortcut`, `properties.LockMachineShortcut`, `properties.ReconnectShortcut`, `properties.Switch2AllPCShortcut` (`win`, `ctrl`, `alt`, `shift`, `code`, `key`).
- **Process, session & TCP runtime state:** Call `Get-PtMwbSessionPolicyState` to inspect `CurrentSessionId`, `ActiveConsoleSessionId`, `IsConsoleSession`, running `PowerToys.MouseWithoutBorders.exe` / `PowerToys.MouseWithoutBordersService.exe` / `PowerToys.MouseWithoutBordersHelper.exe` PIDs, and TCP listeners on ports `15100`/`15101`. Do not infer console-session readiness from process existence alone.
- **Named-event and reconnect logs:** Tail the newest `%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\Logs\<version>\Log_<yyyy-MM-dd>.log` using byte/line offsets captured before the action (filter out any line matching `Key|Secret`). Confirm fresh lines `Easy Mouse toggled to <Disable|Enable> via command event.` or `Reconnect initiated via command event.` alongside `EasyMouse` JSON changes.
- **Clipboard host copy:** Use `Invoke-PtClipboardWrite` with `Get-Clipboard -Raw` in `-Observe` to verify exact equality against `[System.Net.Dns]::GetHostName()`.
- **Settings UI gating & InfoBars:** Observe `IsEnabled` on `ServiceSettingsGroup`, `MouseWithoutBordersUseService`, `MouseWithoutBordersTransferFile`, `MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen`, and `MouseWithoutBordersDisableEasyMouseWhenForegroundWindowIsFullscreen_Expander`; verify InfoBar text visibility (`Pairing could not be loaded or updated`, `This setting can only be changed when running as administrator`, absence of `Couldn't complete the Mouse Without Borders request`).
- **Two-PC & visual checks (when multi-PC hardware is available):** Observe `DevicesItemsControl` tile borders (`Connected` = `#FF008000` green, `Error`/`InvalidKey` = red/brown per `MouseWithoutBordersViewModel.StatusColors`), remote receiver input, clipboard transfer, and received files; keep captures in the run archive and mask `SecurityKey` before any full-page capture.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Physical hotkeys (`Win+Ctrl+Alt+E`, `Win+Ctrl+Alt+R`, `Ctrl+Alt+F1..F4`) do nothing and TCP `15100`/`15101` are absent | Call `Get-PtMwbSessionPolicyState` and inspect the MWB log for `Not physical console session.` vs. `(((((Keyboard/Mouse hooks installed/reinstalled!)))))`. | In a non-console RDP session (`CurrentSessionId != ActiveConsoleSessionId`), shipping Release MWB skips `InitAndCleanup.InitDone`, so `InputHook` is never installed (`BLK-ENV`), whereas `SettingsSync` and `MWB.*` named events still operate normally. |
| Clicking `Connect` immediately after `New key` throws `ElementNotEnabledException` | `GenerateNewKey()` writes `settings.json` before its ~2 s `Reconnect()` loop returns, keeping `_isPairingPending=true` (`CanConnectPairing=false`). Poll until `MouseWithoutBordersShowConnectFieldsButton.Current.IsEnabled` returns `$true`. | Timing race between file write and RPC completion, not a product defect. |
| Direct rollback of `MouseWithoutBorders\settings.json` is overwritten or triggers `SocketStuff` during the next case | Both `PowerToys.MouseWithoutBorders.exe` (`Setting.cs`) and `MouseWithoutBordersPage` (`OnConfigFileUpdate`) watch `settings.json` and perform async reloads/saves. Call `Wait-PtMwbSettingsSettled` after writing baseline bytes. | Asynchronous watcher race; verify stable SHA256 before starting the next case. |
| `Get-PtShortcutSnapshot` rejects `Switch2AllPCShortcut` (`code=0`) or `LockMachineShortcut` (`Win+Ctrl+Alt+L`) | `pt-shortcut-recorder.ps1` requires a nonempty binding (`code >= 8`) and blocks `Win+L` (`code=0x4C` with `win=true`) from raw `SendInput` playback. | Shared helper safety boundary, not a product defect; see [Helper boundaries](#helper-boundaries). |
| `MouseWithoutBordersToggleEasyMouseShortcut` dialog ignores keyboard input while `LockMachinesShortcut`, `Switch2AllPcShortcut`, and `ReconnectShortcut` capture `Ctrl` | Re-test on a freshly navigated page with the card scrolled into view and verify Settings foreground/integrity (`Test-ProcessElevated`). Compare against `MouseWithoutBordersReconnectShortcut` in the same session. | Reproducible failure isolated to `ToggleEasyMouseShortcut` while sibling controls on the same page capture `Ctrl` indicates a product defect (`FAIL`, `product`), not an input-environment failure. |
| `[System.Windows.Forms.Clipboard]::GetText()` returns empty in `pwsh` after `Copy machine name` | `pwsh` runs MTA by default; WinForms `Clipboard.GetText()` requires STA. Read clipboard text via `Get-Clipboard -Raw` inside `Invoke-PtClipboardWrite -Observe`. | PowerShell apartment mismatch, not a Copy button failure. |
| `SettingsGroup` lookup with `Resolve-PtUiElement -ControlType Group` finds 0 elements | `controls:SettingsGroup` exposes `ControlType=Custom` in WinUI 3 UIA, whereas `SettingsCard` and `SettingsExpander` expose `ControlType=Group`. | UIA control-type mapping; pass `-ControlType Custom` for `*SettingsGroup` containers. |
| `Resolve-PtUiElement -WithinAutomationId MouseWithoutBordersUseService -Name 'Use Service' -ControlType Button` finds 2 elements | `SettingsExpander` exposes both its header `Expander` button and the nested `ToggleSwitch` with `ControlType=Button` and `Name='Use Service'`. | Ambiguous locator; filter descendants by `ClassName='ToggleSwitch'`. |
| `Set-PtModuleEnabled` throws `Module toggle is disabled, policy-controlled or offscreen` after lower-page interactions | Scrolling down to Troubleshooting (`ShowOriginalUI`) pushes `MouseWithoutBordersToggleEnable` above the viewport (`IsOffscreen=True`). | Viewport scroll state, not a lifecycle failure; call `ScrollItemPattern.ScrollIntoView()` directly on the `Mouse Without Borders` `ToggleSwitch` `Button` (waiting until `IsOffscreen=False`) before calling `Set-PtModuleEnabled`. |
| `Select-PtComboBoxItem -ItemName 'Disabled'` times out on `Switching between machines` and blocks Settings cleanup | Expand the ComboBox, enumerate all 3 `ListItem` elements, verify each label and `HotKeySwitchMachine` value, and always collapse the ComboBox in `finally`. | If option[2] (`MouseWithoutBorders_SwitchBetweenMachineShortcut_Disabled`) exposes an empty label `""`, that is a product localization/resource defect (`FAIL`, `product`), while an uncollapsed popup causes secondary Settings readback timeouts. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Borrowed main Settings window (`settings-ui`, `Kind='Settings'`) | All UI cases | Borrowed, run lifetime; original placement, selected page, expander, and scroll state captured automatically by `templates\verification-run.ps1` | Automatic `Restore-PtSettingsUiSnapshot` + desktop foreground/pointer restoration | `Complete-PtResourceSession` confirms matching `Settings` UI state and original window identity |
| Clipboard session (`clipboard`, `Kind='Clipboard'`, `Policy='Preserve'`) | `MWB-SETTINGS-UI.copy-host` | Run-owned `New-PtClipboardSession -Policy Preserve`; captures original formats privately in STA keeper | `Complete-PtClipboardSession -Guard $guard` (phase `Clipboard`) | `Test-PtClipboardResolved -Guard $guard` returns `$true` |
| `MouseWithoutBorders\settings.json` (`mwb-settings`, `Kind='File'`) | Any case mutating keys, toggles, combos, textboxes, or shortcuts | Borrowed existing file; capture raw bytes privately via `Get-PtFileSnapshot` before mutation (never log `SecurityKey`) | Restore captured baseline bytes (`Files` phase) and call `Wait-PtMwbSettingsSettled -Path $mwbSettingsPath -ExpectedSha256 $origHash` | Fresh `Read-PtSharedFileBytes` SHA256 equals original baseline hash |
| Module enablement & worker (`mwb-lifecycle`, `Kind='Other'`) | `MWB-ENABLE-DISABLE`, `MWB-ORIGINAL-UI` | Borrowed `enabled.MouseWithoutBorders` in parent `settings.json` and `PowerToys.MouseWithoutBorders.exe` state captured before toggle | Restore original enablement via `Set-PtModuleEnabled` (`Lifecycle` phase, `DependsOn=@('restore-mwb-settings')`) | Fresh parent `settings.json` `enabled.MouseWithoutBorders`, `PowerToys.MouseWithoutBorders.exe` process count, and both `MWB.*` named events match original baseline |

### Helper boundaries

- `scripts\pt-mouse-without-borders.ps1` provides read-only observations (`Get-PtMwbSessionPolicyState`, `Get-PtMwbRedactedSettings`) and quiescent-file polling (`Wait-PtMwbSettingsSettled`). It never writes `settings.json`, terminates processes, or assigns verdicts.
- `scripts\pt-shortcut-recorder.ps1` (`Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot`) supports `ToggleEasyMouseShortcut` and `ReconnectShortcut` (nonempty, non-`Win+L` defaults). Because `Switch2AllPCShortcut` defaults to disabled (`code=0`) and `LockMachineShortcut` defaults to `Win+Ctrl+Alt+L` (`win=true, code=0x4C`), `pt-shortcut-recorder.ps1` refuses them for UI-only original playback; drive their modal `ContentDialog` directly (`EditButton` -> `Invoke-PtHeldKeys` -> `PrimaryButton`) and restore `MouseWithoutBorders\settings.json` from the captured private baseline bytes (`Wait-PtMwbSettingsSettled`), then confirm UI readback after page reload.
- `Restore-PtFileSnapshot -ExpectedState` applies only to files that existed before mutation; `MouseWithoutBorders\settings.json` exists whenever MWB has been enabled, but if absent before a run, use `Get-PtFileSetSnapshot` / `Restore-PtFileSetSnapshot` (`scripts\pt-directory-snapshot.ps1`) to restore original absence.

### Restoration order

1. **Input:** Release any held keys (automatic via `Invoke-PtHeldKeys` `finally`) and close any open shortcut `ContentDialog` (`CloseButton`).
2. **Clipboard:** Complete the `Preserve` clipboard session (`Complete-PtClipboardSession`).
3. **Files:** Restore original `MouseWithoutBorders\settings.json` bytes (including original `SecurityKey`, `MachineMatrixString`, toggles, text boxes, and shortcuts) and wait for `Wait-PtMwbSettingsSettled`.
4. **Lifecycle:** Restore original `enabled.MouseWithoutBorders` via `Set-PtModuleEnabled` (and if `ShowOriginalUI` changed during the run, ensure MWB restarted after restoring `ShowOriginalUI` so the runtime matches disk).
5. **Settings & Desktop:** Template runs `Restore-PtSettingsUiSnapshot`, `Restore-PtDesktopSnapshot`, and `Complete-PtResourceSession`.

### Restoration verification

Confirm in Normal Cleanup after the last file write and lifecycle step:
- `Test-PtClipboardResolved -Guard $guard` returns `$true`.
- Fresh SHA256 of `MouseWithoutBorders\settings.json` equals the run's original pre-mutation SHA256 after `Wait-PtMwbSettingsSettled`.
- Fresh `enabled.MouseWithoutBorders`, `PowerToys.MouseWithoutBorders.exe` presence, and both `MWB.ToggleEasyMouse` / `MWB.Reconnect` named events match the pre-run baseline.
- `Complete-PtResourceSession` reports `PASS` for every declared resource (Settings UI, window identity, clipboard).

### Execution notes

- Run `MWB-KEY-GENERATE` and restore original `settings.json` with `Wait-PtMwbSettingsSettled` before exercising `MWB-EASY-MOUSE` or `MWB-SHORTCUTS-CUSTOM` so `ReopenSockets` does not race subsequent JSON checks.
- Do not name driver script variables `$state` or `$settingsHwnd` at script scope: `templates\verification-run.ps1` binds `[long[]]$SettingsHwnd` and cleanup parameter `$state`, which shadow identically named dynamic variables inside callbacks.

## References

- [Mouse Without Borders release checklist](../release-checklist/mouse-without-borders.md)
- [Pre-flight checks and state hygiene](../guides/pre-flight.md)
- [Session safety and resource cleanup](../guides/session-safety.md)
- [Module lifecycle contract](../guides/module-lifecycle.md)
- [Shortcut recorder helper](../guides/shortcut-recorder.md)
- [Clipboard preservation guard](../guides/clipboard-guard.md)
- Product source citations:
  - `src\modules\MouseWithoutBorders\ModuleInterface\dllmain.cpp` (`MouseWithoutBorders::enable`, `disable`, `update_state_from_settings`, `call_custom_action`)
  - `src\modules\MouseWithoutBorders\App\Class\Program.cs` (`SettingsSyncHelper`, `InputCallbackThread`, `StartSettingSyncThread`)
  - `src\modules\MouseWithoutBorders\App\Core\CommandEventHandler.cs` (`StartListening`, `ToggleEasyMouse`, `Reconnect`)
  - `src\modules\MouseWithoutBorders\App\Core\SessionPolicy.cs` (`SessionPolicy.IsSessionAllowed`)
  - `src\modules\MouseWithoutBorders\App\Form\frmScreen.cs` (`helperTimer_Tick`, `InitAndCleanup.InitDone`)
  - `src\settings-ui\Settings.UI\SettingsXAML\Views\MouseWithoutBordersPage.xaml` & `.xaml.cs`
  - `src\settings-ui\Settings.UI\ViewModels\MouseWithoutBordersViewModel.cs` (`SubmitNewKeyRequestAsync`, `SubmitConnectionRequestAsync`, `SubmitReconnectRequestAsync`, `StatusColors`)
  - `src\common\interop\shared_constants.h` (`MWB_TOGGLE_EASY_MOUSE_EVENT`, `MWB_RECONNECT_EVENT`)
  - `doc\devdocs\modules\mousewithoutborders.md`
