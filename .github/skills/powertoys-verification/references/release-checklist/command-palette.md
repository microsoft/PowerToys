# Command Palette - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires authorized elevation.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Preserve PowerToys `settings.json`, Command Palette `%LOCALAPPDATA%\Packages\Microsoft.CommandPalette_8wekyb3d8bbwe\LocalState\settings.json`, `state.json`, any extension-owned bookmarks/history stores, clipboard contents, and borrowed PowerToys Settings UI state before mutating them.
- Use disposable, collision-checked fixtures (temporary Win32 Start-menu `.lnk`, indexed `.txt`/folder under Documents, temporary bookmarks, disposable alias/hotkey) and remove only owned creations; never close pre-existing user windows or delete pre-existing bookmarks/history.
- Declare `Microsoft.CmdPal.UI.exe` and `Microsoft.CmdPal.Ext.PowerToys.exe` ownership/borrowed boundaries before tests that can activate them; verify exact baseline restoration after final writes.
- Do not execute destructive OS or machine-state actions (`lock`, `shutdown`, emptying a non-empty user Recycle Bin, WinGet package install, PowerToys uninstall) on a shared non-disposable desktop.
- See [the Command Palette module profile](../modules/command-palette.md) for interaction, window discovery, observation, and cleanup details.

## Command Palette (36 items)

### Installation, lifecycle, and activation

- [ ] **Install and uninstall package registration with PowerToys** [ID: CP-INSTALL] [ADMIN: YES]
  Verify Command Palette MSIX package lifecycle alongside PowerToys installation and uninstallation (uninstall check requires an authorized disposable test environment).
  - **CP-INSTALL.present**: With PowerToys installed, `Microsoft.CommandPalette` is registered in Windows Installed Apps / `Get-AppxPackage` matching the installed PowerToys build.
  - **CP-INSTALL.uninstall**: Uninstalling PowerToys removes `Microsoft.CommandPalette` from Windows Installed Apps / `Get-AppxPackage`.

- [ ] **PowerToys Settings toggle, launch cards, and global activation shortcut** [ID: CP-LIFECYCLE] [ADMIN: NO]
  Exercise module enablement, shortcut activation, dismissal, and PowerToys Settings cards while PowerToys runs unelevated.
  - **CP-LIFECYCLE.unelevated**: With Command Palette enabled in PowerToys Settings (`CmdPalNavItem`) while PowerToys runs unelevated, pressing the configured activation shortcut (default `Win+Alt+Space`) shows the `"Command Palette"` window with `MainSearchBox` ready, and `Escape` hides/cloaks it while keeping `Microsoft.CmdPal.UI.exe` resident.
  - **CP-LIFECYCLE.disable**: Disabling Command Palette in PowerToys Settings terminates `Microsoft.CmdPal.UI.exe`; pressing the activation shortcut afterward neither launches the process nor shows the window. Re-enabling restarts the process and restores shortcut activation.
  - **CP-LIFECYCLE.settings-cards**: Clicking the Launch (`x-cmdpal:`) and Settings (`x-cmdpal://settings`) cards on the PowerToys Settings Command Palette page opens `"Command Palette"` and `"Command Palette Settings"` respectively.

- [ ] **Elevated PowerToys startup and restart activation** [ID: CP-ADMIN-START] [ADMIN: YES]
  Verify activation shortcut behavior when PowerToys runs elevated.
  - **CP-ADMIN-START.startup**: When PowerToys starts elevated as administrator, pressing the configured activation shortcut brings up `"Command Palette"`.
  - **CP-ADMIN-START.restart**: After restarting PowerToys as administrator via the Settings "Restart PowerToys as administrator" button, pressing the configured activation shortcut brings up `"Command Palette"`.

- [ ] **System tray icon and quick actions settings** [ID: CP-TRAY] [ADMIN: NO]
  Configure Command Palette's tray icon visibility and click behavior in Command Palette Settings > General, then restore the original values.
  - **CP-TRAY.visibility**: Toggling `Show system tray icon` persists `ShowSystemTrayIcon` to `settings.json` and updates the tray icon presence without crashing `Microsoft.CmdPal.UI.exe`.
  - **CP-TRAY.click-action**: Changing `Tray icon click action` (`Open quick actions` vs `Open Command Palette`) persists `TrayIconClickAction` to `settings.json` and retains the selection after navigating away and returning.

