# Image Resizer — module verification profile

## Module facts

Start with the [scenario recipes](#recipes), or use the [release checklist](../release-checklist/image-resizer.md) for the routine smoke.

- **Module:** `Image Resizer`, an on-demand GUI and CLI. Source: `src\modules\imageresizer`.
- **Executables:** `PowerToys.ImageResizer.exe` and `PowerToys.ImageResizerCLI.exe` under the install's `WinUI3Apps` directory.
- **Module data:** `%LOCALAPPDATA%\Microsoft\PowerToys\Image Resizer`. In `settings.json`, each `imageresizer_*` option under `properties` has a `value` field. `sizes.json` mirrors the preset list; logs are under `Logs`.
- **Enablement:** Read `enabled."Image Resizer"` in the Runner's `settings.json`; change it through Settings.
- **Explorer providers:** Win11 packaged `ImageResizerContextMenuPackage.msix` and classic `PowerToys.ImageResizerExt.dll`.

## Entry paths

### `PowerToys.ImageResizerCLI.exe` — engine checks without Explorer
Shares the exact `ResizeBatch.FromCliOptions` → `ResizeBatch.ProcessAsync` → `ResizeOperation.ExecuteAsync` engine as the GUI (`ui/Cli/ImageResizerCliExecutor.cs:76-108`, `App.xaml.cs:102`). Reads live `Image Resizer\settings.json` then applies CLI overrides (`CliSettingsApplier.cs`).
```
--width/-w  --height/-h  --unit/-u {Centimeter|Inch|Percent|Pixel}  --fit/-f {Fill|Fit|Stretch}
--size <presetIndex>  --shrink-only  --replace/-r  --ignore-orientation  --remove-metadata
--quality/-q  --keep-date-modified  --filename/-n "<%1..%6>"  --destination/-d <dir>
--show-config  --help   <files…>     (also accepts \\.\pipe\<name> and stdin file list)
```
Use `--show-config` to read effective settings. For copy-mode checks, pass
`--replace=false --destination <ownedDir>` and decode the output to verify
its dimensions.
**Boolean overrides:** Bare `--ignore-orientation`, `--shrink-only`, `--replace`, `--keep-date-modified`, and `--remove-metadata` set the option to true. Use `--option=false` for an explicit false control; omission preserves the saved setting. Drive Settings claims through the UI; CLI overrides do not prove UI binding.

### Direct GUI launch — for UI content and controls
Launch the intended `PowerToys.ImageResizer.exe` with one quoted path argument
per owned input and wait for `SizeComboBox` in the launched process. This
drives the input page and resize engine without proving Explorer registration
or selection transport. Use the control index below for dialog behavior.

### Explorer menu and Settings
For one image, use `Open-PtExplorerContextMenu -ExplorerHwnd <hwnd> -FileName <img>`.
For a batch, that helper would replace the selection with one file. Use the
[batch selection recipe](#batch-selection-l313) instead. Both routes use the
selected-file menu, not the folder-background menu.
When validating a candidate build, verify the registered menu provider's
package or DLL path and the launched executable path independently. Switching
the Runner to Debug does not switch an existing Explorer registration.
For enablement or preset changes, open the Image Resizer Settings page. If
the module navigation item is hidden, open `FileManagementNavItem`, select
`ImageResizerNavItem`, then wait for `AddSizeButton`. For enablement, use
`Set-PtModuleEnabledViaSettingsUI -PageTag ImageResizer -EnabledKey 'Image Resizer' -Enabled <bool>`
for the enable switch, restoring the original value rather than assuming enabled.

## UI state-transition map

**Closed** refers to the resize window, not module enablement. Settings dialogs
are separate from the resize window.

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

## Control locator and interaction index

### Recipes

Use these recipes to investigate an affected scenario. The
[release checklist](../release-checklist/image-resizer.md) defines the routine smoke.
For a resize output or calculation, prefer a non-desktop test. Use the UI
paths below when the question is whether the control, binding or entry point
works, not to repeat the engine's combinations.

Read each UIA path as **window → parent → element**. Scope `Invoke-PtWinApp`
to the window's HWND. Match the current localized Name; `x:Name` is a source
anchor and `x:Uid` is a resource key, not a verified `AutomationId`.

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
| L309 | Hide disabled command | Settings Image Resizer page > `ToggleSwitch` off via the enablement helper. On Win11, open the selected-image modern menu and read it with `Get-PtContextMenuItems`. Then open **Show more options** with `Open-PtShowMoreOptionsMenu -MenuHwnd <modernHwnd>` and read the returned classic HWND separately. On Win10, inspect the classic file menu directly | None for rendering | On each opened surface, the Image Resizer command is absent and sibling entries still present |
| L310 | Launch enabled command | Same `ToggleSwitch` on; invoke **Resize with Image Resizer** on the selected-image menu HWND with `Invoke-PtContextMenuItem` | None for Explorer delivery | Entry and icon on the tested surface, then correct window and selection |
| L311 | Remove and add presets | **Settings window → Image Resizer page:** In the preset list, open the named `SettingsCard` → **More options** → **Delete**; confirm **Yes**. Invoke `AutomationId=AddSizeButton` (`ControlType=Button`); in the opened dialog, set `ControlType=Edit`, `Name="Name"`, then invoke `ControlType=Button`, `Name="Save"`. **Image Resizer window → Input page:** expand `AutomationId=SizeComboBox` | Save/read module settings for data only | Match popup `ListItem` names: removed preset absent and new preset present |
| L312 | Resize a single image | Select one image; **Image Resizer window → Input page:** expand `AutomationId=SizeComboBox` (`ControlType=ComboBox`), select `ControlType=ListItem`, `Name="Small"`, then invoke `ControlType=Button`, `Name="Resize"` | CLI `--size` | Exact copy name and decoded dimensions; source unchanged |
| L313 | Resize a batch | Open the [file menu without changing the selection](#batch-selection-l313); then use the L312 locator path in the Image Resizer window | CLI `--size` with all files | Check the named output and decoded dimensions for each source, not just the output count |
| L314 | Warn on GIF input | Input page of a window opened on a `.gif` > visible `InfoBar` or child `Text` | None for the visible warning | Read the warning: “Gif files with animations may not be correctly resized.” |
| L316 | Fill | Custom editor > fit `ComboBox` > **Fill**; set both dimension fields | CLI `--width --height --fit Fill` | Exact target pixels with centered crop, not distortion or padding |
| L317 | Fit | Custom editor > fit `ComboBox` > **Fit**; set both dimension fields | CLI `--width --height --fit Fit` | Full source retained, aspect ratio preserved within target |
| L318 | Stretch | Custom editor > fit `ComboBox` > **Stretch**; set both dimension fields | CLI `--width --height --fit Stretch` | Exact target pixels from independent axis scaling |
| L320 | Centimeters | Custom editor > unit `ComboBox` > centimeters option | CLI `--width 10 --height 5 --unit Centimeter --fit Stretch --ignore-orientation=false --shrink-only=false` | Decoded dimensions use the actual fixture DPI |
| L321 | Inches | Custom editor > unit `ComboBox` > inches option | CLI `--width 4 --height 3 --unit Inch --fit Stretch --ignore-orientation=false --shrink-only=false` | Decoded dimensions use the actual fixture DPI |
| L322 | Percent | Custom editor > unit `ComboBox` > percent option; recheck whether height is shown | CLI `--width 50 --unit Percent --fit Fit` | Dimensions scale from original pixels, regardless of DPI |
| L323 | Pixels | Custom editor > unit `ComboBox` > pixels option | CLI `--width 500 --height 300 --unit Pixel --fit Stretch --ignore-orientation=false --shrink-only=false` | Decoded dimensions use the literal target |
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
if ($tree.hasMore -ne $false -or $cards.Count -ne 1 -or !$cards[0].selector) { throw 'Expected one preset SettingsCard.' }
$menu = Invoke-PtWinApp -Arguments @('search', 'More options', '--root', $cards[0].selector, '--type', 'Button', '-w', "$settingsHwnd", '--json') | ConvertFrom-Json
$buttons = @($menu.matches | Where-Object { $_.name -ceq 'More options' -and $_.type -ceq 'Button' })
if ($menu.hasMore -ne $false -or $buttons.Count -ne 1 -or !$buttons[0].selector) { throw 'Expected one More options button in the preset card.' }
Invoke-PtWinApp -Arguments @('invoke', $buttons[0].selector, '-w', "$settingsHwnd")
```

Resolve **Delete** in the newly opened flyout, not in the original row.
Then confirm **Yes**. Re-resolve the card's runtime selector after any list edit.

#### Batch selection (L313)

In the owned Explorer window, select all requested files with
`Select-PtExplorerFiles -ExplorerWindow $window -FileNames $fileNames`.
Compare the full paths from `$window.Document.SelectedItems()` with the exact
fixture paths: same count and same paths, not just a nonempty selection.
Use `Assert-PtForegroundOrAbort -Hwnd $window.HWND`, then guarded Shift+F10
(`Send-PtChord -Mods 0x10 -Key 0x79 -Hwnd $window.HWND`). Do not click or
reselect a row. Identify the opened file context menu using the
[Explorer flow guide](../guides/explorer-context-menu-flow.md), verify the same
selection again, and invoke **Resize with Image Resizer** in that menu. If
the selection or menu is wrong, stop rather than exercising a single file.

## How to observe the results

- **Preset edits:** After **Save** or **Yes**, compare the Settings row and
  saved `imageresizer_sizes`. Open a fresh resize window and expand `SizeComboBox`.
  Find the added `ListItem` before checking that the removed one is absent from
  the same open list. The CLI `--size` argument is a preset index.
- **Resize:** Check the actual files; closing the window or getting a CLI exit
  code does not establish output, timestamps or source preservation. After
  **Stop**, inspect any files already created.
- **Geometry:** Fit uses the smaller scale and does not crop. Fill uses the
  larger scale and crops the center. Stretch scales each axis independently.
  Use an asymmetric image with distinguishable edge bands to tell Fill from
  Stretch when both return the same dimensions.
- **Units:** Read horizontal and vertical DPI from the saved fixture. Inches
  use `value × DPI`; centimeters divide that by `2.54`. Percent uses source
  pixels; pixels uses the requested value.
- **Filename:** `%1`–`%6` are basename, preset, requested width and height,
  then actual output width and height.
- **Options:** Shrink Only prevents enlargement for non-percent sizes; do not
  infer byte identity from unchanged dimensions. Orientation swaps a mismatched
  target only with fixed, non-percent sizes. Compare modified times and file
  paths directly when checking keep-date or replacement.

## Troubleshooting
- **Preset list unexpectedly resets:** In authorized JSON fixtures, write preset `Id` as an integer, not `3.0`. A rejected preset list falls back to built-in presets.
- **Explorer menu not reachable:** Check the [interactive desktop prerequisites](../guides/environment-setup.md). `Shell.Application.Verbs()` does not enumerate the packaged Win11 command; use the actual menu.

## Fixtures and restoration

| Resource | Ownership | Restore or clean up |
|---|---|---|
| Input and output images | Owned, one disposable directory per scenario | Verify the output set and source state before deleting only owned files. Use a disposable input for in-place replacement. |
| Global enablement and module presets/options | Borrowed from the test profile | Capture the original enablement and values before testing. Restore through Settings for user-facing flows. If separately authorized to seed a data fixture, restore the original `settings.json` and `sizes.json` bytes, or restore absence if the files did not exist. |
| Settings, Image Resizer and Explorer windows | Close only windows opened by the run | Identify the exact PID or HWND before interacting or closing. Restore any explicitly stopped installed Runner and verify that the installed path is running again. |

### Fixture files

Generate only the owned files the scenario needs: landscape and portrait
images for orientation and batches, a small image for shrink-only, or a
single-frame GIF for the extension-based warning. For an authorized preset
JSON fixture, Fit values are Fill `0`, Fit `1`, Stretch `2`; unit values
are Centimeter `0`, Inch `1`, Percent `2`, Pixel `3`.

## References

Paths are relative to `src\modules\imageresizer` unless noted.

- **Controls:** `ui\ImageResizerXAML\Views\InputPage.xaml`, `ui\Strings\en-us\Resources.resw`, and `src\settings-ui\Settings.UI\SettingsXAML\Views\ImageResizerPage.xaml`.
- **Resize and persisted options:** `ui\Models\ResizeOperation.cs` (`CalculateDimensions`, `ExecuteAsync`), `ui\Models\ResizeSize.cs`, and `ui\Properties\Settings.cs`.
- **Explorer:** `ImageResizerContextMenu\dllmain.cpp` and `dll\ContextMenuHandler.cpp`.
