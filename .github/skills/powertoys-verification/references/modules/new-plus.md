# New+ — module verification profile

## Module facts

**PT module**: `NewPlus` (Explorer right-click → "New+" submenu that creates files/folders from a user templates folder)
**Source**: `<PT-repo>\src\modules\NewPlus\` (shell ext) + `<PT-repo>\src\settings-ui\Settings.UI\ViewModels\NewPlusViewModel.cs` (Settings UI)
**Module-owned settings file**: `%LOCALAPPDATA%\Microsoft\PowerToys\NewPlus\settings.json` — **folder is `NewPlus`, NOT `New`** (matches SKILL.md pitfall #12 table). Keys: `HideFileExtension`, `HideStartingDigits`, `TemplateLocation`, `ReplaceVariables`, `BuiltInNewHidePreference`.
**Templates folder (default)**: `%LOCALAPPDATA%\Microsoft\PowerToys\NewPlus\Templates` (per `TemplateLocation`)
**Default-templates source**: `%LOCALAPPDATA%\PowerToys\WinUI3Apps\Assets\NewPlus\Templates` (also `%ProgramFiles%\PowerToys\...` on machine installs)
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\NewPlus\NewPlus.ShellExtension\Logs\v<ver>\log_<date>.log`
**Packaged command**: sparse MSIX `Microsoft.PowerToys.NewPlusContextMenu`; modern command CLSID `{69824FC6-4660-4A09-9E7C-48DA63C6CC0F}`.
**Runtime/legacy command**: CLSID `{FF90D477-E32A-4BE8-8CC5-A502A97F5401}`; this is the HKCU registration reported by the Runner's registration log.
**Named Event**: none. **DSC**: n/a.

## Entry paths

> Read **`..\explorer-context-menu-flow.md` first** — New+ is a Win11 packaged-IExplorerCommand context-menu module; the menu can only be eyeballed via a real synthetic right-click on an **unlocked interactive desktop**. On a locked/RDP-minimized desktop (`Test-PtDesktopInteractive=False`) all "menu appears / template appears / hidden-caption" assertions are BLK-ENV / BLK-VISUAL-RENDER, not product FAILs.

### 1. Enable/disable + registration gate (menu presence/absence)
Drive enable/disable through the **Settings-UI toggle** (entry-path 2 / the shared helper) — it's the faithful user flow, runs the Settings→runner IPC path, and (uniquely for New+) triggers the enable-time `CopyTemplateExamples` that seeds the default templates. Observe the gate:
- Runtime/legacy CLSID registered ⇒ `Test-Path "HKCU:\Software\Classes\CLSID\{FF90D477-E32A-4BE8-8CC5-A502A97F5401}"` is `True` (enabled) / `False` (disabled).
- Log lines `New+ context menu registered` / `... unregistered` + `Runtime registration completed for CLSID ...`.
- Sparse package is **unregistered** when disabled and re-registered when enabled (`powertoys_module.cpp`: `disable()` calls `unregister_msix_package()`, `enable()` calls `register_msix_package()`) — New+ is an exception to SKILL.md pitfall #11; do not expect `Status Ok` while disabled.

Keep the two CLSIDs distinct: the HKCU probe corroborates runtime/legacy registration,
not activation of the modern packaged command. Read the installed package manifest when
checking its identity; only the actual modern menu proves that it rendered.

> The toggle needs an unlocked interactive desktop. If it's locked / RDP-minimized so the Settings UI can't be driven, mark the item `BLK-ENV` (`references/guides/environment-setup.md`).

### 2. Settings UI toggle via the shared helper — **required for template auto-copy**
Use `Set-PtModuleEnabledViaSettingsUI -PageTag NewPlus -EnabledKey NewPlus -Enabled <bool>` (`scripts/pt-explorer.ps1`; see `references/guides/explorer-context-menu-flow.md` → "Enabling / disabling the module"). It opens `--open-settings=NewPlus` and changes the toggle only when its state differs. Confirm the actual enable-card scope before using a legacy state-based helper. Manual equivalent — `winapp ui invoke <btn> -w <settingsHwnd>`:
- Resolve the enable toggle under the actual New+ enable card, not any control with the
  same on/off state. **The enable transition runs `CopyTemplateExamples`**
  (`NewPlusViewModel.IsEnabled` setter); observe seeding separately.
