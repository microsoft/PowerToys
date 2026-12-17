---
name: powertoys-verification
description: "Verify PowerToys with the winapp CLI: (A) module release checklists against installed builds; (B) PR/release/hotfix validation from description and diff using shipped bits or an isolated build. Require real video for changed visual/UX PR claims, with supplementary screenshots, justified nonvisual exemptions and evidence-backed capture blockers. Drive UIA, named events or guarded input and emit PASS/FAIL/BLOCKED with independent observations, state restoration and portable reports; distinguish product defects from stale/ambiguous checklist items. Use when asked to verify a module checklist, validate a PR, sign off a release/hotfix, or QA installed/sideloaded PowerToys. Includes PT-specific recipes, scenario playbooks and helper scripts."
license: Complete terms in LICENSE.txt
---

## When to use this skill

Use this skill whenever you need to **verify PowerToys behavior with the winapp CLI** and emit a
structured PASS / FAIL / BLOCKED verdict with evidence (UIA enumeration, log line, settings.json
diff, screenshot, etc.). It runs in **two scenarios** that share the same drive techniques,
helpers, taxonomy and report format — and differ only on what the checklist is and what bits you test:

| Scenario | Trigger | Checklist source | Bits under test |
|---|---|---|---|
| **A — Module checklist** | "verify all `<Module>` items", "sign off Color Picker" | Supplied file (`references/release-checklist/<module>.md`) | Installed shipped artifact (read-only) |
| **B — PR validation** | "validate PR #N" (open or merged), "build it and test the fix", "verify the PRs in this release/hotfix", "sign off 0.X.Y" | **Derived** from each PR's description + diff | **Installed** shipped artifact if the code is already in the build; **build + sideload** if it isn't (unmerged / not-yet-released) |

> **Step 0 for every run — pick the scenario.** Read **`references/scenarios/index.md`** (the
> router + the "bits under test" contract + the verdict-vocabulary mapping), then read the one
> matching scenario doc (`references/scenarios/{module-checklist,pr-validation}.md`). For **B**, also
> resolve the bits sub-decision ("is the PR's code in the build under test?") before driving.
> This `SKILL.md` is the *shared engine* (drive techniques, helpers, taxonomy, pitfalls) common to both.

Each item produces a PASS / FAIL / BLOCKED verdict with evidence. For **A** the checklist is
supplied; for **B** you derive it from the PR(s). The skill is the *how* — independent of any
specific checklist.

