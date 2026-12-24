# Optional Dev preview PR verification

Run behavioral PR validation for a preview release by handing off canonical candidate PRs from [preview-release.md](./scenarios/preview-release.md) to the [powertoys-verification](../../powertoys-verification/SKILL.md) skill (**Scenario B** — [PR validation](../../powertoys-verification/references/scenarios/pr-validation.md)).

This stage is **off by default**. Run it only when the user explicitly requests PR verification alongside a preview build. It complements—and never replaces—packaging verification (`verify-draft-preview-release.ps1`). Never publish a GitHub release, remove draft status, or upload verification artifacts as GitHub release assets.

## Invocation and options

Users trigger this stage in natural language—either directly in chat with the `release-note-generation` skill or when invoking the `Prepare Preview Release` agent—by adding verification intent to a preview-release request.

Examples:

- *"Prepare a Dev preview for ADO build `<URL or ID>` and verify the PRs using Scenario B (with install permission for baseline-to-candidate BEFORE/AFTER comparison)."*
- *"Prepare a Dev preview for build `<ID>` and validate PRs `#51234` and `#51235` against the installed candidate build."*
- *"Prepare a Dev preview for build `<ID>` and verify FancyZones PRs with two-phase BEFORE/AFTER comparison and keep the new preview installed afterward."*

