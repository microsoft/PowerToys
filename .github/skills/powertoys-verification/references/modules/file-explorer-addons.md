# File Explorer Add-ons - module verification profile

## Module facts

- **Display name / Settings page:** `File Explorer Add-ons` (`PowerPreviewPage`, nav item `PowerPreviewNavItem` under `FileManagementNavItem`); PowerToys module key and settings directory: `File Explorer` (also listed under `enabled` as `File Explorer` / `File Explorer Preview`); lifecycle class: `RunnerHosted` (`PowerToys.powerpreview.dll` loaded inside `PowerToys.exe`). Source: `src\modules\previewpane\`.
- **Settings and log paths:**
  - Settings: `%LOCALAPPDATA%\Microsoft\PowerToys\File Explorer\settings.json` (version `1.0`; every property uses `properties.<key>.value`).
  - Module registration log: `%LOCALAPPDATA%\Microsoft\PowerToys\File Explorer\Logs\file-explorer-log_*.log`.
  - Per-handler runtime logs (written from Explorer's LocalLow COM host): `%USERPROFILE%\AppData\LocalLow\Microsoft\PowerToys\logs\FileExplorer_localLow\<HandlerFolder>\*.log` (exact folders: `MDPrevHandler`, `SvgPrevHandler`, `PdfPrevHandler`, `GcodePreviewHandler`, `BgcodePreviewHandler`, `QoiPreviewHandler`, `MonacoPrevHandler`, `SvgThumbnailProvider`, `PdfThumbnailProvider`, `GcodeThumbnailProvider`, `BgcodeThumbnailProvider`, `QoiThumbnailProvider`, `StlThumbnailProvider`).
  - WebView2 temp profiles (LocalLow): `%USERPROFILE%\AppData\LocalLow\Microsoft\PowerToys\{MarkdownPreview,SvgPreview,MonacoPreview}-Temp` and `<Handler>Thumbnail-Temp`.
- **Runtime architecture:** `PowerToys.powerpreview.dll` writes per-user (`HKCU\Software\Classes`, `installPerUser = true`) COM shell-extension registrations pointing to `PowerToys.FileExplorerDllExporter.dll` (resolved relative to the running `PowerToys.exe` install directory) and calls `SHChangeNotify(SHCNE_ASSOCCHANGED)`. When Windows Explorer requests a preview or thumbnail, the native COM shim spawns the corresponding out-of-process worker (`PowerToys.<Name>PreviewHandler.exe` or `PowerToys.<Name>ThumbnailProvider.exe`, bounded by a job object for thumbnails). Standard-user toggling does not require elevation.
- **Shipped defaults vs. live settings:** All handlers default to enabled **except** `pdf-previewer-toggle-setting` (`false`), `pdf-thumbnail-toggle-setting` (`false`), and `md-previewer-local-images-setting` (`false`). Read `%LOCALAPPDATA%\Microsoft\PowerToys\File Explorer\settings.json` and `HKCU\Software\Classes\<ext>\shellex\...` before testing; do not assume defaults match the live desktop (for example, third-party previewers such as `sgpic` or `fastpdf` may occupy `HKCU\Software\Classes\.svg` or `.pdf`).
- **Extension-to-CLSID registry map:**
  - Preview Handler GUID `{8895b1c6-b41f-4c1c-a562-0d564250836f}`: `.md` `{60789D87-9C3C-44AF-B18C-3DE2C2820ED3}`, `.svg` `{FCDD4EED-41AA-492F-8A84-31A1546226E0}`, `.pdf` `{A5A41CC7-02CB-41D4-8C9B-9087040D6098}`, `.gcode` `{A0257634-8812-4CE8-AF11-FA69ACAEAFAE}`, `.cpp` (Monaco) `{D8034CFA-F34B-41FE-AD45-62FCBB52A6DA}`, `.bgcode` `{0e6d5bdd-d5f8-4692-a089-8bb88cdd37f4}`, `.qoi` `{729B72CD-B72E-4FE9-BCBF-E954B33FE699}`.
  - Thumbnail Provider GUID `{e357fccd-a995-4576-b01f-234630154e96}`: `.svg` `{10144713-1526-46C9-88DA-1FB52807A9FF}`, `.pdf` `{D8BB9942-93BD-412D-87E4-33FAB214DC1A}`, `.gcode` `{F2847CBE-CD03-4C83-A359-1A8052C1B9D5}`, `.bgcode` `{5c93a1e4-99d0-4fb3-991c-6c296a27be21}`, `.qoi` `{AD856B15-D25E-4008-AFB7-AFAA55586188}`, `.stl` `{77257004-6F25-4521-B602-50ECC6EC62A6}`.

## Entry paths

Apply [fixture and restoration rules](#fixtures-and-restoration) before toggling any handler or Explorer view. Choose the route required by the [checklist](../release-checklist/file-explorer-addons.md).

- **Settings UI (handler toggles and options):** If `PowerToys.Settings.exe` is already running, borrow its HWND with the session Settings snapshot. Otherwise launch it via `Invoke-PtOwnedProcessActivation -FilePath <installDir>\WinUI3Apps\PowerToys.Settings.exe -Action { Start-Process 'powertoys://open_settings/' }` (launching `PowerToys.Settings.exe` directly exits and delegates to Runner, breaking direct PID tracking). Expand `FileManagementNavItem` if collapsed, then select `PowerPreviewNavItem`. Toggling a handler sends IPC to `PowerToys.exe`, which updates `HKCU\Software\Classes` and broadcasts `SHCNE_ASSOCCHANGED` immediately.
- **Owned Explorer Preview Pane:** Open an isolated owned window with `New-PtExplorerFixture -Workspace <workspace>`, resize it in physical pixels (`Set-PtExplorerWindowPhysicalBounds -Width 1600 -Height 950`) so the Preview Pane is unclipped, open the Preview Pane via `Set-PtExplorerPreviewPaneOpen -Open $true` (`PreviewPaneToggleButton` UIA `Invoke`, fallback `Alt+P`), and select a disposable file via `Select-PtExplorerSingleFile` (Shell COM `SelectItem(item, 0x1D)`). Opening a fresh owned Explorer window after toggling a handler picks up `HKCU` registration changes without restarting `explorer.exe`.
- **Owned Explorer Icon Preview (Thumbnails):** Open a fresh owned Explorer window at a unique folder containing cold file copies (unique filenames bypass Windows' system thumbnail cache without `cleanmgr.exe` or restarting `explorer.exe`), ensure the Preview Pane is closed (`Set-PtExplorerPreviewPaneOpen -Open $false`), and switch icon sizes via `Set-PtExplorerIconView` (Shell COM `CurrentViewMode = 1`, `IconSize = 256`, `96`, `48`).
- **Group Policy (admin-only `[ADMIN: YES]`):** Write only the target `REG_DWORD` value under `HKLM\SOFTWARE\Policies\PowerToys` (for example `ConfigureEnabledUtilityMarkdownPreview = 0`), then use the shared `Restart-PtRunner` contract so `PowerPreviewModule` re-evaluates GPO rules. Skip with `SKIP-ADMIN` in standard-user sessions.

## UI state-transition map

Settings and Explorer windows coexist independently. Explorer's Preview Pane visibility persists across new Explorer windows; capture and restore its original open/closed state.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Handler disabled in Settings | Toggle handler ON in `PowerPreviewPage` | Handler registered (`HKCU`) | ToggleState `On`; `HKCU\Software\Classes\<ext>\shellex\<guid>` equals PowerToys CLSID |
| Handler registered (`HKCU`) | Toggle handler OFF in `PowerPreviewPage` | Handler disabled (`HKCU` removed) | ToggleState `Off`; `HKCU\Software\Classes\<ext>\shellex\<guid>` absent |
| Handler enabled in Settings, third-party `HKCU` override present | Toggle handler OFF then ON in `PowerPreviewPage` | Handler registered (`HKCU` reclaimed) | `HKCR\<ext>\shellex\<guid>` resolves to PowerToys CLSID |
| Explorer window, Preview Pane closed | Invoke `PreviewPaneToggleButton` (or `Alt+P` on foreground Explorer) | Preview Pane open, no selection | `PreviewThumbnailInner` and `RPaneCoverSheet_NoSel` visible with positive bounds |
| Preview Pane open, no selection | Select file of registered type via Shell COM | Preview Pane rendering | LocalLow `<HandlerFolder>` log appends `Starting PowerToys.<Name>PreviewHandler.exe`; preview region pixels change |
| Preview Pane rendering | Select file of disabled type (or deselect / open fresh folder) | Preview Pane empty or non-PowerToys fallback | No new PowerToys handler launch in LocalLow log; `RPaneCoverSheet_NoSel` or non-PowerToys viewer |
| Preview Pane open | Invoke `PreviewPaneToggleButton` (or `Alt+P`) | Preview Pane closed | `PreviewThumbnailInner` and `RPaneCoverSheet_NoSel` absent from UIA tree |
| Explorer window, Preview Pane closed | `Set-PtExplorerIconView` (`ViewMode = 1`, `IconSize = 256 -> 96 -> 48`) on cold copy | Icon view scaled | LocalLow `<Provider>ThumbnailProvider` log initializes once; `ListItem` height decreases monotonically |
| `SettingsExpander` collapsed (SVG, Monaco, Markdown, STL) | Invoke expander chevron (`ExpandCollapsePattern.Expand`) | `SettingsExpander` expanded | Child `SettingsCard` controls (color mode, Monaco options, Show local images, STL color) realized in UIA tree |

## Control locator and interaction index

**PowerToys Settings (`PowerPreviewPage`).** Resolve under the active Settings HWND after selecting `PowerPreviewNavItem`. Scroll controls into view (`ScrollItemPattern`) before toggling; re-resolve after navigating away or expanding/collapsing groups.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| File Explorer Add-ons nav item | Navigation rail > `FileManagementNavItem` > ListItem `PowerPreviewNavItem` | Expand `FileManagementNavItem` if collapsed, then `SelectionItemPattern.Select()`. |
| Preview Pane toggles with container ID (SVG, Monaco, Markdown, PDF, G-code) | Group `FileExplorerPreviewToggleSwitchPreview{SVG,Monaco,MD,PDF,GCODE}` > child Button (`ClassName = ToggleSwitch`) | `TogglePattern.Toggle()` commits immediately to `File Explorer\settings.json` and `HKCU\Software\Classes`. |
| Preview Pane toggles without container ID (Binary G-code, QOI) | Preview Pane section (first occurrence on page, above `FileExplorerPreviewToggleSwitchThumbnailSVG`) > Button (`ClassName = ToggleSwitch`, English Name `Binary Geometric Code` or `Quite Ok Image` — note lowercase `k`) | Discover by section order (first of the two `Binary Geometric Code` ToggleSwitches; QOI Preview uses lowercase `k` vs Thumbnail uppercase `K`). `TogglePattern.Toggle()` commits immediately. |
| Icon Preview toggles with container ID (SVG, PDF, G-code, STL) | Group `FileExplorerPreviewToggleSwitchThumbnail{SVG,PDF,GCODE,STL}` > child Button (`ClassName = ToggleSwitch`) | `TogglePattern.Toggle()` commits immediately to `settings.json` and `HKCU\Software\Classes`. |
| Icon Preview toggles without container ID (Binary G-code, QOI) | Icon Preview section (second occurrence on page, below `FileExplorerPreviewToggleSwitchThumbnailGCODE`) > Button (`ClassName = ToggleSwitch`, English Name `Binary Geometric Code` or `Quite OK Image`) | Discover by section order (second `Binary Geometric Code` ToggleSwitch; `Quite OK Image` with uppercase `K`). `TogglePattern.Toggle()` commits immediately. |
| SVG Preview background options | Expand `FileExplorerPreviewToggleSwitchPreviewSVG` > `FileExplorerPreviewPreviewSVGColorMode` (ComboBox), `FileExplorerPreviewPreviewSVGBackgroundColor` (`ColorPickerButton`), `FileExplorerPreviewPreviewSVGCheckeredShadeMode` (ComboBox) | Background color and checkered shade cards are visible only when Color Mode is `Solid color` (1) or `Checkered shade` (2). ComboBox selection (`Select-PtComboBoxItem`) and ColorPickerButton flyout commit immediately. |
| Monaco Preview sub-options | Expand `FileExplorerPreviewToggleSwitchPreviewMonaco` > CheckBoxes (`Enable text wrapping`, `Try to format`, `Enable sticky scroll`, `Enable minimap`) and NumberBoxes inside `FileExplorerPreviewToggleMonacoMaxFileSize` / `FileExplorerPreviewToggleMonacoFontSize` | CheckBox `TogglePattern` commits immediately; NumberBox edits commit on focus loss or Enter (valid range 2–100). |
| Markdown Show local images | Expand `FileExplorerPreviewToggleSwitchPreviewMD` > child SettingsCard > Button (`ClassName = ToggleSwitch`) | Enabled only while Markdown preview is On and not GPO-managed. `TogglePattern.Toggle()` commits `md-previewer-local-images-setting` immediately. |
| STL Thumbnail model color | Expand `FileExplorerPreviewToggleSwitchThumbnailSTL` > `FileExplorerPreviewColorThumbnailSTL` > `ColorPickerButton` | Invoke opens a top-level `Xaml_WindowedPopupClass` flyout HWND owned by the Settings PID (not a child of the main Settings HWND); search all visible HWNDs for that PID to locate the hex `Edit` (`#RRGGBB` or `RRGGBB`), set value, and press Enter/Escape to commit `stl-thumbnail-color-setting` (WinUI `Color.ToString()` serializes `#FFRRGGBB` 8-digit ARGB hex even though the shipped default string is 6-digit `#FFC924`). |

