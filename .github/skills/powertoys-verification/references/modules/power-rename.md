# PowerRename — module verification profile

## Module facts

**PT module**: `PowerRename` (bulk-rename UI launched via Explorer context menu on selected files/folders)
**Source**: `<PT-repo>\src\modules\PowerRename\` (PT repo)
**Settings file**: `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\settings.json`
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\Logs\v<ver>\log_<date>.log`
**Exe**: `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.PowerRename.exe`
**Activation**: Explorer right-click → "Rename with PowerRename" (Win11 Tier-1 menu; **no classic HKCR verb on Win11**); optional global hotkey if user-configured
**Last verified**: `0.100.2.0` (2026-07-08 — full 17-item run)

## Entry paths

### Shared menu mechanics

For the context-menu machinery (the two openers, packaged-menu facts, BLK-ENV, honesty guard) see
**`references/guides/explorer-context-menu-flow.md`** + **`scripts/pt-explorer.ps1`**. Don't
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

For the Win11 IExplorerCommand vs classic HKCR distinction, see the classic shell-verbs section of `scripts/pt-explorer.ps1` — PR is **modern-menu-only on Win11**, so classic-verb enumeration via Shell.Application **will not find it**.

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
# main window HWND — skip transient PopupHost/tooltip windows (see references/guides/winapp-ui-testing.md)
$pr = (winapp ui list-windows -a PowerToys.PowerRename --json 2>$null | ConvertFrom-Json |
       Where-Object { $_.title -ne 'PopupHost' } | Select-Object -First 1).hwnd
winapp ui inspect -w $pr --depth 5 -i 2>$null | Out-String | Select-String 'CheckBox "file\d\.txt"'
# Expect 3 hits (file1/2/3.txt, [on] by default)
```
Bypasses the context menu entirely; same code path inside the exe (it parses argv as the file list). Use for option/regex/preview tests that do not assert Explorer launch wiring.

### 2. Synthetic right-click + Invoke-PtContextMenuItem — for menu presence, placement and launch assertions
Use the openers from `references/guides/explorer-context-menu-flow.md`. **Prefer selecting a real file** — it gives
a deterministic, verifiable target and opens **coordinate-free** (COM-select → Shift+F10). PowerRename also
appears on the folder background, so `Open-PtBackgroundContextMenu` is a valid alternative, but the file
opener is more robust. The menu-presence assertion is the ONE thing the CLI back-door cannot prove (it works
even if the entry is correctly hidden — the false-positive trap in that doc).

```powershell
. "$skill\scripts\pt-explorer.ps1"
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

### 3. Shell COM classic verb (does NOT work on Win11 stock install)
```powershell
Invoke-PtShellVerb -Path "$($fx.FullName)\a.txt" -NamePattern 'PowerRename'  # -> False (reuses $fx from Entry-path 2)
```
Returns False on Win11 because PT registers PR only via IExplorerCommand, not as a classic HKCR shell verb. **Use only for negative checks** (and prefer the synthetic-menu enumeration above, which observes the actual Tier-1 menu).

## UI state-transition map

Source-derived routes for one owned PowerRename window. **Closed** means that window
is absent, not that the module is disabled. **Settings page** is a separate window/page
which can coexist with **Main window**; returning to it does not relaunch PowerRename.
Select the row matching the observed surface. Confirm destination landmarks before
continuing; these are not a fixed test sequence or proof of a successful disk rename.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Closed | Launch with owned file arguments or invoke the required Explorer entry | Main window | Exact PowerRename HWND with search/replacement inputs and the preview list; not `PopupHost`. |
| Main window | Change search, replacement or options; preview computation settles | Main window | Same HWND and preview controls remain available; output names are checked separately. |
| Main window | Open Filter | Filter flyout | Current window-owned popup exposes Show all / Only show renamed choices. |
| Main window | Invoke Apply; `OnRenameCompleted(false)` returns control | Main window | Same main window remains and refreshes its preview; no close request from this branch. |
| Main window | Open the Apply split-button menu | Apply flyout | Owned popup exposes Apply and close. |
| Main window | Open Settings | Settings page | PowerToys Settings shows PowerRename; the original main window remains separate. |
| Main window | Close through the normal window action | Closed | The original HWND is no longer present. |
| Filter flyout | Select a filter choice | Main window | Filter popup dismissed; same main window/list available. |
| Filter flyout | Dismiss without choosing | Main window | Filter popup absent; same main window/list available. |
| Apply flyout | Select Apply and close; `OnRenameCompleted(true)` requests close | Closed | Original PowerRename HWND disappears after completion. |
| Apply flyout | Dismiss without applying | Main window | Apply popup absent; same main window available. |
| Settings page | Return focus to the still-open owned PowerRename window | Main window | Original HWND, not a new instance; Settings may remain open. |

