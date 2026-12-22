# Shortcut Guide — module verification profile

## Module facts

Resolve `<install>` from the parent directory of `(Get-PtLifecycleRunner).path` in the current session.

| Field | Value |
|---|---|
| **PT module** | `Shortcut Guide` (SG); source: `src\modules\ShortcutGuide\` |
| **Settings file** | `%LOCALAPPDATA%\Microsoft\PowerToys\Shortcut Guide\settings.json` |
| **Exe** | `<install>\WinUI3Apps\PowerToys.ShortcutGuide.exe` |
| **Default hotkey** | `Win+Shift+/` (`properties.open_shortcutguide`) |
| **Named event** | `ShortcutGuide.Trigger` (`Local\ShortcutGuide-TriggerEvent-d4275ad3-2531-4d19-9252-c0becbd9b496`) |
| **Per-user manifests** | `%LOCALAPPDATA%\Microsoft\WinGet\KeyboardShortcuts` |
| **Bundled manifests** | `<install>\WinUI3Apps\Assets\ShortcutGuide\Manifests` |
| **Index generator, if shipped** | `<install>\WinUI3Apps\PowerToys.ShortcutGuide.IndexYmlGenerator.exe` |

Use `Get-PtSgLifecycleProfile` with the [module lifecycle helpers](../guides/module-lifecycle.md).
SG is resident. Runner owns the trigger event, so it must be present when enabled but
can survive disable. Confirm shutdown by tracking the SG process and host, not the event.

## Entry paths

Load the [release checklist](../release-checklist/shortcut-guide.md) with `Import-PtAssertionInventory`.
Establish [recording](../guides/recording-workflow.md) and [resource ownership](#fixtures-and-restoration)
before activation. Guard the exact foreground HWND with `Assert-PtForegroundOrAbort -Hwnd`;
compare Runner and target integrity for keyboard hooks. Apply [pre-flight policy](../guides/pre-flight.md)
only to the affected variants.

| Assertion | Entry path |
|---|---|
| Content or navigation | `Invoke-PtSharedEvent -Name 'ShortcutGuide.Trigger'` exercises downstream behavior, not a binding. |
| Binding or excluded app | Send the configured chord without recorder dwell. Default: `Send-PtChord -Hwnd <tracked-window> -Mods 0x5B,0x10 -Key 0xBF`. |
| Hold threshold or release | `Invoke-PtHeldKeys -Hwnd <tracked-window> -Keys 0x5B -Action { ... }`; repeat with `0x5C`. Observe while held, then after release. |
| Quick Access or Settings rail | Use the [actual tile or rail item](#quick-access-and-settings). `PowerToys.exe --open-settings=ShortcutGuide` is setup only. |
| Search accelerator | With focus elsewhere in the full guide and no shortcut recorder open, send Ctrl+F and observe focus. Directly focusing the Edit bypasses the accelerator. |

### Composed flows

`pt-shortcut-guide.ps1` requires an existing local workspace, an owned foreground
identity from `Get-PtWindowIdentity`, released modifiers and a [ready, hidden host](#observation-rules).
Do not adopt an open guide or Start/Search panel, force focus after entry or retry activation.

- `Invoke-PtShortcutGuideCycle` opens the guide, runs the observation callback and
  closes it. Choose the entry and close routes explicitly.
- `Open-PtShortcutGuide -ForegroundTarget $target -Workspace $workspace -Entry Chord`
  sends the binding once and returns a session after search, rail and Close stabilize.
  Use `-Entry NamedEvent` only for downstream checks.
- `Close-PtShortcutGuide -Session $session -Route CloseButton` waits for the full guide
  to hide. `Chord` requires an unchanged binding. `Escape` requires an empty Edit;
  use guarded key input for query clearing and whitespace cases.
- `OutsidePane` measures the whole `WindowSelector`, not the narrower `PaneRoot` rail.
  It requires an unobscured point outside the content but inside both the host and
  original owned window. No safe point means no click; deactivation is a different route.
- `Invoke-PtShortcutGuideHold` requires the configured `Indicators` or `FullGuide` mode.
  It adds the hold duration to the timeout and releases the key in `finally`. Read
  `AfterRelease` for the state captured before cleanup closes a retained guide. To test Escape on that same
  guide, use `Invoke-PtHeldKeys` directly and send guarded Escape after release.

Cycle and hold callbacks receive the session followed by the original `-ArgumentList`
objects. Check the returned `Output` count before attaching evidence. A cycle callback
must leave the guide visible. Both flows clean up on error. For standalone operations,
release owned input, then use `Restore-PtShortcutGuideSession -Session $session` or
`-ReceiptPath` in `finally`. Cleanup does not prove a close route.

### Quick Access and Settings

A newly enabled SG can briefly take focus. After a start, resolve the host with
`Wait-PtShortcutGuideHost` and pass its window identity to `Wait-PtShortcutGuideInitialized`.
Require a hidden host and a listener-start log entry timestamped since this process started.
An event handle or log modification time is insufficient. Skip this wait when disabled.

Open Quick Access via `Invoke-PtRunnerTrayCommand -State (Get-PtRunnerRestartState) -Command QuickAccess`.
Use its read-only `-Observe` callback before tray overflow cleanup can deactivate the
flyout. Run `Wait-PtShortcutGuideQuickAccess` against the foreground `PowerToys.QuickAccess.exe`
window for the expected enablement. For `Save-PtSgEntryCapture`, probe with
`Get-PtSgQuickAccessState` and check readiness with `Test-PtSgQuickAccessReady`.
For both entry routes, supply a safe physical `-Region` inside the observed window
and `-OpaqueBackgroundIdentity` covering the crop behind any transparency. Both
windows must be registered as owned. For borrowed windows retain UIA observations
instead of adopting them or capturing the desktop.

Require two matching observations of a non-minimized, uncloaked foreground window,
its controls and tile availability. Recheck the live flyout before invoking the enabled
tile once; observe the resulting overlay count and content. Check disabled and re-enabled
states independently. Retry only observations/capture, not the action. Discard unsafe
pixels; a safe capture that misses readiness is evidence, not a passing screenshot.

For the rail, use `Invoke-PtShortcutGuideSettings -Session $guideSession -SettingsTarget $settings`.
The item handles `Tapped`, not selection alone. Use `Get-PtSgSettingsLandingState` to
confirm the existing Settings HWND is foreground with SG selected. Record guide visibility
separately; do not force focus, relaunch Settings or require guide closure.

## UI state-transition map

Regular activation means a non-hold entry. Track the opening source even when the pane
looks identical. From hidden, an excluded app suppresses opening and Windows-key Off
disables hold activation. Landmarks identify the surface, not an assertion verdict.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Enable through Settings; wait for host readiness | Enabled, hidden | Live module host with no visible pane/callouts; saved enablement observed separately |
| Enabled, hidden | Regular activation; foreground application not excluded | Full guide | Realized guide pane with search Edit and application rail |
| Enabled, hidden | Windows hold reaches configured threshold; indicator mode and foreground not excluded | Taskbar indicators | Taskbar callouts without the full guide pane |
| Enabled, hidden | Windows hold reaches configured threshold; full-guide mode and foreground not excluded | Full guide | Guide pane/search/rail; opening source recorded as Windows hold |
| Taskbar indicators | Press/release a taskbar number while Windows remains held | Taskbar indicators | Callout surface remains; foreground routing is read separately |
| Taskbar indicators | Release Windows, regardless of the full-guide release setting | Enabled, hidden | Indicator surface gone; resident host retained |
| Taskbar indicators | Regular activation | Full guide | Guide pane/search/rail; activation source is now regular |
| Full guide | Escape with a non-whitespace search query | Full guide | Pane remains; cleared search Edit establishes the next Escape branch |
| Full guide | Release Windows; opened by hold and close-on-release enabled | Enabled, hidden | Pane hidden; resident host retained |
| Full guide | Release Windows; opened by hold with close-on-release disabled, or opened by regular activation | Full guide | Guide pane remains available |
| Full guide | Regular activation while the current opening source is Windows hold | Full guide | Same pane, search focused; activation source changes to regular |
| Full guide | Regular activation while the current opening source is already regular | Enabled, hidden | Pane hidden; resident host retained |
| Full guide | Close button, Escape with an empty or whitespace-only query, outside-pane click, or deactivation in a Release build | Enabled, hidden | Guide pane gone; do not infer process exit |
| Any enabled state | Disable through Settings | Disabled | Tracked module process/host exits; Runner-owned named-event existence is not a landmark |

## Control locator and interaction index

Scope each match to the current HWND, page and parent. `>` denotes scope, not necessarily
a direct child. Match localized names, not XAML resource keys. Require a unique match
and re-resolve after transitions. Never force a disabled control.

**Shortcut Guide Settings page.** Activate the visible Settings window and select
`ShortcutGuideNavItem`. Dependent controls require enablement.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Shortcut Guide - enable switch | Enable card > ToggleSwitch `AutomationId=Toggle_ShortcutGuide` when exposed, named Shortcut Guide in the current language. | Use the lifecycle helper only for a differing state. Re-resolve the host after a cycle. |
| Activation shortcut | Activation Shortcut card > Button `AutomationId=EditButton`. | Use the [shortcut recorder](../guides/shortcut-recorder.md) with the addressing below. Save commits; Cancel discards. |
| Windows-key behavior | ComboBox `AutomationId=ShortcutGuide_WindowsKeyAction`. | Select the observed option by name. Exercise the physical hold separately. |
| Hold duration | Expanded Windows-key action group > NumberBox `AutomationId=ShortcutGuide_PressTime` > child Edit. | When mode is not Off, replace the Edit text and commit with Enter or focus loss inside Settings. Do not set ValuePattern on the wrapper. |
| Close on Windows-key release | Group `ShortcutGuideWindowsKeyAction` > CheckBox `AutomationId=ShortcutGuide_CloseOnWindowsKeyRelease`. | Select Open Shortcut Guide first. `Set-PtShortcutGuideCloseOnRelease -SettingsTarget $settings -Enabled $enabled` checks UI and saved state and restores expansion. Restore `Before` with the same helper. |
| Excluded applications | Expanded `ShortcutGuideDisabledApps` group > localized multiline Edit. | Set executable names, one per line, through ValuePattern. Text updates on change. |
| Theme | Appearance & behavior > ComboBox named Theme. | Select the localized option by name; preserve the original selection. |
| Window position | Appearance & behavior > ComboBox named Window position. | Select Left/Right for the guide pane, not the Windows taskbar. |

**Full guide.** Scroll or filter to realize the intended row before acting.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Application shortcut page | Navigation rail > ListItem; IDs include `Microsoft.PowerToys` and `+WindowsNT.Shell`. | Select/invoke using its supported pattern or click the realized item. Re-resolve the page. The Settings footer is not an app page. |
| Search shortcuts | Group `AutomationId=ShortcutGuide_SearchBox` > Edit `AutomationId=TextBox`. | Set the child Edit's value, not the AutoSuggestBox wrapper. Empty text clears it. |
| Pin / Unpin shortcut | Exact shortcut row > owned context menu > Button/MenuItem `AutomationId=PinMenuItem`. | Right-click the row; invoke only if the current Pin/Unpin caption matches the intended action. Close unused owned menus. |

**Other Settings pages.**

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Representative module's activation shortcut | Module page > specific shortcut card > scoped `EditButton`. | Use the recorder, then open the guide normally and select `Microsoft.PowerToys` before any diagnostic refresh. |
| PowerToys display language / Restart | General Settings > ComboBox `AutomationId=Languages_ComboBox`; language-change InfoBar > Restart. | With authorization, use normal Restart, not Restart as administrator. Rediscover HWNDs and localized names; restore language the same way. |

Use [Select-PtComboBoxItem](../guides/helper-workflow.md#scoped-control-selection) with the exact
Settings HWND and observed option name. Use `-AutomationId` for Windows-key behavior
and `-ControlName` for theme and position.

For `Get-PtShortcutSnapshot`, supply the Settings HWND, workspace, `ShortcutGuideNavItem`,
`EditButton`, SG settings file and `@('properties','open_shortcutguide')`. For Color Picker
use `ColorPickerNavItem`, `ColorPicker\settings.json` and `@('properties','ActivationShortcut')`.
Use `Set-PtShortcutBinding` and `Restore-PtShortcutSnapshot` with the recorder's Ctrl-only
readiness check. Compare saved fields and button HelpText; Reset is not a user backup.

## How to observe the results

Read root `enabled."Shortcut Guide"` separately from SG `settings.json`. Under `properties`,
`open_shortcutguide` is the complete binding object. Read `.value` for `win_key_action`
(`0` Off, `1` indicators, `2` full guide), `press_time`, `close_on_windows_key_release`,
`disabled_apps`, `theme` (`dark`, `light`, `system`) and `window_position` (`0` Left,
`1` Right; older files may use strings). Confirm behavior independently of persistence.

- **Search and selection:** Use `Get-PtUiObservation -Property Text` on the scoped
  `TextBox` Edit, `Name` for its accessible label, `HasKeyboardFocus` on the intended
  control and `IsSelected` on the rail ListItem. For no results, check rendered emptiness
  and `LiveSetting` on `ShortcutGuide_NoSearchResults` (Text; UIA property `30135`, `1` = Polite).
- **Rows:** A search/navigation snapshot can require the search Group, child Edit and
  `MenuItemsHost`, not optional no-results, recommended or pinned rows. Establish the
  full [observation scope](../guides/ui-observations.md) before counting or claiming absence.
- **Reuse:** Keep the same foreground fixture and record PID and private working set,
  not private bytes. Take warm-up, cycles, idle interval and limit from the checklist.

### Observation rules

1. Resolve `Get-PtShortcutGuideHost` / `Wait-PtShortcutGuideHost` by live SG PID and
   `WinUIDesktopWin32WindowClass`, not title, `MainWindowHandle`, tooltip or `PopupHost`.
   Rediscover after restarts. Start the activation timeout only after host readiness.
2. `Get-PtShortcutGuidePresentation -GuideTarget $guide` reports `Hidden`, `FullGuide`,
   `Indicators` or `VisibleUnclassified`. The last proves neither dismissal nor content.
   Use `Wait-PtShortcutGuideContent` with `-Mode FullGuide` or `-Mode Indicators`; allow
   up to 9 seconds for cold full-guide content (`-TimeoutSeconds 9` on composed flows).
   Measure hold thresholds separately.
3. Use `Save-PtPassiveScreenshot -Path <unique-path> -Observe <stable-state-probe>` for
   overlays, menus and held keys. Window capture can change focus. Keep invalid captures
   with their sidecars. Review pixels for theme, glyphs, clipping and localization.
   Use `Invoke-PtWinApp` for recorded winapp operations.

**Monitor and shell.** Record the cursor monitor and foreground app monitor before entry.
`ShowOverlay` initially follows the cursor, but the mixed-DPI checklist requires the
foreground monitor. Report any discrepancy; do not move the cursor to mask it.
Compare physical virtual-screen rectangles without rescaling. Record `RcWork` and
taskbar visibility: auto-hide can produce a dynamic usable area. Keep the checklist's
work-area comparison and document any difference. Check for a taskbar button separately;
a pane image alone is insufficient.

**Alt+Tab.** Do not press Alt+Tab: losing focus can hide the guide. While the full guide
is visible, record the tracked host HWND and its extended window styles (`GWL_EXSTYLE`).
`WS_EX_TOOLWINDOW` set and `WS_EX_APPWINDOW` clear are sufficient for PASS unless
contradicted by direct evidence. Otherwise, a flag mismatch alone does not prove a
switcher entry; use a non-disruptive observation or mark the assertion BLOCKED.

**Indicators.** Capture the initial selected page before switching. A `<TASKBAR1-9>`
section requests the taskbar pane through `SelectedAppTaskbarVisibilityChanged`;
actual visibility also depends on taskbar visibility and valid layout. Full guide can
include callouts. Capture the taskbar and guide together; inspect `0` separately because
the presentation helper projects only `1` through `9`.

## Troubleshooting

Preserve the original action and observations. Apply the [shared taxonomy](../../SKILL.md#step-3--classification-taxonomy)
and continue independent checks. Diagnostics cannot replace a failed normal path.

| Symptom | Check | Interpretation |
|---|---|---|
| Binding does not activate | Compare recorder readiness, saved chord, exact foreground and integrity at delivery. | A named event cannot prove chord delivery or activation. |
| Start/Search takes focus | Read `Get-PtForegroundWindow` directly; wait through transient zero HWNDs. Look for Pinned/Recommended and user/Power controls, not `SearchHost` titles or `EnumWindows` alone. | Use `Restore-PtForegroundAfterShell -Hwnd <tracked-target>` only for an owned transition. Recheck before input. |
| Host only, or guide disappears early | Check mode-specific controls and capture sidecars. Retain `SgFlowReceipt` and any `SgCleanupFailure` with identities, configuration and timeline. | An incomplete tree is not zero rows. Do not retry activation or add a delay to hide early dismissal. |
| Escape closes instead of clearing | Read the Edit's actual text, not its accessible name. | `TryClearSearch` treats whitespace as empty. Missing properties are not empty values. |
| Rows stay stale | Preserve ordinary reopen and page selection before [index or cache diagnostics](#manifests-and-index). | A restart cannot prove live refresh. |
| Localization looks wrong | Compare PowerToys language, actual chrome and manifest content separately. | English manifest descriptions may be allowed; this does not excuse untranslated controls. |
| No mixed-DPI pair or routable slot | Record topology or [slot identity](#taskbar-slot-routing). | Limit the restriction to dependent observations; pane side and no-digit holds remain independent. |

## Fixtures and restoration

Before mutation, follow [session wiring](../guides/session-safety.md#mandatory-wiring-for-aligned-module-runs)
and [paired snapshots](../guides/helper-workflow.md#pair-snapshots-with-restoration-before-changing-state).
Keep the original run baseline across retries. Declare case/run ownership, semantic or
byte-exact restoration and required live content. Plan the last restart before starting.

| Resource | Capture before use |
|---|---|
| Settings and lifecycle | Enablement, SG settings, complete bindings, representative module state, system theme and `language.json` if touched. Borrow Settings; only close/reopen a test-owned instance. |
| Pins | `Shortcut Guide\Pinned.json` existence and contents plus the application-scoped live list. Restoring bytes does not refresh in-memory pins. |
| Manifest directory | Complete restorable baseline including root existence **before any SG start**. Declare owned paths and startup writes below. |
| Foreground apps | Use [owned fixtures](../guides/owned-fixtures.md) (`New-PtNotepadFixture`, `New-PtExplorerFixture`). Establish a durable foreground target, not a transient launcher. Verify authorized elevated Notepad with `Test-ProcessElevated`. |
| Desktop and input | Track HWNDs, placement, page/tab, IME, foreground, pointer, injected keys and opened surfaces. Before taskbar setup take `$baseline = Get-PtShortcutGuideTaskbarSnapshot`. |

Before Show Desktop, check that all affected windows can be restored at current integrity.
Minimize-all can change `WINDOWPLACEMENT.ptMinPosition` (see `WPF_SETMINPOSITION`);
Chromium may require restoring normal bounds while unmaximized. If exact restoration
is infeasible, avoid that variant only. Visible bounds alone do not prove placement.

### Manifests and index

- Each SG start can copy missing or newer bundled YAML, populate
  `Microsoft.PowerToys.<language>.yml` (currently `en-US`) and regenerate `index.yml`
  in-process if missing or stale. The freshness check ignores the generated PowerToys
  manifest. Account for `index.yml.tmp`. A hidden host does not prove writes finished.
  For initialization coverage use a controlled Settings disable/enable
  around the backed-up directory change; reopening a resident guide does not repeat startup.
- Keep ordinary, search and invalid-key manifests separate with unique names and exact
  process filters. For explicit regeneration, check for the shipped generator first.
  Its optional first argument selects the directory; no argument uses the per-user path.
  Check exit code, per-file errors and actual index entries, not exit code alone.
- A changed `index.yml` last-write UTC timestamp triggers reload on the next index read.
  Selecting an app reads its manifest again. Neither proves the visible page refreshed.
  Observe ordinary reopen first; record any authorized diagnostic cycle and its writes.

### Taskbar slot routing

`pt-shortcut-guide.ps1` requires a visible, horizontal, single-row primary taskbar.
Track at least three app IDs and physical bounds. Match exactly one owned target by regex
in its natural slot (1–9 or `0` for slot 10). Start from a different stable foreground
fixture. Keep the pointer off the taskbar; never drag, change pins, write Taskband or
restart Explorer. Use the same `$windowsKey` (`0x5B` or `0x5C`) throughout.

```powershell
$slots = Get-PtTaskbarSlots
$slot = Find-PtTaskbarSlot -Slots $slots -AppIdPattern $ownedAppIdPattern
$held = Invoke-PtShortcutGuideHold -ForegroundTarget $foregroundIdentity `
    -Workspace $workspace -Mode Indicators -WindowsKey $windowsKey `
    -ArgumentList @($slot, $ownedIdentity, $windowsKey) -Action {
        param($session, $slot, $target, $key)
        Invoke-PtTaskbarSlot -Slot $slot.Slot -TargetIdentity $target `
            -ExpectedAppId $slot.AppId -WhileWindowsHeld -WindowsKey $key `
            -AllowedForegroundTarget $session.GuideTarget
        Get-PtShortcutGuidePresentation -GuideTarget $session.GuideTarget
        # Capture the indicators and check Start here, while Windows is still held.
    }
