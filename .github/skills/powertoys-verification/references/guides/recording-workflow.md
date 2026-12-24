# Recording a verification run

Use the same loop for a module or a PR: **prepare → drive → observe and judge → restore → export**.
For example, “the shortcut was sent” is a driver fact; “one full Shortcut Guide opened over
the owned Notepad window” is a behavior you can verify.

| Before driving | Module checklist (Scenario A) | PR validation (Scenario B) |
|---|---|---|
| Scope and bits | One module's frozen checklist against the installed shipped build. | One PR's claims from its description and diff. Use the installed build only if it contains the change; otherwise follow the [PR build route](../scenarios/pr-validation.md#step-2--get-the-bits-under-test). |
| Evidence | Choose an observer for each assertion. No blanket screenshot or video requirement. | A user-visible PASS needs Normal visual evidence. Before driving, [freeze the video plan](visual-evidence.md#freeze-the-pr-video-plan): changed visual/UX claims normally need reviewed video, not screenshots alone. |

**One live workspace, one writer, one PowerShell runspace.** Start recording before runtime
discovery. Use the active writer's `Get-PtVerificationReview` for progress; do not open the
live journal from a second shell to monitor it. Record an observation in its own step before
an unrelated action can fail. A cleanup error must not erase an observation or the original error.

## 1. Prepare

Use PowerShell 7 and a **new, not-yet-created** workspace under `%TEMP%`. Declare `BITS`,
finish [tool preparation](winapp-toolchain.md), then freeze the actual inputs, not just a Git SHA.
For A, use the [module checklist instructions](../scenarios/index.md#module-checklist). For B, include the
PR description, diff and derived checklist (each custom `-Inputs` entry requires an explicit
`Role` from `Skill`, `Profile`, `Checklist`, `Helper`, or `Other` — use `Other` for template snapshots — and each
`$items` entry requires string `Admin = 'NO' | 'YES'`, `Clarity`, and boolean `UserVisible`).
In both, include the driver, template, profile
and other source/tool snapshots used; the template adds the skill and shared helpers.

Minimal Scenario B `$items` / `$inputs` / `-Report` contract:

```powershell
$items = @(
    @{ Id = 'PR12345-MAIN'; Admin = 'NO'; Clarity = 'CLEAR'; UserVisible = $true
       Description = 'PR claim summary'
       Assertions = @(@{ Id = 'behavior'; Description = 'Expected observable outcome.' }) }
)
$inputs = @(
    @{ Path = $checklistPath; Name = 'pr-12345-checklist.md'; Role = 'Checklist' }
    @{ Path = $PSCommandPath; Name = 'run-pr12345.ps1'; Role = 'Other' }
)
# Register Set-PtVerificationPrContext, Set-PtVerificationPresentationVideo, and any
# local draft comment inside the template's -Report callback (not a separate step-less attempt).
```

Define the module-specific callbacks and plans before calling the
[run template](../../templates/verification-run.ps1). **Preflight is read-only**: record the
session diagnostic, elevation, target identity and input readiness. Prepare fixtures and
perform any authorized launch in `Cases` **after** preserving the affected state.
Before running a new or edited driver `.ps1` against the live desktop, run the fast AST pre-check
(`pwsh -NoProfile -Command ". '$skill\scripts\pt-driver-lint.ps1'; Test-PtDriverScript -Path '<driver.ps1>' -ThrowOnError"`)
and use `Get-PtHelperSignatures -Pattern '<keyword>'` whenever you need exact helper parameters or
return-object property names without reading raw `.ps1` sources.
If the run touches borrowed Settings, clipboard, windows or providers, declare ownership,
cleanup dependencies and actual baseline comparisons in the [resource plan](session-safety.md).

### Report callback

Define this callback before starting the run. It executes after cleanup. Use only the
executing agent's authorized session log, verified session ID and known outer entry
call IDs. The example assumes continuous execution; for recovery separated by reporting,
pass distinct intervals so reporting time is excluded.

```powershell
$report = {
    param($attempt)
    $journal = @(Read-PtReportEvents $attempt.Run)
    $cleanup = $journal | Where-Object {
        $_.Type -eq 'AttemptStopped' -and $_.Phase -eq 'Cleanup'
    } | Select-Object -Last 1
    if (-not $cleanup) { throw 'Execution/cleanup cutoff is unavailable.' }
    Add-PtAgentExecutionStatistics -Attempt $attempt -SessionLogPath $sessionLogPath `
        -SessionId $executionSessionId -EntryToolCallId $entryToolCallIds `
        -ExecutionSegments @(@{ StartUtc=$journal[0].Timestamp; EndUtc=$cleanup.Timestamp }) | Out-Null
}
```

### Run the template

`Cases` receives the run; `Preflight` and `Report` receive their active attempts. The
template runs cleanup in `finally` and exports the report. It does not choose product
actions or assign verdicts. Supply actual retrospective rows or use `-NoFriction`
instead when justified.

```powershell
$arguments = @{
    Skill = $skill; Workspace = $workspace; Module = $module; Bits = $bits
    Scenario = $scenario; Items = $items; Inputs = $inputs
    ResourcePlan = $resources; CleanupPlan = $cleanupPlan
    Preflight = $readOnlyChecks; Cases = $driveAndReview
    Report = $report; Retrospective = $retrospective
}
if ($scenario -eq 'B') { $arguments.VideoPlan = $videoPlan }
$export = & "$skill\templates\verification-run.ps1" @arguments
```

## 2. Drive the specified action

Use `Invoke-PtVerificationCase` inside `Cases`. Route `winapp ui` calls through
`Invoke-PtWinApp` with arguments **after** `ui`; nested helper calls are recorded automatically.
Use scoped UIA or an identity-guarded input target. A named event cannot prove a physical binding.

**Worked example: `SG-BASIC/L48.activation`.** In recorded setup, follow the
[Shortcut Guide profile](../modules/shortcut-guide.md): preserve and verify the Win+Shift+/ binding,
ordinary manifests and enabled/ready, hidden guide. Create `$notepad` with
`New-PtNotepadFixture -Workspace $run.Workspace`, verify its non-elevated identity, and retain its receipt for cleanup.
The following is the activation part of `$driveAndReview`, **not** the entire `SG-BASIC` item.

```powershell
Invoke-PtVerificationCase -Run $run -ItemId SG-BASIC `
    -Name 'Default shortcut from owned Notepad' `
    -Command 'Use the configured chord; observe the full guide; dismiss with Escape' `
    -ArgumentList @($notepad.Identity) -Action {
        param($attempt, $target)
        $cycle = Invoke-PtShortcutGuideCycle -ForegroundTarget $target -Workspace $attempt.Run.Workspace `
            -Entry Chord -CloseRoute Escape -TimeoutSeconds 9 -ArgumentList @($attempt) -Action {
                param($session, $attempt)
                $guide = $session.GuideTarget
                $view = Get-PtShortcutGuidePresentation -GuideTarget $guide
                $hosts = @(Get-PtNativeWindow -ProcessId $guide.processId -ClassName $guide.className -Visible)
                $actual = "Presentation: $($view.Kind); visible guide hosts: $($hosts.Count)."
                $seq = Add-PtVerificationObservation -Attempt $attempt -AssertionId L48.activation `
                    -Actual $actual -Detail @{ Target=$session.ForegroundTarget; Guide=$view; Count=$hosts.Count }
                if ($view.Kind -eq 'FullGuide' -and $hosts.Count -eq 1) {
                    Add-PtVerificationAssertion -Attempt $attempt -AssertionId L48.activation `
                        -ObservationSequence $seq -Verdict PASS -Category 'Physical chord and observed host/content' -Reason $actual
                }
            }
        if ($cycle.Close.After.Kind -ne 'Hidden') { throw 'Owned guide did not dismiss.' }
    } | Out-Null
```

The cycle sends one chord to the guarded target, records the observation **before** closing,
and cleans up its own overlay on error. Review a mismatch before classifying it; an
unclassified visible host is not proof of a product failure. If the cycle throws before
observation, keep the receipt and error to distinguish an actual early dismissal from an observer error.
Do not pass the assertion on command success, retry silently, or substitute a named event.

## 3. Observe and judge

- Record what actually changed: UIA for selection/focus, counters for memory, pixels for
  rendering. Attach fresh evidence to each Normal judgment. Use `-Detail` for large output;
  keep private payloads out of the report. Review screenshots or playback before citing them.
- Review every 3–5 related cases with `Get-PtVerificationReview -Run $run`. Use `SKIPPED`
  for policy exclusions, `BLOCKED` for concrete obstacles and `NOT-OBSERVED` for unfinished
  work. `Add-PtVerificationDispositions` accepts a batch of previously unobserved children.
  Complete the item with `Complete-PtVerificationItem` after reviewing **all** its children.
- In new Scenario A runs, all reviewed Normal assertions passing means **item PASS**.
  A valid Normal failure remains a failure. Diagnostic recovery is not proof of normal
  behavior. For PRs, report video delivery separately; missing required footage withholds
  signoff. Neither a driver error nor unperformed coverage is a product failure.

## 4. Restore

Release input, dismiss only owned surfaces and remove fixtures at their declared boundary.
In the example, use `Remove-PtNotepadFixture` with the original fixture, not a process-name
kill. Restore the original binding, enablement, files and desktop state that were touched.
In Normal Cleanup record fresh comparisons against **this run's** baseline and register a
`Kind = Restoration` artifact before calling `Add-PtVerificationRestoration -Verdict PASS`.
Successful function return is not restoration evidence. Preserve unknown changes and private recovery
material if restoration is incomplete; continue independent checks where safe.

## 5. Export

After cleanup, follow the [reporting format](reporting-format.md) for execution statistics,
retrospective and final review. Close the execution interval and register sanitized
statistics in `Report`. If reporting fails, repair the unsealed report without replaying
product interactions or starting another cleanup attempt just to attach statistics.
The fixed exporter produces `report.html`, `details.md`, `results.json` and an integrity
manifest (`Complete-PtVerificationRun` already writes these final files; do not call
`Export-PtVerificationReport -Final` again afterward or it will reject overwriting).
**Item PASS is not run signoff:** incomplete execution, unverified cleanup or
missing required PR media can still withhold signoff. Export partial results honestly.
Validate with `Test-PtVerificationArchive` before and after [archiving](../../SKILL.md#step-7--archive-the-workspace-to-the-sign-off-folder-do-this-last);
give the archived report path. Never overwrite a sealed run.

**Only if needed:** for an interruption, stop the original writer, inspect owned state and
follow [resource recovery](session-safety.md#independent-runs-and-interrupted-work); do not
replay a gesture or fabricate its completion. For a mistaken judgment, manual recorder use,
or archive internals, see the [recorder reference](recorder-reference.md).
