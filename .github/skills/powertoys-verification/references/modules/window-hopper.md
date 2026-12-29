# Window Hopper - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / key | `Window Hopper`; parent enabled key `enabled.AltWindowCycle`; module key `AltWindowCycle` |
| Source | `src\modules\AltWindowCycle\` (`dllmain.cpp`, `AltWindowCycle.cpp`, `AltWindowCycle.h`, `AltWindowCycleLogic.h`), `src\settings-ui\Settings.UI\SettingsXAML\Views\AltWindowCyclePage.xaml*`, `src\settings-ui\Settings.UI\ViewModels\AltWindowCycleViewModel.cs`, `src\settings-ui\Settings.UI\SettingsXAML\OOBE\Views\OobeAltWindowCycle.xaml*` |
| Runtime | In-process native DLL `PowerToys.AltWindowCycle.dll` loaded inside `PowerToys.exe` (no separate module executable). When enabled, a dedicated Per-Monitor-V2 DPI-aware UI thread creates two top-level native windows: `AltWindowCycleOverlay` (`WS_EX_TOPMOST \| WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE \| WS_EX_LAYERED`) and `AltWindowCycleThumbHost` (`WS_EX_TOPMOST \| WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE`, `WS_POPUP \| WS_CAPTION \| WS_DISABLED`) |
| Lifecycle class | `RunnerHosted` — `AltWindowCycleOverlay` and `AltWindowCycleThumbHost` exist under `PowerToys.exe` (hidden while idle) when `enabled.AltWindowCycle=true` and are destroyed when disabled. Default shipped enabled state is `false` |
| Settings UI | WinUI 3 `PowerToys.Settings.exe`; navigation item `AltWindowCycleNavItem` under `WindowingAndLayoutsNavItem`; Welcome (OOBE) page `OobeAltWindowCycle` |
| Configuration & logs | `%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\settings.json`; parent `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json`; module logs under `%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\ModuleInterface\Logs\v<version>\log_<yyyy-MM-dd>.log` |
| Default shortcuts | Next window: ``Alt + ` `` (`properties.next_window_shortcut`, `VK_OEM_3 = 192`, `alt=true`); Previous window: ``Alt + Shift + ` `` (`properties.previous_window_shortcut`, `VK_OEM_3 = 192`, `alt=true, shift=true`). Read live configured bindings from `AltWindowCycle\settings.json` before testing |
| Shared events & GPO | No PowerToys named trigger event (`call_custom_action` is empty); physical global hotkey delivery runs through Runner's centralized `WH_KEYBOARD_LL` hook (`on_hotkey`). While the overlay is visible, a scoped `WH_KEYBOARD_LL` hook intercepts `VK_ESCAPE` to cancel. GPO policy value: `ConfigureEnabledUtilityAltWindowCycle` under `Software\Policies\PowerToys` |

Use the [Window Hopper release checklist](../release-checklist/window-hopper.md) for scenario expectations and acceptance criteria. Scenario A runs for Window Hopper are aligned module runs requiring `templates\verification-run.ps1` with `-ResourcePlan` and `-CleanupPlan` (see [mandatory wiring](../guides/session-safety.md#mandatory-wiring-for-aligned-module-runs)).

## Entry paths

Complete [pre-flight](../guides/pre-flight.md), confirm matching non-elevated integrity between automation shell, `PowerToys.exe`, and owned fixtures (for `[ADMIN: NO]` cases), and capture Settings/file [baselines](#fixtures-and-restoration) before navigating. Take `Get-PtModuleLifecycleSnapshot` only after selecting `AltWindowCycleNavItem` and before toggling enablement.

| Intent | Route / destination | What it establishes |
|---|---|---|
| Configure module & enablement | Select `AltWindowCycleNavItem` under `WindowingAndLayoutsNavItem` via `Select-PtWindowHopperSettingsPage -SettingsTarget $settingsId` (`Enable Window Hopper` toggle, `Next window` / `Previous window` shortcut editors, attribution link) | Settings UI bindings, IPC persistence, Activation control gating, and `RunnerHosted` overlay/thumbHost HWND lifecycle |
| Live window cycling (next / previous / reverse / cancel) | Focus an owned non-elevated fixture window from `New-PtWindowHopperFixtureBinaries`, hold the stable hold modifier(s) via `Invoke-PtHeldKeys` (the configured non-Shift modifier(s), or `Shift` itself when `Shift` is the sole configured modifier per `AltWindowCycleLogic::StableHoldModifiers`), tap the configured main key (`0xC0` by default) one or more times, optionally hold/release `Shift` (`0x10`) or tap `Escape` (`0x1B`), then release the hold modifier | Runner centralized hook (`on_hotkey`), UI-thread state machine, same-image filtering, hold-before-commit, Shift direction reversal, Escape hook cancellation, wraparound, and `ForceForeground` activation |
| Shortcut customization | Use `Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot` with `-WithinAutomationId LayoutRoot` and `-WithinName 'Next window'` or `'Previous window'` | Shipped WinUI `ShortcutControl` Save/Cancel dialog, six-field JSON persistence, live hotkey re-registration, old-binding unregistration, and exact original restoration |
| Welcome (OOBE) entry | Call `Open-PtWindowHopperOobeWindow -SettingsTarget $settingsId` (which checks pre-existing Settings windows using `AltWindowCycleOobeNavItem` before clicking `OOBENavItem` and records a pending activation receipt on failure). If Welcome was already open (`Ownership='Borrowed'`), preserve its state or block if unsupported — never close it; if newly created (`Ownership='Owned'`), select `AltWindowCycleOobeNavItem`, invoke `AltWindowCycleOpenSettingsButton`, and close via `Close-PtTrackedWindow` | OOBE page rendering, live shortcut display, and Open Settings navigation to `AltWindowCycleNavItem` |
| Group Policy enforcement (`[ADMIN: YES]`) | In an explicitly authorized elevated session with `AllowRunnerRestart=$true` declared on the Settings resource before capture, write `ConfigureEnabledUtilityAltWindowCycle` (`0` = Disabled, `1` = Enabled per `src\common\utils\gpo.h`) under `HKLM\Software\Policies\PowerToys`, reload Runner policy via `Restart-PtRunner` after each transition (and after restoring original registry state), inspect Settings GPO InfoBar/toggle lock with fresh post-restart identities, and verify Runner enforcement | Policy override precedence and verified restoration of original registry absence/value |

## UI state-transition map

Main Settings, Welcome (OOBE), and the Runner-hosted overlay windows can coexist; the overlay never activates or steals keyboard focus (`WS_EX_NOACTIVATE`). Landmarks identify surface readiness only; confirm composed preview membership, persisted JSON, and final foreground HWNDs independently.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Any Settings page | Select `AltWindowCycleNavItem` (expand `WindowingAndLayoutsNavItem` first if collapsed) | Settings / Window Hopper page | `AltWindowCycleNavItem` selected; `AltWindowCycleEnableToggleControlHeaderText` card and `Enable Window Hopper` toggle present |
| Settings / disabled | Toggle `Enable Window Hopper` On (GPO not disabling) | Settings / enabled (module idle) | Both `EditButton` controls enabled; `AltWindowCycleOverlay` and `AltWindowCycleThumbHost` HWNDs exist under `PowerToys.exe` with `Visible=False` |
| Settings / enabled (module idle) | Toggle `Enable Window Hopper` Off | Settings / disabled | Both `EditButton` controls disabled; zero `AltWindowCycleOverlay` and zero `AltWindowCycleThumbHost` HWNDs exist under `PowerToys.exe` |
| Module idle | Press configured next or previous shortcut while focused app has `< 2` eligible windows | Module idle | `AltWindowCycleOverlay` remains `Visible=False`; foreground HWND unchanged |
| Module idle | Hold stable modifier(s) and tap main key while focused app has `>= 2` eligible windows | Overlay visible | `AltWindowCycleOverlay` and `AltWindowCycleThumbHost` `Visible=True` (`WS_EX_NOACTIVATE`); anchor window remains foreground; scoped `VK_ESCAPE` hook installed |
| Overlay visible | Tap main key again (or hold/tap with `Shift` for reverse) while stable hold modifier stays pressed | Overlay visible | `AltWindowCycleOverlay` stays `Visible=True`; selection highlight advances/reverses (switching page if selection crosses `pageSize`); anchor remains foreground |
| Overlay visible | Release `Shift` alone while another stable hold modifier (e.g., `Alt`) remains pressed | Overlay visible | `AltWindowCycleOverlay` stays `Visible=True`; anchor remains foreground (no premature commit) |
| Overlay visible | Tap `Escape` while modifier(s) remain pressed | Module idle | `AltWindowCycleOverlay` and `AltWindowCycleThumbHost` become `Visible=False`; scoped Escape hook removed; foreground remains on anchor window even after modifier release |
| Overlay visible | Release stable hold modifier(s) (including `Shift` when `Shift` is the sole configured modifier) | Module idle | `AltWindowCycleOverlay` and `AltWindowCycleThumbHost` become `Visible=False`; selected window restores if iconic (`SW_RESTORE`) and acquires foreground |
| Settings / Window Hopper page | Invoke `EditButton` inside `LayoutRoot` (`Next window` or `Previous window`) | Shortcut dialog open | `ContentDialog` containing `ResetBtn`, `PrimaryButton` (Save), and `SecondaryButton` (Cancel) |
| Shortcut dialog open | Capture valid chord and invoke `PrimaryButton` (Save) | Settings / Window Hopper page | Dialog closed; `EditButton.HelpText` updated; `AltWindowCycle\settings.json` updated and Runner hotkeys re-registered live |
| Shortcut dialog open | Invoke `SecondaryButton` (Cancel) | Settings / Window Hopper page | Dialog closed; displayed `HelpText` and `AltWindowCycle\settings.json` unchanged |
| Any Settings page | Click footer `OOBENavItem` | Welcome (OOBE) open | New secondary `WinUIDesktopWin32WindowClass` window (`Welcome to PowerToys`) under `PowerToys.Settings.exe` |
| Welcome (OOBE) / Window Hopper | Invoke `AltWindowCycleOpenSettingsButton` | Settings / Window Hopper page | Main Settings window selects `AltWindowCycleNavItem` |

## Control locator and interaction index

The first column gives the English label as a human reading aid; re-resolve controls after navigation, enable/disable, or dialog close. `x:Uid` keys and JSON keys are not AutomationIds.

**Main Settings window (`PowerToys.Settings.exe`, Window Hopper page).** Require a visible, non-minimized preserved Settings window selected on `AltWindowCycleNavItem` (`Select-PtWindowHopperSettingsPage`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Window Hopper navigation item | Settings nav rail > `ListItem` `AutomationId=AltWindowCycleNavItem` (expand `ListItem` `AutomationId=WindowingAndLayoutsNavItem` first if absent) | Select via `SelectionItemPattern.Select()` (wrapped by `Select-PtWindowHopperSettingsPage`) and wait for `PageAutomationId -ceq 'AltWindowCycleNavItem'`. |
| Enable Window Hopper toggle | Window Hopper page > `Group` `AutomationId=AltWindowCycleEnableToggleControlHeaderText` > `Button` (`ClassName=ToggleSwitch`, `Name='Enable Window Hopper'`) | Drive through `Get-PtModuleLifecycleSnapshot` / `Set-PtModuleEnabled` with the `RunnerHosted` lifecycle profile below. Commits immediately via Settings IPC and creates/destroys both Runner-hosted HWNDs. |
| Next window shortcut editor | Enabled Window Hopper page > `Group` `AutomationId=LayoutRoot` (`Name='Next window'`) > `Button` `AutomationId=EditButton` | Drive via `Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot` with `-WithinAutomationId LayoutRoot -WithinName 'Next window'` and `-PropertyPath @('properties','next_window_shortcut')`. Commits on `PrimaryButton` (Save) and updates Runner hotkeys live without restart. |
| Previous window shortcut editor | Enabled Window Hopper page > `Group` `AutomationId=LayoutRoot` (`Name='Previous window'`) > `Button` `AutomationId=EditButton` | Drive via `Get-PtShortcutSnapshot` / `Set-PtShortcutBinding` / `Restore-PtShortcutSnapshot` with `-WithinAutomationId LayoutRoot -WithinName 'Previous window'` and `-PropertyPath @('properties','previous_window_shortcut')`. Note `EditButton.HelpText` formats modifiers in `Win + Ctrl + Alt + Shift + Key` order (default ``"Alt + Shift + `"``). |
| Attribution link | Window Hopper page > `Hyperlink` `Name="Wzhudev's work on AltBackTick"` | Read-only presence check on `AltWindowCyclePage`; do not invoke unless browser-launch ownership/cleanup is explicitly planned. |
| Welcome (OOBE) footer item | Settings nav footer > `ListItem` `AutomationId=OOBENavItem` | Use `Open-PtWindowHopperOobeWindow -SettingsTarget $settingsId` (activates via `winapp ui click` because `OOBENavItem` handles `Tapped` with no InvokePattern, and persists a pending activation receipt before waiting). `App.OpenOobe()` reuses an already-open Welcome window; when one already exists, treat it as `Borrowed` and never close it. |

