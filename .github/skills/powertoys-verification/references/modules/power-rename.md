# PowerRename — module verification profile

**PT module**: `PowerRename` (bulk-rename UI launched via Explorer context menu on selected files/folders)
**Source**: `<PT-repo>\src\modules\PowerRename\` (PT repo)
**Module-owned files**: `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\power-rename-settings.json`, `power-rename-last-run-data.json`, `power-rename-ui-flags`, `search-mru.json`, `replace-mru.json`. The separate `settings.json` is the PowerToys Settings store.
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\Logs\v<ver>\log_<date>.log`
**Exe**: `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.PowerRename.exe`
**Activation**: Explorer right-click → "Rename with PowerRename" (Win11 Tier-1 menu; **no classic HKCR verb on Win11**); optional global hotkey if user-configured
**Last verified**: `0.100.2.0` (2026-07-08 — full 17-item run)

## Shared mechanics

For the context-menu machinery (the two openers, packaged-menu facts, BLK-ENV, honesty guard) see
**`references/explorer-context-menu-flow.md`** + **`scripts/pt-explorer-contextmenu.ps1`**. Don't
duplicate; cite by section.

**Context-menu routing (PowerRename-specific):**
- **Caption:** `Rename with PowerRename` (Win11 Tier-1). Launched exe: `PowerToys.PowerRename.exe`.
- **Which menu:** appears on **both** the selected-file menu **and** the folder-**background** menu.
  Prefer **`Open-PtExplorerContextMenu -FileName <f>`** (COM-select a real file → Shift+F10, coordinate-free
  and with a **verifiable** target) for present/absent/icon/extended-menu assertions. The folder-background
  opener (`Open-PtBackgroundContextMenu`) also works since PR registers there, but it depends on "focus in
  the file-list + nothing selected"; use it only if a test specifically asserts background-menu presence.
  Open **one menu per fresh Explorer window**, and let the menu **settle ~0.5s** before reading (the PR entry
  populates a beat after the base verbs).

For IExplorerCommand versus classic verb enumeration, see `scripts/pt-shell-verbs.ps1`.
Observe each actual Explorer menu surface separately; Shell.Application's
FolderItem.Verbs enumeration is not evidence that a rendered entry is absent.

## Entry-paths (try in order)

### 1. Direct CLI launch with file args — PREFERRED for UI-driven tests (verified 2026-06-10)
```powershell
$tmp = New-Item -ItemType Directory -Path "$env:TEMP\pr-fixture-$(Get-Random)"
1..3 | ForEach-Object { 'x' | Set-Content "$($tmp.FullName)\file$_.txt" }

# quote each path — Start-Process -ArgumentList joins args with spaces and does NOT auto-quote,
# so a path containing a space (e.g. "Hi World.txt") gets split into invalid args → empty file list.
$files = Get-ChildItem $tmp.FullName -File | ForEach-Object { '"{0}"' -f $_.FullName }
Start-Process "$env:LOCALAPPDATA\PowerToys\WinUI3Apps\PowerToys.PowerRename.exe" -ArgumentList $files

Start-Sleep -Milliseconds 1500
Force-PtForeground -AppId PowerToys.PowerRename   # bring PR to top — else it opens BEHIND the temp Explorer window (pitfall #13); needed for recordings + reliable screenshots
# main window HWND — skip transient PopupHost/tooltip windows (see references/winapp-ui-testing.md)
$pr = (winapp ui list-windows -a PowerToys.PowerRename --json 2>$null | ConvertFrom-Json |
       Where-Object { $_.title -ne 'PopupHost' } | Select-Object -First 1).hwnd
winapp ui inspect -w $pr --depth 5 -i 2>$null | Out-String | Select-String 'CheckBox "file\d\.txt"'
# Expect 3 hits (file1/2/3.txt, [on] by default)
```
Bypasses the context menu entirely; same code path inside the exe (it parses argv as the file list). **Use for every UI-driven option/regex/preview test** (Recipes 3–11 below).

