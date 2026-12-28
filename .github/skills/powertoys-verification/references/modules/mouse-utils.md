# Mouse Utilities - module verification profile

## Module facts

**PT module group**: `MouseUtils` / **Mouse Utilities** (`MouseUtilitiesNavItem` under `InputOutputNavItem`)
**Source**: `src\modules\MouseUtils\`, `src\settings-ui\Settings.UI\SettingsXAML\Views\MouseUtilsPage.xaml`, `src\settings-ui\Settings.UI\SettingsXAML\Panels\*Panel.xaml` (one per sub-module)
**General enablement store**: `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` (`enabled.<SubModuleKey>`)
**Per-sub-module settings**: `%LOCALAPPDATA%\Microsoft\PowerToys\<SubModuleKey>\settings.json`
**Settings executable**: `<installed PowerToys directory>\WinUI3Apps\PowerToys.Settings.exe`
**Module helper**: `scripts\pt-mouse-utils.ps1`
**Checklist**: [25 scenarios retaining 56 assertions](../release-checklist/mouse-utils.md), loaded directly via `Import-PtAssertionInventory`.

Mouse Utilities hosts seven independently toggled sub-modules on one Settings page:

| Sub-module key | Settings display header | Runtime binary & host identity | Lifecycle class | Default enabled | Default shortcut / activation | Named event (`scripts\pt-shared-events.ps1`) |
|---|---|---|---|---|---|---|
| `FindMyMouse` | Find My Mouse | `PowerToys.FindMyMouse.dll` inside `PowerToys.exe`; overlay window class `FindMyMouse` | `RunnerHosted` | Yes | Double-press Left Ctrl (custom shortcut default `Win+Shift+F`) | `FindMyMouse.Trigger` |
| `MouseHighlighter` | Mouse Highlighter | `PowerToys.MouseHighlighter.dll` inside `PowerToys.exe`; overlay window class `MouseHighlighter` | `RunnerHosted` | Yes | `Win+Shift+H` | `MouseHighlighter.Trigger` |
| `MouseJump` | Mouse Jump | `WinUI3Apps\PowerToys.MouseJump.dll` launches `WinUI3Apps\PowerToys.MouseJump.WinUI3.exe` (window title `MouseJump.WinUI3`) | `Resident` | No | `Win+Shift+D` | `MouseJump.Show`, `MouseJump.Terminate` |
| `MousePointerCrosshairs` | Mouse Pointer Crosshairs | `PowerToys.MousePointerCrosshairs.dll` inside `PowerToys.exe`; overlay window class `MousePointerCrosshairs` (also hosts Gliding Cursor) | `RunnerHosted` | No | `Win+Alt+P` (Gliding Cursor: `Win+Alt+.`) | `MouseCrosshairs.Trigger` |
| `CursorWrap` | CursorWrap | `PowerToys.CursorWrap.dll` inside `PowerToys.exe`; hidden display-change window `CursorWrapDisplayChangeWindow` | `RunnerHosted` | No | `Win+Alt+U` | `CursorWrap.Trigger` |
| `AutoHideCursor` | CursorHide | `PowerToys.AutoHideCursor.dll` inside `PowerToys.exe` supervises `PowerToys.AutoHideCursor.exe` when enabled with at least one active trigger | `OnDemand` (conditional worker) | No | Hide on typing / Hide on idle (no shortcut) | None |
| `MouseButtonLock` | Mouse Button Lock | `PowerToys.MouseButtonLock.dll` inside `PowerToys.exe` (`WH_MOUSE_LL` hook; no window or worker process) | `OnDemand` (config-only) | No | Hold enabled button past `hold_duration_ms` (default RMB `1200` ms) | None |

Distinguish shipped defaults above from the machine's live `settings.json` values before driving. Resolve installed binaries relative to the verified current-session `PowerToys.exe` process rather than a hardcoded install directory. Run Scenario A through `templates\verification-run.ps1` with `-ResourcePlan` and `-CleanupPlan`.

## Entry paths

Choose the entry route that exercises the assertion under test; never substitute a Named Event for a physical hotkey-binding, double-tap, drag, edge-crossing, or button-hold claim. Complete baseline snapshots and ownership registration in [Fixtures and restoration](#fixtures-and-restoration) before mutating state.

### 1. Settings UI (`MouseUtilsPage`)

- **Pre-navigation side-effect guard**: Opening `MouseUtilsPage` can delete legacy `%LOCALAPPDATA%\Microsoft\PowerToys\Find My Mouse\settings.json` and its directory (`MouseUtilsPage.xaml.cs:22-26`) and can create or upgrade all seven sub-module settings stores (`MouseUtilsViewModel` constructor). Capture all seven sub-module file/directory baselines **and** the legacy `Find My Mouse` directory snapshot (`Get-PtDirectorySnapshot`) **before** navigating via either route below, or block navigation when safe restoration of a pre-existing legacy directory is unavailable.
- **From an existing borrowed Settings window**: ensure the window is wide enough to expose the NavigationView pane (`SW_SHOWMAXIMIZED` avoids shrinking a narrow normal rectangle into compact hamburger mode), expand `InputOutputNavItem` if `MouseUtilitiesNavItem` is absent, then invoke `MouseUtilitiesNavItem` and wait for `MouseUtils_FindMyMouseToggleId`.
- **Direct Runner deep link** (when no borrowed Settings window exists or a route explicitly tests deep linking): `<RunnerDir>\PowerToys.exe --open-settings=MouseUtils`.
- Use Settings UI controls (`ToggleSwitch`, `ShortcutControl`, `ComboBox`, `NumberBox`, `Slider`, `ColorPickerButton`, `CheckBox`, `TextBox`) to verify UI-to-IPC-to-persistence flows; never overwrite `settings.json` to bypass a Settings UI claim. **Settings reload boundary**: the six Runner-hosted Mouse Utilities DLLs (`AutoHideCursor`, `CursorWrap`, `FindMyMouse`, `MouseButtonLock`, `MouseHighlighter`, `MousePointerCrosshairs`) read `settings.json` only once in their module constructor (`init_settings` / `LoadSettings`) and update live **only via Settings UI IPC (`set_config`)**. Editing `settings.json` on disk and cycling a module toggle off/on does **not** reload updated properties into an already-loaded DLL. Only `PowerToys.MouseJump.WinUI3.exe` reloads `MouseJump\settings.json` dynamically.

### 2. Physical input gestures (bindings, clicks, drags, wraps, holds)

- Verify interactive desktop attachment (`pt-session-diagnose.ps1`) and matching integrity between the automation shell, `PowerToys.exe`, and any foreground fixture before injecting input.
- Minimize or move Settings clear of the desktop sampling area (or surface an owned opaque dark backdrop fixture) before injecting clicks, drags, or pixel probes so synthetic clicks never land on Settings controls.
- Use `Move-PtMouseUtilsPointer` (`SendInput` with `MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`) before relative movements so RDP sessions keep relative deltas anchored to the moved coordinates.
- Use `Send-PtMouseUtilsKeyAction` (delegating to `Send-PtChord`, which sets extended-key flags automatically by VK code: `-Key 0xA2 -DoubleTap` / `-Key 0xA3 -DoubleTap` for Left/Right Ctrl double-press, `-Modifiers <vks> -Key <vk>` for chords such as `Win+Shift+H` / `Win+Alt+P` / `Win+Shift+D` / `Win+Alt+U` / `Win+Alt+.`, and `-Key <vk>` alone for single taps like Escape) and `Invoke-PtMouseUtilsButton` for Left/Right/Middle press, hold, drag, and release.

### 3. Named Events (downstream behavior only)

- `Invoke-PtSharedEvent` supports `FindMyMouse.Trigger`, `MouseHighlighter.Trigger`, `MouseCrosshairs.Trigger`, `MouseJump.Show`, `MouseJump.Terminate`, and `CursorWrap.Trigger`.
- Use `Test-PtSharedEvent` to verify sub-module event creation/teardown on enable/disable, or `Invoke-PtSharedEvent` as a downstream trigger for pure appearance/rendering assertions (colors, alpha, radius, zoom, animation, borders, presets) when shortcut binding is tested separately.
- `AutoHideCursor` and `MouseButtonLock` expose no shared Named Events; observe them through worker process presence, `Get-PtMouseUtilsCursorFingerprint`, and `Get-PtMouseUtilsButtonLockState`.

## UI state-transition map

States are tracked per sub-module; multiple sub-modules can be enabled concurrently on the same Settings page. Landmarks identify surface readiness only, not product pass/fail outcomes.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Sub-module disabled | Toggle its Settings `ToggleSwitch` On | Sub-module enabled, idle | General `settings.json` `enabled.<SubModule>` is `true`; Runner-hosted sub-modules create their trigger event (where applicable); `MouseJump` starts `PowerToys.MouseJump.WinUI3.exe`; `AutoHideCursor` starts `PowerToys.AutoHideCursor.exe` when at least one trigger checkbox is checked |
| `FindMyMouse` enabled, idle | Configured activation (double Left/Right Ctrl, optional Win hold, shake, custom chord, or `FindMyMouse.Trigger`) while foreground app is not excluded and Game Mode gate permits | `FindMyMouse` overlay visible | Window class `FindMyMouse` is visible and not cloaked |
| `FindMyMouse` overlay visible | Any non-trigger keyboard key press, mouse button click, or Escape | `FindMyMouse` enabled, idle | Window class `FindMyMouse` is hidden; trigger event remains available |
| `MouseHighlighter` enabled, idle | Configured shortcut (`Win+Shift+H`), `MouseHighlighter.Trigger`, or `auto_activate=true` on enable | `MouseHighlighter` overlay active | Window class `MouseHighlighter` is visible and not cloaked; clicks/drags or Spotlight backdrop render in the configured mode |
| `MouseHighlighter` overlay active | Configured shortcut again or `MouseHighlighter.Trigger` | `MouseHighlighter` enabled, idle | Window class `MouseHighlighter` is hidden |
| `MousePointerCrosshairs` enabled, idle | Configured shortcut (`Win+Alt+P`), `MouseCrosshairs.Trigger`, or `auto_activate=true` on enable | `MousePointerCrosshairs` overlay visible | Window class `MousePointerCrosshairs` is visible and not cloaked |
| `MousePointerCrosshairs` enabled, idle | Gliding Cursor shortcut (`Win+Alt+.`) | Gliding Cursor active | Window class `MousePointerCrosshairs` is visible and cursor glides automatically |
| `MousePointerCrosshairs` overlay visible | Configured shortcut again or `MouseCrosshairs.Trigger` | `MousePointerCrosshairs` enabled, idle | Window class `MousePointerCrosshairs` is hidden |
| Gliding Cursor active | Escape key | `MousePointerCrosshairs` enabled, idle | Window class `MousePointerCrosshairs` is hidden and cursor stops moving |
| `MouseJump` enabled, idle | Configured shortcut (`Win+Shift+D`) or `MouseJump.Show` | `MouseJump` preview visible | `PowerToys.MouseJump.WinUI3.exe` top-level window titled `MouseJump.WinUI3` is visible and not cloaked |
| `MouseJump` preview visible | Left-click inside preview pane | `MouseJump` enabled, idle | `MouseJump.WinUI3` window hides; resident process remains running |
| `MouseJump` preview visible | Escape key or foreground switch to another window | `MouseJump` enabled, idle | `MouseJump.WinUI3` window hides without moving the cursor |
| `CursorWrap` enabled, idle | Configured shortcut (`Win+Alt+U`), `CursorWrap.Trigger`, or `auto_activate=true` on enable | `CursorWrap` wrapping active | Outer monitor edge crossings wrap according to wrap mode, activation mode, drag guard, and single-monitor guard |
| `CursorWrap` wrapping active | Configured shortcut again or `CursorWrap.Trigger` | `CursorWrap` enabled, idle | Edge crossings clamp at monitor edges |
| `AutoHideCursor` enabled, worker running | Both `hide_on_typing` and `hide_on_idle` unchecked | `AutoHideCursor` enabled, worker stopped | `PowerToys.AutoHideCursor.exe` exits; Settings toggle stays On |
| `AutoHideCursor` enabled, worker running | Idle timeout elapses (`hide_on_idle=true`) or physical keystroke (`hide_on_typing=true`) | System cursor hidden | `Get-PtMouseUtilsCursorFingerprint` reports `IsHidden=true` (`ColorNonZero=0`, `MaskNonFF=0`) |
| System cursor hidden | Mouse movement or click (injected or physical), or disabling module | System cursor visible | `Get-PtMouseUtilsCursorFingerprint` reports `IsHidden=false` |
| `MouseButtonLock` enabled, unlocked | Press enabled button, hold `>= hold_duration_ms` within `move_cancel_pixels`, release button | Button logically locked down | `Get-PtMouseUtilsButtonLockState` continues reporting that button down after physical release |
| Button logically locked down | Tap same button, press any other mouse button, or disable module | `MouseButtonLock` enabled, unlocked | `Get-PtMouseUtilsButtonLockState` reports all mouse buttons up |
| Any sub-module enabled | Toggle its Settings `ToggleSwitch` Off | Sub-module disabled | `enabled.<SubModule>` is `false`; trigger event closes (where applicable); `PowerToys.MouseJump.WinUI3.exe` / `PowerToys.AutoHideCursor.exe` exit; hooks unhook and system cursors restore |

## Control locator and interaction index

English names are localization hints, not locale-independent selectors. Confirm AutomationIds in a fresh UIA tree scoped to the exact Settings HWND (`-w <hwnd>`). XAML `x:Uid` values are resource keys, not AutomationIds. For every `SettingsExpander`, scroll the outer group into view, inspect its immediate child with `className="Microsoft.UI.Xaml.Controls.Expander"`, read `ExpandCollapseState`, and invoke that inner child when `Collapsed`.

**Settings window — navigation and sub-module enablement.** Requires a wide/maximized `PowerToys.Settings` HWND (`SW_SHOWMAXIMIZED`) so the NavigationView pane is expanded. Scroll each `SettingsGroup` into view before locating controls inside it.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Input & Output nav group | Settings HWND > `ListItem` `AutomationId=InputOutputNavItem` | Scroll into view and invoke when `MouseUtilitiesNavItem` is absent (collapsed). |
| Mouse Utilities nav item | Settings HWND > `ListItem` `AutomationId=MouseUtilitiesNavItem` | Scroll into view and invoke; wait for `MouseUtils_FindMyMouseToggleId` to appear. |
| Auto Hide Cursor (CursorHide) group & enable toggle | `MouseUtils_AutoHideCursorTestId` > `ToggleSwitch` `AutomationId=MouseUtils_AutoHideCursorToggleId` | Read `ToggleState` (`On`/`Off`) before invoking; wait for `ToggleState` change and `PowerToys.AutoHideCursor.exe` start/exit (when a trigger is enabled). |
| CursorWrap group & enable toggle | `MouseUtils_CursorWrapTestId` > `ToggleSwitch` `AutomationId=MouseUtils_CursorWrapToggleId` | Read `ToggleState` before invoking; wait for `CursorWrap.Trigger` event presence/absence. |
| Find My Mouse group & enable toggle | `MouseUtils_FindMyMouseTestId` > `ToggleSwitch` `AutomationId=MouseUtils_FindMyMouseToggleId` | Read `ToggleState` before invoking; wait for `FindMyMouse.Trigger` event presence/absence. |
| Mouse Button Lock group & enable toggle | `MouseUtils_MouseButtonLockTestId` > `ToggleSwitch` `AutomationId=MouseUtils_MouseButtonLockToggleId` | Read `ToggleState` before invoking; wait for `MouseUtils_MouseButtonLockOptionsId` `IsEnabled` to match. |
| Mouse Highlighter group & enable toggle | `MouseUtils_MouseHighlighterTestId` > `ToggleSwitch` `AutomationId=MouseUtils_MouseHighlighterToggleId` | Read `ToggleState` before invoking; wait for `MouseHighlighter.Trigger` event presence/absence. |
| Mouse Jump group & enable toggle | `MouseUtils_MouseJumpTestId` > `ToggleSwitch` `AutomationId=MouseUtils_MouseJumpToggleId` | Read `ToggleState` before invoking; on enable wait for current-session `PowerToys.MouseJump.WinUI3.exe` and `MouseJump.Show`; on disable wait for toggle `Off`, verified current-session process exit, and shortcut rejection (`PowerToys.MouseJump.dll` retains its constructor-created `MouseJump.Show` handle across `disable()`, so do not wait for event absence). |
| Mouse Pointer Crosshairs group & enable toggle | `MouseUtils_MousePointerCrosshairsTestId` > `ToggleSwitch` `AutomationId=MouseUtils_MousePointerCrosshairsToggleId` | Read `ToggleState` before invoking; wait for `MouseCrosshairs.Trigger` event presence/absence. |

**Settings window — Find My Mouse, Mouse Highlighter, and Mouse Pointer Crosshairs.** Each sub-module's expanders require its module enable toggle to be `On`. Expand the owning `SettingsExpander` via its inner `Microsoft.UI.Xaml.Controls.Expander` before querying child controls.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Find My Mouse — Activation method expander & mode ComboBox | `MouseUtils_FindMyMouseActivationMethodId` > header `ComboBox` (indices `0`=Left Ctrl x2, `1`=Right Ctrl x2, `2`=Shake mouse, `3`=Custom shortcut) | Select via `Select-PtComboBoxItem` or expand+invoke item; conditional cards (`Include Windows key`, shake `NumberBox`es, or `MouseUtilsFindMyMouseActivationShortcut`) materialize according to selected index. |
| Find My Mouse — Appearance & behavior expander | `MouseUtils_FindMyMouseAppearanceBehaviorId` > `ColorPickerButton` `MouseUtils_FindMyMouseBackgroundColorId`, `MouseUtils_FindMyMouseSpotlightColorId`; `NumberBox` `MouseUtils_FindMyMouseSpotlightRadiusId`, `MouseUtils_FindMyMouseAnimationDurationId`; `Slider` `MouseUtils_FindMyMouseSpotlightZoomId` | Expand first; invoke a `ColorPickerButton`'s inner `Microsoft.UI.Xaml.Controls.DropDownButton` to open the WinUI `ColorPicker` flyout, set `HexTextBox` (`#AARRGGBB` when `IsAlphaEnabled="True"`, `#RRGGBB` otherwise) + Enter, and press Escape to close the flyout. Target `MouseUtils_FindMyMouseAnimationDurationId` directly (not the outer `MouseUtilsFindMyMouseAnimationDurationMs` card) after confirming `SPI_GETCLIENTAREAANIMATION == 1` on page load. NumberBox/Slider commits immediately via IPC (`set_config`) to `FindMyMouse\settings.json` and the live DLL. |
| Find My Mouse — Excluded apps expander & TextBox | `MouseUtils_FindMyMouseExcludedAppsId` > multi-line `Edit` (`TextBox`) | Expand first; set newline-delimited process names (`UpdateSourceTrigger=PropertyChanged` persists immediately). Note: after an excluded-app double-Ctrl returns early, `FindMyMouse.cpp` can leave `m_sonarState` in `ControlUp2` until a mouse click or non-Ctrl key resets it before focusing a non-excluded window. |
| Mouse Highlighter — Activation shortcut & Auto-activate | `MouseUtils_MouseHighlighterActivationShortcutId` > header `ShortcutControl` (`EditButton`); single `CheckBox` beneath the expanded `MouseUtils_MouseHighlighterActivationShortcutId` expander (`MouseUtils_AutoActivate` is an `x:Uid` resource key, not an AutomationId) | Use `pt-shortcut-recorder.ps1` with settings path `MouseHighlighter\settings.json` and property segments `@('properties','activation_shortcut')`; toggle the expanded child checkbox via `Invoke`. |
| Mouse Highlighter — Highlight mode ComboBox & mode-specific controls | `MouseUtils_MouseHighlighterAppearanceBehaviorId` > header `ComboBox` (`0`=Spotlight, `1`=Circle highlight, `2`=Ripple); expanded cards for click/always `ColorPickerButton`s, radius/fade `NumberBox`es, or Ripple size/intensity/duration/drag-trail/release-pulse | Selecting index switches visible child cards (`IndexBitFieldToVisibilityConverter`: Spotlight=`0x1`, Circle=`0x2`, Ripple=`0x4`); re-resolve child controls after changing mode. |
| Mouse Pointer Crosshairs — Activation shortcut, Appearance & Gliding cursor | `MouseUtilsMousePointerCrosshairsActivationShortcut` (`ShortcutControl` + Auto-activate `CheckBox`); `MouseUtils_MousePointerCrosshairsAppearanceBehaviorId` (color, opacity `Slider`, radius/thickness/border/fixed-length `NumberBox`es, orientation `ComboBox`, auto-hide `CheckBox`, fixed-length `ToggleSwitch`); Gliding cursor `SettingsExpander` (scoped inside `MouseUtils_MousePointerCrosshairsTestId`, `ShortcutControl` + two `Slider`s) | Use `pt-shortcut-recorder.ps1` for `activation_shortcut` or `gliding_cursor_activation_shortcut`; expand Appearance or Gliding cursor before locating children. Note Fixed length `NumberBox` requires Fixed length `ToggleSwitch` On. |