**Windows File Explorer (owned `CabinetWClass` window).** Resize to at least `1600x950` physical pixels so the Preview Pane and 256 px thumbnails are not clipped.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Preview Pane toggle button | Explorer window > Button `PreviewPaneToggleButton` (`ClassName = AppBarButton`) | `InvokePattern.Invoke()` toggles the Preview Pane without needing keyboard focus; fallback `Send-PtChord -Mods @(0x12) -Key 0x50` (`Alt+P`). |
| Preview Pane bounds / empty landmark | Explorer window > Image `PreviewThumbnailInner` and Text `RPaneCoverSheet_NoSel` | Read-only structural landmarks confirming Preview Pane open state and exact physical capture bounds. |
| File item selection & icon view | Shell COM `Shell.Application` window matching owned HWND > `Document.SelectItem(item, 0x1D)`, `Document.CurrentViewMode = 1`, `Document.IconSize = 256|96|48` | Deterministic selection and view sizing without fragile toolbar menus; discover rendered item bounds via UIA `ControlType.ListItem` matching filename or stem. |

## How to observe the results

- **Effective registration (`Get-PtFileExplorerShellexClsid`):** Query `HKCR\<ext>\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` (Preview) or `{e357fccd-a995-4576-b01f-234630154e96}` (Thumbnail) for enabled assertions, and `HKCU\Software\Classes\<ext>\shellex\...` for disabled unregistration checks. Registration alone does not prove runtime rendering; a third-party `HKCU` override can coexist with `settings.json = true`.
- **Provider execution (`New-PtFileExplorerLogCursor` / `Wait-PtFileExplorerLogMatch`):** Capture byte offsets under `%USERPROFILE%\AppData\LocalLow\Microsoft\PowerToys\logs\FileExplorer_localLow\<HandlerFolder>\*.log` **before** selecting or creating the file.
  - Preview handlers log `Starting PowerToys.<Name>PreviewHandler.exe` and must not log `Failed to start`.
  - Thumbnail providers log `<ProviderName> logger is initialized` and must pass `Test-PtThumbnailProviderLogFailure` (`$false`).
  - For disabled checks, confirm no new launch/init line appears after selecting or viewing a cold copy in a fresh Explorer window.
