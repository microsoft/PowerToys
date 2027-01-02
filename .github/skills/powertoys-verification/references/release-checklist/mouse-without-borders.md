# Mouse Without Borders - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated single-PC or two-PC prerequisites.
- `[ADMIN: YES]` - requires an authorized elevated session (skipped with `SKIP-ADMIN` in a standard-user session).
- `[ID: ...]` - stable case identifier used by the report.
- `[CLARITY: VAGUE-THRESHOLDS]` - inherited release-baseline requirement lacks agreed numeric thresholds and needs human-defined criteria before treating timing/network stability as deterministic.

## Fixtures & conventions

- Preserve `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json`,
  `%LOCALAPPDATA%\Microsoft\PowerToys\MouseWithoutBorders\settings.json`, original
  `enabled.MouseWithoutBorders`, original clipboard contents (`Preserve` guard), borrowed Settings
  navigation/placement, foreground, and pointer. Never disclose raw `SecurityKey` values in terminal
  output, reports, screenshots, or commits; compare keys privately by hash/length/non-equality and
  restore original bytes cleanly afterward.
- Use disposable, collision-checked values for shortcut bindings, `Name2IP` mappings, and
  `EasyMouseFullscreenSwitchBlockExcludedApps` entries. Restore through the shipped Settings UI or
  declared guarded file rollback and verify final readback against the original baseline.
- Match actual PowerToys Runner and foreground integrity before injecting physical shortcuts; do not
  replace installed binaries or edit settings JSON to bypass Settings UI flows.
- Two-PC scenarios require two or more networked PCs running PowerToys on active physical console
  sessions (shipping Release binaries enforce console-session policy). Unavailable multi-PC hardware
  or non-elevated sessions do not cancel independent single-PC standard-user coverage.
- See the [Mouse Without Borders module profile](../modules/mouse-without-borders.md),
  [pre-flight and restoration](../guides/pre-flight.md),
  [session safety](../guides/session-safety.md),
  [module lifecycle](../guides/module-lifecycle.md), and
  [shortcut recording](../guides/shortcut-recorder.md) for operating contracts.

## Mouse Without Borders (20 items)

### Enablement and module lifecycle

- [ ] **Settings page navigation, host name copy and retention** [ID: MWB-SETTINGS-UI] [ADMIN: NO]
  Navigate to Mouse Without Borders under Input / Output in Settings. Verify all Settings groups and
  attribution links load, click the Copy machine name button with a clipboard preservation guard,
  and navigate to another Settings page and back to verify state retention.
  - **MWB-SETTINGS-UI.page**: Mouse Without Borders opens under Input / Output showing the enable switch, Encryption key, Device layout, Service, Behavior, Easy Mouse, Keyboard shortcuts, Advanced settings, Troubleshooting groups, and attribution links.
  - **MWB-SETTINGS-UI.copy-host**: Clicking the Copy machine name button places the local machine host name (`Dns.GetHostName()`) onto the clipboard (preserving and restoring prior clipboard contents).
  - **MWB-SETTINGS-UI.retained**: Navigating to another Settings page and returning retains the module enablement state and configured settings.

- [ ] **Enable and disable module lifecycle in standard-user mode** [ID: MWB-ENABLE-DISABLE] [ADMIN: NO]
  With `Use Service` disabled in a standard-user session, toggle Mouse Without Borders off and back
  on through the Settings enable switch without restarting PowerToys. Verify process lifecycle,
  named event registration, Settings control gating, and `enabled.MouseWithoutBorders` persistence.
  - **MWB-ENABLE-DISABLE.disable**: Toggling Mouse Without Borders off shuts down `PowerToys.MouseWithoutBorders.exe`, removes both named events (`MWB.ToggleEasyMouse`, `MWB.Reconnect`), disables dependent Settings groups, and persists `enabled.MouseWithoutBorders=false`.
  - **MWB-ENABLE-DISABLE.enable**: Toggling Mouse Without Borders on launches `PowerToys.MouseWithoutBorders.exe`, re-registers both named events, re-enables dependent Settings groups, and persists `enabled.MouseWithoutBorders=true`.