### 2. Synthetic right-click + Invoke-PtContextMenuItem — for "menu entry present/absent" assertions (Recipes 1–2)
Use the openers from `references/explorer-context-menu-flow.md`. **Prefer selecting a real file** — it gives
a deterministic, verifiable target and opens **coordinate-free** (COM-select → Shift+F10). PowerRename also
appears on the folder background, so `Open-PtBackgroundContextMenu` is a valid alternative, but the file
opener is more robust. The menu-presence assertion is the ONE thing the CLI back-door cannot prove (it works
even if the entry is correctly hidden — the false-positive trap in that doc).

```powershell
. "$skill\scripts\pt-explorer-contextmenu.ps1"
# Disposable fixtures folder (same convention as Entry-path 1)
$fx = New-Item -ItemType Directory -Path "$env:TEMP\pr-fixture-$(Get-Random)"
'x' | Set-Content "$($fx.FullName)\a.txt"
# Open Explorer on it and grab its CabinetWClass HWND
$hwnd  = Open-PtExplorerWindow -Path $fx.FullName
$menu  = Open-PtExplorerContextMenu -ExplorerHwnd $hwnd -FileName 'a.txt'   # COM-select + Shift+F10 (coordinate-free)
Start-Sleep -Milliseconds 500                              # let the menu settle (PR populates after base verbs)
$items = Get-PtContextMenuItems -MenuHwnd $menu             # returns MenuItem name strings
$has   = $items | Where-Object { $_ -match 'Rename with PowerRename' }
# assert $has -> entry present
```

### 3. Shell COM verb enumeration (not a substitute for Explorer menus)
```powershell
Invoke-PtShellVerb -Path "$($fx.FullName)\a.txt" -NamePattern 'PowerRename'  # -> False (reuses $fx from Entry-path 2)
```
Do not use a missing FolderItem.Verbs entry to infer a missing modern or
classic context-menu entry. Use the actual menu opener and verify that surface.

## Recipes - human scenario to controls and UIA tree

This is an on-demand cheat sheet, **not an execution checklist**. The
[release checklist](../release-checklist/power-rename.md) or PR requirement
selects scenarios and expected outcomes. Keep these instructions even when
backend tests replace repeated live assertions; do not run every recipe.
Resolve current AutomationIds/names inside the owned PID/HWND, not cached slugs.