**Welcome to PowerToys window (`PowerToys.Settings.exe`, secondary OOBE window).** Resolved by `Open-PtWindowHopperOobeWindow` (`Ownership='Owned'` only when newly spawned; `Ownership='Borrowed'` when pre-existing).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Window Hopper OOBE nav item | Welcome window > `ListItem` `AutomationId=AltWindowCycleOobeNavItem` | Resolve uniquely via `Resolve-PtUiElement -Hwnd $oobeHwnd -AutomationId AltWindowCycleOobeNavItem -ControlType ListItem` and select via `SelectionItemPattern.Select()` to load `OobeAltWindowCycle`. |
| Open Settings button | Welcome window / Window Hopper > `Button` `AutomationId=AltWindowCycleOpenSettingsButton` | Invoke via `InvokePattern`; navigates main Settings to `AltWindowCycleNavItem`. |

**Runner-hosted overlay windows (`PowerToys.exe`, GDI+ / DWM — no UIA card tree).** Inspect via native Win32 queries and composed screen pixels (`scripts/pt-window-hopper.ps1`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Switcher overlay & backdrop host | Non-UI native targets under `PowerToys.exe`: `ClassName=AltWindowCycleOverlay` and `ClassName=AltWindowCycleThumbHost` | Driven exclusively by physical keyboard chords (`Invoke-PtHeldKeys` + `[PtChord]::Tap`) while an owned fixture window holds foreground. Observe state, styles, bounds, and pixels via `Get-PtWindowHopperOverlayState`, `Wait-PtWindowHopperOverlay`, `Get-PtWindowHopperOverlayLayout`, and `Get-PtWindowHopperOverlayPixels`. |

Declare the `RunnerHosted` lifecycle profile for `pt-module-lifecycle.ps1`:

```powershell
$windowHopperLifecycle = @{
    Id                 = 'window-hopper'
    ModuleKey          = 'AltWindowCycle'
    PageAutomationId   = 'AltWindowCycleNavItem'
    ToggleName         = 'Enable Window Hopper'
    WithinAutomationId = 'AltWindowCycleEnableToggleControlHeaderText'
    Model              = 'RunnerHosted'
    WindowClass        = 'AltWindowCycleOverlay'
}
```

## How to observe the results

- **Overlay existence, visibility, and styles:** Query `Get-PtWindowHopperOverlayState -RunnerPid $runner.Id` and `Wait-PtWindowHopperOverlay`. Confirm `OverlayCount=1` and `ThumbHostCount=1` (hidden while idle) when enabled, `0` when disabled, `AltWindowCycleOverlay` carries `WS_EX_NOACTIVATE` and `WS_EX_LAYERED`, and `AltWindowCycleThumbHost` carries `WS_DISABLED` and `WS_EX_NOACTIVATE`.
- **Foreground activation and hold-before-commit:** Query `[long](Get-PtForegroundWindow).Hwnd`. While the hold modifier stays pressed, foreground must remain the exact anchor fixture HWND (`WS_EX_NOACTIVATE`). After release, poll for the exact expected MRU target HWND (never infer activation from `SendInput` return values or overlay hide alone). For minimized targets, also confirm `(Get-PtNativeWindow -Hwnd $target).Minimized` transitions from `True` to `False`.
- **Same-app preview membership, focus ring, and pagination footer (composed pixels):** Because `AltWindowCycleOverlay` is GDI+ layered and exposes no UIA card tree, start the cycle via `Invoke-PtWindowHopperOwnedCycle -RunnerPid $runner.Id -AnchorIdentity $anchorId -HoldModifiers @(0x12) -MainKey 0xC0 -Action { param($cycle) ... }` (which verifies no overlay is already visible before injecting input and records the cycle's verified owned preview sources in a `PtWhOwnedCycle.v1` receipt), then call `Get-PtWindowHopperOverlayPixels -CycleReceipt $cycle -OpaqueBackgroundIdentity $backdropIdentity -RgbTargets ... -InsetPixels 16 -Layout $layout -SavePath $pngPath` while the hold modifier stays down. The helper captures under a Per-Monitor-V2 DPI context via `[PtDesktop]::CopyLayeredScreen` into a `Format32bppRgb` bitmap and validates the before/after capture scene (verifying the cycle started from `$anchorId` with unchanged owned preview sources, the overlay sits above `$OpaqueBackgroundIdentity`, and no unowned overlapping windows or stacking/geometry changes occurred) before writing `$SavePath`. Use DPI-aware solid-color fixtures (`New-PtWindowHopperFixtureBinaries`) so `PrintWindow` fills each preview card edge-to-edge without DPI clipping, and keep `-InsetPixels 16` so transparent outer corners do not pick up backdrop pixels. When `$layout.PageSize -lt $windowCount` (for example on `1920x1040` at `200%` scaling where `PageSize = 2`), aggregate same-image preview membership across pages, confirm the foreign color count is `0` on every page, and compare focus-ring `TileAccentCounts` at the page-relative slot (`selected % $layout.PageSize`). For multi-page overlays, check `FooterStats` (`BrightTextPixels` present with near-zero `SolidCardBarRatio` in the side margins). Visually review saved PNG artifacts before citing them.
- **Anchor monitor centering and layout math:** Compare `OverlayBounds` against `Get-PtWindowHopperOverlayLayout -AnchorHwnd $anchorHwnd -WindowCount $n`, verifying the overlay lies inside the anchor monitor's `WorkArea` and matches expected centered `PanelX/PanelY/PanelW/PanelH` within rounding tolerance.
- **Persisted settings (`%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\settings.json` and parent `settings.json`):** Read via `Read-PtSharedFileText` or `Get-PtShortcutBinding`. Notice `AltWindowCycle\settings.json` stores `properties.next_window_shortcut` and `properties.previous_window_shortcut` directly as six-field objects (`win`, `ctrl`, `alt`, `shift`, `code`, `key`) with **no `.value` wrapper**.
- **Shortcut restoration rule:** Always restore original shortcut bindings through `Restore-PtShortcutSnapshot` (which replays the captured original through Save) rather than Reset; see [common Settings shortcut recorder](../guides/shortcut-recorder.md).

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| `Start-Process` / `Start-PtOwnedProcess` fixture window title lookup times out | PowerShell joins `-ArgumentList` elements with spaces without quoting embedded spaces. Pass space-free fixture titles (e.g., `WH-Source-1`) to `WhAppA.exe` / `WhAppB.exe`. | Fixture launch-argument quoting issue, not a Window Hopper defect. |
| Preview cards show black right/bottom bands on `>100%` DPI displays | Non-DPI-aware WinForms fixtures report scaled client rects while `PrintWindow` paints at 96 DPI. Always build fixtures with `New-PtWindowHopperFixtureBinaries` (which calls `SetProcessDpiAwarenessContext(-4)`). | Fixture DPI awareness mismatch, not a Window Hopper preview bug. |
| Foreign window color leaks into `TargetCounts` even though no foreign card is rendered | A foreign window sitting directly behind the centered overlay can peek through the 1–2 px transparent region outside the rounded panel corners. Use `-InsetPixels 16` in `Get-PtWindowHopperOverlayPixels` and visually inspect the PNG. | Sampling-boundary artifact; confirm visually before classifying as a filter failure. |
| Hotkey does not trigger overlay while shell/fixture is elevated or RDP is minimized | Run `pt-session-diagnose.ps1`, `Test-PtAdmin`, `Test-PtRunnerAdmin`, and `Test-ProcessElevated` on the fixture PID. Medium-IL `PowerToys.exe` hooks cannot intercept input directed to a High-IL foreground window, and detached RDP desktops block `SendInput`. | Integrity mismatch or `BLK-ENV` desktop detachment; fix fixture integrity rather than logging a product FAIL. |
| `WH-MULTI-MONITOR` on a single-display machine | Check `[System.Windows.Forms.Screen]::AllScreens.Count`. When `< 2`, record `BLOCKED` (`BLK-HARDWARE`) with the display count and continue all other cases. | Hardware limitation only; does not invalidate single-monitor centering checks. |
| Non-US keyboard layout or active TSF IME during `VK_OEM_3` (`0xC0`) test | Verify `Get-PtShortcutKeyName -Code 192 -Hwnd $settingsHwnd` matches `EditButton.HelpText` before calling `Get-PtShortcutSnapshot`. On layouts where `VK_OEM_3` maps to a different glyph, compare against the live layout rather than hardcoding backtick text; Runner's `WH_KEYBOARD_LL` sees raw `VK_OEM_3` regardless of IME state. | Keyboard-layout label difference, not a broken shortcut binding. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Main Settings window (`PowerToys.Settings.exe`) | All Settings / lifecycle / shortcut / OOBE cases (declare `AllowRunnerRestart=$true` on the Settings resource before capture when executing `WH-GPO-POLICY`) | `Borrowed` (`Kind='Settings'`, exact HWND in `ResourcePlan`); template captures `Get-PtSettingsUiSnapshot` (including minimized placement) before first navigation | Template invokes `Restore-PtSettingsUiSnapshot` (using the verified replacement identity when `AllowRunnerRestart=$true` after a GPO restart) and `Restore-PtDesktopSnapshot` in Cleanup | Settings returns to baseline page, expansion, scroll, and placement (including minimized if originally minimized) |
| Owned fixture executables (`WhAppA.exe`, `WhAppB.exe`, `WhBackdrop.exe` from `New-PtWindowHopperFixtureBinaries`) | All cycling, preview, cancel, minimize, visual, and pagination cases (`WhBackdrop.exe` supplies the owned opaque backdrop covering overlay bounds for validated captures) | `Owned` (`Kind='Process'`, exact absolute `FilePath` per exe in `ResourcePlan`); compiled into a temporary run directory before run start | `Close-PtOwnedProcessWindow` on every tracked creation in `Quiesce` phase; delete temporary fixture binary folder in outer `finally` | `Get-PtResourceProcessCandidates` returns `0` processes for `WhAppA.exe`, `WhAppB.exe`, and `WhBackdrop.exe` |
| Welcome (OOBE) secondary window | `WH-OOBE-ENTRY` | Captured via `Open-PtWindowHopperOobeWindow`: `Owned` (`CloseScope='Window'` receipt) only when newly spawned; `Borrowed` when already open before clicking `OOBENavItem` | For `Owned`, call `Close-PtTrackedWindow -Identity $oobe.Identity` (closes only that Welcome HWND while keeping main Settings alive); for `Borrowed`, never close — preserve/restore or block if unsupported | Owned Welcome HWND is absent while borrowed main Settings remains alive; any pre-existing borrowed Welcome window remains untouched |
| Window Hopper enablement & Runner-hosted HWNDs | All enabled-module cases | `Borrowed` user configuration (`enabled.AltWindowCycle`, originally captured by `Get-PtModuleLifecycleSnapshot`; for GPO restarts, re-establish fresh post-restart Settings/Runner identities and receipts before restoring logical enablement) | Navigate to `AltWindowCycleNavItem` and call `Restore-PtModuleLifecycleSnapshot` (or `Set-PtModuleEnabled` against a fresh post-restart snapshot after GPO reload) in `Lifecycle` phase | `Get-PtModuleLifecycleState` matches original `Disabled`/`Ready` status and `SatisfiesNativeContract=True` |
| Window Hopper shortcuts & settings files (`AltWindowCycle\settings.json`, parent `settings.json`) | All cases (opening `AltWindowCyclePage` can create an originally absent `AltWindowCycle\` directory or `settings.json` via `GetSettingsOrDefault`) | `Borrowed` files: before Settings navigation, record whether `%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\` exists (`Get-PtFileSetSnapshot` with `-FileNames @('settings.json')` when the directory exists, or an explicit directory-absence record when it does not — never call `Get-PtFileSetSnapshot` on an absent root), plus `Get-PtFileSnapshot` on parent `settings.json` and `Get-PtShortcutSnapshot` receipts before shortcut edits | Always restore and verify any modified shortcuts through Settings UI (`Restore-PtShortcutSnapshot`) inside the case's `finally` block (while enabled and **before** any later `Restart-PtRunner` replaces the Settings window identity), clearing completed shortcut receipts so later cleanup does not replay against a replaced HWND. If `AltWindowCycle\settings.json` (or its directory) was originally absent, explicitly navigate Settings away from `AltWindowCyclePage` inside the cleanup plan before running absence rollback; if it originally existed and bytes drifted after live restoration, apply guarded rollback (`Restore-PtFileSnapshot -ExpectedState` / `Restore-PtFileSetSnapshot`) after writer quiescence | Compare original existence and file bytes (not only selected fields) for both parent `settings.json` and `AltWindowCycle\settings.json` (or confirmed directory/file absence) against captured pre-run snapshots without triggering cached writeback |
| Machine-wide Group Policy value (`HKLM\Software\Policies\PowerToys\ConfigureEnabledUtilityAltWindowCycle`) | `WH-GPO-POLICY` (`[ADMIN: YES]`, authorized elevated runs only) | `Borrowed` registry value: capture original existence, value kind (`REG_DWORD` etc.), and exact data before any write | Unconditionally restore original value/kind (or remove only this value if originally absent) and reload Runner via `Restart-PtRunner` **before** lifecycle enablement cleanup so policy never leaves Window Hopper locked on or off | Re-read `HKLM\Software\Policies\PowerToys\ConfigureEnabledUtilityAltWindowCycle` (existence, kind, and data match baseline) and confirm Settings GPO InfoBar matches original policy state |
| Held modifier keys (`Alt`, `Shift`, `Ctrl`) | All live cycling cases | Transient injected input owned by `Invoke-PtHeldKeys` | Automatic `finally` release inside `Invoke-PtHeldKeys`; never leave modifier keys pressed | `[PtChord]::GetAsyncKeyState` reports no stuck modifiers |

### Helper boundaries

- `New-PtWindowHopperFixtureBinaries` compiles standalone `.exe` binaries (`WhAppA.exe`, `WhAppB.exe`, `WhBackdrop.exe`) via `%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`; it does not launch processes or manage lifetimes. Always pre-declare every executable path in `-ResourcePlan` and launch via `Start-PtOwnedProcess` + `Register-PtCreatedProcessWindows`.
- `pt-shortcut-recorder.ps1` refuses disabled shortcut editors and replaced Settings window identities, so `Restore-PtShortcutSnapshot` **must** run while Window Hopper is enabled and before any `Restart-PtRunner` transition; clear completed receipts once verified.
- `Get-PtWindowHopperOverlayPixels` captures layered overlays via `[PtDesktop]::CopyLayeredScreen` under a Per-Monitor-V2 DPI context and requires an active resource session, a `PtWhOwnedCycle.v1` receipt from `Invoke-PtWindowHopperOwnedCycle` (proving the cycle started from the owned anchor while no prior overlay was visible), and an owned `OpaqueBackgroundIdentity`; it validates owned preview sources, overlay-above-backdrop Z-order, and before/after geometry before writing any PNG.
- `Set-PtWindowHopperWindowMinimized` accepts a recorded window `$Identity` (not a raw HWND), verifies its active owned resource-session record, and rechecks `Assert-PtWindowIdentity` immediately before `[PtDesktop]::ShowWindow`.

### Restoration order

Order cleanup steps strictly by `Assert-PtCleanupPlan` phases (`Input -> Ui -> Quiesce -> Files -> Lifecycle -> Windows -> Verify`):

1. **`Input`:** Ensure `Invoke-PtHeldKeys` released all injected modifiers and no overlay remains visible.
2. **`Ui`:** For any still-pending shortcut receipt whose Settings identity has not been replaced, select `AltWindowCycleNavItem` (`Select-PtWindowHopperSettingsPage -SettingsTarget $settingsId`) while enabled and restore via `Restore-PtShortcutSnapshot` (cases preceding a GPO Runner restart must already have restored and cleared their shortcut receipts before restarting).
3. **`Quiesce`:** Close any owned Welcome (OOBE) secondary window via `Close-PtTrackedWindow` (checking any failed `oobe-activation-*.json` receipt without adopting unrelated Settings windows, and never closing a pre-existing borrowed Welcome window) and stop all owned `WhAppA.exe`, `WhAppB.exe`, and `WhBackdrop.exe` fixture processes (`Close-PtOwnedProcessWindow`).
4. **`Files`:** For an originally existing `AltWindowCycle\settings.json` whose serialized bytes drifted despite matching live values, apply guarded file restoration (`Restore-PtFileSnapshot -ExpectedState` / `Restore-PtFileSetSnapshot`) once writers are quiescent.
5. **`Lifecycle`:** If `WH-GPO-POLICY` ran, unconditionally restore `HKLM\Software\Policies\PowerToys\ConfigureEnabledUtilityAltWindowCycle` (original existence, kind, and value) and reload Runner via `Restart-PtRunner` **first**; then restore original `enabled.AltWindowCycle` via `Restore-PtModuleLifecycleSnapshot` (using fresh post-restart identities/receipts after a GPO restart). Immediately afterward, explicitly navigate Settings off `AltWindowCyclePage` (for example to `GeneralNavItem`) and verify `PageAutomationId -cne 'AltWindowCycleNavItem'` inside the cleanup plan (do not rely on the template's post-plan Settings restore for this prerequisite).
6. **`Windows` / `Verify`:** Depending on the explicit page-exit step above, roll back any originally absent `AltWindowCycle\settings.json` (or newly created empty `AltWindowCycle\` directory) via attributed bounded rollback once writers are quiescent; then verify zero surviving fixture processes, original `Get-PtModuleLifecycleState`, original GPO registry state (when touched), and byte-exact / existence-exact parity for `settings.json` and `AltWindowCycle\settings.json`. Finally, remove the temporary fixture binary directory in outer `finally`.

### Restoration verification

- `Get-PtResourceProcessCandidates` reports `0` live processes for `WhAppA.exe`, `WhAppB.exe`, and `WhBackdrop.exe`.
- `Get-PtModuleLifecycleState` confirms original status (`Disabled` with `0` module HWNDs, or `Ready` with `1` hidden overlay HWND) and `SatisfiesNativeContract=True`.
- Comparing `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` and `%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\settings.json` against captured pre-run snapshots confirms exact existence (present or absent) and byte parity (with guarded rollback applied after live-state restoration and writer quiescence if bytes differed).
- `Complete-PtResourceSession` passes with zero unresolved owned windows/processes and verified Settings UI snapshot restoration.

### Execution notes

- Keep `WH-SETTINGS-UI` and `WH-DISABLE-LIVE` grouped near the start, then keep Window Hopper enabled while running all cycling, minimize, visual, pagination, and custom-shortcut cases against one shared set of compiled fixture binaries (`WhAppA.exe`, `WhAppB.exe`, `WhBackdrop.exe`).
- For `WH-OVERLAY-VISUALS.pagination`, read `MaxSinglePageCapacity` from `Get-PtWindowHopperOverlayLayout -AnchorHwnd $anchor -WindowCount 1` (which computes full-monitor `min(6, colsFromWork) * rowsFromWork` without capping at `WindowCount`), then ensure the total `WhAppA.exe` window count exceeds `MaxSinglePageCapacity` (accounting for any existing `WhAppA.exe` fixtures, e.g., launching one `WhAppA.exe` with `--extra ($maxCap - $existingSameAppCount + 1)` so `PageCount >= 2` even on 4K at 100% scaling), and close that pagination process immediately afterward.

## References

- [Window Hopper release checklist](../release-checklist/window-hopper.md)
- [Pre-flight & state hygiene](../guides/pre-flight.md)
- [Session safety & resource plans](../guides/session-safety.md)
- [Explicit module lifecycle](../guides/module-lifecycle.md)
- [Common Settings shortcut recorder](../guides/shortcut-recorder.md)
- [Visual evidence & capture boundaries](../guides/visual-evidence.md)
- `doc\devdocs\modules\alt_window_cycle.md` — Window Hopper architecture and UI test overview
- `src\modules\AltWindowCycle\dllmain.cpp` (`AltWindowCycle::enable`, `disable`, `on_hotkey`, `parse_settings`) — Runner-hosted lifecycle, default shortcuts, and live config reload
- `src\modules\AltWindowCycle\AltWindowCycle.cpp` (`Switcher::Init`, `OnHotkey`, `Commit`, `Cancel`, `EscapeHookProc`, `ShowOverlayWindow`, `RenderLayered`, `CaptureWindowSnapshotForPreview`, `RealProcessImagePath`) — overlay window classes, `WS_DISABLED` click-through, `PrintWindow` snapshots, DWM fallback, and pagination footer
- `src\modules\AltWindowCycle\AltWindowCycleLogic.h` (`ComputeOverlayLayout`, `StableHoldModifiers`, `SelectCycleWindows`, `PageStartForSelection`) — layout math, Shift-release hold semantics, and Alt-Tab eligibility
- `src\modules\AltWindowCycle\Tests\AltWindowCycle.UITests\AltWindowCycleTests.cs` and `WindowFixture.cs` — existing UI test flows and color-coded same-image/different-image fixture design
- `src\settings-ui\Settings.UI\SettingsXAML\Views\AltWindowCyclePage.xaml` and `src\settings-ui\Settings.UI\ViewModels\AltWindowCycleViewModel.cs` — Settings controls and IPC persistence
- `src\settings-ui\Settings.UI\SettingsXAML\OOBE\Views\OobeAltWindowCycle.xaml` — Welcome (OOBE) page and `AltWindowCycleOpenSettingsButton`