**Settings window — Mouse Jump, Cursor Wrap, Auto Hide Cursor, and Mouse Button Lock.** Each sub-module's cards require its module enable toggle to be `On`.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Mouse Jump — Activation shortcut | `MouseUtilsMouseJumpActivationShortcut` > `ShortcutControl` (`EditButton`) | Use `pt-shortcut-recorder.ps1` with `MouseJump\settings.json` and `@('properties','activation_shortcut')`. |
| Mouse Jump — Thumbnail size edit flyout | `MouseUtils_MouseJump_ThumbnailSize` > single child `Button` (`EditButton` is an `x:Uid` resource key, not an AutomationId) > Flyout with Width (`Min=160`) and Height (`Min=120`) `NumberBox`es | Locate the card's single `Button` inside `MouseUtils_MouseJump_ThumbnailSize`, invoke it to open the flyout, set width/height values and press Enter or move focus within the flyout to commit, then press Escape to close the flyout. |
| Mouse Jump — Appearance expander & Preview type | `MouseUtilsMouseJumpAppearance` > `MouseUtils_MouseJump_PreviewType` > `ListItem` (`Compact`, `Bezelled`, `Custom`, `isInvokable=false`), `Button` `CopyStyleToCustom`, and custom style cards (`MouseUtils_MouseJump_BackgroundColor1`..`ScreenColor2`) | Expand `MouseUtilsMouseJumpAppearance`; click the target `SegmentedItem` `ListItem` via its bounding rectangle (or `winapp ui click`) — these `ListItem`s expose only `ScrollItemPattern` (not `Invoke` or `SelectionItemPattern`); custom color/thickness cards take effect when `preview_type` is `"Custom"`. |
| CursorWrap — Activation & behavior expander | `MouseUtilsCursorWrapSettingsExpander` > header `ShortcutControl`; expanded children: Auto-activate `CheckBox`, Disable during drag `CheckBox`, Wrap mode `ComboBox` (`MouseUtilsCursorWrapWrapMode`: `0`=Both, `1`=Vertical only, `2`=Horizontal only), Activation mode `ComboBox` (`MouseUtilsCursorWrapActivationMode`: `0`=Always, `1`=Holding Ctrl, `2`=Holding Shift), Disable on single monitor `CheckBox`, Disable in Game Mode `CheckBox` | Expand inner `Expander` first; use `pt-shortcut-recorder.ps1` for `activation_shortcut`; invoke checkboxes and select ComboBox items by scoped card parent. |
| Auto Hide Cursor — Behavior expander | `MouseUtilsAutoHideCursorSettingsExpander` > `CheckBox` `MouseUtils_AutoHideCursorHideOnTypingToggleId`, `CheckBox` `MouseUtils_AutoHideCursorHideOnIdleToggleId`, `NumberBox` `MouseUtils_AutoHideCursorIdleDelayId` (`1`–`60` seconds) | Expand inner `Expander`; `IdleDelayId` is enabled only when `HideOnIdleToggleId` is checked and persists milliseconds (`seconds * 1000`). |
| Mouse Button Lock — Buttons & behavior expander | `MouseUtils_MouseButtonLockOptionsId` > `CheckBox` `MouseUtils_MouseButtonLockLmbLockId`, `MouseUtils_MouseButtonLockRmbLockId`, `MouseUtils_MouseButtonLockMmbLockId`; `Slider` `MouseUtils_MouseButtonLockHoldDurationId` (`200`–`2200` ms, step `100`); `NumberBox` `MouseUtils_MouseButtonLockMoveCancelPixelsId` (`0`–`100`) | Expand inner `Expander`; invoke checkboxes; use `set-value` or focus + Left/Right keys on Hold duration slider; NumberBox commits on Enter/blur. |