Source: `src\modules\PowerRename\PowerRenameUILib\PowerRenameXAML\MainWindow.xaml`
(`FilterButton`, `button_rename` flyouts), and `MainWindow.xaml.cpp`
(`ShowAll`, `ShowRenamed`, `Rename`, `OnRenameCompleted`, `OpenSettingsApp`, `OnClosed`).
The map describes completion branches, not an assumed instantaneous transition. If a
dialog/error or pending operation interrupts the route, retain it rather than forcing
the destination. Use the locator index for control mechanics and the observation section
for preview/file assertions.

## Control locator and interaction index

Identify the control by its English label/purpose, then inspect the exact Settings,
PowerRename or Explorer-menu HWND with `Invoke-PtWinApp`. English labels are examples;
match the current localized Name, type, parent and supported pattern. Named XAML controls
below are locator candidates to confirm in the live tree, not guarantees on every build.
Settings card names are source anchors, not necessarily exposed AutomationIds; `x:Uid`
is a resource key. `>` means scoped search, not executable CSS or a required direct child.
Re-resolve dynamic `txt-…`, `btn-…`, `itm-…` and `chk-…` identifiers after launch or UI changes.

**Settings window.** Open the PowerRename page, preserve original values, and expand/scroll
the relevant section into view. Enablement is a prerequisite for dependent controls, not a
named workflow state. Read toggle state first and change it only when needed.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| PowerRename - enable switch | PowerRename page > enable card (source anchor `PowerRenameToggleEnable`) > toggle with the current accessible Name. | Use `Set-PtModuleEnabledViaSettingsUI -PageTag PowerRename -EnabledKey PowerRename -Enabled <bool>`; observe the real menu separately and restore the original value. |
| Show PowerRename in / Hide icon in context menu | Shell integration > `PowerRenameToggleContextMenu` expander > ComboBox for placement; expanded section > localized Hide icon CheckBox. | Select placement or toggle the icon option as required. Checked means hide (`ShowIcon` is inverted). Reopen the appropriate menu; no Explorer restart. |
| Enable auto-complete / Show recently used strings | Autocomplete section > toggles under `PowerRenameToggleAutoComplete` and `PowerRenameToggleRestoreFlagsOnLaunch`, respectively. | Read/toggle the relevant preference, then reopen an owned PowerRename instance for launch-time behavior. Earlier builds may label the latter Show values from last use. |
| Use Boost library | Behavior section > `PowerRenameToggleUseBoostLib` card > its toggle. | Toggle through Settings, then relaunch the test-owned PowerRename instance to exercise that regex engine. |

**PowerRename window.** Load only disposable files through the required entry route.
Resolve controls in the main window, not a tooltip or `PopupHost`. Search/replace and
option edits recompute the preview; file mutation happens only when applying the rename.
Keep a populated, settled preview before operating its row and filter controls.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Search for / Replace with | Main window > Edit fields with their respective current Names; source `textBox_search` / `textBox_replace`. Discover runtime IDs. | Set ValuePattern; edits recompute the preview. Replace supports `${start=,increment=,padding=}` and date/time tokens `$DD`, `$MMMM`, `$YYYY`, `$hh`, `$mm`, `$ss`, `$fff`. |
| Use regular expressions / Match all occurrences / Case sensitive | Main window > CheckBoxes `checkBox_regex`, `checkBox_matchAll`, `checkBox_case`, respectively. | Read/toggle only the requested option. Observe the settled preview; this does not commit a rename. |
| Case conversion - Lowercase / Uppercase / Title Case / Capitalize each word | Text formatting > toggle buttons `toggleButton_lowerCase`, `toggleButton_upperCase`, `toggleButton_titleCase`, `toggleButton_capitalize`, respectively. | Read/toggle the requested mode; conversion choices are mutually exclusive. |
| Include files / folders / subfolders | Apply-to region > toggle buttons `toggleButton_includeFiles`, `toggleButton_includeFolders`, `toggleButton_includeSubfolders`, respectively. | Read/toggle the requested inclusion scope; these are distinct from individual preview-row checkboxes. |
| Apply to - name and/or extension | Apply-to region > ComboBox `comboBox_renameParts`. | Expand and select the current item by Name: filename and extension, filename only, or extension only. Rediscover popup item IDs. |
| Enumeration features | Text formatting region > toggle button `toggleButton_enumItems`. | Toggle/read; enumeration requires a matching Search. Configure its counter through Replace with. |
| Preview row - include/exclude | `listView_ExplorerItems` > row matched to the original fixture name/path > that row's CheckBox. | Read and toggle only that row. Re-resolve after preview changes; never select by a cached row index. |
| Preview filter / Select all | Header > current Filter Button, then its flyout > `button_showAll` / `button_showRenamed`; header selection uses `checkBox_selectAll`. | Invoke Filter, then select the desired view; toggle Select all separately. `TxtBlock_Original` / `TxtBlock_Renamed` are non-interactive labels. |