- **Visual rendering (`Save-PtExplorerRegionCapture` / `Measure-PtFileExplorerImageMetrics`):**
  - **Preview Pane:** Capture the exact `PreviewThumbnailInner` bounding rectangle while no file is selected (baseline) and again after selecting the file and waiting for WebView2/GDI rendering to settle. Require pixel diff >= `0.75%` inside the preview pane rectangle (not the whole Explorer window, which would falsely count file-list selection highlights) and inspect the PNG to verify real content (formatted Markdown, syntax-highlighted code, PDF page, vector/image, or blocked-image banner).
  - **Thumbnails across sizes:** Capture the cropped `ListItem` bounds at `IconSize = 256`, `96`, and `48`. Verify monotonic height reduction (`XL >= 180`, `XL > LG > MD`) and visual detail (`ColorBuckets >= 6`) at every size, and inspect the PNGs.
  - **SVG alpha transparency:** Sample the top-left corner pixels of a transparent-background `.svg` XL thumbnail and compare against Explorer's view background (dark or light theme) to confirm transparency is preserved rather than filled with opaque black `(0,0,0)`.
  - **Disabled generic icon:** Compare a cold `.svg`/`.stl` copy's cropped XL item against the enabled thumbnail capture and verify zero new thumbnail provider log initialization.
