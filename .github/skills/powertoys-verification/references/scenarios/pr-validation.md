# Scenario B — PR validation

**Use when:** you're asked to validate **one or more PRs** by deriving each PR's checklist from its
own description + diff, then driving it. This one scenario covers all the PR shapes:

- a single **open / unmerged** PR ("validate PR #N", "review this fix before merge"),
- a single **merged** PR ("check that #N actually works"),
- a whole **release / hotfix set** of merged PRs ("sign off 0.100.1", "verify the 14 PRs in this draft release").

The *hard, interesting* part — turning a PR into concrete, drivable claims — is identical for all of
them. They differ on only one thing: **what bits you run.**

---

## The bits sub-decision (the only real fork)

Resolve this from the PR and build provenance up front and **echo the answer in the report header**:

> **Is the PR's code already in the build under test?**

| Answer | Bits under test | `BITS:` line |
|---|---|---|
| **Yes** — merged **and** present in the installed / shipped build you're testing | Drive the **installed** bits, **read-only** | `BITS: installed shipped artifact <version> (read-only)` |
| **No / not confirmed** — unmerged/open, **or** merged but not confirmed in the preinstalled build | Fresh worktree; **build runner + Settings + related module(s)** and required dependencies | `BITS: local build of <Module> @ <sha/branch>, sideloaded` |

> **"Merged" is not the deciding word — "in the build under test" is.** A PR that merged into `main`
> but hasn't shipped in the installed build is still the **build + sideload** case (e.g. validating
> a fix ahead of the next release — PR #45242 was exactly this). Only drive the installed bits when
> the code you're validating is genuinely in them.

This is the default local route, not another environment-selection question. Create an isolated
detached worktree (`git worktree add --detach`, avoiding `pt-*` folder names so `makepri.exe` does
not treat `pt` as BCP-47 Portuguese) and build only the affected targets per
[Build Guidelines](../../../../../tools/build/BUILD-GUIDELINES.md).
Do not require or provision a VM. A missing hardware/privilege or unsafe registration condition
blocks only its dependent checks; it does not justify adding a new environment dependency.

Retain the PR identity/state, reviewed head SHA, intended tested revision and any comparison
revision. For the preinstalled route, record its version/path/hash and the source/release evidence
that includes the relevant change; merged status or a version string alone is not inclusion proof.
For local builds, retain the worktree revision/dirty-state evidence, platform/configuration,
build result and actual output identities. Store these in existing input/artifact records, not a
new reporting system.

- **Installed path — the artifact is immutable.** Forbidden: copying source-built files into the
  install or `%LOCALAPPDATA%\...\PowerToys\...`, editing module `settings.json` to bypass a
  Settings-UI step, registering/unregistering COM/MSIX, killing helpers except as a documented user
  action. Allowed: anything a real user does through the shipped UI, read-only probes, screenshots —
  capture pre-state and restore in `finally{}`. If the documented user flow doesn't produce the
  claimed outcome, that's **FAIL** — never "rescue" it by editing install state.
- **Build + sideload path — building unreleased code is the whole point,** so the immutability rule
  does **not** apply to *your* build. It still applies to *unrelated* installed bits you didn't
  build. **Restore the machine to the shipped build when done** (Step 4b).

For an authorized bug comparison, [scripted baseline preparation](../guides/baseline-installation.md)
may install/replace a complete official release before driving and restore the original afterward.
This narrow preparation exception does not permit mid-capture changes, source overlays onto
installed files or bypassing a Settings UI assertion; it does not apply to Scenario A.

> A run that mutates the wrong `BITS` (sideloads when the code is already installed, or drives the
> stale installed binary when validating unreleased code) is **invalid regardless of the verdict.**
> Set `BITS` before the first drive command. Full forbidden/allowed list: `index.md` → bits contract
> and `../guides/pre-flight.md` §Hard rules.

---

## Step 0 — Acquire the PR set (discovery model)