- [ ] **External `x-cmdpal://` protocol links** [ID: CP-PROTOCOL] [ADMIN: NO]
  Verify protocol deep-link routing and external command link policy persistence.
  - **CP-PROTOCOL.settings-link**: Launching `x-cmdpal://settings/appearance` opens `"Command Palette Settings"` directly to the Personalization (Appearance) page.
  - **CP-PROTOCOL.external-toggle**: Toggling `Allow external command links` (`CmdPal_GeneralPage_EnableExternalCommandLinks`) persists `EnableExternalCommandLinks` in `settings.json` live without restarting `Microsoft.CmdPal.UI.exe`.

### Search, input, navigation, and layout

- [ ] **Search input behavior, Escape handling, and navigation** [ID: CP-SEARCH-INPUT] [ADMIN: NO]
  Exercise search text retention, Escape key stages, and multi-line search configuration in `"Command Palette"`.
  - **CP-SEARCH-INPUT.escape**: With default Escape behavior (`ClearSearchFirstThenGoBack`), pressing `Escape` with text in `MainSearchBox` clears the search box without closing the palette; pressing `Escape` on an empty nested page navigates back; pressing `Escape` on an empty Home hides/cloaks the window.
  - **CP-SEARCH-INPUT.keep-query**: Toggling `Keep previous query` in General Settings persists `KeepPreviousQuery` to `settings.json`; when enabled, dismissing and reopening Command Palette preserves the previous Home search text.
  - **CP-SEARCH-INPUT.back-retains-query**: Typing a query on Home, opening a matching extension page, and returning via `BackButton` retains the Home search text.
  - **CP-SEARCH-INPUT.multiline**: Toggling `Multiline search input` in General Settings persists `MultilineSearchInput` to `settings.json` and updates multi-line input support in `MainSearchBox`.

- [ ] **Compact mode and vertical launch position** [ID: CP-COMPACT] [ADMIN: NO]
  Configure compact opening mode in Personalization, observe the palette's compact and expanded states, then restore the original values.
  - **CP-COMPACT.toggle**: Enabling compact opening mode persists `CompactMode: true` to `settings.json`; reopening Command Palette opens collapsed to the search bar and expands to show results when a query is entered.
  - **CP-COMPACT.position**: Adjusting the compact center height percentage persists `CompactCenterHeightPercentage` to `settings.json` and retains the value across page navigation.

- [ ] **Quick Access Shelf, pinned commands, and recent commands** [ID: CP-SHELF-PIN] [ADMIN: NO]
  Pin and unpin a command, toggle the Quick Access Shelf, and check recent-command settings without losing pre-existing user pins.
  - **CP-SHELF-PIN.pin-unpin**: Pinning an unpinned built-in command via `MoreContextMenuButton` adds it to `PinnedCommands` in `settings.json` and shows it in the pinned area; unpinning removes only that owned pin from UI and `settings.json`.
  - **CP-SHELF-PIN.shelf-toggle**: Toggling `Quick access shelf` in Personalization persists `ShowQuickAccessShelf` to `settings.json` and toggles the shelf surface visibility when shelf items are present.
  - **CP-SHELF-PIN.recent-settings**: Changing `Recent commands on Home` in General Settings persists `RecentCommandsOnHome` to `settings.json` and retains the selection after returning to General Settings.

- [ ] **Personalization, theme, backdrop, interaction, and language** [ID: CP-PERSONALIZATION] [ADMIN: NO]
  Update Personalization and Language controls in Command Palette Settings, verify persistence in `settings.json`, and restore original values.
  - **CP-PERSONALIZATION.theme-backdrop**: Changing App theme (`Default`/`Light`/`Dark`), Backdrop style, and `Disable animations` persists `Theme`, `BackdropStyle`, and `DisableAnimations` to `settings.json` without restarting `Microsoft.CmdPal.UI.exe`.
  - **CP-PERSONALIZATION.interaction**: Toggling `Automatically expand app details` (`CmdPal_AppearancePage_ShowAppDetails`), `Single click activates`, and `Backspace goes back` persists `ShowAppDetails`, `SingleClickActivates`, and `BackspaceGoesBack` to `settings.json`.
  - **CP-PERSONALIZATION.language**: Selecting an explicit app language override in General Settings persists `Language` to `settings.json` (language override takes effect on restart; restore original value afterward).

- [ ] **Fallback v2 grouped results and fallback ranker** [ID: CP-FALLBACK] [ADMIN: NO]
  Verify Fallback v2 search results on Home and the fallback ranker dialog in Extensions Settings.
  - **CP-FALLBACK.grouped**: Typing a general query on Home (such as `12+34` or a Windows Setting name) displays Fallback v2 results grouped under section headings without stalling search.
  - **CP-FALLBACK.ranker**: Opening Extensions > `MoreButton` > Reorder fallbacks opens `FallbackRankerDialog`, displays fallback providers, and cancels cleanly without altering `FallbackRanks`.