| # | Human scenario | Controls / interaction path |
|---|---|---|
| 1 | Enable PowerRename and launch on selected files | Settings `FileManagementNavItem` -> `PowerRenameNavItem` -> nested switch in `PowerRenameToggleEnable`; then owned Explorer selection -> real `Rename with PowerRename` entry. The menu pipe/selection path is not proved by direct CLI launch. |
| 2 | Change menu placement or hide its icon | In Settings, `PowerRenameToggleContextMenu` owns the placement ComboBox. Expand the surrounding SettingsExpander, not the ComboBox, to reveal **Hide icon in context menu**. Its checked state is the inverse of `ShowIcon`. Observe modern/classic/extended surfaces separately. |
| 3 | Search/replace with regex, match-all or case-sensitive matching | Owned PowerRename window -> Edit `textBox_search` / `textBox_replace`; CheckBoxes `checkBox_regex`, `checkBox_matchAll`, `checkBox_case`. Read preview and `RenamedCount` after the change. These controls are not the autocomplete/restore settings. |
| 4 | Case conversion — lowercase / UPPERCASE / Title Case / Capitalize (mutually exclusive) | `toggleButton_lowerCase`, `toggleButton_upperCase`, `toggleButton_titleCase`, `toggleButton_capitalize` (single-select) |
| 5 | Which item types get renamed — include/exclude Files, Folders, Subfolders | `toggleButton_includeFiles`, `toggleButton_includeFolders`, `toggleButton_includeSubfolders` |
| 6 | Apply to whole name, filename only or extension only | Expand `comboBox_renameParts` -> `RenamePartsFilenameAndExtension`, `RenamePartsFilenameOnly` or `RenamePartsExtensionOnly`. Resolve the owning process's `Microsoft.UI.Content.PopupWindowSiteBridge` HWND and select within it: process-wide UIA can expose the same item twice through the main window and popup. |
| 7 | Enumerate items — inserts an incrementing counter | `toggleButton_enumItems`; Replace accepts `${start=,increment=,padding=}`. **Prerequisite: a matching Search** — enumeration only substitutes on matched rows (empty Search → no rename, Apply disabled); use `.*` with regex on to rewrite the whole name. |
| 8 | Expand file date/time tokens from a chosen timestamp | Set matching search and replacement tokens `$DD`, `$MMMM`, `$YYYY`, `$hh`, `$mm`, `$ss`, `$fff`; expand `comboBox_fileTimeParts`. Its `ComboBoxItem` names are **Creation Time**, **Modification Time**, **Access Time**, in indices0/1/2. Read renamed preview, not just selected text. Use owned distinct timestamps; never change the host clock/locale. |
| 9 | Use Boost-only regex syntax | Settings card `PowerRenameToggleUseBoostLib` -> its nested ToggleSwitch. The module reads `UseBoostLib` at launch, so close/relaunch before testing. Keep regex enabled in the main window. Standard is C++ std::regex, not .NET regex. |
| 10 | Exclude one file while renaming the others | `listView_ExplorerItems` -> target file-name CheckBox; row AutomationIds are numeric, so resolve by current file identity. Keep both included and excluded files matching through Apply; verify disk names afterwards. |
| 11 | Filter rows or select/deselect the whole list | `FilterButton` -> popup `button_showAll` / `button_showRenamed`; `checkBox_selectAll` is the header checkbox. Original/Renamed TextBlocks are labels, not clickable sort/filter commands. |
| 12 | Enable autocomplete and inspect matching suggestions | Settings `PowerRenameToggleAutoComplete` -> nested ToggleSwitch; optional `PowerRenameToggleMaxDispListNum` -> NumberBox. Relaunch with owned history, focus the Search Edit and type a prefix as actual user input; inspect popup/List items. `SearchMRU()` backing-vector membership is not popup filtering. |
| 13 | Restore previous texts/flags on the next launch | Settings `PowerRenameToggleRestoreFlagsOnLaunch` -> nested ToggleSwitch; Apply owned inputs, close and reopen on a fresh file. Read `textBox_search`, `textBox_replace` and option states. Saved texts live in `power-rename-last-run-data.json`; flags in `power-rename-ui-flags`. |
| 14 | Apply and keep the window, or Apply and close | Main `button_rename` is a SplitButton: invoke its main action for Apply. Expand its secondary menu and resolve the current **Apply and close** item for the close variant. Verify actual disk changes; do not infer completion from preview. |
| 15 | Abandon edits without renaming/saving terms | Close only the owned PowerRename window without Apply. Observe unchanged file names and saved search/replace separately; window geometry may still persist. |
| 16 | Use EXIF or XMP replacement snippets | `comboBox_metadataSource` chooses EXIF/XMP; replacement help exposes snippets. Resolve the current flyout item by displayed token and verify it appends to `textBox_replace`. Token acquisition depends on the selected file/codec, not merely snippet presence. |
| 17 | Rename using captured text, or insert a literal dollar/back-reference string | Enable `checkBox_regex`, enter a capture such as `(.*).png` in `textBox_search` and `foo_$1.png` in `textBox_replace`, then read the renamed preview. With regex off, replacement `$1` is literal: use a literal search stem rather than leaving the capture expression as the search. These use the same Edit/checkbox/Apply controls; the backend suites own the capture/escaping permutations. |

Settings switches repeat the `ToggleSwitch` resource identity: scope to the
named card/expander above, then resolve the nested control. Their XAML card
names are lookup anchors, not a promise of globally unique switch IDs.

Expected outcomes come from the requirement under test, not the control
recipe. For existing behavior, use the literal fixtures/assertions in
[planning tests](../../../../../src/modules/powerrename/unittests/PowerRenamePlanningTests.cpp)
(`ScopeCaseAndNoMatchTuples`, `AdvancedEnumerationPreviewRetainsIndexAcrossNoMatch`,
`IncludeCombinationsClearStaleCandidatesWithoutConsumingIndex`),
[shared regex tests](../../../../../src/modules/powerrename/unittests/CommonRegExTests.h)
(capture/literal-dollar, first/all, case-sensitive and supplied-time tokens),
[case/metadata tests](../../../../../src/modules/powerrename/unittests/PowerRenameMetadataAndCaseTests.cpp),
and [Settings tests](../../../../../src/settings-ui/Settings.UI.UnitTests/ViewModelTests/PowerRename.cs).
These are durable oracle pointers, not more mandatory desktop checks.
For a changed/new scenario, use that PR's explicit expected result; do not
infer it from the observed output. The release checklist retains the
unresolved original title-identity expectation separately.