For a **single PR**, `N = 1` — apply the unattended defaults below when requested, then go to Step 1.
For a **release / hotfix**, a full release
can carry ~100 PRs and a hotfix ~10–25; blindly looping 100 is the wrong default. Resolve the set
with the **smallest, most explicit source available**, then apply the size gate.

### Input modes (prefer the most explicit one the caller gave you)

| Mode | Source | How to enumerate |
|---|---|---|
| **1. Explicit set** *(preferred)* | PR numbers, a sign-off doc, or a draft/published release whose notes list the PRs | Parse the PR numbers directly. For a release: `gh api repos/microsoft/PowerToys/releases/<id>` → extract `#NNNNN` from `.body`. |
| **2. Discoverable source** | A milestone, a release tag, or a commit/tag range | `gh pr list --repo microsoft/PowerToys --search "milestone:0.X" --state merged --limit 200 --json number,title,labels,files` · or for a range: `git log <tagA>..<tagB> --oneline` then extract `(#NNNNN)` merge refs. |
| **3. Caller defers entirely** | "verify the latest release" with no list | Resolve to a concrete release/milestone first (mode 1/2). If you cannot, **ask** rather than guess. |

In unattended mode, do not wait for clarification of an unresolved PR set or scope. Record the
missing input and stop that discovery step rather than guessing a release or adding replacement PRs.

### Size gate (the guardrail)

Let `N` = enumerated candidate count, `MAX_AUTO = 25` (hotfix-sized; tune per request).

- **`N ≤ MAX_AUTO`** → proceed: derive + verify each PR (this is the single-PR and hotfix case).
- **`N > MAX_AUTO`** → **STOP. Do not blind-loop.** Present the candidate list grouped by
  module/area with counts, and require the caller to **scope** before deep-verifying: by module, by
  label (e.g. `Needs-Verification`, priority), or an explicit subset. Confirm, then verify the scoped
  set. **Depth beats throughput** — deeply verifying 20 PRs and leaving a clear queue of the rest
  beats 100 shallow "source-verified" reports.

### Select validation by the change, not the label

Identify changes with no relevant interactive surface.
List those as exempt from UI driving, not as verified or exempt from all validation; state which
build, unit, functional or CLI checks apply and what was actually performed. PRs requiring deep
runtime validation still count against the batch-size gate even when their checks do not use UI.

Do not automatically exclude dependency, localization or installer changes: they can affect runtime
loading, rendered text/layout or registration. Use the description, diff and affected behavior to
choose the relevant evidence. UI claims still require the actual user route and its observation.

### Unattended batch procedure

An explicit request such as "validate PRs #A, #B and #C unattended" uses the defaults below.
The caller need not repeat the build, evidence, restoration or publication instructions.
Apply the same procedure to an unattended single-PR request.

**Scope and defaults.** Assess every PR in the confirmed scope sequentially, in the supplied order.
Derive checks from each PR's claims and directly affected regression risks; do not impose an
assertion quota or expand into a full module checklist. Record the tested revision and CI
provenance. Distinguish testing a PR head from validating its integration with the current base:
merge conflicts alone do not prevent head-revision testing. Honor explicit caller CI requirements,
but do not invent additional eligibility gates. Do not substitute other PRs without instruction.

**Preparation and execution.** Prepare each PR revision in an isolated detached worktree using
`git worktree add --detach` and [Build Guidelines](../../../../../tools/build/BUILD-GUIDELINES.md),
and use this skill for deployment, observation and restoration. Make reasonable reversible
decisions within existing permissions without waiting for human input. Record permission denials
and unavailable prerequisites; never bypass them. A failed or blocked check stops only dependent
work. Continue independent checks and subsequent PRs, preserving the original failure evidence
without turning verification into product or harness maintenance.