- Resolve Hide file extension and Hide leading digits through their respective Settings
  cards in the control index. Historical `btn-…` slugs carry per-session suffixes.

### 3. Synthetic right-click on the folder **BACKGROUND** (the menu-render observer) — needs unlocked desktop
New+ lives in the folder-background ("New") menu, **not** a file's context menu — so
`Open-PtExplorerContextMenu` (which right-clicks a *file item*) is the wrong entry. Use
**`Open-PtBackgroundContextMenu -ExplorerHwnd <h>`** (coordinate-free Shift+F10 with nothing selected;
validates it got the background menu), then expand the `New+` submenu with
**`Expand-PtModernSubmenu`** (the modern-menu sibling of `Open-PtShowMoreOptionsMenu`; both in
`scripts/pt-explorer.ps1`):
```powershell
$bg  = Open-PtBackgroundContextMenu -ExplorerHwnd $hwnd            # folder-background ("New") menu
$sub = Expand-PtModernSubmenu -MenuHwnd $bg -ItemName 'New+' `     # invokes New+, returns the child popup HWND
                              -ContainsItem 'Open templates'       # disambiguates parent vs child PopupWindowSiteBridge
Get-PtContextMenuItems -MenuHwnd $sub                              # templates are 1:1 with the Templates-folder entries
# Invoke-PtContextMenuItem -MenuHwnd $sub -ItemName '<template>'   # select a template (creates it in the current folder)
```
`Expand-PtModernSubmenu` reuses `Invoke-PtContextMenuItem` for the click and resolves the child
`PopupWindowSiteBridge` popup (preferring the one that contains `-ContainsItem`, else a newly-appeared
popup). Template items render with **caption transforms applied** (HideFileExtension strips `.txt`; HideStartingDigits strips `01. `). Selecting a template creates it in the current folder + enters rename mode. BLK-ENV only if `Test-PtDesktopInteractive` is False. **No Explorer restart needed** for setting A/B — the handler re-reads `NewPlus\settings.json` on each menu build.

## UI state-transition map

Source-derived shell/Settings routes, not a standalone New+ application window.
**Explorer view** is the owned destination folder with no active menu or inline edit;
**Settings page** is the New+ page in the separate Settings window. Those windows can
coexist. Template names and option values do not create additional states.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Explorer view | Open the folder-background menu with nothing selected | Background menu | Menu belongs to the exact owned Explorer window; background verbs, not selected-file verbs. |
| Background menu | Expand the available New+ entry | New+ submenu | Child popup associated with the parent menu; template entries and Open templates landmark. |
| Background menu | Dismiss the entire menu chain | Explorer view | Menu popups gone; destination folder view remains. |
| New+ submenu | Invoke an owned template (asynchronous copy/rename path) | Inline rename | Actual Edit / `UIRenameTextElement` for the new item in the owned destination; file existence alone is insufficient. |
| New+ submenu | Dismiss the entire menu chain without invoking a template | Explorer view | Popups gone; folder view available. |
| Inline rename | Confirm an accepted name with Enter | Explorer view | Inline editor gone; normal folder item presentation restored. |
| Inline rename | Cancel the name edit with Escape | Explorer view | Inline editor gone; cancelling rename is not deletion of the copied item. |
| Settings page | Invoke Templates location - Change | Folder picker | Owned Browse For Folder dialog with a folder tree and confirmation/cancel actions. |
| Folder picker | Confirm a nonempty selected path | Settings page | Picker dismissed; New+ Settings visible with its location field. |
| Folder picker | Cancel | Settings page | Picker absent; New+ Settings location card visible. |

Source: `src\modules\NewPlus\NewShellExtensionContextMenu\shell_context_sub_menu.cpp`
(submenu construction), `shell_context_sub_menu_item.cpp` (`Invoke`),
`new_utilities.h` (`copy_template`), and `template_item.cpp`
(`copy_object_to`, `rename_on_other_thread_workaround`);
`src\settings-ui\Settings.UI\ViewModels\NewPlusViewModel.cs`
(`PickNewTemplateFolder`, `PickFolderDialog`).
Inline rename is asynchronous and can fail to appear; record that missing transition,
do not force it with F2. Keep copy conflicts/errors and picker timeouts as observed
interruptions, not proof of reaching the next state. The map preserves normal shell
confirm/cancel semantics; content and filename expectations remain in the checklist.

## Control locator and interaction index

English labels/purposes identify the controls for a reader. Use `Invoke-PtWinApp` to
inspect the exact Settings/menu HWND and match the current localized Name, type, parent
and supported pattern. Settings card names are source anchors, not guaranteed UIA
AutomationIds; `x:Uid` is not a selector. `>` describes scope, not executable CSS.
Re-resolve generated `btn-…` identifiers and submenu HWNDs after each transition.

**Settings window.** Open New+ and preserve the original enablement, options, template
path and relevant folder contents. Dependent controls require the module to be enabled;
policy-disabled controls are not permission to bypass the UI. Read toggle state first.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| New+ - enable switch | New+ page > enable card (source anchor `NewPlusEnableToggle`) > toggle with its current header-derived Name. | Use `Set-PtModuleEnabledViaSettingsUI -PageTag NewPlus -EnabledKey NewPlus -Enabled <bool>`. Off-to-on can seed templates; preserve that side effect and restore the original value. |
| Hide file extension | Display options > `NewPlusHideFileExtensionToggle` card > its header-named toggle. | Read/toggle. The shell re-reads this preference on the next menu build; no Explorer restart. |
| Hide leading digits, spaces, and dots in template filenames | Display options > `NewPlusHideStartingDigitsToggle` card > its header-named toggle. | Read/toggle; reopen the submenu before inspecting captions. Created filenames require a separate observation. |

**Explorer background menu.** Use an owned destination folder with nothing selected.
Resolve the New+ child popup before finding a template; the selected-file menu is not
interchangeable with this route.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| New+ submenu | Fresh folder-background menu HWND > MenuItem with the actual New+ caption. | Use `Expand-PtModernSubmenu -MenuHwnd <h> -ItemName 'New+' -ContainsItem <localized Open templates caption>`; use the returned child HWND. |
| Template file / folder | Current New+ child popup > MenuItem matching the owned template's transformed caption. | Require a unique match, then use `Invoke-PtContextMenuItem`. This copies into the destination and asynchronously starts rename; don't press F2 to simulate that transition. |

## How to observe the results

- **Enablement:** the runtime/legacy CLSID and registration log corroborate the gate.
  The sparse package registration also follows the enable/disable toggle (see Entry path 1). Registration signals alone do not prove modern-menu rendering.
  Observe the actual background menu separately for both enabled and disabled conditions.
- **Folder creation versus seeding:** menu construction calls `create_folder_if_not_exist`
  for a missing template root; the Settings enable path calls `CopyTemplateExamples` for
  an empty root. Record the folder state before and after the particular trigger, rather
  than treating them as one control or one interchangeable operation.
- **Template copy:** compare the child-menu entries with the owned template folder.
  After selection, inspect the destination file/tree and content, not just menu dismissal.
  Observe actual inline-rename UI separately as described below.
- **Hide file extension:** compare the menu caption and created file independently.
  `get_menu_title` strips the displayed extension; the created file retains it.
- **Hide leading digits:** `remove_starting_digits_from_filename` affects both the menu
  caption and created name; retain independent observations for each surface.
- **Settings:** read the module-owned `NewPlus\settings.json` for `HideFileExtension`,
  `HideStartingDigits` and `TemplateLocation`. These are persistence fields, not UI locators.
  For Scenario A, use the shipped controls to change them and restore the original values.

The checklist owns inputs and expected outcomes. Keep new observations in run artifacts;
do not automatically maintain the profile during verification.

## Troubleshooting
- **Default templates are only seeded by the Settings-UI enable transition** (`NewPlusViewModel.IsEnabled` → `CopyTemplateExamples`) — always drive enable via the UIA toggle for any template-auto-copy item.
- **Menu render is invisible without a real right-click** — packaged command is not `CoCreate`-able (`REGDB_E_CLASSNOTREGISTERED`) and not in classic `Shell.Application.Verbs()`. Locked desktop ⇒ BLK-ENV; do not substitute a CLI/back-door (there isn't one, and it'd be a false PASS).
- **No template-count observable** — `saved_number_of_templates` is an in-memory static (`new_utilities.cpp`), not registry/log.
- Don't edit `…\PowerToys\New\settings.json` — wrong path; the file is under `NewPlus\`. Re-reads per menu build, so don't restart Explorer to apply a setting.
- Use the folder **background** ("New") menu, not `Open-PtExplorerContextMenu`; **expand the `New+` submenu** before enumerating templates. Locked desktop ⇒ menu-render items are BLK-ENV, not product FAIL.

- If a command-line-created Explorer fixture exposes only base background verbs, try a
  standard **Win+E** window as a distinct entry path before concluding New+ is absent.
  Prove its HWND is new before navigating it to the owned destination, and allow the
  modern menu to populate. Do not adopt or navigate a pre-existing user window.
- File existence is not proof of inline rename. The rename worker is asynchronous and
  currently polls for up to two seconds (`template_item.cpp`, `rename_on_other_thread_workaround`).
  Observe the actual `Edit` / `UIRenameTextElement` for the owned filename and take a
  passive screenshot before sending Escape. A focused `ListItem` or an early empty
  Explorer view does not establish rename mode; never press F2 to make the assertion pass.
- The Settings **Change** button opens a legacy **Browse For Folder** dialog. A synchronous
  UIA Invoke can time out while leaving that dialog open. Re-observe the owned dialog
  instead of replaying Change; preserve the original template path and tree before
  selecting an owned directory through the picker. If UIA is unavailable, use a reviewed
  passive capture and guarded native tree keyboard input. Do not send pointer-bearing
  `BFFM_SETSELECTION` messages across processes or bypass the picker with a settings write.

## Fixtures and restoration

### Fixture files

- A plain file (e.g. `test.txt`) and a folder-with-files to drop into Templates (template-appears items).
- A digit-prefixed template (e.g. `01. Test.txt`) to exercise Hide-starting-digits.
- For missing/empty-root cases, select a disposable template directory through Settings
  after preserving the original path/tree. Prepare absence or emptiness only for that owned
  directory; never delete the user's template folder to reach the test condition. Keep menu
  construction and Settings enablement as separate triggers, then restore the original path
  and remove only test-created resources.

## References
- `src\settings-ui\Settings.UI\SettingsXAML\Views\NewPlusPage.xaml` — source card anchors, header-derived toggle Names and Change-folder command.
- `src\modules\NewPlus\NewShellExtensionContextMenu\AppxManifest.xml` — modern packaged CLSID and directory/background declarations.
- `src\modules\NewPlus\NewShellExtensionContextMenu\RuntimeRegistration.h` and `src\modules\NewPlus\NewShellExtensionContextMenu.win10\shell_context_menu_win10.h` — runtime/legacy CLSID.
- `src/modules/NewPlus/NewShellExtensionContextMenu/template_item.cpp` — `get_menu_title` (hide-extension), `remove_starting_digits_from_filename`, `copy_object_to`.
- `src/modules/NewPlus/NewShellExtensionContextMenu/new_utilities.h` — `copy_template`, `create_folder_if_not_exist`, `get_newplus_setting_hide_*`, `register_msix_package`.
- `src/modules/NewPlus/NewShellExtensionContextMenu/shell_context_sub_menu.cpp` — `create_folder_if_not_exist(root)` + template enumeration.
- `src/settings-ui/Settings.UI/ViewModels/NewPlusViewModel.cs` — `CopyTemplateExamples` (creates dir; copies examples only when files==0 && dirs==0), called from `IsEnabled` setter / `OpenNewTemplateFolder` / `DashboardViewModel`.
