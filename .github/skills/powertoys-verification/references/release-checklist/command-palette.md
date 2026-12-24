# Command Palette - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires authorized elevation.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Preserve PowerToys `settings.json`, Command Palette `%LOCALAPPDATA%\Packages\Microsoft.CommandPalette_8wekyb3d8bbwe\LocalState\settings.json`, `state.json`, `extensionLoadState.json`, extension settings/history stores (`calculator.settings.json`, `calculator_history.json`, `wt.settings.json`, `appsettings.json`, `websearch_history.json`, `bookmarks.json`, plus the selected Windows Terminal package's `settings.json` `windowingBehavior` when modified), `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\LastKey` (for `CP-EXT-REGISTRY-ADMIN`), clipboard contents, and borrowed PowerToys Settings / CmdPal / Explorer UI state before mutating them (or use an isolated disposable Windows user profile). When Windows Clipboard History (`Win+V`) is enabled, require an isolated disposable Windows user profile (or another proven history-preserving policy) for **all** clipboard-writing cases because `Preserve` restores only the current clipboard.
- Use disposable, collision-checked fixtures (temporary Win32 Start-menu `.lnk` or Desktop `.lnk`, indexed `.txt`/folder under `Downloads` or `Documents`, temporary bookmarks, disposable alias/hotkey) and remove only owned creations; never close pre-existing user windows or leave test tabs in borrowed Notepad, browser, Windows Settings, or Terminal windows.
- Capture `Microsoft.CmdPal.UI.exe` and `Microsoft.CmdPal.Ext.PowerToys.exe` process baselines before the first host activation and declare ownership/borrowed boundaries (including authorized replacement or isolation for reload/disable cases); verify exact baseline restoration after final writes.
- Do not execute destructive OS or machine-state actions (`lock`, `shutdown`, emptying a non-empty user Recycle Bin, WinGet package install, PowerToys uninstall) on a shared non-disposable desktop.
- See [the Command Palette module profile](../modules/command-palette.md) for interaction, window discovery, observation, and cleanup details.

## Command Palette (30 items)

### Installation, lifecycle, and activation

- [ ] **Install and uninstall package registration with PowerToys** [ID: CP-INSTALL] [ADMIN: YES]
  Verify Command Palette MSIX package lifecycle alongside PowerToys installation and uninstallation (uninstall check requires an authorized disposable test environment).
  - **CP-INSTALL.present**: With PowerToys installed, `Microsoft.CommandPalette` is registered in Windows Installed Apps / `Get-AppxPackage` with a package version matching the Command Palette MSIX shipped by that PowerToys installation (note Command Palette uses an independent package version string from PowerToys).
  - **CP-INSTALL.uninstall**: Uninstalling PowerToys removes `Microsoft.CommandPalette` from Windows Installed Apps / `Get-AppxPackage`.

- [ ] **PowerToys Settings toggle, launch cards, and global activation shortcut** [ID: CP-LIFECYCLE] [ADMIN: NO]
  Exercise module enablement, shortcut activation, dismissal, and PowerToys Settings cards while PowerToys runs unelevated.
  - **CP-LIFECYCLE.unelevated**: With Command Palette enabled in PowerToys Settings (`CmdPalNavItem`) while PowerToys runs unelevated, pressing the configured activation shortcut (default `Win+Alt+Space`) shows the `"Command Palette"` window with `MainSearchBox` ready; starting on Home with an empty query, pressing `Escape` hides/cloaks it while keeping `Microsoft.CmdPal.UI.exe` resident.
  - **CP-LIFECYCLE.disable**: Disabling Command Palette in PowerToys Settings terminates `Microsoft.CmdPal.UI.exe`; pressing the activation shortcut afterward neither launches the process nor shows the window. Re-enabling restarts the process and restores shortcut activation.
  - **CP-LIFECYCLE.settings-cards**: Clicking the Launch (`x-cmdpal:`) and Settings (`x-cmdpal://settings`) cards on the PowerToys Settings Command Palette page opens `"Command Palette"` and `"Command Palette Settings"` respectively.

