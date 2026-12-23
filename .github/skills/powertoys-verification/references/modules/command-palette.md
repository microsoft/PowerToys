# Command Palette - module verification profile

## Module facts

| Field | Value |
|---|---|
| Module key / display name | `CmdPal` / `Command Palette` (localized window title at runtime, e.g. `命令面板` on zh-CN) |
| Packaging & runtime host | Packaged MSIX `Microsoft.CommandPalette` (`Microsoft.CommandPalette_8wekyb3d8bbwe`); host process `Microsoft.CmdPal.UI.exe` (`WinUIDesktopWin32WindowClass`) |
| Shipped out-of-proc companion | `Microsoft.CmdPal.Ext.PowerToys.exe` under `<PowerToysInstallDir>\WinUI3Apps\` (WinRT COM extension activated on demand by Command Palette) |
| Lifecycle class | `Resident` (PowerToys Runner enables via `explorer.exe x-cmdpal://background`; `Escape` hides the main window via DWM cloaking while keeping `Microsoft.CmdPal.UI.exe` running; disabling in PowerToys Settings signals `CMDPAL_EXIT_EVENT` and terminates the host) |
| Runner module interface | `src/modules/cmdpal/CmdPalModuleInterface/dllmain.cpp` |
| Shared Named Events | `Local\PowerToysCmdPal-ExitEvent-eb73f6be-3f22-4b36-aee3-62924ba40bfd` (`CMDPAL_EXIT_EVENT` — clean host exit); `Local\PowerToysCmdPal-ShowEvent-62336fcd-8611-4023-9b30-091a6af4cc5a` (`CMDPAL_SHOW_EVENT` defined in `shared_constants.h`) |
| Protocol scheme | `x-cmdpal:` (`x-cmdpal:`, `x-cmdpal://background`, `x-cmdpal://settings`, `x-cmdpal://settings/<linkId>`, `x-cmdpal://settings/extension/<providerId>`, `x-cmdpal://settings/extension/<providerId>/commands`, `x-cmdpal://extensions/gallery`, `x-cmdpal://reload`, `x-cmdpal://commands/<providerId>/<commandId>`) |
| Configuration & data paths | `%LOCALAPPDATA%\Packages\Microsoft.CommandPalette_8wekyb3d8bbwe\LocalState\settings.json` (live user config), `state.json`, `commandProviderCache.json`; extension stores (such as bookmarks and calculator history) live under the same `LocalState` tree or `%LOCALAPPDATA%\Microsoft\PowerToys\`; module enabled state lives in `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` (`enabled.CmdPal`) |
| Activation shortcuts (defaults vs live) | Shipped defaults: Palette `Win+Alt+Space` (`code=32`, `win=true, alt=true`), Dock focus `Win+Alt+J` (`code=74`, `win=true, alt=true`). Always read live configured chords from `LocalState\settings.json` (`Hotkey`, `DockFocusHotkey`) rather than assuming defaults. |
| Default direct aliases | `=` (Calculator), `>` (Run commands), `<` (Window Walker), `$` (Windows Settings), `:` (Registry), `)` (Time and date), `??` (Web Search), `file ` (Search files, indirect). Live aliases are stored in `LocalState\settings.json` (`Aliases`). |
| UI stack & localization | WinUI 3 (`WinUIEx.WindowEx`) across Main Palette, Command Palette Settings (`SettingsWindow`), Dock (`DockWindow`), and Tray Quick Flyout (`TrayPaletteWindow`). Window titles and extension display names are localized; always discover windows by `Microsoft.CmdPal.UI` PID + `WinUIDesktopWin32WindowClass` + stable `AutomationId`s (`MainSearchBox`, `CmdPal_SettingsSearch`). |

## Entry paths

Select the route that matches the assertion under test. Protocol activation (`x-cmdpal:`) does not prove physical global hotkey delivery, and direct aliases do not replace an assertion testing custom alias edits.

| Intent | Supported entry route | Destination state | What it proves |
|---|---|---|---|
| Physical global activation / dismissal | Send the live `Hotkey` from `LocalState\settings.json` (default `Win+Alt+Space`) via `Send-PtChord` after confirming an interactive desktop and matching integrity | `Palette visible (Home)` | Global hotkey hook/registration, uncloaking, foreground focus on `MainSearchBox`, and disabled-state suppression |
| Protocol launch of main palette | Click PowerToys Settings Launch card (`CmdPalPage`) or invoke `explorer.exe x-cmdpal:` | `Palette visible (Home)` | PowerToys Settings card handoff and protocol activation (bypasses physical hotkey) |
| Open Command Palette Settings (specific page) | Click `SettingsIconButton` (`Ctrl+,`), click PowerToys Settings `CmdPal_Settings` card, or invoke `explorer.exe x-cmdpal://settings/<linkId>` (`general`, `appearance`, `dock`, `extensions`, `extension/<providerId>`, `fallback-order`) or `x-cmdpal://extensions/gallery`. Once the Settings window is open, switch top-level pages via the left-rail `*PageNavItem` controls to avoid spawning transient `x-cmdpal://` redirector processes, and always wait for a destination landmark `AutomationId`. | `Settings window open` | Protocol deep-link routing, Settings window creation, and locale-independent navigation |
| Open built-in extension page | Type a live direct alias (`=`, `>`, `<`, `$`, `:`, `)`, `??`) into `MainSearchBox`, or locate the row by its locale-independent inner `Group` `AutomationId` (`com.microsoft.cmdpal.*`, `com.microsoft.indexer.fileSearch`) and press `Enter` | `Extension nested page` | Extension availability, alias dispatch, and page navigation without English display-name coupling |
| Module enable / disable lifecycle | Toggle `CmdPalEnableCmdPal` (`ToggleSwitch`) on PowerToys Settings `CmdPalNavItem` (under `SystemToolsNavItem`) | `Host disabled / exited` or `Host resident (cloaked)` | Runner `CmdPal::enable()` / `CmdPal::disable()` IPC, `CMDPAL_EXIT_EVENT` shutdown, and re-launch |
| Dock focus | With `EnableDock: true`, send live `DockFocusHotkey` (default `Win+Alt+J`) via `Send-PtChord` | `Dock focused` | Live Dock window creation, auto-hide reveal, and keyboard focus shortcut |

