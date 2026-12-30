# Command Not Found - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - ordinary-user coverage, subject to the stated fixtures and authorization boundaries.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Preserve the user's PowerShell 7 `$PROFILE` file (exact bytes and original existence/absence; note opening the Command Not Found Settings page runs `CheckCmdNotFoundRequirements.ps1`, which creates `$PROFILE` if absent), any PowerShell module directories newly installed during module enablement or prerequisite updates (`Microsoft.WinGet.CommandNotFound`, `Microsoft.WinGet.Client`, and newly pulled dependencies), PowerShell experimental-feature configuration (`powershell.config.json` on builds where `Get-ExperimentalFeature` lists `PSFeedbackProvider` or `PSCommandNotFoundSuggestion`), and borrowed PowerToys Settings window navigation/placement, foreground, and pointer state. Do not disclose private `$PROFILE` contents in reports, logs, or commits.
- Use the shared [session safety](../guides/session-safety.md) and the [Command Not Found module profile](../modules/command-not-found.md) for interaction, observation, and conflict-checked `$PROFILE` restoration details (supporting OneDrive Known Folder Move); clicking `Uninstall` (`DisableModule.ps1`) rewrites line endings and does not guarantee byte-exact restoration of pre-existing user lines.
- Do not uninstall PowerShell 7 or uninstall PowerToys on a shared non-disposable desktop merely to trigger conditional installation or uninstallation paths; retain those cases with concrete environment/policy evidence when unavailable.
- Unit-level non-elevated policy process handoff and cleanup (`CmdNotFound.UnitTests`, `NonElevatedProcessTests.cpp`) are covered in CI unit tests.

## Command Not Found (9 items)

### Settings page and prerequisite detection

- [ ] **Settings page navigation, Refresh, and Installation logs accessibility** [ID: CNF-SETTINGS-PAGE] [ADMIN: NO]
  Navigate to the Command Not Found page in PowerToys Settings (`Advanced` -> `Command Not Found`), inspect the rendered controls and accessible properties, then click `Refresh` (`Check compatibility`).
  - **CNF-SETTINGS-PAGE.layout**: The Command Not Found page opens with the `Command Not Found` expander expanded, both prerequisite cards (`PowerShell 7.4 or greater` and `WinGet Client PowerShell module`) and the `Learn more about Command Not Found` link present, and the read-only `Installation logs` TextBox exposing accessible name `Installation logs` (`LabeledBy` its header).
  - **CNF-SETTINGS-PAGE.refresh**: Clicking `Refresh` runs `CheckCmdNotFoundRequirements.ps1` and populates `Installation logs` with the PowerShell version table and current requirement status lines without PowerShell error records.

- [ ] **PowerShell 7.4+ prerequisite detection** [ID: CNF-PREREQ-PWSH] [ADMIN: NO]
  Compare the `PowerShell 7.4 or greater` card and `Installation logs` against the host's installed PowerShell 7 (`pwsh.exe` or `pwsh-preview.cmd`) version. When PowerShell `>= 7.4` is installed, the card shows `Detected` with no `Install` button and `Installation logs` reports `PowerShell 7.4 or greater detected.` with no errors; when absent or `< 7.4`, the card shows `Not detected` with an `Install` button and logs `PowerShell 7.4 or greater not detected.`.

- [ ] **WinGet Client module detection and minimum-version gate** [ID: CNF-PREREQ-WINGET] [ADMIN: NO]
  Compare the `WinGet Client PowerShell module` card and `Installation logs` against `Get-Module -ListAvailable -Name Microsoft.WinGet.Client`. When a version `>= 1.29.380` is installed, the card shows `Detected` with no `Install` button and `Installation logs` reports `WinGet Client module detected.` without `WinGet Client module needs to be updated.`; when missing or all installed versions are `< 1.29.380`, the card shows `Not detected` with an `Install` button and `Installation logs` reports `WinGet Client module needs to be updated.` or `WinGet Client module not detected.` without masking the outdated state.