- [ ] **Elevated PowerToys startup and restart activation** [ID: CP-ADMIN-START] [ADMIN: YES]
  Verify activation shortcut behavior when PowerToys runs elevated, preserving and restoring the original Runner elevation and affected module/window state (note restarting as administrator restarts all of PowerToys, not only Command Palette, and restoring an originally unelevated session requires a validated de-elevation route or an authorized disposable environment because Settings only provides restart-as-administrator).
  - **CP-ADMIN-START.startup**: When PowerToys starts elevated as administrator, pressing the configured activation shortcut brings up `"Command Palette"`.
  - **CP-ADMIN-START.restart**: Starting from an unelevated PowerToys Runner/Settings session (so the "Restart PowerToys as administrator" button is enabled), restarting PowerToys as administrator via Settings and pressing the configured activation shortcut brings up `"Command Palette"`.

### Search, input, navigation, and layout

- [ ] **Search input behavior, Escape handling, and navigation** [ID: CP-SEARCH-INPUT] [ADMIN: NO]
  Exercise search text retention and Escape key stages in `"Command Palette"`.
  - **CP-SEARCH-INPUT.escape**: With default Escape behavior (`ClearSearchFirstThenGoBack`), pressing `Escape` with text in `MainSearchBox` clears the search box without closing the palette; pressing `Escape` on an empty nested page navigates back; pressing `Escape` on an empty Home hides/cloaks the window.
  - **CP-SEARCH-INPUT.keep-query**: Toggling `Keep previous query` in General Settings persists `KeepPreviousQuery` to `settings.json`; with a timed `AutoGoHomeInterval` configured (since default `Never` retains Home text regardless), verify that after a timed return home, the previous Home search text is retained when `KeepPreviousQuery` is enabled and cleared when disabled, then restore both preferences.
  - **CP-SEARCH-INPUT.back-retains-query**: Typing a query on Home, opening a matching extension page, and returning via `BackButton` retains the Home search text.

- [ ] **Compact mode and vertical launch position** [ID: CP-COMPACT] [ADMIN: NO]
  Configure compact opening mode in Personalization, observe the palette's compact and expanded states, then restore the original values.
  - **CP-COMPACT.toggle**: Enabling compact opening mode persists `CompactMode: true` to `settings.json`; after establishing empty Home (clearing `MainSearchBox` on Home) and dismissing, reopening Command Palette opens collapsed to the search bar and expands to show results when a query is entered.
  - **CP-COMPACT.position**: Adjusting the compact center height percentage persists `CompactCenterHeightPercentage` to `settings.json` and retains the value across page navigation.

- [ ] **Quick Access Shelf and pinned commands** [ID: CP-SHELF-PIN] [ADMIN: NO]
  Pin and unpin a command and toggle the Quick Access Shelf without losing pre-existing user pins.
  - **CP-SHELF-PIN.pin-unpin**: Pinning an unpinned built-in command via `MoreContextMenuButton` adds it to `PinnedCommands` in `settings.json` and shows it in the pinned area; unpinning removes only that owned pin from UI and `settings.json`.
  - **CP-SHELF-PIN.shelf-toggle**: Toggling `Quick access shelf` in Personalization (with Compact Mode enabled) persists `ShowQuickAccessShelf` to `settings.json` and toggles the shelf surface visibility when observed on collapsed Home (empty query on Home) with shelf items present.

- [ ] **Fallback v2 grouped results and fallback ranker** [ID: CP-FALLBACK] [ADMIN: NO]
  Verify Fallback v2 search results on Home and the fallback ranker dialog in Extensions Settings.
  - **CP-FALLBACK.grouped**: Typing a query targeting a known Fallback V2 (`FallbackResultsItem`) provider on Home (such as an owned indexed filename for `Search files` / `IndexerFallbackResultSource`, or a `ModuleCommandCatalog` command like `Workspaces Settings` for `PowerToys` / `PowerToysFallbackResultSource`) displays that provider's own section heading and matching result without stalling search.
  - **CP-FALLBACK.ranker**: Opening Extensions > `MoreButton` > Reorder fallbacks opens `FallbackRankerDialog`, displays fallback providers, and dismissing without reordering leaves `FallbackRanks` unchanged (note dragging saves immediately and the dialog has no cancel-rollback button).

### Core built-in extensions