### Core built-in extensions

- [ ] **Installed Apps extension (standard user)** [ID: CP-EXT-APPS] [ADMIN: NO]
  Launch both a safe Win32 GUI application and a packaged Windows app through `Search apps`, then close only the launched owned windows.
  - **CP-EXT-APPS.win32**: In `Search apps`, searching for a safe Win32 GUI application (such as `Character Map` / `charmap.exe`, or a disposable Start-menu `.lnk` pointing to `winver.exe` staged before host startup) and pressing Enter launches that Win32 application.
  - **CP-EXT-APPS.packaged**: In `Search apps`, searching for a packaged app (`Settings` or `Calculator`, matching OS display language) and pressing Enter opens the packaged app window.

- [ ] **Installed Apps launch Win32 application as administrator** [ID: CP-EXT-APPS-ADMIN] [ADMIN: YES]
  In `Search apps`, select a Win32 application and invoke `Run as administrator` from its context menu; verify the target process launches elevated.

- [ ] **Calculator extension and persistent history** [ID: CP-EXT-CALC] [ADMIN: NO]
  Evaluate expressions via `Calculator` (or `=` alias) with clipboard preservation enabled.
  - **CP-EXT-CALC.evaluate-copy**: Entering `1+2` returns `3` and `(12-3)*4` returns `36`; pressing Enter on the result copies the exact computed value to the clipboard.
  - **CP-EXT-CALC.history**: Reopening `Calculator` with an empty query shows the previously evaluated calculation in Calculator history.

- [ ] **File Search (Indexer) extension** [ID: CP-EXT-FILES] [ADMIN: NO]
  Using an owned indexed `.txt` file and owned indexed folder under an indexed user directory (such as `Downloads` or `Documents`; requires Windows Search indexing), exercise file open, copy path, show in folder, and browse folder.
  - **CP-EXT-FILES.open**: In `Search files`, searching for the owned indexed `.txt` file and invoking `PrimaryCommandButton` (or Enter) opens the file in its default text editor.
  - **CP-EXT-FILES.copy-path**: Selecting the owned indexed file and invoking `Copy path` via `MoreContextMenuButton` copies the exact file path to the clipboard.
  - **CP-EXT-FILES.show-folder**: Invoking `Show in folder` opens File Explorer to the containing folder with the owned file selected.
  - **CP-EXT-FILES.browse-folder**: Selecting the owned indexed folder and invoking `SecondaryCommandButton` (`Browse`) lists its owned child file inside Command Palette.

- [ ] **Run Commands (Shell) extension** [ID: CP-EXT-SHELL] [ADMIN: NO]
  Open `Run commands` (`>`), execute a disposable local command (`cmd.exe /d /c echo <token>>"<temp-marker>"`), and verify the marker file is created with the exact token.

- [ ] **Window Walker extension (standard user)** [ID: CP-EXT-WINDOWWALKER] [ADMIN: NO]
  With an owned Win32 fixture window minimized behind an owned decoy window, open `Switch between open windows` (`<`), filter by the target window's unique title, and press Enter; verify the target window is restored and becomes the foreground window.

- [ ] **Window Walker extension when PowerToys runs as admin** [ID: CP-EXT-WINDOWWALKER-ADMIN] [ADMIN: YES]
  When PowerToys is running as administrator, open `Switch between open windows` and select an owned open window; verify focus switches to that window.

- [ ] **Bookmarks extension** [ID: CP-EXT-BOOKMARKS] [ADMIN: NO]
  Add, open, and delete an owned folder bookmark without touching pre-existing user bookmarks.
  - **CP-EXT-BOOKMARKS.add-open**: Opening `Add bookmark`, saving an owned temp directory path with a unique name, then searching that name on Home and pressing Enter opens File Explorer to the owned folder.
  - **CP-EXT-BOOKMARKS.delete**: Selecting the owned bookmark, opening `MoreContextMenuButton` > `Delete`, and confirming removes it so searching its name no longer returns the bookmark.

- [ ] **Time and Date extension** [ID: CP-EXT-TIMEDATE] [ADMIN: NO]
  Open `Time and date` (`)`), query `now`, `year`, and `week`, and verify each returned result matches the local system clock/calendar and copies to the clipboard on Enter.