```

`-WhileWindowsHeld` sends only the digit. Keep foreground, slot and input guards.
Before release, record the exact routed HWND, held keys, Start absence and a passive
indicator capture. Correct routing with lost indicators is a retention failure, not a
fixture blocker. Check `$held.AfterRelease` and Start separately from no-digit holds.

### Restoration order

1. In `finally`, release owned input and dismiss owned surfaces. Restore the pointer
   before closing dependent foreground fixtures. Use the matching removal helper
   (for example `Remove-PtNotepadFixture`) and check taskbar order and pins with
   `Assert-PtShortcutGuideTaskbarRestored -Snapshot $baseline` after fixture removal.
2. While controls are available, reverse owned pin changes and restore settings,
   original bindings, themes and language. Account for all restart effects. Quiesce
   writers before `Restore-PtFileSnapshot -ExpectedState` for existing files or
   [directory rollback](../guides/directory-snapshots.md) for owned paths and absence changes.
   Use the attributed post-state, not a new snapshot of unexplained changes.
3. Restore enablement. Never start a writer over conflicts or start an originally
   disabled SG for cache refresh. After the last required start, wait for manifest
   writes and compare disk and runtime state again. For content-only rollback of an
   already indexed PowerToys manifest, restore the file once writes stop, reselect
   the page in the initialized process, then recheck rows and hash without restarting.
4. Verify original settings, live pins, file and directory existence, owned contents,
   page/tab, IME, placement, foreground and pointer after all writes and fixture cleanup.
   Preserve unowned differences; `WholeTreeMatchesBaseline=false` is not full restoration.
   If disk and live state cannot both be restored, report incomplete cleanup, not a
   pre-restart success. Do not loop restarts.

## References

Under `src\modules\ShortcutGuide\`:

- `ShortcutGuideModuleInterface\dllmain.cpp` — `GetHotkeyEx`, `milliseconds_win_key_must_be_pressed`.
- `ShortcutGuide.Ui\Helpers\ShortcutGuideActivationPolicy.cs` — `GetActivationAction`, `ShouldCloseOnWindowsKeyRelease`.
- `ShortcutGuide.Ui\ShortcutGuideXAML\App.xaml.cs` — `HandleActivationAsync`; `OverlayWindow.xaml.cs` — `ShowOverlay`.
- `ShortcutGuide.Ui\Helpers\DisplayHelper.cs` — `GetScreenLayoutForMonitor`; `PinnedShortcutsHelper.cs` — `Save`.
- `ShortcutGuide.Ui\ShortcutGuideXAML\Controls\MainPaneControl.xaml.cs` — `Open`, `WindowSelector_SelectionChanged`, `TryClearSearch`; `ShortcutItemView.xaml.cs` — `Pin_Click`.
- `ShortcutGuide.Ui\Program.cs` — `ManifestInitializationTask`; `Helpers\PowerToysShortcutsPopulator.cs` — `Populate`.
- `ShortcutGuide.Ui\Helpers\ManifestInterpreter.cs` — `GetCachedIndexYamlFile`, `GetShortcutsOfApplication`.
- `ShortcutGuide.IndexYmlGenerator\Program.cs` — `Main(string[] args)`; `ManifestIndexGenerator.cs` — `NeedsIndexRegeneration`.

Other sources:

- `src\runner\quick_access_host.cpp` — `update_visibility_state`; `src\common\interop\shared_constants.h` — `SHORTCUT_GUIDE_TRIGGER_EVENT`.
- `src\settings-ui\Settings.UI\SettingsXAML\Views\ShortcutGuidePage.xaml` and `GeneralPage.xaml` — module controls and `Languages_ComboBox`.
- `src\settings-ui\Settings.UI.Library\ShortcutGuideProperties.cs` — binding and scalar fields.