**Runtime overlay, preview, and desktop gesture surfaces.**

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Owned opaque dark backdrop fixture | Run-owned borderless maximized dark WinForms/WPF window covering the sampling area and drag start/edge points (tracked by exact PID/HWND) | Keep unobstructed and non-elevated while sampling Find My Mouse, Mouse Highlighter, and Mouse Pointer Crosshairs pixels and when passing `-OwnedSurfaceHwnd` to `Invoke-PtMouseUtilsEdgeCross -HoldLeftButton`. |
| Owned Notepad fixture | `New-PtNotepadFixture -Workspace $run.Workspace` | Focus for `FindMyMouse` allowed-app exclusion check and `MouseJump` focus-loss dismissal check; close with `Remove-PtNotepadFixture`. |
| `MouseJump` preview surface | Top-level window of `PowerToys.MouseJump.WinUI3.exe` with title `MouseJump.WinUI3` (`Get-PtMouseUtilsOverlayState -SubModule MouseJump`) | Compute physical midpoint from `VisibleBounds`; move via `Move-PtMouseUtilsPointer` and click with `Invoke-PtMouseUtilsButton -Button Left -Action Click`; press Escape to dismiss without jumping. |

## How to observe the results

Separate Settings UI readback, persisted `settings.json` state, and live runtime behavior — changing a UI control does not prove persistence, and persistence does not prove visual rendering or hook behavior.

