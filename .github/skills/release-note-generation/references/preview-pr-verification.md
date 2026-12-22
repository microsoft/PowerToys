# Optional Dev preview PR verification

Run behavioral PR validation for a preview release by handing off canonical candidate PRs from [preview-release.md](./scenarios/preview-release.md) to the [powertoys-verification](../../powertoys-verification/SKILL.md) skill (**Scenario B** — [PR validation](../../powertoys-verification/references/scenarios/pr-validation.md)).

This stage is **off by default**. Run it only when the user explicitly requests PR verification alongside a preview build. It complements—and never replaces—packaging verification (`verify-draft-preview-release.ps1`). Never publish a GitHub release, remove draft status, or upload verification artifacts as GitHub release assets.

## Invocation and options

Users trigger this stage in natural language—either directly in chat with the `release-note-generation` skill or when invoking the `Prepare Preview Release` agent—by adding verification intent to a preview-release request.

Examples:

- *"Prepare a Dev preview for ADO build `<URL or ID>` and verify the PRs using Scenario B."*
- *"Prepare a Dev preview for build `<ID>` and validate PRs `#51234` and `#51235` against the installed build."*
- *"Prepare a Dev preview for build `<ID>`, install the candidate build with rollback, and verify FancyZones PRs."*

| Option | Required | Default | Description |
| --- | --- | --- | --- |
| Behavioral PR verification | No | `off` | Opt-in toggle. Ordinary preview requests skip this stage and report `Not requested (default off)`. |
| Branch scope | No | `refs/heads/main` (Dev preview) | Designed for Dev previews (`main`). Do not run automatically on `stable` (`Release preview`) builds; if explicitly requested for a `stable` preview, apply this same exact-candidate contract. |
| PR scope | No | All `added` PRs from `delta-prs.json` (up to `MAX_AUTO = 25`) | Accepts explicit PR numbers, module/area filters, or label filters. Must remain a subset of canonical `delta-prs.json`. |
| Candidate deployment authority | No | `not granted` | Required before installing or replacing PowerToys with the downloaded ADO candidate installer from `<run directory>\assets\`. |
| Archive directory | No | `Generated Files/ReleaseNotes/preview-<buildId>/pr-verification/` | Root directory for `selection.json`, Scenario B's `index.html`, and per-PR `{Module}-PR{Number}/` archives. Caller may supply another archive path (for example under OneDrive `PowerToys\PR-Validation`). |
| Resume existing batch | No | `true` | On rerun for the same `buildId` and `sourceCommit`, preserve existing per-PR archives and verify only remaining or explicitly requested PRs. |

## Prerequisites and execution order

Run this stage only **after**:

1. Step 7 (`prepare-release-assets.ps1`) downloads and validates the exact ADO candidate installers and `assets-manifest.json`.
2. Step 10 (or Step 8 in dry-run mode) completes `verify-draft-preview-release.ps1` with `PASS`.

If build resolution, delta calculation, asset integrity, or draft packaging fails, stop at that terminal gate and do not run behavioral PR verification.

## Step 1 — Select PRs from canonical semantic delta

Source candidate PRs exclusively from `<run directory>\delta-prs.json` in canonical order (`sorted_prs.csv` / `delta-prs.json`):

- **Do not re-parse `release-notes.md`** to discover PR numbers.
- **Do not substitute other PRs** outside `delta-prs.json`.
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
  "deltaMode": "same-lineage | branch-transition",
  "requestedScope": "all | explicit | module | label",
  "maxAuto": 25,
  "selectedPrNumbers": [],
  "deferredPrNumbers": [],
  "removedPrNumbers": [],
  "unattributedCommitCount": 0,
  "generatedAt": "<UTC ISO-8601>"
}
```

### Size gate (`MAX_AUTO = 25`)

Apply Scenario B's guardrail (`MAX_AUTO = 25`, tunable when the caller specifies an explicit limit):

- **`N <= MAX_AUTO`:** Proceed sequentially through the selected PRs in canonical order.
- **`N > MAX_AUTO` without an explicit scope:** **Stop and do not blind-loop.**
  - **Interactive mode:** Present the candidate PRs grouped by module/area with counts and ask the user to scope by module, label, or explicit PR subset before driving. Record unverified PRs in `deferredPrNumbers`.
  - **Unattended mode** (including the `Prepare Preview Release` agent): Record the grouped queue in `selection.json` (`deferredPrNumbers`) and stop behavioral verification as `BLOCKED (scope exceeds MAX_AUTO)` without guessing a subset or failing the unpublished draft.

### Select checks by change, not label

Follow Scenario B's change-based selection rules:

- **Do not blanket-exempt** dependency updates, localization updates, or installer changes—they can affect runtime loading, rendered text/layout, or shell/COM registration.
- Classify genuinely non-interactive PRs as **exempt from UI driving** only (never mark them as `PASS` or exempt from all validation). Record which build, unit, functional, or CLI checks apply and which were actually executed.
- PRs requiring deep runtime checks without UI still count against `MAX_AUTO`.

## Step 2 — Bind `BITS:` to the exact ADO candidate build

