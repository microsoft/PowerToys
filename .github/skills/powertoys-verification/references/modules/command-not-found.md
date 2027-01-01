# Command Not Found - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module key / display name | `CmdNotFound` / `Command Not Found` |
| Source locations | `src/modules/cmdNotFound/CmdNotFoundModuleInterface/dllmain.cpp`; `src/settings-ui/Settings.UI/SettingsXAML/Views/CmdNotFoundPage.xaml`; `src/settings-ui/Settings.UI/ViewModels/CmdNotFoundViewModel.cs`; `src/settings-ui/Settings.UI/Assets/Settings/Scripts/*.ps1` |
| Lifecycle class | `OnDemand` (no resident background executable, no PowerToys `settings.json` property store, and no Enable/Disable `ToggleSwitch`; `PowerToys.CmdNotFoundModuleInterface.dll` is registered `DefaultEnabled::Yes` in `src/runner/main.cpp` and only invokes `EnableModule.ps1` / `DisableModule.ps1` non-elevated at Runner startup when a GPO rule forces enabled or disabled) |
| Configuration & target files | PowerShell 7 `$PROFILE` (resolved dynamically via `Resolve-PtCommandNotFoundPwsh`, commonly `%USERPROFILE%\Documents\PowerShell\Microsoft.PowerShell_profile.ps1` or under OneDrive Known Folder Move); installed scripts under `<PowerToysInstallDir>\WinUI3Apps\Assets\Settings\Scripts\` |
| Profile registration markers | Current GUID comment `#f45873b3-b655-43a6-b217-97c00aa0db58` wrapping `Import-Module -Name Microsoft.WinGet.CommandNotFound`; legacy GUID `#34de4b3d-13a8-4540-b76d-b9e8d3851756` wrapping `Import-Module "<InstallDir>\WinUI3Apps\..\WinGetCommandNotFound.psd1"` (matching `CmdNotFoundViewModel`'s literal `-scriptPath "{AssemblyDirectory}\.."` argument) |
| Runtime prerequisites | PowerShell `>= 7.4` (`pwsh.exe` or `pwsh-preview.cmd` on `Machine` + `User` `PATH`, with `Machine` searched before `User` because `CmdNotFoundViewModel` rebuilds process `PATH` as `Machine;User`); `Microsoft.WinGet.Client` PowerShell module `>= 1.29.380`; `Microsoft.WinGet.CommandNotFound` module (`FeedbackProvider` ID `09cd038b-a75f-4d91-8f71-f29e1ab480dc`) |
| GPO policy value | `HKLM\SOFTWARE\Policies\PowerToys\ConfigureEnabledUtilityCmdNotFound` (`REG_DWORD`: `1` = force-enabled, `0` = force-disabled) |
| Installer hooks | `UninstallCommandNotFoundModuleCA` runs `DisableModule.ps1`; `UpgradeCommandNotFoundModuleCA` runs `UpgradeModule.ps1` (`installer/PowerToysSetupCustomActionsVNext/CustomAction.cpp`) |
| Logs | Runner/Settings log files (`Logger.LogInfo(result)` in Settings UI; `cmd-not-found` logger in `CmdNotFoundModuleInterface`) plus the read-only `Installation logs` TextBox on `CmdNotFoundPage` |

**Key operating facts:**
- Opening `CmdNotFoundPage` immediately runs `CheckCmdNotFoundRequirements.ps1` via `pwsh.exe` (falling back to `pwsh-preview.cmd`). If `$PROFILE` does not yet exist, `CheckCmdNotFoundRequirements.ps1` **creates an empty `$PROFILE` file as a side effect of navigating to the page**. Capture `$PROFILE` before navigating to `CmdNotFoundNavItem`.
- `CmdNotFoundViewModel.RunPowerShellScript` captures `StandardOutput` synchronously on the UI thread (`RedirectStandardOutput = true`) and does **not** redirect `StandardError`. PowerShell stderr errors do not appear in the `Installation logs` TextBox.
- `CheckCmdNotFoundRequirements.ps1` runs hidden (`CreateNoWindow = true`). `InstallPowerShell7.ps1`, `InstallWinGetClientModule.ps1`, `EnableModule.ps1`, and `DisableModule.ps1` launch `pwsh.exe` / `powershell.exe` without `CreateNoWindow`, so a brief console window can flash while the script runs.