- [ ] **Enable and disable module across Service and Admin combinations** [ID: MWB-ENABLE-ADMIN-MATRIX] [ADMIN: YES]
  With `AllowRunnerRestart=$true` declared on the borrowed Settings resource before baseline capture,
  test enabling and disabling Mouse Without Borders across `Use Service` (off/on) and PowerToys Runner
  elevation (standard-user vs. administrator), restoring original Runner elevation and settings
  afterward.
  - **MWB-ENABLE-ADMIN-MATRIX.non-service**: With `Use Service` off (in both standard-user and elevated Runner), enabling MWB launches `PowerToys.MouseWithoutBorders.exe` (plus `PowerToys.MouseWithoutBordersHelper.exe` on active console sessions) without `PowerToys.MouseWithoutBordersService.exe`, and disabling terminates them cleanly.
  - **MWB-ENABLE-ADMIN-MATRIX.elevated-service**: With `Use Service` on in an elevated Runner, enabling MWB launches `PowerToys.MouseWithoutBordersService.exe`, `LocalSystem` worker(s), and non-elevated `PowerToys.MouseWithoutBordersHelper.exe`, and disabling stops them cleanly.
  - **MWB-ENABLE-ADMIN-MATRIX.nonadmin-fallback**: Enabling MWB from non-elevated Settings while `UseService=true` automatically resets `UseService` to `false` (`MouseWithoutBordersViewModel.cs`) and runs non-service mode.

### Security key and pairing

- [ ] **Generate new security key and validate Connect form locally** [ID: MWB-KEY-GENERATE] [ADMIN: NO]
  On the Mouse Without Borders Settings page in non-service mode, click `New key` to generate a new
  pairing key, then open the `Connect` fields and submit empty/whitespace inputs to check local
  validation. Compare keys privately without exposing raw key values and restore original settings
  afterward.
  - **MWB-KEY-GENERATE.new-key**: Clicking `New key` generates a new non-empty security key distinct from the prior key in both the read-only `Security key` field and `MouseWithoutBorders\settings.json`, sets `properties.EasyMouse.value=1`, and resets remote slots in `MachineMatrixString`.
  - **MWB-KEY-GENERATE.connect-validation**: Clicking `Connect` (`MouseWithoutBordersShowConnectFieldsButton`) expands the Device name and Security key inputs and hides the trigger button; submitting empty/whitespace values via `MouseWithoutBordersConnectButton` opens the `PairingUpdateFailed` error InfoBar without overwriting the persisted key.

- [ ] **Two-PC connection setup, status border and disconnect/reconnect** [ID: MWB-PAIRING-TWO-PC] [ADMIN: NO]
  Requires two networked PCs running installed PowerToys on active physical console sessions. Generate
  a security key on PC 1, enter PC 1's device name and security key on PC 2, click `Connect`, verify
  tile layout and border status colors for valid vs. invalid keys, and verify disconnection and
  reconnection on network loss and PowerToys exit/restart.
  - **MWB-PAIRING-TWO-PC.connect-green**: Pressing `Connect` with the matching key displays both PC tiles in the device layout with a green (`#FF008000`) remote border indicating a successful connection.
  - **MWB-PAIRING-TWO-PC.invalid-key-red**: Entering an incorrect security key turns the remote PC tile border to error/invalid-key status and prevents remote control sharing.
  - **MWB-PAIRING-TWO-PC.disconnect-reconnect**: Disconnecting a peer from the network or exiting PowerToys updates the layout to show disconnection, and restarting PowerToys reconnects both PCs automatically.

- [ ] **Refresh connections via Settings button, named event and hotkey** [ID: MWB-REFRESH-CONNECTIONS] [ADMIN: NO]
  Invoke `Refresh connections` on the Settings page, signal the `MWB.Reconnect` named event, and
  press the configured `Try reconnecting when connection is lost` shortcut (default `Win+Ctrl+Alt+R`)
  while `PowerToys.MouseWithoutBorders.exe` is running.
  - **MWB-REFRESH-CONNECTIONS.button**: Clicking `Refresh connections` completes over `SettingsSync` without displaying `SettingsSyncErrorInfoBar` and leaves `PowerToys.MouseWithoutBorders.exe` responsive.
  - **MWB-REFRESH-CONNECTIONS.event**: Signaling `MWB.Reconnect` initiates reconnect handling cleanly (`Reconnect initiated via command event.` logged) without crashing or breaking `SettingsSync`.
  - **MWB-REFRESH-CONNECTIONS.hotkey**: On an active physical console session (`SessionId == WTSGetActiveConsoleSessionId()`), invoking the configured `ReconnectShortcut` (default `Win+Ctrl+Alt+R`) triggers reconnect handling via `InputHook`.

### Device layout and behavior settings

- [ ] **Devices in a single row layout toggle** [ID: MWB-LAYOUT-SETTINGS] [ADMIN: NO]
  Toggle `Devices in a single row` (`MatrixOneRow`) off and back on. Verify
  `properties.MatrixOneRow.value` persists in `MouseWithoutBorders\settings.json`, the device layout
  container updates between 2-column and 4-column arrangement, and the setting survives navigating away
  and returning.