- **UIA semantic readback**: Use `Get-PtUiObservation` for `IsEnabled`, `RangeValue`, `Text`, and `Name` (typed values). When calling `winapp ui get-property --json`, parse boolean properties such as `IsEnabled` explicitly (`$val -eq $true -or "$val" -ieq 'true'`, never raw PowerShell `[bool]"False"`), and compare enum properties against their exact UIA enum names (`ToggleState`: `'On'`/`'Off'`; `ExpandCollapseState`: `'Expanded'`/`'Collapsed'`).
- **Persisted JSON shape differences**:
  - Six sub-modules (`AutoHideCursor`, `CursorWrap`, `FindMyMouse`, `MouseButtonLock`, `MouseHighlighter`, `MousePointerCrosshairs`) wrap scalar values under `properties.<key>.value` (except shortcut objects like `properties.activation_shortcut`, which store `{ win, ctrl, alt, shift, code, key }` directly).
  - `MouseJump\settings.json` stores flat values directly under `properties` (`properties.preview_type`, `properties.background_color_1`, `properties.border_thickness`, `properties.thumbnail_size.{width,height}`) with **no `.value` wrapper**.
- **Overlay visibility & process presence**:
  - Use `Get-PtMouseUtilsOverlayState` to verify non-cloaked visibility (`IsWindowVisible` AND `DWMWA_CLOAKED == 0`) for `FindMyMouse`, `MouseHighlighter`, `MousePointerCrosshairs`, and `MouseJump`.
  - Verify `PowerToys.MouseJump.WinUI3` and `PowerToys.AutoHideCursor` processes by current `SessionId` (and pass `-InstallDirectory` when verifying against a specific PowerToys install path).