- [ ] **Installed Apps extension (standard user)** [ID: CP-EXT-APPS] [ADMIN: NO]
  Launch both a safe Win32 GUI application and a packaged Windows app through `Search apps`, then close only the launched owned windows.
  - **CP-EXT-APPS.win32**: In `Search apps`, searching for a safe Win32 GUI application (such as `Character Map` / `charmap.exe`, or a disposable Start-menu `.lnk` pointing to `winver.exe` staged before host startup) and pressing Enter launches that Win32 application.
  - **CP-EXT-APPS.packaged**: In `Search apps`, searching for a packaged app (`Calculator` or `Settings`, matching OS display language; if targeting `Settings`, require no pre-existing borrowed Windows Settings window or use a disposable profile so an existing Settings window is not navigated) and pressing Enter opens the packaged app window.

- [ ] **Installed Apps launch Win32 application as administrator** [ID: CP-EXT-APPS-ADMIN] [ADMIN: YES]
  In `Search apps`, select an owned safe Win32 target (such as `Character Map` / `charmap.exe`, or a disposable `winver.exe` shortcut staged before host startup), invoke `Run as administrator` from its context menu, record the exact launched elevated PID/identity, verify the target process launches elevated, and close and verify exit of only that owned elevated process during cleanup.

- [ ] **Calculator extension and persistent history** [ID: CP-EXT-CALC] [ADMIN: NO]
  Capture Calculator's `PrimaryAction` preference, set `PrimaryAction` to `Copy` through Calculator extension settings before pressing Enter (preventing `CalculatorPasteCommand` from sending `Ctrl+V` to a previously active user window), preserve `calculator_history.json` and `state.json` baselines (or run on an isolated disposable profile), evaluate expressions via `Calculator` (or `=` alias) with clipboard preservation enabled, and restore `PrimaryAction` and history baselines afterward.
  - **CP-EXT-CALC.evaluate-copy**: With Calculator `PrimaryAction` set to `Copy`, entering `1+2` returns `3` and `(12-3)*4` returns `36`; pressing Enter on the result copies the exact computed value to the clipboard without pasting into another window.
  - **CP-EXT-CALC.history**: Evaluating a fresh expression absent from the baseline `calculator_history.json` (and pressing Enter to copy it), then reopening `Calculator` with an empty query shows that new query/result pair in both Calculator history UI and `calculator_history.json`.

- [ ] **File Search (Indexer) extension** [ID: CP-EXT-FILES] [ADMIN: NO]
  Using an owned indexed `.txt` file and owned indexed folder under an indexed user directory (such as `Downloads` or `Documents`; requires Windows Search indexing), exercise file open, copy path, show in folder, and browse folder. Because `OpenFileCommand` invokes the user's configured `.txt` shell association (which may be Windows 11 tabbed Notepad or another tabbed editor) and `Show in folder` can reuse a borrowed Explorer window or tab, resolve and preserve the actual `.txt` handler's and borrowed Explorer's window/tab state around launch (or require disposable-profile isolation when that state cannot be preserved).
  - **CP-EXT-FILES.open**: In `Search files`, searching for the owned indexed `.txt` file and invoking `PrimaryCommandButton` (or Enter) opens the file in its configured `.txt` handler, and cleanup closes only the owned handler window/tab without leaving a test tab in a borrowed window.
  - **CP-EXT-FILES.copy-path**: Selecting the owned indexed file and invoking `Copy path` via `MoreContextMenuButton` copies the exact file path to the clipboard.
  - **CP-EXT-FILES.show-folder**: Invoking `Show in folder` opens File Explorer to the containing folder with the owned file selected, and cleanup closes only owned Explorer windows or restores borrowed Explorer folder/selection/tab state.
  - **CP-EXT-FILES.browse-folder**: Selecting the owned indexed folder and invoking `SecondaryCommandButton` (`Browse`) lists its owned child file inside Command Palette.

- [ ] **Run Commands (Shell) extension** [ID: CP-EXT-SHELL] [ADMIN: NO]
  Open `Run commands` (`>`), execute a disposable local command (`cmd.exe /d /c echo <token>>"<temp-marker>"`), and verify the marker file is created with the exact token.

