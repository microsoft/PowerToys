# Image Resizer — module verification profile

## Module facts

Start with the [control index](#control-locator-and-interaction-index) or the
[release checklist](../release-checklist/image-resizer.md) for the routine smoke.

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
`--replace=false --destination <ownedDir>` and decode the output. Supply
dimensions with `--unit`; a unit without width or height does not select
custom sizing. Example arguments for an owned landscape source:

```text
--width 10 --height 5 --unit Centimeter --fit Stretch --ignore-orientation=false --shrink-only=false
--width 4 --height 3 --unit Inch --fit Stretch --ignore-orientation=false --shrink-only=false
--width 50 --unit Percent --fit Fit
--width 500 --height 300 --unit Pixel --fit Stretch --ignore-orientation=false --shrink-only=false
```

Use `--size <presetIndex>` for a preset and `--filename` to exercise filename
tokens without the desktop.
**Boolean overrides:** Bare `--ignore-orientation`, `--shrink-only`, `--replace`, `--keep-date-modified`, and `--remove-metadata` set the option to true. Use `--option=false` for an explicit false control; omission preserves the saved setting. Drive Settings claims through the UI; CLI overrides do not prove UI binding.

### Direct GUI launch — for UI content and controls
Launch the intended `PowerToys.ImageResizer.exe` with one quoted path argument
per owned input and wait for `SizeComboBox` in the launched process. This
drives the input page and resize engine without proving Explorer registration
or selection transport. Use the control index below for dialog behavior.

### Explorer menu and Settings
On Windows 11, open the modern menu for one image with
`Open-PtExplorerContextMenu -ExplorerHwnd <hwnd> -FileName <img>`.
On Windows 10, select the image and open its normal file context menu
directly; inspect the resulting classic `#32768` menu. The modern opener
does not find it.
For a batch on either OS, use the
[batch selection recipe](#open-a-batch-menu-without-changing-selection) instead. Both routes use the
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

Scope `Invoke-PtWinApp` to the window's HWND. Use the listed `AutomationId`
where available; otherwise match the scoped `ControlType` and current localized
`Name`. XAML `x:Name` and `x:Uid` alone do not verify an automation ID.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Image Resizer enablement | Settings → Image Resizer page → enable `ToggleSwitch` | Use the Settings enablement helper above. Observe the actual Explorer menu separately. |
| Add a preset | Settings → Image Resizer page → `AutomationId=AddSizeButton`; in the opened dialog, `ControlType=Edit`, `Name="Name"` and `ControlType=Button`, `Name="Save"` | Invoke Add, enter the name and desired size, then Save. Compare the saved list with the selector in a fresh resize window. |
| Delete a preset | Settings → preset list → named `SettingsCard` → **More options** → **Delete** | Use [Open a preset row menu](#open-a-preset-row-menu), then confirm **Yes** in the dialog for that preset. |
| Filename format | Settings → **Filename format** card → `Edit` | Enter the format and leave the field. Read back the saved value before checking the output filename. |
| File modified date | Settings → file modified date card → `ComboBox` | Select **Original file timestamp** or **Timestamp of resize action**. For in-place resize, compare the timestamp at the same path before and after. |
| Resize with Image Resizer | Selected-file Explorer menu HWND → `ControlType=MenuItem`, `Name="Resize with Image Resizer"` | Invoke using `Invoke-PtContextMenuItem` after checking the selection. For absence, use [Check disabled Explorer menus](#check-disabled-explorer-menus). |
| Size selector | Image Resizer → Input page → `AutomationId=SizeComboBox` (`ComboBox`) | Expand and select a current `ListItem` by name, such as **Small** or **Custom**. Re-resolve the popup items after opening. |
| Width and height | Image Resizer → Custom editor → number fields; source anchors `WidthNumberBox` and `HeightNumberBox` | Set the visible fields and read back the values before resizing. |
| Fit mode | Image Resizer → Custom editor → fit `ComboBox` | Select **Fill**, **Fit**, or **Stretch** in its popup and read back the selection. |
| Unit | Image Resizer → Custom editor → unit `ComboBox` | Select centimeters, inches, percent, or pixels and read it back. Recheck height visibility after changing units. |
| Make pictures smaller but not larger | Image Resizer → Input page → `CheckBox` with that name | Set and read back the toggle. Use a larger target to check that a small image does not grow. |
| Overwrite files | Image Resizer → Input page → `CheckBox`, `Name="Overwrite files"` | Set and read back the toggle. Use only a disposable input for overwrite; check the original path and absence of an extra copy. |
| Ignore the orientation of pictures | Image Resizer → Input page → `CheckBox` with that name | Read back both settings on separate runs; keep fit and unit constant. Stretch exposes the swapped versus unswapped target directly. |
| GIF warning | Image Resizer → Input page opened on a `.gif` → visible `InfoBar` or child `Text` | Read “Gif files with animations may not be correctly resized.” This is not an interactive control. |
| Resize, Cancel, Stop, Close | Image Resizer → current Input, Progress, or Results page → `Button` with the corresponding name | Invoke and observe the next state. For Resize, check each output, not just the number of files or window closure. |

### Recipes

#### Open a preset row menu

With `$settingsHwnd` set to the current Settings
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

#### Open a batch menu without changing selection

In the owned Explorer window, select all requested files with
`Select-PtExplorerFiles -ExplorerWindow $window -FileNames $fileNames`.
Compare the full paths from `$window.Document.SelectedItems()` with the exact
fixture paths: same count and same paths, not just a nonempty selection.
Guard the owned Explorer HWND with `Assert-PtForegroundOrAbort`. Resolve one
selected file's `ListItem` under **Items View** using its unique visible name.
Use `winapp ui focus` on that row's current selector, not a click or
single-file selection helper. Immediately before Shift+F10, check
`winapp ui get-focused` for that same file row in the owned window and
compare the full Shell selection again. If focus or selection differs, stop.
Send guarded Shift+F10 (`Send-PtChord -Mods 0x10 -Key 0x79 -Hwnd $window.HWND`).
Identify the opened file context menu using the
[Explorer flow guide](../guides/explorer-context-menu-flow.md), verify the same
selection again, and invoke **Resize with Image Resizer** in that menu. If
the selection or menu is wrong, stop rather than exercising a single file.

#### Check disabled Explorer menus

Before disabling Image Resizer, establish a positive control with the same
image and each menu route you will inspect: verify the command is present in
the modern file menu and in **Show more options** on Win11, or the classic
file menu on Win10. If it is already missing on a surface, absence there
cannot prove disablement. Then disable Image Resizer in Settings and open
fresh menus for the comparisons below. Restore the original enablement when done.

On Win11, open the modern selected-file menu and use `Get-PtContextMenuItems`
on its HWND. Built-in verbs alone do not establish readiness. Poll the same
menu until a known enabled packaged sibling command is visible. Re-read the
menu after the packaged entries settle and require the sibling to remain
visible and Image Resizer to be absent on those observations. If the sibling
never appears, report modern-menu absence as unverified, not a pass.
Then use `Open-PtShowMoreOptionsMenu -MenuHwnd <modernHwnd>` and inspect the
returned classic HWND separately. Require the expected sibling controls and
Image Resizer absence there too. On Win10, inspect the classic file menu directly.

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