- **Pixel, color, alpha, radius, and timing observations**:
  - Sample stable baseline RGB over an unobstructed owned dark opaque surface before triggering the overlay, then poll with `Wait-PtCondition` (do not use a single fixed short sleep).
  - Compute expected blended RGB with `Get-PtMouseUtilsBlendedColor` (`Blend(fg, bg, alpha)`) and compare via `Test-PtMouseUtilsColorNear` (tolerance `<= 8` per channel for DComp/D2D rounding).
  - For `FindMyMouse` initial zoom (`1x` vs `9x`), animation duration, and `MouseHighlighter` fade timing, confirm `SPI_GETCLIENTAREAANIMATION == 1` (preserving and restoring the original OS flag via `Get-PtClientAreaAnimationSnapshot` / `Restore-PtClientAreaAnimationSnapshot`) and verify the visible transition completes cleanly without tight millisecond curve assertions over RDP.
  - For `MousePointerCrosshairs` cursor tracking and geometry/border checks, scan a small vertical/horizontal band around the moved cursor position (`±80 px`) to locate the crosshair arms and confirm visible center gap, arm thickness, and border color changes.
  - For `MouseJump` custom appearance, inspect pixels inside the visible `MouseJump.WinUI3` preview bounds (or save a scoped capture of the preview bounds) for the configured background, border, and bezel RGB values, and confirm updating maximum thumbnail size visibly resizes `VisibleBounds` in the expected direction while keeping the same `PowerToys.MouseJump.WinUI3.exe` PID alive.
- **Cursor Wrap & Gliding Cursor motion**:
  - On single-monitor hosts, use `Invoke-PtMouseUtilsEdgeCross` to position with `SendInput` absolute coordinates, nudge inward, send a single-step outward crossing, and capture the **immediate** post-`SendInput` coordinates under `PER_MONITOR_AWARE_V2`. Do not sleep 100–150 ms before reading cursor position in RDP sessions, because RDP cursor-sync can snap a `SetCursorPos`-wrapped cursor back to the crossed edge after the hook returns. When using `-HoldLeftButton`, pass `-OwnedSurfaceHwnd` pointing to a verified owned backdrop covering the drag start point. Verify wrap to within `<= 30 px` of the opposite edge when active and clamp within `<= 30 px` of the crossed edge when inactive/suppressed.
  - `Invoke-PtMouseUtilsEdgeCross` rejects multi-monitor desktops (`MonitorCount > 1`); for multi-monitor outer-edge tests, query the full virtual-screen monitor rectangles and cross verified outer perimeter edges explicitly.
  - For Gliding Cursor, observe cursor displacement after activation and verify cursor remains stationary (`<= 2 px` drift over `450 ms`) after Escape dismissal (`~350 ms` settle after hidden).
- **Auto Hide Cursor observation**:
  - Poll `Get-PtMouseUtilsCursorFingerprint`: `SystemCursorHider` hides the cursor by replacing `OCR_NORMAL` (and 12 other system cursors) with a monochrome transparent cursor (`hbmColor == 0`, double-height `hbmMask` with top AND half all `0xFF` and bottom XOR half all `0x00`), reported as `IsHidden = $true`; any visible cursor (whether color or valid visible monochrome arrow) reports `IsHidden = $false`.
  - `AutoHideCursorWorker.cpp` ignores keyboard events flagged `LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED` (`KeyboardHookProc`), so synthetic `SendInput` keystrokes **cannot** trigger hide-on-typing; only physical hardware keystrokes prove live typing-hide. Mouse movement hooks accept injected input (`#50803`), so hide-on-idle + mouse-move-restore is fully observable.