## Entry paths

Choose the entry path by the assertion being verified:

| Intent | Entry route | Destination / state | What it proves |
|---|---|---|---|
| Inspect prerequisites, `Refresh`, `Install`, `Uninstall`, or `Installation logs` | Surface borrowed `PowerToys.Settings` (`Show-PtSettingsForObservation -Hwnd $hwnd -RevealNavigation`), expand `AdvancedNavItem`, and select `CmdNotFoundNavItem` | `CmdNotFoundPage` (`Initial check settled`) | Real Settings UIA bindings, `CmdNotFoundViewModel` script execution, and live `Installation logs` updates |
| Verify PowerShell 7 `$PROFILE` load and interactive WinGet suggestion | Launch a fresh `pwsh.exe` session **without** `-NoProfile` via `Test-PtCommandNotFoundSession` (startup/provider check) and `Test-PtCommandNotFoundInteractiveSuggestion` (headless ConPTY interactive `ConsoleHost`) (`scripts/pt-command-not-found.ps1`) | Fresh PowerShell 7 process | Authentic `$PROFILE` execution, `Microsoft.WinGet.CommandNotFound` import, `FeedbackProvider` registration (`09cd038b-a75f-4d91-8f71-f29e1ab480dc`), and automatic interactive-shell WinGet suggestion emission |
| Verify Group Policy enforcement (`[ADMIN: YES]`) | Configure `HKLM\SOFTWARE\Policies\PowerToys\ConfigureEnabledUtilityCmdNotFound`, restart PowerToys Runner via `Restart-PtRunner`, then inspect `$PROFILE` and `CmdNotFoundPage` | Runner startup (`CmdNotFound::CmdNotFound`) -> Settings GPO state | Non-elevated policy script execution (`RunNonElevatedAndWait`) and GPO InfoBar / button disablement |
| Verify PowerToys uninstaller cleanup (disposable environment only) | With module registered in `$PROFILE`, run the PowerToys uninstaller | `UninstallCommandNotFoundModuleCA` (`DisableModule.ps1`) | Installer custom action removes `#f45873b3-...` registration block from `$PROFILE` |

Establish [session safety](../guides/session-safety.md) and capture `$PROFILE` via `Get-PtCommandNotFoundProfileSnapshot` **before** navigating Settings to `CmdNotFoundNavItem`.