### Module installation, PowerShell suggestion, and uninstallation

- [ ] **Install Command Not Found module and verify WinGet suggestion in PowerShell 7** [ID: CNF-INSTALL] [ADMIN: NO]
  Starting with Command Not Found unregistered from PowerShell 7 `$PROFILE`, click `Install` on the `Command Not Found` card in Settings, verify `Installation logs`, `$PROFILE`, and `Refresh`, then start a new PowerShell 7.4+ session that loads `$PROFILE` and execute an uninstalled WinGet-indexed command (for example `jq`, or another uninstalled package command matching the live WinGet catalog; baseline examples `powertoys`/`atom` may not resolve when already installed or absent from WinGet command manifests; retry a few times on first load if the feedback provider initializes lazily).
  - **CNF-INSTALL.ui-logs**: Clicking `Install` switches the `Command Not Found` card to display `Installed` and an `Uninstall` button (removing the `Install` button), and `Installation logs` records `Module was successfully registered in the profile file.` (or `Module is already registered in the profile file.`) with no PowerShell error records.
  - **CNF-INSTALL.profile**: PowerShell 7 `$PROFILE` contains the `#f45873b3-b655-43a6-b217-97c00aa0db58` marker block with `Import-Module -Name Microsoft.WinGet.CommandNotFound`, while pre-existing user `$PROFILE` lines remain intact.
  - **CNF-INSTALL.refresh**: Clicking `Refresh` after installation keeps the card in the `Installed` state and logs `Command Not Found module is registered in the profile file.` without errors.
  - **CNF-INSTALL.suggestion**: A fresh interactive PowerShell 7.4+ session loading `$PROFILE` imports `Microsoft.WinGet.CommandNotFound` without startup errors, registers the WinGet `FeedbackProvider`, and automatically emits a WinGet package installation suggestion (`winget install ...`) when executing an uninstalled WinGet-indexed command (a non-interactive `IFeedbackProvider.GetFeedback` probe establishes provider load and lookup, but passing this assertion requires observing interactive-shell suggestion emission).

- [ ] **Uninstall Command Not Found module and verify clean PowerShell 7 startup** [ID: CNF-UNINSTALL] [ADMIN: NO]
  Starting with Command Not Found registered in PowerShell 7 `$PROFILE`, click `Uninstall` on the `Command Not Found` card in Settings, verify `Installation logs` and `$PROFILE`, then start a fresh PowerShell 7.4+ session loading `$PROFILE`.
  - **CNF-UNINSTALL.ui-logs**: Clicking `Uninstall` removes `Installed` and `Uninstall` and restores the `Install` button, and `Installation logs` records `Removed the Command Not Found reference from the profile file.` with no errors.
  - **CNF-UNINSTALL.profile**: PowerShell 7 `$PROFILE` no longer contains the `#f45873b3-b655-43a6-b217-97c00aa0db58` (or legacy `#34de4b3d-13a8-4540-b76d-b9e8d3851756`) marker block or its `Import-Module -Name Microsoft.WinGet.CommandNotFound` line, while pre-existing user `$PROFILE` lines remain intact.
  - **CNF-UNINSTALL.clean-session**: A fresh PowerShell 7.4+ session loading `$PROFILE` starts without error records or missing-module warnings, does not load `Microsoft.WinGet.CommandNotFound` or register the WinGet `FeedbackProvider`, and produces no WinGet Command Not Found suggestion for an uninstalled command.