## How to observe the results

- **Preview Renamed column:** the Renamed value is the row's **last** `lbl-…` Text; inspect
  the exact row with depth sufficient for both Original and Renamed (not interactive-only
  enumeration). Alternatively read `HelpText` from the resolved row CheckBox, not the
  numeric Name or `itm-…` container. Source: `ExplorerItem.xaml`, `AutomationProperties.HelpText`.
- **Preview timing:** edits run the regex engine asynchronously; the earlier run used about
  500 ms, but elapsed time alone is not proof the current preview has settled.
- **Unchanged names are intentionally blank:** `Renaming.cpp` clears `newNameToUse` when
  it equals the original. Retain the exact Original/Renamed pair and Apply state.
- **Menu presence:** read the actual menu with `Get-PtContextMenuItems`. A registry gate
  or successful CLI launch does not prove the entry rendered.
- **Icon:** the modern MenuItem exposes an `Image` child; extended `#32768` icons use
  `MIIM_BITMAP`, so capture the row's icon gutter rather than relying on UIA or OCR.
- **Placement:** extended-only uses a genuine Shift+right-click (`CMF_EXTENDEDVERBS`),
  not the non-Shift Show more options menu. Keep placement and icon observations separate.
- **Enumeration:** only matched rows consume an index (`PowerRenameRegEx.cpp`);
  `Enumerating.h` uses `start + index*increment`, padded to the requested width.
- **Persistence:** inspect `power-rename-settings.json`, `search-mru.json`,
  `replace-mru.json` and `power-rename-last-run-data.json` as applicable. Settings keys are
  data locations, not UI locators; preview options and Settings preferences are different surfaces.

Read the checklist, resolve its control and prerequisites, act, then compare independent
observations with the checklist's expectations. Keep newly discovered controls in run
artifacts; profile maintenance is a separate task.

## Troubleshooting

