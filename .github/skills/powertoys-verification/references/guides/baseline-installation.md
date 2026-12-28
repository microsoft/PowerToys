# Scripted PR comparison baselines

Use `scripts\pt-baseline-installation.ps1` for **Scenario B bug comparisons**, not
Scenario A checklist execution or an installer-PR acceptance test. Dot-sourcing it
defines functions only. Resolve the baseline before recording either side:

- An explicit version wins. Otherwise choose the latest official stable release
  for stable/release fixes, or the latest official published main-line development
  preview for main-line fixes. Record the choice and why it is relevant.
- `Resolve-PtBaselineRelease` freezes the release/tag, immutable commit, exact
  architecture/scope asset, URL, size and available SHA-256 digest. Stable uses
  GitHub's latest non-prerelease release; preview searches the latest 100 published
  releases for a prerelease whose tag commit is an ancestor of `main`.
- A pinned version selects its exact official tag regardless of the latest-channel
  default; its actual channel is recorded. No eligible preview/package means
  **Unavailable**, not permission to substitute stable, a fork or an unsigned CI
  executable. Missing prerequisites, acquisition and reproduction are separate facts.

## Read-only discovery and plan

```powershell
. "$skill\scripts\pt-baseline-installation.ps1"
$installed = Get-PtBaselineInstallation
$scope = if ($installed.Installed) { $installed.Scope } else { 'PerUser' }
$selection = Resolve-PtBaselineRelease -Channel Stable -Architecture x64 -Scope $scope
# Add -Version '0.X.Y' only when explicitly pinned.
$plan = New-PtBaselineInstallationPlan -Baseline $selection
$plan
Get-PtBaselineBootState
```

Use the actual requested/host architecture, not `x64` unconditionally. Discovery
cross-checks the bundle registration, installed Runner file version, PE architecture
and hash. Shared HKCU registry views are deduplicated only for the same registration
and values; per-user WiX Burn bundles whose `HKCU` entry omits `InstallLocation` match
their `HKLM` payload MSI against the default `%LOCALAPPDATA%\PowerToys` directory
(`%ProgramFiles%\PowerToys` for per-machine). Conflicting registrations, orphaned files
and cross-scope switches still refuse automatic replacement. A matching install is reused,
not reinstalled. `Get-PtBaselineBootState` keeps `CBS\RebootPending` and
`WindowsUpdate\Auto Update\RebootRequired` strict while scoping
`PendingFileRenameOperations` to PowerToys/CmdPal paths so unrelated temp-delete cleanups
do not false-block; installer exit codes `3010`/`1641` remain strictly blocking.

## State adapters are a prerequisite, not a restore promise

The installer manager composes the existing [resource sessions](session-safety.md),
[directory/selected-file preservation](directory-snapshots.md) and module-specific
state helpers. It cannot infer every module's files, Settings drafts, package data,
cached preferences, provider lifetime or original launch/token/window state.
Prepare and record these finite callbacks with the run **before entering**:

| Callback | Contract |
|---|---|
| `PreserveState($stateDirectory)` | Read-only capture of originals, existence and original runtime/absence. Return exactly one existing immutable receipt-file path inside this private directory. Preserve package/module stores and restartable Settings state, not only general `settings.json`. Keep mutable expected-state/cleanup progress separately. |
| `Quiesce($session)` | Normally close exact preserved/owned Runner, Settings and companions, respecting unsaved-state boundaries. No name-based kill or blanket Explorer restart. The helper independently refuses installers while PowerToys/Command Palette processes remain. |
| `StartRuntime($session)` | Open the selected installed Runner through the appropriate supported launch route/token, wait for readiness, return only its integer PID. The helper checks the actual path/version/hash/start time. Separately attest the module, loaded DLL or package handling the assertion. |
| `RestoreState($receipt,$session)` | Restore this run's attributed files/existence, cached state, original running/stopped state, logical UI and owned-resource absence through their existing guarded adapters. Never adopt the latest state as an expected original. |
| `VerifyState($receipt,$session)` | Independently compare the preserved originals and runtime/resource obligations; return one Boolean. A constant `true`, empty callback or merely successful restart is not valid verification. |

If this preservation boundary cannot be implemented safely, stop baseline preparation
**before installation** and continue eligible target work. Shared prerequisite/package
changes and installer-specific registrations must be included in the preservation
scope or reported as unsupported; this helper does not certify whole-machine rollback.
Preservation callbacks must not mutate product state while capturing originals.

