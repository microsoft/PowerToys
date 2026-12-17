# ZoomIt — module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / source | `ZoomIt` (magnification, annotation, break timer, Snip/OCR/Panorama, DemoType, screen recording); `src\modules\ZoomIt\` |
| Runtime | `<install>\PowerToys.ZoomIt.exe`; native Win32 resident process while enabled |
| Settings store | Registry `HKCU\Software\Sysinternals\ZoomIt` (not a module `settings.json`); general enablement in root `settings.json`: `enabled.ZoomIt` |
| Default shortcuts | `Ctrl+1` Zoom, `Ctrl+2` Draw, `Ctrl+3` Break, `Ctrl+4` Live Zoom, `Ctrl+5` Record, `Ctrl+6` Snip, `Ctrl+Alt+6` OCR, `Ctrl+7` DemoType, `Ctrl+8` Panorama (+ derived Live Draw, region/window Record, save Snip/Panorama, reset DemoType) |
| Named events | `ZoomIt.Zoom`, `ZoomIt.Draw`, `ZoomIt.Break`, `ZoomIt.LiveZoom`, `ZoomIt.Snip`, `ZoomIt.SnipOcr`, `ZoomIt.Record`, `ZoomIt.Exit` |
| Last verified | `0.101.2293.0` · `2026-08-19` |

Use the [checklist](../release-checklist/zoomit.md) and
[assertion inventory](../assertion-inventories/zoomit.json) for scenario expectations.

## Entry paths