- **TWO settings files — PR reads `power-rename-settings.json`, NOT `settings.json`** (verified 2026-06-10). `%LOCALAPPDATA%\Microsoft\PowerToys\PowerRename\` holds both: (1) `settings.json` = PT-store, keys `bool_mru_enabled`/`bool_persist_input`/`bool_show_icon_on_menu`/`bool_show_extended_menu`/`bool_use_boost_lib`/`int_max_mru_size` (what `Get-PtModuleSettings` + the Settings UI bind to); (2) `power-rename-settings.json` = the module's own store, keys `ShowIcon`/`ExtendedContextMenuOnly`/`PersistState`/`MRUEnabled`/`MaxMRUSize`/`UseBoostLib` — **this is the file the PR UI exe and the context-menu COM handlers actually read at launch** (`lib/Settings.cpp` `CSettings::Load→ParseJson`). The runner (`dll/dllmain.cpp`, settings-changed handler) syncs PT-store→module-store only on a Settings-UI *change event*; the PT-store file can sit stale for days. **Drive Settings claims through the actual controls above; direct module-store edits are only for separately authorized configuration fixtures, not a substitute for Settings UI coverage.** The **context-menu** settings (ShowIcon, ExtendedContextMenuOnly) are re-read **per menu build** - no Explorer restart, just re-open the menu; the **PR UI-exe** settings (MRUEnabled, PersistState, UseBoostLib) are read at launch, so relaunch `PowerToys.PowerRename.exe`. Map (settings.json key → user-facing control): ShowIcon→"Hide icon in context menu" checkbox (**inverted**; inside the *Show PowerRename in* expander), ExtendedContextMenuOnly→"Show PowerRename in" dropdown ("Extended context menu only"), MRUEnabled→autocomplete, PersistState→"Show values from last use", UseBoostLib→"Use Boost library". MRU values live in `search-mru.json`/`replace-mru.json`; last-used (persist) in `power-rename-last-run-data.json`.
- **Opening the extended / legacy menus** — the classic `#32768` ("Show more options") menu IS winapp-enumerable (`Open-PtShowMoreOptionsMenu` → `Get-PtContextMenuItems`; see `references/guides/explorer-context-menu-flow.md` → "Reading the legacy menu"), **but it does not pass `CMF_EXTENDEDVERBS`**, so it is the **wrong observer for "extended-only"** (PR is correctly absent there). To see the extended entry, open a **genuine Shift+right-click** menu: `Open-PtShiftRightClickMenu -ExplorerHwnd <h> -FileName <f>` (Shift held around an element-resolved right-click on the COM-selected file → `FindWindow('#32768')`), then `Get-PtContextMenuItems`. *(See Placement under [How to observe the results](#how-to-observe-the-results).)* Src: `PowerRenameContextMenu/dllmain.cpp` `GetState` returns `ECS_HIDDEN` (hides it from Tier-1); `PowerRenameExt.cpp` `QueryContextMenu` returns `E_FAIL` unless `CMF_EXTENDEDVERBS`.
- **PR registers on the directory *background* menu too**, but menu targeting (prefer selecting a real file over the background menu; one menu per fresh window; settle ~0.5s) is already covered once in "Context-menu routing" + Entry-path 2 above — don't re-derive it here.
- **`set-value` on search/replace DOES fire the preview** (TextChanged works, unlike CmdPal) — Apply button enabling/disabling is a reliable match/no-match signal. The search/replace Edit AutomationIds are random per launch (`txt-textbox-XXXX`); discover them each launch by name (`Edit "Search for"` / `Edit "Replace with"`).
- **Disk mutation is real** — run renames against `$env:TEMP\pr-test-<random>`, not real fixtures.
- **Foreground + window hygiene (pitfall #13):** the PR window (and Settings) can open **behind** the temp Explorer window you opened for the context-menu test, so a recording/screenshot shows the wrong window. **(a)** After `Start-Process …PowerToys.PowerRename.exe` (or opening Settings), call `Force-PtForeground -AppId PowerToys.PowerRename` (or `-AppId PowerToys.Settings`) before observing. **(b)** Since each menu test opens a **fresh** Explorer window, close them **per item** so they don't stack in the foreground: `(New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationURL -match 'pr-fixture|pr-enum' } | ForEach-Object { $_.Quit() }` (match your disposable-fixture folder name so you never close the user's Explorer windows).
- **COM cache staleness** when re-checking verbs after enable/disable — call `Reset-PtShellComCache` from `scripts/pt-explorer.ps1`.
- **Don't** try `Invoke-PtShellVerb 'PowerRename'` — returns False on Win11 (no classic registration). Use synthetic menu via `Invoke-PtContextMenuItem` or direct-CLI.
- **Don't skip the synthetic-menu test for menu-presence** — the CLI back-door false-PASSes when the entry is correctly hidden (see `references/guides/explorer-context-menu-flow.md`).

## Fixtures and restoration

### Fixture files

In a workspace `fixtures/` folder:
- `a.txt`, `b.txt`, `c.txt` — multi-select
- `IMG_001.png`, `IMG_002.png`, `IMG_003.png` — regex capture
- subfolder `subdir/` with 2 inner files — folder/subfolder exclusion
- `Foo_A_A_A.txt` — match-all
- `MIXED.txt` — case-sensitive

Always copy fixtures to a disposable temp folder before running actual rename operations.

## References

- `src\settings-ui\Settings.UI\SettingsXAML\Views\PowerRenamePage.xaml` — Settings card scopes and the inverted hide-icon binding.
- `src\modules\PowerRename\PowerRenameUILib\PowerRenameXAML\MainWindow.xaml` and `ExplorerItem.xaml` — named controls, filter flyout, row scopes and Apply handler.
- `src\modules\PowerRename\PowerRenameUILib\Strings\en-us\Resources.resw` — English control labels; not runtime IDs.
- `src\modules\PowerRename\dllmain.cpp` — IExplorerCommand registration (no classic HKCR shadow on Win11).
- `src\modules\PowerRename\PowerRenameUILib\` — XAML for main PR window (toggle/checkbox AutomationIds).
- `src\modules\PowerRename\PowerRenameLib\Settings.cpp` — settings.json schema canonical property names.