- [ ] **Window Walker extension (standard user)** [ID: CP-EXT-WINDOWWALKER] [ADMIN: NO]
  With an owned Win32 fixture window minimized behind an owned decoy window, open `Switch between open windows` (`<`), filter by the target window's unique title, and press Enter; verify the target window is restored and becomes the foreground window.

- [ ] **Window Walker extension when PowerToys runs as admin** [ID: CP-EXT-WINDOWWALKER-ADMIN] [ADMIN: YES]
  Capture original PowerToys Runner elevation, borrowed PowerToys Settings UI state, and an owned open fixture window's exact PID/HWND (requiring a validated de-elevation route or an authorized disposable environment if transitioning an originally unelevated shared session). When PowerToys is running as administrator, open `Switch between open windows` and select that owned open window; verify focus switches to it, close only the owned fixture window, and restore original Runner elevation and borrowed Settings state afterward.

- [ ] **Bookmarks extension** [ID: CP-EXT-BOOKMARKS] [ADMIN: NO]
  Add, open, and delete an owned folder bookmark without touching pre-existing user bookmarks (preserving `bookmarks.json` and any borrowed Explorer window/tab state).
  - **CP-EXT-BOOKMARKS.add-open**: Opening `Add bookmark`, saving an owned temp directory path with a unique name, then searching that name on Home and pressing Enter opens File Explorer to the owned folder.
  - **CP-EXT-BOOKMARKS.delete**: Selecting the owned bookmark, opening `MoreContextMenuButton` > `Delete`, and confirming removes it so searching its name no longer returns the bookmark.

- [ ] **Time and Date extension** [ID: CP-EXT-TIMEDATE] [ADMIN: NO]
  Open `Time and date` (`)`), query localized terms matching the active UI language (e.g., `now`, `year`, and `week` on en-US, localized equivalents on non-English builds, or the empty query for the current local clock), and verify each returned result matches the local system clock/calendar and copies to the clipboard on Enter.

- [ ] **Registry extension navigation and copy key path** [ID: CP-EXT-REGISTRY] [ADMIN: NO]
  Enter the `:` alias (or open `Browse the Windows registry`), navigate to `HKEY_CURRENT_USER\Software`, and invoke `SecondaryCommandButton` (`Copy key name (path)`); verify `HKEY_CURRENT_USER\Software` is copied to the clipboard.

- [ ] **Registry extension open key in Registry Editor** [ID: CP-EXT-REGISTRY-ADMIN] [ADMIN: YES]
  Capture `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\LastKey` existence, value kind, and data (or run on a disposable Windows user profile), because `RegistryHelper.OpenRegistryKey` overwrites `LastKey` before launching `regedit.exe` even if elevation is canceled. Enter the `:` alias, navigate to a registry key such as `HKEY_CURRENT_USER\Software`, invoke the primary `Open` command, verify elevated `regedit.exe` opens, close only the owned `regedit.exe` window, and restore and verify `LastKey` afterward.

- [ ] **Windows Settings extension** [ID: CP-EXT-WINSETTINGS] [ADMIN: NO]
  Require no pre-existing borrowed Windows Settings window (or use an isolated disposable Windows user profile) because launching a settings page reuses and navigates an already-open Settings window. Open `Windows Settings` (`$`), search for `Power and sleep` (or another standard Windows Settings page), and press Enter; verify Windows Settings opens, then close only the newly created Settings window.

### System, productivity, and PowerToys extensions

- [ ] **Windows Terminal Profiles extension (standard user)** [ID: CP-EXT-TERMINAL] [ADMIN: NO]
  Select a verified harmless Terminal profile (avoiding arbitrary user-defined profiles that run configured commands or connect to remote hosts), resolve the Terminal package owning it (Stable, Preview, or Canary), capture Terminal extension settings (`wt.OpenNewTab`, `wt.OpenQuake` in `wt.settings.json`), that selected package's `LocalState\settings.json` `windowingBehavior`, and `LocalState\appsettings.json` baseline (or use an isolated disposable Windows user profile); disable `OpenNewTab` and `OpenQuake` via settings UI and ensure the selected package's `windowingBehavior` is `"useNew"` so launching the profile creates a new isolated Terminal window rather than adding an untracked tab inside a borrowed user Terminal window. Search `Open Windows Terminal profiles` (requires Windows Terminal installed), open the profile list, invoke the selected harmless profile, verify a new owned Windows Terminal window opens, close only that owned window, and restore all Terminal settings and `appsettings.json` baseline afterward.

