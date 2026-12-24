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
**Boolean overrides:** Bare `--ignore-orientation`, `--shrink-only`, `--replace`, `--keep-date-modified`, and `--remove-metadata` set the option to true. Use `--option=false` for an explicit false control; omission preserves the saved setting. Drive Settings claims through the UI; CLI overrides do not prove UI binding.

### Direct GUI launch — for UI content and controls
Launch the intended `PowerToys.ImageResizer.exe` with one quoted path argument
per owned input and wait for `SizeComboBox` in the launched process. This
drives the input page and resize engine without proving Explorer registration
or selection transport. Use the control index below for dialog behavior.

### Explorer menu and Settings
For menu presence or menu-to-GUI launch, use the selected-image route described above and
the [shared Explorer flow](../guides/explorer-context-menu-flow.md). Direct launch cannot prove it.
When validating a candidate build, verify the registered menu provider's
package or DLL path and the launched executable path independently. Switching
the Runner to Debug does not switch an existing Explorer registration.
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
name/contents, not an old list index; preserve the original preset list. If the
module nav item is hidden, open `FileManagementNavItem`, select
`ImageResizerNavItem`, and wait for `AddSizeButton`.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Image Resizer - enable switch | Image Resizer page > enable card (source anchor `ImageResizerEnableToggle`) > its toggle. | Use the Settings enablement helper in Entry paths. Read current state first; menu observation is separate. |
| Add new size | Presets card > **AutomationId:** `AddSizeButton`; current dialog > label-scoped Name, Fit, dimensions and unit fields. | Invoke, fill the draft using supported Value/Selection patterns, then Save to add or Cancel to discard. Re-query height visibility after unit changes. |
| Remove preset | `ImagesSizesListView` > `SettingsCard` named `Edit the <preset> preset` > **More options** > current flyout's **Delete** item. | The enclosing `ListViewItem` can have the same Name. Resolve the unique `SettingsCard` by class and scope **More options** to its current selector. Confirm the named dialog with **Yes**; verify the row disappears and the saved list changes. |

**Image Resizer window.** Load owned input images and resolve the Input page.
The existing CLI entry covers engine options; it does not prove GUI binding.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Size selector | Input page > ComboBox **AutomationId:** `SizeComboBox`. | Expand and select a preset by its current Name. Runtime `itm-<name>-…` identifiers are not stable. |
| Start or cancel | Input page > localized **Resize** or **Cancel** `Button`. | Invoke **Resize** and observe processing, results, or the finished output. **Cancel** should close the input window without starting the batch. |
| Stop or close | Progress page > **Stop** `Button`; results page > **Close** `Button`. | Resolve the button in the current page; neither action proves that files already created were undone. Inspect the owned directory. |

**Explorer menu.**

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Resize with Image Resizer | Fresh selected-image Explorer menu HWND > MenuItem with the observed localized caption. | Invoke through `Invoke-PtContextMenuItem`; inspect the launched GUI. Keep modern and classic menu observations separate. |

## How to observe the results

- **Menu integration:** `Get-PtContextMenuItems` reads the actual selected-image menu.
  Menu absence/presence and GUI launch are separate observations; a CLI result cannot
  establish either. A locked desktop blocks the UI route, not independent engine work.
- **Presets:** after **Save** or **Yes**, verify the Settings row and saved
  `imageresizer_sizes` agree. Open a fresh resize window, expand `SizeComboBox`,
  positively observe the added `ListItem`, then check that the removed name
  is absent from that same open list. Absence from a collapsed list proves
  nothing. JSON IDs must be integers; CLI `--size` takes an index, not a UI locator.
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
  pass `--ignore-orientation=false` for an explicit CLI false control.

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

## Recipes

Use these recipes to investigate an affected scenario. The
[release checklist](../release-checklist/image-resizer.md) defines the routine smoke.
For a resize output or calculation, prefer a non-desktop test. Use the UI
paths below when the question is whether the control, binding or entry point
works, not to repeat the engine's combinations.

Read each UIA path as **window → parent → element**. The window and parent
limit the search; they are not properties of the element.