- [ ] **Mouse behavior, clipboard/file coupling and network toggles** [ID: MWB-BEHAVIOR-SETTINGS] [ADMIN: NO]
  Exercise the Behavior settings group on the Mouse Without Borders page and verify persistence and
  dependent control gating in both UIA and `MouseWithoutBorders\settings.json`.
  - **MWB-BEHAVIOR-SETTINGS.mouse-behavior**: Expanding `Mouse behavior` and toggling `WrapMouse`, `MoveMouseRelatively`, `BlockMouseAtScreenCorners`, `HideMouseAtScreenEdge`, and `DrawMouseCursor` persists each boolean in `MouseWithoutBorders\settings.json` and retains state across page navigation.
  - **MWB-BEHAVIOR-SETTINGS.clipboard-coupling**: Turning `Share clipboard` off disables the nested `Transfer copied files` checkbox while preserving its stored value; turning `Share clipboard` back on re-enables `Transfer copied files` and allows toggling `TransferFile` independently.
  - **MWB-BEHAVIOR-SETTINGS.network-and-status**: Toggling `Validate remote machine IP`, `Same subnet only`, `Block screen saver on other machines`, and `Show clipboard and network status messages` persists each boolean in `MouseWithoutBorders\settings.json`.

- [ ] **Easy Mouse mode, fullscreen exclusion and live toggling** [ID: MWB-EASY-MOUSE] [ADMIN: NO]
  Exercise the Easy Mouse settings group and live Easy Mouse toggling through both the named event
  and configured shortcut.
  - **MWB-EASY-MOUSE.modes**: Selecting each `Easy Mouse` ComboBox option (`Disabled=0`, `Enabled=1`, `Ctrl=2`, `Shift=3`) persists `properties.EasyMouse.value` and enables `Disable Easy Mouse when an application is running in full screen` only when Easy Mouse is not `Disabled`.
  - **MWB-EASY-MOUSE.fullscreen-excluded**: Toggling `Disable Easy Mouse when an application is running in full screen` gates the `Ignored fullscreen applications` expander; entering disposable executable lines persists `properties.EasyMouseFullscreenSwitchBlockExcludedApps.value` as an array and restores cleanly.
  - **MWB-EASY-MOUSE.toggle-event**: With `EasyMouse` set to `Enabled` (`1`), signaling `MWB.ToggleEasyMouse` toggles `properties.EasyMouse.value` to `0` (`Disabled`) and back to `1` (`Enabled`), while leaving `Ctrl` (`2`) and `Shift` (`3`) modes unchanged.
  - **MWB-EASY-MOUSE.toggle-hotkey**: On an active physical console session (`SessionId == WTSGetActiveConsoleSessionId()`), pressing the configured `ToggleEasyMouseShortcut` (default `Win+Ctrl+Alt+E`) toggles `EasyMouse` live between `1` and `0` while leaving `Ctrl` (`2`) and `Shift` (`3`) modes unchanged.

### Keyboard shortcuts

- [ ] **Customize shortcuts and machine-switching hotkey combo** [ID: MWB-SHORTCUTS-CUSTOM] [ADMIN: NO]
  Expand the `Shortcuts` expander on the Mouse Without Borders page, verify Cancel discards a draft
  chord, assign collision-checked temporary shortcuts to the four shortcut editors, test live
  activation of the rebound Easy Mouse shortcut, exercise `Switching between machines`, and restore
  all original bindings.
  - **MWB-SHORTCUTS-CUSTOM.cancel-draft**: Opening a shortcut editor, capturing a draft chord, and invoking Cancel leaves both the displayed binding and `MouseWithoutBorders\settings.json` unchanged.
  - **MWB-SHORTCUTS-CUSTOM.save-toggle-easy**: Saving a collision-checked temporary chord for `Turn Easy Mouse on or off` persists all six fields (`win`, `ctrl`, `alt`, `shift`, `code`, `key`) in `MouseWithoutBorders\settings.json` and restores the original chord cleanly.
  - **MWB-SHORTCUTS-CUSTOM.live-rebound-hotkey**: On an active physical console session (`SessionId == WTSGetActiveConsoleSessionId()`), pressing the rebound `Turn Easy Mouse on or off` chord toggles `EasyMouse` live while the old chord no longer toggles it.
  - **MWB-SHORTCUTS-CUSTOM.other-shortcuts**: Saving collision-checked temporary chords for `Lock all machines`, `Control all computers at once`, and `Try reconnecting when connection is lost` persists their six-field shortcut objects in `MouseWithoutBorders\settings.json` and restores originals cleanly.
  - **MWB-SHORTCUTS-CUSTOM.switch-machine-combo**: Selecting each option in `Switching between machines` (`F1, F2, F3, F4` = `112`, `1, 2, 3, 4` = `49`, `Disabled` = `0`) persists `properties.HotKeySwitchMachine.value` and restores the original selection.