- [ ] **Windows Terminal Profiles launch as administrator** [ID: CP-EXT-TERMINAL-ADMIN] [ADMIN: YES]
  Select a verified harmless Terminal profile (avoiding arbitrary user-defined profiles that would run commands or remote connections as administrator), resolve the Terminal package owning it (Stable, Preview, or Canary), capture Terminal extension settings (`wt.OpenNewTab`, `wt.OpenQuake`), that selected package's `LocalState\settings.json` `windowingBehavior`, and `LocalState\appsettings.json` baseline (or use an isolated disposable Windows user profile); disable `OpenNewTab` and `OpenQuake` via settings UI and ensure the selected package's `windowingBehavior` is `"useNew"` so the elevated launch creates a new isolated Terminal window rather than reusing an existing Terminal window. In `Open Windows Terminal profiles`, invoke `Open as administrator` on the selected harmless profile, verify an elevated Windows Terminal window opens, close only that owned window, and restore all Terminal settings and `appsettings.json` baseline afterward.

- [ ] **Windows Services start, stop, and restart** [ID: CP-EXT-SERVICES-ADMIN] [ADMIN: YES]
  Select an explicitly authorized, noncritical, startable, stoppable, non-disabled, non-paused test service whose affected dependencies are also non-paused (or require a disposable test environment), capture its initial `Status`, `StartType`, and affected dependent/dependency service states via `Get-Service`, exercise `Start`, `Restart` (while the service is `Running`, because `ServiceHelper.Search` only exposes Restart for a running service), and `Stop` in `Manage Windows services`, verify each runtime transition via `Get-Service`, and restore and verify the target and any affected dependent/dependency services to their captured baseline states.

- [ ] **Windows System Commands network adapter copy** [ID: CP-EXT-SYSCOM] [ADMIN: NO]
  Exercise safe network adapter copy inside `Windows system commands` without triggering destructive OS actions (`lock`, `shutdown`, or emptying a non-empty user Recycle Bin), preserving or isolating user clipboard state per the module profile.
  - **CP-EXT-SYSCOM.network-copy**: In `Windows system commands`, locate a network adapter IP item, invoke it, and observe that the copied Markdown adapter details contain the adapter's IP address (and paste cleanly into an owned Notepad fixture if checked).

