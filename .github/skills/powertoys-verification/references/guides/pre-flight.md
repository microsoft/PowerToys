# Pre-flight checks, bootstrap, and state hygiene

Use this checklist to decide which checks can run, what to preserve before driving the product,
and what evidence to collect before signoff. See the [playbook](../../SKILL.md) for the full run
and [environment setup](environment-setup.md) for one-time machine preparation.

## Tool preparation before the run

Require **PowerShell 7.2+** (`pwsh` — enforced by `templates/verification-run.ps1` and helper
scripts). Follow [winapp toolchain policy](winapp-toolchain.md): use the latest official stable CLI
by default, honor an explicit version pin, preserve the actual installation channel, and
verify the selected executable from a fresh shell after an update. Read release-tag-matched
upstream docs and the current command help/schema before deciding a capability is missing.
Retain the release, executable/package identity and documentation snapshots as inputs.
Do not update during execution/resume, silently bypass setup failures, or change PowerToys
bits as part of updating this automation dependency.

## Pre-flight checks (do these first)

1. **Admin check — skip admin-required coverage by default when not elevated.** Run `Test-PtAdmin` and record the result. If it returns `False`, skip `[ADMIN: YES]` items and continue all `[ADMIN: NO]` items. Do not abort the module, request additional authorization to skip, or attempt elevation just to run those checks.

   Retain every item in the inventory. Record each skipped `[ADMIN: YES]` item via `Add-PtVerificationDispositions` as `SKIPPED` with category `SKIP-ADMIN` (`requires elevation; current session is not elevated`) and the `Test-PtAdmin=False` evidence. Do not claim full sign-off with skipped coverage. This known prerequisite skip does not require trying privileged entry-paths.

2. **Target runtime matches the declared BITS.** Identify the intended current-session Runner/host
   by actual path, process generation and integrity. `Test-PtRunnerAdmin` is an elevation probe,
   not proof of the artifact under test. On the installed path, locate the actual installation;
   on the local-build path, verify the selected build output and do not start an installed copy
   as a fallback. If the target is absent, record it and perform any authorized launch later as
   explicit setup, after preservation. The template's `Preflight` callback remains read-only.

   For an installed-module check that needs Runner, starting a stopped Runner through its normal
   non-elevated Windows shortcut is expected setup unless there is a concrete conflict.
   Record the initial state, preserve affected resources before launch, and verify in cleanup
   that Runner is stopped again. If it was already running, leave it running.
   Check `pt-session-diagnose.ps1`'s **PowerToys process isolation** output for any orphaned or
   out-of-install `PowerToys*.exe` processes (e.g., an old local Debug build) competing on
   `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` before capturing baselines or mutating state.

3. **Target module is available and ready.** Check the appropriate executable/DLL/package and its
   actual host against BITS. Existing settings are read-only configuration evidence, not proof of
   installation, loading or readiness. A new module PR may have no prior settings; preserve that
   absence instead of fabricating configuration to pass this check. On a build path, inspect
   build/registration side effects before invoking build targets, not only before launching UI.

4. **Check the input desktop, displays, and DPI scaling separately from elevation.** Run
   [`pt-session-diagnose.ps1`](../../scripts/pt-session-diagnose.ps1) as a recorded preflight step,
   not as a helper import. It reports the shell and Explorer sessions, foreground HWND,
   Shell COM availability, active TSF/IME profile, and each display's `DeviceName` (`\\.\DISPLAY<N>`),
   physical resolution, and DPI scale %. An elevated token or an RDP session marked *Active*
   does not prove that input can reach the target.

   If the foreground HWND is zero, use [`Test-PtInteractiveDesktop`](../../scripts/pt-explorer.ps1)
   for a bounded recheck. If there is still no foreground, do not inject input; record `BLK-ENV`
   for affected checks and cite [environment setup](environment-setup.md). A Shell COM failure
   blocks routes that need Explorer automation, not all verification. Continue independent
   UIA, CLI, named-event or file checks where their own prerequisites hold.

   Use the reported display count to determine multi-monitor eligibility (`BLK-HARDWARE` on
   1-display hosts) and the live `\\.\DISPLAY<N>` number for monitor-indexed JSON files
   (e.g., Workspaces `monitor-configuration` and FancyZones `applied-layouts.json`). Because
   `winapp` / UIA returns **physical pixels** while default `pwsh.exe` threads are DPI-unaware,
   always use `[PtDesktop]::SetCursorPos` (`scripts/pt-desktop.ps1`) or wrap custom P/Invoke
   mouse/window-rect calls in `SetThreadDpiAwarenessContext((IntPtr)(-4))` (`PER_MONITOR_AWARE_V2`)
   so coordinates match 1:1 at any display scale (`100%`, `125%`, `150%`, `200%`, or mixed-DPI).

