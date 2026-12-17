# FancyZones - module verification profile

## Module facts

Operating guide, not full-module acceptance. Each run records its tested revision, actual
coverage, visual review and restoration; source-derived recipes do not establish a PASS.

| Fact | Value |
|---|---|
| Key | `FancyZones`; recorder aliases `FancyZones` and `FZ` |
| Sources/UI | `src\modules\fancyzones\`; native host, WPF editor, WinUI Settings |
| Binaries | Runner's installation: `PowerToys.FancyZones.exe`, `PowerToys.FancyZonesEditor.exe`, optionally `FancyZonesCLI.exe` |
| Data | `%LOCALAPPDATA%\Microsoft\PowerToys\FancyZones`; general settings `enabled.FancyZones` |
| Shortcut | Default Win+Shift+OEM3; rediscover the current binding |
| Event | `FancyZones.ToggleEditor`; toggles editor lifetime, not a physical-binding test |
| Native observations | Host-owned `FancyZones_ZonesOverlay`; assigned-window property `FancyZones_zones` |

Wheel, indicator, rotation and CLI controls are build-dependent. Match the installed artifact's
source, not necessarily the product source in the verification worktree.

## Entry paths

Complete [preservation and ownership](#fixtures-and-restoration) before activation.
Do not close a borrowed editor or seed configuration to obtain a convenient starting state.

| Intent | Route |
|---|---|
| Settings/editor button | Windowing & layouts -> FancyZones -> Launch layout editor |
| Physical binding | Current chord over an owned compatible-integrity foreground fixture |
| Downstream discovery | No editor present: signal `FancyZones.ToggleEditor` once |
| Quick Access | Visible, uncloaked tray flyout -> enabled FancyZones entry; preserve its state separately |
| CLI | Installed `open-editor`/`open-settings`; inspect actual help and aliases |
| Snap/layout switch | Enabled host and owned window; actual drag/chord, not direct placement |
| Task View | `Invoke-PtTaskViewScope` over a tracked fixture; only a newly opened, identified Shell transition |

## UI state-transition map

Settings is independent. Editor main includes previews; geometry editing uses a separate
surface and Save/Cancel toolbar. Observe arrival before the next action.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Settings enable; startup observed | Enabled idle | Exact host and allocated overlay windows |
| Enabled idle | Editor entry; none present | Editor main | Main root, monitor selector, layout cards, New layout |
| Enabled idle | Begin drag; activation false | Drag inactive | Owned move loop, hidden overlays |
| Enabled idle | Begin drag; activation true | Drag active | Overlay visible during held gesture |
| Editor main | Select monitor or apply card | Editor main | Current monitor and selected card readback |
| Editor main | Right-click intended card | Editor main | Scoped layout context menu |
| Editor main | Duplicate through card/menu | Editor main | Layout list available |
| Editor main | New layout | New layout dialog | Name and grid/canvas choices |
| Editor main | Edit properties | Layout properties | Numeric/toggle controls, Save and Cancel |
| Editor main | Delete owned card | Delete confirmation | Scoped Delete/Cancel dialog |
| Editor main | Normal owned close | Enabled idle | Editor/previews absent, host retained |
| New layout dialog | Create grid | Geometry editor | Grid surface and toolbar |
| New layout dialog | Create canvas | Geometry editor | Canvas surface and toolbar |
| New layout dialog | Cancel | Editor main | Main list returns |
| Layout properties | Edit zones; grid | Geometry editor | Grid surface and toolbar |
| Layout properties | Edit zones; canvas | Geometry editor | Canvas surface and toolbar |
| Layout properties | Save | Editor main | Dialog closed |
| Layout properties | Cancel | Editor main | Dialog closed |
| Delete confirmation | Confirm owned deletion | Editor main | Confirmation dismissed |
| Delete confirmation | Cancel | Editor main | Confirmation dismissed, main list visible |
| Geometry editor | Save and apply | Editor main | Geometry surface closed |
| Geometry editor | Cancel | Editor main | Geometry surface closed |
| Drag inactive | Activation input | Drag active | Current overlays visible |
| Drag active | Deactivation input | Drag inactive | Overlays hidden while move loop continues |
| Drag active | Drop/cancel/owned target closes | Enabled idle | Held input released, overlays cleared |
| Drag inactive | Drop/cancel | Enabled idle | Move loop finished |
| Enabled idle | Disable; editor already closed | Disabled | Exact host exited, configuration off |
| Owned foreground | Real Win+Tab; Task View initially absent | Task View | Fresh Shell HWND/title/process identity |
| Task View | Scoped Escape or normal dismissal | Owned foreground | Original Shell surface hidden/absent, fixture foreground restored |

## Control locator and interaction index

The first column identifies the control for a human; English labels are discovery hints,
not locale-independent selectors. Use [scoped typed resolution](../helper-workflow.md#scoped-control-selection);
`x:Uid` is not an AutomationId. `>` describes a scoped search, not executable CSS or a
guaranteed direct-child relationship. Require a unique match and re-resolve recreated peers,
actual patterns and physical geometry after transitions.

**Settings window.** Start on the FancyZones Settings page (expand `WindowingAndLayoutsNavItem`
first if collapsed). Dependent controls require module enablement; exclude nested cards when
locating toggles or numeric fields.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| FancyZones navigation item | Borrowed Settings rail > `WindowingAndLayoutsNavItem` > `FancyZonesNavItem`. | Expand/select and verify the FancyZones page content. |
| FancyZones - enable switch | FancyZones page > `AutomationId=EnableFancyZonesToggleSwitch` (TogglePattern). | Use the [lifecycle adapter](../module-lifecycle.md) and require the actual process result. |
| Launch layout editor | Enabled FancyZones page > `Button` `AutomationId=LaunchLayoutEditorButton`. | Use a physical CLI click when InvokePattern is absent. |
| Activation / zone shortcut | FancyZones page > unique setting row > scoped `ShortcutControl` button (`ResetBtn` in the dialog is a `Hyperlink`, not a `Button`). | Establish foreground before opening the dialog; use the [shortcut recorder](../shortcut-recorder.md) for Save/Cancel/Reset, then test the real binding. |
| FancyZones option controls | FancyZones page > intended expanded card > typed toggle, ComboBox or numeric peer (scroll **Window behavior** / **Overlapping zones** into view to realize virtualized controls; transparency label is `"Make the dragged window transparent"`). | Use `Set-PtFancyZonesBoolean` (excluding nested cards) or the control's supported pattern. |

**FancyZones Editor — main list, dialogs & properties.** Resolve controls in the exact
editor HWND and its active modal dialog before operating cards or layout properties.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Monitor selector | Editor main > `List` `AutomationId=Monitors` > current child. | Use `Select-PtFancyZonesMonitor` (native monitor number maps to UI ordinal) and verify selection. |
| Apply layout card | Editor main (selected monitor) > unique card Name with `ControlType=ListItem`. | Use `Apply-PtFancyZonesCaseLayout`: click, observe selection and exact persisted device assignment. |
| Create new layout | Editor main > `NewLayoutButton` > New layout dialog: `LayoutNameText`, `GridLayoutRadioButton`, `CanvasLayoutRadioButton`, scoped Create. | Invoke `NewLayoutButton`, set name and layout type, then invoke scoped Create. |
| Edit layout parameters | Actual layout properties > `EditLayoutButton`, `TemplateZoneCount`, `Spacing`, `SensitivityInput`, `spaceAroundSetting`. | Use supported numeric/toggle input, then Save or Cancel. |
| Duplicate layout | Intended template or custom card > `createFromTemplateLayoutButton`, `duplicateLayoutButton` or scoped menu. | Use `Copy-PtFancyZonesCaseTemplate` for templates; verify a new UUID, not just a caption. |
| Delete custom layout | Owned custom card > `deleteLayoutButton` or Delete menu > scoped confirmation. | Verify the owned UUID first, then invoke scoped confirmation. |
| Quick-layout key | Custom layout properties (not template properties) > `ComboBox` `quickKeySelectionComboBox`. | Select a collision-free digit and Save. |
| Set orientation default | Layout properties > `SetLayoutAsHorizontalDefaultButton`, `SetLayoutAsVerticalDefaultButton` (selected IDs: `HorizontalDefaultLayoutButton`, `VerticalDefaultLayoutButton`). | Invoke and Save; verify selected state separately. |
| Observe orientation default | Reopened owned custom properties > actual visible selected/unselected default button. | Use `Save-PtFancyZonesDefaultEvidence` to retain typed state and the exact control crop. |

**FancyZones Editor — geometry editor (Canvas & Grid).** Bind the editing surface and its
Save/Cancel toolbar separately after entering geometry edit mode.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Enter geometry editor | Layout properties or card menu > `editZoneLayoutButton` or Edit zones menu item. | Invoke and bind the geometry surface and toolbar separately. |
| Canvas geometry controls | Canvas surface > `Class=CanvasZone`; `NEResize`, unique `ControlType=Button` close child (`Name="&#xE894;"`, no `AutomationId`), `newZoneButton`; toolbar Save/Cancel. | Park the center-screen floating toolbar before zone drags. `newZoneButton` (`ClickAutomationEventButton`) exposes only `ValuePattern` (no `InvokePattern`) and requires a physical click; drag/delete the topmost `CanvasZone` (`[-1]`), then commit with toolbar `Save` or `Cancel`. |
| Grid geometry controls | Grid surface > `Class=GridZone`, resize `Thumb`, `Merge zones` child `TextBlock`; toolbar Save/Cancel. | Park the center-screen floating toolbar before split/resize/merge drags. Click inside a `GridZone` to split, drag `Thumb` to resize, drag across adjacent zones and click the `Merge zones` `TextBlock`, then commit with toolbar `Save` or `Cancel`. |

**Runtime desktop, Task View & CLI.** Exercise snapping, shortcuts, Task View and CLI
directly against tracked owned fixtures and the installed binaries.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Drag owned fixture to snap | Exact owned foreground fixture > fresh physical caption hit. | Use `Invoke-PtFancyZonesCaseDrag`, verifying actual MoveBegin/MoveEnd and releasing input in `finally`. |
| Snap / cycle / switch shortcuts | Owned foreground window under current settings > actual chord/mapping. | Use `Send-PtChord` or continuous `Invoke-PtHeldKeys`. |
| Task View transition | New Shell transition > verified title, Explorer image and observed supported class. | Use `Invoke-PtFancyZonesCaseTaskView`; no class-only adoption or closing a pre-existing Task View. |
| FancyZones CLI | Installed `FancyZonesCLI.exe` > current help/aliases (not UIA). | Record arguments, exit code and output independently. `get-active-layout`/`active` prints `Layout UUID: {GUID}` (not custom display names) and on RDP hosts may display a stale `MultiMonitorDevice` (`monitor: "FancyZones"`) record; confirm live monitor assignments via `applied-layouts.json` matching `device.monitor-number` from `PrimaryScreen.DeviceName`. |

## How to observe the results

- Read live files with `Read-PtSharedFileText`; preserve read/parse errors. Scalars usually use
  `properties.<setting>.value`; inspect hotkey object shape. Canvas uses capital `X`/`Y`;
  grids use percentages/cell-child maps. UI numbering and stored indices are different.
- Filter history by owned executable **and** work area. Owning one Explorer HWND does not
  own every Explorer history record. Pair zone stamps with physical frames and actual input.
- Entry and CLI/Palette queries can rewrite editor parameters; editor entry can also write
  assignments. Normal editor close serializes assignments, custom layouts, digits, templates
  and defaults even after draft Cancel. Cancel is not a byte-identical-file guarantee.
- Editing a template can also update orientation defaults referencing that template.
  `Set-PtFancyZonesCaseZoneCount` predicts those exact dependent writes. A layout click,
  file persistence, host refresh and moved-window geometry are separate observations.
  `Wait-PtFancyZonesPersistence` waits for declared readiness and stable selected bytes;
  it does not grant ownership, replace expected state or establish a writer lock.
- Spanning replaces separate monitor records with one combined work area. Its DPI field is
  unused (`0`); monitor dimensions are physical, work-area dimensions DPI-unaware. Do not
  preserve the former array shape or apply one scaling formula to both dimension types.
  WMI failure and a `Guid.Empty` fallback do not prove monitor serial/virtual-desktop identity.
- Relayout geometry is not the requested zone mask: a zones-1-2 window can fit the remaining
  zone while retaining its original indices. `Get-PtFancyZonesRelayoutObservation` compares
  the independently expected reduced rectangle and the restored rectangle/index set.

### Input and visual observations

Coordinates require the exact surface `-w`, fresh `Rect.Left/Top/Right/Bottom` and a physical
hit check. Validate the owned modal move, not just SendInput's return. Pass callback data
through explicit `-ArgumentList` parameters; wrap collection payloads in a packet to prevent
empty-list enumeration. Recorder variables can shadow captured names.
Check `--root` scope in the pinned winapp CLI help (older builds scope search/read, not `invoke`).

Use `Save-PtOwnedControlScreenshot` for controls: it rounds bounds outward and checks runtime
identity/geometry and ancestor viewport containment before and after capture. A partially
scrolled control can report `IsOffscreen=false`; realize it fully first. Default evidence must show the actual default
control, not New layout or Save/Cancel. The opaque editor client is source-verified; this is
not permission to capture translucent overlays without an owned opaque backdrop.

For overlays/transparency, use `Save-PtFancyZonesCaseOverlayCapture` over the authored fixture.
Its opaque checkerboard provides structure for before/during/after transparency comparison.
Custom screen captures of `WS_EX_LAYERED` overlays (`FancyZones_ZonesOverlay` / translucent
dragged windows) must include `CAPTUREBLT` (`0x40CC0020`, not default `Graphics.CopyFromScreen`
`SRCCOPY`), and fixture windows should be `>= 700x500` physical pixels at `>= 200%` DPI so
caption buttons do not crowd `HTCAPTION`. Keep zone boundaries/labels relevant to the assertion
in the crop. Register all overlapping owned siblings; never whitelist Shell classes or include
unrelated windows/private names. Native alpha/stamps and a flat crop alone do not prove rendered
appearance. Review original pixels and timestamped frames for timing; a valid PNG is not an
accepted visual reference.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Drag starts without zones, drag quick-switch fails, or `FZ-QUICK.flash` misses overlay | Verify caption hit (`>=700x500` at `>=200%` DPI), MoveBegin, integrity, foreground, and options. For `Win+Ctrl+Alt+digit` during drag, temporarily set `fancyzones_shiftDrag=$false` so Shift isn't held into the chord (`Win+Ctrl+Alt+Shift+digit`). Poll `FancyZones_ZonesOverlay` at `50ms` for transient `FZ-QUICK.flash` (~300–500ms). | Input submission, extra held Shift, or slow polling are driver/timing issues, not broken snapping or flash. |
| `Win+Arrow` snaps right-half on `Win+Right` instead of zone 0 (left) | Confirm `fancyzones_overrideSnapHotkeys=true` actually reloaded before running `FZ-INDEX`/`FZ-POSITION`/`FZ-CYCLE` (otherwise Windows built-in Snap handles `Win+Right` → right half and `Win+Left` → left half). | Windows built-in Snap handling `Win+Arrow` is an un-reloaded setting, not inverted FancyZones indexing. |
| `FancyZonesCLI` reports stale monitor (`MultiMonitorDevice`) or edits Desktop 1 on a secondary desktop | On RDP hosts, `FancyZonesCLI active` can print a stale `MultiMonitorDevice` (`monitor: "FancyZones"`) entry; read `applied-layouts.json` filtered by `device.monitor-number` from `PrimaryScreen.DeviceName` (for wheel switches, drag a standalone Win32 window like `msinfo32.exe` with a small cursor nudge after Shift). On Desktop 2+, apply layouts via Editor UI instead of `FancyZonesCLI set-layout --monitor 1` (and click the card after geometry Save). | Wrong `applied-layouts.json` device record or CLI Desktop-1 scoping is a driver/CLI quirk, not broken wheel switching or virtual-desktop isolation. |
| Settings `Window behavior`, `Overlapping zones`, or `Quick layout switch` controls appear missing | FancyZones Settings virtualizes lower expanders until scrolled into view and starts `FancyZonesQuickLayoutSwitch` collapsed (hiding `FancyZonesFlashZonesOnQuickSwitch`). Scroll and expand the section before querying UIA (`"Make the dragged window transparent"` includes `"the"`). | Unscrolled or collapsed WinUI controls are not missing Settings options. |
| `FZ-LAST-ZONE.primary` misses reopen or `FZ-LAYOUT.no-spacing` shows a stale gap | For `FZ-LAST-ZONE.primary`, snap, close, and relaunch a **standalone process** (e.g., `msinfo32.exe`) instead of spawning a second window inside a helper process. After editing `custom-layouts.json`, wait `>= 1.2s`, apply on the live monitor via hotkey/Editor, and snap two **fresh** unsnapped windows. | Reused helper processes, stale zone masks, or un-reloaded `custom-layouts.json` cause false placement/gap failures. |
| `Restore-PtShortcutSnapshot` throws after `FZ-SHORTCUT.reset` | If `ResetBtn` clears `fancyzones_editor_hotkey` to `code=0`, `Restore-PtShortcutSnapshot` rejects the empty binding; catch and restore `fancyzones_editor_hotkey` via `settings.json` (and refresh Settings UI if needed) so later items aren't poisoned. | Preserve the `FZ-SHORTCUT.reset` product observation while keeping subsequent cases isolated. |
| Task View HWND missing, destroyed by Escape, or exposes 0 UIA children | Match localized title, actual Explorer identity, and supported current class (never class-only adoption); `Test-PtTrackedWindowClosed` / `Wait-PtTrackedWindowClosed` accept verified absence after Escape. On Win11, `XamlExplorerHostIslandWindow` may expose `0` UIA children for `FZ-PINNED` (`BLK-VISUAL-RENDER`). | Reused identity/read denial is not absence; unexposed Shell XAML island children are a platform UIA limitation. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Selected FancyZones files | Host/editor/CLI | Private original bytes and absence; declared writes only | Quiesce writers; guarded file-set restore | Exact final bytes/existence |
| General files and Settings | Options/navigation | Original enable bit, files, page, scroll and placement | Disable owned host, restore UI, then files | Runtime/configuration and UI agree |
| Layouts/defaults/digits | Editing/switching | Creation-owned UUIDs and collision-free mappings | Restore only declared state | Originals preserved; test additions absent |
| `FancyZonesSurface.cs` fixture | Input, geometry, capture | `Start-PtOwnedProcess`; exact siblings; opaque patterned background | Normal exit marker; tracked shutdown | Owned windows/process absent |
| `New-PtExplorerFixture` | Real Explorer interaction | Owned folder/HWND; shared process borrowed | `Remove-PtExplorerFixture` | Only owned window/folder removed |
| Editor/geometry/previews | Editor flows | Declared activation; existing editor borrowed | Cancel owned draft; register siblings; normal exit | No owned preview/surface remains |
| Task View transition | Desktop/pin observations | Initially absent visible surface; exact opening receipt | Scoped finally dismissal before host/UI cleanup | Original surface hidden/absent, foreground restored |
| Owned virtual desktop/pins | Desktop-specific cases | Nonempty observed identity; original pin/current-desktop state | Unpin and remove only created desktop | Original desktop/pins retained |
| Quick Access | Integration | Separate borrowed UI/provider | Paired surface recovery | Original Quick Access state; no owned survivor |
| Hardware/policy/upgrade fixture | Conditional matrices | Explicit authority and complete baseline | Fixture-specific recovery | Original topology, settings and installation |

Snapshot `settings.json`, `applied-layouts.json`, `custom-layouts.json`, `default-layouts.json`,
`layout-hotkeys.json`, `layout-templates.json`, `app-zone-history.json`, `editor-parameters.json`
and `last-used-virtual-desktop.json`. Capture general `settings.json`, `settings-ui.json` and
`settings-placement.json` before navigation. Logs are outside this selected-file claim.

### Helper boundaries

Use the [resource session](../session-safety.md), [owned fixtures](../owned-fixtures.md) and
[selected-file contract](../directory-snapshots.md#selected-file-preservation). Snapshots grant
no ownership; process tracking alone does not restore files, UI or virtual desktops.

`New-PtFancyZonesDriverContext` takes this run's expected selected-file snapshot, exact owned
host creation, preserved Settings identity, installed editor path and private recovery directory.
`Invoke-PtFancyZonesDriverAction` freezes record scope before input and privately retains
confirmed recovery state on errors. Add layout UUIDs, fixture paths and mappings only from
current-run ownership receipts. Native first-wins assignment identity and editor
monitor-number/last-match serialization are modeled separately.

Use `Invoke-PtFancyZonesFileAction` only for complete deterministic predeclared JSON predictions.
Do not make a desired business result a prerequisite for retaining an attributable failed
result. Unknown concurrent changes remain conflicts. No initial baseline is replaced.

The finite `scripts\tests\Test-PtFancyZonesCaseDesktop.ps1` recipe requires an initially
disabled host, existing Settings, a new workspace and the compiled owned fixture. Built-in
`Span`/`Child` flows are focused selections. Other supported runtime scenario IDs take `-CaseScript`
and frozen `-ConditionScope`; `Record-CaseCondition` preserves independent judgments in
the producing attempt. Use the existing recorder handle for same-runspace continuation.
Old scenario memberships must be mapped explicitly to the current inventory, not relabeled
inside historical reports. A stop marker blocks new actions while cleanup remains enabled.

### Restoration order

1. Release injected input and restore owned Shell transitions. Never send Escape to an
   unidentified foreground window or adopt a Task View that was already open.
2. Cancel owned drafts and normally close editor/siblings. Independently close owned
   fixtures; restore the pointer before required foreground/process changes.
3. Disable the exact owned host and observe exit. Settle the borrowed Settings UI before
   restoring its files. Use `New-PtFancyZonesCleanupPlan` with `Invoke-PtCleanupPlan`:
   unresolved Shell/editor/host dependencies block the corresponding file writes.
4. Guarded rollback restores module/general originals. Never restore an off enable bit
   while its host is still running. Independent safe cleanup still proceeds after a failure.
5. Restore original enablement where the fixture supports it, then desktop/input state.
   Any required startup is another mutation; compare again after the last writer.

### Restoration verification

Require actual file, enablement, Settings UI, pointer/input and owned-process comparisons.
Host exit, disk restoration and logical UI restoration are distinct receipts. Preserve private
recovery on conflict; do not loop restarts or move those payloads into reports/commits.

### Execution notes

The current checklist (Revision 9) retains 31 scenarios and 138 independent assertions
(including 3 consolidated scenarios / 10 assertions under `### Multi-monitor (2+ displays)`).
Reuse an owned fixture and the same save/reopen, drag/drop, window creation or layout-switch
action for all applicable assertions only when their initial states match. Keep grid/canvas,
Cancel, spanning modes, history variants and conditional hardware scopes separate; do not
invent cross-products. Run unavailable conditional coverage as scoped limitations, not a
reason to skip ordinary paths. Source/format review and helper regressions do not certify
every scenario live.

For bounded live helper acceptance, the same recipe supports `AcceptanceShell`,
`AcceptancePersistence` and `AcceptanceObservation` with the matching scripts under
`scripts\tests\cases` and `scripts\tests\fixtures\fancyzones-helper-acceptance.json`.
These three groups use `InfrastructureAcceptance`, not the module's Scenario A signoff.
The Shell group uses `-ObservationOnly` to avoid activating FancyZones.

## References

- [Checklist](../release-checklist/fancyzones.md) and [inventory](../assertion-inventories/fancyzones.json).
- [Recorder/archive](../recording-workflow.md), [observations](../ui-observations.md),
  [lifecycle](../module-lifecycle.md), [toolchain](../winapp-toolchain.md).