- [ ] **Web Search and WinGet extensions** [ID: CP-EXT-WEB-WINGET] [ADMIN: NO]
  Verify Web Search launch and live WinGet package search without modifying machine-installed packages. Capture and restore `LocalState\websearch_history.json` (or use an isolated disposable Windows user profile) because Web Search updates a bounded history store.
  - **CP-EXT-WEB-WINGET.web-search**: Using `Web search` (`??`) with a safe query offers the search command and opens the default browser with the query URL; require an isolated disposable browser/user profile or a proven browser-state preservation method (closing the tab alone leaves the visit in a borrowed browser's history and site data), and restore `websearch_history.json` baseline afterward.
  - **CP-EXT-WEB-WINGET.winget-search**: Opening `WinGet` (`Search packages`) and querying `vscode` returns matching WinGet package entries (network and WinGet COM availability required; installing packages is excluded on a shared workstation).

- [ ] **Clipboard History extension** [ID: CP-EXT-CLIPBOARD] [ADMIN: NO]
  Requires an isolated **disposable Windows user profile** with Windows Clipboard History enabled (`Preserve` restores only the current clipboard, so placing a test token into a shared user's Clipboard History can leave entries behind or permanently evict existing items when full). Place an owned disposable text token on the clipboard, open `Clipboard History`, and verify the owned text token appears as a selectable history item without disclosing pre-existing entries.

- [ ] **PowerToys extension (`Microsoft.CmdPal.Ext.PowerToys`)** [ID: CP-EXT-POWERTOYS] [ADMIN: NO]
  With the shipped PowerToys extension enabled, search for a specific shipped `ModuleCommandCatalog` Settings-opening command (such as `Workspaces Settings`, preserving PowerToys Settings UI state — avoiding generic `"PowerToys Settings"` which can match Installed Apps instead, and avoiding unguarded state-mutating commands unless paired with that module's restoration plan) and verify the `Microsoft.CmdPal.Ext.PowerToys` command appears in results and navigates to its target PowerToys Settings page cleanly.

### Command Palette Settings, Extensions Manager, and Dock

- [ ] **Command Palette Settings search and breadcrumb navigation** [ID: CP-SETTINGS-SEARCH] [ADMIN: NO]
  Exercise the title-bar `CmdPal_SettingsSearch` box and result/back navigation inside `"Command Palette Settings"` using terms appropriate for the active UI language.
  - **CP-SETTINGS-SEARCH.results**: Submitting a valid query (e.g., `preview` on en-US or a localized setting/extension term such as `计算器`) via Enter and via `SettingsSearchShowAllResults` opens the search results page, moves keyboard focus out of the search box, navigates to a matching setting/extension, and returns via `PART_BackButton`.
  - **CP-SETTINGS-SEARCH.no-results**: Submitting an unmatched query (`zqxzqxzqx`) displays the empty-results state for that query.
  - **CP-SETTINGS-SEARCH.suggestions**: Selecting a page or provider suggestion from the dropdown (e.g., `General` or `Calculator` / localized equivalent) navigates directly to that destination page and clears search focus.

- [ ] **Extensions Manager: live toggle, search filter, and reload** [ID: CP-EXTMGR-TOGGLE] [ADMIN: NO]
  Exercise provider enablement and Extensions page controls inside `"Command Palette Settings"`.
  - **CP-EXTMGR-TOGGLE.disable-enable**: Disabling `Calculator` via `CmdPal_ExtensionPage_Enable` removes `com.microsoft.cmdpal.calculator` from the running palette without restarting `Microsoft.CmdPal.UI.exe`; re-enabling restores it live.
  - **CP-EXTMGR-TOGGLE.search-reload**: Filtering on `ExtensionsPage` updates `ItemCounterTextBlock` and shows the empty state for unmatched text; invoking `MoreButton` > `Reload extensions` completes cleanly.

- [ ] **Extensions Manager: command alias and global hotkey live pickup** [ID: CP-EXTMGR-BINDINGS] [ADMIN: NO]
  Modify Calculator's alias and global shortcut in `"Command Palette Settings"`, verify live effect in the same running `Microsoft.CmdPal.UI.exe` process, and restore originals.
  - **CP-EXTMGR-BINDINGS.alias**: Setting `CmdPal_ExtensionPage_AliasText` to a disposable alias updates `Aliases` in `settings.json` and activates Calculator via that alias without restarting `Microsoft.CmdPal.UI.exe`; restoring returns the original alias.
  - **CP-EXTMGR-BINDINGS.hotkey**: Assigning a disposable global shortcut (e.g., `Win+Ctrl+F12`) via `EditButton` updates `CommandHotkeys` in `settings.json` and opens Calculator directly when pressed; restoring clears/returns the original shortcut.

- [ ] **Dock (Preview): enable, auto-hide, and focus shortcut** [ID: CP-DOCK] [ADMIN: NO]
  Capture `EnableDock`, `DockSettings.AutoHide`, and `DockSettings.MonitorConfigs`, ensure at least one connected monitor is enabled for Dock (otherwise enabling Dock creates no window), exercise Dock configuration in `"Command Palette Settings"` > `Dock (Preview)` and live Dock window lifecycle, then restore all original Dock settings including `DockSettings.MonitorConfigs`.
  - **CP-DOCK.enable-disable**: With at least one connected monitor enabled in `DockSettings.MonitorConfigs`, enabling Dock persists `EnableDock: true` and creates a live Dock window; disabling Dock persists `EnableDock: false` and closes the Dock window.
  - **CP-DOCK.autohide**: Toggling `CmdPal_DockSettingsPage_AutoHide` persists `DockSettings.AutoHide` across page navigation and restores cleanly.
  - **CP-DOCK.focus-shortcut**: With Dock enabled, pressing the configured Dock focus shortcut (default `Win+Alt+J`) reveals and focuses the Dock window.