### Advanced settings, troubleshooting and original UI

- [ ] **User-defined IP address mapping persistence** [ID: MWB-IP-MAPPING] [ADMIN: NO]
  Enter disposable `Host IP` lines (for example `TestPeerA 192.0.2.10` and `TestPeerB 192.0.2.11`)
  in the `IP address mapping` TextBox. Verify `properties.Name2IP.value` persists with CRLF line
  separators in `MouseWithoutBorders\settings.json`, survives navigating away and returning, and
  restores back to the original baseline.

- [ ] **Show the original Mouse Without Borders UI toggle and lifecycle** [ID: MWB-ORIGINAL-UI] [ADMIN: NO]
  Toggle `Show the original Mouse Without Borders UI` (`ShowOriginalUI`) on and restart Mouse Without
  Borders through Settings enable/disable, then restore it off and restart again.
  - **MWB-ORIGINAL-UI.persist**: Toggling `Show the original Mouse Without Borders UI` on and off persists `properties.ShowOriginalUI.value` in `MouseWithoutBorders\settings.json`.
  - **MWB-ORIGINAL-UI.runtime**: Enabling `ShowOriginalUI` and restarting MWB runs `PowerToys.MouseWithoutBorders.exe` cleanly with the classic tray-icon mode active, and disabling `ShowOriginalUI` plus restart removes the classic tray-icon mode.

- [ ] **Add a firewall rule for Mouse Without Borders** [ID: MWB-FIREWALL-RULE] [ADMIN: YES]
  Click `Add a firewall rule for Mouse Without Borders` under Troubleshooting in an authorized
  elevated session and verify the `add_firewall` action creates/refreshes the inbound TCP Windows
  Firewall rule (`PowerToys.MouseWithoutBorders`) pointing to the installed
  `PowerToys.MouseWithoutBorders.exe`, then restore original firewall rules.

### Service mode and elevated controls

- [ ] **Non-elevated Service mode and Uninstall service gating** [ID: MWB-SERVICE-NONADMIN-GATE] [ADMIN: NO]
  In a standard-user session with `Use Service` disabled, inspect the Service settings group. Verify
  the `Use Service` toggle and `Uninstall service` card are disabled and the informational
  administrator notice (`This setting can only be changed when running as administrator`) is visible.

- [ ] **Elevated Service mode, encrypted key storage and remote elevated/lock control** [ID: MWB-SERVICE-MODE-ADMIN] [ADMIN: YES]
  In an authorized elevated session (and with a second networked PC on console sessions for remote
  control/lock subconditions), toggle `Use Service` on and off, verify process identities, encrypted
  key storage, elevated-app and remote lock/unlock behavior, and `Uninstall service`.
  - **MWB-SERVICE-MODE-ADMIN.toggle-restart**: Toggling `Use Service` on and off restarts MWB processes each time; when enabled, `PowerToys.MouseWithoutBordersService.exe` and `PowerToys.MouseWithoutBorders.exe` run as `LocalSystem` while `PowerToys.MouseWithoutBordersHelper.exe` runs non-elevated.
  - **MWB-SERVICE-MODE-ADMIN.key-encryption**: In service mode, `SecurityKey` is stored DPAPI-encrypted (`mwb-dpapi:v1:...` / `mwb-dpapi:` prefix); elevated Settings loads and displays the decrypted key across page reloads, non-elevated Settings masks it and disables pairing controls, and mode transitions display `PairingSetupRequired` guidance until re-paired.
  - **MWB-SERVICE-MODE-ADMIN.elevated-remote-and-lock**: Across two connected PCs, elevated windows and remote lock/unlock (`Win+L`) are controllable only when `Use Service` (or elevated PowerToys for elevated windows) is enabled, and cannot be controlled or unlocked when disabled.
  - **MWB-SERVICE-MODE-ADMIN.uninstall-service**: With `Use Service` disabled in an elevated session, `Uninstall service` is enabled and removes the `PowerToys.MWB.Service` Windows service cleanly.