## UI state-transition map

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Any Settings page (window minimized or hidden) | `Show-PtSettingsForObservation -Hwnd $hwnd -RevealNavigation` | Settings visible with navigation rail | `WinUIDesktopWin32WindowClass` visible; `*NavItem` elements resolvable |
| Settings visible (other page) | Expand `AdvancedNavItem` (if collapsed), select `CmdNotFoundNavItem` | `CmdNotFoundPage` (`CheckCmdNotFoundRequirements.ps1` settled) | `CmdNotFoundEnable` (`SettingsExpander`, whose direct child `Button` `ClassName="Microsoft.UI.Xaml.Controls.Expander"` exposes `expandState="expanded"`), `CmdNotFoundPowerShellDetection`, `CmdNotFoundWinGetClientDetection`, and read-only `Edit` named `Installation logs` populated with inline `[PSVersion, ...]` pairs and `PowerShell 7.4 or greater` status |
| `CmdNotFoundPage` (unregistered or legacy GUID in `$PROFILE`) | Invoke `Refresh` (`Hyperlink` in `CmdNotFoundEnable`) | `CmdNotFoundPage` (unregistered) | Header `SettingsCard` shows `Install` `Button`; `Installation logs` contains `not registered in the profile file.` or `Outdated version of Command Not Found module found in the profile file.` |
| `CmdNotFoundPage` (unregistered or legacy GUID) | Invoke header `Install` `Button` (`Find-PtCommandNotFoundHeaderAction -Name 'Install'`); `EnableModule.ps1` succeeds | `CmdNotFoundPage` (installed) | Header `SettingsCard` shows `Text` `"Installed"` and `Hyperlink` `"Uninstall"` (header `Install` button absent); `Installation logs` contains `Module was successfully registered in the profile file.` or `Module was successfully upgraded in the profile file.` |
| `CmdNotFoundPage` (installed) | Invoke `Refresh` (`Hyperlink` in `CmdNotFoundEnable`) | `CmdNotFoundPage` (installed) | Header `SettingsCard` retains `"Installed"` and `"Uninstall"`; `Installation logs` contains `Command Not Found module is registered in the profile file.` |
| `CmdNotFoundPage` (installed) | Invoke header `Uninstall` `Hyperlink` (`Find-PtCommandNotFoundHeaderAction -Name 'Uninstall'`); `DisableModule.ps1` succeeds | `CmdNotFoundPage` (unregistered) | Header `SettingsCard` shows `Install` `Button` (`"Installed"` and `"Uninstall"` absent); `Installation logs` contains `Removed the Command Not Found reference from the profile file.` |
| `CmdNotFoundPage` (WinGet Client `< 1.29.380` or absent) | Invoke `Install` `Button` inside `CmdNotFoundWinGetClientDetection`; `InstallWinGetClientModule.ps1` reaches `>= 1.29.380` | `CmdNotFoundPage` (WinGet Client detected) | `CmdNotFoundWinGetClientDetection` shows `Text` `"Detected"` with zero `Install` buttons; `Installation logs` contains `WinGet Client module updated.` or `WinGet Client module detected.` |
| `CmdNotFoundPage` (WinGet Client `< 1.29.380` or absent) | Invoke `Install` `Button` inside `CmdNotFoundWinGetClientDetection`; update fails to reach `>= 1.29.380` | `CmdNotFoundPage` (WinGet Client not detected) | `CmdNotFoundWinGetClientDetection` retains `"Not detected"` and `Install` `Button`; `Installation logs` contains `WinGet Client module needs to be updated.` or `WinGet Client module not detected.` |
| `CmdNotFoundPage` (GPO force-enabled) | Page opens with `ConfigureEnabledUtilityCmdNotFound = 1` | `CmdNotFoundPage` (GPO force-enabled) | Force-enabled `InfoBar` visible; header `Uninstall` `Hyperlink` disabled (`IsEnabled = false`) |
| `CmdNotFoundPage` (GPO force-disabled) | Page opens with `ConfigureEnabledUtilityCmdNotFound = 0` | `CmdNotFoundPage` (GPO force-disabled) | Force-disabled `InfoBar` visible; header and prerequisite `Install` `Button`s disabled (`IsEnabled = false`) |

## Control locator and interaction index

