# Crop And Lock — module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / source | `CropAndLock` (live Thumbnail, interactive Reparent, frozen Screenshot crops); `src\modules\CropAndLock\` |
| Runtime | `<install>\PowerToys.CropAndLock.exe`; on-demand host launched by Runner's module interface |
| Configuration | `%LOCALAPPDATA%\Microsoft\PowerToys\CropAndLock\settings.json`; root `settings.json`: `enabled.CropAndLock` |
| Default shortcuts | Reparent: `Win+Ctrl+Shift+R` (`reparent-hotkey`), Thumbnail: `Win+Ctrl+Shift+T` (`thumbnail-hotkey`), Screenshot: `Win+Ctrl+Shift+S` (`screenshot-hotkey`) |
| Named events | `CropAndLock.Reparent`, `CropAndLock.Thumbnail`, `CropAndLock.Screenshot`, `CropAndLock.Exit` |
| Selector surface | Topmost full-display window, class `CropAndLock.OverlayWindow` |
| Last verified | `0.101.2293.0` · `2026-08-19` |

Use the [checklist](../release-checklist/crop-and-lock.md) for scenario expectations.

## Entry paths

Preserve the initial enabled state, `CropAndLock\settings.json` bytes, and borrowed Settings
state using [Fixtures and restoration](#fixtures-and-restoration) before entry. Foreground the
owned target window immediately before activating a mode.

| Intent | Entry / destination |
|---|---|
| Settings | Snapshot main Settings; expand `WindowingAndLayoutsNavItem` if needed and select `CropAndLockNavItem`. |
| Hosted named event | `Invoke-PtSharedEvent -Name 'CropAndLock.Reparent' | 'CropAndLock.Thumbnail' | 'CropAndLock.Screenshot'` -> **Selecting** (`CropAndLock.OverlayWindow`). Downstream behavior only; does not prove shortcut binding. |
| Physical shortcut | Foreground owned source window, then call `Send-PtChord` with the configured chord (`0x5B,0x11,0x10` + `0x52`/`0x54`/`0x53` by default) -> **Selecting**. |

Identify the selection overlay by class (`CropAndLock.OverlayWindow`), not title:

```powershell
Invoke-PtWinApp -Arguments @('list-windows','-a','PowerToys.CropAndLock','--json') |
    ConvertFrom-Json |
    Where-Object className -eq 'CropAndLock.OverlayWindow'
```

## UI state-transition map

Settings and the source fixture coexist with the Crop And Lock process. Observe each
destination's native HWND before continuing.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Enable through Settings | Enabled, idle | Enable switch on; mode shortcuts active |
| Enabled, idle | Mode named event or configured physical shortcut; foreground source eligible | Selecting | One topmost full-display HWND with class `CropAndLock.OverlayWindow` |
| Selecting | Escape key-up (`send-keys esc -w <overlay-hwnd> --via post-message`) | Enabled, idle | Overlay HWND destroyed; zero Crop And Lock crop windows; source HWND/rect unchanged |
| Selecting | Complete a non-empty real pointer drag inside the source client area | Cropped | Topmost Thumbnail, Reparent, or Screenshot crop window created for the foreground source |
| Cropped (Thumbnail / Screenshot) | Resize cropped window | Cropped | Crop remains topmost with aspect ratio preserved (Screenshot letterboxed, not stretched) |
| Cropped | Close cropped window normally | Enabled, idle | Cropped window exits; source window intact (Reparent restores original parent, styles, rect and interaction) |
| Enabled, idle | Disable through Settings | Disabled | Mode shortcuts and events produce no process or overlay side effect |
| Settings page | Invoke a mode shortcut `EditButton` | Shortcut draft | Owned capture dialog with `PrimaryButton` (Save) and Cancel |
| Shortcut draft | Save valid chord or Cancel | Settings page | Dialog closes; persisted shortcut updated on Save only |

## Control locator and interaction index

The first column identifies the control for a human; English labels are localization hints,
not locale-independent selectors. Inspect the exact Settings or Crop And Lock HWND with
`Invoke-PtWinApp` and re-resolve volatile selectors after navigation or lifecycle changes.
Card names below are source anchors, not guaranteed UIA AutomationIds; `x:Uid` is a resource
key. `>` describes a scoped search, not executable CSS or a guaranteed direct-child relationship.

**Settings window (Crop And Lock page).** Start in an explicit Settings HWND with
`CropAndLockNavItem` selected (under `WindowingAndLayoutsNavItem`). Dependent shortcut
controls require the module to be enabled.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Crop And Lock navigation item | Settings rail > `WindowingAndLayoutsNavItem` > `AutomationId=CropAndLockNavItem`. | Expand Windowing & Layouts if needed and Select; confirm page content before acting. |
| Crop And Lock - enable switch | Enable card (`CropAndLockEnableToggleControlHeaderText`) > `ToggleSwitch`. | Toggle through the [module lifecycle](../guides/module-lifecycle.md) flow; verify disabled behavior by signaling events/shortcuts and confirming no overlay spawns. |
| Thumbnail shortcut | Enabled page > `CropAndLockThumbnailActivationShortcut` card (container **Thumbnail shortcut**) > scoped `ShortcutControl` `EditButton`. | Open dialog, record chord, invoke `PrimaryButton` to save; navigate away/back and test old and new physical chords. |
| Reparent shortcut | Enabled page > `CropAndLockReparentActivationShortcut` card (container **Reparent shortcut**) > scoped `ShortcutControl` `EditButton`. | Same shortcut-recorder workflow; keep all three mode shortcuts distinct. |
| Screenshot shortcut | Enabled page > Screenshot shortcut card (`CropAndLock_ScreenshotActivation_Shortcut`, container **Screenshot shortcut**) > scoped `ShortcutControl` `EditButton`. | Same shortcut-recorder workflow. Note: older settings files can omit `screenshot-hotkey` until any shortcut is edited in Settings. |

**Selection overlay & cropped windows.** Resolve `CropAndLock.OverlayWindow` and the
resulting cropped window strictly by HWND and process identity.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Selection overlay - cancel | Active `CropAndLock.OverlayWindow` > exact overlay HWND. | Send `winapp ui send-keys esc -w <overlay-hwnd> --via post-message`; verify overlay destruction and unchanged source window. |
| Selection overlay - create crop | Active `CropAndLock.OverlayWindow` over foreground owned source > fresh physical client-area coordinates inside the source. | Deliver a non-empty real pointer drag (`OnLeftButtonDown`/`Move`/`Up`). Without a trustworthy real drag, classify content-behavior items `BLK-DRAG-REQUIRED`. |
| Cropped window (Thumbnail / Reparent / Screenshot) | Tracked Crop And Lock crop HWND (distinct from source HWND). | Observe `WS_EX_TOPMOST`, resize wide/tall for aspect ratio and letterboxing, test interaction (none for Thumbnail; live for Reparent), and close normally to verify source restoration. |

## How to observe the results

- **Pre-selection activation:** verify exactly one `CropAndLock.OverlayWindow` spanning the
  active display; after Escape, verify zero Crop And Lock windows and an unchanged source
  HWND and rectangle.
- **Disabled module:** do not use `Test-PtSharedEvent` as the assertion because the module
  interface creates all four event handles in its constructor (`dllmain.cpp`). Signal each
  event or shortcut and verify zero process/window side effects.
- **Live vs. frozen crops:** capture before/after screenshots of both source and crop as the
  source's clock/counter advances from **A** to **B**. Thumbnail updates live without forwarding
  clicks; Screenshot stays frozen on **A** and letterboxes cleanly when resized; Reparent
  replaces the visible original, stays interactive, and restores parent, styles, rectangle and
  controls when closed.
- **Packaged compatibility:** Reparent is documented as incompatible with maximized/fullscreen
  windows, Calculator, and some multi-window/tabbed apps; verify Calculator is not damaged and
  Thumbnail still works as the fallback rather than filing a product FAIL.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Crop never appears after event/chord | Confirm a non-empty real pointer drag reached `OverlayWindow::OnLeftButtonDown/Move/Up`. At non-100% DPI (e.g. 150%), drive drags with DPI-aware `[PtDesktop]::SetCursorPos` + relative `mouse_event` (not logical-scaled `GetSystemMetrics` `MOUSEEVENTF_ABSOLUTE`), and ensure Win32 test fixtures are visible windows initialized with `SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2)` (not `-WindowStyle Hidden` DPI-unaware hosts). | Named events/hotkeys prove selector entry only; misaligned DPI drag coordinates or hidden DPI-unaware fixtures are driver bugs, not Crop And Lock defects. |
| Wrong shortcut card edited on Settings page | `CropAndLockPage.xaml` orders cards as `CropAndLockThumbnailActivationShortcut` (0), `CropAndLockReparentActivationShortcut` (1), and Screenshot (2). Always scope `EditButton` by its container AutomationId (`--root`), never by positional index. | Editing Reparent while checking `thumbnail-hotkey` causes false persistence/old-chord FAILs. |
| Frozen Screenshot pixel-hash check fails after focusing source | Foregrounding the source app deactivates the crop window and changes its titlebar/border color. Hash only the crop's **client interior** (excluding top ~55px titlebar and outer border) when verifying frozen bitmap pixels. | Full-window PNG hash mismatch on focus change is an observer bug, not a live-update defect. |
| `Test-PtSharedEvent` stays true while disabled | Module interface allocates event handles in its constructor. | Event existence is not active-module evidence; assert absence of process/overlay side effects. |
| `screenshot-hotkey` missing in legacy `settings.json` | Module falls back to compiled `Win+Ctrl+Shift+S`; editing any shortcut in Settings materializes the key and may bump version. | Preserve exact original bytes before editing; account for version/key materialization during cleanup. |
| File copy alone does not restore runtime hotkeys | Restore the captured original shortcuts through Settings UI (`pt-shortcut-recorder.ps1`) so all three runtime registrations refresh to the user's exact original bindings, verify those exact physical chords, and only then run guarded byte comparison/rollback if formatting or metadata still differs. | Raw JSON restore does not push IPC hotkey updates into a running module interface, and saving a default would overwrite a custom binding in the running module. |
| Dialog Reset clears a Win-key shortcut | Capture original dialog state before editing; restore via guarded physical chord + Save rather than Reset. | Reset can leave an unassigned shortcut instead of restoring the user's binding. |
| Ambiguous Settings target | Enumerate Settings HWNDs explicitly and rediscover volatile selectors after navigating away/back. | Multiple Settings windows make app-id-only commands ambiguous. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Win32 source window | Thumbnail, Reparent, Screenshot | Non-maximized Medium-IL Win32 fixture with changing counter/clock and interactive control; record PID, HWND, rect, styles | Close owned crop first, verify source restored, then close fixture | Source parent/styles/rect restored before exit; no orphan crop |
| Packaged app fixture | Packaged crops & fallback | Single-window compatible packaged app with changing content; Calculator only for compatibility fallback check | Close owned crop first, then owned app | Packaged app usable after crop close |
| Settings & shortcuts | All Settings/shortcut cases | Snapshot root `settings.json`, `CropAndLock\settings.json`, and Settings UI state | Restore original enablement and all three shortcuts through UI/runtime sync, then guarded byte rollback | All three physical bindings and original file bytes verified |
| Upgrade fixture | `CAL-UPGRADE` | Separately prepared, authorized v0.96 -> exact release under test upgrade with Crop And Lock explicitly enabled | Leave the Scenario A installation untouched | Compare recorded versions, enablement and shortcuts before and after upgrade |

## References

- [Checklist](../release-checklist/crop-and-lock.md).
- `src\settings-ui\Settings.UI\SettingsXAML\Views\CropAndLockPage.xaml` — enable toggle and three shortcut cards.
- `src\modules\CropAndLock\CropAndLockModuleInterface\dllmain.cpp` — `is_enabled_by_default`, constructor event creation, default hotkeys and fallback.
- `src\modules\CropAndLock\CropAndLock\main.cpp` — `ProcessCommand` mode dispatch and event listeners.
- `src\modules\CropAndLock\CropAndLock\OverlayWindow.cpp` — `CropAndLock.OverlayWindow` selector class, Escape cancellation and drag state machine.
- `src\common\interop\shared_constants.h` — all four Crop And Lock event names.