- **Mouse Jump focus-loss observation**:
  - `MouseJump.WinUI3` dismisses on `Window.Activated` (`Deactivated`) only when the preview window actually owned OS foreground (`ForegroundHelper.cs`).
  - Pre-create the owned Notepad fixture (`New-PtNotepadFixture`) while a persistent window (such as Settings) is foreground so `Remove-PtNotepadFixture` restores a valid visible window on cleanup instead of trying to re-focus a hidden `MouseJump.WinUI3` HWND. Position or keep the owned Notepad window visible outside the Mouse Jump preview bounds (e.g., upper-left desktop area), surface Settings, open Mouse Jump, confirm `Get-PtMouseUtilsForegroundHwnd` equals `VisibleHwnd`, then physically left-click a visible point on the Notepad window (`Get-PtMouseUtilsWindowBounds` + `Move-PtMouseUtilsPointer` + `Invoke-PtMouseUtilsButton -Button Left -Action Click`) rather than calling cross-process `SetForegroundWindow` (which Windows's foreground lock blocks from a background shell). Confirm `Get-PtMouseUtilsOverlayState -SubModule MouseJump` transitions to `Visible = $false`.
- **Mouse Button Lock observation**:
  - After holding an enabled button past `hold_duration_ms` and releasing physically, poll `Get-PtMouseUtilsButtonLockState` (`GetAsyncKeyState` mapped with `SM_SWAPBUTTON`): a locked button remains `True` after release until released by tapping the same button (`Invoke-PtMouseUtilsButton -Button <Left|Right|Middle> -Action Click -AllowHeld`) or pressing another button (`Invoke-PtMouseUtilsButton -Button <Other> -Action Click`). Always prefer Middle or Left button over an owned backdrop (Right button releases can open desktop context menus).

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| NavigationView items (`InputOutputNavItem`, `MouseUtilitiesNavItem`) disappear after surfacing Settings | Check Settings window width/placement; `SW_RESTORE` can unmaximize a narrow normal rect (`<= 720 px`) into compact hamburger mode. Surface Settings with `SW_SHOWMAXIMIZED` (`ShowWindow(hwnd, 3)`) and poll for `DashboardNavItem`. | Layout/navigation visibility issue in the driver, not a missing Settings page. |
| `SettingsExpander` `Invoke` fails or does not expand child controls | Inspect depth-1 children of the `SettingsExpander` group and invoke the inner child whose `className` is `Microsoft.UI.Xaml.Controls.Expander` when `ExpandCollapseState` is `Collapsed`. | WinUI `SettingsExpander` exposes `ExpandCollapsePattern` on its inner `Expander`, not the outer wrapper group. |
| `CursorWrap` relative move jumps to an unrelated X coordinate or snaps back to `(0, y)` after 150 ms in RDP | Use `Invoke-PtMouseUtilsEdgeCross` (`SendInput` with `MOUSEEVENTF_ABSOLUTE \| MOUSEEVENTF_VIRTUALDESK`, single-step outward delta, and immediate post-`SendInput` position readback without a post-cross sleep). | RDP keeps a separate relative-input anchor when `SetCursorPos` bypasses `SendInput` and echoes cursor sync back after ~100 ms; not a CursorWrap product bug. |
| `FindMyMouse` default custom shortcut (`Win+Shift+F`) does not trigger on a host | Confirm `activation_method = 3` and test an unused chord (for example `Win+Shift+K`) via `pt-shortcut-recorder.ps1`, restoring the original binding afterward. | External process/OS chord collision on `Win+Shift+F`; test an unused chord before diagnosing a FindMyMouse custom-shortcut defect. |
| `MouseJump` preview stays open when switching focus to Notepad | Verify `Get-PtMouseUtilsForegroundHwnd` matched `MouseJump.WinUI3`'s `VisibleHwnd` **before** switching focus, and trigger focus loss via a real physical left-click on a visible point of a pre-created owned Notepad window outside the preview bounds (not cross-process `SetForegroundWindow`, which Windows's foreground lock blocks, and not launching a brand-new Notepad while Mouse Jump is foreground, which causes `Remove-PtNotepadFixture` to try restoring the now-hidden Mouse Jump HWND). | Windows foreground-lock precondition (`MouseJump.WinUI3\Helpers\ForegroundHelper.cs`) and Notepad fixture restoration contract, not a focus-loss dismissal defect. |
| `FindMyMouse` zoom/animation or `MouseHighlighter` fade completes instantaneously | Read `Get-PtClientAreaAnimationSnapshot`. RDP sessions often default `SPI_GETCLIENTAREAANIMATION` to `0`, which causes both utilities to skip animations and disables `MouseUtils_FindMyMouseAnimationDurationId` (`MouseUtilsViewModel.IsAnimationEnabledBySystem` is cached on page load). Temporarily enable via `Set-PtClientAreaAnimation -Enabled $true` (with `IntPtr` by-value `pvParam`), navigate away and back to Mouse Utilities so the ViewModel re-reads the flag, and restore in `finally`. | OS accessibility setting behavior; does not establish an animation defect when animations are disabled. |
| `AutoHideCursor` does not hide on synthetic `SendInput` keystrokes | Confirm `PowerToys.AutoHideCursor.exe` is running and `hide_on_typing` is `true`; inspect `AutoHideCursorWorker.cpp` (`KeyboardHookProc` skips `LLKHF_INJECTED`). | Expected security/hook filter on synthetic keyboard input; record `BLK-HARDWARE` / physical-keyboard requirement rather than product FAIL. |
| `winapp ui get-property -p IsEnabled` appears `True` for a disabled control in PowerShell | Inspect the raw JSON output; PowerShell casts any non-empty string (`"False"`) to `$true`. Use `Get-PtUiObservation -Property IsEnabled` or explicit boolean parsing. | Script type-coercion bug, not a UIA or product failure. |
| A failed `MouseButtonLock` step leaves a mouse button logically stuck down | Check `Get-PtMouseUtilsButtonLockState`; minimize Settings first, then send an explicit recovery tap (`Invoke-PtMouseUtilsButton -Button <Left|Right|Middle> -Action Click -AllowHeld`) for each stuck button, send Escape if a context menu opened, and disable `MouseButtonLock` before continuing. | Cleanup/recovery guard; retain original assertion error separately. |
| Runner-hosted sub-module ignores edited `settings.json` after toggling Off/On | Confirm settings were changed through the live Settings UI control (sending `set_config` IPC) rather than editing `settings.json` on disk; Runner-hosted Mouse Utilities DLLs load `settings.json` only once at module construction. | Module IPC reload design (`dllmain.cpp` `set_config`), not a settings-persistence defect. |
| `Invoke-PtVerificationCase` throws `KeyValuePair` to `DictionaryEntry` cast error | Keep `-ArgumentList` values free of `System.Diagnostics.Process` objects (whose `StartInfo.Environment` is `IDictionary<string,string>`); store only scalar `[int]` PIDs in shared state holders. | PowerShell recorder argument-serialization constraint, not a product defect. |
| Multi-monitor, display scaling/reordering, or native fullscreen Game Mode assertion cannot execute | Confirm `Get-PtMouseUtilsScreenMetrics` (`MonitorCount`) for multi-monitor/scaling cases. For Find My Mouse and Cursor Wrap Game Mode checks, first exercise the shipped owned [PtAotD3DFixture](../../scripts/fixtures/AlwaysOnTopD3DFixture.cs) (on PowerShell 7 / .NET 8+, compile with `Add-Type -ReferencedAssemblies @('System.Windows.Forms','System.Drawing','System.Drawing.Primitives','System.ComponentModel.Primitives','Microsoft.Win32.Primitives')`) and verify `Get-PtAlwaysOnTopGameMode` (`scripts/pt-always-on-top.ps1`) reports `RunningDirect3DFullScreen = $true`; record `BLK-EXTERNAL-APP` / `BLK-HARDWARE` only when the fixture cannot enter exclusive fullscreen in the current session, and continue all independent coverage. | Environment prerequisite boundary; never block Game Mode without first checking the shipped D3D fixture, and never obscure passing single-monitor or settings-persistence assertions. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Borrowed `PowerToys.Settings` window (`Get-PtSettingsUiSnapshot`) | All Settings UI cases | Borrowed, run-owned; capture original placement, visibility, selected page, expansion, and scroll before first navigation | `Restore-PtSettingsUiSnapshot` (via `templates\verification-run.ps1`) | Template `Complete-PtResourceSession` verifies identity, placement, and page restoration |
| General `settings.json` enabled flags (`Get-PtMouseUtilsSettingsBaseline`) & runtime toggle state | Every case toggling or activating a sub-module | Borrowed, run-owned; record `Get-PtMouseUtilsSettingsBaseline` (file existence, `enabled.<SubModule>` presence/values, shipped defaults) and pre-run runtime activation for `MouseHighlighter`, `MousePointerCrosshairs`, and `CursorWrap` | Restore affected non-policy-locked sub-modules via Settings UI, restore originally absent `enabled.<SubModule>` keys via guarded merge after Settings writes settle, and restore any pre-run active runtime toggles in `Lifecycle` | `Test-PtMouseUtilsSettingsBaseline` returns `Matches = $true` and runtime overlay/wrap state matches baseline |
| 7 per-sub-module `settings.json` files/directories & legacy `Find My Mouse` directory | Always capture **before first navigating to Mouse Utilities** (`MouseUtilsPage` can create/upgrade all 7 stores and delete legacy `Find My Mouse\settings.json`) | Borrowed, run-owned; capture `Get-PtMouseUtilsSettingsBaseline` for all 7 files plus `Get-PtDirectorySnapshot` for any originally absent sub-module directory and legacy `%LOCALAPPDATA%\Microsoft\PowerToys\Find My Mouse` | Reset mutated properties/shortcuts through Settings UI (`set_config` IPC) in `Ui`, then apply guarded rollback (`Restore-PtFileSnapshot -ExpectedState`, `Restore-PtFileSetSnapshot`, or `Restore-PtDirectorySnapshot`) after quiescing affected writers | `Test-PtMouseUtilsSettingsBaseline` confirms exact byte/existence match; directory receipts confirm directory existence |
| Display topology & scaling configuration (`MU-MJ-DISPLAY`) | Multi-monitor reorder, scaling, and disconnect cases only | Borrowed OS display state; `Restore-PtDesktopSnapshot` cannot restore display arrangement or DPI scaling | Require an authorized display-configuration restoration route before mutating; otherwise block (`BLK-HARDWARE` / `BLK-DESTRUCTIVE`) without altering display settings | Original monitor order, DPI scaling, and monitor count confirmed unchanged |
| Windows client-area animation flag (`Get-PtClientAreaAnimationSnapshot`) | Animation duration, initial zoom, and fade timing cases | Borrowed OS setting, case/run-owned; record initial `RawValue` | `Restore-PtClientAreaAnimationSnapshot` in `finally` and `Input` cleanup | `Get-PtClientAreaAnimationSnapshot` matches original `RawValue` |
| System cursors & pointer position (`Get-PtMouseUtilsCursor`, `Restore-PtMouseUtilsSystemCursors`) | Pointer position for all desktop gesture cases; cursor restoration only when `AutoHideCursor` ran | Borrowed desktop state, run-owned; record initial cursor `(X, Y)` and arrow cursor fingerprint (`IsHidden`) | Release any held keys/buttons (`-AllowHeld` for stuck Mouse Button Lock); call `Restore-PtMouseUtilsSystemCursors` during `Quiesce` **only** if `AutoHideCursor` mutated cursors and its worker is stopped; restore and verify `(X, Y)` before closing the owned backdrop | `Get-PtMouseUtilsButtonLockState` all `False`, verified pointer coordinates, and `Get-PtMouseUtilsCursorFingerprint.IsHidden -eq $false` confirmed while the `AutoHideCursor` worker is stopped |
| Run-owned opaque dark backdrop surface | Overlay pixel/color/alpha/radius/crosshair cases, `-HoldLeftButton` CursorWrap drag tests, and final pointer verification | Owned, case/run-owned; borderless maximized dark WinForms/WPF window tracked by exact PID/HWND | Retain through `Lifecycle` motion probes, restore and independently verify final pointer position first, then close owned backdrop in `Windows` phase and wait for PID exit | Tracked PID absent after verified pointer restoration |
| Owned Notepad fixture (`New-PtNotepadFixture`) | `FindMyMouse` excluded-apps allowed check and `MouseJump` focus-loss check | Owned, case-owned; unique temp `.txt` document + tab receipt | `Remove-PtNotepadFixture` (before final pointer verification) | Fixture tab closed and temp `.txt` deleted |

