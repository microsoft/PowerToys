# Scenario router

Choose the source of the checks and declare `BITS` in the report header **before driving**.
Both routes use the [recording workflow](../guides/recording-workflow.md).

| Request | Route |
|---|---|
| Verify one module against a supplied checklist, e.g. "sign off Color Picker" | [A — Module checklist](#module-checklist) |
| Validate an open or merged PR, release, hotfix or milestone | [B — PR validation](pr-validation.md); derive claims from each PR's description and diff, one report folder per PR |

## Module checklist

**Scenario A: one module per run.** Use the installed build, never a sideload or replacement.

```
BITS: installed shipped artifact <version> (read-only)
```

1. Find `../release-checklist/<module>.md` in the [checklist index](../release-checklist/index.md).
   Record the Markdown as an input and the total scenario count in the report.
2. Load `Import-PtAssertionInventory -ChecklistPath $checklistPath` and pass `Items` unchanged.
   The loader reads `[ADMIN: NO]` or `[ADMIN: YES]`, optional clarity (default `CLEAR`),
   and inline `- **<id>**: <expectation>` bullets indented by two spaces. Without bullets
   it creates `<Id>.behavior`.
3. Use `../modules/<module>.md` if present. Otherwise use the [shared techniques](../../SKILL.md)
   and runtime discovery. Keep findings in the archive; authoring requires a separate request.
4. Run the full checklist unless explicitly scoped. Record each required assertion
   and input independently, even when sharing setup.
   In a non-elevated session skip admin-only cases with `SKIP-ADMIN` and continue.
   For an explicitly scoped run, mark excluded coverage `SKIP-POLICY`; do not claim full sign-off.

## PR validation

**Scenario B:** Is the PR's code already in the build under test?

```
BITS: installed shipped artifact <version> (read-only)          # yes — merged AND shipped in the build
BITS: local build of <Module> @ <sha/branch>, sideloaded        # no  — unmerged, or merged-but-unreleased
```

> **"Merged" is not the deciding word — "in the build under test" is.** A PR merged into `main` but
> not yet in the installed build is still the **build + sideload** case (e.g. #45242).

For PR verification, select this route from the observed PR/build provenance, without asking the
user to choose again: merged with confirmed inclusion uses the preinstalled artifact; otherwise
create a fresh worktree and build runner, Settings, the related module(s) and required dependencies.
Use the existing local build scripts on the current machine. Do not add a VM requirement or
provision a VM as a fallback. Deployment/state-preservation boundaries still apply.

## Installation boundaries

- **Installed / read-only (A, and B when the code is already shipped)** — the artifact is immutable.
  Forbidden: copying source-built files into the install or `%LOCALAPPDATA%\...\PowerToys\...`,
  pre-seeding caches the app/installer owns, editing module `settings.json` to bypass a Settings-UI
  step, registering/unregistering COM/MSIX, killing helper processes except as a documented user
  action. Allowed: anything a real user does through the shipped UI (toggles, hotkeys, set-value into
  Settings fields), read-only probes, screenshots — always capture pre-state and restore in
  `finally{}`. If the documented user flow does not produce the claimed outcome, that is **FAIL** —
  do not "rescue" it by editing install state.
- **Build + sideload (B when the code isn't in the build)** — testing unreleased code is the point,
  so the immutability rule does **not** apply to *your* build. It still applies to *unrelated*
  installed bits you didn't build. Restore the machine to the shipped build when done (see
  `pr-validation.md` Step 4b).

**Scenario B preparation exception:** an authorized bug-comparison baseline—or a two-phase
baseline-to-target release comparison (`Original -> Baseline -> Target`)—may be installed,
upgraded, or replaced through the [scripted baseline lifecycle](../guides/baseline-installation.md),
with verified rollback material and private state preservation. This is not an exception during
capture: each selected installed artifact remains immutable during its capture phase, and no
source-built file overlay, Settings-binding bypass or Scenario A installation is authorized by it.

> A run that mutates the wrong `BITS` (sideloads when the code is already installed, or drives the
> stale installed binary when validating unreleased code) is **invalid regardless of the verdict.**
> Set `BITS` before the first drive command.

---

## Verdict vocabulary (one taxonomy, two label sets)

The shared engine in `SKILL.md` Step 3 uses **PASS / FAIL(product|checklist) / BLOCKED(reason) / SKIPPED(SKIP-ADMIN|SKIP-POLICY)**.
Older PR-validation reports sometimes use **PASS / FAIL / Don't-know-what-to-test / Incapable**. They
map 1:1 — use the `SKILL.md` set and treat the legacy labels as aliases:

| Engine (`SKILL.md` §3) | Legacy alias | Meaning |
|---|---|---|
| PASS | PASS | Drove the behavior; matches the claim. |
| FAIL (cause=product) | FAIL | Shipped/built behavior contradicts the claim → file a bug. |
| FAIL (cause=checklist) | Don't know what to test | The item/spec is too vague or stale to judge → fix the checklist, quote the ambiguity. |
| BLOCKED (`BLK-*`) | Incapable of Testing | Couldn't run the check after ≥2 entry-paths due to a named obstacle. Continue eligible checks. |
| SKIPPED (`SKIP-ADMIN`, `SKIP-POLICY`) | — | Intentionally not run by policy (e.g. `[ADMIN: YES]` auto-skipped in a non-elevated session per `../guides/pre-flight.md`). Distinct from `BLOCKED`; still withholds full sign-off. |

Whichever label set the caller asks for, keep the **evidence rules identical**: no "source verified /
live deferred / pre-existing / probably / unlikely" weasel-words to justify a PASS — those flip the
verdict to FAIL or BLOCKED-with-a-named-environmental-reason.

Failure to reproduce a bug on a baseline is a limitation of the causal comparison, not a gate
on subsequent PR-target verification. Continue safe target checks and report what they actually
establish; do not turn an untriggered condition into a PASS or claim a demonstrated fix.