- [ ] **Registry extension navigation and copy key path** [ID: CP-EXT-REGISTRY] [ADMIN: NO]
  Enter the `:` alias (or open `Browse the Windows registry`), navigate to `HKEY_CURRENT_USER\Software`, and invoke `SecondaryCommandButton` (`Copy key name (path)`); verify `HKEY_CURRENT_USER\Software` is copied to the clipboard.

- [ ] **Registry extension open key in Registry Editor** [ID: CP-EXT-REGISTRY-ADMIN] [ADMIN: YES]
  Enter the `:` alias, navigate to a registry key such as `HKEY_CURRENT_USER\Software`, and invoke the primary `Open` command; verify elevated `regedit.exe` opens.

- [ ] **Windows Settings extension** [ID: CP-EXT-WINSETTINGS] [ADMIN: NO]
  Open `Windows Settings` (`$`), search for `Power and sleep` (or another standard Windows Settings page), and press Enter; verify Windows Settings opens, then close only the newly created Settings window.

### System, productivity, and PowerToys extensions

- [ ] **Windows Terminal Profiles extension (standard user)** [ID: CP-EXT-TERMINAL] [ADMIN: NO]
  Search `Open Windows Terminal profiles` (requires Windows Terminal installed), open the profile list, invoke a profile, verify a new owned Windows Terminal window opens, and close only that owned window.

- [ ] **Windows Terminal Profiles launch as administrator** [ID: CP-EXT-TERMINAL-ADMIN] [ADMIN: YES]
  In `Open Windows Terminal profiles`, invoke `Open as administrator` on a profile and verify an elevated Windows Terminal window opens.

- [ ] **Windows Services extension (list and filter)** [ID: CP-EXT-SERVICES] [ADMIN: NO]
  Open `Manage Windows services`, filter for a known Windows service (such as `Windows Search` or `Event Log`), and verify the matching service item and status appear without mutating service state.

- [ ] **Windows Services start, stop, and restart** [ID: CP-EXT-SERVICES-ADMIN] [ADMIN: YES]
  In `Manage Windows services`, start, stop, and restart a safe reversible test service, verify each runtime transition via `Get-Service`, and restore its original service state.

- [ ] **Windows System Commands extension** [ID: CP-EXT-SYSCOM] [ADMIN: NO]
  Exercise safe network adapter copy and verify destructive power/system command listing without triggering unsafe workstation mutations.
  - **CP-EXT-SYSCOM.network-copy**: In `Windows system commands`, locate a network adapter IP item, invoke it, and verify the copied IP address matches the adapter's value (and pastes cleanly into an owned Notepad fixture if checked).
  - **CP-EXT-SYSCOM.system-entries**: Querying `lock`, `empty recycle bin`, and `shutdown` inside `Windows system commands` lists each expected command (actual execution of `lock`, `shutdown`, or emptying a non-empty user Recycle Bin requires an isolated disposable environment).

- [ ] **Web Search and WinGet extensions** [ID: CP-EXT-WEB-WINGET] [ADMIN: NO]
  Verify Web Search launch and live WinGet package search without modifying machine-installed packages.
  - **CP-EXT-WEB-WINGET.web-search**: Using `Web search` (`??`) with a safe query offers the search command and opens the default browser with the query URL (requires safe browser tab/window cleanup or isolated profile).
  - **CP-EXT-WEB-WINGET.winget-search**: Opening `WinGet` (`Search packages`) and querying `vscode` returns matching WinGet package entries (network and WinGet COM availability required; installing packages is excluded on a shared workstation).

- [ ] **Clipboard History extension** [ID: CP-EXT-CLIPBOARD] [ADMIN: NO]
  With Windows Clipboard History enabled and an owned disposable text token placed on the clipboard under `Preserve` guard, open `Clipboard History` and verify the owned text token appears as a selectable history item without disclosing pre-existing user clipboard entries.

- [ ] **Performance Monitor and Remote Desktop extensions** [ID: CP-EXT-PERF-RDP] [ADMIN: NO]
  Open the Performance Monitor and Remote Desktop built-in extensions and verify their surfaces load cleanly.
  - **CP-EXT-PERF-RDP.perfmon**: Opening `Performance Monitor` displays system metric items/cards (CPU, Memory, GPU, Disk, Network, Overview) without crashing `Microsoft.CmdPal.UI.exe`.
  - **CP-EXT-PERF-RDP.rdp**: Opening `Remote Desktop` loads its list page and accepts typing an arbitrary hostname query without initiating a connection.

