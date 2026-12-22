# Image Resizer — module verification profile

**PT module**: `Image Resizer` (resize images via Explorer right-click; WinUI 3 GUI + headless CLI)
**Source**: `<PT-repo>\src\modules\imageresizer\` (PT repo)
**Settings file**: `%LOCALAPPDATA%\Microsoft\PowerToys\Image Resizer\settings.json` (PowerToys-wrapper shape: `{ "properties": { "imageresizer_*": { "value": … } }, "name": "Image Resizer", "version": "1" }`). A legacy `sizes.json` mirrors `imageresizer_sizes`; `image-resizer-settings.json` is `{}` (unused).
**Enable flag**: `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` → `enabled."Image Resizer"` (runner-owned; **read-only for verification** — flip enable/disable via the Settings-UI toggle).
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\Image Resizer\Logs\…`
**Exes**: GUI = `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.ImageResizer.exe`; **CLI = `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.ImageResizerCLI.exe`**.
**Context menu**: Win11 packaged `IExplorerCommand` (sparse pkg `ImageResizerContextMenuPackage.msix`, dllmain.cpp) + legacy classic `ImageResizerExt.dll` (`dll/ContextMenuHandler.cpp`). **Shipped caption = "Resize with Image Resizer"** (`IDS_IMAGERESIZER_CONTEXT_MENU_ENTRY`.
**No global hotkey / no Named Event / no DSC for the engine** — entry is the Explorer menu (or direct exe launch).

**Context-menu routing (Image Resizer-specific):** appears **only on a selected image file** — NOT on
the folder-background menu, and NOT on non-image files. Select an image first (`Select-PtExplorerFiles`,
Shell COM) then open the file menu with `Open-PtExplorerContextMenu -FileName <img>` (see
`references/explorer-context-menu-flow.md`). Verified caption **`Resize with Image Resizer`**.

## The back-door that makes this module ~fully drivable (no Explorer needed)

### `PowerToys.ImageResizerCLI.exe` — the deterministic engine (PREFER for all resize-behavior items)
Shares the exact `ResizeBatch.FromCliOptions` → `ResizeBatch.ProcessAsync` → `ResizeOperation.ExecuteAsync` engine as the GUI (`ui/Cli/ImageResizerCliExecutor.cs:76-108`, `App.xaml.cs:102`). Reads live `Image Resizer\settings.json` then applies CLI overrides (`CliSettingsApplier.cs`).
```
--width/-w  --height/-h  --unit/-u {Centimeter|Inch|Percent|Pixel}  --fit/-f {Fill|Fit|Stretch}
--size <presetIndex>  --shrink-only  --replace/-r  --ignore-orientation  --remove-metadata
--quality/-q  --keep-date-modified  --filename/-n "<%1..%6>"  --destination/-d <dir>
--show-config  --help   <files…>     (also accepts \\.\pipe\<name> and stdin file list)
```
`--show-config` dumps the effective settings (great pre/post check). `-d <dir>` keeps outputs isolated. Assert output dimensions with `[System.Drawing.Image]::FromFile(p)`.
**Caveat**: `--ignore-orientation`/`--shrink-only`/`--replace`/`--keep-date-modified`/`--remove-metadata` are *flags* — they can only set the value **true**; to test the **false** case, temporarily edit `settings.json` (back up + restore).

### Direct GUI launch — for the two UI-only items (gif warning, size-list populated)
`Start-Process PowerToys.ImageResizer.exe "<file>"` opens the window pre-loaded (argv/stdin via `ResizeBatch.FromCommandLine`). Behaviorally identical to the context-menu launch (`dllmain.cpp:219-245` just writes a pipe + launches the same exe). Then drive with `winapp ui`:
- Size selector: `SizeComboBox` → `winapp ui invoke SizeComboBox -w <hwnd>` to expand, then `inspect` shows `itm-<name>-XXXX` ListItems.
- Gif warning: `Message Text "Gif files with animations may not be correctly resized."` InfoBar, bound to `ViewModel.HasGifFiles` (set when any file ends `.gif`).

## Engine facts (verified from source — cite these for the resize items)
- `ResizeFit`: **Fill=0, Fit=1, Stretch=2** (`ResizeFit.cs`). Fit=`min(scaleX,scaleY)`; Fill=`max`+centered-crop; Stretch=independent (`ResizeOperation.cs:449-498`).
- `ResizeUnit`: **Centimeter=0, Inch=1, Percent=2, Pixel=3** (`ResizeUnit.cs`). Inch=`v*dpi`; cm=`v*dpi/2.54`; Percent=`v/100*orig`; Pixel=`v` (`ResizeSize.cs:109-123`). **Outputs depend on image DPI** — read actual DPI and compute expectations from it (a 120-DPI fixture gives 10cm→472px, 4in→480px).
- Filename `%1..%6` → original-name, size-name, selected-W, selected-H, **output**-W, **output**-H (`Settings.cs:229-239`, `ResizeOperation.cs:593-601`).
- ShrinkOnly: if target scale>1, returns `noTransformNeeded` (file copied unchanged) (`ResizeOperation.cs:462-475`).
- KeepDateModified: `SetLastWriteTimeUtc(out, GetLastWriteTimeUtc(src))` (`ResizeOperation.cs:146-149`).
- Replace: `File.Replace(out, src, backup)` then recycle backup — no copy left (`ResizeOperation.cs:151-156`).
- IgnoreOrientation swap: gated by `IgnoreOrientation && !HasAuto && Unit != Percent` (`ResizeOperation.cs:419-444`).

## Recipes

These are interaction recipes, not routine runs. Use the
[targeted checks](image-resizer-targeted-checks.md) for the original criteria.
The [release checklist](../release-checklist/image-resizer.md) has one smoke.

| ID | Scenario | UI control or entry path | Optional headless drive | Observe |
|---|---|---|---|---|
| L309 | Hide disabled command | Image Resizer Settings enable switch; open the Explorer file menu | None for rendering | Command absent and sibling entries still present; observe modern and classic separately |
| L310 | Launch enabled command | Image Resizer Settings enable switch; open the Explorer file menu and invoke **Resize with Image Resizer** | None for Explorer delivery | Entry and icon on the tested surface, then correct window and selection |
| L311 | Remove and add presets | Image sizes: preset menu **Delete**, **Add size**, then `SizeComboBox` | Save/read module settings for data only | Removed preset absent and new preset present in the real selector |
| L312 | Resize a single image | Select one image; `SizeComboBox` → **Small**; **Resize** | CLI `--size` | Exact copy name and decoded dimensions; source unchanged |
| L313 | Resize a batch | Multi-select in Explorer; `SizeComboBox` → **Small**; **Resize** | CLI `--size` with all files | One output per input, correct decoded dimensions |
| L314 | Warn on GIF input | Open the resizer on a `.gif` | None for the visible warning | GIF InfoBar visible, correct warning text |
| L316 | Fill | Custom size, **Fill**, width and height | CLI `--width --height --fit Fill` | Exact target pixels with centered crop, not distortion or padding |
| L317 | Fit | Custom size, **Fit**, width and height | CLI `--width --height --fit Fit` | Full source retained, aspect ratio preserved within target |
| L318 | Stretch | Custom size, **Stretch**, width and height | CLI `--width --height --fit Stretch` | Exact target pixels from independent axis scaling |
| L320 | Centimeters | Custom size → **Centimeters** | CLI `--unit Centimeter` | Decoded dimensions use the actual fixture DPI |
| L321 | Inches | Custom size → **Inches** | CLI `--unit Inch` | Decoded dimensions use the actual fixture DPI |
| L322 | Percent | Custom size → **Percent** | CLI `--unit Percent` | Dimensions scale from original pixels, regardless of DPI |
| L323 | Pixels | Custom size → **Pixels** | CLI `--unit Pixel` | Decoded dimensions use the literal target for Stretch |
| L325 | Filename tokens | Image Resizer Settings → **Filename format**; resize with a named preset | CLI `--filename` | Actual file name contains all six expected substitutions |
| L326 | Preserve modified time | Image Resizer Settings → **Use original date modified** | CLI `--keep-date-modified`; use a false baseline for the control | Compare the output timestamp to the source and unchecked control |
| L327 | Shrink only | Resize dialog → **Make pictures smaller but not larger** | CLI `--shrink-only` | Small source does not grow; larger control still shrinks |
| L328 | Replace original | Resize dialog → **Overwrite files** | CLI `--replace` | Original path has resized bytes and no copy remains |
| L329 | Match target orientation | Resize dialog → **Ignore the orientation of pictures** | CLI `--ignore-orientation`; use a false baseline for the control | Portrait target is unswapped when unchecked and swapped when checked |

## Common BLOCKED traps (avoid)
- **Don't mark the resize-behavior items BLOCKED for "needs a real right-click".** The CLI can prove engine outcomes; use L310 for Explorer launch and selection delivery.
- **PowerShell `ConvertTo-Json` writes computed numbers as doubles (`"Id": 3.0`)** → `System.Text.Json` rejects `imageresizer_sizes` and the app silently falls back to the 4 built-in default presets (Small/Medium/Large/Phone). Cast IDs to `[int]` when preparing a data-only fixture. L311 uses the real Settings UI.
- **cm/inch outputs depend on the fixture's DPI, not 96.** System.Drawing saves at the session display DPI (here 120). Compute expectations from the actual DPI.
- **Idle auto-lock = BLK-ENV for L309 and L310** (synthetic right-click needs foreground). See [environment setup](../environment-setup.md).
- Don't expect `Shell.Application.Verbs()` to list the entry — Win11 packaged command (`CoCreate` → `REGDB_E_CLASSNOTREGISTERED`). Kill by `-Id <pid>` not name. Restore by re-toggling **on** via `Set-PtModuleEnabledViaSettingsUI -PageTag ImageResizer -Enabled $true`; revert any `settings.json`/`sizes.json` edits and close the Settings window.

## Fixture files needed
None pre-canned. Generate with `System.Drawing`: a landscape (e.g. 1200×800) and portrait (800×1200) JPEG, a small (100×100) PNG, a square (400×400) PNG, a `.gif` (single frame is fine — the warning is extension-based), and 3 identical images for the multi-file batch.

## Source citations
- `ui/Cli/ImageResizerCliExecutor.cs`, `ui/Models/CliOptions.cs`, `ui/Cli/CliSettingsApplier.cs`, `ui/Cli/Commands/ImageResizerRootCommand.cs` — CLI surface + engine reuse.
- `ui/Models/ResizeOperation.cs:419-501,572-617,146-156` — dimension math, filename, keep-date, replace.
- `ui/Models/ResizeSize.cs:78-124`, `ResizeFit.cs`, `ResizeUnit.cs` — unit/fit math + enum order.
- `ui/Properties/Settings.cs:65,105-111,229-239,431-552` — paths, defaults, JSON property names, FileNameFormat.
- `ImageResizerContextMenu/dllmain.cpp:49,79-133,219-245,284` — modern menu title, enable+image gate, launch, caption.
- `dll/ContextMenuHandler.cpp:21,46-48,70-71,383-385` — classic menu caption + enable gate.
- `ui/ViewModels/InputViewModel.cs:76,143`, `ImageResizerXAML/Views/InputPage.xaml:293-299`, `Strings/en-us/Resources.resw:148-149` — gif warning.