| Option | Required | Default | Description |
| --- | --- | --- | --- |
| Behavioral PR verification | No | `off` | Opt-in toggle. Ordinary preview requests skip this stage and report `Not requested (default off)`. |
| Branch scope | No | `refs/heads/main` (Dev preview) | Designed for Dev previews (`main`). Do not run automatically on `stable` (`Release preview`) builds; if explicitly requested for a `stable` preview, apply this same exact-candidate contract. |
| PR scope | No | All `added` PRs from `delta-prs.json` (up to effective `MAX_AUTO`, default `25`) | Accepts explicit PR numbers, module/area filters, label filters, or a `MAX_AUTO` numeric override. Membership must remain a subset of canonical `delta-prs.json`; module/area and label filters evaluate against full GitHub PR labels and changed files, not normalized release-note columns. |
| Candidate build & comparison strategy | Yes (for candidate-artifact sign-off) | Read-only if candidate already installed; two-phase baseline→upgrade when install authority is granted | `release-note-generation` fixes two immutable endpoints—the previous baseline release (`previous-release.json`) and the new Step-7 validated ADO candidate installer (`release-context.json` + `assets-manifest.json`)—and passes them to Scenario B. With explicit installation authority (`-AllowInstall`), Scenario B runs its guarded two-phase lifecycle (`Invoke-PtReleaseComparison`: ensure baseline is installed, capture Phase 1 BEFORE evidence, upgrade once mid-run to the validated candidate installer, capture Phase 2 AFTER evidence). Without installation authority, the exact validated candidate must already be installed externally with verifiable provenance (`AfterOnly`). (Not required when the caller explicitly requests local PR-revision spot-checks instead of candidate-artifact sign-off.) |
| Post-run installation action | No | `RestoreOriginal` | Applies to guarded two-phase baseline→upgrade runs: `RestoreOriginal` (default; skips redundant reinstall if the host originally ran the target candidate) or `KeepTarget` (retain the newly upgraded candidate after verified completion while still restoring preserved user state). |
| Archive directory | No | OneDrive `PowerToys\PR-Validation\batch-<yyyyMMdd>-preview-<buildId>-<tag>\` when available (else `Generated Files/ReleaseNotes/preview-<buildId>/pr-verification/`) | Root directory for `selection.json`, Scenario B's `index.html` (when at least one PR is verified), and unique per-PR archives. Caller may supply another archive path. Keep verification reports out of the repo tree when OneDrive `PowerToys\PR-Validation` is available. |
| Resume / retry behavior | No | Reuse only matching archives | On rerun for the same `buildId` and `sourceCommit`, reuse a completed/sealed PR archive only when its `BITS:` mode, comparison strategy, and build provenance also match the current request (never reuse local PR-revision spot-check archives as candidate-artifact sign-off). Otherwise preserve earlier archives untouched and allocate a new unique archive directory for the fresh run or explicit retry. |

## Prerequisites and execution order

Run this stage only **after**:

1. Step 7 (`prepare-release-assets.ps1`) downloads and validates the exact ADO candidate installers and `assets-manifest.json`.
2. Step 10 (or Step 8 in dry-run mode) completes `verify-draft-preview-release.ps1` with `PASS`.

If build resolution, delta calculation, asset integrity, or draft packaging fails, stop at that terminal gate and do not run behavioral PR verification.

## Step 1 — Select PRs from canonical semantic delta

Take canonical PR **membership** exclusively from `<run directory>\delta-prs.json` (`added` PRs), and **order** the selected PR numbers using `<run directory>\sorted_prs.csv` to match the skill's PR-order convention (falling back to `delta-prs.json` order only if a PR is absent from `sorted_prs.csv`):

- **Do not re-parse `release-notes.md`** to discover PR numbers.
- **Do not substitute other PRs** outside `delta-prs.json`.
- **Evaluate scope filters against unfiltered GitHub PR metadata:** `delta-prs.json` provides membership without labels or file lists, and both `sorted_prs.csv` and `milestone_prs.json` contain label-filtered release-note rows (omitting labels such as `Needs-Verification`) without changed-file lists. Apply module/area and label filters against each candidate PR's unfiltered GitHub labels and changed files (via `gh pr view <N> --repo microsoft/PowerToys --json labels,files` or a separate raw unfiltered metadata cache created for this stage), keeping only PRs present in `delta-prs.json`.
- **Keep delta categories distinct:**
  - `delta-prs.json` (`added`) — behavioral verification candidates.
  - `removed-prs.json` — baseline-only PRs absent from the target commit; list in remaining/review scope, not as newly added behavioral targets.
  - `unattributed-commits.json` — commits without PR attribution; list as unverified commits requiring manual review.

Write `<archiveDirectory>\selection.json` as a lightweight local handoff manifest linking the release context to Scenario B:

```json
{
  "schemaVersion": 1,
  "buildId": 0,
  "version": "0.0.0.0",
  "tag": "v0.0.0",
  "sourceBranch": "refs/heads/main",
  "sourceCommit": "<40-char SHA>",
  "previousReleaseTag": "v0.0.0",
  "previousSourceCommit": "<40-char SHA>",
  "candidateInstallerAsset": "PowerToysUserSetup-0.0.0.0-x64.exe",
  "candidateInstallerSha256": "<64-char SHA-256>",
  "deltaMode": "same-lineage | branch-transition",
  "requestedScope": "all | explicit | module | label",
  "verificationMode": "candidate-artifact | local-pr-spot-check",
  "comparisonStrategy": "two-phase-baseline-upgrade | after-only-installed | local-pr-spot-check",
  "postRunAction": "RestoreOriginal | KeepTarget | None",
  "maxAuto": 25,
  "status": "ready | no-candidates | blocked",
  "statusReason": null,
  "selectedPrNumbers": [],
  "deferredPrNumbers": [],
  "removedPrNumbers": [],
  "unattributedCommitCount": 0,
  "generatedAt": "<UTC ISO-8601>"
}
```

### Empty candidate set

Let `N` be the post-filter candidate count after applying any explicit PR list, module/area filter, or label filter against `delta-prs.json`. If `N == 0` (either `delta-prs.json` has zero added PRs, or the filter matches zero PRs in `delta-prs.json`):

- Write `selection.json` with `"status": "no-candidates"` and the exact reason in `statusReason`.
- **Do not invoke `Export-PtBatchReport`** (it rejects empty batches) and do not promise an `index.html`.
- Preserve the completed packaging verification result and report the `No eligible PRs to verify` outcome alongside `removed-prs.json` and `unattributed-commits.json`.

### Size gate (`MAX_AUTO = 25`)

Let `effectiveLimit` be `MAX_AUTO` (default `25`, or the caller's explicit numeric override). Apply this guardrail uniformly to **every** scope (unfiltered, module/area-filtered, label-filtered, or explicit PR subset) across both direct-chat and `Prepare Preview Release` agent runs, respecting `preview-release.md`'s rule against mid-run questions:

- **`1 <= N <= effectiveLimit`:** Proceed sequentially through `selectedPrNumbers` in `sorted_prs.csv` order.
- **`N > effectiveLimit`:** **Stop and do not blind-loop or ask mid-run.** Write `"status": "blocked"`, `"maxAuto": effectiveLimit`, `"statusReason": "post-filter candidate count exceeds effective MAX_AUTO"`, and the module/area-grouped queue into `selection.json` (`deferredPrNumbers`), preserve the completed draft and packaging verification, do not invoke `Export-PtBatchReport` on an empty batch, and surface the grouped counts in the final review so the caller can re-invoke with a narrower filter or a higher explicit `MAX_AUTO` limit.

### Select checks by change, not label

Follow Scenario B's change-based selection rules:

- **Do not blanket-exempt** dependency updates, localization updates, or installer changes—they can affect runtime loading, rendered text/layout, or shell/COM registration.
- Classify genuinely non-interactive PRs as **exempt from UI driving** only (never mark them as `PASS` or exempt from all validation). Record which build, unit, functional, or CLI checks apply and which were actually executed.
- PRs requiring deep runtime checks without UI still count against `MAX_AUTO`.

## Step 2 — Bind fixed `(baseline, target)` release context and `BITS:`

Follow the [Scenario B bits contract](../../powertoys-verification/references/scenarios/index.md#pr-validation) with strict release-artifact provenance. `release-note-generation` fixes two immutable endpoints from the preview run and passes them to Scenario B:

- **Previous baseline release:** `$baseline.tag` / `$baseline.sourceCommit` from `<run directory>\previous-release.json` (official published GitHub release).
- **New target candidate release:** `$context.buildId`, `$context.version`, `$context.tag`, `$context.sourceCommit` from `<run directory>\release-context.json`, paired with the host-architecture/scope Microsoft-signed installer and exact SHA-256 recorded in `<run directory>\assets\assets-manifest.json`.

Choose the execution route from explicit caller authority and current host state:

1. **Guarded two-phase baseline → upgrade → target comparison (when explicit installation authority is granted):**
   - Pass both fixed endpoints into Scenario B's [two-phase release-pair lifecycle](../../powertoys-verification/references/guides/baseline-installation.md#two-phase-release-pair-comparison):
     - Resolve the published previous baseline via `Resolve-PtBaselineRelease -Version $baseline.tag ...`.
     - Resolve the Step-7 downloaded ADO candidate installer via `Resolve-PtLocalReleaseInstaller -Path ... -Version $context.version -Tag $context.tag -Commit $context.sourceCommit -BuildId $context.buildId -ExpectedSha256 <from assets-manifest.json> ...`.
     - Plan with `New-PtReleaseComparisonPlan -Baseline $baselineSel -Target $targetSel -PostRunAction <RestoreOriginal|KeepTarget>` and execute with `Invoke-PtReleaseComparison ... -AllowInstall` (plus `-AllowMachineScope` if per-machine in an already elevated session, and `-AllowCredentialPreservation` only with preserving callbacks if at-risk PasswordVault credentials exist and an uninstall is planned).
   - **Transition behavior:**
     - If the currently installed version does **not** match the previous baseline, Scenario B caches rollback material, quiesces PowerToys, uninstalls the current version, and installs the previous baseline for Phase 1 BEFORE capture (0 installs if the host is already on the previous baseline).
     - After Phase 1 captures eligible BEFORE evidence into a run-local staging folder, Scenario B performs **one** mid-run transition to the validated Step-7 target candidate installer (in-place forward upgrade when `Target.Version > Baseline.Version`) and independently verifies the running target Runner identity (`BITS: installed shipped artifact <target version> (read-only)`).
     - Note that candidate provenance is established automatically through the private hash-chained receipt (`pt-release-comparison-session/v1`) and `Confirm-PtBaselineRuntime` **only when `Step-PtReleaseComparisonTarget` actually installs the verified Step-7 target installer**. Reusing an already-installed same-version target without running the target installer still requires explicit authenticated payload or deployment-receipt provenance (`-TargetRunnerSha256`) plus runtime confirmation; otherwise report `BLOCKED`.
   - Do **not** run ad hoc handwritten installer commands outside `pt-baseline-installation.ps1`, do **not** bypass UAC/elevation or reboot automatically, and do **not** provision a VM.

2. **Read-only `AfterOnly` on an already-installed candidate (when installation authority is not granted):**
   - **Prove inclusion before driving:** `assets-manifest.json` records SHA-256 hashes of the downloaded installer EXEs and ZIPs (not extracted Runner or module binaries), while `release-context.json` identifies the ADO `buildId`, `version`, and `sourceCommit`. Neither file alone proves that the currently installed binaries came from that installer. Establish a verifiable link between the running installation and the validated candidate installer using one of:
     - **Authenticated installer-payload comparison:** confirm valid Microsoft Authenticode signatures, exact four-component PE file/product versions, and SHA-256 matches between the installed Runner/target binaries and the payloads extracted or inspected from the validated candidate installer in `<run directory>\assets\`; or
     - **Retained deployment receipt:** verify an external installation receipt (or a prior verified `pt-release-comparison-session/v1` receipt) recorded when that exact validated installer (`assets-manifest.json` installer SHA-256, `buildId`, and `sourceCommit`) was installed, corroborated by the currently running binaries' paths, versions, and SHA-256 hashes.
   - A PR's merged status or a version string alone is **not** inclusion proof. When verified, declare `BITS: installed shipped artifact <version> (read-only)` and drive read-only per Scenario B Step 2a (capture pre-state and restore in `finally{}`).

3. **Neither installation authority nor verified preinstalled candidate is available:**
   - **Do not silently fall back to Scenario B Step 2b** (building individual PR heads in detached worktrees) and claim Dev preview artifact sign-off. Rebuilding individual PR revisions produces separate PR-level evidence, not proof that the signed ADO release artifact works.
   - **Do not perform unguarded ad hoc installation:** without explicit installation authority for `Invoke-PtReleaseComparison` (and required scope/credential guards), do not uninstall or install PowerToys.
   - **Block cleanly:** Record `"status": "blocked"` in `selection.json` (`BLOCKED: exact candidate build not installed externally with verified provenance and guarded two-phase installation was not authorized`) without invoking `Export-PtBatchReport` on an empty batch, while preserving the completed packaging verification and unpublished draft.
   - **Explicit local PR spot-check request:** Only if the caller explicitly asks to validate individual PR revisions via local worktree builds instead of the ADO candidate artifact, follow Scenario B Step 2b (`BITS: local build of <Module> @ <sha/branch>, sideloaded`) and clearly label the result as **PR-revision evidence, not candidate-artifact sign-off**.

## Step 3 — Execute Scenario B per PR

Delegate runtime verification to `.github/skills/powertoys-verification/` without duplicating its engine, scripts, or report schema:

- **Unique archive per execution:** Store each PR's initial run under `<archiveDirectory>\<Module>-PR<Number>\` (`report.html`, `details.md`, and structured evidence archive). Scenario B's recorder rejects existing workspaces, completed/sealed runs cannot accept new attempts, and exports refuse overwrites:
  - **Resume:** Reuse a completed/sealed PR archive **only** when its recorded `buildId`, `sourceCommit`, `BITS:` mode (`installed shipped artifact` vs. `local build`), and build provenance all match the current run—never reuse a local PR-revision spot-check archive as candidate-artifact sign-off. Reserve workspace reuse strictly for compatible, unsealed resumes with matching `BITS:` mode and provenance.
  - **Mode/provenance mismatch or explicit retry:** Preserve earlier archives untouched, allocate a new unique archive directory (for example `<archiveDirectory>\<Module>-PR<Number>-<yyyyMMdd-HHmmss>\`) for the fresh run, and point the batch entry at the new archive.
- **Derive checks from each PR:** Read `gh pr view` and `gh pr diff` to derive observable claims and directly affected regression risks. Do not impose a fixed assertion quota, do not expand into a full Scenario A module checklist, and do not enforce a minimum `winapp` command count.
- **Record provenance:** Call `Set-PtVerificationPrContext` with the PR metadata, exact candidate build provenance (`buildId`, `version`, `sourceCommit`, installed path/hash, and payload comparison or deployment receipt reference), and comparison mode.
- **Video-first visual evidence:** Read [PR visual evidence](../../powertoys-verification/references/guides/visual-evidence.md) and freeze the PR video plan before driving. Changed visual/UX behavior requires video by default (including static UI changes) with assertion-to-time-range links; screenshots supplement video rather than replacing it. Use explicit exemptions only for genuinely non-visual changes or explicit caller exclusions, and record evidence-backed blockers when capture is unavailable.
- **Honest baseline comparison:** Keep the **release semantic comparison baseline** (`previous-release.json`) distinct from each PR's **behavioral BEFORE outcome**:
  - In **two-phase baseline → upgrade mode** (`Invoke-PtReleaseComparison`), `previous-release.json` serves as the shared Phase 1 build for the entire batch. Triage PRs up front so only bug fixes and changes to existing visual/UX surfaces run Phase 1 BEFORE captures on the baseline (skipping brand-new features and non-visual PRs). After the single upgrade to the candidate build, Phase 2 consumes each PR's staged BEFORE clip (`-ComparisonMode BeforeAfter`, assembling one labeled BEFORE → AFTER presentation video via `New-PtVideoSegment` + `Join-PtVideoPresentation` and registering it via `Set-PtVerificationPresentationVideo` so batch `index.html` links that single captioned comparison video and `report.html` features it above the raw side-material clips) when BEFORE reproduced, or records `-ComparisonMode AfterOnly` honestly (for new features, non-visual PRs, or bugs introduced after a `branch-transition` split that do not reproduce on `previous-release.json`). Never bisect, swap builds per PR, or block Phase 2 target checks because Phase 1 did not reproduce or was unavailable.
  - In **read-only preinstalled-candidate mode** (without installation authority), record `-ComparisonMode AfterOnly` honestly (or `-ComparisonMode BeforeAfter` only if genuine BEFORE evidence on an older build was already captured) without swapping releases automatically.
- **Shared state, failure isolation, and cleanup:**
  - Consult any recovery handoff and follow [session-safety.md](../../powertoys-verification/references/guides/session-safety.md) and [clipboard-guard.md](../../powertoys-verification/references/guides/clipboard-guard.md).
  - Serialize UI-driving PRs so shared PowerToys settings, Runner state, and desktop focus never collide.
  - A failed or blocked check stops only its dependent steps; continue independent checks and subsequent PRs while preserving the original failure evidence.
  - Restore only attributed changes and verify original file/runtime readiness (restarting the executable alone is not restoration).
  - Retain run-local discoveries and adapters in the run archive; do **not** automatically edit module profiles or promote helper scripts during preview verification.

## Step 4 — Validate archive, generate batch index, and report independently

1. **Zero executed PRs (`no-candidates` or pre-execution `BLOCKED`):** Skip `Test-PtVerificationArchive` and `Export-PtBatchReport` (do not pass an empty batch to `Export-PtBatchReport` or promise an `index.html`). Keep `selection.json` as the audit record and report the outcome in item 5 below.
2. **Validate archives (when at least one PR was processed):** Run `Test-PtVerificationArchive` on each generated PR archive to confirm manifest coverage, relative paths, and integrity records.
3. **Generate batch index (when at least one PR was processed):** Run `Export-PtBatchReport` to write `<archiveDirectory>\index.html` accounting for every processed PR (pointing each retried PR at its latest unique archive), UI-exempt PRs, any `deferredPrNumbers` queue above `MAX_AUTO`, and any unresolved recovery obligations.
4. **Keep private and shared artifacts separate:** Follow [visual-evidence.md](../../powertoys-verification/references/guides/visual-evidence.md#8-archive-review-and-publish) to keep private canonical evidence separate from any sanitized sharing/review copy, each validated with its own integrity records.
5. **Report five independent dimensions** in the handoff described by [preview-reporting.md](./preview-reporting.md):
   - Packaging & draft validation (`verify-draft-preview-release.ps1`)
   - Product behavior verdicts (`PASS`, `FAIL(product|checklist)`, `BLOCKED(BLK-*)`, `SKIPPED(SKIP-ADMIN|SKIP-POLICY)`), or explicit `No eligible PRs` / stage-level `BLOCKED` status
   - Visual/video coverage (`Produced`, `Exempt`, `Blocked`, `Missing` — missing required video withholds complete sign-off without relabeling an independently established product `PASS` as `FAIL`)
   - Remaining / unverified scope (deferred PRs, UI-exempt PRs, removed PRs, unattributed commits)
   - Restoration & archive integrity (restoration verification, unresolved obligations, `Test-PtVerificationArchive` status)
6. **Publication boundaries:**
   - Never upload `pr-verification/` files as GitHub release assets.
   - Never post PR comments, reviews, or media uploads without separate human approval of the exact content.
   - Never publish the draft release.