### Helper boundaries

- `Get-PtMouseUtilsSettingsBaseline` captures exact file bytes and absence for the seven sub-module `settings.json` files; it does not lock files against concurrent external edits and does not restart `PowerToys.exe`.
- `Restore-PtMouseUtilsSystemCursors` invokes `SPI_SETCURSORS` to reload the user's configured Windows cursor scheme; always disable `AutoHideCursor` (and wait for `PowerToys.AutoHideCursor.exe` to exit) **before** calling it, and never call it when `AutoHideCursor` did not run.
- `Set-PtClientAreaAnimation` mutates per-user `SPI_SETCLIENTAREAANIMATION` and must always be paired with `Restore-PtClientAreaAnimationSnapshot` inside `try/finally`.

### Restoration order

Follow `Assert-PtCleanupPlan`'s phase ordering (`Input -> Clipboard -> Ui -> Quiesce -> Files -> Lifecycle -> Windows -> Verify`). Leave untouched policy-forced-on sub-modules alone.

1. **Input (`Phase = Input`)**: Release any stuck mouse buttons (`Invoke-PtMouseUtilsButton -Button <Left|Right|Middle> -Action Click -AllowHeld` only when `Get-PtMouseUtilsButtonLockState` reports a stuck lock) and held modifier keys. Dismiss active overlays using each utility's real route: send Escape (`-Key 0x1B`) for `FindMyMouse`, `MouseJump`, and active `Gliding Cursor`; toggle `MouseHighlighter` and ordinary `MousePointerCrosshairs` **only** when tracked/observed active (Escape does not deactivate them). Restore `SPI_GETCLIENTAREAANIMATION` and close owned Notepad fixtures (`Remove-PtNotepadFixture`).
2. **UI live config & enablement (`Phase = Ui`)**: Restore mutated sub-module properties, shortcuts, and baseline enablement toggles for affected non-policy-locked sub-modules via Settings UI controls (`set_config` IPC) so loaded DLLs and the Settings ViewModel reset cleanly before file rollback.
3. **Quiesce & affected cursors (`Phase = Quiesce`)**: Stop affected writer sub-modules (e.g., `AutoHideCursor` if it mutated cursors, or `MouseJump` before rolling back its file) via permitted controls and wait for current-session `PowerToys.AutoHideCursor.exe` / `PowerToys.MouseJump.WinUI3.exe` to exit. Call `Restore-PtMouseUtilsSystemCursors` **only** when `AutoHideCursor` mutated cursors and its worker is stopped, and confirm `Get-PtMouseUtilsCursorFingerprint.IsHidden -eq $false` in this stopped state.
4. **Files (`Phase = Files`)**: Apply guarded rollback (`Restore-PtFileSnapshot -ExpectedState`, `Restore-PtFileSetSnapshot`, `Restore-PtDirectorySnapshot`) for affected sub-module files/directories and any pre-existing legacy `Find My Mouse` directory, plus guarded restoration of originally absent `enabled.<SubModule>` keys in general `settings.json`. If `MouseJump\settings.json` was rolled back and `MouseJump` will be re-enabled via Settings UI in step 5, reload `MouseUtilsPage` (`DashboardNavItem` -> `MouseUtilitiesNavItem`) after file rollback so `MouseUtilsViewModel` reads the restored file from disk instead of overwriting it with cached in-memory test values.
5. **Lifecycle (`Phase = Lifecycle`)**: Re-enable any sub-module temporarily quiesced in step 3 if its baseline was enabled (after reloading `MouseUtilsPage` when `MouseJump\settings.json` was rolled back), and restore any pre-run active runtime toggles (`MouseHighlighter`, `MousePointerCrosshairs`, `CursorWrap`).
6. **Pointer & owned windows (`Phase = Windows`)**: After all `Lifecycle` motion probes finish, restore and independently verify original cursor coordinates while the owned backdrop is still open, then close the owned backdrop and wait for its PID exit.
7. **Settings UI, desktop & verification (`Phase = Verify` + template closeout)**: Allow `templates\verification-run.ps1` to run `Restore-PtSettingsUiSnapshot`, `Restore-PtDesktopSnapshot`, and `Complete-PtResourceSession`.