- [ ] **Group Policy enforcement including policy-defined IP mapping rules** [ID: MWB-GPO-POLICIES] [ADMIN: YES]
  In an authorized elevated session with `AllowRunnerRestart=$true` declared on the borrowed Settings
  resource before capture, preserve the exact existence, values, and kinds of touched registry values
  under `HKLM\Software\Policies\PowerToys`, apply Mouse Without Borders Group Policy values, reload
  Runner (`Restart-PtRunner`), verify Settings UI InfoBars and control locking, and restore baseline
  policy and runtime state.
  - **MWB-GPO-POLICIES.enablement-and-service**: `ConfigureEnabledUtilityMouseWithoutBorders` and `MwbAllowServiceMode` lock the module enablement and `Use Service` toggles with GPO InfoBars and enforce Runner/worker state after restart.
  - **MWB-GPO-POLICIES.behavior-and-ui**: `MwbClipboardSharingEnabled`, `MwbFileTransferEnabled`, `MwbUseOriginalUserInterface`, `MwbDisallowBlockingScreensaver`, `MwbSameSubnetOnly`, and `MwbValidateRemoteIp` lock their corresponding Settings cards with GPO InfoBars and override user settings.
  - **MWB-GPO-POLICIES.ip-mapping-rules**: `MwbDisableUserDefinedIpMappingRules` and `MwbPolicyDefinedIpMappingRules` display the read-only policy IP mapping InfoBar and apply policy rules even when user-defined `Name2IP` is empty.
  - **MWB-GPO-POLICIES.restore-readback**: Restoring the original touched registry values/kinds/existence, repeating authorized `Restart-PtRunner`, and reopening Settings restores baseline enablement, control gating, and worker mode.

### Remote input, clipboard sharing and drag-and-drop (two-PC)

- [ ] **Remote mouse/keyboard control and horizontal scrolling** [ID: MWB-REMOTE-INPUT] [ADMIN: NO]
  Requires two to four networked PCs running installed PowerToys on active physical console sessions.
  Test remote pointer/keyboard delivery and horizontal scrolling across connected PCs.
  - **MWB-REMOTE-INPUT.mouse-keyboard**: Moving across screen edges or switching via `Ctrl+Alt+F1..F4` accurately delivers mouse movement, clicks, and keyboard input on the target PC (and across up to four connected PCs when available).
  - **MWB-REMOTE-INPUT.horizontal-scroll**: Horizontal mouse wheel / tilt scrolling works as expected on the active remote PC in an MWB session.

- [ ] **Constrained local network stability** [ID: MWB-NETWORK-CONDITIONS] [ADMIN: NO] [CLARITY: VAGUE-THRESHOLDS]
  Requires two networked PCs running installed PowerToys on active physical console sessions under
  degraded LAN conditions (agreed bandwidth, latency, duration, and delivery thresholds must be
  defined before assigning a deterministic PASS/FAIL).
  - **MWB-REMOTE-INPUT.network-conditions**: Connection remains stable and responsive under degraded local network conditions (low bandwidth / high latency).

- [ ] **Cross-PC clipboard sharing for text, screenshots and files** [ID: MWB-CLIPBOARD-SHARING] [ADMIN: NO]
  Requires two connected PCs running installed PowerToys on active physical console sessions with
  `Share clipboard` and `Transfer copied files` enabled. Test text, screenshot, single-file (<100 MB),
  and multi-file/directory copy behavior across peers.
  - **MWB-CLIPBOARD-SHARING.text-and-image**: Text and screenshots captured via PrintScreen or `Win+Shift+S` on PC 1 paste accurately on PC 2.
  - **MWB-CLIPBOARD-SHARING.single-file**: Copying a single disposable file under 100 MB in File Explorer on PC 1 pastes onto PC 2 with matching bytes.
  - **MWB-CLIPBOARD-SHARING.multi-file-limit**: Selecting multiple files or directories in File Explorer transfers at most the first selected file (directories and multi-file sets are not bulk-copied).

- [ ] **Cross-PC Explorer drag-and-drop and hotkey-switch exclusion** [ID: MWB-DRAG-DROP] [ADMIN: NO]
  Requires two connected PCs running installed PowerToys on active physical console sessions with
  `Share clipboard` and `Transfer copied files` enabled. Test dragging a disposable file (<100 MB)
  across the screen edge versus switching machines by hotkey.
  - **MWB-DRAG-DROP.edge-transfer**: Dragging a single file (<100 MB) from File Explorer across the screen border displays the drag-drop cursor icon and copies the file onto the target PC on release.
  - **MWB-DRAG-DROP.hotkey-no-drop**: Pressing `Ctrl+Alt+F1..F4` to switch directly to the target PC without crossing the screen border does not transfer or drop the file.