Follow the [Scenario B bits contract](../../powertoys-verification/references/scenarios/index.md#pr-validation) with strict release-artifact provenance. For Dev preview sign-off, the bits under test must be the **exact ADO candidate build** (`$context.version` @ `$context.sourceCommit`) validated in Step 7:

1. **Prove inclusion before driving:** Verify the installed PowerToys path, binary PE version, file SHA-256 / product identity, and commit provenance against `release-context.json` and `assets-manifest.json`. A PR's merged status or a three-component tag string alone is **not** inclusion proof.
2. **Exact candidate is already installed:**
   - Declare `BITS: installed shipped artifact <version> (read-only)`.
   - Drive read-only per Scenario B Step 2a (artifact immutable; capture pre-state and restore in `finally{}`).
3. **Exact candidate is not installed:**
   - **Do not silently fall back to Scenario B Step 2b** (building individual PR heads in detached worktrees) and claim Dev preview artifact sign-off. Rebuilding individual PR revisions produces separate PR-level evidence, not proof that the signed ADO release artifact works.
   - **Candidate deployment requires explicit authority:** Installing the downloaded ADO candidate installer from `<run directory>\assets\` is allowed only when the caller explicitly grants deployment and restoration authority, with captured pre-install state, a verified rollback installer/plan, and verified post-run restoration. Do **not** require or provision a VM, and do **not** modify a shared machine's installation without authorization.
   - **Without deployment authority:** Stop behavioral execution as `BLOCKED (candidate build not installed; deployment authority not granted)` while preserving the completed packaging verification and unpublished draft.
   - **Explicit local PR spot-check request:** Only if the caller explicitly asks to validate individual PR revisions via local worktree builds instead of the ADO candidate artifact, follow Scenario B Step 2b (`BITS: local build of <Module> @ <sha/branch>, sideloaded`) and clearly label the result as **PR-revision evidence, not candidate-artifact sign-off**.

## Step 3 — Execute Scenario B per PR

Delegate runtime verification to `.github/skills/powertoys-verification/` without duplicating its engine, scripts, or report schema:

- **One folder per PR:** Store each PR's archive at `<archiveDirectory>\<Module>-PR<Number>\` (`report.html`, `details.md`, and structured evidence archive).
- **Derive checks from each PR:** Read `gh pr view` and `gh pr diff` to derive observable claims and directly affected regression risks. Do not impose a fixed assertion quota, do not expand into a full Scenario A module checklist, and do not enforce a minimum `winapp` command count.
- **Record provenance:** Call `Set-PtVerificationPrContext` with the PR metadata, exact candidate build provenance (`buildId`, `version`, `sourceCommit`, installed path/hash), and comparison mode.
- **Video-first visual evidence:** Read [PR visual evidence](../../powertoys-verification/references/guides/visual-evidence.md) and freeze the PR video plan before driving. Changed visual/UX behavior requires video by default (including static UI changes) with assertion-to-time-range links; screenshots supplement video rather than replacing it. Use explicit exemptions only for genuinely non-visual changes or explicit caller exclusions, and record evidence-backed blockers when capture is unavailable.
- **Honest baseline comparison:** Keep the **release semantic comparison baseline** (`previous-release.json`) distinct from the **behavioral BEFORE baseline**:
  - Perform at most one quick best-effort BEFORE check if an older PowerToys build is already installed.
  - If it reproduces BEFORE, capture BEFORE -> AFTER evidence and record `-ComparisonMode BeforeAfter`.
  - If it does not reproduce, is outside the affected range, or the PR is a new feature or dependency update, stop chasing BEFORE immediately and record `-ComparisonMode AfterOnly` with the exact reason. Never bisect, manufacture a baseline, swap releases automatically, or block target checks because BEFORE did not reproduce.
  - Explicit official baseline comparisons require `Resolve-PtBaselineRelease`, `New-PtBaselineInstallationPlan`, and `Invoke-PtBaselineComparison` from [baseline-installation.md](../../powertoys-verification/references/guides/baseline-installation.md) with explicit installation authority.
- **Shared state, failure isolation, and cleanup:**
  - Consult any recovery handoff and follow [session-safety.md](../../powertoys-verification/references/guides/session-safety.md) and [clipboard-guard.md](../../powertoys-verification/references/guides/clipboard-guard.md).
  - Serialize UI-driving PRs so shared PowerToys settings, Runner state, and desktop focus never collide.
  - A failed or blocked check stops only its dependent steps; continue independent checks and subsequent PRs while preserving the original failure evidence.
  - Restore only attributed changes and verify original file/runtime readiness (restarting the executable alone is not restoration).
  - Retain run-local discoveries and adapters in the run archive; do **not** automatically edit module profiles or promote helper scripts during preview verification.

## Step 4 — Validate archive, generate batch index, and report independently

1. **Validate archives:** Run `Test-PtVerificationArchive` on each generated PR archive to confirm manifest coverage, relative paths, and integrity records.
2. **Generate batch index:** Run `Export-PtBatchReport` to write `<archiveDirectory>\index.html` accounting for every selected PR, UI-exempt PRs, any `deferredPrNumbers` queue above `MAX_AUTO`, and any unresolved recovery obligations.
3. **Keep private and shared artifacts separate:** Follow [visual-evidence.md](../../powertoys-verification/references/guides/visual-evidence.md#8-archive-review-and-publish) to keep private canonical evidence separate from any sanitized sharing/review copy, each validated with its own integrity records.
4. **Report five independent dimensions** in the handoff described by [preview-reporting.md](./preview-reporting.md):
   - Packaging & draft validation (`verify-draft-preview-release.ps1`)
   - Product behavior verdicts (`PASS`, `FAIL(product|checklist)`, `BLOCKED(BLK-*)`, `SKIPPED(SKIP-ADMIN|SKIP-POLICY)`)
   - Visual/video coverage (`Produced`, `Exempt`, `Blocked`, `Missing` — missing required video withholds complete sign-off without relabeling an independently established product `PASS` as `FAIL`)
   - Remaining / unverified scope (deferred PRs, UI-exempt PRs, removed PRs, unattributed commits)
   - Restoration & archive integrity (restoration verification, unresolved obligations, `Test-PtVerificationArchive` status)
5. **Publication boundaries:**
   - Never upload `pr-verification/` files as GitHub release assets.
   - Never post PR comments, reviews, or media uploads without separate human approval of the exact content.
   - Never publish the draft release.