5. **Discipline: try AT LEAST 2 distinct entry-paths before marking a drivable item BLOCKED.** The default missing-elevation skips in check 1 are exempt; do not attempt privileged operations to satisfy this rule. For Peek/FZ/Workspaces/Image Resizer/PowerRename/File Locksmith specifically, the obvious entry-path is the global hotkey but Shell.Application COM driving Explorer also works — see per-module profiles under `references/modules/`. Marking BLOCKED after trying only the CLI launch (a common trap) hides easily-PASS-able items in an interactive session.

6. **Match each required child to an observer before mutation.** Identify UIA, pixels, time-series/video,
   speech, process or persistence evidence as appropriate. Record an unavailable observer as a specific
   coverage limitation; do not spend repeated static captures trying to prove animation, first-frame
   flashes or complete speech. Immediately check the first capture for occlusion and missing landmarks.

7. **Verify rollback capability, not just backup existence.** Identify every affected resource, ownership,
   integrity level, restore operation and comparison. On a shared non-admin desktop, do not use Show
   Desktop or equivalent broad mutations if any affected user/elevated window cannot safely be restored.
   Block that variant or use an already authorized disposable environment; never close user windows
   or expand privileges to simplify fixtures. Capture page/tab/IME state when it will be changed.

## One run, bounded work, incremental review

- Keep one assessment run; use local reopen/correction for observer mistakes rather than creating a
  replacement full run. Preserve valid failures and all original evidence.
- Review 3-5 related items at a time, before broad state changes. Record raw data first, inspect
  capture quality and exact saved values (including every shortcut modifier), then commit judgments.
  Use `Get-PtVerificationReview`, not repeated full evidence validation, to locate pending reviews.
- Lint every new or edited run-local driver `.ps1` with
  `pwsh -NoProfile -Command ". '$skill\scripts\pt-driver-lint.ps1'; Test-PtDriverScript -Path '<driver.ps1>' -ThrowOnError"`
  before launching it against live PowerToys UI (~0.3s, catches syntax errors, unknown `*-Pt*`
  commands, and invalid `-ParamName` typos before mutating desktop state).
