# Verification recorder reference

For an ordinary module or PR run, start with the [operator guide](recording-workflow.md).
This reference is for callers extending a driver, repairing an unsealed report or maintaining
the recorder. Dot-sourcing [`pt-verification-report.ps1`](../../scripts/pt-verification-report.ps1)
defines functions; it does not probe the desktop, launch PowerToys or create a run.

## Public API

| Operation | Contract |
|---|---|
| `Get-PtVerificationInputs -Skill -Inputs` | Includes the actual skill and loaded helper sources. Add the driver, fixture sources, referenced inputs and tool snapshots actually used; the helper does not discover external dependencies. |
| `New-PtVerificationRun -Workspace -Module -Bits -Scenario -Items -Inputs` | Requires a nonexistent workspace. Snapshots inputs before recording and returns the single writer handle. `-VideoPlan` is for [Scenario B only](visual-evidence.md#freeze-the-pr-video-plan). |
| `Set-PtVerificationPrContext -Run -Number -Title [-Url -Author -State -HeadSha -BaseSha -Modules -BuildProvenance -ComparisonMode -BaselineSummary -NonUiChecks -DraftComment]` | Scenario B only. Appends structured PR provenance (`ComparisonMode`: `BeforeAfter`, `AfterOnly`, or `NotApplicable` — informational only, never withholds signoff) and optional relative draft-comment artifact to the journal for the `report.html` Overview card and batch index. |
| `Open-PtVerificationRun -Workspace [-JournalName]` | Reopens an existing run. A partial export's nondefault journal is a read-only snapshot, not another writer or a way to resume an interrupted gesture. |
| `Invoke-PtVerificationCase -Run -ItemId/-Context -Name -Command -Action/-ScriptFile [-ArgumentList] [-RecordOnly]` | Wraps attempt start, a recorded outer step, and attempt stop. Callback receives the attempt first, then `-ArgumentList`; result contains `Attempt` and `Output`. Pass `-RecordOnly` for bookkeeping-only steps excluded from driver metrics. |
| `Start-PtVerificationAttempt` / `Stop-PtVerificationAttempt -Attempt -Reason` | Manual lifecycle: specify `-Run`, `-ItemId` or `-Context`, `-Kind Normal/Diagnostic`, and `-Name`. Stop only after all steps finish. Stopping does not assert success. |
| `Get-PtActiveVerificationAttempt` / `Set-PtActiveVerificationAttempt -Attempt` | Ambient context is local to one runspace. `-Activate` opts in at start; `$null` clears it. Recorded steps install and restore their own context. |
| `Invoke-PtVerificationStep -Attempt -Name -Command -Action/-ScriptFile [-ArgumentList]` | Records exact source, arguments, streams and outcome; returns the original success-stream objects and rethrows the original error. `-Implementation` snapshots a loaded wrapper's implementation. |
| `New-PtVerificationArtifactPath -Attempt -Name` / `Add-PtVerificationArtifact -Attempt -Path -Kind -Description` | Reserve a unique output, then seal the produced file. Supported kinds: Evidence, Screenshot, Video, Restoration. If registering outside the producing step, pass its actual `-StepId`. |
| `Add-PtVerificationArtifactBundle -Attempt -Path -Name -Description` | Imports a bounded, quiescent directory. Use the returned `Path` and `Files` to retain internal links; unsupported names, redirections and size excesses are errors. |
| `Reject-PtVerificationArtifact -Attempt -Path -Reason` | Closes an unused reservation after its producer stops. `-RemoveFile` applies only to that exact unused file. Cannot remove registered evidence, hide a driver error or undo a verdict. |
| `Add-PtVerificationObservation -Attempt -AssertionId -Actual [-Evidence] [-Detail]` | Appends raw facts without assigning a verdict; returns the observation sequence. Optional `-MediaRanges` map evidence to video intervals. |
| `Add-PtVerificationAssertion -Attempt -AssertionId -Verdict -Category -Reason` | Assigns a reviewed judgment. Supply `-Evidence` or `-ObservationSequence` from this assertion and attempt; the latter inherits its evidence and ranges. |
| `Add-PtVerificationDispositions -Run -ItemId -Dispositions [-EvidencePaths]` | Records a batch of concrete `BLOCKED`, `SKIPPED` or `NOT-OBSERVED` outcomes. Each row in `-Dispositions` uses `@{ Id; Verdict; Category; Reason }` (note `Id`, not `AssertionId`). Rejects duplicate/unknown IDs, PASS/FAIL, or replacing existing observations. |
| `Get-PtVerificationReview -Run [-ItemId] [-MaxTextCharacters]` | Incremental, **not integrity-validated**. Only dirty cases are reprojected. Returns bounded text previews (512 characters by default), truncation flags, observation sequences and evidence counts. |
| `Get-PtVerificationAttempt -Run -AttemptId` | Retrieves a **stopped** handle for post-capture judgment; it cannot execute steps. Do not serialize/reconstruct handles. |
| `Complete-PtVerificationItem -Run -ItemId -Reason [-Caveats]` / `Reopen-PtVerificationItem -Run -ItemId -Reason` | Record explicit closeout, or reopen just the affected item in an unsealed run. Neither changes assertion history. |
| `Invalidate-PtVerificationAssertion -Attempt -Sequence -Cause -Reason -Evidence` | Correct an invalid observation/judgment with fresh Normal evidence from a different attempt of the same item. Not a replacement judgment. |
| `Add-PtVerificationRestoration -Attempt -Verdict -Reason [-Evidence]` | Only in Normal Cleanup. PASS requires fresh registered Restoration evidence. Compare all affected resources, not just the last resource repaired. |
| `Export-PtVerificationReport -Run` | Export a partial HTML report, details, results, manifest and frozen journal without sealing the run. `-Final` is only for a recorded completion whose final files were not written. Never overwrite an export. |
| `Complete-PtVerificationRun -Run -Retrospective` or `-NoFriction` | Validate evidence, record completion and write the final export, even for WITHHELD signoff. Returns `Report`, `Details`, `Results`, `Manifest`, `Signoff`. |
| `Test-PtVerificationArchive -Workspace [-ManifestName]` | Replay the frozen journal and verify manifest coverage, relative paths, lengths and hashes. Throws on invalidity; returns `Valid`, `RunId`, `FileCount`, `Signoff`. |
| `Export-PtBatchReport -BatchDirectory -Entries [-Title -Source -UnresolvedObligations -WorktreesSummary]` | Generate a filterable multi-PR Scenario B `index.html`, `batch-results.json`, and `batch-manifest.json` directly from each PR archive's validated `results.json`. |

### Input and evidence boundaries

- Input roles must include `Skill`, `Checklist` and `Helper`. Include the `Profile` when one
  applies and `Other` sources as needed. Use real files and unique ASCII-safe basenames.
  Directory traversal, reserved device names and redirecting reparse points are rejected;
  OneDrive placeholders that hydrate in place are allowed.
- `Items` carry a unique `Id`, `Description`, `Admin` (`NO`, `YES`), `Clarity`
  (`CLEAR`, `REWRITTEN`, `VAGUE-*`), Boolean `UserVisible`, and nonempty `Assertions`
  with IDs unique within the item. All children count. New runs reject `Required=false`;
  legacy metadata does not make an assertion optional.
- `Actual` and `Reason` are limited to 4096 UTF-8 bytes. Put large **shareable** observations
  in `-Detail`: strings become UTF-8 text, objects become JSON. Do not pass sensitive data
  as arguments or output: commands, streams, serialized values and errors are retained.
- A reserved output gets its name on allocation. An external import can specify `-Name`;
  otherwise the recorder preserves `OriginalName` and uses a safe storage alias when needed.
  Reuse of an unchanged same-attempt file preserves its original metadata. Cross-attempt
  imports carry `OriginAttemptId`, `OriginStepId` and `ReferenceOnly`; never copy a file to
  erase its origin. Synthetic fixtures (`-Synthetic`) and history alone cannot prove product behavior.
- `ItemVerdictPolicy=AssertionsOnly` is frozen for new Scenario A runs. Preserve legacy
  scoring when reopening or validating old runs. `InfrastructureAcceptance` is **not product
  signoff**. For verdict categories, evidence rules and report layout see the
  [reporting contract](reporting-format.md#recorded-report-rules).

## Recorded execution

Run synchronously with a single writer. `Invoke-PtWinApp` records its actual `winapp ui`
arguments, implementation and stdout/stderr even inside another helper. Do not clear the
ambient attempt or call the native CLI to avoid recording. The recorder cannot intercept
arbitrary commands in another process; record the actual command, source and outcome.

`-ScriptFile` executes at its original path in a new script scope without changing the working
directory. A read lease checks the script against its snapshot and excludes writers/deletion
during that call. A mismatch fails **before** execution (`ActionStarted=false`).
`$PSScriptRoot` still resolves sibling files; include those dependencies in the inputs.
For wrappers prefer `-ArgumentList` and `-Implementation` over embedding serialized state in
`-Command`. Run and attempt handles are recorded as identities, scriptblocks as text; callbacks
receive the actual objects. Unsupported cycles/depth fail before execution.

Formatting commands (`Format-Table`, `Format-List`) do not need an `Out-String` workaround.
The recorder retains packet types, renders readable stdout, and preserves success-stream
objects for the caller. Check native exit codes where the PowerShell runtime does not make
them terminating errors. Capture binary output in a file, not through the text pipeline.

## Corrections and recovery

- Use the **latest Normal attempt addressing each assertion**. A partial attempt leaves
  unrelated judgments intact. An unreviewed newer raw observation remains pending, not an
  older PASS; delayed review cannot supersede newer evidence. Valid failures persist until
  explicitly invalidated. Diagnostic recovery stays separate.
- To correct an observer mistake, reopen the affected item if completed. Collect fresh evidence
  in a new Normal attempt, invalidate the old judgment by sequence with cause `InvalidObservation`
  or `IncorrectJudgment`, then record the replacement. Invalidation alone never grants PASS or
  revives an older PASS. A different product build or changed checklist needs a new run.
- After interruption, follow [resource recovery](session-safety.md#independent-runs-and-interrupted-work). Template
  `-Resume` requires the original unsealed workspace, unchanged inputs/plans and stopped
  attempts with no interrupted steps. It invokes the supplied callbacks, not a checkpoint
  scheduler. Do not rerun UI to fix report preparation: use a reporting-only Diagnostic
  attempt after cleanup, then finalize.

## Companion Session-Safety & Statistics APIs

Quick signature index for the most frequently called non-recorder helpers (so drivers don't need to inspect raw `.ps1` sources):

| Helper (`scripts\`) | Key functions & parameters |
|---|---|
| `pt-session-safety.ps1` | `New-PtResourceSession -Run -ResourcePlan` · `Open-PtResourceSession -Run` · `Register-PtCreatedWindow -Identity -Creation` · `Register-PtCreatedProcessWindows -Creation` · `Start-PtOwnedProcess -FilePath [-ArgumentList]` (requires a declared owned Process path) · `Stop-PtOwnedProcess -Creation -RequestExit` · `Invoke-PtCleanupPlan -Attempt -Steps` · `Complete-PtResourceSession -Attempt` |
| `pt-settings-session.ps1` | `Get-PtSettingsUiSnapshot -Hwnd` (capture **before** navigation) · `Restore-PtSettingsUiSnapshot -Snapshot` |
| `pt-state-snapshot.ps1` | `Get-PtDesktopSnapshot [-WindowHwnd]` / `Restore-PtDesktopSnapshot -Snapshot` · `Get-PtFileSnapshot -Path` / `Restore-PtFileSnapshot -Snapshot [-ExpectedState]` · `Get-PtRegistrySnapshot -SubKey -ValueNames` / `Restore-PtRegistrySnapshot -Snapshot -ExpectedState` · `Get-PtWindowIdentity -Hwnd` / `Assert-PtWindowIdentity` |
| `pt-agent-statistics.ps1` | `Add-PtAgentExecutionStatistics -Attempt -SessionLogPath -SessionId -ExecutionSegments @(@{StartUtc;EndUtc}) [-EntryToolCallId] [-CaseByToolCallId]` · `Get-PtAgentExecutionStatistics` |
| `pt-driver-lint.ps1` | `Get-PtHelperSignatures [-Pattern] [-ScriptPattern]` (AST lookup of exact params + return keys across any `pt-*.ps1`, ~0.3s) · `Test-PtDriverScript -Path <driver.ps1> [-ThrowOnError]` (pre-run static linter) |

## On-disk contract

| Location | Meaning |
|---|---|
| `run.json`, `inputs\` | Immutable run identity, inventory, scenario/policy and actual input bytes. A checkout SHA alone does not identify a dirty driver. |
| `events.jsonl` | Append-only, sequenced, hash-chained events. `StepStarted` precedes execution; a missing `StepEnded` is INCOMPLETE with no invented end/duration. `DurationMs` measures the whole step; `ActionDurationMs` excludes source preparation and completion hashing. |
| `sources\<SHA256>\` | Deduplicated `executed.ps1` and `implementation.ps1` source bytes. Sharing source does not share evidence. |
| `attempts\` | Unique attempt, step and artifact paths. Steps retain commands, arguments, stdout, structured streams and errors; exact raw files are authoritative for reproduction. |
| `report.html`, `details.md`, `results.json` | Compact human review, complete trace, structured results including assertion origins. Use the fixed renderer; do not generate judgments from presentation files. |
| `artifact-manifest.json` | Lengths/hashes of inputs, evidence, journal and exports. Relative paths survive moving the whole archive. A partial manifest uses its own journal snapshot, not later live events. |

Export and archive validation replay the full journal and check evidence, rather than trusting
the incremental review cache. Never edit sealed files or export while workers are writing.
If export fails, retain the original error, outputs and any `export-failure-*.txt` or
`finalization-failure-*.txt` diagnostic. A valid archive proves integrity, not a passing
product; the hashes detect accidental corruption, not malicious rewriting of the archive.