- **Settings persistence:** Read `%LOCALAPPDATA%\Microsoft\PowerToys\File Explorer\settings.json` (`properties.<key>.value`) independently of UIA toggle/control state, and verify retention after navigating away from `PowerPreviewNavItem` and back. For color settings edited via `ColorPickerButton` (such as `stl-thumbnail-color-setting` or `svg-previewer-background-solid-color`), accept either 6-digit `#RRGGBB` or WinUI's 8-digit `#FFRRGGBB` ARGB form when matching an opaque color.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Preview Pane appears open (`PreviewPaneToggleButton` found), but screenshot shows only the file list | Inspect Explorer window physical width and `PreviewThumbnailInner` bounds; Explorer hides or clips the Preview Pane when the window is narrow. Resize the owned window (`Set-PtExplorerWindowPhysicalBounds -Width 1600 -Height 950`) before checking landmarks. | Narrow-window clipping is a fixture geometry error, not a preview handler failure. |
| `settings.json` shows handler `true`, but `HKCR\<ext>\shellex\...` points to a third-party CLSID (for example `sgpic` on `.svg` or `fastpdf` on `.pdf`) | Inspect `HKCU\Software\Classes\<ext>\shellex\{8895b1c6-...}` and `HKLM\...\PreviewHandlers`. PowerToys skips `apply()` when its CLSID key is absent or overwritten until toggled OFF then ON; preserve the third-party value in the baseline snapshot before reclaiming it for the test. | A pre-existing third-party HKCU override is an environment baseline condition, not a PowerToys failure; always restore it in cleanup. |
| Launching `PowerToys.Settings.exe` directly via `Start-PtOwnedProcess` fails with immediate exit | `PowerToys.Settings.exe` exits when started without Runner IPC args and asks `PowerToys.exe` to spawn Settings. Use `Invoke-PtOwnedProcessActivation -FilePath <installDir>\WinUI3Apps\PowerToys.Settings.exe -Action { Start-Process 'powertoys://open_settings/' }` instead. | Direct launch exit is expected single-instance Runner routing, not a Settings crash. |
| Owned `PowerToys.Settings.exe` exit verification briefly sees the closing PID right after `Close-PtOwnedProcessWindow` | Wait up to 5 seconds for `Get-Process -Name PowerToys.Settings` (`-not $_.HasExited`) to clear; if a window refuses `WM_CLOSE`, fall back to `Stop-PtOwnedProcess` with `Invoke-PtSharedEvent -Name 'Settings.Terminate'`. | Transient post-close process teardown is not a hang if the process exits within the bounded wait. |
| Disabled thumbnail still displays a previously rendered thumbnail | Windows caches thumbnails by full file path. Copy the sample file to a brand-new unique filename inside a fresh temp directory and open a fresh owned Explorer window; never run `cleanmgr.exe` or kill `explorer.exe`. | A cached icon on a reused path reflects Explorer's thumbnail cache, not an active PowerToys provider. |
| Duplicate ToggleSwitch matches for Binary G-code or QOI in Settings UIA | `PowerPreviewPage.xaml` omits `Name`/`AutomationId` on the four Binary G-code and QOI `SettingsCard`s (`Binary Geometric Code` appears twice; QOI Preview uses `Quite Ok Image` while Thumbnail uses `Quite OK Image`). Scope by section order relative to `FileExplorerPreviewToggleSwitchThumbnailSVG`. | Ambiguous name-only lookup is a locator error, not a missing control. |
| Explorer Preview Pane capture shows Settings UI instead of Preview Pane | Windows `ForegroundLockTimeout` can block `SetForegroundWindow` after interacting with Settings. `Save-PtExplorerRegionCapture` raises Explorer via momentary `HWND_TOPMOST` -> `HWND_NOTOPMOST` and checks `WindowFromPoint`/`GetAncestor` at the crop center before capturing; never rely on unverified screen crops. | An occluded screenshot is a capture error, not a preview defect; always inspect captured PNGs. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| `File Explorer\settings.json` | Any toggle or option test | Borrowed user file; capture byte snapshot (`Get-PtFileSnapshot`) before first mutation. | Restore original toggles/options through Settings UI, then restore exact bytes if schema formatting drifted (`Restore-PtFileSnapshot -ExpectedState`). | Compare current file bytes against baseline `base64` hash. |
| `HKCU\Software\Classes\<ext>\shellex\{8895b1c6-...,e357fccd-...}` | Any handler toggle or third-party override test | Borrowed user registry keys; capture exact existence and `(default)` values (`Get-PtFileExplorerShellexSnapshot`) for all tested extensions before toggling. | Restore exact pre-run existence and values (`Restore-PtFileExplorerShellexSnapshot`, which calls `SHChangeNotify`) after restoring Settings toggles. | `Test-PtFileExplorerShellexEqual` returns zero mismatches. |
| `PowerToys.Settings.exe` | Settings UI driving | Borrowed if already running (snapshot via `Get-PtSettingsUiSnapshot`); otherwise Run-owned via `Invoke-PtOwnedProcessActivation`. | If borrowed, restore page/placement via `Restore-PtSettingsUiSnapshot`; if owned, close via `Close-PtOwnedProcessWindow` (fallback `Settings.Terminate`). | Confirm owned process exited or borrowed snapshot restored. |
| Owned Explorer windows & disposable test files | All Preview Pane and Thumbnail cases | Case/Run-owned via `New-PtExplorerFixture`; record initial Explorer Preview Pane open/closed state (`Get-PtExplorerPreviewPaneState`) on the first window. | Restore Preview Pane open/closed state if toggled, delete only owned files placed inside `$fixture.Path`, then close each tracked window via `Remove-PtExplorerFixture`. | Every tracked Explorer fixture is closed (`Closed = $true`) and its unique folder is absent; pre-existing user Explorer windows untouched. |
| GPO `HKLM\SOFTWARE\Policies\PowerToys` value (`[ADMIN: YES]`) | `FEA-GPO-MD` only | Borrowed machine policy key; capture exact pre-run existence/kind/value of `ConfigureEnabledUtilityMarkdownPreview`. | Restore only that value (delete if originally absent) and call `Restart-PtRunner` to re-apply policy state. | Confirm registry value matches baseline and Markdown preview enabled state matches baseline. |

