# Image Resizer — module verification profile

## Module facts

**PT module**: `Image Resizer` (resize images via Explorer right-click; WinUI 3 GUI + headless CLI)
**Source**: `<PT-repo>\src\modules\imageresizer\` (PT repo)
**Settings file**: `%LOCALAPPDATA%\Microsoft\PowerToys\Image Resizer\settings.json` (PowerToys-wrapper shape: `{ "properties": { "imageresizer_*": { "value": … } }, "name": "Image Resizer", "version": "1" }`). A legacy `sizes.json` mirrors `imageresizer_sizes`; `image-resizer-settings.json` is `{}` (unused).
**Enable flag**: `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` → `enabled."Image Resizer"` (runner-owned; **read-only for verification** — flip enable/disable via the Settings-UI toggle).
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\Image Resizer\Logs\…`
**Exes**: GUI = `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.ImageResizer.exe`; **CLI = `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.ImageResizerCLI.exe`**.
**Context menu**: Win11 packaged `IExplorerCommand` (sparse pkg `ImageResizerContextMenuPackage.msix`, dllmain.cpp) + legacy classic `ImageResizerExt.dll` (`dll/ContextMenuHandler.cpp`). **Shipped caption = "Resize with Image Resizer"** (`IDS_IMAGERESIZER_CONTEXT_MENU_ENTRY`.
**No global hotkey / no Named Event / no DSC for the engine** — entry is the Explorer menu (or direct exe launch).

## Entry paths

**Context-menu routing (Image Resizer-specific):** appears **only on a selected image file** — NOT on
the folder-background menu, and NOT on non-image files. Select an image first (`Select-PtExplorerFiles`,
Shell COM) then open the file menu with `Open-PtExplorerContextMenu -FileName <img>` (see
`references/guides/explorer-context-menu-flow.md`). Verified caption **`Resize with Image Resizer`**.

### `PowerToys.ImageResizerCLI.exe` — engine checks without Explorer
Shares the exact `ResizeBatch.FromCliOptions` → `ResizeBatch.ProcessAsync` → `ResizeOperation.ExecuteAsync` engine as the GUI (`ui/Cli/ImageResizerCliExecutor.cs:76-108`, `App.xaml.cs:102`). Reads live `Image Resizer\settings.json` then applies CLI overrides (`CliSettingsApplier.cs`).
```
--width/-w  --height/-h  --unit/-u {Centimeter|Inch|Percent|Pixel}  --fit/-f {Fill|Fit|Stretch}
--size <presetIndex>  --shrink-only  --replace/-r  --ignore-orientation  --remove-metadata
--quality/-q  --keep-date-modified  --filename/-n "<%1..%6>"  --destination/-d <dir>
--show-config  --help   <files…>     (also accepts \\.\pipe\<name> and stdin file list)
```
`--show-config` dumps the effective settings (great pre/post check). `-d <dir>` keeps outputs isolated. Assert output dimensions with `[System.Drawing.Image]::FromFile(p)`.
**Caveat**: `--ignore-orientation`/`--shrink-only`/`--replace`/`--keep-date-modified`/`--remove-metadata` are *flags* — they can only set the value **true**. Establish the original/effective settings before using them. Drive Settings claims through the UI; direct JSON changes require an explicitly authorized configuration fixture and backup/restoration, and do not prove UI binding.

### Direct GUI launch — for UI content and controls
`Start-Process PowerToys.ImageResizer.exe "<file>"` opens the window pre-loaded (argv/stdin via `ResizeBatch.FromCommandLine`). Behaviorally identical to the context-menu launch (`dllmain.cpp:219-245` just writes a pipe + launches the same exe). Then use the control index below; inspect GIF-warning content through [How to observe the results](#how-to-observe-the-results).

### Explorer menu and Settings
For menu presence or menu-to-GUI launch, use the selected-image route described above and
the [shared Explorer flow](../guides/explorer-context-menu-flow.md). Direct launch cannot prove it.
For enablement or preset changes, open the Image Resizer Settings page and preserve the
original settings/preset list before acting. Use
`Set-PtModuleEnabledViaSettingsUI -PageTag ImageResizer -EnabledKey 'Image Resizer' -Enabled <bool>`
for the enable switch, restoring the original value rather than assuming enabled.

## UI state-transition map

Source-derived GUI routes for owned images and preset dialogs. **Closed** refers only
to the resize window, not module enablement. **Settings page** and its dialogs are a
separate surface from the resize window; they can coexist. The headless CLI does not
pass through these UI states.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Closed | Launch GUI with owned image inputs; `MainViewModel.LoadAsync` completes | Input page | Exact resize HWND exposes `SizeComboBox` and Resize/Cancel actions. |
| Input page | Invoke enabled Resize | Processing | Input controls replaced by Progress page with progress indicator and Stop action. |
| Input page | Cancel before starting a batch | Closed | Resize HWND disappears; changed settings are not assumed restored. |
| Processing | Batch returns at least one error | Results page | Error-result view lists file/error entries and a Close action; no Input-page controls. |
| Processing | Batch returns no errors | Closed | Resize window closes; validate output files independently. |
| Processing | Stop | Closed | Resize window closes after cancellation is requested; already-created files still need inspection/cleanup. |
| Results page | Close | Closed | Results window absent. |
| Settings page | Add new size | Preset draft | Owned `EditSizeDialog` with editable fields and Save/Cancel actions. |
| Settings page | Remove from a named preset's row menu | Delete confirmation | Modal names the selected preset and exposes Yes/No. |
| Preset draft | Save the new preset | Settings page | Draft dialog dismissed; Settings preset list available. |
| Preset draft | Cancel the draft | Settings page | Draft dialog absent; Settings preset list available. |
| Delete confirmation | Yes | Settings page | Confirmation dismissed; preset list available. |
| Delete confirmation | No | Settings page | Confirmation absent; Settings preset list available. |

Source: `src\modules\imageresizer\ui\ViewModels\MainViewModel.cs` (`LoadAsync`),
`InputViewModel.cs` (`Resize`, `Cancel`), `ProgressViewModel.cs` (`StartAsync`, `Stop`),
`ResultsViewModel.cs` (`Close`), and the matching `ImageResizerXAML\Views` pages.
Preset routes: `src\settings-ui\Settings.UI\SettingsXAML\Views\ImageResizerPage.xaml.cs`
(`AddSizeButton_Click`, `Add`, `DeleteCustomSize`) and `ImageResizerPage.xaml`
(`EditSizeDialog`). Observe each destination; window closure is not proof that resize
content, timestamps or preset persistence met the checklist.

## Control locator and interaction index

English labels/purposes identify controls for the reader; match the current localized
Name, type, parent and supported UIA pattern in the exact HWND using `Invoke-PtWinApp`.
Source card names and `x:Name` values are anchors/candidates to confirm at runtime;
`x:Uid` is not an AutomationId. `>` describes scope, not executable CSS.
Re-resolve generated element IDs after each launch, popup or list change.
CLI flags remain in Entry paths; output interpretation remains in Engine facts and [How to observe the results](#how-to-observe-the-results).

**Settings window.** Open Image Resizer, enable dependent controls if required and
authorized, and scroll the desired section into view. Match preset rows by their actual
name/contents, not an old list index; preserve the original preset list.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Image Resizer - enable switch | Image Resizer page > enable card (source anchor `ImageResizerEnableToggle`) > its toggle. | Use the Settings enablement helper in Entry paths. Read current state first; menu observation is separate. |
| Add new size | Presets card > `AddSizeButton`; current `EditSizeDialog` > label-scoped Name, Fit, dimensions and unit fields. | Invoke, fill the draft using supported Value/Selection patterns, then Save to add or Cancel to discard. Re-query height visibility after unit changes. |
| Remove preset | `ImagesSizesListView` > name-matched preset row > More options Button > current flyout's Remove item. | Invoke Remove; confirm the preset name in its dialog. Yes deletes, No cancels. Preserve the original preset list for restoration. |

**Image Resizer window.** Load owned input images and resolve the Input page.
The existing CLI entry covers engine options; it does not prove GUI binding.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Size selector | Input page > ComboBox `SizeComboBox`. | Expand and select a preset by its current Name. Runtime `itm-<name>-…` identifiers are not stable. |

**Explorer menu.**

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Resize with Image Resizer | Fresh selected-image Explorer menu HWND > MenuItem with the observed localized caption. | Invoke through `Invoke-PtContextMenuItem`; inspect the launched GUI. Keep modern and classic menu observations separate. |

## How to observe the results

- **Menu integration:** `Get-PtContextMenuItems` reads the actual selected-image menu.
  Menu absence/presence and GUI launch are separate observations; a CLI result cannot
  establish either. A locked desktop blocks the UI route, not independent engine work.
- **Presets:** read the saved `imageresizer_sizes` and the next GUI's `SizeComboBox`
  contents independently after adding/removing a preset. JSON Ids must be integers;
  the CLI `--size` argument is a preset index, not a UI locator.
- **GIF warning:** query the actual InfoBar/Text with message
  `Gif files with animations may not be correctly resized.` It is bound to
  `ViewModel.HasGifFiles`, based on a `.gif` input extension; it is not an interactive control.
- **Resize output:** for single/multi-file batches, inspect each output's actual dimensions,
  shape, filename and metadata. Use the source-backed fit/unit/token rules below and the
  fixture's measured DPI, not the configured dimensions alone.
- **File effects:** compare source/output modification times for keep-date behavior,
  content/dimensions for shrink-only, and both original and destination files for replacement.
  CLI exit or GUI closure alone is not completion evidence.
- **Orientation:** record effective `IgnoreOrientation`, fit/unit and source/output dimensions;
  CLI true-only flags cannot establish the false control condition.

Test values and expected outcomes come from the checklist. Keep new discoveries in
run artifacts instead of changing this profile during verification.

### Engine facts (verified from source — cite these for the resize items)

- `ResizeFit`: **Fill=0, Fit=1, Stretch=2** (`ResizeFit.cs`). Fit=`min(scaleX,scaleY)`; Fill=`max`+centered-crop; Stretch=independent (`ResizeOperation.cs:449-498`).
- `ResizeUnit`: **Centimeter=0, Inch=1, Percent=2, Pixel=3** (`ResizeUnit.cs`). Inch=`v*dpi`; cm=`v*dpi/2.54`; Percent=`v/100*orig`; Pixel=`v` (`ResizeSize.cs:109-123`). **Outputs depend on image DPI** — read actual DPI and compute expectations from it (a 120-DPI fixture gives 10cm→472px, 4in→480px).
- Filename `%1..%6` → original-name, size-name, selected-W, selected-H, **output**-W, **output**-H (`Settings.cs:229-239`, `ResizeOperation.cs:593-601`).
- ShrinkOnly: if target scale>1, returns `noTransformNeeded` (file copied unchanged) (`ResizeOperation.cs:462-475`).
- KeepDateModified: `SetLastWriteTimeUtc(out, GetLastWriteTimeUtc(src))` (`ResizeOperation.cs:146-149`).
- Replace: `File.Replace(out, src, backup)` then recycle backup — no copy left (`ResizeOperation.cs:151-156`).
- IgnoreOrientation swap: gated by `IgnoreOrientation && !HasAuto && Unit != Percent` (`ResizeOperation.cs:419-444`).

## Troubleshooting
- **Don't mark the resize-behavior items BLOCKED for "needs a real right-click".** The CLI drives the shared engine; retain the Explorer-menu route for menu-to-launch wiring.
- **PowerShell `ConvertTo-Json` writes computed numbers as doubles (`"Id": 3.0`)** → `System.Text.Json` rejects `imageresizer_sizes` and the app silently falls back to the 4 built-in default presets (Small/Medium/Large/Phone). Cast Ids to `[int]` in authorized configuration fixtures. The Settings preset controls avoid bypassing the add/remove UI.
- **cm/inch outputs depend on the fixture's DPI, not 96.** System.Drawing saves at the session display DPI (here 120). Compute expectations from the actual DPI.
- **Idle auto-lock = BLK-ENV for menu-presence items** (synthetic right-click needs foreground). See `references/guides/environment-setup.md` for session prerequisites.
- Don't expect `Shell.Application.Verbs()` to list the entry — Win11 packaged command (`CoCreate` → `REGDB_E_CLASSNOTREGISTERED`). Restore the original enablement through the Settings toggle, not an assumed **on** value; restore `settings.json`/`sizes.json` and preset changes, then close only owned windows.

## Fixtures and restoration

### Fixture files

None pre-canned. Generate with `System.Drawing`: a landscape (e.g. 1200×800) and portrait (800×1200) JPEG, a small (100×100) PNG, a square (400×400) PNG, a `.gif` (single frame is fine — the warning is extension-based), and 3 identical images for the multi-file batch.

## References
- `src\settings-ui\Settings.UI\SettingsXAML\Views\ImageResizerPage.xaml` and `.xaml.cs` — preset row scopes, cloned drafts, Save/Update and delete confirmation.
- `ui\ImageResizerXAML\Views\InputPage.xaml` and `ui\Strings\en-us\Resources.resw` — input controls, localized option labels and GIF warning.
- `ui/Cli/ImageResizerCliExecutor.cs`, `ui/Models/CliOptions.cs`, `ui/Cli/CliSettingsApplier.cs`, `ui/Cli/Commands/ImageResizerRootCommand.cs` — CLI surface + engine reuse.
- `ui/Models/ResizeOperation.cs:419-501,572-617,146-156` — dimension math, filename, keep-date, replace.
- `ui/Models/ResizeSize.cs:78-124`, `ResizeFit.cs`, `ResizeUnit.cs` — unit/fit math + enum order.
- `ui/Properties/Settings.cs:65,105-111,229-239,431-552` — paths, defaults, JSON property names, FileNameFormat.
- `ImageResizerContextMenu/dllmain.cpp:49,79-133,219-245,284` — modern menu title, enable+image gate, launch, caption.
- `dll/ContextMenuHandler.cpp:21,46-48,70-71,383-385` — classic menu caption + enable gate.
- `ui/ViewModels/InputViewModel.cs:76,143`, `ImageResizerXAML/Views/InputPage.xaml:293-299`, `Strings/en-us/Resources.resw:148-149` — gif warning.