> **Read-out notes** — where/how to read each outcome (the expected value comes from the requirement or assertion sources above):
> - **Preview Renamed column** (rows 3–10): the Renamed value is the row's **last** `lbl-…` Text — `winapp ui inspect <itm-row> -w $hwnd --depth 4` (no `-i`; the first `lbl-…` is the Original). Or `winapp ui get-property <chkId> --property HelpText` with the **resolved** CheckBox id (e.g. `chk-0-2806` from `winapp ui search '<orig-name>' -w $hwnd --json`) — not the numeric Name (`0`) nor the `itm-…` id (both return `null`). Src: `ExplorerItem.xaml` `AutomationProperties.HelpText`→Renamed.
> - **Preview must be populated first** (rows 7–11): after setting Search/Replace, wait ~500 ms for the regex engine before reading rows or invoking row/filter controls.
> - **Menu presence** (rows 1–2): read the synthetic menu with `Get-PtContextMenuItems` (see `references/explorer-context-menu-flow.md`). Locked desktop → `BLK-ENV`.
> - **Icon, per menu** (row 2): modern tier-1 → the PR `MenuItem` gains/loses a UIA child `Image` (via `inspect`); legacy/extended `#32768` → the icon is a Win32 `MIIM_BITMAP` **invisible to UIA**, so pixel-check the row's icon gutter in a **screenshot** (not OCR). Src `PowerRenameContextMenu/dllmain.cpp GetIcon` (modern), `PowerRenameExt.cpp` `MIIM_BITMAP` (legacy).
> - **Placement** (row 2): "Extended only" → PR **absent from tier-1**, **present under a genuine Shift+right-click** (`CMF_EXTENDEDVERBS`) — NOT the non-Shift "Show more options" (`#32768`) menu.
> - **Enumerate behavior** (row 7): the counter advances **only for rows the Search matched** (`enumIndex++` on replacement; empty Search returns early — `PowerRenameRegEx.cpp`); non-matching rows don't consume an index. Formula: `start + index*increment` (0-based), zero-padded to `padding` digits (`lib/Enumerating.h`).

> **Mapping process**: read the selected requirement and its expected outcome → find its capability row → drive the named control (discovering control IDs at runtime where the row says so) → read the outcome via the Read-out notes → assert against that requirement's expected value. No row matches ⇒ a NEW capability: drive it ad-hoc, then add a row (capability + control only).



## Fixture files needed

In a workspace `fixtures/` folder:
- `a.txt`, `b.txt`, `c.txt` — multi-select
- `IMG_001.png`, `IMG_002.png`, `IMG_003.png` — regex capture
- subfolder `subdir/` with 2 inner files — folder/subfolder exclusion
- `Foo_A_A_A.txt` — match-all
- `MIXED.txt` — case-sensitive

Always copy fixtures to a disposable temp folder before running actual rename operations.

## BLOCKED traps

