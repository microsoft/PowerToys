# Screen Ruler - module verification profile

## Module facts

- **Screen Ruler** (`Measure Tool` in `enabled` and the settings directory) is an on-demand WinUI toolbar with native, per-monitor Direct2D overlays. Source: `src\modules\MeasureTool`.
- Resolve `WinUI3Apps\PowerToys.MeasureToolUI.exe` relative to the running, verified PowerToys executable. Match the session, full image path, PID and start time. A configured module need not have a running UI.
- `%LOCALAPPDATA%\Microsoft\PowerToys\Measure Tool\settings.json` holds `properties.ActivationShortcut` directly (default Win+Ctrl+Shift+M). Read the current binding; do not assume the default.

## Entry paths

Apply [fixture and ownership rules](#fixtures-and-restoration) first. Start with no borrowed toolbar. Choose the route required by the [checklist](../release-checklist/screen-ruler.md).

- **Binding:** on an attached desktop, compare automation, Runner and owned foreground fixture integrity. Use `Send-PtChord` with its exact `-Hwnd`, modifiers and main key. For the disabled check keep the same target and observe over a bounded interval bracketed by positive controls.
- **Measurement setup:** `Invoke-PtSharedEvent -Name MeasureTool.Trigger` toggles the downstream utility. Do not signal a second time while waiting for the first toolbar. This does not exercise a shortcut or a launch tile.
- **Settings:** after preserving the main window, use `Show-PtSettingsForObservation` if minimized, expand System Tools if necessary, then select Screen Ruler. See the [control index](#control-locator-and-interaction-index).
- **Quick Access:** preserve the companion's identity, visibility and page. For a hidden flyout use `Invoke-PtRunnerTrayCommand -State (Get-PtRunnerRestartState) -Command QuickAccess -Observe ...`. Resolve and invoke the tile **inside** the observer, before tray overflow cleanup. Do not refocus the measurement fixture between opening the flyout and invoking the tile.
- **Welcome:** use the [Settings entry routes](settings.md#entry-paths) and identify the added secondary window. Never disable Explorer or remove media support for a conditional test.

## UI state-transition map

Settings can coexist with the utility. The toolbar stays available in measurement modes. The table assumes no retained Shift measurements; start with no default measuring style for explicit mode selection.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Enable through Settings | Idle | Enabled page, no toolbar |
| Idle | Disable in Settings | Disabled | Inactive preference group |
| Idle | Activate with no default tool | Toolbar | Visible `PowerToys.ScreenRuler` with Close button |
| Toolbar | Configured shortcut | Idle | Original utility process gone |
| Toolbar | Close | Idle | Original utility process gone |
| Toolbar | Select Bounds | Bounds | `PowerToys.BoundsToolOverlayWindow` |
| Toolbar | Select a spacing mode | Spacing | `PowerToys.MeasureToolOverlayWindow` |
| Bounds | Left down | Dragging | Selection follows the pointer |
| Bounds | Right-click without a selection | Toolbar | Bounds overlay gone |
| Dragging | Right-click while held | Bounds | Selection cleared, overlay remains |
| Dragging | Release left button | Bounds | Selection ends, overlay remains |
| Spacing | Left-click without Shift | Toolbar | Measurement overlay closes |
| Spacing | Right-click | Toolbar | Measurement overlay closes |

## Control locator and interaction index

**Main Settings.** Resolve one control under the current Settings HWND. Reacquire after navigation. Use localized accessible names from the live page for unnamed IDs.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Screen Ruler page | Navigation rail > `SystemToolsNavItem` > ListItem `ScreenRulerNavItem` | Expand the group only if collapsed, then select the item. |
| Enable Screen Ruler | Selected page > Button `Toggle_ScreenRuler` | Use the [OnDemand lifecycle](../guides/module-lifecycle.md) with the module key, navigation ID and toggle ID. Toggle commits immediately. |
| Activation shortcut | Group `Shortcut_ScreenRuler` > Button `EditButton` | Invoke; use the [shortcut recorder](../guides/shortcut-recorder.md) with this group as `WithinAutomationId`. Save commits; Cancel abandons the draft. Inside the active dialog, resolve `ClearBtn` and `ResetBtn` as `Hyperlink` controls (not `Button`); `ConvertTo-PtShortcutKey` rejects cleared `code=0`, so read the cleared JSON directly before invoking Reset. |
| Continuous capture, per-channel detection, draw feet | Selected page > Button by localized setting name with TogglePattern | Reveal the intended control and toggle only if its state differs. |
| Pixel tolerance | Selected page > Slider named for pixel tolerance | Set RangeValuePattern within its reported limits; wait for persistence. |
| Extra units | Selected page > ComboBox `ComboBox_ScreenRuler_UnitsOfMeasure` | Use `Select-PtComboBoxItem` with the current HWND, ID and exact realized item name. |
| Line color | Selected page > Button named for line color | Invoke; resolve the flyout's hex Edit, set the value and move focus to commit. Color is two-way bound; check persistence before closing the flyout. |

**Toolbar and active surface.** Wait for a unique visible toolbar in the new process and resolve its controls before selecting a tool. Use native window enumeration during measurement.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Bounds or spacing | Toolbar > Button `Button_Bounds`, `Button_Spacing`, `Button_SpacingHorizontal` or `Button_SpacingVertical` | Toggle the intended inactive mode once. |
| Close | Toolbar > Button `Button_Close` | Invoke on the exact toolbar, not by app name. |
| Drag, measure or dismiss | Native overlay class from the state map, scoped to the toolbar PID and target monitor | Guard foreground and physical point ownership. Use `Send-PtTaskbarMouse` for movement and paired button events. Hover to measure spacing; wheel while measuring. Left release can publish; right-click cancels or dismisses according to state. |

**Companion surfaces.** Rediscover each localized item in its own window.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Quick Access launch | Foreground, uncloaked `PowerToys.QuickAccess` window > launch page (More) > Button with the companion's localized Screen Ruler name | Require one enabled InvokePattern target, not a ToggleSwitch. Recheck its runtime identity and the flyout foreground immediately before Invoke. |
| Welcome demonstration | Added Settings secondary HWND > navigation item named Screen Ruler | Select the page; scope media observation to its hero. |

## How to observe the results

- Match visible host, Close control and process generation separately. Use `Get-PtNativeWindow -ProcessId ... -Visible` for overlay classes. A toolbar can survive overlay dismissal. Missing or ambiguous observations are not negative controls.
- Compare UIA selection, toggle or range values with `properties.<field>.value` for `ContinuousCapture`, `PerColorChannelEdgeDetection`, `PixelTolerance`, `DrawFeetOnCross`, `MeasureCrossColor`, `DefaultMeasureStyle` and `UnitsOfMeasure`. On DIP-capable builds indices follow pixels only, inches, centimeters, millimeters, DIP. Reopen the page for persistence and use a fresh utility process for downstream checks.
- Compare all shortcut fields (`win`, `ctrl`, `shift`, `alt`, `code`, `key`) with editor HelpText. Compare other `enabled` members at both transitions. Read DSC `Microsoft.PowerToys/MeasureToolSettings` and Settings CLI status independently; neither proves shortcut routing.
- Compare **physical**, inclusive extents to known edges. Use `Save-PtOwnedScreenshot` with owned overlay identities, an opaque owned backdrop and a contained physical region covering lines, endpoints and pill. Review the original pixels. A still cannot show flicker or a video loop; muted playback needs an audio or player-state observer too.
- For [moving measurements](#execution-notes), correlate the actual movement interval with `frames.ndjson`. Check the line, pill, text and shadow together in every recorded movement frame. Report achieved cadence, gaps and the limit of the observation; do not infer continuity from settled endpoints.
- For copies, derive the expected text from physical fixture dimensions, not the live pill. In pixels-only mode, Bounds and Spacing use width, a space, the multiplication sign (`U+00D7`), a space and height; a single axis uses just its number. Extra units change the clipboard representation. Check fresh publication separately from the rendered pill.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Settings selection works but toggle refuses | Check minimized state even after a snapshot; surface before navigation. | UIA selection does not imply visible, enabled interaction. |
| Process present but control absent | Wait for the scoped toolbar rather than sending another shortcut. | A second activation can terminate the first generation. |
| Quick Access tile lookup times out | Resolve the visible HWND from the verified companion PID after uncloaking. Inspect Button names and patterns without swallowing provider errors. Use the [companion labels](#execution-notes). Back and toggles identify All apps; preserve its state before switching pages. | A hidden, offscreen or untranslated selector is not evidence that activation failed. Do not pick the first button or substitute the named event. |
| Spacing goes blank | Inspect the native overlay, not its automation tree; move inside the known patch away from the toolbar cutout. | UIA enumeration can disturb active capture. |
| Bounds collapses to the last point | The tool samples the cursor independently of mouse messages. Establish the starting pixel before Down, verify the held button and move through intermediate positions. Inspect a growing box before interpreting the endpoint. | A single jump immediately after Down can lose the origin; a queued move is not evidence of a drag. |
| Only the background is captured | Check continuous capture and display affinity. When `ContinuousCapture` is on (`WDA_EXCLUDEFROMCAPTURE`), verify live edge tracking via guarded left-click copy (`-ExpectedFlushedTextSha256`) across both fixture width phases (`100→180` and `180→100`) without reactivating, instead of screen capture. | Excluded pixels do not show that the overlay was missing; clipboard copy proves live edge recomputation without an external camera. |
| Welcome hero video stays on frame 0 | Check `SPI_GETCLIENTAREAANIMATION` (`UISettings.AnimationsEnabled`). RDP sessions commonly disable animations, causing `OOBEPageControl` to turn off `AutoPlay`. | Static frame 0 with animations disabled is an environment limit, not a playback defect. |
| Millimeters shows actual mm instead of `25.4 mm / 96 px` | Check GDI `GetDeviceCaps(HORZSIZE/VERTSIZE)` on the target display, not WMI `WmiMonitorBasicDisplayParams` alone; `MeasureToolCore` computes `px2mmRatio` from GDI monitor dimensions. | Non-zero `HORZSIZE` exercises hardware-scaled mm, not the unavailable-dimensions fallback. |
| Exit refused with unowned HWNDs | Register siblings with `Register-PtCreatedProcessWindows -Creation` on the original launch record before stopping it. | Never adopt a pre-existing toolbar or kill by name. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Settings and preferences | Configuration or activation | Borrow main HWND with template Settings snapshot; privately preserve file existence, semantic preferences, enabled map and shortcut before navigation. | Restore edits through their controls and original lifecycle snapshot; return to original page and placement. | Compare values, modifiers, other enabled flags, supported UI snapshot and Runner generation. |
| Measurement surface | Geometry and appearance | Run-owned opaque, normal-integrity window with independently known pixel patches; preserve pointer and foreground. For Paint use a disposable canvas and preserve tool, zoom, documents and session state. | Release held input, restore pointer while owned foreground is available, close only the created surface. | Compare desktop snapshot and exact fixture absence; no borrowed documents changed. |
| Toolbar and companions | Launch or measurement | Declare exact dedicated paths. Track indirect activation with `Invoke-PtOwnedProcessActivation`; register actual new windows. Preserve borrowed flyout page and visibility. | Close only owned ruler and secondary windows; use `Stop-PtOwnedProcess` for declared launches. | Check overlay, host and owned process exit; retain original companion identities. |
| Clipboard | Any committing measurement | Declare the [clipboard policy](../guides/clipboard-guard.md) before access. Protect history and sync separately. | Use `Preserve` by default. Only use `Disposable` or `ClearOnExit` with explicit authorization. | Check the declared disposition with `Test-PtClipboardResolved`; clearing is not restoration. |

### Helper boundaries

`Clipboard.cpp` calls `OpenClipboard(nullptr)`, so the clipboard can lack an owner HWND. Derive `$expectedText` from the fixture before the gesture. Pass `-ExpectedFlushedTextSha256 (Get-PtReportHash -Bytes ([Text.Encoding]::UTF8.GetBytes($expectedText)))` to `Invoke-PtClipboardWrite` with the guard and ruler PID/start ticks. Guard the overlay and pointer, then release left and wait for fresh publication inside the action. Keep the ruler alive through confirmation. An ownerless digest match establishes content, not writer identity; independently compare the copied text in `-Observe` when the owner is present.

If safe publication is unavailable, hover only. For a held Bounds selection right-click to clear it **before** releasing left, then dismiss idle Bounds. Do not use Escape to cancel a pending Bounds copy.

### Execution notes

Quick Access can display a different language from Settings. Match its live Button names against `Resources/MeasureTool/ModuleTitle` and `Resources/MoreLabel/Text` from the installed `PowerToys.QuickAccess.pri` (for example, `屏幕标尺` and `更多`). With the Windows SDK, `makepri dump /if <pri> /of <private-xml> /dt detailed` exposes the localized `Value` candidates under each `NamedResource` URI. Keep only the needed labels and remove the private dump.

Launch [the pixel fixture](../../scripts/fixtures/Show-PtScreenRulerFixture.ps1) in a dedicated STA PowerShell process via `Start-PtOwnedProcess` with a unique `-Title` and the physical monitor origin (`-Left`, `-Top`). Register its HWND by launch record and title prefix. Verify the entire 840 by 620 client fits and is visible **before** selecting a tool. Use client offsets, not scaled DIPs:

- White patches at (1,1) and (240,250) on dark gray isolate the first row/column and total color difference. Verify real screen pixels before using an edge adjacent to the desktop boundary.
- At (200,450) a white patch adjoins a gray strip with a 12-level difference per channel. Hold the sampling point inside white; compare the right edge across tolerance or channel changes. For each wheel notch, check the exact foreground overlay and `[PtTaskbarNative]::PointWindow` at the current pointer, then use `Send-PtTaskbarMouse -Kind WheelUp` or `WheelDown` without repositioning.
- At (500,250) the width alternates; the title suffix reports the width after repaint. Compare two distinct phases while measuring, not just while setting up. Do not substitute these synthetic patches for the Paint workflow. For Paint, maximize the window so collapsed toolbars expose the locale-independent `PencilTool` (`AutomationId`), and verify 1px measurements via Spacing screenshot without triggering a clipboard write.

For a moving pill, record **the owned opaque fixture HWND**, not the monitor-sized overlay. Turn continuous capture off and leave the toolbar idle. `-CaptureScreen` foregrounds the recording target, so start `Start-PtWindowRecording -Attempt ... -Hwnd ... -FileName ... -CaptureScreen -NoCursor -Fps 30` **before selecting the tool**. After the first-frame signal, engage the mode and verify the foreground overlay. Check `Get-PtOwnedCaptureScene` over the whole client before, during and after motion. Hit-test each point and poll for actual physical pointer arrival.

For Bounds, keep left held throughout movement. In `finally`, finish `Complete-PtWindowRecording -Recording ...` before clearing the selection and releasing input. Keep the backdrop alive until the recorder stops. Reject an obscured scene or lost overlay focus during measurement. See [recording safeguards](../guides/visual-evidence.md).

### Restoration order

1. In `finally` release input safely and restore the pointer. Complete `Preserve` before releasing writers. For [ClearOnExit](../guides/clipboard-guard.md#clear-once-after-the-last-case), keep one guard across copies and call `Complete-PtClipboardSession` once in final Normal clipboard cleanup. Stop on conflict.
2. Dismiss owned overlays and toolbar, then release the fixture. Restore shortcut and preferences while enabled, then original enablement. Do not overwrite unexpected concurrent changes.
3. Restore borrowed Settings, companion state and desktop. Continue independent cleanup after errors and retain unresolved receipts.

### Restoration verification

Compare the inventory after the last write and UI restoration. Allow bounded process exit polling. Do not use fresh defaults, broad restarts or a newly captured baseline to resolve a conflict. Use isolated upgrade fixtures for absent or legacy preferences when opening the page itself can rewrite them.

## References

- [Session safety](../guides/session-safety.md), [shared helper workflow](../guides/helper-workflow.md)
- `Settings.UI.Controls\QuickAccess\QuickAccessList.xaml` (`FlyoutMenuButton`), `QuickAccess.UI\Helpers\ResourceLoaderInstance.cs` (`ResourceLoader`), `QuickAccess.UI\QuickAccessXAML\MainWindow.xaml.cs` (`ShowWindow`)
- `MeasureToolModuleInterface\dllmain.cpp` (`on_hotkey`); `MeasureToolUI\MeasureToolXAML\MainWindow.xaml.cs` (`UpdateToolUsageCompletionEvent`)
- `MeasureToolCore`: `BoundsToolOverlayUI.cpp` (`BoundsToolWndProc`), `MeasureToolOverlayUI.cpp` (`HandleCursorUp`), `OverlayUI.cpp` (`CreateOverlayUIWindow`), `Clipboard.cpp` (`SetClipBoardToText`), `Measurement.cpp` (`PrintToStream`)