Before the first action, verify `pt-session-diagnose.ps1` reports an interactive desktop, record `Microsoft.CmdPal.UI.exe` PID and main window HWND, and capture baselines declared in [Fixtures and restoration](#fixtures-and-restoration).

## UI state-transition map

The main palette, Command Palette Settings window, and Dock windows coexist within one `Microsoft.CmdPal.UI.exe` process as separate `WinUIDesktopWin32WindowClass` top-level HWNDs. PowerToys Settings runs separately (`PowerToys.Settings.exe`).

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| `Host disabled / exited` | Enable `CmdPalEnableCmdPal` toggle in PowerToys Settings (`CmdPalNavItem`) | `Host resident (cloaked)` | `Microsoft.CmdPal.UI.exe` process spawns; main `WinUIDesktopWin32WindowClass` HWND exists with `[PtDesktop]::IsCloaked($hwnd) -eq $true` |
| `Host resident (cloaked)` | Physical activation chord (default `Win+Alt+Space`) or `explorer.exe x-cmdpal:` | `Palette visible (Home)` | Main HWND uncloaked (`IsCloaked == $false`), foreground HWND equals main HWND, `MainSearchBox` (`Edit`) enabled, `BackButton` offscreen/absent |
| `Host resident (cloaked)` | Disable `CmdPalEnableCmdPal` toggle in PowerToys Settings | `Host disabled / exited` | `Microsoft.CmdPal.UI.exe` exits cleanly; activation chord neither spawns the process nor shows a window |
| `Palette visible (Home)` | `Escape` with non-empty `MainSearchBox` (default `ClearSearchFirstThenGoBack`) | `Palette visible (Home)` | Main HWND stays uncloaked and foreground; `MainSearchBox` text becomes empty |
| `Palette visible (Home)` | `Escape` with empty `MainSearchBox`, or window deactivation | `Host resident (cloaked)` | Main HWND becomes cloaked (`IsCloaked == $true`); `Microsoft.CmdPal.UI.exe` PID unchanged |
| `Palette visible (Home)` | Enter direct alias (`=`, `>`, `<`, `$`, `:`, `)`, `??`) or invoke a page `ListItem` | `Extension nested page` | `BackButton` (`Button`) becomes onscreen (`IsOffscreen == $false`); `MainSearchBox` placeholder/content reflects the extension page |
| `Palette visible (Home)` | Invoke `SettingsIconButton` or `explorer.exe x-cmdpal://settings` | `Settings window open` | Second `WinUIDesktopWin32WindowClass` HWND in same PID appears uncloaked (`width >= 400`) exposing `CmdPal_SettingsSearch` and `*PageNavItem` rail |
| `Extension nested page` | Invoke `BackButton` or press `Escape` with empty `MainSearchBox` | `Palette visible (Home)` | `BackButton` returns offscreen; `ItemsList` shows Home top-level commands (retaining prior Home search text if applicable) |
| `Extension nested page` | Invoke `MoreContextMenuButton` on selected item | `Context menu open` | Context menu flyout exposes item secondary actions (e.g. `Copy path`, `Show in folder`, `Delete`, `Pin`) |
| `Extension nested page` | Press `Enter` or invoke `PrimaryCommandButton` on an action item | `Host resident (cloaked)` | Target side effect fires (app/folder/URL launch or clipboard copy); main HWND cloaks for dismissing commands |
| `Settings window open` | Invoke `GeneralPageNavItem` / `AppearancePageNavItem` / `DockSettingsPageNavItem` / `ExtensionPageNavItem` / `GalleryPageNavItem` or `x-cmdpal://settings/<linkId>` | `Settings window open` | Destination page's `CmdPal_<Page>_*` controls become resolvable under Settings HWND |
| `Settings window open` | Submit query in `CmdPal_SettingsSearch` (`Enter` or `SettingsSearchShowAllResults`) | `Settings search results` | `PART_BackButton` becomes visible; search box loses keyboard focus (`HasKeyboardFocus == false`); results or empty-state text renders |
| `Settings window open` | Toggle `CmdPal_DockSettingsPage_EnableDock` On | `Dock visible` | Additional `WinUIDesktopWin32WindowClass` Dock HWND appears for `Microsoft.CmdPal.UI.exe`; `EnableDock` persists `true` |
| `Settings window open` | Close Settings HWND (`WM_CLOSE`) | `Host resident (cloaked)` | Settings HWND disappears; `Microsoft.CmdPal.UI.exe` host PID remains resident |
| `Dock visible` | Press live `DockFocusHotkey` (default `Win+Alt+J`) | `Dock focused` | Dock window reveals (if auto-hidden) and receives focus |
| `Dock visible` | Toggle `CmdPal_DockSettingsPage_EnableDock` Off | `Settings window open` | Dock HWND closes; `EnableDock` persists `false` |

## Control locator and interaction index

### Main Palette window (`Microsoft.CmdPal.UI.exe`)

**Scope & prerequisites.** Discover the main HWND by enumerating `Get-PtNativeWindow -ProcessId $cmdPalPid -ClassName 'WinUIDesktopWin32WindowClass'` and selecting the non-toast window that is not the Settings window (verify `MainSearchBox` once uncloaked). Never match by English title `"Command Palette"` because the title is localized. Always uncloak and verify foreground before sending keys (`Send-PtChord -Hwnd $mainHwnd`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Main search input | Main HWND > `Edit` `AutomationId="MainSearchBox"` | `winapp ui set-value MainSearchBox "<text>" -w $mainHwnd` sets query immediately. Direct aliases (`=`, `>`, `<`, `$`, `:`, `)`, `??`) navigate as soon as entered. |
| Back button (nested page indicator) | Main HWND > `Button` `AutomationId="BackButton"` | Offscreen on Home; onscreen (`IsOffscreen == $false`) on nested extension pages. `Invoke` returns to parent/Home page. |
| Result list & top-level command items | Main HWND > `List` `AutomationId="ItemsList"` > `ListItem` (with inner `Group` `AutomationId` such as `com.microsoft.cmdpal.calculator`, `com.microsoft.cmdpal.run`, `com.microsoft.indexer.fileSearch`, `com.microsoft.cmdpal.windowwalker`, `com.microsoft.cmdpal.websearch`, `com.microsoft.cmdpal.clipboardHistory`, `com.microsoft.cmdpal.winget`, `com.microsoft.cmdpal.windowsSettings`, `com.microsoft.powertoys.*`) | Always invoke `ScrollItemPattern.ScrollIntoView()` before `SelectionItemPattern.Select()` on offscreen items (such as `com.microsoft.cmdpal.winget` or `com.microsoft.cmdpal.clipboardHistory`). Commit primary action via `Enter` (`Send-PtChord -Key 0x0D -Hwnd $mainHwnd`) or `PrimaryCommandButton`. Note: duplicate `ListItem` names can exist (e.g., Calculator history); use `FindAll` or inner `Group` `AutomationId` instead of unique-name lookup. |
| Command bar primary / secondary / more actions & context menu popup | Main HWND > `Button` `AutomationId="PrimaryCommandButton"`, `SecondaryCommandButton`, `MoreContextMenuButton`; opened flyout renders in a **separate top-level HWND** in the same PID with `ClassName="Microsoft.UI.Content.PopupWindowSiteBridge"` containing `Pane` `AutomationId="ItemContextMenuFlyout"` > `ListItem` entries | `Invoke` or click `MoreContextMenuButton`, then query the `Microsoft.UI.Content.PopupWindowSiteBridge` HWND (not only the main HWND) for `ItemContextMenuFlyout` `ListItem`s. Pinning uses the `"Pin to..."` / `"固定到..."` submenu (select it to reveal Home vs Dock targets). |
| Open Settings icon button | Main HWND > `Button` `AutomationId="SettingsIconButton"` | Visible on Home command bar; `Invoke` (or `Ctrl+,`) opens `"Command Palette Settings"` in the same `Microsoft.CmdPal.UI.exe` process. |
| Bookmark form inputs & Save | Main HWND (Add bookmark page) > `Edit` (URL/path field, Name field) and `Button` (Save) | Set URL/path and optional name via `ValuePattern` / `set-value`, then invoke `Save`; bookmark commits to extension storage and becomes searchable on Home immediately. |

### Command Palette Settings window (`Microsoft.CmdPal.UI.exe`)

**Scope & prerequisites.** Open via `explorer.exe x-cmdpal://settings/<linkId>` or `SettingsIconButton`. Resolve the Settings HWND as the uncloaked `WinUIDesktopWin32WindowClass` HWND in `Microsoft.CmdPal.UI.exe` distinct from the main palette and toast windows (`width >= 400`, containing `CmdPal_SettingsSearch`). Re-resolve controls after switching pages or closing dialogs.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Title-bar Settings search box & Back | Settings HWND > `Group` `AutomationId="CmdPal_SettingsSearch"` > `Edit`; `Button` `AutomationId="PART_BackButton"` | Focus and type/paste query; dropdown exposes `Text` `AutomationId="SettingsSearchShowAllResults"` (`Show N results`). `Enter` or invoking `SettingsSearchShowAllResults` navigates to `SettingsSearchPage` and moves focus out of the search box. `PART_BackButton` returns to prior page. |
| Left navigation rail | Settings HWND > `ListItem` `AutomationId="GeneralPageNavItem"`, `AppearancePageNavItem`, `DockSettingsPageNavItem`, `ExtensionPageNavItem`, `GalleryPageNavItem` | Click/Select switches the active settings page immediately. Protocol links (`x-cmdpal://settings/general`, `/appearance`, `/dock`, `/extensions`, `/extension/<providerId>`, `x-cmdpal://extensions/gallery`) route directly without relying on localized labels. |
| General page controls | Settings HWND (General) > `ToggleSwitch` (`Button` in WinUI UIA) `AutomationId="CmdPal_GeneralPage_KeepPreviousQuery"`, `CmdPal_GeneralPage_HighlightSearch`, `CmdPal_GeneralPage_MultilineSearchInput`, `CmdPal_GeneralPage_ShowSystemTrayIcon`, `CmdPal_GeneralPage_AllowAltF4`, `CmdPal_GeneralPage_EnableExternalCommandLinks`; `ComboBox` `CmdPal_GeneralPage_HomeRecentCommands`, `CmdPal_GeneralPage_TrayIconClickAction`, `CmdPal_GeneralPage_AutoGoHome`; `Button` `CmdPal_GeneralPage_ClearRecentCommands`; Language `ComboBox` (empty `AutomationId` on General page, distinct from the three named ComboBoxes) | `Invoke` toggles switches immediately and persists to `LocalState\settings.json` without restarting `Microsoft.CmdPal.UI.exe`. ComboBox selections use `Select-PtComboBoxItem` and persist immediately (`Language` applies on next host restart). |
| Personalization (Appearance) controls | Settings HWND (Appearance) > `ComboBox` `AutomationId="CmdPal_AppearancePage_Theme"`, `CmdPal_AppearancePage_BackdropStyle`, `CmdPal_GeneralPage_MonitorPosition`, `CmdPal_GeneralPage_ToastPosition`, `CmdPal_AppearancePage_ListItemAltNumberBehavior`, `CmdPal_AppearancePage_EscapeKeyBehavior`; `ToggleSwitch` `CmdPal_AppearancePage_DisableAnimations`, `CmdPal_GeneralPage_QuickAccessShelf`, `CmdPal_AppearancePage_SingleClickActivates`, `CmdPal_AppearancePage_ShowAppDetails`, `CmdPal_AppearancePage_BackspaceGoesBack`; `Group` `CmdPal_GeneralPage_CommandPaletteOpeningMode` (`RadioButton` children for full vs compact); `Button` `CmdPal_GeneralPage_CompactCenterHeight` | RadioButtons switch `CompactMode` (`false`/`true`) immediately; both `CmdPal_GeneralPage_CompactCenterHeight` and `CmdPal_GeneralPage_QuickAccessShelf` (`QuickAccessShelfSettingsExpander`) are **enabled only while `CompactMode` is `true`**. All toggles and combos persist immediately to `LocalState\settings.json`. |
| Dock (Preview) controls | Settings HWND (Dock) > `ToggleSwitch` `AutomationId="CmdPal_DockSettingsPage_EnableDock"`, `CmdPal_DockSettingsPage_AlwaysOnTop`, `CmdPal_DockSettingsPage_AutoHide`; `ComboBox` `DockPositionComboBox`, `DockSizeComboBox`, `CmdPal_DockSettingsPage_Theme`, `BackdropComboBox`, `CmdPal_DockSettingsPage_ColorizationMode`; `Group` `CmdPal_DockSettingsPage_FocusShortcut` | Toggling `CmdPal_DockSettingsPage_EnableDock` creates or destroys the live `DockWindow` immediately and persists `EnableDock`. `CmdPal_DockSettingsPage_AutoHide` and appearance combos persist under `DockSettings.*` in `LocalState\settings.json`. |
| Extensions list & Fallback Ranker | Settings HWND (Extensions) > `Group` `AutomationId="SearchBox"` > `Edit`; `Button` `AutomationId="MoreButton"`; provider `SettingsCard` `Button` with `AutomationId="<ProviderId>"` (e.g., `com.microsoft.cmdpal.builtin.calculator`, `AllApps`, `Files`, `Bookmarks`, `WindowWalker`) | Typing in `SearchBox` filters `ProvidersRepeater` live. Invoking `MoreButton` opens a `MenuFlyout` with `Reload extensions` and `Reorder fallbacks` (which opens `FallbackRankerDialog`, also reachable via `x-cmdpal://settings/fallback-order`). Clicking a provider card navigates to its `ExtensionPage`. |
| Per-extension detail page (`ExtensionPage`) | Settings HWND (Extension detail) > `ToggleSwitch` `AutomationId="CmdPal_ExtensionPage_Enable"`; `ComboBox` `CmdPal_ExtensionPage_SearchWeight`; `Hyperlink` `CmdPal_ExtensionPage_ManageFallbackRank`; inside expanded command row: `Edit` `CmdPal_ExtensionPage_AliasText`, `ComboBox` `CmdPal_ExtensionPage_AliasActivationType`, `Button` `EditButton` (shortcut dialog) | Toggling `CmdPal_ExtensionPage_Enable` enables/disables the provider live in the running palette without process restart. Editing `CmdPal_ExtensionPage_AliasText` updates `Aliases` live. Invoking `EditButton` opens the shortcut capture dialog (`Send-PtChord` + `Save` or `Reset`) and updates `CommandHotkeys` live. |

### PowerToys Settings window (`PowerToys.Settings.exe`)

**Scope & prerequisites.** Treat a pre-existing PowerToys Settings window as **borrowed**; capture its baseline (`Get-PtWindowSnapshot` / `Get-PtSettingsUiSnapshot`) before navigation. If the window is narrow, its `NavigationView` pane collapses and `*NavItem` controls are unrealized — maximize temporarily (`ShowWindow(SW_MAXIMIZE)`) so `SystemToolsNavItem` and `CmdPalNavItem` realize, then restore original placement and page in cleanup.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Enable Command Palette toggle | PowerToys Settings HWND (`CmdPalNavItem`) > `Group` `AutomationId="CmdPalEnableCmdPal"` > inner `Button` (ToggleSwitch) | `TogglePattern.Toggle()` updates `enabled.CmdPal` via Runner IPC. Turning Off triggers `CMDPAL_EXIT_EVENT` and terminates `Microsoft.CmdPal.UI.exe`; turning On launches `explorer.exe x-cmdpal://background`. Poll `Get-Process Microsoft.CmdPal.UI` for actual transition. |
| Launch & Open Settings cards | PowerToys Settings HWND (`CmdPalNavItem`) > `Button` `"Open Command Palette"` and `Button` `"Settings"` (clickable `SettingsCard` rows below `CmdPalEnableCmdPal`, enabled only while `IsEnabled == true`) | Focus the card (`SetFocus()` / `winapp ui focus`) and send `Enter` (or click) to invoke `explorer.exe x-cmdpal:` / `explorer.exe x-cmdpal://settings`. |

## How to observe the results

Separate UI reachability from persistence and downstream runtime effects:

- **Main window visibility vs process residency:** `IsWindowVisible()` remains `True` when Command Palette hides. Observe actual show/hide state with `[PtDesktop]::IsCloaked([IntPtr]$mainHwnd)` (`$false` = visible, `$true` = hidden) combined with `[PtDesktop]::GetForegroundWindow()` and `Microsoft.CmdPal.UI` PID continuity.
- **Settings persistence (`LocalState\settings.json`):** Read `%LOCALAPPDATA%\Packages\Microsoft.CommandPalette_8wekyb3d8bbwe\LocalState\settings.json` via `Read-PtSharedFileText` / `Get-PtFileSnapshot` after UI interactions. Confirm exact JSON property types (top-level booleans/enums like `EnableDock`, `CompactMode`, `KeepPreviousQuery`, `ShowSystemTrayIcon`, `EnableExternalCommandLinks`, `Theme`, `BackdropStyle`; nested `DockSettings.AutoHide`, `DockSettings.Position`; dictionary keys under `ProviderSettings.<providerId>.IsEnabled`, `Aliases`, and `CommandHotkeys`).
- **Clipboard outputs (Calculator, File Search copy path, Registry copy path, Time and Date, System Commands IP, Clipboard History):** Wrap every copy action in `Invoke-PtClipboardWrite` under a `Preserve` `New-PtClipboardSession`. Pass `WriterProcessId = $cmdPalProc.Id`, `WriterStartTicks = $cmdPalProc.StartTime.ToUniversalTime().Ticks` (NOT `ToFileTimeUtc()`), and `-ExpectedFlushedTextSha256` (UTF-8 SHA-256 of expected text) because `ClipboardHelper.SetText` writes ownerless/flushed `CF_UNICODETEXT` (`GetClipboardOwner() == 0`). Observe the text inside `-Observe` via `Get-Clipboard -Raw` in PowerShell 7 (`-Format` does not exist on `pwsh` 7's `Get-Clipboard`).
- **Launched apps, folders, and local side effects:** Snapshot pre-existing PIDs/HWNDs (`Get-PtNativeWindow`) before invoking a command. For Installed Apps / Window Walker / Windows Settings / Windows Terminal / Bookmarks / File Search `Show in folder`, assert the **newly created** or **newly foregrounded** owned HWND/PID matches the fixture target; for `Run commands`, verify the exact token written to the owned temp marker file; for `Show in folder`, confirm Explorer selection via `ExplorerShell` / Shell COM (`pt-explorer.ps1`).
- **Live extension & alias pickup:** Verify `Microsoft.CmdPal.UI.exe` PID did **not** change before and after toggling an extension, editing an alias, or changing a command hotkey, and prove runtime pickup directly in the palette (alias enters/blocks the page; global shortcut uncloaks directly onto the command's page).
- **Non-unique list items:** Persistent Calculator history can produce multiple `ListItem`s with identical `Name` (e.g., `"3"`). Use `AutomationElement.FindAll` (count >= 1) or inspect the first selected item in `ItemsList` rather than `Get-PtUiObservation` single-element name lookup.
- **Visual / layout assertions:** Compact mode height, Dock placement, and theme/backdrop appearance can be corroborated with `Get-PtNativeWindow` geometry (`Rect`) plus passive screenshots (`Save-PtPassiveScreenshot`) when needed; never treat a settings-file write alone as proof of a rendered window change.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Window lookup by `"Command Palette"` or `"Command Palette Settings"` finds 0 windows | Check OS display language; resolve by `Get-Process Microsoft.CmdPal.UI` PID + `WinUIDesktopWin32WindowClass` + non-toast + `MainSearchBox` / `CmdPal_SettingsSearch` presence. | Localization difference, not a missing window or product defect. |
| `IsWindowVisible($mainHwnd)` is `True` even after pressing `Escape` | Read `[PtDesktop]::IsCloaked([IntPtr]$mainHwnd)` instead; Command Palette hides via DWM cloaking. | Expected WinUI cloaking behavior, not a failed dismiss. |
| `Invoke-PtClipboardWrite` throws `Clipboard writer identity changed` or rejects ownerless write | Pass `$proc.StartTime.ToUniversalTime().Ticks` (not `ToFileTimeUtc()`) and supply `-ExpectedFlushedTextSha256` for `ClipboardHelper.SetText` flushed copies. | Driver contract mismatch, not a clipboard product failure. |
| `Get-PtUiObservation -Name "3" -ControlType ListItem` fails with `Ambiguous` in Calculator | Persistent Calculator history already contains an entry named `"3"`. Use `FindAll` count check or a fresh expression value. | Expected history persistence; not a UIA failure or Calculator defect. |
| `Search files` does not return newly created temp file under `Documents` | Check whether `Documents` is redirected to OneDrive (which delays indexing) vs local `%USERPROFILE%\Downloads`. Verify Windows Search (`WSearch`) has indexed the owned file via `ADODB.Connection` (`Provider=Search.CollatorDSO` `SystemIndex`) before querying Command Palette. | External indexing delay or unindexed folder (`BLK-ENV`), not an Indexer extension defect unless `SystemIndex` already contains the file and CmdPal omits it. |
| `MoreContextMenuButton` flyout or `FallbackRankerDialog` items are missing under the main/Settings HWND | WinUI 3 windowed flyouts and dialogs render in a separate `Microsoft.UI.Content.PopupWindowSiteBridge` top-level HWND inside the same `Microsoft.CmdPal.UI` PID. Enumerate `Get-PtNativeWindow -ProcessId $pid -ClassName 'Microsoft.UI.Content.PopupWindowSiteBridge' -Visible` and inspect that HWND. | WinUI windowed popup architecture, not a missing menu or dialog. |
| `CmdPal_GeneralPage_QuickAccessShelf` throws `Unrecognized error` on `Toggle()` | `QuickAccessShelfSettingsExpander` binds `IsEnabled` to `ViewModel.CompactMode`. Enable Compact Mode first before toggling Quick Access Shelf. | Expected disabled control guard while in Full Mode, not a Settings UI defect. |
| `Send-PtChord` does not summon Command Palette | Verify `pt-session-diagnose.ps1` shows an interactive desktop (`GetForegroundWindow() != 0`), read the **live** `Hotkey` from `LocalState\settings.json`, verify `Microsoft.CmdPal.UI.exe` is running and not blocked by a higher-integrity foreground window, and check `IgnoreShortcutWhenFullscreen`. | Environment/integrity/binding mismatch until verified at matching integrity with the live configured chord. |
| `x-cmdpal://settings/...` spawns a second `Microsoft.CmdPal.UI.exe` PID or leaves Settings on the previous page | Protocol activation launches a short-lived redirector process that forwards the URI to the running singleton and exits. Wait for process count to return to 1 (or select the singleton PID owning the main window), use left-rail `*PageNavItem` controls when Settings is already open, and poll for a destination page landmark `AutomationId` before reading controls. | Normal single-instance MSIX protocol redirection, not a duplicate-instance bug or broken page. |
| `x-cmdpal://settings/extension/<id>` does not navigate to `ExtensionPage` | Check the exact `ProviderId` key in `LocalState\settings.json` (`ProviderSettings`, e.g., `com.microsoft.cmdpal.builtin.calculator` rather than display name `Calculator`) or navigate via `ExtensionsPage` provider card `AutomationId`. | Wrong provider ID argument, not a broken deep link. |
| Disabling Command Palette in PowerToys Settings leaves `Microsoft.CmdPal.UI.exe` running briefly | Poll `Get-Process Microsoft.CmdPal.UI` for up to 10s (`CmdPalModuleInterface` waits 1.5s on `CMDPAL_EXIT_EVENT` before fallback termination). Do not kill by name manually. | Normal asynchronous shutdown window unless process remains alive past timeout. |
| `Microsoft.CmdPal.Ext.PowerToys.exe` stays running after PowerToys extension search | Out-of-proc WinRT extension host spawned by Command Palette; if it was pre-existing before the run it is borrowed (do not kill). If activated during the run, track via `Add-PtResourceProcessScope` / `Invoke-PtOwnedProcessActivation`. | Shared companion host lifecycle; never kill a borrowed pre-existing process. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Command Palette `LocalState\settings.json` (`Get-PtFileSnapshot`) | Any case mutating CmdPal settings, aliases, command hotkeys, pins, theme, or Dock | Borrowed existing file; capture full byte/JSON baseline before first mutation | Restore every mutated setting through its UI control first; verify exact semantic match on all touched keys (and byte rollback only if UI restore fails with expected-state guard) | Compare post-run parsed `settings.json` against baseline snapshot across all touched keys and record a `Restoration` artifact |
| PowerToys Settings window (`Get-PtSettingsUiSnapshot`) & `enabled.CmdPal` | `CP-LIFECYCLE` toggle and card cases | Borrowed if pre-existing (pass `-SettingsHwnd` in `ResourcePlan`); capture page/scroll/placement and `enabled.CmdPal` baseline | Restore original `enabled.CmdPal` via UI toggle; let template `Restore-PtSettingsUiSnapshot` restore borrowed Settings navigation and placement | Confirm `Microsoft.CmdPal.UI.exe` running state matches original `enabled.CmdPal` and Settings snapshot verification passes |
| System clipboard (`New-PtClipboardSession -Policy Preserve`) | Calculator, File Search copy path, Registry copy path, Time and Date, System Commands IP, Clipboard History | Borrowed user clipboard; STA keeper captures all supported formats privately before first write | Call `Complete-PtClipboardSession -Guard $guard` once in the final `Clipboard` cleanup phase | `Assert-PtClipboardResolved -Guard $guard` succeeds and keeper exits |
| Owned Win32 shortcut & process fixtures (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\CmdPalVerify-*.lnk`, `winver.exe`) | `CP-EXT-APPS.win32`, `CP-EXT-WINDOWWALKER` | Case-owned; snapshot pre-existing `winver` PIDs before launch | Close owned HWNDs via `WM_CLOSE` / `Stop-Process -Id <ownedPid>` and remove only the owned `.lnk` | Confirm owned PIDs exited and `.lnk` no longer exists |
| Owned indexed file & subfolder (`%USERPROFILE%\Downloads\CmdPalVerify-*.txt` & folder) | `CP-EXT-FILES.*` | Case-owned; collision-checked unique GUID names; verify OS indexing via `Search.CollatorDSO` | Close any owned Notepad/Explorer HWNDs opened during the case, then delete only the owned file and folder | Confirm owned HWNDs closed and both paths absent on disk |
| Owned temp marker directory (`%TEMP%\cmdpal-verify-*`) & owned bookmark (`LocalState\bookmarks.json`) | `CP-EXT-SHELL`, `CP-EXT-BOOKMARKS.*` | Case-owned; unique GUID name | Delete owned bookmark via CmdPal context menu `Delete` inside `ItemContextMenuFlyout` popup; remove owned temp directory | Confirm owned bookmark no longer matches search / absent in `LocalState\bookmarks.json` and temp dir absent |
| Owned launched app windows (Windows Settings, Windows Terminal, Explorer, Browser tab/window) | `CP-EXT-APPS.packaged`, `CP-EXT-WINSETTINGS`, `CP-EXT-TERMINAL`, `CP-EXT-BOOKMARKS`, `CP-EXT-WEB-WINGET` | Case-owned windows identified strictly by HWND diff against pre-case `Get-PtNativeWindow` snapshot | Close ONLY newly created HWNDs (`WM_CLOSE`); never close pre-existing user windows or shared hosts | Confirm every tracked created HWND is no longer a valid window |
| Companion host `Microsoft.CmdPal.Ext.PowerToys.exe` | `CP-EXT-POWERTOYS` | Borrowed if already running pre-run; otherwise declare via `Kind='Process'` before activation | Leave borrowed pre-existing process untouched; stop only run-activated owned instance cleanly | Confirm process state matches pre-run baseline |

### Helper boundaries

- `pt-clipboard.ps1` (`Preserve`) restores the current clipboard only — it does **not** purge Windows Win+V Clipboard History entries or Calculator's internal persistent history store. Never expose pre-existing user clipboard or history payloads in logs or screenshots.
- `Get-PtFileSnapshot` returns `path`, `exists`, and `base64` (decode with `[Convert]::FromBase64String($snap.base64)`). It is not a process lock; compare after closing Command Palette Settings and letting `SettingsService` flush.
- `Get-PtSettingsUiSnapshot` preserves PowerToys Settings navigation/placement only, not Command Palette's separate `"Command Palette Settings"` window. Close any `"Command Palette Settings"` window opened by the run during `Windows` cleanup.
- Clicking clickable `SettingsCard` controls on PowerToys Settings `CmdPalPage` requires `winapp ui focus` + `winapp ui send-keys enter` (no UIA `Invoke` pattern).

### Restoration order

Follow the pinned engine's `Assert-PtCleanupPlan` phase order:

1. `Input` — release any held modifiers; dismiss open context menus or dialogs with `Escape`.
2. `Clipboard` — run `Complete-PtClipboardSession` once and verify with `Assert-PtClipboardResolved` before closing any process that wrote to the clipboard.
3. `Ui` — restore any mutated Command Palette settings (Dock, Compact mode, Appearance, General, Extension enablement, Alias, Command hotkey, Pins) through UI controls, then close run-opened `"Command Palette Settings"` and cloak the main palette with `Escape`.
4. `Files` — remove owned `.lnk`, owned indexed file/folder under Documents, and owned temp marker directories.
5. `Lifecycle` — restore PowerToys Settings `enabled.CmdPal` toggle if modified and confirm `Microsoft.CmdPal.UI.exe` matches original residency.
6. `Windows` — close any remaining tracked owned fixture windows (Win32 `winver`, owned Windows Settings, owned Explorer, owned Windows Terminal).
7. `Verify` — compare final `LocalState\settings.json` keys, window cloak/residency state, and absence of owned files against the run baseline and record the `Restoration` artifact.

### Restoration verification

Confirm all of the following after the final cleanup write settles:

- `Assert-PtClipboardResolved` succeeded and no `clipboard-keeper.ps1` helper process remains.
- Every mutated key in `LocalState\settings.json` (`EnableDock`, `DockSettings.*`, `CompactMode`, `ShowQuickAccessShelf`, `KeepPreviousQuery`, `MultilineSearchInput`, `ShowSystemTrayIcon`, `TrayIconClickAction`, `EnableExternalCommandLinks`, `Theme`, `BackdropStyle`, `DisableAnimations`, `ShowAppDetails`, `SingleClickActivates`, `BackspaceGoesBack`, `Language`, `RecentCommandsOnHome`, `ProviderSettings.*`, `Aliases`, `CommandHotkeys`, `PinnedCommands`) equals its captured pre-run value.
- `"Command Palette Settings"` (if opened by the run) and every owned fixture HWND are closed; the main `"Command Palette"` window is cloaked (`IsCloaked == $true`) and `Microsoft.CmdPal.UI.exe` residency matches its original state.
- All owned temp directories, Start-menu `.lnk` fixtures, and indexed Documents fixtures are absent on disk.

### Execution notes

- Group Command Palette Settings mutations (`CP-TRAY`, `CP-PROTOCOL`, `CP-SEARCH-INPUT`, `CP-COMPACT`, `CP-PERSONALIZATION`, `CP-SETTINGS-SEARCH`, `CP-EXTMGR-*`, `CP-GALLERY`, `CP-DOCK`) while `"Command Palette Settings"` is open, restoring each mutated control before leaving its page so a failure in one case does not pollute subsequent cases.
- Run `CP-LIFECYCLE.disable` last among standard-user cases (or restore immediately and re-acquire the new `Microsoft.CmdPal.UI.exe` PID and main HWND afterward), because disabling terminates and restarts the host process.
- Standard-user (`Test-PtAdmin == $false`) sessions record all `[ADMIN: YES]` cases (`CP-INSTALL`, `CP-ADMIN-START`, `CP-EXT-APPS-ADMIN`, `CP-EXT-WINDOWWALKER-ADMIN`, `CP-EXT-REGISTRY-ADMIN`, `CP-EXT-TERMINAL-ADMIN`, `CP-EXT-SERVICES-ADMIN`) as `SKIPPED` (`SKIP-ADMIN`) and execute all 29 `[ADMIN: NO]` cases.

## References

- [Pre-flight and state hygiene](../guides/pre-flight.md)
- [Recording workflow](../guides/recording-workflow.md)
- [Session safety and cleanup](../guides/session-safety.md)
- [Shared clipboard guard](../guides/clipboard-guard.md)
- [UI observations](../guides/ui-observations.md)
- [WinApp UI testing gotchas](../guides/winapp-ui-testing.md)
- PowerToys Runner module interface: `src/modules/cmdpal/CmdPalModuleInterface/dllmain.cpp` (`CmdPal::enable`, `CmdPal::disable`, `TerminateCmdPal`)
- PowerToys Settings page: `src/settings-ui/Settings.UI/SettingsXAML/Views/CmdPalPage.xaml`, `CmdPalPage.xaml.cs`, `ViewModels/CmdPalViewModel.cs`
- Command Palette host, built-in providers, and settings schema: `src/modules/cmdpal/Microsoft.CmdPal.UI/App.xaml.cs` (`AddBuiltInCommands`), `MainWindow.xaml.cs`, `Services/CmdPalProtocolActivation.cs`, `ViewModels/SettingsModel.cs`, `ViewModels/Services/SettingsSearchCatalog.cs`, `Messages/SettingsLinkIds.cs`
- Reference UI tests: `src/modules/cmdpal/Tests/Microsoft.CmdPal.UITests/` (`CommandPaletteTestBase.cs`, `BasicTests.cs`, `CommandWorkflowTests.cs`, `ModuleLifecycleTests.cs`, `SettingsSearchTests.cs`, `IndexerTests.cs`)