- Use `Invoke-PtVerificationCase` / `Invoke-PtVerificationStep` with `try { ... } finally { ... }`
  for recorded execution and cleanup. Do not use failure counters or an unrelated recording error
  to mark other cases unavailable; no automatic retry is added. Keep per-call timeouts,
  target/input guards, and explicit restoration. For interrupted execution, inspect and recover
  affected resources ([session safety](session-safety.md#independent-runs-and-interrupted-work))
  before requesting a new invocation; do not replay the old gesture.
- If a shared host disappears, stop dependent driving. Diagnose the originating transition once;
  recover explicitly as Diagnostic. Start later independent Normal cases only after
  readiness is demonstrated. If recovery fails, reference the same obstacle instead of repeated waits.

## Bootstrap

Use PowerShell 7. Prepare the explicit item/subassertion inventory and actual source-input
list from [recording-workflow.md](recording-workflow.md) before any UI discovery.
Use the [run template](../../templates/verification-run.ps1) and its
[shared invocation](recording-workflow.md#1-prepare). In `-Preflight`,
run the session diagnostic and record `Test-PtAdmin` and `Test-PtRunnerAdmin`. Put launches,
navigation and other mutations in `-Cases`, after capturing their baselines. Where manual
bootstrap is supported, use [Step 1 of the playbook](../../SKILL.md#step-1--bootstrap).

## State hygiene (CRITICAL — always restore)

For Color Picker, Command Palette, File Explorer Add-ons, Light Switch, Mouse Utilities, Mouse Without Borders, Window Hopper, Workspaces, Shortcut Guide, Environment Variables and Quick Accent, use the [shared session contract](session-safety.md):
capture borrowed Settings state before navigation, register actual owned creations,
declare cleanup dependencies and verify restoration against this run's original snapshots. The thin template
enables this layer; direct drivers must open it explicitly. Never close a pre-existing
Editor/Settings/Welcome window merely to obtain a cleaner fixture. Unsupported IME,
draft or unexposed UI state remains an explicit preservation limitation.
On cleanup failure, name the unresolved resources and preserve their original baselines.
Resolve them before subsequent dependent work; the next module runs its own preflight.

Wrap settings and registry mutations in `try`/`finally` using the
[paired snapshot helpers](helper-workflow.md#pair-snapshots-with-restoration-before-changing-state).
Prepare and persist capture/restore pairs before mutation, including original absence. Native
window placement is not a backup of application page/tab/IME state. The scenario's UI-only
mutation contract still applies; do not overwrite unrelated state.

For an existing file, pass the known test-written state to `Restore-PtFileSnapshot -ExpectedState`
and record the comparison as restoration evidence. Use [owned directory rollback](directory-snapshots.md)
for an originally absent file; do not pre-create it to satisfy an existing-file API.
Never infer a known post-state from a fresh snapshot of unexplained concurrent changes.

Close only tracked test-owned windows/tabs, not shared host processes. Restore only the specific
files/registry values the case owned; never remove whole policy trees as a cleanup shortcut.

## Final wrap-up (after incremental item review)

1. **Run state-hygiene cleanup** in a Normal Cleanup recording context for everything not restored
   per-item. Register the baseline comparisons as Restoration evidence; a successful command is
   not proof of restored state. Record every required subassertion, including NOT-OBSERVED parts
   of failed items, and complete the inventory without promoting diagnostic recovery to PASS.
2. **Extract execution statistics before final sealing.** After execution and cleanup
   operations settle, pin the Task 1 session-log cutoff. The same agent reads that bounded
   history to produce `statistics.json`: group direct agent requests by tool type, and use
   outer case steps for attempts, driver duration, span and errors. Do not count nested
   helper calls or loop iterations. The fixed exporter displays these tables in `report.html`.
   Exclude Task 2
   statistics/report work, retain case attribution gaps, and never invent missing counts.
   Register the JSON through the reporting-only Diagnostic step or the template's
   `-Report` callback. See [statistics rules](reporting-format.md#agent-origin-execution-statistics).
   Use the documented timezone-preserving parser and sanity checks; an empty parsed result is not
   evidence that no agent requests occurred.
3. **Finalize using the fixed exporter.** Pass the statistics-informed §G retrospective to
   `Complete-PtVerificationRun`; use `-NoFriction` only when justified. Validate the workspace
   with `Test-PtVerificationArchive`.
   The exporter generates readable `report.html`, complete `details.md` and machine-readable results,
   and rejects missing/changed evidence. Historical cleanup failures and the latest restoration
   receipts are shown separately; the overall signoff gate remains conservative.
   Use `Export-PtVerificationReport` for an interrupted/partial run; do not erase its failed steps.
4. **Archive only after validation succeeds**, following
   [SKILL.md Step 7](../../SKILL.md#step-7--archive-the-workspace-to-the-sign-off-folder-do-this-last)
   for the scenario-specific destination and archive validation. Never merge into or overwrite an
   earlier archive. Preserve relative evidence paths; keep a live recovery workspace in place and
   archive an immutable copy when moving it would break an unresolved obligation.
5. **Print the archived report path or PR-batch index**, not only the temporary path.

## Hard rules

- **Never silently send keys via SendInput** without a foreground guard. Prefer `-Hwnd <exact-window>`
  or `Send-PtChord -Hwnd`; `-AppId` alone cannot distinguish multiple windows of one process.
- **Try at least 2 distinct entry-paths from the drive-stack before marking BLOCKED** (SKILL.md §2), except for the default missing-elevation skips in pre-flight check 1. Always name the specific obstacle and retain the skipped coverage in the report.
- **Never assume any external repo is cloned locally.** The helpers under `scripts/` are self-contained. Use `Test-Path` guards before referencing any external path.
- **Never invent test steps for a `[CLARITY: VAGUE-*]` item** — mark it **FAIL (cause: checklist-ambiguous)** and quote the original wording so the user can fix the checklist. The checklist is test code; an undefinable test is a broken test.
- **Always restore state** before exiting (even on error). State hygiene wraps every mutation in try/finally.
- **Separate the two FAIL causes**: *product* FAILs are bugs to file; *checklist* FAILs (stale feature or ambiguous spec) are items to rewrite/prune. If a large share of a module's items are checklist-FAILs, the checklist needs an overhaul before re-verifying — don't punt drivable items into a FAIL.
- **Never treat failure counters as proof that other cases cannot run.** Record the actual
  failed operation and affected prerequisites, preserve its error, and continue independent
  coverage when safe. Missing execution records and interrupted gestures are not ordinary
  completed failures: restore owned state and retain those evidence gaps.