**PowerToys Settings — Navigation Rail.** Scope: visible `PowerToys.Settings` main window (`WinUIDesktopWin32WindowClass`, surfaced via `Show-PtSettingsForObservation -Hwnd $hwnd -RevealNavigation`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Advanced category group | `PowerToys Settings` > `NavigationViewItem` (`AutomationId="AdvancedNavItem"`) | `winapp ui invoke AdvancedNavItem -w $hwnd --action expand`. Expand `AdvancedNavItem` (or check its `ExpandCollapse` state via `get-property`) **before** querying `CmdNotFoundNavItem`, because `winapp ui search` returns exit code 1 when `matchCount = 0`. |
| Command Not Found page entry | `PowerToys Settings` > `NavigationViewItem` (`AutomationId="CmdNotFoundNavItem"`) | `winapp ui invoke CmdNotFoundNavItem -w $hwnd --action select`. Navigating immediately runs `CheckCmdNotFoundRequirements.ps1` synchronously and may create `$PROFILE` if absent. |

**PowerToys Settings — Command Not Found Page (`CmdNotFoundPage`).** Scope: active `CmdNotFoundPage` inside `PowerToys.Settings`; re-resolve header action slugs after every `Install`, `Uninstall`, or `Refresh` transition because `SwitchPresenter` swaps visual subtrees.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Module expander container | `CmdNotFoundPage` > `Group` (`AutomationId="CmdNotFoundEnable"`, `ClassName="SettingsExpander"`) > child `Button` (`ClassName="Microsoft.UI.Xaml.Controls.Expander"`) | Expanded by default (`expandState="expanded"` is exposed on the direct child `Expander` `Button`, not the outer `SettingsExpander` `Group`). Houses the header `SettingsCard` (unnamed `Group`), the requirements `InfoBar`, and both prerequisite `SettingsCard`s. |
| Module Install button (header card) | `CmdNotFoundEnable` > header `SettingsCard` (not inside `CmdNotFoundPowerShellDetection` or `CmdNotFoundWinGetClientDetection`) > `Button` (`Name="Install"`) | Resolve with `Find-PtCommandNotFoundHeaderAction -Hwnd $hwnd -Name 'Install'` so prerequisite `Install` buttons are never matched; invoke returned `.Selector` via `winapp ui invoke`. Runs `EnableModule.ps1` and commits immediately to `$PROFILE`. |
| Module Uninstall link (header card) | `CmdNotFoundEnable` > header `SettingsCard` > `Hyperlink` (`Name="Uninstall"`) | Resolve with `Find-PtCommandNotFoundHeaderAction -Hwnd $hwnd -Name 'Uninstall'`; invoke returned `.Selector`. Runs `DisableModule.ps1` and removes the GUID block from `$PROFILE`. |
| Refresh compatibility link | `CmdNotFoundEnable` > `StatusBar` (`InfoBar`) > `Hyperlink` (`Name="Refresh"`) | `winapp ui invoke Refresh --root CmdNotFoundEnable -w $hwnd`. Re-runs `CheckCmdNotFoundRequirements.ps1` and replaces `Installation logs` text. |
| PowerShell 7.4+ detection card & optional Install button | `CmdNotFoundEnable` > `Group` (`AutomationId="CmdNotFoundPowerShellDetection"`, `ClassName="SettingsCard"`) > `Text` (`"Detected"` / `"Not detected"`) and optional `Button` (`Name="Install"`) | Inspect subtree via `winapp ui inspect CmdNotFoundPowerShellDetection -w $hwnd --depth 5 --json`. Invoke scoped `Install` (`--root CmdNotFoundPowerShellDetection --type Button`) only when PowerShell `< 7.4`/absent and installation is authorized. |
| WinGet Client detection card & optional Install button | `CmdNotFoundEnable` > `Group` (`AutomationId="CmdNotFoundWinGetClientDetection"`, `ClassName="SettingsCard"`) > `Text` (`"Detected"` / `"Not detected"`) and optional `Button` (`Name="Install"`) | Inspect subtree via `winapp ui inspect CmdNotFoundWinGetClientDetection -w $hwnd --depth 5 --json`. Invoke scoped `Install` (`--root CmdNotFoundWinGetClientDetection --type Button`) only when `Microsoft.WinGet.Client` is missing/`< 1.29.380` and module installation is authorized. |
| Installation logs box | `CmdNotFoundPage` > `Edit` (`Name="Installation logs"`, `ClassName="TextBox"`, `AutomationProperties.LabeledBy="InstallationLogsHeader"`) | Read-only (`IsReadOnly="True"`). Read text with `Get-PtCommandNotFoundLogs -Hwnd $hwnd` (parses `winapp ui get-value --json` `.text`) and inspect accessibility/read-only properties via `winapp ui get-property "Installation logs" --type Edit -w $hwnd --json`. |
| Learn more link | `CmdNotFoundPage` > `Hyperlink` (`Name="Learn more about Command Not Found"`) | Presence check via `winapp ui search "Learn more about Command Not Found" -w $hwnd --json`; do not invoke unless testing external browser launch. |

## How to observe the results

Separate UI presentation, script stdout logs, `$PROFILE` disk state, and fresh PowerShell 7 runtime behavior:

1. **Settings UI state vs. script stdout:**
   - Read header state with `Find-PtCommandNotFoundHeaderAction` (`Install` vs. `Uninstall`) and inspect `CmdNotFoundEnable` (`"Installed"` text), `CmdNotFoundPowerShellDetection` (`"Detected"` / `"Not detected"`, zero vs. one `Install` button), and `CmdNotFoundWinGetClientDetection` separately.
   - Read `Installation logs` with `Get-PtCommandNotFoundLogs -Hwnd $hwnd` and wait for the expected sentinel line with `Wait-PtCondition` (do not assume synchronous UIA completion means the child `pwsh.exe` finished if invoked asynchronously). Note that `CheckCmdNotFoundRequirements.ps1` runs `Write-Host $PSVersionTable`, which formats version metadata as inline `[PSVersion, 7.x.y] [PSEdition, Core] ...` pairs rather than a tabular `Name`/`Value` block. Remember `Installation logs` captures only `StandardOutput`, not `StandardError`, so a log free of stdout exceptions does **not** prove stderr was empty unless the expected success sentinel line and downstream state also match.
2. **Host prerequisite ground truth:**
   - Resolve `pwsh.exe` with `Resolve-PtCommandNotFoundPwsh` (matching `CmdNotFoundViewModel`'s `Machine;User` PATH order). Note that a shell whose user PATH places a Store MSIX `pwsh.exe` first can report a different patch version than `CmdNotFoundViewModel` if an MSI `C:\Program Files\PowerShell\7\pwsh.exe` exists on Machine PATH; compare against the resolved executable and `Get-Module -ListAvailable Microsoft.WinGet.Client`.
3. **PowerShell 7 `$PROFILE` persistence (privacy-safe):**
   - Never copy raw `$PROFILE` contents into reports, screenshots, or logs. Use `Get-PtCommandNotFoundProfileState -Path $profilePath -BaselineNonEmptyLines $baseline.NonEmptyLines` to observe exact existence, byte count, SHA256, `#f45873b3-b655-43a6-b217-97c00aa0db58` marker count (`2` when installed, `0` when uninstalled), legacy `#34de4b3d-13a8-4540-b76d-b9e8d3851756` marker count, `Import-Module -Name Microsoft.WinGet.CommandNotFound` presence, and preservation of all pre-existing non-empty user lines.
4. **Fresh PowerShell 7 session startup & interactive WinGet suggestion:**
   - **Startup & provider probe (`Test-PtCommandNotFoundSession`):** Spawns a fresh child `pwsh.exe` / `pwsh-preview.cmd` **without** `-NoProfile` so the real `$PROFILE` runs, returning sanitized metadata (`ExitCode`, `StartupErrorCount`, `StartupErrorCategories`, `ModuleLoaded`, `WinGetProviderRegistered`, `FeedbackReceived`, `RecommendedActions` — never raw stderr or user error text).
     - **After Install:** Expect `StartupErrorCount -eq 0`, `ModuleLoaded -eq $true`, `WinGetProviderRegistered -eq $true` (`09cd038b-a75f-4d91-8f71-f29e1ab480dc`), and `FeedbackReceived -eq $true`.
     - **After Uninstall:** Expect `StartupErrorCount -eq 0`, `ModuleLoaded -eq $false`, `WinGetProviderRegistered -eq $false`, and `FeedbackReceived -eq $false`.
   - **Interactive-shell emission (`Test-PtCommandNotFoundInteractiveSuggestion`):** Required to pass `CNF-INSTALL.suggestion`. Launches an interactive PowerShell 7 `ConsoleHost` inside a headless ConPTY (`STARTF_USESTDHANDLES` + `PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE`, answering `\x1b[6n` DSR) **without** `-NoProfile`, runs an uninstalled WinGet-indexed command (such as `jq`), and returns sanitized boolean signals (`PromptObserved`, `CommandNotFoundObserved`, `FeedbackBannerObserved`, `WinGetSuggestionObserved`, and extracted `SuggestedCommands` — never raw terminal/PSReadLine history text). Require `PromptObserved -eq $true` and `CommandNotFoundObserved -eq $true` before interpreting absence of suggestions after Uninstall; require `WinGetSuggestionObserved -eq $true` to pass `CNF-INSTALL.suggestion`.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| `winapp ui search CmdNotFoundNavItem` fails with `element_not_found` on a minimized Settings window | Call `Show-PtSettingsForObservation -Hwnd $hwnd -RevealNavigation`, expand `AdvancedNavItem`, then re-query `CmdNotFoundNavItem`. | Minimized WinUI windows unload parts of their UIA tree; this is a driver setup step, not a missing navigation item. |
| Searching `Install` under `CmdNotFoundEnable` returns 2+ buttons | Use `Find-PtCommandNotFoundHeaderAction -Hwnd $hwnd -Name 'Install'` for the header card, or scope prerequisite buttons with `--root CmdNotFoundPowerShellDetection` / `--root CmdNotFoundWinGetClientDetection`. | Prerequisite cards are nested inside `CmdNotFoundEnable` and share `CmdNotFound_InstallButton` (`Name="Install"`). |
| `Get-PtFileSetSnapshot` or `Restore-PtFileSnapshot -ExpectedState` throws `Reparse/link or Cloud Files placeholder is unsupported` on `OneDrive - Microsoft` | Use `Get-PtCommandNotFoundProfileSnapshot` and `Restore-PtCommandNotFoundProfileSnapshot` (`scripts/pt-command-not-found.ps1`), which allow Cloud Files ancestor directories while rejecting leaf symlinks or unhydrated placeholders. | OneDrive Known Folder Move redirects `Documents` through a Cloud Files directory; this is a host filesystem layout condition, not a product defect. |
| `WinGet Client PowerShell module` shows `Not detected` even though `Get-Module -ListAvailable Microsoft.WinGet.Client` returns results | Check all installed versions against `>= 1.29.380` (PR #52214) and inspect `Installation logs` for `WinGet Client module needs to be updated.`. | Expected behavior on builds requiring `>= 1.29.380` when only older versions (e.g. `1.28.240`) are installed. |
| Clicking `Install` on `CmdNotFoundWinGetClientDetection` leaves `WinGet Client module needs to be updated.` in logs | Check `Installation logs` (for example `Install-Package: Unable to find repository 'https://www.powershellgallery.com/api/v2'`), `Get-PSRepository`, and each installed module's `PSGetModuleInfo.xml` `Repository` value. | Distinguish an unregistered/offline host `PSRepository` (`BLK-ENV`) from a PowerToys script defect; do not mutate the user's `PSRepository` list without authorization. |
| `Microsoft.WinGet.CommandNotFound` returns no suggestion for `powertoys` or `atom` | Check whether the command is already on `PATH` or whether the live WinGet catalog declares a matching `Commands` entry; probe an uninstalled WinGet-indexed command (such as `jq` -> `jqlang.jq`) with `Test-PtCommandNotFoundSession` (`MaxAttempts >= 4` for lazy WinGet catalog warm-up). | Absence of a WinGet catalog `Commands` entry for an archived or already-installed app is a catalog/environment condition, not a PowerToys registration failure. |
| `Installation logs` differs from shell `pwsh --version` | Run `Resolve-PtCommandNotFoundPwsh` to see which `pwsh.exe` resolves first on `Machine;User` `PATH`. | `CmdNotFoundViewModel` rebuilds `PATH` as `Machine + ";" + User`, preferring MSI `C:\Program Files\PowerShell\7\pwsh.exe` over a User-PATH Store MSIX `pwsh.exe`. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Borrowed `PowerToys.Settings` window (`Show-PtSettingsForObservation` / `Get-PtSettingsUiSnapshot`) | All Settings UI cases | Borrowed, run-scoped; original placement, selected `*NavItem`, expansions, scroll, foreground, and pointer captured by `templates/verification-run.ps1` before first navigation | Built-in template `Restore-PtSettingsUiSnapshot` + `Restore-PtDesktopSnapshot` | Template `Complete-PtResourceSession` verifies Settings placement/navigation/scroll match baseline |
| PowerShell 7 `$PROFILE` (`Get-PtCommandNotFoundProfileSnapshot -RecoveryPath`) | All cases (capture **before** navigating to `CmdNotFoundNavItem`, because `CheckCmdNotFoundRequirements.ps1` creates `$PROFILE` if absent) | Borrowed, run-scoped; existence, bytes, SHA256, and non-empty lines persisted to a private user-only recovery file outside the archive (immutable across `-Resume`), updated via `Save-PtCommandNotFoundExpectedState` only after delta validation | `Restore-PtCommandNotFoundProfileSnapshot -Baseline $baseline -ExpectedState $expected` (single-handle conflict-checked overwrite or exclusive handle-based delete); remove private recovery file only after `Restored -eq $true` | Re-read `$PROFILE` existence and SHA256 against baseline (`Conflict -eq $false`) |
| User PowerShell `Modules\` additions & `powershell.config.json` | `CNF-INSTALL`, `CNF-GPO-POLICY`, and conditional `CNF-PREREQ-INSTALL.winget-client` when scripts install/update modules or toggle experimental features | Run-scoped baseline diff of user `Documents\PowerShell\Modules\` (`Microsoft.WinGet.CommandNotFound`, `Microsoft.WinGet.Client`, dependencies) plus `Get-ExperimentalFeature` / `powershell.config.json` (on builds still listing `PSFeedbackProvider` / `PSCommandNotFoundSuggestion`; require disposable host if machine-scope config cannot be rolled back) | Delete **only** newly created module version directories and restore `powershell.config.json` if touched; never alter pre-existing modules or `PSRepository` | Re-enumerate `Get-Module -ListAvailable`, user `Modules\`, and `Get-ExperimentalFeature` against baseline |
| Group Policy value `HKLM\SOFTWARE\Policies\PowerToys\ConfigureEnabledUtilityCmdNotFound` (`[ADMIN: YES]`) | `CNF-GPO-POLICY` only (elevated runs) | Borrowed, case-scoped; capture original existence, value kind, and data before writing | Restore original value/kind (or delete only if originally absent), restart Runner via `Restart-PtRunner`, then restore `$PROFILE` | Verify registry key/value, Runner elevation, and `$PROFILE` SHA256 match baseline |

### Helper boundaries

- `Get-PtFileSetSnapshot` and `Restore-PtFileSnapshot -ExpectedState` reject any ancestor or leaf carrying `FILE_ATTRIBUTE_REPARSE_POINT` (`0x400`), which fails under OneDrive Known Folder Move (where hydrated synced files carry `ReparsePoint` with `LinkTarget = null`). Use `Get-PtCommandNotFoundProfileSnapshot` / `Restore-PtCommandNotFoundProfileSnapshot` (`scripts/pt-command-not-found.ps1`): they reject symlinks (`LinkTarget != null`) and offline/unhydrated placeholders (`Offline` / `RecallOnOpen` / `RecallOnDataAccess`), keep conflict checks + mutations under one exclusive handle (including `CreateFileW(dwShareMode=0)` + `FileDispositionInfo` for absent-file deletion), and support hydrated OneDrive KFM files.
- Clicking `Uninstall` (`DisableModule.ps1`) normalizes line endings via `Set-Content` and does not guarantee byte-exact restoration. After each deliberate `$PROFILE` mutation (`Install`, `Uninstall`), validate that `AllBaselineLinesIntact` holds and only the expected `#f45873b3-...` marker block changed (or derive expected bytes directly) before calling `Save-PtCommandNotFoundExpectedState`; never blindly adopt unverified disk edits.
- `Test-PtCommandNotFoundSession` and `Test-PtCommandNotFoundInteractiveSuggestion` launch and dispose short-lived child `pwsh` processes with bounded timeouts; neither mutates `$PROFILE` or returns private terminal/error payloads.

### Restoration order

1. **Quiesce (`Quiesce`):** Ensure no child `pwsh` probe or `Install`/`Uninstall` script remains running.
2. **Files (`Files`):** Remove newly added user `Modules\` version folders, restore `powershell.config.json` if touched, then run `Restore-PtCommandNotFoundProfileSnapshot` (removing the private recovery file only after verified restoration).
3. **Settings & Desktop (`Settings` / template `finally`):** Let `templates/verification-run.ps1` restore Settings and desktop state **after** `$PROFILE` restoration (never re-navigate to `CmdNotFoundPage` afterward, which would recreate an originally absent `$PROFILE`).
4. **Verify (`Verify`):** Confirm `$PROFILE` existence/SHA256, `Modules\` / experimental-feature baseline parity, and template `Complete-PtResourceSession`.

### Restoration verification

- `$PROFILE` `Exists` and `Sha256` match the pre-navigation baseline with `Conflict -eq $false` and exact original line endings.
- Installed `Microsoft.WinGet.CommandNotFound`, `Microsoft.WinGet.Client`, user `Modules\`, and `Get-ExperimentalFeature` / `powershell.config.json` match baseline.
- `Complete-PtResourceSession` confirms Settings placement, navigation, expansions, scroll, foreground, and pointer match baseline.

### Execution notes

- Capture `$PROFILE` via `Get-PtCommandNotFoundProfileSnapshot -RecoveryPath` in `Preflight` (before Settings navigation), then run standard-user cases in order: `CNF-SETTINGS-PAGE` -> `CNF-PREREQ-PWSH` -> `CNF-PREREQ-WINGET` -> `CNF-INSTALL` -> `CNF-UNINSTALL` -> `CNF-PREREQ-INSTALL` (conditional) -> dispositions for `CNF-PT-UNINSTALL` / `CNF-GPO-POLICY`.

## References

- [Command Not Found release checklist](../release-checklist/command-not-found.md)
- [Session safety and cleanup](../guides/session-safety.md)
- [Directory and file-set snapshots](../guides/directory-snapshots.md)
- [Recording workflow](../guides/recording-workflow.md)
- PowerToys source:
  - `src/settings-ui/Settings.UI/SettingsXAML/Views/CmdNotFoundPage.xaml` (`CmdNotFoundEnable`, `CmdNotFoundPowerShellDetection`, `CmdNotFoundWinGetClientDetection`, `InstallationLogsHeader`)
  - `src/settings-ui/Settings.UI/ViewModels/CmdNotFoundViewModel.cs` (`InitializeEnabledValue`, `CheckCommandNotFoundRequirements`, `InstallModule`, `UninstallModule`, `InstallWinGetClientModule`, `InstallPowerShell7`, `RunPowerShellScript`)
  - `src/settings-ui/Settings.UI/Assets/Settings/Scripts/` (`CheckCmdNotFoundRequirements.ps1`, `EnableModule.ps1`, `DisableModule.ps1`, `InstallPowerShell7.ps1`, `InstallWinGetClientModule.ps1`, `UpgradeModule.ps1`)
  - `src/modules/cmdNotFound/CmdNotFoundModuleInterface/dllmain.cpp` (`CmdNotFound::CmdNotFound`, `RunPowerShellScript`, `RunNonElevatedAndWait`)
  - `installer/PowerToysSetupCustomActionsVNext/CustomAction.cpp` (`UninstallCommandNotFoundModuleCA`, `UpgradeCommandNotFoundModuleCA`)