- **TWO settings files — PR reads `power-rename-settings.json`, NOT `settings.json`** (verified 2026-06-10). `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\` holds both: (1) `settings.json` = PT-store, keys `bool_mru_enabled`/`bool_persist_input`/`bool_show_icon_on_menu`/`bool_show_extended_menu`/`bool_use_boost_lib`/`int_max_mru_size` (what `Get-PtModuleSettings` + the Settings UI bind to); (2) `power-rename-settings.json` = the module's own store, keys `ShowIcon`/`ExtendedContextMenuOnly`/`PersistState`/`MRUEnabled`/`MaxMRUSize`/`UseBoostLib` — **this is the file the PR UI exe and the context-menu COM handlers actually read at launch** (`lib/Settings.cpp` `CSettings::Load→ParseJson`). The runner (`dll/dllmain.cpp`, settings-changed handler) syncs PT-store→module-store only on a Settings-UI *change event*; the PT-store file can sit stale for days. **To drive ShowIcon / ExtendedContextMenuOnly / MRUEnabled / PersistState / UseBoostLib deterministically, edit `power-rename-settings.json` directly, then restore.** The **context-menu** settings (ShowIcon, ExtendedContextMenuOnly) are re-read **per menu build** - no Explorer restart, just re-open the menu; the **PR UI-exe** settings (MRUEnabled, PersistState, UseBoostLib) are read at launch, so relaunch `PowerToys.PowerRename.exe`. Map (settings.json key → user-facing control): ShowIcon→"Hide icon in context menu" checkbox (**inverted**; inside the *Show PowerRename in* expander), ExtendedContextMenuOnly→"Show PowerRename in" dropdown ("Extended context menu only"), MRUEnabled→autocomplete, PersistState→"Show values from last use", UseBoostLib→"Use Boost library". MRU values live in `search-mru.json`/`replace-mru.json`; last-used (persist) in `power-rename-last-run-data.json`.
- **Opening the extended / legacy menus** — the classic `#32768` ("Show more options") menu IS winapp-enumerable (`Open-PtShowMoreOptionsMenu` → `Get-PtContextMenuItems`; see `references/explorer-context-menu-flow.md` → "Reading the legacy menu"), **but it does not pass `CMF_EXTENDEDVERBS`**, so it is the **wrong observer for "extended-only"** (PR is correctly absent there). To see the extended entry, open a **genuine Shift+right-click** menu: `Open-PtShiftRightClickMenu -ExplorerHwnd <h> -FileName <f>` (Shift held around an element-resolved right-click on the COM-selected file → `FindWindow('#32768')`), then `Get-PtContextMenuItems`. *(What to assert lives in Read-out → Placement.)* Src: `PowerRenameContextMenu/dllmain.cpp` `GetState` returns `ECS_HIDDEN` (hides it from Tier-1); `PowerRenameExt.cpp` `QueryContextMenu` returns `E_FAIL` unless `CMF_EXTENDEDVERBS`.
- **PR registers on the directory *background* menu too**, but menu targeting (prefer selecting a real file over the background menu; one menu per fresh window; settle ~0.5s) is already covered once in "Context-menu routing" + Entry-path 2 above — don't re-derive it here.
- **Text changes and identity:** the current main Edit AutomationIds are `textBox_search` and `textBox_replace`; resolve the Edit, not its AutoSuggestBox wrapper or a stale `txt-...` slug. Assert the typed value and await preview/count readiness. Setting identical text need not raise another change event. A real suggestions popup can require actual user input rather than programmatic set-value.
- **Disk mutation is real** — run renames against `$env:TEMP\pr-test-<random>`, not real fixtures.
- **Foreground + window hygiene (pitfall #13):** the PR window (and Settings) can open **behind** the temp Explorer window you opened for the context-menu test, so a recording/screenshot shows the wrong window. **(a)** After `Start-Process …PowerToys.PowerRename.exe` (or opening Settings), call `Force-PtForeground -AppId PowerToys.PowerRename` (or `-AppId PowerToys.Settings`) before observing. **(b)** Since each menu test opens a **fresh** Explorer window, close them **per item** so they don't stack in the foreground: `(New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationURL -match 'pr-fixture|pr-enum' } | ForEach-Object { $_.Quit() }` (match your disposable-fixture folder name so you never close the user's Explorer windows).
- **COM cache staleness** when re-checking verbs after enable/disable — call `Reset-PtShellComCache` from `scripts/pt-shell-verbs.ps1`.
- **Don't** substitute `Invoke-PtShellVerb 'PowerRename'` for observing Explorer menus. Use the actual menu helper; direct CLI proves only the downstream window flow.
- **Don't skip the synthetic-menu test for menu-presence** — the CLI back-door false-PASSes when the entry is correctly hidden (see `references/explorer-context-menu-flow.md`).

## Source citations

- `src\modules\powerrename\PowerRenameUILib\PowerRenameXAML\MainWindow.xaml` — main controls, scope/date/metadata choices and filter flyout.
- `src\modules\powerrename\PowerRenameUILib\PowerRenameXAML\ExplorerItem.xaml` — row checkbox and renamed-name HelpText.
- `src\settings-ui\Settings.UI\SettingsXAML\Views\PowerRenamePage.xaml` — Settings card/expander anchors and nested switches.
- `src\modules\powerrename\lib\Settings.cpp` and `LastRunSettings.cpp` — module-owned settings/text/flags persistence.
- `src\modules\powerrename\PowerRename.UITests\` — executable interaction and cleanup examples for the retained live boundaries.