**PasswordVault credential safety (`UnsetAdvancedPasteAPIKeyCA`):** A full PowerToys
uninstall executes `UnsetAdvancedPasteAPIKeyCA` (`installer/PowerToysSetupVNext/Product.wxs`),
which deletes `Windows.Security.Credentials.PasswordVault` entries matching Advanced Paste
usernames (`PowerToys_AdvancedPaste_*`) or provider URL prefixes (OpenAI, Azure OpenAI/AI
Inference, Mistral, Google AI). Before any uninstall/replacement, `Enter-PtBaselineInstallation`
runs `Get-PtBaselineUninstallAtRiskCredentials` (metadata/fingerprint only; never reads secret
passwords) and **refuses replacement** when matching entries exist unless
`-AllowCredentialPreservation` is explicitly supplied alongside callbacks that preserve and
restore them. `Restore-PtBaselineInstallation` independently re-checks the vault after
`VerifyState` and fails closed (`RecoveryRequired`) if any originally present fingerprint is
missing.

## Enter, capture, restore, then capture the target

Use the orchestrator inside the existing recorded Scenario B execution boundary,
after resource preparation (never in the template's read-only `Preflight`).
The variables below are the run's real, source-snapshotted callbacks:

```powershell
$comparison = Invoke-PtBaselineComparison `
    -AcquirePlan { New-PtBaselineInstallationPlan -Baseline $selection } `
    -Directory (Join-Path $env:LOCALAPPDATA (
        'PowerToys-Verification\baseline-' + [guid]::NewGuid().ToString('N'))) `
    -PreserveState $preserveState -Quiesce $quiesce -StartRuntime $startRuntime `
    -CaptureBaseline $captureBaseline -RestoreState $restoreState -VerifyState $verifyState `
    -CaptureTarget $captureTarget -AllowInstall
```

`CaptureBaseline($session)` returns `{ Status; Evidence; ... }`, with status
`Reproduced`, `NotReproduced` or `Unavailable`. It records the actual conditions and
observations through the shared recorder; the manager does not assign product verdicts.
`CaptureTarget($comparison)` establishes its own PR-build identity, matched fixtures
and observations. It runs after restoration even when acquisition or reproduction
failed. Its error is retained separately in `TargetError`; neither callback's return
value replaces review of the assertion evidence.

`-AllowInstall` is explicit authority to install/uninstall for this preparation, not
permission to bypass UAC, reboot or alter unrelated state. Per-machine replacement
additionally requires `-AllowMachineScope` and an already elevated session with a
preservation boundary covering its impact. Do not supply either switch when authority
is missing. Permission denial is a baseline limitation; never synthesize elevation.

For a different or absent version, the script:

1. Rechecks the original identity and pending-reboot state.
2. Caches the **exact baseline and original rollback installers before removal**.
   Valid Microsoft Authenticode, actual file version, exact asset size and hash are
   checked; the release digest is checked when available. Cached installers are
   rechecked before execution. Missing rollback material prevents uninstallation.
3. Persists private originals and a recovery receipt, then normally quiesces.
4. Uses supported `/uninstall`, `/install` and recovery `/repair`, always
   `/quiet /norestart`, preserving the original custom `InstallFolder`.
   It never executes a registry-supplied uninstall command.
5. Checks the actual installed version/scope/architecture and real Runner process,
   not just exit zero, a registry value or file existence.
6. Restores the exact original installation (or original absence), then invokes
   state restoration and independent verification before permitting target capture.

Closing Runner does not release Explorer/COM shell-extension locks. Exit `3010`,
`1641` or a pending reboot stops dependent mutation; no reboot or forced shell closure
is automatic. Installer waits are bounded at ten minutes. A still-running or
interrupted installer retains its receipt and blocks another installer.

## Recovery and reporting

`receipt-*.json` is an append-only, hash-linked private checkpoint sequence. The
directory is newly created under `LOCALAPPDATA`, with inheritance removed and access
limited to the current user and SYSTEM. Retain installers, logs, original state and
callbacks there while recovery is unresolved; never move it into a public report or
silently adopt an earlier run's directory. Register only sanitized metadata in reports.

For the **same** interrupted comparison, inspect `Get-PtBaselineSession`, then use:

```powershell
$recovery = Restore-PtBaselineInstallation -Directory $recoveryDirectory `
    -Quiesce $quiesce -RestoreState $restoreState -VerifyState $verifyState
```

Ordinary failed installs roll back through the cached original. Completed restoration
is idempotent. Unexpected installations, changed original receipts, unverified
configuration or missing installer exit status require explicit recovery; do not remove
foreign installations or guess that an interrupted installer succeeded. After a required,
separately authorized reboot, restoration rechecks the boot identity and pending state.
This is not automatic recovery of another run or a general Windows repair utility.

Always produce the PR report, keeping these dimensions separate:

| Dimension | Report |
|---|---|
| Baseline | Exact selection/runtime, `Reproduced` / `NotReproduced` / `Unavailable`, attempted conditions and evidence |
| Target | Independent PASS / FAIL / BLOCKED assertions, even when the baseline was unavailable |
| Recovery | Verified restoration or unresolved obligations and private recovery location |

Only an unsafe partial switch/restoration gates dependent target mutations
(`SafeForTarget=false`); independent offline checks and report generation continue.
Do not turn baseline non-reproduction into a target failure, omit after-fix video, or
claim a demonstrated fix without a genuine contrast.

## Two-phase release-pair comparison

For a multi-PR release or daily Dev preview batch (`Original -> Baseline -> Target`) where both the previous baseline release
and the new target release are fixed (for example from `release-note-generation`), use
`Invoke-PtReleaseComparison` instead of swapping builds once per PR. It ensures the host is
on the baseline build for Phase 1, upgrades once mid-run to the target build for Phase 2,
and finishes with verified cleanup/recovery:

```powershell
. "$skill\scripts\pt-baseline-installation.ps1"
$installed = Get-PtBaselineInstallation
$scope  = if ($installed.Installed) { $installed.Scope } else { 'PerUser' }
$arch   = if ($installed.Installed) { $installed.Architecture } else { [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant() }
$prefix = if ($scope -eq 'PerUser') { 'PowerToysUserSetup' } else { 'PowerToysSetup' }

$baseline = Resolve-PtBaselineRelease -Version '0.103.3551' -Architecture $arch -Scope $scope
$target   = Resolve-PtLocalReleaseInstaller `
    -Path "<run directory>\assets\$prefix-0.104.3561.0-$arch.exe" `
    -Version '0.104.3561.0' -Tag 'v0.104.3561' -Commit '<40-char SHA>' -BuildId '168920916' `
    -ExpectedSha256 '<64-char SHA-256 from assets-manifest.json>' `
    -Architecture $arch -Scope $scope

$comparison = Invoke-PtReleaseComparison `
    -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
    -Directory (Join-Path $env:LOCALAPPDATA ('PowerToys-Verification\release-cmp-' + [guid]::NewGuid().ToString('N'))) `
    -PreserveState $preserveState -Quiesce $quiesce -StartRuntime $startRuntime `
    -CaptureBaseline $captureBaselineBatch -CaptureTarget $captureTargetBatch `
    -RestoreState $restoreState -VerifyState $verifyState -AllowInstall
```

### Callback return contracts (minimal skeleton)

`Get-PtHelperSignatures` shows parameter types (`[scriptblock]`), not the callback return contracts enforced at runtime. Keep these five exact shapes:

- `-Directory` must **not** exist beforehand (the orchestrator creates it as a private recovery directory under `$env:LOCALAPPDATA`).
- `PreserveState` receives `($stateDir)` and returns **one `[string]` file path inside `$stateDir`** (an existing immutable receipt file, not a hashtable).
- `StartRuntime` returns **only `[int]` Runner PID** (returning nothing evaluates to `0` and fails binary identity; pipe any internal calls to `StartRuntime` helpers to `| Out-Null` inside other callbacks so PIDs do not leak into return values).
- `CaptureBaseline` returns a hashtable/object with `Status` in `'Captured'`, `'Reproduced'`, `'NotReproduced'`, `'Partial'`, or `'Unavailable'`.
- `VerifyState` receives `($receiptPath, $session)` and returns **one `[bool]`** (`$true` after independent comparison; a hashtable fails).

```powershell
$preserveState = { param($stateDir)
    # Save original files into $stateDir, write receipt JSON inside $stateDir, return its path string:
    $receipt = Join-Path $stateDir 'state-receipt.json'
    @{ CreatedUtc = (Get-Date).ToUniversalTime().ToString('o') } | ConvertTo-Json | Set-Content -LiteralPath $receipt -Encoding utf8
    return $receipt
}
$quiesce       = { param($session) Stop-MyPowerToysClean }
$startRuntime  = { param($session) return [int](Start-MyPowerToysAndWaitReady) }
$captureBase   = { param($session) <# capture BEFORE #>; @{ Status = 'Captured' } }
$captureTarget = { param($session, $prior) <# capture AFTER #>; @{ Status = 'Captured' } }
$restoreState  = { param($receipt, $session) Restore-MyPreservedFiles $receipt; Start-MyPowerToysAndWaitReady | Out-Null }
$verifyState   = { param($receipt, $session) return [bool](Test-MyPreservedFilesMatch $receipt) }
```

### Local validated candidate installers (`Resolve-PtLocalReleaseInstaller`)

`Resolve-PtBaselineRelease` remains strictly limited to published official GitHub release
URLs (`SourceKind = 'GitHubRelease'`). When the target candidate is a pre-downloaded ADO
release-candidate installer (not yet published on GitHub), resolve it through
`Resolve-PtLocalReleaseInstaller` (`SourceKind = 'LocalValidatedInstaller'`), which enforces:

- A non-reparse-point local file whose exact filename matches the selected `Scope`,
  `Architecture`, and `Tag`/`Version`.
- Mandatory explicit 64-character `-ExpectedSha256` match (copied into the private
  `$env:LOCALAPPDATA` recovery cache and re-verified before every installer invocation).
- Valid Microsoft Corporation Authenticode signature (`O=Microsoft Corporation`) and exact
  4-component PE `FileVersion` match.

### Transition rules, PasswordVault safety, and recovery

1. **Before Phase 1 (`Enter-PtReleaseComparisonBaseline`):**
   - Caches and verifies `BaselineInstaller`, `TargetInstaller`, and `OriginalInstaller` before
     touching the host (reusing `BaselineInstaller` or `TargetInstaller` when `Original`
     already matches either side, or resolving `Original` via `Resolve-PtBaselineRelease` /
     optional `-OriginalSelection`).
   - If the currently installed version **already matches `Baseline`**, runs **0** installs
     for Phase 1.
   - If the currently installed version **does not match `Baseline`**, quiesces PowerToys,
     uninstalls `Original` (if installed), installs `Baseline`, and confirms the running
     Baseline Runner identity.
2. **Mid-run transition (`Step-PtReleaseComparisonTarget`):**
   - Even if Phase 1 (`CaptureBaseline`) returns `NotReproduced` / `Unavailable` or throws,
     transition proceeds to `Target` as long as no reboot or interrupted installer is pending.
   - When `Target.Version > Baseline.Version` (and `-ForceCleanTargetInstall` is not set),
     performs an **in-place forward upgrade** (`/install /quiet /norestart`, preserving
     `InstallFolder`). Because WiX sets `UPGRADINGPRODUCTCODE`, forward upgrades do **not**
     trigger `UnsetAdvancedPasteAPIKeyCA` (`installer/PowerToysSetupVNext/Product.wxs`).
   - Otherwise (`Target.Version <= Baseline.Version` or `-ForceCleanTargetInstall`), performs
     a clean `Baseline` `/uninstall` followed by `Target` `/install`.
3. **PasswordVault preflight:** `New-PtReleaseComparisonPlan` computes `UninstallPlanned`.
   Whenever any `/uninstall` is planned (switching off a non-baseline `Original`, clean target
   replace, or `RestoreOriginal` back to an older/absent `Original`), at-risk PasswordVault
   credentials refuse the run unless `-AllowCredentialPreservation` is authorized with
   preserving callbacks. When `Original == Baseline`, `Target > Baseline`, and
   `PostRunAction = 'KeepTarget'`, `UninstallPlanned` is `$false` (zero uninstalls on the
   happy path); recovery still refuses any unexpected rollback `/uninstall` if at-risk
   credentials exist without `-AllowCredentialPreservation`, and completion independently
   re-verifies original fingerprints.
4. **Post-run disposition and interrupted recovery (`Complete-PtReleaseComparison`):**
   - `PostRunAction = 'RestoreOriginal'` (default): restores `Original` (skipping redundant
     uninstall/reinstall when `TargetReady` succeeded and `Target` already matches `Original`
     with exact PE path/hash identity), quiesces, runs `RestoreState` + `VerifyState`, and
     checks PasswordVault fingerprints.
   - `PostRunAction = 'KeepTarget'`: retains `Target` only after `TargetReady` and
     `TargetCompleted`, while still quiescing and running `RestoreState` + `VerifyState`. Any
     failure before `TargetCompleted` rolls back to `Original`.
   - For an interrupted `pt-release-comparison-session/v1` run, inspect with
     `Get-PtBaselineSession` and recover with `Complete-PtReleaseComparison` (never
     `Restore-PtBaselineInstallation`, which is scoped to `pt-baseline-session/v1`).