- [ ] **Detect and upgrade legacy GUID registration in PowerShell profile** [ID: CNF-LEGACY-UPGRADE] [ADMIN: NO]
  With an owned temporary legacy `#34de4b3d-13a8-4540-b76d-b9e8d3851756` marker block referencing `Import-Module "<InstallDir>\WinUI3Apps\..\WinGetCommandNotFound.psd1"` (matching `CmdNotFoundViewModel`'s literal `-scriptPath "{AssemblyDirectory}\.."` format) appended to `$PROFILE` (captured from baseline and restored byte-for-byte afterward), click `Refresh` and then click `Install` on the `Command Not Found` card.
  - **CNF-LEGACY-UPGRADE.detect**: Clicking `Refresh` detects the outdated registration, shows the `Install` button (not `Installed`), and logs `Outdated version of Command Not Found module found in the profile file.`.
  - **CNF-LEGACY-UPGRADE.upgrade**: Clicking `Install` replaces the legacy GUID and `.psd1` import in `$PROFILE` with `#f45873b3-b655-43a6-b217-97c00aa0db58` and `Import-Module -Name Microsoft.WinGet.CommandNotFound`, flips the card to `Installed`, and logs `Module was successfully upgraded in the profile file.` with no errors.

### Conditional prerequisite installation, uninstaller, and Group Policy

- [ ] **Install or update missing prerequisites from Settings (conditional)** [ID: CNF-PREREQ-INSTALL] [ADMIN: NO]
  Applicable only on a host where the corresponding prerequisite is genuinely missing or outdated and package/module installation is authorized (preserve and remove only newly added user-scoped module versions during cleanup; do not uninstall pre-existing PowerShell 7 on a shared desktop).
  - **CNF-PREREQ-INSTALL.pwsh**: Requires an authorized disposable test environment (or an explicit baseline/rollback plan for `Microsoft.PowerShell`, `Microsoft.DesktopAppInstaller`, `VCLibs`, and `Microsoft.UI.Xaml` packages installed by `InstallPowerShell7.ps1`). When PowerShell `>= 7.4` is not detected, clicking `Install` on `PowerShell 7.4 or greater` runs `InstallPowerShell7.ps1`, installs PowerShell 7, switches the card to `Detected` with no `Install` button, and logs `Powershell 7 successfully installed.` with no errors.
  - **CNF-PREREQ-INSTALL.winget-client**: When `Microsoft.WinGet.Client` is missing or below `1.29.380`, clicking `Install` on `WinGet Client PowerShell module` runs `InstallWinGetClientModule.ps1`, installs or updates `Microsoft.WinGet.Client` to `>= 1.29.380`, switches the card to `Detected` with no `Install` button, and logs `WinGet Client module updated.` or `WinGet Client module detected.` with no errors.

- [ ] **PowerToys uninstaller removes Command Not Found from PowerShell profile** [ID: CNF-PT-UNINSTALL] [ADMIN: NO]
  Requires an authorized disposable test environment permitting PowerToys uninstallation (do not uninstall PowerToys on a read-only Scenario A host; machine-wide installs also require elevation). With Command Not Found registered in PowerShell 7 `$PROFILE`, uninstall PowerToys and verify `UninstallCommandNotFoundModuleCA` (`DisableModule.ps1`) removes the `#f45873b3-b655-43a6-b217-97c00aa0db58` `Import-Module` block from `$PROFILE` once uninstallation completes.

- [ ] **Group Policy force-enable and force-disable enforcement** [ID: CNF-GPO-POLICY] [ADMIN: YES]
  Requires authorized elevation to configure `HKLM\SOFTWARE\Policies\PowerToys\ConfigureEnabledUtilityCmdNotFound` (`REG_DWORD`: `1` = force-enabled, `0` = force-disabled) and restart PowerToys Runner via the authorized restart flow (including elevated Runner to confirm standard-user script execution via `RunNonElevatedAndWait`). Preserve and restore original policy existence/value, Runner elevation, and `$PROFILE` afterward.
  - **CNF-GPO-POLICY.force-enabled**: Setting policy to `1` and restarting Runner registers Command Not Found in the standard user's PowerShell 7 `$PROFILE` even when Runner is elevated, opens the force-enabled GPO InfoBar in Settings, and disables the `Uninstall` button.
  - **CNF-GPO-POLICY.force-disabled**: Setting policy to `0` and restarting Runner removes Command Not Found from the standard user's PowerShell 7 `$PROFILE` even when Runner is elevated, opens the force-disabled GPO InfoBar in Settings, and disables the `Install` button(s).