Export `HKCU\Software\Sysinternals\ZoomIt` and preserve module enablement, screensaver
settings (for Break authentication) and borrowed Settings state using
[Fixtures and restoration](#fixtures-and-restoration) before entry. Run only on an attached
interactive desktop and keep foreground fixtures at Medium IL for low-level keyboard paths.

| Intent | Entry / destination |
|---|---|
| Hosted named event | `Invoke-PtSharedEvent -Name 'ZoomIt.Zoom' | 'ZoomIt.Draw' | 'ZoomIt.Break' | 'ZoomIt.LiveZoom' | 'ZoomIt.Snip' | 'ZoomIt.SnipOcr' | 'ZoomIt.Record'` -> matching active mode. Downstream mode test only; does not prove shortcut binding. |
| Physical shortcut | Guard interactive desktop and Medium-IL foreground (`Assert-PtForegroundOrAbort`), then `Send-PtChord` with the configured base or derived chord. |
| Tray menu | Open taskbar/overflow, locate the single ZoomIt icon, and left/right-click for **Break Timer**, **Draw**, **Zoom**, or **Record**. Capture menu evidence before invoking an overlay. |
| Settings UI | Snapshot main Settings; expand `SystemToolsNavItem` if needed and select `ZoomItNavItem`. |
| Standalone mode | Disable PowerToys-hosted ZoomIt first, confirm process exit, then launch the standalone executable and configure via its native Options dialog (`ZI-STANDALONE`). |

## UI state-transition map

Active Zoom/Draw/Break/Snip overlays take exclusive input or set `WDA_EXCLUDEFROMCAPTURE`.
Dismiss each mode cleanly before starting the next; never send unguarded synthetic keys.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Enable through Settings; no startup conflict | Enabled, idle | `PowerToys.ZoomIt.exe` running; hosted events created; single tray icon if `ShowTrayIcon=1` |
| Enabled, idle | Tray click (left or right) | Tray menu | Native menu exposing **Break Timer**, **Draw**, **Zoom**, **Record** |
| Enabled, idle | Zoom / Draw / Live Zoom / Break shortcut, event, or tray action | Active overlay mode | Magnified, annotation, live-zoom or countdown surface (often input-blocking / capture-excluded) |
| Active overlay mode | Escape or matching toggle shortcut | Enabled, idle | Overlay dismissed; normal desktop rendering and input restored |
| Active overlay (Zoom / Draw) | Save screenshot (`Ctrl+S`) | Save As dialog | Native `#32770` Save As suggesting `ZoomIt YYYY-MM-DD HHMMSS.png` |
| Enabled, idle | Snip / OCR / Panorama shortcut or event | Region selection | Selection rectangle overlay (`SelectRectangle.cpp`) |
| Region selection | Complete real pointer drag (or stop Panorama) | Enabled, idle / Save As | Clipboard image/text updated or Save As dialog opened; Escape cancels back to idle |
| Enabled, idle | DemoType shortcut over Medium-IL edit fixture | DemoType typing | Scripted keystrokes typed in order; Escape cancels; reset chord resets index |
| Enabled, idle | Full-screen / region / window Record shortcut or `ZoomIt.Record` | Recording active | Capture running (+ optional topmost `WebcamPreviewWindow`, toggled with `Ctrl+C`) |
| Recording active | Record toggle shortcut | Save / Trim flow | Recording stops, microphone released; native Save As or `ZoomIt Video Trim` (`IDD_VIDEO_TRIM`) dialog opens |
| `ZoomIt Video Trim` | `Append...` -> pick clip & transition; or adjust handles & `OK` / `Cancel` | Enabled, idle | Output MP4/GIF written on Save/OK; dialog closes and next recording can start cleanly |
| Enabled, idle | Disable through Settings | Disabled | Tray icon removed, `PowerToys.ZoomIt.exe` exits, shortcuts inert |

## Control locator and interaction index

The first column identifies the control for a human; English labels are localization hints,
not locale-independent selectors. Inspect the exact Settings HWND with `Invoke-PtWinApp`
and discover volatile selectors at runtime by label and role. Card names below are XAML
source anchors (`ZoomItPage.xaml`), not guaranteed UIA AutomationIds; `x:Uid` is a resource
key. `>` describes a scoped search, not executable CSS or a guaranteed direct-child relationship.

**Settings window — Module, Tray, Zoom, Draw, Type & DemoType.** Start on `ZoomItNavItem`
(under `SystemToolsNavItem`). Dependent controls require ZoomIt to be enabled.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| ZoomIt navigation item | Settings rail > `SystemToolsNavItem` > `AutomationId=ZoomItNavItem`. | Expand System Tools if needed and Select; confirm ZoomIt page content before acting. |
| ZoomIt - enable switch | Enable card (`ZoomItEnableToggleControlHeaderText`) > `ToggleSwitch`. | Toggle through the [module lifecycle](../module-lifecycle.md) flow; observe `PowerToys.ZoomIt.exe` and hosted named events. |
| Show tray icon | Behavior card (`ZoomItToggleShowTrayIcon`) > `ToggleSwitch`. | Toggle `ShowTrayIcon`; verify the single tray icon hides/reappears without stopping the hosted process. |
| Zoom shortcut & options | `ZoomItZoomShortcut` expander > `ShortcutControl` `EditButton`; nested `ZoomItToggleAnimateZoom` / `ZoomItSmoothZoomedImage` `CheckBoxes`, `ZoomItSliderInitialMagnification` `Slider` (0–5). | Edit shortcut via recorder; toggle checkboxes or set Slider RangeValue; verify persistence after closing/reopening Settings and restarting ZoomIt. |
| Live Zoom & Draw shortcuts | `ZoomItLiveZoomShortcut` and `ZoomItDrawShortcut` expanders > `ShortcutControl` `EditButton` and derived Live Draw description text. | Rebind Live Zoom (including Shift edge cases) and verify the derived Live Draw chord updates consistently. |
| Type font | `ZoomItTypeTextFont` expander > Select font `Button` (`SelectTypeFontCommand`). | Open font dialog, choose a distinct font, and verify rendering in Draw → Type (`A&B -_!?`). |
| DemoType shortcut, file & speed | `ZoomItDemoTypeShortcut` expander > `ShortcutControl`; `ZoomItDemoTypeFile` browse `Button`; `ZoomItDemoTypeToggleUserDrivenMode` `CheckBox`; `ZoomItDemoTypeSpeedSlider` `Slider`; `ZoomItDemoTypeShortcutReset` text. | Browse an owned text file (or use native `#32770` helper), set speed, and exercise DemoType and its reset shortcut against a Medium-IL edit fixture. |

**Settings window — Break Timer.** Expand `ZoomItBreakShortcut` to configure duration,
opacity, position, background, sound and lock options.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Break shortcut & duration | `ZoomItBreakShortcut` expander > `ShortcutControl`; `ZoomItBreakTimeout` `NumberBox` (1–99 min); `ZoomItBreakShowExpiredTime` `CheckBox`. | Set duration (e.g. `1` minute for live expiry checks) and verify countdown and clean Escape exit. |
| Break opacity, position & background | `ZoomItBreakTimerOpacity` `Slider` (1–100); `ZoomItBreakTimerPosition` `ComboBox` (9 positions); `ZoomItBreakShowBackgroundBitmap` `ComboBox` (None / Faded desktop / Image file); conditional `ZoomItBreakBackgroundFile` browse `Button` & `ZoomItBreakBackgroundStretch` `CheckBox`. | Select via `Select-PtComboBoxItem` / RangeValue and verify rendered timer/background in Break mode. |
| Break sound & workstation lock | `ZoomItBreakPlaySoundsFile` `CheckBox` + `ZoomItBreakSoundFile` browse `Button`; `ZoomItBreakLockWorkstation` `CheckBox`. | Back up Windows screensaver registry values before testing lock/authentication; test only in a disposable unlockable session. |

**Settings window — Recording, Audio, Webcam & Capture (Snip / OCR / Panorama).** Conditional
microphone and webcam controls appear only when their parent checkbox is checked.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Record shortcut, format & scaling | `ZoomItRecordShortcut` expander > `ShortcutControl` (+ derived full-screen/region/window labels); `ZoomItRecordScaling` `Slider` (0.1–1.0); `ZoomItRecordAspectRatio` `CheckBox`; `ZoomItRecordFormat` `ComboBox` (`GIF` / `MP4`). | Rebind `Alt+5`/`Shift+5` to verify derived shortcuts; select GIF/MP4 and 50%/100% scaling; validate saved clips externally. |
| Recording audio controls | `ZoomItRecordCaptureSystemAudio` & `ZoomItRecordCaptureAudio` `CheckBoxes`; conditional `ZoomItRecordNoiseCancellation` & `ZoomItRecordMicMonoMix` `CheckBoxes`; `ZoomItRecordMicrophone` `ComboBox`. | Enumerate OS devices independently with `Get-PnpDevice -PresentOnly` to confirm no disconnected duplicates; test 4-way audio matrix and mono mixdown. |
| Webcam overlay controls | `ZoomItRecordWebcamOverlay` `CheckBox`; conditional `ZoomItRecordWebcamDevice`, `ZoomItRecordWebcamPosition`, `ZoomItRecordWebcamSize`, `ZoomItRecordWebcamShape`, `ZoomItRecordWebcamBackground` `ComboBoxes`; `ZoomItRecordWebcamBrightness` `Slider`; `ZoomItRecordWebcamBackgroundImage` browse `Button`. | Requires a permitted real camera; exercise positions, sizes, shapes, live drag/resize, `Ctrl+C` toggle, and Full Screen rectangle forcing. |
| Capture group (Snip / OCR / Panorama) | `ZoomItSnipShortcut`, `ZoomItSnipSaveShortcut`, `ZoomItSnipCopyToClipboard` (`ToggleSwitch`), `ZoomItSnipOcrShortcut`, `ZoomItPanoramaShortcut`, `ZoomItPanoramaSaveShortcut`. | Verify grouping/expansion and derived Panorama save shortcut updates after rebinding. |

**Tray menu & native Win32 dialogs (Save As, Video Trim & Append).** Native dialogs may
resist elevated UIA Invoke; use child HWND `WM_SETTEXT` / `BM_CLICK` when needed.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| ZoomIt tray icon & menu | Taskbar / hidden-icons overflow > single ZoomIt icon > native menu (**Break Timer**, **Draw**, **Zoom**, **Record**). | Capture menu evidence before invoking an overlay; test both left-click and right-click menus. |
| Native Open / Save As dialog | Owned `#32770` dialog (title `ZoomIt: ...` or Save As) > filename `Edit` and Open/Save/Cancel `Buttons`. | Verify suggested `ZoomIt YYYY-MM-DD HHMMSS.png` pattern where required; set path (`WM_SETTEXT` fallback if needed) and commit (`BM_CLICK`). |
| `ZoomIt Video Trim` dialog | Native dialog `IDD_VIDEO_TRIM` (`ZoomIt Video Trim`) > `IDC_TRIM_TIMELINE`, `IDC_TRIM_PLAY_PAUSE`, `IDC_TRIM_SKIP_START`/`END`, `IDC_TRIM_APPEND` (`Append...`), `IDC_TRIM_DELETE` (`Delete Region`), `IDOK` (`OK`), `IDCANCEL` (`Cancel`). | Exercise play/pause/seek, trim handles, and Append transitions (**None**, **Fade to black**, **Fade to white**); verify subsequent recording works cleanly. |

## How to observe the results

- **Registry persistence:** read `HKCU\Software\Sysinternals\ZoomIt` directly (`ToggleKey`,
  `LiveZoomToggleKey`, `RecordToggleKey`, `SnipPanoramaToggleKey`, `ShowTrayIcon`,
  `DemoTypeFile`, `DemoTypeSpeedSlider`, `DemoTypeUserDrivenMode`, `BreakTimeout`,
  `BreakOpacity`, `BreakTimerPosition`, `RecordingFormat`, `RecordScalingGIF`,
  `RecordScalingMP4`, `CaptureAudio`, `CaptureSystemAudio`, `MicMonoMix`,
  `MicrophoneDeviceId`, `WebcamOverlay`, `WebcamDeviceSymLink`, `WebcamPosition`,
  `WebcamSize`, `WebcamShape`).
- **Shortcut derivation:** inspect visible keycaps/derived labels after the edit dialog
  settles and again after navigating away and back to the ZoomIt page.
- **DemoType:** assert exact fixture text in a Medium-IL edit control and measure elapsed
  time for two widely separated speed values.
- **Saved recordings & screenshots:** inspect saved `.mp4`, `.gif`, and `.png` files outside
  ZoomIt (dimensions, frame rate ~30 fps MP4 / ~15 fps GIF, audio streams/channels,
  composited webcam position, trimmed duration, appended clips). Full-screen and window
  recording can be automated; region recording, Snip, OCR and Panorama require a real drag.
- **Device discovery:** enumerate present endpoints independently with
  `Get-PnpDevice -PresentOnly` to distinguish real devices from stale/disconnected duplicates.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| All hosted ZoomIt events are absent | Check for a native hotkey-conflict `#32770` MessageBox before concluding launch failed (`Zoomit.cpp` registers hotkeys before creating event listeners; confirmed on `0.103.3431.0` when pre-existing `LiveZoomToggleKey` or `ToggleKey` collides). | Dismissing a conflict dialog does not prove the required non-blocking hosted conflict behavior (`ZI-SHORTCUT-CONFLICT`); record the blocking dialog as a product FAIL, then test non-conflict cases with clean keys and restore the registry backup. |
| Hosted tray menu has 6 items instead of 4 | On `0.103.3431.0` (`#51466` / `#51726`), hosted ZoomIt's `#32768` tray menu lists `Settings`, `Break Timer`, `Draw`, `Zoom`, `Record`, and `Exit` (6 items). | `ZI-TRAY-ACTIONS` expects all 6 items and exercises the 4 mode entries (`Break Timer`, `Draw`, `Zoom`, `Record`). |
| Overlay cannot be driven or captured | Active Zoom/Draw/Break surfaces block input and use `WDA_EXCLUDEFROMCAPTURE` (external screenshots capture the desktop underneath). Inside static Zoom/Draw, in-mode `Ctrl+S` opens `#32770` Save As (`ZoomIt YYYY-MM-DD HHMMSS.png`) and exports valid rendered PNGs. | Use in-mode `Ctrl+S` saved output / clipboard / metadata where applicable; classify live visual-only overlay checks `BLK-OVERLAY-INPUT-BLOCK` after 2 entry paths reach the same surface. |
| Selection mode produces no output | Snip, OCR, Panorama, region recording and aspect-ratio lock require a real pointer drag. | Mark `BLK-DRAG-REQUIRED` if the session cannot deliver a trustworthy real drag. |
| DemoType or keyboard input fails | Verify foreground fixture integrity with `Test-ProcessElevated`; launch disposable fixtures via `Start-PtNonElevated`. | Higher-integrity foreground windows block ZoomIt's low-level keyboard hook. |
| Native Open/Save dialog resists UIA Invoke | Enumerate child HWNDs, set filename via `WM_SETTEXT`, and click Open/Save/Cancel via `BM_CLICK`. | Win32 dialog elevation quirk, not a ZoomIt Save defect. |
| Audio / webcam check lacks hardware | Check real permitted microphone/camera availability; RDP Remote Audio cannot prove isolated system/mic or asymmetric stereo folding. | Classify missing camera or audio-isolation hardware as `BLK-HARDWARE`. |
| Registry import leaves newly added values | Stop `PowerToys.ZoomIt.exe`, delete only `HKCU\Software\Sysinternals\ZoomIt`, import the saved `.reg`, re-export and diff text. | `reg import` merges rather than deleting keys/values created during the run. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Registry settings | All runs | Export `HKCU\Software\Sysinternals\ZoomIt` and record root `enabled.ZoomIt` | Stop hosted process, delete only `HKCU\Software\Sysinternals\ZoomIt`, import saved `.reg`, restore enablement | Re-export and compare exact registry text; confirm hosted state |
| Medium-IL visual & edit fixtures | DemoType, Zoom, Record | Medium-IL WinForms edit control + moving clock/counter fixture; long textured document for Panorama | Close owned fixtures and delete temp DemoType text file | No owned fixtures left running |
| Output media folder | Record, Snip, Trim, Append | Disposable writable TEMP folder | Delete every generated MP4, GIF, PNG and temporary clip | Disposable folder removed |
| Audio, camera & screensaver baselines | Audio, webcam, Break auth | Permitted mic/camera; backup of screensaver path, timeout, active and secure values | Restore screensaver values; verify mic released before save/trim completes | Exact original screensaver values; no lingering camera/mic handle |

## References

- [Checklist](../release-checklist/zoomit.md) and [assertion inventory](../assertion-inventories/zoomit.json).
- `src\settings-ui\Settings.UI\SettingsXAML\Views\ZoomItPage.xaml` — Settings cards, expanders, sliders, device ComboBoxes and derived shortcut descriptions.
- `src\modules\ZoomIt\ZoomIt\Zoomit.cpp` — hosted event creation and event-listener startup.
- `src\modules\ZoomIt\ZoomIt\ZoomItSettings.h` — registry-backed settings and recording format enum.
- `src\modules\ZoomIt\ZoomIt\DemoType.cpp` — file loading and DemoType input behavior.
- `src\modules\ZoomIt\ZoomIt\VideoRecordingSession.cpp` and `ZoomIt.rc` (`IDD_VIDEO_TRIM`) — save, trim and append flows.
- `src\modules\ZoomIt\ZoomIt\SelectRectangle.cpp` and `WebcamPreviewWindow.cpp` — capture-excluded selection border and webcam preview.