- [ ] **PowerToys extension (`Microsoft.CmdPal.Ext.PowerToys`)** [ID: CP-EXT-POWERTOYS] [ADMIN: NO]
  With the shipped PowerToys extension enabled, search for a PowerToys command (such as `PowerToys Settings` or a module command) and verify entries from `Microsoft.CmdPal.Ext.PowerToys` appear in results and invoke cleanly.

### Command Palette Settings, Extensions Manager, and Dock

- [ ] **Command Palette Settings search and breadcrumb navigation** [ID: CP-SETTINGS-SEARCH] [ADMIN: NO]
  Exercise the title-bar `CmdPal_SettingsSearch` box and result/back navigation inside `"Command Palette Settings"`.
  - **CP-SETTINGS-SEARCH.results**: Submitting `preview` via Enter and via `SettingsSearchShowAllResults` opens `"Results for 'preview'"`, moves keyboard focus out of the search box, navigates to `Automatically expand app details` (`CmdPal_AppearancePage_ShowAppDetails`), and returns via `Back`.
  - **CP-SETTINGS-SEARCH.no-results**: Submitting an unmatched query (`zqxzqxzqx`) displays `"No settings, commands, or extensions found. Try a different search term."`.
  - **CP-SETTINGS-SEARCH.suggestions**: Selecting a page suggestion (`General`) and a provider suggestion (`Calculator`) from the suggestion dropdown opens each destination page and clears search focus.

- [ ] **Extensions Manager: live toggle, search filter, and reload** [ID: CP-EXTMGR-TOGGLE] [ADMIN: NO]
  Exercise provider enablement and Extensions page controls inside `"Command Palette Settings"`.
  - **CP-EXTMGR-TOGGLE.disable-enable**: Disabling `Calculator` via `CmdPal_ExtensionPage_Enable` removes `com.microsoft.cmdpal.calculator` from the running palette without restarting `Microsoft.CmdPal.UI.exe`; re-enabling restores it live.
  - **CP-EXTMGR-TOGGLE.search-reload**: Filtering on `ExtensionsPage` updates `ItemCounterTextBlock` and shows the empty state for unmatched text; invoking `MoreButton` > `Reload extensions` completes cleanly.

- [ ] **Extensions Manager: command alias and global hotkey live pickup** [ID: CP-EXTMGR-BINDINGS] [ADMIN: NO]
  Modify Calculator's alias and global shortcut in `"Command Palette Settings"`, verify live effect in the same running `Microsoft.CmdPal.UI.exe` process, and restore originals.
  - **CP-EXTMGR-BINDINGS.alias**: Setting `CmdPal_ExtensionPage_AliasText` to a disposable alias updates `Aliases` in `settings.json` and activates Calculator via that alias without restarting `Microsoft.CmdPal.UI.exe`; restoring returns the original alias.
  - **CP-EXTMGR-BINDINGS.hotkey**: Assigning a disposable global shortcut (e.g., `Win+Ctrl+F12`) via `EditButton` updates `CommandHotkeys` in `settings.json` and opens Calculator directly when pressed; restoring clears/returns the original shortcut.

- [ ] **Extension Gallery page** [ID: CP-GALLERY] [ADMIN: NO]
  Navigate to `Gallery` in `"Command Palette Settings"` (or via `x-cmdpal://extensions/gallery`) and verify the Extension Gallery page loads its feed/search UI cleanly without installing any extension (network-dependent).

- [ ] **Dock (Preview): enable, appearance, auto-hide, and focus shortcut** [ID: CP-DOCK] [ADMIN: NO]
  Exercise Dock configuration in `"Command Palette Settings"` > `Dock (Preview)` and live Dock window lifecycle, then restore the original Dock settings.
  - **CP-DOCK.enable-disable**: Enabling Dock persists `EnableDock: true` and creates a live Dock window; disabling Dock persists `EnableDock: false` and closes the Dock window.
  - **CP-DOCK.autohide**: Toggling `CmdPal_DockSettingsPage_AutoHide` persists `DockSettings.AutoHide` across page navigation and restores cleanly.
  - **CP-DOCK.appearance**: Changing a Dock appearance control (such as position, size, backdrop, or always-on-top) persists under `DockSettings` in `settings.json` without crashing `Microsoft.CmdPal.UI.exe`.
  - **CP-DOCK.focus-shortcut**: With Dock enabled, pressing the configured Dock focus shortcut (default `Win+Alt+J`) reveals and focuses the Dock window.
