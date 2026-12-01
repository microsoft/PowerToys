# Diagnose before repairing

## 1. Build an evidence ledger

For both runs record the build number/ID, definition, branch, 40-character source SHA, attempts,
parameters and actual matrix selection. Record Release artifact identity and provenance of both
product and tests. Record the install route and signing mode; OS build, architecture, image
revision, test account/session, DPI, agent/shard and suite order; and the observed versions of
winappcli, Windows App SDK, .NET, WebView2, code analysis/agent tooling and other dependencies that
can affect the boundary. Record unknowns instead of copying values from YAML defaults. Retain
evidence outside the checkout and never include credentials or internal evidence in public text.

Use the [pipeline CI evidence playbook](../../ui-tests-pipeline-ci/references/agentic-loop.md)
for build/timeline, logs, artifacts and paged Azure Test result and attachment queries, with that
skill's preflight for authenticated work. Public build and timeline data may be read without
credentials. An inaccessible result or missing attachment is an evidence blocker; don't improvise
an alternate authenticated transport around a failed access preflight.

For the public definition, run the preflight from an up-to-date `main` tooling checkout, with a
test-bearing candidate build ID and a current suite stem (example values below):

```powershell
pwsh -NoLogo -NoProfile -File .github\skills\ui-tests-pipeline-ci\scripts\Test-AzureDevOpsSetup.ps1 `
  -Organization shine-oss -Project PowerToys -PipelineName 'UI Test Automation' `
  -ProbeBuildId 394998 -ProbeModule 'CropAndLock.UITests'
```

- Confirm product build, package publish, deployment, test discovery, runner startup, execution,
  and result/attachment publication in order. Record the first controlling failure and latest
  attempts per platform. Preserve earlier failures and retry effects; a failed retry can have a
  different cause, such as a duplicate artifact.
- Match test evidence by **OS/architecture + suite + fully qualified, data-qualified case**, not
  shard/job ID or raw totals. Track missing, skipped, newly selected, renamed, and never-executed
  suites separately. A test failure and an attachment publication failure can coexist.
- Inspect a representative TRX/result, log, screenshot, and recording per root-cause group before
  proposing a test edit. Check other suites and shared boundaries (Runner, Settings IPC, desktop
  focus, Explorer/Shell, signing, input and fixtures) even if the module's own files did not change.

## 2. Establish the control

Prefer the closest prior successful full weekly `main` run with equivalent inventory, image,
deployment, dependencies and sharding. Confirm it is an ancestor (`git merge-base --is-ancestor
<good> <candidate>` from a checkout containing both SHAs) before treating the range as a regression
window. A green run off `main`, or a run with a different image, package, suite set, mode, or shard
count is historical evidence only. If needed, rebuild the known-good revision with the candidate's
deployment and tooling on a clean comparable VM. Record payload hashes and restart from the same
clean checkpoint per comparison. Never replace a missing reference with the current installed app.

## 3. Vary one axis at a time

| What the failure follows | Evidence needed | Action |
| --- | --- | --- |
| Product revision | The same test/harness and dependency/image pass on the good product and fail on candidate; an independent check shows that the intended behavior is broken. | Report a product regression. Narrow the candidate range including shared modules and dependencies, not just the test's module. Don't alter tests to accommodate it. |
| Test/harness revision | The product still does the right thing, demonstrated independently. With the same valid product/environment, the failure follows the test/harness or a reproducible test-owned race/state leak. | Fix the selector, wait, fixture, or lifecycle while preserving observable behavior, assertions, and thresholds. |
| Dependency, image, or CI infrastructure | With the same product and tests, failure follows one SDK/tool/runtime/image/deployment change or a failed prerequisite (download, signing, desktop, publish). Record exact versions or the failed task; fixed-source or image A/B where possible. | Report against the responsible dependency or pipeline. Don't mask the failure in the test. |
| Neither axis isolated | No matched control, conflicting evidence, unexplained retries, missing coverage, or incompatible payloads. | Report indeterminate/blocked and name the next discriminating experiment. |

When revisions contain both test and product changes, run good-test/good-product and
candidate-test/candidate-product first. Where ABI and packaging permit, cross-pair the test and
product revisions while holding tooling and image constant. If that pairing isn't supported,
reproduce the behavior independently or bisect matched full payloads; do not hand-mix binaries
and infer a product defect from a deployment error. Run a focused reproduction first, then the
whole suite in the original order when failure may come from contamination by an earlier suite.
Repeat noisy A/B cells enough to reproduce the signature; one clean retry does not prove a fix.

## 4. Validate and hand off

For a proven test fix, use the [migration patterns](../../ui-tests-migration/references/ci-stability.md)
and complete the [local VM matrix](../../ui-tests-local-vm/SKILL.md), including full default and
constrained runs on the applicable platforms. Run the existing [scoped CI handoff](../../ui-tests-pipeline-ci/SKILL.md)
on the tested feature revision with its preflight and three-run limit. Reuse artifacts only when
that workflow says the source and build provenance allows it. Open a test-only draft PR after
terminal validation. Leave the visible PR description to the human contributor. If the local
matrix or CI preflight is blocked, report the exact blocker instead of publishing an unvalidated
fix. If a fix touches shared harness code, include representative affected suites spanning that
dependency; don't stop after the original symptom passes.

Conclude with a coverage table and one row per incident: affected test identity/platform,
first failed boundary and evidence link, attribution and confidence, control/candidate build
and payload identities, reproduction, and action/blocker. Distinguish the original `main` run
from the repaired feature revision and track each unresolved group separately.

## Worked example: 394769 versus 394998

[394769](https://dev.azure.com/shine-oss/PowerToys/_build/results?buildId=394769) succeeded on
`gleb/ui-tests/naming-and-docs` (`30c31420696aa2068e69c2a4f1da9af4126dfa5e`) with `buildNowSlim`,
an explicit suite list and three shards per platform. [394998](https://dev.azure.com/shine-oss/PowerToys/_build/results?buildId=394998)
failed on `main` (`b0ac6c86ce7c6680deac8aac2177f421921efa09`) with `buildNow`, implicit suite selection
and four shards. Both were manually queued. They aren't a matched revision pair.

- ARM64 skipped test execution after the product build stage failed. A timeline failure reported
  an existing `build-arm64-Release` artifact during publication. Read the corresponding
  attempt's build/publish logs before further attribution; this is not an ARM64 suite failure.
- PowerAccent on Win10 and Win11 lost foreground to an elevated CodeQL extractor (logs `317` and
  `389`). This points to desktop interference before the product assertion, not a basis for a
  PowerAccent selector/timeout change.
- A Win11 Mouse Without Borders job failed in the Sandbox experiment phase (log `369`); inspect
  its phase artifacts separately. Missing screenshot attachments in result publishing are another
  evidence problem, not, by themselves, evidence of a behavior regression.

Re-run comparably or narrow each group independently instead of treating every red job as the
same product bug.