### Helper boundaries

- `pt-file-explorer-addons.ps1` provides read-only observations (`Get-PtFileExplorerShellexClsid`, `New/Read/Wait-PtFileExplorerLogCursor`, `Get-PtExplorerPreviewPaneState`, `Measure-PtFileExplorerImageMetrics`), Explorer window/view helpers (`Set-PtExplorerWindowPhysicalBounds`, `Set-PtExplorerPreviewPaneOpen`, `Set-PtExplorerIconView`, `Select-PtExplorerSingleFile`), and exact HKCU `shellex` snapshot/restoration.
- `Remove-PtExplorerFixture` refuses to delete a non-empty folder or close a window that navigated away; delete owned test files inside `$fixture.Path` before calling it.
- Toggling a handler OFF in PowerToys `powerpreview.dll` calls `RegDeleteTreeW` on `HKCU\Software\Classes\<ext>\shellex\<guid>`, which removes any pre-existing third-party override (such as `sgpic` or `fastpdf`). Settings UI restoration alone cannot restore a third-party `HKCU` value; `Restore-PtFileExplorerShellexSnapshot` must run **after** Settings UI toggles are restored and Settings exits.

### Restoration order

1. Restore Explorer Preview Pane open/closed state on the last owned Explorer window if changed during the run.
2. Delete owned disposable test files from each owned Explorer fixture folder and close every owned Explorer window (`Remove-PtExplorerFixture`).
3. Restore any mutated File Explorer Add-ons toggles and sub-options in Settings UI, then close owned `PowerToys.Settings.exe` (or restore borrowed Settings snapshot).
4. Verify or restore exact `File Explorer\settings.json` bytes (`Restore-PtFileSnapshot`).
5. Restore exact pre-run `HKCU\Software\Classes\<ext>\shellex\...` values (`Restore-PtFileExplorerShellexSnapshot`) and verify zero mismatches (`Test-PtFileExplorerShellexEqual`).
6. For `[ADMIN: YES]` GPO runs, restore only the modified `HKLM\SOFTWARE\Policies\PowerToys` value and complete `Restart-PtRunner` before final readback.