| Locator keyword | Meaning |
|---|---|
| `AutomationId` | Stable UIA identifier, for example `AutomationId=AddSizeButton`. Match it inside the target window. |
| `ControlType` | UIA role, for example `ControlType=Button` or `ControlType=ComboBox`. |
| `Name` | UIA label in the current language, for example `Name="Resize"`. If no stable `AutomationId` is listed, match both `ControlType` and `Name` under the stated parent. |

**Custom editor:** In the Image Resizer window, expand `AutomationId=SizeComboBox` and
select the custom-size `ListItem`. In the newly visible input subtree,
locate `WidthNumberBox` and `HeightNumberBox` by source anchor, and the two
localized fit and unit `ComboBox` controls. Select dropdown options by their
current popup `ListItem` names, then re-read the selected value and the
visible numeric fields before invoking the Input page **Resize** button.
Use scoped selectors from the current UIA inspection, not fixed popup slugs.

| Scenario ID | Scenario | UIA path: window → parent → locator | Optional headless drive | Observe |
|---|---|---|---|---|
| L309 | Hide disabled command | Settings Image Resizer page > enable card > `ToggleSwitch` off; inspect the selected-image menu HWND | None for rendering | Command absent and sibling entries still present; observe modern and classic separately |
| L310 | Launch enabled command | Same `ToggleSwitch` on; selected-image Explorer menu HWND > **Resize with Image Resizer** `MenuItem` | None for Explorer delivery | Entry and icon on the tested surface, then correct window and selection |
| L311 | Remove and add presets | **Settings window → Image Resizer page:** In the preset list, open the named `SettingsCard` → **More options** → **Delete**; confirm **Yes**. Invoke `AutomationId=AddSizeButton` (`ControlType=Button`); in the opened dialog, set `ControlType=Edit`, `Name="Name"`, then invoke `ControlType=Button`, `Name="Save"`. **Image Resizer window → Input page:** expand `AutomationId=SizeComboBox` | Save/read module settings for data only | Match popup `ListItem` names: removed preset absent and new preset present |
| L312 | Resize a single image | Select one image; **Image Resizer window → Input page:** expand `AutomationId=SizeComboBox` (`ControlType=ComboBox`), select `ControlType=ListItem`, `Name="Small"`, then invoke `ControlType=Button`, `Name="Resize"` | CLI `--size` | Exact copy name and decoded dimensions; source unchanged |
| L313 | Resize a batch | Multi-select owned landscape and portrait images in Explorer; use the L312 locator path in the Image Resizer window | CLI `--size` with all files | Check the named output and decoded dimensions for each source, not just the output count |
| L314 | Warn on GIF input | Input page of a window opened on a `.gif` > visible `InfoBar` or child `Text` with the warning message | None for the visible warning | Actual warning is visible and text matches; it is not an invokable control |
| L316 | Fill | Custom editor > fit `ComboBox` > **Fill**; set both dimension fields | CLI `--width --height --fit Fill` | Exact target pixels with centered crop, not distortion or padding |
| L317 | Fit | Custom editor > fit `ComboBox` > **Fit**; set both dimension fields | CLI `--width --height --fit Fit` | Full source retained, aspect ratio preserved within target |
| L318 | Stretch | Custom editor > fit `ComboBox` > **Stretch**; set both dimension fields | CLI `--width --height --fit Stretch` | Exact target pixels from independent axis scaling |
| L320 | Centimeters | Custom editor > unit `ComboBox` > centimeters option | CLI `--unit Centimeter` | Decoded dimensions use the actual fixture DPI |
| L321 | Inches | Custom editor > unit `ComboBox` > inches option | CLI `--unit Inch` | Decoded dimensions use the actual fixture DPI |
| L322 | Percent | Custom editor > unit `ComboBox` > percent option; recheck whether height is shown | CLI `--unit Percent` | Dimensions scale from original pixels, regardless of DPI |
| L323 | Pixels | Custom editor > unit `ComboBox` > pixels option | CLI `--unit Pixel` | Decoded dimensions use the literal target for Stretch |
| L325 | Filename tokens | Settings Image Resizer page > **Filename format** card > `Edit`; set text, leave the field and verify the persisted value before resizing | CLI `--filename` | Actual file name contains all six expected substitutions |
| L326 | Preserve modified time | Settings Image Resizer page > file modified date card > `ComboBox`; select **Use original date modified** or its control option | CLI `--keep-date-modified` versus `--keep-date-modified=false` | Compare the output timestamp to the source and control. For an in-place resize, use L328 and compare the timestamp at the original path before and after Resize |
| L327 | Shrink only | Input page > `CheckBox` named **Make pictures smaller but not larger**; check and read back its toggle state | CLI `--shrink-only` | Small source does not grow; larger control still shrinks |
| L328 | Replace original | Input page > `CheckBox` named **Overwrite files**; check and read back its toggle state | CLI `--replace` | Original path has resized bytes and no copy remains |
| L329 | Match target orientation | Input page > `CheckBox` named **Ignore the orientation of pictures**; read back both states on separate runs with a landscape source and portrait target | CLI `--ignore-orientation=false` versus `--ignore-orientation` | Keep the mode fixed during comparison. The target is unswapped when unchecked and swapped when checked; Stretch exposes the target dimensions directly |

