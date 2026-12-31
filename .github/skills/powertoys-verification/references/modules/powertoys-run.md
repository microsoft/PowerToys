# PowerToys Run - module verification profile

## Module facts

| Field | Value |
|---|---|
| Module key / display name | `PowerToys Run` (Settings navigation AutomationId: `PowerLauncherNavItem`, under `SystemToolsNavItem`) |
| Source locations | `src/modules/launcher/PowerLauncher/`, `src/modules/launcher/Microsoft.Launcher/`, `src/modules/launcher/Plugins/`, `src/settings-ui/Settings.UI/SettingsXAML/Views/PowerLauncherPage.xaml` |
| General settings file | `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` (`enabled."PowerToys Run"`) |
| Module settings file | `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\settings.json` (~20–30 KB; embeds all built-in plugin metadata and options) |
| Internal caches / sidecars | `<RuntimeDataDir>\Settings\QueryHistory.json`, `UserSelectedRecord.json`, `ImageCache.json`, and `<RuntimeDataDir>\Settings\Plugins\Microsoft.Plugin.Shell\ShellPluginSettings.json` (where `<RuntimeDataDir>` is `<installDir>\UserData` in portable mode when present, otherwise `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run`; resolved via `Resolve-PtPowerToysRunRuntimeDataDir`) |
| Logs | `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\Logs\`, `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\LogsModuleInterface\` |
| Runtime host / UI stack | `PowerToys.PowerLauncher.exe` (WPF .NET process, resolved relative to the current-session `PowerToys.exe` directory) |
| Lifecycle class | `Resident` — launched by `Microsoft.Launcher` on enable (`-powerToysPid <pid> --started-from-runner`) and exited via `Run.Exit` on disable. Even when Runner is elevated, `Microsoft_Launcher::enable()` launches `PowerToys.PowerLauncher.exe` non-elevated (`RunNonElevatedFailsafe`). |
| Shipped default vs live state | Shipped default is **disabled** (`is_enabled_by_default() == false`); live `enabled."PowerToys Run"` and `properties.open_powerlauncher` (shipped default `Alt+Space`, `code: 32`) must be read from disk before driving. |
| Named events | `PowerLauncher.Invoke` (`Local\PowerToysRunInvokeEvent-30f26ad7-d36d-4c0e-ab02-68bb5ff3c4ab`), `Run.Exit` (`Local\PowerToysRunExitEvent-3e38e49d-a762-4ef1-88f2-fd4bc7481516`) |
| Main window identity | Rediscover dynamically via `Get-PtPowerToysRunWindow`: process `PowerToys.PowerLauncher`, `Title -ceq 'PowerToys.PowerLauncher'` (overwritten from XAML in `App.xaml.cs`), `ClassName` starting with `'HwndWrapper[PowerToys.PowerLauncher;;'` (use `.StartsWith(...)`, not PowerShell `-like`, because `[` is a wildcard character class). Nominal width is `640` DIP (`1600` physical px at 250% DPI). |

`SettingsReader` watches `PowerToys Run\settings.json` with a `FileSystemWatcher` and hot-reloads plugin enablement, `ActionKeyword`, `IsGlobal`, `WeightBoost`, `TabSelectsContextButtons`, and hotkey settings live without restarting `PowerToys.PowerLauncher.exe`.

## Entry paths

Choose the entry route according to what the assertion actually claims; never substitute a Named Event for a physical hotkey binding claim.

| Intent | Entry path | Destination state | What it proves |
|---|---|---|---|
| Verify physical hotkey activation or disabled non-activation | Focus an owned non-elevated foreground window, check integrity parity, and send the configured binding via `Send-PtChord` (default `Alt+Space`: `-Mods @([uint16]0x12) -Key ([uint16]0x20)`). | `LauncherVisible` (or stays `LauncherHidden` / `ModuleDisabled` when disabled) | End-to-end physical hotkey delivery through `RegisterHotKey` (or centralized hook when `use_centralized_keyboard_hook` is `true`). |
| Drive downstream plugin queries, tab navigation, or context actions | Signal `Invoke-PtSharedEvent -Name 'PowerLauncher.Invoke'` and wait with `Wait-PtPowerToysRunVisible -Visible $true`. | `LauncherVisible` | Downstream launcher surface, plugin execution, and result actions; bypasses physical hotkey registration. |
| Configure module toggle, tab behavior, or Plugin Manager | Borrow or navigate `PowerToys.Settings.exe` via `Set-PtSettingsUiState` (`SystemToolsNavItem` expanded -> `PowerLauncherNavItem`). | `SettingsPowerLauncherPage` | Real Settings UI control state, validation InfoBars, IPC persistence, and live hot-reload. |
| Verify module enable / disable lifecycle | Toggle `PowerToys Run` on `SettingsPowerLauncherPage` via `Set-PtModuleEnabled` with `Get-PtPowerToysRunLifecycleProfile`. | `ModuleDisabled` / `LauncherHidden` | Runner module enable/disable, `Run.Exit` process termination, and fresh process launch. |

Before driving, verify interactive desktop attachment (`pt-session-diagnose.ps1`), preserve original Settings state, snapshot `PowerToys Run` files with `Get-PtPowerToysRunFileSnapshots`, and open a `Preserve` clipboard session (`New-PtClipboardSession`) before any copy action. See [Fixtures and restoration](#fixtures-and-restoration).

## UI state-transition map

`SettingsPowerLauncherPage` can coexist independently with `LauncherHidden` or `LauncherVisible`; clicking Settings deactivates and hides `LauncherVisible` when `HideWhenDeactivated` is active.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| `ModuleDisabled` | Enable `PowerToys Run` toggle in `SettingsPowerLauncherPage` | `LauncherHidden` | `enabled."PowerToys Run"` is `true`; one `PowerToys.PowerLauncher.exe` process exists in Runner's session; main HWND exists with `Visible == false`. |
| `LauncherHidden` | Configured physical chord (`Alt+Space`) or `PowerLauncher.Invoke` | `LauncherVisible` | Main HWND (`Title == 'PowerToys.PowerLauncher'`) has `Visible == true`, `Width > 100`, `Height > 30`; `QueryTextBox` is present and focused. |
| `LauncherVisible` | `QueryTextBox` empty and `ShowPluginsOverview != None` | `LauncherOverview` | `pluginsHintsList` (`List`) is visible below `SearchBox`; `SuggestionsList` is collapsed. |
| `LauncherVisible` | Set non-empty query in `QueryTextBox` (`Set-PtPowerToysRunQuery`) | `LauncherResults` | `SuggestionsList` (`List`, `Name="Results"`) is visible with one or more `ListItem` rows. |
| `LauncherResults` | `Tab` / `Shift+Tab` with `TabSelectsContextButtons == true` | `LauncherResults` | Selected row's `Context Menu Items Collection` `ListItem` selection advances or retreats before moving to the next/previous result row. |
| `LauncherResults` | `Tab` / `Shift+Tab` with `TabSelectsContextButtons == false` | `LauncherResults` | `SuggestionsList` `ListItem` selection moves directly to the next/previous row; context buttons stay unselected. |
| `LauncherResults` | `Enter` on result (or invoke context button that returns `hideWindow == true`) | `LauncherHidden` | Main HWND returns to `Visible == false`; target action side effect (clipboard, launched process, Explorer, or foreground switch) occurs. |
| `LauncherVisible` | `Escape` (`Close-PtPowerToysRunWindow`) or window deactivation | `LauncherHidden` | Main HWND returns to `Visible == false`; no result action executes. |
| `LauncherHidden` | Disable `PowerToys Run` toggle in `SettingsPowerLauncherPage` | `ModuleDisabled` | `enabled."PowerToys Run"` is `false`; `PowerToys.PowerLauncher.exe` exits cleanly (`Run.Exit`). |
| `SettingsPowerLauncherPage` | Enter plugin name in `RunPluginUse > Edit` (`Set-PtPowerToysRunPluginFilter`) | `SettingsPluginFiltered` | Matching plugin `SettingsExpander` card is realized in the scroll container. |
| `SettingsPluginFiltered` | Expand plugin card (`Find-PtPowerToysRunPluginCard -Expand`) | `SettingsPluginExpanded` | `PowerLauncherActionKeyword`, `Include in global result`, and `PowerLauncherPluginWeightBoost` controls are realized inside the card. |

## Control locator and interaction index

**PowerToys Run main window (`PowerToys.PowerLauncher`).** Scope every command to `-w <Hwnd>` discovered by `Get-PtPowerToysRunWindow -VisibleOnly`. Because `Title` and `Path` child `TextBlock` elements carry static `AutomationProperties.Name` labels (`"Title"` / `"Subtitle"`), read result text from the parent `ListItem`'s `Name` (`Get-PtPowerToysRunResults`). Re-resolve transient `winapp` selectors after every query change or reopen.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Query input (`QueryTextBox`) | Main window > `Custom` (`AutomationId="SearchBox"`) > `Edit` (`AutomationId="QueryTextBox"`, `Name="Query"`) | `Set-PtPowerToysRunQuery` (`winapp ui set-value QueryTextBox "<query>" -w <hwnd>`); WPF `ValuePattern` bypasses active TSF IMEs and triggers query evaluation on `TextChanged`. Pass `-ForceRefresh` (or change the query string) if re-running the identical query after a Settings hot-reload. Focus `QueryTextBox` (`winapp ui focus QueryTextBox -w <hwnd>`) before physical `Tab` / `Shift+Tab` keystrokes. |
| Result list (`SuggestionsList`) | Main window > `Custom` (`AutomationId="ListBox"`) > `List` (`AutomationId="SuggestionsList"`, `Name="Results"`) > direct child `ListItem` | Navigate rows/buttons with physical `Send-PtChord` (`Tab` = `0x09`, `Shift+Tab` = `-Mods @([uint16]0x10) -Key ([uint16]0x09)`) because `Launcher_KeyDown` inspects `Keyboard.IsKeyDown(Key.LeftShift \| Key.RightShift)` (which `PostMessage`-based `winapp ui send-keys shift+tab` does not update). Execute selected row with `enter`. Re-inspect after query updates. |
| Context-action buttons | Selected result `ListItem` > `List` (`Name="Context Menu Items Collection"`) > child `ListItem` (exact action label, e.g. `"Copy key name (path) (Ctrl+C)"`) > `Button` (`AutomationId="commandButton"`) | Invoke via `winapp ui invoke <button-selector> -w <hwnd>` (or navigate via `Tab` and press `Enter`). Discover selectors freshly per query via `Get-PtPowerToysRunResults`. |
| Plugin hints overview | Main window > `List` (`AutomationId="pluginsHintsList"`) | Visible only when `QueryTextBox` is empty and `ShowPluginsOverview` is not `None`. |

**Settings > PowerToys Run (`PowerLauncherPage`).** Borrow the running `PowerToys.Settings.exe` HWND (`ClassName == 'WinUIDesktopWin32WindowClass'`) in `ResourcePlan` and navigate via `Set-PtSettingsUiState` (`SystemToolsNavItem` expanded -> `PowerLauncherNavItem`). WinUI 3 `ItemsRepeater` (`PluginsListView`) creates no UIA wrapper and recycles `Expander` containers, so `Expander.Name` can retain a previously bound plugin's name; always locate a plugin card through `Find-PtPowerToysRunPluginCard` (header `TextBlock` match -> ancestor `Expander` -> parent `SettingsExpander`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Enable PowerToys Run toggle | Settings window > `Group` (`AutomationId="PowerLauncherEnablePowerLauncher"`) > `Button` (`Name="PowerToys Run"`) | Drive via `Set-PtModuleEnabled` (`TogglePattern`); writes `enabled."PowerToys Run"` immediately and spawns or exits `PowerToys.PowerLauncher.exe`. |
| Tab through context buttons toggle | Settings window > `Group` (`AutomationId="PowerLauncherTabSelectsContextButtons"`) > `Button` (`Name="Tab through context buttons"`) | `TogglePattern.Toggle()`; persists `properties.tab_selects_context_buttons` to `PowerToys Run\settings.json` and hot-reloads in `SettingsReader`. |
| Plugin search filter | Settings window > `Group` (`AutomationId="RunPluginUse"`) > `Edit` (`AutomationId="TextBox"`, `Name="Search this list"`) | Capture pre-existing text via `Get-PtPowerToysRunPluginFilter` before changing; drive with `Set-PtPowerToysRunPluginFilter` (`ValuePattern.SetValue`). Restore and verify the captured original filter value during cleanup instead of unconditionally clearing to `""`. |
| Plugin card expander | Matched via `Find-PtPowerToysRunPluginCard -PluginName "<Name>" -Expand` (header `TextBlock` -> `Expander`) | `ExpandCollapsePattern.Expand()` / `Collapse()`; reveals keyword, global, weight boost, and additional plugin options. |
| Enable plugin toggle | Plugin `SettingsExpander` > `Button` (`Name="Enable plugin"`) | `TogglePattern.Toggle()`; persists plugin `Disabled` in `PowerToys Run\settings.json` immediately and hot-reloads in PowerToys Run. |
| Direct activation command | Plugin `SettingsExpander` > `Group` (`AutomationId="PowerLauncherActionKeyword"`) > `Edit` (`Name="Direct activation command"`) | `ValuePattern.SetValue(...)`; bound with `UpdateSourceTrigger=PropertyChanged`, so changes commit immediately to `settings.json` and hot-reload. |
| Include in global result | Plugin `SettingsExpander` > `CheckBox` (`Name="Include in global result"`) | `TogglePattern.Toggle()`; persists plugin `IsGlobal` immediately and enables/disables `PowerLauncherPluginWeightBoost`. |
| Global sort order score modifier (`WeightBoost`) | Plugin `SettingsExpander` > `Group` (`AutomationId="PowerLauncherPluginWeightBoost"`) > `Spinner` (`RangeValuePattern`, `[-20000, 20000]`) / `Edit` (`AutomationId="InputBox"`) | Requires plugin enabled and `IsGlobal == true`. Set via `RangeValuePattern.SetValue(<double>)` (or `InputBox` `ValuePattern.SetValue` followed by `Enter` / focus loss) to commit `WeightBoost` to `settings.json`. |
| Not-accessible plugin warning | Plugin `SettingsExpander` > error `InfoBar` (`x:Uid="Run_NotAccessibleWarning"`, English text `"Please define an activation command or allow this plugin to be used in the global results."`) | Appears dynamically when `!Disabled && !IsGlobal && string.IsNullOrWhiteSpace(ActionKeyword)`; inspect via `Find-PtPowerToysRunPluginCard` (collapsed visibility removes the node from UIA ControlView completely, whereas an open InfoBar below the scroll viewport can report `IsOffscreen=True`). |
| All plugins disabled warning | Settings page `InfoBar` (`x:Uid="Run_AllPluginsDisabled"`, English title `"PowerToys Run can't provide any results without plugins"`, message `"Enable at least one plugin to get started"`) | Appears when `EnablePowerLauncher` is `true` and every plugin has `Disabled == true`; read via `Get-PtPowerToysRunAllDisabledWarning` (`IsOpen=False` removes the node from UIA ControlView). |

## How to observe the results

Separate UIA control reads, JSON persistence, clipboard payloads, and runtime OS side effects; never treat a successful `set-value` or `send-keys` return as product proof.

- **Launcher result list and selection:** Use `Get-PtPowerToysRunResults` to parse `ListItem.Name` (`"<Title> : <SubTitle>"`) and enumerate context buttons by their parent `ListItem.Name` (`Copy path`, `Copy key name (path)`, `Open containing folder`, etc.). Use `Get-PtPowerToysRunTabState` to read native `SelectionItemPattern.IsSelected` on both result rows and context buttons across physical `Send-PtChord` `Tab` / `Shift+Tab` transitions (choose a multi-result query whose results do not rewrite `QueryTextBox`, such as `. cmd` on Program plugin). For localized Windows display languages, resolve packaged app display names via `Get-StartApps` (e.g. `Microsoft.WindowsCalculator_*`), and filter Service plugin queries with a search token (e.g. `! Windows`, `! WSearch`) so results populate deterministically.
- **Clipboard actions (Calculator Enter, Registry copy key, Windows Search copy path):** Wrap the copy trigger in `Invoke-PtClipboardWrite` with the live `PowerToys.PowerLauncher` `processId` and `processStartTicks` from `Get-PtResourceProcessIdentity`. Because Calculator copies via a temporary message-only window (`#51197`) that leaves `GetClipboardOwner() == 0`, pass `-ExpectedFlushedTextSha256` (UTF-8 SHA-256 of the expected copied text) so the clipboard lock verifies the exact flushed payload, and read back `Get-Clipboard -Raw` in `-Observe`.
- **Settings persistence and hot-reload:** Read `PowerToys Run\settings.json` with `Read-PtSharedFileText` + `ConvertFrom-Json` and verify the exact plugin entry (`Disabled`, `ActionKeyword`, `IsGlobal`, `WeightBoost`) or property (`properties.tab_selects_context_buttons`), **then** open PowerToys Run and observe live query behavior. A Settings UI value or JSON write alone does not prove `SettingsReader` hot-reload.
- **Process, Explorer, browser, and foreground actions:** Snapshot pre-existing PIDs / `CabinetWClass` HWNDs / browser windows before executing `Enter`. Verify newly spawned Win32/packaged PIDs (`Program`), newly opened Explorer window `LocationURL` via `Shell.Application` (`Folder`, `Windows Search` open-folder), exact foreground HWND via `Get-PtForegroundWindow` (`Window Walker`), and owned marker file content (`Shell`).
- **Observation limits:** System Commands `lock` and `shutdown` cannot be executed safely on a shared interactive desktop (`BLK-DESTRUCTIVE` for execution; UI surfacing can still be observed separately). Windows Search (`?`) depends on the Windows Search (`WSearch`) service and index state (`BLK-EXTERNAL-APP` / `BLK-ENV` if indexing is disabled or does not index the owned test path). Localization requires switching the Windows display language (`BLK-EXTERNAL-APP` when language packs or sign-out/re-logon are unavailable).

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| `PowerToys.PowerLauncher` HWND not matched by `ClassName -like 'HwndWrapper[PowerToys.PowerLauncher;;*'` | PowerShell `-like` interprets `[` as a wildcard character class. Use `Get-PtPowerToysRunWindow` (`.StartsWith('HwndWrapper[PowerToys.PowerLauncher;;')`) and check `.Rect.Right - .Rect.Left` (not `.Width`). | Driver filter defect, not a missing launcher window. |
| `Title` and `Path` child `TextBlock` nodes return empty or literal `"Subtitle"` in UIA | WPF `HighlightTextConverter` populates `Inlines`, and `Path` sets `AutomationProperties.Name="Subtitle"`. Read result text from the `SuggestionsList` `ListItem.Name` via `Get-PtPowerToysRunResults`. | Expected WPF UIA mapping, not blank results. |
| `Invoke-PtClipboardWrite` fails with ownerless clipboard error on Calculator Enter | PR `#51197` copies using a temporary message-only window that closes immediately (`GetClipboardOwner() == 0`). Supply `-ExpectedFlushedTextSha256` with the expected UTF-8 text hash. | Expected ownerless flush behavior; verifies copy only when SHA-256 matches under the lock. |
| `PowerToys.Settings` plugin `Expander.Name` shows a different plugin name (e.g., `"Folder"` on `"Calculator"`) | WinUI 3 `ItemsRepeater` recycles `Expander` containers. Filter via `Set-PtPowerToysRunPluginFilter` and locate the card via `Find-PtPowerToysRunPluginCard` (header `TextBlock` match). | UIA container recycling artifact, not wrong plugin data. |
| `Get-PtFileSetSnapshot` throws `Invalid Length or MaxBytes exceeded: settings.json` | `PowerToys Run\settings.json` is ~20–30 KB because it embeds metadata for all 20 built-in plugins. Use `Get-PtPowerToysRunFileSnapshots` (`-MaxBytes 1048576`). | Helper cap configuration; does not mean the settings file is corrupt. |
| `Alt+Space` opens a window's system menu instead of PowerToys Run | Verify `enabled."PowerToys Run"` is `true`, `PowerToys.PowerLauncher.exe` is running at matching integrity with the foreground fixture, and `open_powerlauncher` is actually `Alt+Space` (`code: 32`). | Check integrity/binding mismatch before attributing a hotkey defect to PowerToys Run. |
| Windows Search (`?`) returns no results for a newly created file | Check `WSearch` service status and verify the disposable file lives inside a Windows Search indexed folder (such as an owned folder under `%USERPROFILE%\Documents`) with bounded indexing wait. | Environment/indexing prerequisite (`BLK-EXTERNAL-APP` / `BLK-ENV`) if `WSearch` is stopped or unindexed, not a plugin crash. |
| `Alt+Space` fails right after re-enabling PowerToys Run via `Set-PtModuleEnabled` | `Set-PtModuleEnabled` returns `Ready` as soon as `PowerToys.PowerLauncher.exe` starts, before WPF `OnSourceInitialized` registers the global hotkey (`RegisterHotKey`). Call `Wait-PtPowerToysRunReady` before sending `Alt+Space`. | Startup readiness timing, not a broken hotkey binding. |
| `Set-PtModuleEnabled -Enabled $false` refuses with "unresolved clipboard obligation" | Earlier Calculator/Registry copy tests registered `PowerToys.PowerLauncher.exe` as an active clipboard writer under `New-PtClipboardSession`. Call `Complete-PtClipboardSession` before disabling PowerToys Run, and scroll `PowerLauncherEnablePowerLauncher` into view if Plugin Manager scrolled the Settings page down. | Shared session-safety release guard (`Assert-PtProcessRelease`), not a module disable defect. |
| `winapp ui send-keys shift+tab` moves forward instead of backward in PowerToys Run | `MainWindow.Launcher_KeyDown` checks `Keyboard.IsKeyDown(Key.LeftShift \| Key.RightShift)`, which `PostMessage` does not update. Focus `QueryTextBox` and send physical `Send-PtChord -Mods @([uint16]0x10) -Key ([uint16]0x09)`. | Input delivery mechanism limitation, not a `Shift+Tab` product defect. |
| Re-querying the identical text after a Settings plugin hot-reload shows stale/empty results | WPF `TextBox.TextChanged` does not fire when `ValuePattern.SetValue` writes the identical string already in `QueryTextBox`. Pass `-ForceRefresh` to `Set-PtPowerToysRunQuery` or use a different query expression. | Expected WPF `TextChanged` behavior, not broken hot-reload. |
| `PowerToys.Settings.exe` refuses `Invoke-PtOwnedProcessActivation` ("already has a borrowed process") | `PowerToys.Settings.exe` stays resident when open or tray-hosted. Resolve its `WinUIDesktopWin32WindowClass` HWND before run start and declare `Kind='Settings'` in `ResourcePlan`. | Ownership safety guard; never kill or adopt a borrowed Settings process. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Borrowed Settings window (`PowerToys.Settings.exe`, `WinUIDesktopWin32WindowClass`) | Any Settings / Plugin Manager / lifecycle case | Borrowed (`Kind='Settings'` in `ResourcePlan`); pre-navigation baseline captured automatically by `templates/verification-run.ps1`; capture original plugin filter via `Get-PtPowerToysRunPluginFilter`. For `PTR-LAUNCH-RESTART-ADMIN`, declare `AllowRunnerRestart=$true` before baseline capture and invoke the Settings restart button via `Restart-PtRunner -RestartAction`. | Restore the captured original plugin filter (`Set-PtPowerToysRunPluginFilter`), then template runs `Restore-PtSettingsUiSnapshot` (passing `-ReplacementIdentity` for `PTR-LAUNCH-RESTART-ADMIN` and restoring original Runner elevation) | `Get-PtPowerToysRunPluginFilter` matches original baseline and template Settings restoration check returns `PASS` |
| User clipboard (`New-PtClipboardSession -Policy 'Preserve'`) | Calculator, Registry copy-path, Windows Search copy-path | Run-owned STA keeper (`Kind='Clipboard'`); captures original formats before first copy | `Complete-PtClipboardSession -Guard $guard` in `Clipboard` phase | `Test-PtClipboardResolved -Guard $guard` returns `$true` |
| PowerToys Run config & caches (`Get-PtPowerToysRunFileSnapshots`) | Any run mutating settings, plugins, queries, or Shell commands | Existing or absent user files (`Kind='File'`); byte snapshots (plus explicit directory-existence tracking) of `%LOCALAPPDATA%\...\PowerToys Run\settings.json` and `<RuntimeDataDir>\Settings\{QueryHistory.json, UserSelectedRecord.json, ImageCache.json, Plugins\Microsoft.Plugin.Shell\ShellPluginSettings.json}` with `-MaxBytes 1048576` | Quiesce `PowerToys.PowerLauncher.exe` (disable Run and await exit/final flush), capture retained post-test snapshot (`$expected = Get-PtPowerToysRunFileSnapshots`), then call `Restore-PtPowerToysRunFileSnapshots -Snapshots $baseline -ExpectedSnapshots $expected` in `Files` phase | `Test-PtPowerToysRunFileSnapshotsMatch -Snapshots $baseline` returns `$true` (exact SHA-256 or original absence match) |
| Module enabled state (`Get-PtModuleLifecycleSnapshot`) | Any run executing queries/plugins (to quiesce writers before file restore) or `PTR-DISABLE` | Borrowed module state; baseline `enabled."PowerToys Run"` captured before first mutation (refreshed after any `PTR-LAUNCH-RESTART-ADMIN` transition) | Disable Run in `Quiesce` to flush caches, then `Restore-PtModuleLifecycleSnapshot` in `Lifecycle` phase after `Files` rollback so any relaunched host loads restored baseline files | `Get-PtModuleLifecycleState` matches original `Enabled` and `Ready`/`Disabled` contract |
| Owned non-elevated foreground / Window Walker fixture (`New-PtNotepadFixture` or disposable owned window) | `PTR-LAUNCH-UNELEVATED`, `PTR-DISABLE`, `PTR-PLUGIN-WINDOWWALKER` | Run-owned (`Kind='Other'`); receipt persisted in workspace | `Remove-PtNotepadFixture -Fixture $fix -DiscardFixtureEdits` | Fixture window/tab closed and temp file removed |
| Owned disposable folders, files, and Shell markers under `%TEMP%\ptr-*` (and indexed `%USERPROFILE%\Documents\ptr-search-*`) | `PTR-PLUGIN-FOLDER`, `PTR-PLUGIN-SHELL`, `PTR-PLUGIN-SEARCH` | Case/run-owned (`Kind='Other'`); collision-checked GUID names | Close any opened viewer/Explorer HWNDs first, then delete owned temp directories/files | `Test-Path` returns `$false` for all owned directories/files |
| Launched apps, Explorer windows, and browser windows (`Program`, `Folder`, `Search`, `Uri`) | Plugin launch cases | Case-owned; identified strictly by delta PID / start time or delta `CabinetWClass` HWND against pre-action baseline | Close owned Explorer HWNDs via `Shell.Application` `Quit()`, close owned Win32/packaged app PIDs cleanly (never close pre-existing user windows) | `[PtDesktop]::IsWindow([IntPtr]$hwnd)` is `$false` and owned PIDs have exited |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\LastKey` | `PTR-PLUGIN-REGISTRY-OPEN` (`[ADMIN: YES]`) | Borrowed HKCU value; captured via `Get-PtRegistrySnapshot` before opening Regedit | Close owned `regedit.exe` PID, then restore original `LastKey` existence/value | Readback matches captured `LastKey` baseline |

### Helper boundaries

- `Get-PtPowerToysRunFileSnapshots` resolves Settings storage (`%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run`) separately from runtime cache storage (`<installDir>\UserData` when present, else LocalAppData), guards `settings.json`, `QueryHistory.json`, `UserSelectedRecord.json`, `ImageCache.json`, and `ShellPluginSettings.json` with `-MaxBytes 1048576`, and tracks originally absent directories explicitly so rollback removes only attributable run-created files. It does not snapshot `Pinyin.json` and does not stop `PowerToys.PowerLauncher.exe`.
- `Restore-PtPowerToysRunFileSnapshots` requires a caller-retained `-ExpectedSnapshots` captured **after** quiescing `PowerToys.PowerLauncher.exe` (never re-captured lazily inside rollback), so intervening user edits fail closed rather than being overwritten.
- `PowerToys.PowerLauncher.exe` flushes in-memory `QueryHistory`, `UserSelectedRecord`, and `ImageCache` to disk on exit (`OnClosing`). Restoring files while Run is still running allows the live process to overwrite the restored baseline on its next exit; always quiesce Run before capturing `$expected` and restoring files.
- `Get-PtNativeWindow -Hwnd <hwnd>` throws `"Window no longer exists"` once a window is closed; verify window closure with `[PtDesktop]::IsWindow([IntPtr]$hwnd)`.
- `Find-PtPowerToysRunPluginCard` relies on English Settings labels (`Enable plugin`, `Include in global result`) on en-US Settings UI; under localized Settings UI, discover those buttons by control type (`Button` with `TogglePattern` inside the card header, `CheckBox` inside `SettingsExpander.Items`) and `AutomationId` (`PowerLauncherActionKeyword`, `PowerLauncherPluginWeightBoost`).

### Restoration order

1. **`Clipboard`**: `Complete-PtClipboardSession` restores the user's original clipboard and stops the STA keeper while `PowerToys.PowerLauncher.exe` is still alive (required before `Quiesce` / `PTR-DISABLE` because `Set-PtModuleEnabled` enforces `Assert-PtProcessRelease` on protected clipboard writer PIDs).
2. **`Ui`**: `Close-PtPowerToysRunWindow` dismisses any visible launcher window, and `Set-PtPowerToysRunPluginFilter` restores the original captured filter string (verify with `Get-PtPowerToysRunPluginFilter`).
3. **`Quiesce`**: Scroll `PowerLauncherEnablePowerLauncher` into view (`ScrollIntoView()`), disable PowerToys Run via `Set-PtModuleEnabled -Enabled $false`, wait for `PowerToys.PowerLauncher.exe` exit (final `QueryHistory`/`UserSelectedRecord`/`ImageCache` flush), and capture the retained post-test snapshot (`$expected = Get-PtPowerToysRunFileSnapshots`).
4. **`Files`**: Call `Restore-PtPowerToysRunFileSnapshots -Snapshots $baseline -ExpectedSnapshots $expected` (and restore `LastKey` if `PTR-PLUGIN-REGISTRY-OPEN` ran).
5. **`Lifecycle`**: Call `Restore-PtModuleLifecycleSnapshot` to restore original `enabled."PowerToys Run"` so any relaunched `PowerToys.PowerLauncher.exe` loads the restored baseline files cleanly (for `PTR-LAUNCH-RESTART-ADMIN`, also restore original Runner elevation and refresh the Settings replacement identity).
6. **`Windows`**: Close all owned Explorer HWNDs (`Shell.Application` `Quit()`), owned launched app PIDs, and `Remove-PtNotepadFixture`, then delete owned temp/indexed fixture directories.
7. **Template finalization**: `Restore-PtSettingsUiSnapshot`, `Restore-PtDesktopSnapshot`, and `Complete-PtResourceSession` verify borrowed Settings state and resource obligations.

### Restoration verification

- Clipboard: `Test-PtClipboardResolved -Guard $guard` returns `$true`.
- Launcher UI & plugin filter: `Get-PtPowerToysRunWindow -VisibleOnly` is `$null` and `Get-PtPowerToysRunPluginFilter` equals the captured original filter string.
- Files: `Test-PtPowerToysRunFileSnapshotsMatch -Snapshots $baseline` returns `$true` (exact SHA-256 or original absence match across settings and caches).
- Module lifecycle: `Get-PtModuleLifecycleState` matches baseline `Enabled` and `Status`.
- Owned windows/files: `[PtDesktop]::IsWindow([IntPtr]$hwnd)` is `$false` for every tracked HWND, every owned spawned PID has exited, and every owned temp/indexed fixture path is absent.

### Execution notes

- Capture `Get-PtModuleLifecycleSnapshot` for any run that executes queries or plugins (not only `PTR-DISABLE`) so `Quiesce` can stop `PowerToys.PowerLauncher.exe` before `Files` rollback and `Lifecycle` can restore original enablement cleanly.
- Run `PTR-PM-ALL-DISABLED-WARN` last among Plugin Manager cases and capture the exact set of originally enabled plugin names before toggling, confirming each plugin's `Disabled` transition in `settings.json` so every originally enabled plugin is re-enabled cleanly via Settings UI before cleanup.
- For `PTR-PLUGIN-SEARCH`, create the owned disposable file in an indexed location at the start of `Cases` so Windows Search has time to index it while earlier cases execute.

## References

- Shared guides: [pre-flight](../guides/pre-flight.md), [session safety](../guides/session-safety.md), [clipboard guard](../guides/clipboard-guard.md), [module lifecycle](../guides/module-lifecycle.md), [directory snapshots](../guides/directory-snapshots.md), [owned fixtures](../guides/owned-fixtures.md), [recording workflow](../guides/recording-workflow.md).
- Module helper: `scripts/pt-powertoys-run.ps1`.
- PowerToys source citations:
  - `src/modules/launcher/Microsoft.Launcher/LauncherConstants.h` (`LauncherConstants::ModuleKey`)
  - `src/modules/launcher/Microsoft.Launcher/dllmain.cpp` (`Microsoft_Launcher::is_enabled_by_default`, `enable`, `disable`, `on_hotkey`, `parse_hotkey`)
  - `src/modules/launcher/PowerLauncher/App.xaml.cs` (`App::Main`, `OnStartup`, `Current.MainWindow.Title = Constant.ExeFileName`)
  - `src/modules/launcher/PowerLauncher/MainWindow.xaml` & `MainWindow.xaml.cs` (`Launcher_KeyDown`, `OnClosing`, `OnDeactivated`)
  - `src/modules/launcher/PowerLauncher/LauncherControl.xaml` (`QueryTextBox`) & `ResultList.xaml` (`SuggestionsList`, `commandButton`)
  - `src/modules/launcher/PowerLauncher/SettingsReader.cs` (`ReadSettingsOnChange`, `ReadSettings`)
  - `src/modules/launcher/PowerLauncher/ViewModel/MainViewModel.cs` (`RegisterHotkey`, `OpenResultsEvent`, `Save`) & `ResultsViewModel.cs` (`SelectNextTabItem`, `SelectPrevTabItem`)
  - `src/modules/launcher/Plugins/Microsoft.PowerToys.Run.Plugin.Registry/Helper/RegistryHelper.cs` (`OpenRegistryKey` -> `LastKey` + elevated `regedit.exe -m`)
  - `src/settings-ui/Settings.UI/SettingsXAML/Views/PowerLauncherPage.xaml` & `ViewModels/PowerLauncherViewModel.cs`, `PowerLauncherPluginViewModel.cs` (`ShowNotAccessibleWarning`, `ShowAllPluginsDisabledWarning`, `WeightBoost` `[-20000, 20000]`)