**Shared state and recovery.** Before mutation, consult any supplied recovery handoff and the latest
relevant batch closeout in the archive location for unresolved resource obligations. Verify the
recorded identities and protect their processes, files and recovery material. Follow
[independent-run safety](../guides/session-safety.md#independent-runs-and-interrupted-work): do not adopt
an earlier run's baseline, interpret missing processes as successful restoration, or attempt
unrelated recovery. Block only a demonstrated dependency: identify the current resource or
process generation, the proposed operation and how it would disturb the unresolved resource.
An old receipt or an absent former process is not by itself a reason to block all Runner
transitions. Historical recovery can remain unresolved while independent current operations
proceed. Follow the [clipboard policy](../guides/clipboard-guard.md#select-the-policy-before-clipboard-access):
use `Disposable` for explicit non-preservation or `ClearOnExit` for an explicit request
to clear the last test copy at run end. Neither starts a preservation keeper. Retiring a
previously preserved original instead requires explicit discard authority and its recorded
disposition, not a silent change to the earlier policy.
Carry unresolved obligations into the new batch's closeout with their source-report
and recovery-record locations and protected resource identities; keep private payloads out of
the handoff. These records inform preflight, not automatic rollback or permission to release resources.

**Results and review.** Use the caller's archive location, or by default a new uniquely named batch
directory beneath the resolved OneDrive `PowerToys\PR-Validation` folder. Preserve one report and
evidence archive per PR (using `Set-PtVerificationPrContext` for PR provenance and
`Set-PtVerificationPresentationVideo` in the post-cleanup `Report` phase so `report.html` features
the single top-banner captioned presentation — combined BEFORE → AFTER when both sides exist —
while keeping unmodified raw captures in the same Visual evidence section as side materials).
Generate the top-level `index.html` via `Export-PtBatchReport` accounting for every requested PR,
with at most one primary captioned video link per PR matching `report.html` 1:1. Separate build outcomes, observed product behavior, coverage limitations and restoration status. Follow
the [canonical/delivery contracts](../guides/visual-evidence.md#8-archive-review-and-publish): keep private
canonical evidence separately from sanitized review material and validate each with its own
integrity records. Prepare local comment drafts only for supported findings or useful validation
results. Publication, including comments, reviews and media uploads, requires separate human
approval of the exact content; unattended validation never implies publication approval.

**Closeout.** Restore attributed machine/product changes and verify the archived evidence.
**Retain created PR worktrees on disk by default** so the reviewer can inspect or re-run the
built binaries without rebuilding; report each retained worktree path and a copy-paste
`git worktree remove` cleanup command in the batch closeout and `index.html`. Delete created
worktrees only when the caller explicitly requests cleanup (and never delete pre-existing
worktrees or any workspace still needed for unresolved recovery). Preserve tested commit
references, build evidence and unique driver sources. If a live workspace must remain for
recovery, preserve an immutable archive copy without moving or deleting that workspace.
Finish with the batch index, concise per-PR outcomes, draft locations, unresolved obligations
and worktrees retained or removed. Report generation and archive integrity are not substitutes
for successful product validation.

---

## Step 1 — Per PR: derive the checklist

For each PR in the (possibly scoped) set:

```powershell
gh pr view  <N> --repo microsoft/PowerToys --json title,body,files,labels,state,mergedAt,headRefOid,baseRefOid,mergeCommit
gh pr diff  <N> --repo microsoft/PowerToys      # read the diff — it tells you what actually changed
```

Derive concrete checks for the PR's observable claims and directly affected regression risks.
There is no fixed item count and no automatic full-module checklist expansion. Identify each
precondition, action, expected outcome and observer; reuse relevant existing tests when they
exercise that boundary. Drive interactive checks with the `SKILL.md` §2 bucket selector and
classify with §3. Identify the affected `.csproj`/`.vcxproj` files and required dependencies for
Step 2b. If the description, diff and relevant source still do not define a verifiable claim,
record **FAIL (cause=checklist)** with the ambiguity rather than inventing the expectation.

You may `grep`/`view` a **read-only** local clone/worktree for source context (XAML AutomationIds,
the `.cs`/`.cpp` the PR touched). On the **installed path** you must not run that code against the
install; on the **build + sideload path**, building it is exactly the point (Step 2b).

### Use existing knowledge, then discover the current UI

Use the module profile and existing tests for entry paths, preservation needs and likely controls,
not as an answer key for a new revision. After recording and preservation are established, inspect
the actual target's scoped UIA tree, supported patterns and state. Reconcile changed controls with
the tested revision's XAML/handlers; distinguish structural readiness from the expected outcome.

A missing old locator is an observation problem to investigate, not an automatic product FAIL.
Record the resolved target and actual action, then independently read back the result. Use pixels
for rendered claims that UIA cannot establish. Retain unexpected findings without silently changing
the frozen checklist or treating unrelated discovery as completed PR coverage.

Missing/stale profile knowledge does not require authoring a complete profile before continuing.
Keep discoveries and run-local adapters with this run's evidence; do not automatically edit the
profile, promote helpers or create permanent regression tests during verification. Those are
separate maintenance tasks requiring explicit scope.

### Evidence for the claimed behavior

Read [PR visual evidence](../guides/visual-evidence.md) before runtime driving. **Video is a
required default deliverable for changed visual/UX behavior**, not a later optional
polish step. Freeze the [video plan](../guides/visual-evidence.md#freeze-the-pr-video-plan)
from the PR description/diff, including all main changes and meaningful variants.
Do not silently narrow the presentation to the most recently discussed feature.

Exercise the claimed user action and independently observe its outcome; source inspection,
command success and extra discovery calls do not substitute for that evidence. Use the existing
recorder for UI actions, native/CLI probes and observations. There is no minimum winapp-command
count: four discovery calls do not prove a behavior, and a valid composed helper need not be split
into artificial steps.

Record real navigation/actions/results for visual/UX flows, including static UI changes.
Screenshots supplement the video; they do not satisfy the new Scenario B video gate alone.
Declare a specific exemption for genuinely nonvisual work or an explicit caller exclusion.
If capture is unsafe/unavailable, record its evidence-backed blocker instead of an exemption.
Keep video coverage separate from product verdicts and continue independent checks/reporting.
The [reporting contract](../guides/reporting-format.md) retains the underlying Normal-evidence rules
and adds the new-run video gate without rewriting old archives.
Readback proves the requested property; pixels prove rendered content, not input delivery or
persistence. A UI path left unexecuted is not validated merely because its source was reviewed.
Group related assertions into a few understandable flows; map each assertion to the relevant
registered video time ranges. Ten or more assertions do not require ten videos. One assertion
can reference both before and after ranges, and one range can support multiple independently
reviewed assertions.
Check capture readiness before the meaningful actions and record during verification;
do not finish cleanup and then discover that another live session is needed for a movie.
Unchanged supporting steps must not displace a changed PR feature from a limited-duration clip.

---

## Step 2 — Get the bits under test

Follow **2a or 2b** per the bits sub-decision above.

### 2a — Installed path (code already in the build under test)

Nothing to deploy: the shipped runner/modules are already installed. Confirm the module is present
(`../guides/pre-flight.md`), then drive the **installed** bits read-only. This is the path for a merged PR
that has shipped, and for a release/hotfix sign-off where you're validating the released artifact.

### 2b — Build + sideload path (code not in the build under test)

Fetch the exact PR head or merge revision and create an isolated detached worktree (`git worktree
add --detach <path> <rev>`, avoiding `pt-*` folder names because `makepri.exe` interprets `pt` as
BCP-47 Portuguese). Match the worktree's `global.json` .NET SDK and build only the required
Runner, Settings, module, and test projects in `Debug | x64` (or target architecture) following
[Build Guidelines](../../../../../tools/build/BUILD-GUIDELINES.md) (`tools/build/build.ps1` or
`MSBuild.exe` with `packages.config` restore when native C++ dependencies are referenced).

Record the worktree revision, build commands/logs, and actual output binary paths/hashes in the
existing recorder (`Set-PtVerificationPrContext -BuildProvenance ...`).
Keep preparation evidence separate from runtime observations: a successful build is not a
behavioral PASS. If required outputs remain unavailable, block only dependent checks with the
concrete build/environment reason and continue independent verification.

The verifier retains responsibility for the selected `BITS`, preservation constraints and the
deployment/restoration boundary below. Preparation does not authorize changing registrations,
closing installed instances or launching the target.

**Deploy only through a declared, restorable instance transition:**

- **Unpackaged module:** identify the current Runner and affected companions, preserve their original
  paths/session/token and state, and close them through their normal user-facing lifecycle. Launch
  only the explicitly selected build-output instance, then identify the actual target module/host.
  Do not force-kill name-matched processes, select the first PID, or reuse an installed singleton
  as proof that the built module ran. `Restart-PtRunner` preserves the original executable path;
  it is not an installed-to-build switch API. A build switch needs its own declared launch/restore
  actions and observations; without those, stop before closing the original instance.
- **Packaged module:** do not remove the shipped package or change Developer Mode as generic setup.
  Registration/replacement requires a separately authorized fixture, exact package identity,
  retained reinstall material and a verified data/registration rollback. A manifest path may not
  survive uninstall. If this preparation is unavailable, block that deployment rather than assume
  that re-registering the former path will recover the installed app and its data.
- **Shell extension/shared host:** a build-output Runner does not select the DLL already registered
  or loaded by Explorer or another host. Establish the exact registration/loading and restoration
  boundary on this machine before changing it, then identify the component that actually handled
  the action. If that cannot be done safely, retain the build evidence and block only the dependent
  live checks; do not create a VM or infer that the installed handler exercised the PR.

Missing unrelated module dialogs can occur with a partial build. Record and identify each dialog
and its origin before any explicitly scoped dismissal. Missing target dependencies/resources are
not expected success, and neither blind dialog-closing nor a full-solution build is a default remedy.
Never overlay a partial build onto the installed layout.

**Prove it's your bits** before driving: correlate the actual Runner, Settings, module/provider
or loaded DLL/package used by the claim with the recorded outputs. Use exact paths and available
hashes/package identities, process generation and readiness; a development version string or the
Runner path alone is insufficient. Report an identity limitation instead of crediting a possibly
installed singleton/handler as the PR build.

### Baseline comparison is not an execution gate

For a bug fix or visual change to an existing surface, do one quick best-effort check against the
**already-installed** PowerToys build when it predates the PR:

1. **If the installed build reproduces BEFORE:** capture a **BEFORE → AFTER** comparison video
   and record `-ComparisonMode BeforeAfter` via `Set-PtVerificationPrContext`.
2. **If the installed build does not reproduce, is outside the bug's affected version range, or the
   PR is a new feature / dependency upgrade:** **stop chasing BEFORE immediately.** Do not bisect,
   manufacture a baseline, or swap releases by default. Record a clean **AFTER** video, state the
   exact reason honestly, and pass `-ComparisonMode AfterOnly` (never fail the PR or withhold
   sign-off because BEFORE was not reproduced).
3. **Explicit release-baseline request (opt-in):** Only when the caller explicitly asks to compare
   against a specific official release absent from the machine, use `Resolve-PtBaselineRelease`,
   `New-PtBaselineInstallationPlan` and `Invoke-PtBaselineComparison` from the
   [baseline lifecycle](../guides/baseline-installation.md) with explicit installation authority. Never
   revert the user's checkout to manufacture a baseline.
4. **Two-phase release-pair batch mode (BEFORE → single upgrade → AFTER):** When verifying a
   multi-PR release/preview delta between two fixed releases—an official published baseline and a
   newer target release (such as a Dev preview candidate handed off by `release-note-generation`)—avoid
   repeating uninstall/reinstall per PR. With explicit installation authority (`-AllowInstall`), use
   `Resolve-PtBaselineRelease`, `Resolve-PtLocalReleaseInstaller` (for a pre-downloaded, Microsoft-signed,
   SHA-256-pinned candidate installer), `New-PtReleaseComparisonPlan` and `Invoke-PtReleaseComparison`
   from the [baseline lifecycle](../guides/baseline-installation.md):
   - **Triage and dry-probe up front:** Partition the PR batch into PRs needing BEFORE contrast
     (bug fixes and changes to existing visual/UX surfaces) vs. `AfterOnly` PRs (brand-new features,
     non-visual changes, or PRs that do not reproduce on the shared baseline). Before starting
     `Invoke-PtReleaseComparison`, run a brief read-only selector/precondition check on the
     currently installed build (for example confirming module enablement prerequisites and exact
     UIA AutomationIds/ControlTypes) so selector mistakes do not trigger extra downgrade/upgrade
     cycles.
   - **Phase 1 (Baseline BEFORE):** If the host is not currently running the baseline release, the
     helper quiesces PowerToys, caches rollback material, checks `UnsetAdvancedPasteAPIKeyCA`
     PasswordVault safety, uninstalls the current version and installs the baseline (0 installs when
     the host is already on the baseline). Capture eligible BEFORE clips and observations into a
     run-local staging directory with baseline `BITS` identity; restore per-PR state after each capture.
   - **Single mid-run upgrade (`Baseline → Target`):** Transition once from baseline to the target
     release (in-place forward upgrade when `Target.Version > Baseline.Version`, or clean
     uninstall+install otherwise) and independently verify the running target Runner identity.
   - **Phase 2 (Target AFTER + combine):** Execute each PR's Scenario B verification read-only
     against the target (`BITS: installed shipped artifact <target version> (read-only)`), importing
     its staged Phase 1 BEFORE clip where reproduced (`-ComparisonMode BeforeAfter`, assembling a
     single labeled BEFORE → AFTER presentation video via `New-PtVideoSegment` +
     `Join-PtVideoPresentation` and registering it via `Set-PtVerificationPresentationVideo` in the
     post-cleanup `Report` phase so `report.html` and batch `index.html` link that exact captioned
     video 1:1 while keeping raw BEFORE/AFTER clips as side materials) or recording
     `-ComparisonMode AfterOnly` honestly when Phase 1 did not apply or did not reproduce. Export
     one consolidated `index.html` via `Export-PtBatchReport`.
   - **Post-run disposition:** Restore the original installation (`PostRunAction = 'RestoreOriginal'`,
     default — skipping redundant reinstall when `Original` already matches `Target`) or retain the
     newly verified target (`PostRunAction = 'KeepTarget'`), always restoring and independently
     verifying preserved user state.

Keep baseline revision, conditions and observations distinct from target evidence. This does not
waive cleanup/readiness after a baseline attempt.

Judge target checks from their actual evidence and state the comparison limitation in the report.
Do not claim a demonstrated before/after fix without that contrast; if a target check itself needs
an unavailable trigger, leave that condition unverified while continuing independent checks.

---

## Step 3 — Drive + classify

Same engine as everything else: per item pick the `SKILL.md` §2 bucket, drive, classify with
`SKILL.md` §3. The claim-specific evidence requirements in Step 1 apply.

## Step 4 — Artifacts, report, restore

**Artifacts + report.** One folder per PR: `{Module}-PR{Number}/` (e.g. `CmdPal-PR48689/`,
`AdvancedPaste-PR45242/`). Use the existing recorder/exporter and
[reporting format](../guides/reporting-format.md): readable `report.html`, exhaustive `details.md` and the
structured evidence archive. Record actual UI, CLI and probe commands in the shared command column;
do not reconstruct a separate `winapp invoke` column or invent extra UI calls.
The header carries the `BITS:` line (incl. the sha/branch + proof-of-your-bits path on the
build path) and, on 2b, a build summary identifying the project, platform/configuration, result
and inspected outputs. Archive through the shared final wrap-up rather than overwriting an older PR run.
Use the [shared template invocation](../guides/recording-workflow.md#1-prepare) with `-Scenario B` and `-VideoPlan`
with PR-derived items, not the module's full Scenario A inventory. Include baseline non-reproduction
as a scoped limitation, not a blanket hold on unrelated target results or on producing the report.
Include the video coverage table: **Produced / Exempt / Blocked / Missing**, with assertion
IDs, time-range links or explicit reasons. Unproduced required video withholds complete
signoff but does not relabel an independently established product result as FAIL.

**Scenario B closeout & signoff rules (avoid accidental `WITHHELD` / `BLOCKED`):**

1. **Every `Normal` attempt needs a recorded step:** Wrap actions/probes inside at least one
   `Invoke-PtVerificationStep` on every `Normal` attempt (including `Preflight`, `Cleanup`, and
   non-UI checks); attempts without a recorded step mark items `BLOCKED (BLK-INCOMPLETE)`.
2. **Keep `Cleanup` to one `Normal` attempt:** Only the **latest** `Normal Cleanup` attempt is
   checked for `Add-PtVerificationRestoration`. Register the restoration receipt,
   `Set-PtVerificationPresentationVideo`, and `Set-PtVerificationPrContext` in that same `Cleanup`
   attempt rather than opening a second `Normal Cleanup` attempt afterward.
3. **Video `MediaRanges`:** When `-MediaRanges` is omitted on a Scenario B observation/assertion
   whose `-Evidence` contains a registered `Video` artifact, the recorder automatically defaults to
   the full clip (`0..duration`) so `VideoCoverage` resolves to `Produced`; pass explicit
   `-MediaRanges` when mapping sub-intervals of a shared multi-assertion clip.
4. **Statistics & final seal:** Register `Add-PtAgentExecutionStatistics` inside a
   `-Context Diagnostic -Kind Diagnostic` attempt (with a recorded step). `Complete-PtVerificationRun`
   already writes and seals `report.html`, `details.md`, `results.json`, and `artifact-manifest.json`
   — do not call `Export-PtVerificationReport -Final` afterward.

**Roll-up** (multi-PR sets): top-level summary table — PR · Module · verdict · one-line evidence —
plus the `exempt` list and (if `N > MAX_AUTO`) the un-scoped **queue** of PRs not yet verified.
Include a §G retrospective (run friction). For unattended runs, use the archive layout, review
defaults and closeout in the [batch procedure](#unattended-batch-procedure).

**Restore (Step 4b / build path and scripted baseline replacement).** Normally close the exact owned build instances and wait for
their writers/providers to finish. Restore only attributed changes against the original baseline,
including any authorized registration/package changes. If an installed instance was originally
running, restore it using its captured launch target, session/token and declared logical UI state;
do not guess a per-user install path or start a previously absent Runner as cleanup.

Verify the original selected files, relevant cached/runtime state, owned-instance absence and
original installation readiness. Restarting the installed executable alone is not restoration.
Keep replacement process identities and unresolved state explicit in the report. The shared
same-installation restart/Settings adapters must not be used to claim a cross-build transition
they do not support.
Keep scripted installation recovery separate from baseline reproduction and target verdicts.
An unresolved unsafe switch blocks only dependent mutations, never generation of the report.

---

## Worked references

These are historical execution examples, not current deployment or recovery recipes.

- **Single unmerged/unreleased PR, build + sideload:** PR #45242 (Advanced Paste "Show AI paste
  section") — derived 3 claims from the diff, built only the AdvancedPaste project, sideloaded the
  dev `v0.0.1` runner (dismissed the partial-build dialogs), drove Settings + the AP window + a GPO
  gate, then restored the shipped build. 3/3 PASS.
- **Release/hotfix set, installed bits:** the 0.100.1 14-PR sign-off (8 PASS / 6 BLOCKED) — derived
  each PR's checklist from its release-notes line + diff, drove the installed bits, and blocked the
  hardware/visual-only items (DDC/CI, dual-GPU, audio, capture-excluded overlays) with named reasons.