For unattended PR requests, use the [Scenario B batch procedure](references/scenarios/pr-validation.md#unattended-batch-procedure).
PR numbers and unattended intent are sufficient; preparation, failure isolation, recovery handoff,
archival and draft-only publication defaults are defined there.
**Scenario B is video-first:** record each changed visual/UX claim unless genuinely nonvisual
or concretely blocked. Screenshots supplement video; they do not silently replace it.

## Required reads (in order)

1. **`references/scenarios/index.md`** — **read FIRST**: the scenario router (A/B), the
   **"bits under test" contract** (installed-and-immutable, vs build-and-sideload for a PR whose code
   isn't in the build under test), and the verdict-vocabulary mapping. Then read the **one** matching
   scenario doc: `references/scenarios/module-checklist.md` (A) · `pr-validation.md` (B).
   For B, also read [PR visual evidence](references/visual-evidence.md) and freeze its
   [video plan](references/visual-evidence.md#freeze-the-pr-video-plan) before runtime driving.
2. **`references/winapp-toolchain.md`** — resolve the latest official stable CLI before a new run unless an explicit version is pinned; read matching release-tag documentation and actual command help/schema. Keep that tool identity fixed during execution.
3. **This `SKILL.md`** — the shared engine: the 3-bucket drive-technique selector (Step 2), classification taxonomy, critical pitfalls, helper-script catalog.
4. **`references/modules/<module>.md` IF IT EXISTS** — per-module entry-paths, item-by-item recipes, common BLOCKED traps, fixture lists, source citations. **Always check `references/modules/` first.** If no profile exists, use this skill plus source/runtime discovery; keep findings in the run artifacts instead of automatically creating a profile.
5. **`references/pre-flight.md`** — pre-flight checks, bootstrap snippet, state-hygiene cleanup, final wrap-up, hard rules.
6. **`references/recording-workflow.md`**, **`references/recorder-reference.md`**, and **`references/reporting-format.md`** — recording loop, concise helper/recorder API signatures, HTML review and `details.md` trace rules, statistics, and retrospective.
7. **`references/release-checklist/<module>.md` — SCENARIO A ONLY** — the supplied checklist for the module under test (one file per module; see `references/release-checklist/index.md`). **This file IS the set of items to verify.** For B the checklist is derived from the PR(s) instead.

**On-demand references (load only when relevant):**
- **`references/winapp-ui-testing.md`** — PowerToys-specific `winapp ui` gotchas (scoped queries, DataTemplate ListItem, PostMessage/SendInput, sparse UIA trees).
- **`references/explorer-context-menu-flow.md`** — when the module registers an Explorer right-click entry (PowerRename, File Locksmith, Image Resizer, New+, Preview Pane, Registry Preview).
- **`references/environment-setup.md`** — when RDP, sleep, lock, or detached input desktop causes `BLK-ENV`.

## Helper scripts shipped with this skill

| File | Purpose |
|---|---|
| `scripts/pt-baseline-installation.ps1` | Scenario B official baseline selection, guarded install/uninstall/restore and nonblocking target continuation; requires private state adapters and explicit installation authority. See [baseline lifecycle](references/baseline-installation.md). |
| `scripts/pt-file-io.ps1` | Shared live-file reads (`Read-PtSharedFileBytes`/`Text`), safe-path/atomic-write/SHA-256 primitives, and settings/log readers (`Get-PtSettings`, `Get-PtModuleSettings`, `Get-PtRunnerLogTail`). |
| `scripts/pt-awake.ps1` | Read-only system-wide execution-state observation with optional Awake process-generation guards; no process-specific attribution, power mutation or physical sleep claim. |
| `scripts/pt-always-on-top.ps1` | Read-only identity-checked pin/topmost/layered-alpha, physical frame, virtual-desktop and Game Mode observations. Does not drive the module or prove rendered border/audio behavior. |
| `scripts/pt-text-extractor-state.ps1` | Private durable OCR originals, declared preference writes, exact file rollback and recreated-Settings cache writeback; see [Text Extractor state boundaries](references/modules/text-extractor.md#helper-boundaries). |
| `scripts/pt-environment-variables-state.ps1` | Module-specific private DPAPI journal, exact file/HKCU raw-kind restoration and owned-variable UI guards. Use the shared recorder/ownership adapters with the [private fixture integration](references/environment-variables-fixtures.md#wip-run-integration). |
| `scripts/pt-environment-variables-ui.ps1` | Scoped owned rows/menus, target-checked draft input/commit/cancel and private Applied/native full-value reads. Reuse these [UI adapters](references/environment-variables-fixtures.md#reusable-ui-adapters) instead of generating a new locator/reader per case; observations are not product verdicts. |
| `scripts/pt-clipboard.ps1` + `pt-clipboard-guard.cs` | Policy-aware clipboard preservation via a separate STA keeper (`hosts/clipboard-keeper.ps1`), publication/observation, and `Complete-PtClipboardSession` cleanup/discard. Explicit Disposable mode starts no keeper. See [clipboard policy](references/clipboard-guard.md). |
| `scripts/pt-shared-events.ps1` | `Invoke-PtSharedEvent`, `Test-PtSharedEvent`, `Get-PtSharedEventCatalog` — 56-entry friendly-name map for PT Named Events (CmdPal.Show, AOT.Pin, PowerLauncher.Invoke, LightSwitch.Toggle, ZoomIt.Draw, ...). The deterministic, foreground-free, UIPI-immune way to trigger a module. |
| `scripts/pt-sendinput-chord.ps1` | `Send-PtChord`, `Invoke-PtHeldKeys`, `Wait-PtHotkeyAccepted`, plus DPI-aware mouse `SendInput` primitives (`Initialize-PtTaskbarNative`, `Get-PtTaskbarPointer`, `Send-PtTaskbarMouse`). Prefer Named Events unless the binding/input itself is under test. |
| `scripts/pt-foreground-guard.ps1` | Exact-HWND guards plus explicit `Restore-PtForegroundAfterShell` for a test-opened Start/Search transition. Ordinary guards never dismiss UI automatically. |
| `scripts/pt-desktop.ps1` | Native window discovery, `Wait-PtCondition`, `Wait-PtWindow`, bounded/recorded `Invoke-PtWinApp`, reusable UIA tree flattening, and `Save-PtPassiveScreenshot`. See [helper workflow](references/helper-workflow.md). |
| `scripts/pt-video-capture.ps1` | `Start-PtWindowRecording` / `Complete-PtWindowRecording` — non-focus-stealing background `winapp ui record` (`CreateNoWindow`, separate stdout/stderr, `WINAPP_UI_WORKFLOW_ID` + `yield`), `.frames` bundle validation, and measured MP4 duration via `Get-PtReportVideoDuration`. See [PR visual evidence](references/visual-evidence.md#concurrent-recording-and-input). |
| `scripts/pt-video-presentation.ps1` | `Format-PtDrawtextValue`, `New-PtVideoSegment`, `Join-PtVideoPresentation` — Windows-safe FFmpeg captioning, uniform scaling/cropping, stream-copy concatenation, full decode validation, review PNG extraction, and `delivery-manifest.json` provenance. See [PR visual evidence](references/visual-evidence.md#7-make-the-presentation-understandable-alone). |
| `scripts/pt-uia.ps1` | Scoped control resolution and `Select-PtComboBoxItem`: exact type plus AutomationId/name, runtime-identity deduplication, supported-pattern selection and actual readback. Never chooses the first caption match. |
| `scripts/pt-quick-accent.ps1` | Quick Accent held-letter gestures over shared input and owned character-dialog lifetime. File/UI/clipboard preservation stays in shared helpers; see [fixture integration](references/quick-accent-fixtures.md). |
| `scripts/pt-ui-observation.ps1` | Read-only `Get-PtUiObservation`: typed actual properties, native LiveSetting, structured Missing/Ambiguous/Unsupported/Stale/ReadError failures; no placeholder/default fallback. See [UI observations](references/ui-observations.md). |
| `scripts/pt-shortcut-recorder.ps1` | Common WinUI shortcut snapshot, safe readiness handshake, Save/Cancel and original-value restoration. Caller supplies the page/control/settings path; no module activation, Reset shortcut or JSON bypass. See [shortcut recorder](references/shortcut-recorder.md). |
| `scripts/pt-owned-fixtures.ps1` | `New/Remove-PtNotepadFixture` and `New/Remove-PtExplorerFixture`: persisted ownership receipts, explicit localized Notepad discard labels, asynchronous closure, isolated Explorer windows, unsaved-edit consent and partial-cleanup retry. See [owned fixtures](references/owned-fixtures.md). |
| `scripts/pt-state-snapshot.ps1` | Paired file/selected-HKCU-value/window/desktop snapshots; optional expected-state guarded existing-file rollback. Does not infer ownership or restart apps. |
| `scripts/pt-input-layout.ps1` | Identity-checked foreground-thread layout snapshots and guarded original-layout restoration after final Settings/desktop operations; no installation or IME-composition claim. |
| `scripts/pt-session-safety.ps1`, `pt-settings-session.ps1` | Borrowed/owned resources, pre-navigation Settings snapshots, release dependencies, and verified `Invoke-PtCleanupPlan` stages. Enabled by the thin template; see [session safety](references/session-safety.md) and [API index](references/recorder-reference.md#companion-session-safety--statistics-apis). |
| `scripts/pt-module-lifecycle.ps1` | Profile-driven Resident/RunnerHosted/OnDemand state, explicit UI enable/disable, Diagnostic-only module restart and original-enabled restoration. No implicit Runner restart or process kill. See [module lifecycle](references/module-lifecycle.md). |
| `scripts/pt-directory-snapshot.ps1` | Bounded directory and selected-file (`Get/Restore-PtFileSetSnapshot`) byte snapshots and explicit-owned three-way rollback. Conflicts stop before writes; unrelated changes survive with a partial receipt. See [directory snapshots](references/directory-snapshots.md). |
| `scripts/pt-shortcut-guide.ps1`, `pt-shortcut-guide-flow.ps1`, `pt-shortcut-guide-entrypoints.ps1`, `pt-shortcut-guide-taskbar.ps1` | Shortcut Guide module helpers: host/content readiness, owned open/observe/close & Windows-key holds, entry transitions, and read-only taskbar slot discovery + guarded `Win+N` routing. See [SG composed flows](references/modules/shortcut-guide/composed-flows.md), [entry points](references/modules/shortcut-guide/entry-points.md), and [taskbar slot helper](references/modules/shortcut-guide/taskbar-fixture.md). |
| `scripts/pt-driver-lint.ps1` | Pure-AST helper inspector and pre-run driver linter (~0.3s, skips `Add-Type`): `Get-PtHelperSignatures -Pattern '<name>'` (exact parameters & return keys without reading raw `.ps1`) and `Test-PtDriverScript -Path <driver.ps1> -ThrowOnError` (catches syntax errors, unknown `*-Pt*` calls, and invalid/missing `-ParamName`s before touching live UI). |
| `scripts/pt-verification-report.ps1` | Thin case lifecycle, `Import-PtAssertionInventory` (inline [release checklists](references/release-checklist/index.md)), incremental `Get-PtVerificationReview`, concise observations with raw-detail attachments, shared source snapshots, compact HTML report plus complete details. See [recording workflow](references/recording-workflow.md) and [recorder reference](references/recorder-reference.md). |
| `scripts/pt-agent-statistics.ps1` | Read one declared session log and produce/register existing-schema agent statistics: overlapping entry calls, explicit attribution, outer case metrics and wait unions, without exposing payloads. Use the [report callback](references/reporting-format.md#report-callback), not a run-local extractor. |
| `scripts/pt-verification-render.ps1` | Read-only HTML review rendering (`report.html`); complete commands remain in `details.md`. |
| `scripts/pt-admin-probe.ps1` | `Test-PtAdmin`, `Test-ProcessElevated`, `Test-PtRunnerAdmin` — TokenElevation probes to verify your session and the PT runner have the right elevation for the test. |
| `scripts/pt-clipboard-diff.ps1` | `Get-PtClipboardFormats`, `Compare-PtClipboardFormatDiff`, `Set-PtClipboardRich` — multi-format clipboard inspection for Advanced Paste tests. |
| `scripts/pt-explorer.ps1` | Unified Explorer helper: Shell COM file selection (`Get-PtExplorerWindows`, `Open-PtExplorerAtPath`, `Select-PtExplorerFiles`, `Invoke-PtPeekWithExplorerSelection`, `Test-PtInteractiveDesktop`) and coordinate-free Win11 modern/classic `#32768` context menus (`Test-PtDesktopInteractive`, `Open-PtExplorerContextMenu`, `Open-PtBackgroundContextMenu`, `Invoke-PtContextMenuItem`, `Get-PtContextMenuItems`) routed through `Invoke-PtWinApp`. See `references/explorer-context-menu-flow.md`. |
| `scripts/pt-shell-verbs.ps1` | `Get-PtShellVerbs`, `Invoke-PtShellVerb`, `Reset-PtShellComCache` — enumerate + invoke CLASSIC HKCR shell verbs via Shell.Application COM. **NOT for PT context-menu modules on Win11** (PT registers via IExplorerCommand, not classic — use `pt-explorer.ps1` for those). Useful for non-PT verbs and as a negative check that PT verbs are NOT classic-shadowed. |
| `scripts/pt-runner-ui.ps1` | Real Runner tray menu Invoke, hit-guarded right-click, attested Windows Shell shortcut Open, and the single `Restart-PtRunner` operation. See [restart contract](references/module-lifecycle.md#full-powertoys-restart). |
| `scripts/pt-nonelevated.ps1` | `Start-PtNonElevated`, `Invoke-PtNonElevatedCapture` — launch an exe at **Medium IL (non-elevated)** from an elevated agent shell via a one-shot `RunLevel Limited` scheduled task. Required for elevation-visibility tests (e.g. File Locksmith `FL-MEDIUM-VISIBILITY` / `FL-RESTART-ADMIN`). Verify with `Test-ProcessElevated`. |
| `scripts/pt-workspaces-fixtures.ps1` | `New-PtWorkspacesFixtureSession`, `Start-PtWorkspacesNotepadFixture`, `Add-PtWorkspacesFixtureProcess`, `Add-PtWorkspacesFixtureFile`, `Stop-PtWorkspacesFixtureSession` — exact PID/start-time and temp-file tracking with per-case cleanup for Workspaces fixtures. |

Dot-source the helper libraries once. Run the executable session diagnostic as a recorded preflight
step, not as an unrecorded import:
```powershell
$skill = '<this skill folder>'   # the folder containing SKILL.md, e.g. <PT-repo>\.github\skills\powertoys-verification
Get-ChildItem "$skill\scripts" -Filter '*.ps1' |
    Where-Object Name -ne 'pt-session-diagnose.ps1' | ForEach-Object { . $_.FullName }
```

All verified modules share the [canonical capability inventory](references/helper-workflow.md#canonical-capability-inventory).
Environment Variables uses the same recorder and run-local cleanup with its
[module-specific private preservation boundary](references/environment-variables-fixtures.md#wip-run-integration).
Capture Settings navigation/placement and establish window ownership before changing them;
no native snapshot certifies page/IME state or another run's unresolved cleanup.
Use Disposable clipboard policy when the caller explicitly permits losing that session's
contents; never extend that permission to other state. Block later work only for a demonstrated
current resource dependency, not merely an old recovery receipt. See
[clipboard policy](references/clipboard-guard.md) and [independent-run safety](references/session-safety.md#independent-runs-and-interrupted-work).
Declare and track headless helper/provider processes too: use `Start-PtOwnedProcess` for
dedicated launches or `Invoke-PtOwnedProcessActivation` for a declared indirect activation,
and verify their exit through `Stop-PtOwnedProcess` plus final resource completion.
A file/window restoration PASS cannot omit a test-started companion provider.

## Step 1 — Bootstrap

Prepare winapp using the [toolchain policy](references/winapp-toolchain.md) before freezing
the execution inputs. Record actual executable/package identity, version/hash, official
release selection and matching documentation/help snapshots. Do not upgrade mid-run or
treat an unavailable update check as confirmation that an old tool is current.

For Color Picker, Workspaces, Shortcut Guide, Environment Variables and Quick Accent Scenario A runs, use
`templates\verification-run.ps1` with the [required resource plan](references/session-safety.md#mandatory-wiring-for-aligned-module-runs),
`CleanupPlan` and frozen inventory. Do not reuse an old run-local bootstrap that bypasses
the template's ownership, Settings-baseline and cleanup checks. The generic manual bootstrap
below remains for other modules and explicitly scoped recorder work.

For Environment Variables, load `references\release-checklist\environment-variables.md`
with `Import-PtAssertionInventory` and pass its 3-scenario `Items` unchanged to the template.
Use the private fixture integration for preservation; do not copy an older run's assertion
grouping or report generator. Backend logic/data permutations are covered by the module's
unit and adapter test suites added in #52365.

Every other supplied Scenario A checklist also has a matching frozen inventory. Load it
with `Import-PtAssertionInventory -ChecklistPath <checklist.md>`, retain its `Items` unchanged and record the checklist input,
including when using the generic manual bootstrap. The template enforces these definitions
for all 22 modules; only the five aligned profiles above require its resource-plan adapter.
An inventory is a coverage contract, not proof of complete execution/restoration support.

```powershell
$module = 'AdvancedPaste'  # or 'CmdPal', 'FZ', 'Peek', ...
# Work out of %TEMP% during the run (keeps screenshots/scratch off OneDrive); move to the
# sign-off archive at the very end (see Step 7).
$workspace = "$env:TEMP\verify-$module-$(Get-Date -Format yyyyMMdd-HHmmss)"
# Do not pre-create the directory: New-PtVerificationRun creates it with immutable inputs.

# Dot-source helpers
$skill = '<this skill folder>'   # set once at top of your script (the folder containing SKILL.md)
Get-ChildItem "$skill\scripts" -Filter '*.ps1' |
    Where-Object Name -ne 'pt-session-diagnose.ps1' | ForEach-Object { . $_.FullName }

# Build the explicit item/subassertion inventory and input list per recording-workflow.md.
$recordedInputs = @(Get-PtVerificationInputs -Skill $skill -Inputs $inputs)
$run = New-PtVerificationRun -Workspace $workspace -Module $module -Bits $bits `
    -Scenario $scenario -Items $items -Inputs $recordedInputs
$preflight = Start-PtVerificationAttempt -Run $run -Context Preflight `
    -Kind Normal -Name 'Environment probes' -Activate
Invoke-PtVerificationStep -Attempt $preflight -Name 'Session and elevation' `
    -Command "& '$skill\scripts\pt-session-diagnose.ps1'; Test-PtAdmin; Test-PtRunnerAdmin" `
    -ArgumentList @($skill) -Action {
        param($skillRoot)
        & "$skillRoot\scripts\pt-session-diagnose.ps1"
        Test-PtAdmin
        Test-PtRunnerAdmin
    }
Stop-PtVerificationAttempt $preflight -Reason 'Prerequisites recorded'

# The checklist source depends on the scenario (see references/scenarios/):
#   A - read the supplied references/release-checklist/<module>.md
#   B - derive PR claims and related risks from `gh pr view/diff`; use the preinstalled
#       artifact only when merged and inclusion is confirmed. Otherwise create a fresh
#       worktree and build runner/Settings/related modules plus dependencies; no VM prerequisite.
# Then iterate the items (see Step 6 - Verifier loop).
```

Use the [helper workflow](references/helper-workflow.md) for paired restoration and desktop smoke
checks. Use `Invoke-PtWinApp -Arguments @('inspect',...)`, not direct native calls, while recording.
The [thin run template](templates/verification-run.ps1) provides initialization and guaranteed
cleanup/export wiring. Use `Invoke-PtVerificationCase` rather than rebuilding attempt handles.

## Step 2 — Drive techniques

Every checklist item boils down to ONE of three intents. **Pick the bucket from the verb in the item, then use the best technique inside it.** Stop at the first technique that works.

| Intent | Verb-cues in the checklist item | Bucket |
|---|---|---|
| Change a setting | "default is X", "setting persists", "is enabled/disabled by default", "value Y is accepted" | §2.A |
| Interact with a UI element | "click X", "toggle X", "type into Y", "X button is visible", "selecting Z does W" | §2.B |
| Trigger a module action | "pressing hotkey X opens Y", "module launches", "Z happens when invoked" | §2.C |

### §2.A — Change a setting

For a Settings/UI claim, use the actual control and its supported interaction/commit path.
Independently observe the requested UI value, persistence and downstream behavior as applicable,
then restore the original state through the declared preservation plan. A JSON write does not
test the binding/IPC path, and neither a fixed debounce sleep nor a matching file proves runtime use.

Direct file edits are only for an explicitly allowed, owned configuration fixture, not a fallback
that rescues a failed user flow. Preserve original bytes/existence and the attributed post-state;
establish the module's actual reload and cached-state restoration boundary before writing.
Follow the scenario's mutation contract and the [state hygiene rules](references/pre-flight.md).

> For shell-extension modules, follow the profile's **module-owned** file and reload boundary: reopen the context menu or relaunch the owned module when specified. Do not automatically restart all PowerToys or Explorer. An explicitly required full PowerToys restart uses the shared [Restart-PtRunner contract](references/module-lifecycle.md#full-powertoys-restart). See pitfall #12 below.
>
> For whole-module enablement, use the shipped Settings toggle and the
> [explicit lifecycle helper](references/module-lifecycle.md). Do not edit the enabled bit
> and restart every utility as a substitute for a module-local UI transition.

### §2.B — Interact with a UI element (2 techniques, most-reliable first)

#### B1. UIA invoke / set-value — **always try first**
Prefer stable AutomationIds and the installed CLI's supported
[scoped/typed queries](references/winapp-ui-testing.md#scoped-and-typed-queries) over new
run-local tree filters. Querying a control is not expanding it; state-changing actions
remain explicit and require their own observation.

```powershell
Invoke-PtWinApp -Arguments @('invoke','SubmitButton','-a','PowerToys.Settings')
Invoke-PtWinApp -Arguments @('set-value','QueryTextBox','=2+3*4','-a','PowerToys.PowerLauncher')
Start-Sleep -Milliseconds 600
Invoke-PtWinApp -Arguments @('inspect','--depth','7','-a','PowerToys.PowerLauncher','-i')
```
Invoke uses the provider's UIA action pattern rather than a physical click. Verify provider access
and the resulting state; do not infer universal foreground or integrity behavior from the control type.
See references/winapp-ui-testing.md §CRITICAL — invoke vs click.

#### B2. PostMessage WM_KEYDOWN/CHAR — when UIA can't reach the target
Use message-based input only when the target is known to handle those messages and the assertion
does not require the physical input route. It is not an integrity bypass or a substitute for
global hooks/raw input. Verify the current target's key handling rather than assuming WinUI
filters Escape; a Back button is an alternative navigation route, not proof of Escape behavior.
See references/winapp-ui-testing.md §CRITICAL — Message-based input (PostMessage).

### §2.C — Trigger a module action (2 techniques, most-reliable first)

| | C1 Named Event | C2 SendInput chord |
|---|---|---|
| **Proves** | The action fires (the path *downstream* of the hotkey). **Not** that the chord is bound. | The full path: real keys → runner hook → action. The **only** method that proves the chord binding itself. |
| **Robustness** | Highest — no foreground, no input desktop, UIPI-immune; works headless / RDP-minimized. | Lowest — needs an attached input desktop (else `BLK-ENV`), steals foreground, can't inject OS-reserved chords (Win+L / Win+Tab). |
| **Precondition** | The profile's consumer/process readiness contract is satisfied; event existence alone is insufficient. | Attached input desktop + foreground. |

**Pick by what the item asserts:** for "does action Y happen" use C1; for "pressing chord X triggers Y" or "the rebind takes effect", C1 is insufficient (it bypasses the chord) — use C2, or C1 *plus* a runner-log line proving the chord was accepted.

#### C1. Named Event signal — preferred
```powershell
Invoke-PtSharedEvent -Name 'CmdPal.Show'           # opens CmdPal without keyboard
Invoke-PtSharedEvent -Name 'AOT.Pin'               # pins foreground window via AOT
Invoke-PtSharedEvent -Name 'PowerLauncher.Invoke'  # opens PT Run
Invoke-PtSharedEvent -Name 'LightSwitch.Toggle'    # toggles theme
Get-PtSharedEventCatalog | Format-Table            # full list
```
No synthetic input — it's a `SetEvent` on the kernel event the module waits on, the same downstream path the runner's hotkey handler signals. Verify the side effect via UIA (`winapp ui list-windows -a <module>`), a log line (`Get-PtRunnerLogTail`), or settings.json diff (`Get-PtModuleSettings`). Event existence proves only that some component holds it open: Runner-owned events can survive module disable. Use the profile's [module lifecycle](references/module-lifecycle.md) process/host/event contract, not `Test-PtSharedEvent` alone, to establish lifecycle readiness.

#### C2. SendInput chord — last resort / chord-binding verification
Real synthetic keys. Loud (steals foreground) and fragile, but the only way to prove the activation chord is actually bound. The runner's global keyboard hook catches the chord regardless of focus, so the precondition is just an **attached input desktop** (pitfall #7; on a detached desktop `SendInput` returns `ACCESS_DENIED` and the keys vanish → mark `BLK-ENV`).
```powershell
# Precondition: input desktop attached? 0 = detached → don't bother sending, mark BLK-ENV (pitfall #7)
if ([PtDesktop]::GetForegroundWindow() -eq [IntPtr]::Zero) { throw 'No input desktop — BLK-ENV (pitfall #7)' }

Send-PtChord -Mods 0x5B,0x10 -Key 0x43           # Win+Shift+C → Color Picker  (cb=40 fix is inside the helper)
$line = Wait-PtHotkeyAccepted -ModuleHint 'Color' -TimeoutSec 3
if (-not $line) { throw 'Runner did not log hotkey invocation' }
```

> **Rare fallback — a module that uses its own `RegisterHotKey` and exposes no Named Event.** Post `WM_HOTKEY` (`0x312`) straight to its message window (find the HWND via `EnumWindows`+`GetClassName` through `Add-Type` — same P/Invoke pattern as `pt-foreground-guard.ps1`). **No current PT module needs this:** ZoomIt — the obvious candidate — also waits on Named Events (`ZoomIt.Zoom`, `ZoomIt.Draw`, …; source: `Zoomit.cpp` `CreateEventW(ZOOMIT_ZOOM_EVENT)`), so drive it with C1.

> **Different case — sending keys *into* a specific focused window** (e.g. testing alias typing rather than programmatic value setting). Here the keystrokes go to whatever currently has focus, so establish and guard the exact target window:
> ```powershell
> Assert-PtForegroundOrAbort -Hwnd $hwnd   # Exact previously identified and preserved target
> Send-PtChord -Key 0xBB                                  # '=' (no modifiers) to trigger the calculator alias
> ```
> This is not CmdPal-specific. Do not assume a process-wide AppId or one successful foreground
> request establishes the recipient of subsequent input; observe the target and actual outcome.

> Verdict decisions (PASS if behavior matches spec; **FAIL** if the product is wrong *or* the checklist item is stale/ambiguous; BLOCKED if you couldn't run the check) live in **Step 3 — Classification taxonomy** below. Don't put verdict logic in Step 2.

## Step 3 — Classification taxonomy

### Verdicts (assign exactly ONE per item)

For a module checklist (Scenario A), **the item passes when every assertion has a reviewed Normal PASS**.
Use evidence that proves each claim; no extra screenshot, video or closeout step is required for the item verdict.
Execution and restoration can still withhold run signoff. Scenario B retains its [PR visual evidence](references/visual-evidence.md) rules.

| Verdict | Meaning |
|---|---|
| **PASS** | You drove/observed the behavior and it matched the spec. **A pass is a pass — there is no PASS sub-type.** Record *how* you verified in the item's **Category** field as free text, e.g. "full UIA flow + asserted popup", "settings.json round-trip", "runner-log line", "Shell COM / IExplorerCommand", "screenshot pixel-diff", "output matches fixture", "process spawn/exit", "module CLI", "admin GPO write". |
| **FAIL** | The item is **red** — something is wrong and action is required. Treat the checklist as test code: a test fails because **the product is wrong** *or* **the test/checklist is wrong**. Record the **cause** in the **Category** field: <br>• **product** — behavior contradicts a valid spec → file a product bug (repro + expected-vs-actual + screenshot/log + build version). <br>• **checklist** — the item itself is broken: *stale* (feature was removed/deprecated — cite the source grep proving it's gone) or *ambiguous* (`[CLARITY: VAGUE-*]`, no definable pass/fail criterion — quote the original wording). Fix the checklist, not the product. |
| **BLOCKED** | Couldn't run the check in this environment / with this toolset *after ≥2 entry-paths*. **Not red against the product.** Tag exactly one concrete `BLK-*` reason below. |
| **SKIPPED** | Intentionally not executed by policy — e.g. `SKIP-ADMIN` (`[ADMIN: YES]` auto-skipped in a non-elevated session per `references/pre-flight.md`) or `SKIP-POLICY` (explicit caller/applicability exclusion). Distinct from `BLOCKED` obstacles; still withholds full module sign-off. |

### BLOCKED reasons
Different failure reasons stay distinct because each drives a different remediation.

| Reason | When |
|---|---|
| `BLK-ENV` | This specific shell lacks an interactive desktop or Explorer windows (cite `references/environment-setup.md`). Note: missing elevation on `[ADMIN: YES]` items is recorded as `SKIPPED` (`SKIP-ADMIN`), not `BLK-ENV`. State the required environment for a rerun. |
| `BLK-HARDWARE` | Needs hardware this session lacks — multi-monitor, 2 physical PCs (MWB), real camera / battery / game-mode, or live screen/device capture. State the specific shortfall in **Category**. |
| `BLK-DRAG-REQUIRED` | The required drag cannot be delivered or independently observed through the available safe input routes. Record the concrete limitation; needing a drag alone is not a blocker. |
| `BLK-DESTRUCTIVE` | Unsafe reboot, hibernate, installation or registration changes. Authorized Scenario B comparison preparation uses the [guarded baseline lifecycle](references/baseline-installation.md); other unsafe mutations remain blocked. |
| `BLK-VISUAL-RENDER` | The thing to verify is a rendered surface UIA can't see — WinUI3 islands, WebView2, or Explorer-side context-menu rendering/localization. Needs pixel/OCR or a manual eyeball. |
| `BLK-OVERLAY-INPUT-BLOCK` | Overlay both blocks input and excludes itself from capture (`BlockInput` + `WDA_EXCLUDEFROMCAPTURE`, e.g. ZoomIt draw mode) — can neither drive nor screenshot it. |
| `BLK-EXTERNAL-APP` | Needs a 3rd-party tool, a real API key, or a system locale change. |
| `BLK-INFRASTRUCTURE` | A recorded driver/recorder error prevents trustworthy observation. Preserve the error and attempts; do not infer a product defect from it. |
| `BLK-INCOMPLETE` | Report coverage gate: inventory, required subassertions, or attempts remain unfinished. Explicitly list the missing work; this is not an environmental prerequisite skip. |

**Rule of thumb**: in your report, separate the two FAIL causes — *product* FAILs are bugs to file; *checklist* FAILs are items to rewrite or prune. `BLOCKED` is only for a concrete, named obstacle (cite it), never a substitute for effort. If a large share of a module's items are checklist-FAILs, the checklist needs an overhaul before re-verifying.

## Step 4 — Report format

**See `references/reporting-format.md` for the full template** and use the fixed recorder/exporter
in [recording-workflow.md](references/recording-workflow.md), rather than writing a new generator
per run. New exports produce **`report.html`**: overview, coverage and expandable assertions,
followed by restoration and expandable run details. Use its search, verdict filters and
assertion links for review; keep complete evidence and commands in `details.md` and JSON.
No manually curated visual gallery is required. This includes mandatory **§G Retrospective**, with source, severity, cost and a concrete
fix for every friction, or an explicit `Everything was smooth — no friction encountered.`

For Scenario B visual/UX claims, **produce reviewed video**, including static UI changes.
Use [PR visual evidence](references/visual-evidence.md) and the frozen video plan; account for
every changed claim, not just the most recently discussed feature. Map shared flows to
`MediaRanges`; report **Produced / Exempt / Blocked / Missing** separately from product results.
Only justified nonvisual work (or an explicit caller exclusion) is Exempt; capture obstacles
are Blocked. Missing/blocked required video withholds complete signoff, not other checks/reporting.
Preserve raw frames and separate delivery integrity. Baseline non-reproduction must not block
the target video; use the [scripted baseline lifecycle](references/baseline-installation.md).

Every executing agent must also produce the
[agent-origin execution statistics](references/reporting-format.md#agent-origin-execution-statistics):
after Task 1 (verification plus cleanup), extract a fixed event/time range from its own
session log and correlate explicit case IDs with the verification journal. Produce
`statistics.json` with **agent tool-type counts** and per-case attempts, outer driver time,
span and driver errors. The fixed exporter renders these tables **inline in `report.html`**
under expandable Execution statistics;
do not replace them with a separate Markdown link or all-zero winapp/helper columns.
**Do not count script-internal calls or expand loops.** Task 2's extraction/report work is
excluded even though the same session is still running. State unavailable/unassigned data,
register sanitized statistics before sealing (template `-Report` callback), then base the
retrospective on those measurements. No extra agent or coordinator is required.
Use the [timezone-safe parsing examples](references/reporting-format.md#log-schemas-and-timezone-safe-parsing)
and validate the result against known agent request IDs. Do not publish zero counts after
a parse/filter failure or include verdict-assignment/reporting time as case execution.

## Step 5 — State hygiene (CRITICAL)

**See `references/pre-flight.md` §State hygiene** for the backup/restore pattern and cleanup commands. Always wrap mutations in `try { ... } finally { Restore-* }`.

## Module-specific quick reference

**Look for `references/modules/<module>.md` FIRST.** Each per-module profile contains paths, entry-paths, item-by-item recipes, common BLOCKED traps, fixture lists, and source citations specific to that module.

Catalog: see `references/modules/README.md` (22 module profiles authored, matching `references/release-checklist/index.md`).

If your module has NO profile yet:
1. Fall back to the generic drive-stack in §2 above.
2. **For Explorer-context-menu modules** (PowerRename / File Locksmith / Image Resizer / New+ / Preview Pane / RegistryPreview): read **`references/explorer-context-menu-flow.md`** first — it has the synthetic-right-click + UIA-invoke pattern with stability rules and module-caption table. Per-module profiles cite it and only document module-specific quirks. The canonical helper is `scripts/pt-explorer.ps1`.
3. Keep newly discovered controls, limitations and run-local driver sources in this run's artifacts.
   Creating/updating a profile or promoting a helper requires a separately scoped maintenance task,
   not an automatic verification step.

Quick one-liners for modules without dedicated profiles (will be moved to per-module files as they're authored):

- **Advanced Paste**: `Invoke-PtSharedEvent -Name 'AdvancedPaste.ShowUI'` + `Set-PtClipboardRich` + `Compare-PtClipboardFormatDiff` (see `scripts/pt-clipboard-diff.ps1` and `references/modules/advanced-paste.md`).
- **PowerToys Run**: `Invoke-PtSharedEvent -Name 'PowerLauncher.Invoke'` + `winapp ui set-value QueryTextBox`. Window has 2 HWNDs — filter by width ≥ 800.
- **FancyZones**: `Invoke-PtSharedEvent -Name 'FancyZones.ToggleEditor'` for downstream editor entry. Use the profile's guarded drag flow and actual MoveBegin/MoveEnd plus geometry observations for snapping; do not pre-classify drags as blocked. Settings claims use their actual UI/commit path.
- **Light Switch**: `Invoke-PtSharedEvent -Name 'LightSwitch.Toggle' | LightSwitch.Light | LightSwitch.Dark`. Verify via `HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`.
- **Always on Top**: `Invoke-PtSharedEvent -Name 'AOT.Pin'`. Verify `WS_EX_TOPMOST` on pinned HWND.
- **Hosts File Editor** (admin): `Invoke-PtSharedEvent -Name 'Hosts.Show' | Hosts.ShowAdmin`.
- **GPO** (authorized admin): preserve the exact policy values/kinds/existence, apply only the case's values, and use the shared `Restart-PtRunner` contract when policy loading requires it. Restore only those values and verify effective state; never delete the whole policy key as generic cleanup.
- **Mouse Without Borders**: most items `BLK-HARDWARE` (need 2 physical PCs).
- **ZoomIt**: most modes inside `BlockInput + WDA_EXCLUDEFROMCAPTURE` overlay → `BLK-OVERLAY-INPUT-BLOCK`. Mode triggers: `ZoomIt.Zoom`, `ZoomIt.Draw`, `ZoomIt.Break`, etc.
- **Peek**: see `references/modules/peek.md` for the full recipe (CLI back-door + Shell.Application + Ctrl+Space).

## Step 6 — Verifier loop per checkbox

Apply the elevation policy in `references/pre-flight.md` before driving: in a non-elevated
session, record `[ADMIN: YES]` items as `SKIPPED` (`SKIP-ADMIN`) without attempting privileged entry-paths,
then continue all eligible `[ADMIN: NO]` items.

For each item, use the §2 techniques to drive each assertion on its specified path.
Before writing or editing a run-local driver script, query exact helper parameters/return keys with
`pwsh -NoProfile -Command ". '$skill\scripts\pt-driver-lint.ps1'; Get-PtHelperSignatures -Pattern '<module-or-fn>'"`
instead of guessing or opening full `.ps1` sources. Before executing any new or edited driver `.ps1`
on the live desktop, lint it first (~0.3s, no UI impact):
`pwsh -NoProfile -Command ". '$skill\scripts\pt-driver-lint.ps1'; Test-PtDriverScript -Path '<driver.ps1>' -ThrowOnError"`.
Record what happened, the evidence and cleanup. Apply §3 to distinguish product failures
from broken checklist expectations. If a drivable assertion remains blocked after two
distinct applicable entry paths, name the obstacle; do not infer a product failure.

Collect raw observations before committing judgments; review every 3-5 related items. Use one
run and reopen only affected items for corrections, retaining history and valid product failures.
Partial Normal attempts retain unrelated assertion results; reobserve and review only the
affected assertions, with their original attempt/judgment provenance preserved.
Use `Add-PtVerificationDispositions` for explicit missing-coverage batches; never pass a
flattened collection to a one-parameter callback and silently record only its first child.
Use the template's recorded `-Report` callback for source/statistics preparation, not an
empty artifact-only attempt. See [recording workflow](references/recording-workflow.md).
Apply the shared [observation and rollback checks](references/pre-flight.md#one-run-bounded-work-incremental-review).
Operations have no label-based locks or cumulative failure-count/time circuit breaker. Preserve errors and
continue independent eligible work after necessary cleanup and readiness checks; do not infer
an unavailable product from a script error. Do not turn verification into unbounded harness development.

When done, run state hygiene cleanup, write the report **including the §G retrospective**, archive the workspace (Step 7), and exit.

## Step 7 — Archive the workspace to the sign-off folder (do this LAST)

The live run works out of `%TEMP%`, but final deliverables must persist outside the temporary
workspace. Before the archive commands, set `$signoff` to the scenario's canonical destination:
**Scenario A** uses the OneDrive `PowerToys\Module-Signoff` archive. **Scenario B** uses the
caller's archive location or a new OneDrive
`PowerToys\PR-Validation` batch directory, with separate canonical evidence and review material
as defined in the [batch procedure](references/scenarios/pr-validation.md#unattended-batch-procedure).
For B, set `$signoff` to the batch's private canonical destination,
then validate the separate review delivery and its top-level index. Never move or delete a live
workspace still required for unresolved recovery; preserve and validate an immutable copy instead.

```powershell
# After the report is written AND the artifact-existence check passes:
Test-PtVerificationArchive -Workspace $workspace
New-Item -ItemType Directory -Path $signoff -Force | Out-Null
$final = Join-Path $signoff (Split-Path $workspace -Leaf)
if (Test-Path -LiteralPath $final) { throw 'Archive already exists; do not overwrite.' }
Move-Item -LiteralPath $workspace -Destination $final -ErrorAction Stop
Test-PtVerificationArchive -Workspace $final
# Report uses RELATIVE artifacts/… paths, so all links stay valid after the move.
Write-Host "Final report: $(Join-Path $final (Split-Path $export.Report -Leaf))"
```

Print the **archived** report path, or the Scenario B batch index, as the last line — never only
the `%TEMP%` path. Keep any retained live recovery location explicit in the closeout.

## Invocation & placeholders

This skill auto-activates for either of the two scenarios above (verify a module checklist, or
validate a PR — open, merged, or a whole release/hotfix set). **Step 0: resolve the scenario via
`references/scenarios/index.md` and set the `BITS:` contract** (for B, also the bits sub-decision:
"is the PR's code in the build under test?") before driving anything. Scope rule: **one module per
run for Scenario A**, **one PR per report folder for B**. Resolve these placeholders:

| Placeholder | Substitute with |
|---|---|
| `<Module>` | Exact display name, e.g. `Color Picker`, `Command Palette`, `PowerToys Run`, `FancyZones` (see `references/release-checklist/index.md`). |
| `<module>` | Lowercase-kebab-case for file lookup, e.g. `color-picker`, `command-palette`, `power-rename` — used for BOTH `references/release-checklist/<module>.md` (A's checklist) and `references/modules/<module>.md` (profile, if any). |
| `<ModuleDir>` | settings.json sub-dir under `%LOCALAPPDATA%\Microsoft\PowerToys\` (e.g. `AdvancedPaste`, `FancyZones`, `PowerToys Run` (with space)). |
| `<N>` | Scenario A: total item count for the module. Scenario B: the GitHub PR number. |

**Execution order:** `references/scenarios/index.md` (pick scenario + set `BITS`) → the matching
`references/scenarios/<scenario>.md` (inputs, discipline, and build+sideload deploy steps for B when the code isn't in the build) → `references/pre-flight.md`
→ per item, the §2 drive-stack (this file) → `references/reporting-format.md` per-item table →
Step 6 verifier loop → `references/pre-flight.md` §Final wrap-up → Step 7 archive → print the final report path.

## What NOT to do

- Do NOT skip Step 0 — drive nothing until you've set the scenario and the `BITS:` contract. A run that mutates the wrong bits (sideloads when the code is already installed, or drives the stale installed binary when validating unreleased code) is invalid regardless of the verdict.
- Do NOT chain multiple modules in one report (Scenario A) — one module per run. For B, one PR per report folder.
- Do NOT mark an item BLOCKED without a concrete, named obstacle (see §3 and `references/pre-flight.md` §Hard rules).
- Do NOT invent steps for a VAGUE checklist item — if the spec is too ambiguous to judge, that is FAIL (cause=checklist), not a guess.
- All other rules (foreground guard, always restore mutated state, etc.) live in `references/pre-flight.md` §Hard rules — follow them.

## Critical pitfalls (PT-specific)

*Reference, not a sequential step — skim before you start and consult while driving. Numbered for cross-reference only.*

1. **Settings consumption is module- and version-specific.** A file watcher, Settings IPC, reopen or module lifecycle transition may be required. Determine the actual consumer/reload boundary from the target source and runtime; do not assume every `settings.json` hot-reloads after a fixed delay. See pitfall #12 for shell-extension stores.
2. **GPO HKLM vs HKCU**: HKLM wins when both are set with conflicting values.
3. **HKLM `Software\Policies\PowerToys` writes require admin** — verify with `Test-PtAdmin`.
4. **`Stop-Process` is policy-blocked in this session unless you pass `-Id <int>` literally**. Always inline the PID.
5. **UIA coverage depends on the control, provider, visibility and tool version**, not merely WinUI/AppX identity. Inspect the actual target's scoped tree and supported patterns first. Use pixels for rendered content that is not exposed; a settings-file readback cannot establish that content was painted.
6. **OS-reserved chords (Win+L, Win+Tab)** are consumed by Windows before any hook and cannot be injected via SendInput at all.
7. **RDP minimized = `SendInput` denied.** Even though `quser` shows the remote session State=Active, minimizing the mstsc client detaches the session's input desktop. `GetForegroundWindow()` returns 0; `SendInput` returns `ACCESS_DENIED (5)`; tests that need synthetic input fail. **Same applies to: closed mstsc with X (Disconnected), local PC sleep (RDP TCP drops), remote screensaver/workstation lock, remote machine sleep.** Run `scripts/pt-session-diagnose.ps1` in pre-flight to detect, and see `references/environment-setup.md` for the full per-scenario table + `powercfg` setup commands the user should run before starting the agent. Before each input-injection-dependent item, verify desktop attachment with `Test-PtDesktopInteractive` (`scripts/pt-explorer.ps1`) or `[PtDesktop]::GetForegroundWindow() -ne [IntPtr]::Zero` (note: `Test-PtForeground` requires `-AppId` or `-Hwnd` to check a specific window); if detached, mark `BLK-ENV` with mitigation citation (an environment block — not a product FAIL).
8. **`winapp ui` arg-order quirk (legacy pre-0.8 only):** Older `winapp` builds could fail to parse `--depth` as Int64 if `-w $hwnd` preceded `--depth N`. Fixed in `winapp` `v0.8.0` (both `-w $hwnd --depth N` and `--depth N -w $hwnd` work); only swap flag order if testing against a pinned pre-0.8 CLI that emits "Cannot bind argument" / numeric parse errors.
9. **`winapp ui list-windows` line wrapping**: plain-text output can wrap long window titles or process names across multiple lines, breaking single-line regexes. Always pass `--json` (supported in `winapp` `v0.8.0+`) and parse structured output, or use `Get-PtNativeWindow` (`scripts/pt-desktop.ps1`).
10. **De-elevation: launching a NON-elevated (Medium IL) child from an elevated agent shell.** The drive-stack only covers gaining *more* privilege; some items need the opposite. From a High-IL shell you cannot `Start-Process` a Medium-IL child directly. Use `scripts/pt-nonelevated.ps1` (`Start-PtNonElevated` / `Invoke-PtNonElevatedCapture`) — a one-shot `RunLevel Limited` + `LogonType Interactive` scheduled task that lands on the user's desktop at their filtered token. Confirm with `Test-ProcessElevated`. Needed for elevation-visibility pairs (e.g. File Locksmith `FL-MEDIUM-VISIBILITY` / `FL-RESTART-ADMIN`: non-elevated FL must not see the elevated runner; elevated FL must).
11. **Win11 packaged context menus require real Explorer (not classic Shell COM).** Modern PT context-menu entries are packaged `IExplorerCommand`s (sparse MSIX, e.g. File Locksmith CLSID `{AAF1E27D-…}`). They are **NOT** enumerable via classic `Shell.Application … FolderItem.Verbs()` and **NOT** `CoCreate`-able from a non-Explorer host (`REGDB_E_CLASSNOTREGISTERED`), and disabling a module does **NOT** unregister the package — it stays `Status Ok` while `GetState` hides the entry dynamically (`ECS_HIDDEN`). To verify entry presence, absence, or launch on an interactive desktop, drive Explorer's real Win11 context menu with `scripts/pt-explorer.ps1` (`Open-PtExplorerContextMenu` → `Get-PtContextMenuItems` / `Invoke-PtContextMenuItem`; see `references/explorer-context-menu-flow.md`). Mark `BLK-ENV` only when no interactive input desktop is attached; do not substitute the CLI or pre-block as `BLK-VISUAL-RENDER`.
12. **Shell-extension modules read a module-OWNED settings file, NOT the PT-store `<Module>\settings.json`.** PowerRename, File Locksmith, Image Resizer, and New+ context-menu handlers and exes run *outside* the runner (hosted by Explorer / launched on demand) and cannot use the PT-Settings IPC. Each reads its **own** json in `%LOCALAPPDATA%\Microsoft\PowerToys\<Module>\` at its profile's reload boundary (registry-migrated `CSettings`/`Settings` classes — `lib/Settings.cpp` `Load→ParseJson`). The PT-Settings UI writes the *PT-store* `settings.json` (the `bool_*`/`int_*` file `Get-PtModuleSettings` reads); the runner's module DLL syncs PT-store→module-store **only on a Settings-UI change event** — so the PT-store file can be **stale for days** and editing it has **no effect** on the running shell handler. **For an approved direct-file fixture, edit the module-owned file, reopen the context menu or relaunch the owned module as its profile requires, then restore. Do not substitute a blanket Runner/Explorer restart.**

**Pitfall #12 — module-owned files + their key style** (verified 2026-06-10 against `<PT-repo>\src`):

| Module | Module-owned file (under `…\PowerToys\<Module>\`) | Key style | PT-store `settings.json` keys (UI/`Get-PtModuleSettings`) |
|---|---|---|---|
| PowerRename | `power-rename-settings.json` (+ `power-rename-last-run-data.json`, `search-mru.json`, `replace-mru.json`) | `ShowIcon`, `ExtendedContextMenuOnly`, `PersistState`, `MRUEnabled`, `MaxMRUSize`, `UseBoostLib` | `bool_show_icon_on_menu`, `bool_show_extended_menu`, `bool_persist_input`, `bool_mru_enabled`, `int_max_mru_size`, `bool_use_boost_lib` |
| File Locksmith | `file-locksmith-settings.json` | `showInExtendedContextMenu` | `bool_show_extended_context_menu` |
| Image Resizer | `image-resizer-settings.json` | (resize sizes/encoder/etc.) | mirrored `imageresizer*` keys |
| New+ | `NewPlus\settings.json` (sub-folder **`NewPlus`**, verified on disk + `constants.h` `powertoy_name=L"NewPlus"`) | `HideFileExtension`, `HideStartingDigits`, `TemplateLocation`, `ReplaceVariables`, `BuiltInNewHidePreference` | mirrored `newplus*` keys |

Confirm which file actually drives behavior with a quick A/B: edit the module-owned file → relaunch → observe; if behavior follows, that's the source of truth (e.g. PowerRename `PR-MENU-OPTIONS` / `PR-LAST-VALUES`).

13. **Foreground the window under test, and close per-test Explorer windows — for clean recordings AND reliable screenshots.** When a module UI opens (e.g. `PowerToys.PowerRename.exe` launched with file args, or the Settings window), it can open **behind** a previously-opened Explorer/temp folder that still holds the foreground z-order, so a human watching / a screen recording sees the wrong window. Two complementary rules (**do both**):
    - **(a) Foreground the target before you observe/screenshot/drive it.** Call `Force-PtForeground -Hwnd $hwnd` (or `Assert-PtForegroundOrAbort -Hwnd $hwnd` in `scripts/pt-foreground-guard.ps1`; use `-AppId` only when the app has a single unambiguous window) right after the window appears. `winapp ui screenshot -w <hwnd>` captures by HWND so it *technically* works when the window is buried, but a recording only shows the top window, and SendInput / coordinate-click fallbacks need real foreground anyway. This is the **primary** fix. (For AppX foreground-locked surfaces such as Command Palette, use `Assert-PtForegroundOrAbort -Hwnd $hwnd` instead.)
    - **(b) Close each Explorer window when its item's menu tests end.** The "open one menu per fresh Explorer window" rule (context-menu flow) piles up windows that fight for z-order and clutter the capture. Prefer `New-PtExplorerFixture` / `Remove-PtExplorerFixture` (`scripts/pt-owned-fixtures.ps1`) so each owned Explorer window is receipt-tracked and closed cleanly after pointer restoration (if using a raw `Shell.Application` window outside the fixture helper, match only your disposable-fixture folder tag in `LocationURL` before calling `.Quit()` so you never close the user's own Explorer windows).

14. **Low-level keyboard hooks cannot observe a higher-integrity foreground app.** Before testing a physical-key hold or another action implemented through Runner's low-level hook, compare `Test-PtRunnerAdmin` with `Test-ProcessElevated -ProcessId <foreground-pid>`. The Runner must be at the same or higher integrity level. A `RegisterHotKey` chord can still work across this mismatch while a hold gesture silently produces no Runner/module log, so "regular hotkey passes, hold fails" is not enough to classify a product regression. Relaunch the foreground fixture non-elevated with `Start-PtNonElevated`, or run the local Runner elevated, then repeat the test.

15. **Settings' floating "An update is available" flyout can occlude SettingsCards.** When an update offer is active, an un-dismissed update flyout (`UpdateActivitySurface` / `DismissUpdateActivityButton`) can float over the lower-right Settings pane and silently swallow `winapp ui click` on clickable `SettingsCard`s. Dismiss it in setup or activate `SettingsCard`s via `winapp ui focus <selector>` + `Enter`. Always verify `GetForegroundWindow() -ne 0` before each input-heavy case in batch drivers so a mid-run RDP disconnect fails fast as `BLK-ENV` (pitfall #7).

If verification exposes a knowledge/helper gap, retain its evidence and a proposed correction in
the run report. Do not automatically edit this skill, module profiles or shared helpers during the
verification task; promote reusable changes only in separately authorized maintenance work.