### Restoration verification

Confirm all of the following in Normal Cleanup before declaring restoration PASS:

- `Get-PtMouseUtilsButtonLockState` reports `LeftDown=False`, `RightDown=False`, `MiddleDown=False`.
- If `AutoHideCursor` mutated cursors, `Get-PtMouseUtilsCursorFingerprint.IsHidden -eq $false` was confirmed in `Quiesce` while `PowerToys.AutoHideCursor.exe` was stopped.
- `Get-PtClientAreaAnimationSnapshot` matches pre-run `RawValue`.
- Current-session `PowerToys.MouseJump.WinUI3` process presence matches baseline `OriginalEnabled['MouseJump']`; current-session `PowerToys.AutoHideCursor` process presence matches baseline `OriginalEnabled['AutoHideCursor']` and at least one enabled baseline trigger.
- `Test-PtMouseUtilsSettingsBaseline` returns `Matches = $true` (`Mismatches.Count -eq 0`), and directory-snapshot receipts confirm originally absent sub-module directories and any pre-existing legacy `Find My Mouse` directory.
- Owned Notepad/backdrop fixtures are closed (backdrop closed only after final pointer verification) and template `Complete-PtResourceSession` passes.

### Execution notes

- Group pixel-sampling cases (`FindMyMouse`, `MouseHighlighter`, `MousePointerCrosshairs`) while one owned dark backdrop window is open so desktop background variance never contaminates RGB blending assertions.
- Run `SPI_SETCLIENTAREAANIMATION=1` cases (Find My Mouse zoom/animation duration and Mouse Highlighter fade delay/duration) together inside one guarded block and restore immediately afterward.
- Keep `MouseButtonLock` isolated from other active sub-modules so suppressed button-up events never interfere with Mouse Highlighter or Settings UI clicks.

## References

- [Recording workflow](../guides/recording-workflow.md)
- [Session safety & resource plans](../guides/session-safety.md)
- [Pre-flight checks & state hygiene](../guides/pre-flight.md)
- [Shortcut recorder helper](../guides/shortcut-recorder.md)
- [Owned fixtures](../guides/owned-fixtures.md)
- [UI observations](../guides/ui-observations.md)
- [Visual evidence & capture boundaries](../guides/visual-evidence.md)
- PowerToys source:
  - `src\runner\main.cpp` (`module_registration` default-enabled flags for all 7 Mouse Utilities sub-modules)
  - `src\settings-ui\Settings.UI\SettingsXAML\Views\MouseUtilsPage.xaml` & `src\settings-ui\Settings.UI\ViewModels\MouseUtilsViewModel.cs`
  - `src\settings-ui\Settings.UI\SettingsXAML\Panels\<SubModule>Panel.xaml` & `src\settings-ui\Settings.UI\ViewModels\MouseUtilsViewModel_<SubModule>.cs` (one pair per sub-module)
  - `src\modules\MouseUtils\FindMyMouse\FindMyMouse.cpp` (`className = L"FindMyMouse"`)
  - `src\modules\MouseUtils\MouseHighlighter\MouseHighlighter.cpp` (`m_className = L"MouseHighlighter"`)
  - `src\modules\MouseUtils\MousePointerCrosshairs\InclusiveCrosshairs.cpp` (`m_className = L"MousePointerCrosshairs"`)
  - `src\modules\MouseUtils\MouseJump.WinUI3\MouseJumpXAML\UI\PreviewWindow.xaml` (`Title="MouseJump.WinUI3"`)
  - `src\modules\MouseUtils\CursorWrap\dllmain.cpp` (`CursorWrapDisplayChangeWindow`, `CURSOR_WRAP_TRIGGER_EVENT`)
  - `src\modules\MouseUtils\AutoHideCursor\AutoHideCursorModule.cpp` & `AutoHideCursorWorker.cpp` (`KeyboardHookProc` `LLKHF_INJECTED` filter, `SystemCursorHider`)
  - `src\modules\MouseUtils\MouseButtonLock\MouseButtonLockCore.h` (`mousebuttonlock::Engine` hold/release state machine)
  - `src\modules\MouseUtils\MouseUtils.UITests\` (reference UI test patterns for all 7 sub-modules)