**Preset row menu (L311):** With `$settingsHwnd` set to the current Settings
window and `$presetName` set to an owned preset, resolve the card before
opening its menu. Searching by the row label alone also finds its containing
`ListViewItem`; using that label as the root is ambiguous.

```powershell
$label = "Edit the $presetName preset" # English UI; use the observed localized Name otherwise.
$tree = Invoke-PtWinApp -Arguments @('search', $label, '-w', "$settingsHwnd", '--json') | ConvertFrom-Json
$cards = @($tree.matches | Where-Object { $_.name -ceq $label -and $_.className -eq 'SettingsCard' })
if ($cards.Count -ne 1 -or !$cards[0].selector) { throw 'Expected one preset SettingsCard.' }
Invoke-PtWinApp -Arguments @('invoke', 'More options', '--root', $cards[0].selector, '--type', 'Button', '-w', "$settingsHwnd")
```

Resolve **Delete** in the newly opened flyout, not in the original row.
Then confirm **Yes** and use the persisted list and reopened selector
observations above. Do not reuse the card's runtime selector after a list edit.

## Troubleshooting
- **Don't mark the resize-behavior items BLOCKED for "needs a real right-click".** The CLI drives the shared engine; retain the Explorer-menu route for menu-to-launch wiring.
- **PowerShell `ConvertTo-Json` writes computed numbers as doubles (`"Id": 3.0`)** → `System.Text.Json` rejects `imageresizer_sizes` and the app silently falls back to the 4 built-in default presets (Small/Medium/Large/Phone). Cast Ids to `[int]` in authorized configuration fixtures. The Settings preset controls avoid bypassing the add/remove UI.
- **cm/inch outputs depend on the fixture's DPI.** Read the saved image DPI before calculating the expected dimensions.
- **Idle auto-lock = BLK-ENV for menu-presence items** (synthetic right-click needs foreground). See `references/guides/environment-setup.md` for session prerequisites.
- Don't expect `Shell.Application.Verbs()` to list the entry — Win11 packaged command (`CoCreate` → `REGDB_E_CLASSNOTREGISTERED`). Restore the original enablement through the Settings toggle, not an assumed **on** value; restore `settings.json`/`sizes.json` and preset changes, then close only owned windows.

## Fixtures and restoration

| Resource | Ownership | Restore or clean up |
|---|---|---|
| Input and output images | Owned, one disposable directory per scenario | Verify the output set and source state before deleting only owned files. Use a disposable input for in-place replacement. |
| Global enablement and module presets/options | Borrowed from the test profile | Capture the original enablement and values before testing. Restore through Settings for user-facing flows. If separately authorized to seed a data fixture, restore the original `settings.json` and `sizes.json` bytes, or restore absence if the files did not exist. |
| Settings, Image Resizer and Explorer windows | Close only windows opened by the run | Identify the exact PID or HWND before interacting or closing. Restore any explicitly stopped installed Runner and verify that the installed path is running again. |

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