### Restoration verification

After the final cleanup step settles, verify all four receipts independently: (a) owned `PowerToys.Settings.exe` absent (or borrowed Settings restored), (b) all owned Explorer windows closed and temp directories removed, (c) `File Explorer\settings.json` bytes match baseline, and (d) `Test-PtFileExplorerShellexEqual` returns empty across all tracked extensions.

### Execution notes

- Copy disposable test assets from the repository (`README.md`, `src\runner\main.cpp`, `src\modules\previewpane\UnitTests-*\HelperFiles\*`, `src\modules\previewpane\MarkdownPreviewHandler\TestFiles\*`) or synthesize compact owned files inside each fixture folder with unique names for thumbnail cases so cached thumbnails never pollute observations.
- Keep Preview Pane cases grouped while the Preview Pane is open and Thumbnail cases grouped while the Preview Pane is closed to minimize repeated toggling and Explorer window churn.

## References

- [Pre-flight and state hygiene](../guides/pre-flight.md), [Session safety](../guides/session-safety.md), [Owned fixtures](../guides/owned-fixtures.md)
- Module helper: `scripts\pt-file-explorer-addons.ps1`
- Runner module & registry registration: `src\modules\previewpane\powerpreview\powerpreview.cpp` (`PowerPreviewModule::apply_settings`, `disable`), `src\common\utils\modulesRegistry.h` (`get*PreviewHandlerChangeSet`, `get*ThumbnailHandlerChangeSet`), `src\common\utils\registry.h` (`generatePreviewHandler`)
- Unified COM shim & logs: `src\modules\previewpane\FileExplorerDllExporter\dllmain.cpp` (`DllGetClassObject`), `PreviewHandler.cpp` (`DoPreview`), `ThumbnailProvider.cpp` (`GetThumbnail`), `src\common\logger\logger_settings.h`
- Settings UI & schema: `src\settings-ui\Settings.UI\SettingsXAML\Views\PowerPreviewPage.xaml`, `src\settings-ui\Settings.UI\ViewModels\PowerPreviewViewModel.cs`, `src\settings-ui\Settings.UI.Library\PowerPreviewProperties.cs`
- Handler controls: `src\modules\previewpane\MarkdownPreviewHandler\MarkdownPreviewHandlerControl.cs` (`DoPreview`, `localmdimages`), `SvgPreviewHandler\SvgPreviewControl.cs`, `MonacoPreviewHandler\MonacoPreviewHandlerControl.cs`
- UI test reference: `src\modules\previewpane\PreviewPane.UITests\FileExplorerAddonsTests.cs`, `ProviderLogCursor.cs`, `ThumbnailProviderLog.cs`
