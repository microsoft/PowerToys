# Reporting format

This doc defines the **required** report shape for every per-module verification run.
`report.html` is the primary human review view; `details.md` retains the exhaustive, reproducible
trace modeled on `PR-validation\Round1\PR-47211-validation\report.md`. Compact presentation
never removes registered assertions, changes verdicts, or replaces the detailed record.

Use the reusable recorder and exporter in [Recording workflow](recording-workflow.md) and
[Recorder & helper API reference](recorder-reference.md)
instead of building a report generator during each run. Initialize its explicit item and
subassertion inventory before discovery; snapshot the actual source inputs, including
dirty-worktree helper versions. The templates below describe the rendered report, not
permission to reconstruct commands or observations after the fact.

Daily review uses `Get-PtVerificationReview`, an explicitly unvalidated incremental view.
It is not a substitute for either exported report. Large raw observations belong in
registered attachments, not `Actual`/`Reason` fields; new observation and assertion text
has a 4096-byte UTF-8 limit. Export continues to include every registered child and all
evidence links, with unchanged verdict/signoff rules. Identical execution source bytes
may share a hash-addressed path while each step retains its exact command and arguments.

## HTML review and exhaustive details

Use the AOT-style reading order: **Overview -> Coverage -> Assertions -> Restoration**.
The overview shows recorded signoff, exact BITS, assertion totals and outstanding reasons.
Coverage links each checklist item to its expandable assertion group. Each assertion keeps
its expected condition, actual/reason, category, verdict, evidence links and original judgment
identity. Search and verdict filters match both item and child verdicts; they never discard
children inside a matching item. A deep link clears filters and opens its containing group.

Keep **Run context and history**, **Execution statistics** and **Retrospective** in expandable
sections below the main review. They remain inline, not separate mandatory pages. Exact
commands, repeated discovery output and complete historical evidence stay in `details.md`.
Native HTML details and all evidence links work without JavaScript; search/filter controls
are progressive enhancements. Printing includes all assertion groups, even when filtered.

There is no required screenshot gallery or random highlight selection. Evidence is linked
from the assertion it supports; PR video coverage follows Assertions when the state supplies it.
Do not invent before/after pairs, a build/date, or visual claims from filenames. The report
does not replace the Scenario B video plan, change verdicts, or reclassify restoration.
The HTML is self-contained (inline style/script), requires no server or network resources,
and accepts only relative archive links. Treat all recorded text as data, never HTML.

The exporter writes both views from the same recorded state:

- **`report.html`**: BITS, scenario, supplied signoff and reasons, counts covering every item,
  blockers, all item descriptions, and every registered child's expected description, actual
  reason and verdict. Every newly registered assertion needs an outcome; there is no
  optional/required choice. Keep **NOT-OBSERVED** visible even under a **FAIL** item.
  Show at most two decisive evidence links per child, preferring a video or screenshot then other
  evidence, with short labels rather than repeated GUID-heavy directory names. Link each
  item to its full trace for exact commands, all evidence and historical observations.
  Explicit `MediaRanges` are an exception to the ordinary link cap: retain all labeled
  before/after/action cue links (`video.mp4#t=start,end`) and supporting evidence.
  Several assertions may share one clip; legacy observations need no invented ranges.
  Link current assertion results to their Normal judgment/observation sequence; partial
  attempts can contribute different assertions without hiding their origins.
  For recognized frozen checklist blocks, show the scenario title and setup/source notes,
  then each expected condition once in its verdict row. Remove checkbox/metadata and repeated
  bold-ID wrappers only when every source child exactly matches a rendered child.
  Functional prose checklists with explicit inventory children show the full case paragraph
  and the unchanged child descriptions; an omitted clarity tag means the recorded CLEAR default.
  Unknown shapes or mismatches retain the original escaped description; no condition is guessed away.
- **`details.md`**: the exact per-item step/artifact template in §A, §C and §F, full Normal
  and Diagnostic attempts, raw observations, corrected/invalidated judgments, pre-flight,
  cleanup and retrospective. Do not abbreviate this view to meet compact-report size limits.
  Full checklist source descriptions remain unchanged here and in `results.json`; compact
  presentation does not modify the inventory, source hash or recorded outcomes.

Explicit rejected-take history appears in details and is counted in the compact view.
It closes only unused artifact reservations, not errors, missing coverage or product
failures. Baseline reproduction/acquisition and installation recovery remain separate
from target assertion verdicts; after-only evidence must state its comparison limitation.

**New Scenario B runs also report PR video coverage.** The frozen `VideoPolicy` v1 plan
accounts for every assertion; each flow is Produced, Exempt, Blocked or Missing.
Show covered/missing assertion IDs, relevant video cue links and exemption/blocker reasons.
Produced means reviewed PASS/FAIL assertions link to completed Normal, non-synthetic
capture ranges; it does not mean the product passed. A capture blocker requires recorded
evidence and remains in history even after later coverage succeeds.
Missing or Blocked required flows withhold overall signoff **without changing product
assertion/item verdicts**. Reports and independent checks still proceed. Screenshot-only
behavioral PASS is not complete video delivery. Scenario A and archives without the policy
marker keep their prior rendering/gates; never retrofit sealed reports.
- **`results.json`** and **`artifact-manifest.json`**: the structured record and
  integrity inventory. Mandatory integrity validation covers **the HTML report and Markdown trace**, results,
  the journal, input snapshots and every referenced artifact. The manifest records `DetailsPath`
  as well as `ReportPath`; the exporter returns `Details` as well as `Report`.
- **`statistics.json`**: the required structured statistics for new runs, collected under
  [the statistics contract](#agent-origin-execution-statistics) and registered as evidence
  before final export. The recorder loads the latest registered JSON, validates its hash
  and run identity, and includes it as `ExecutionStatistics` in the exported state.
  **`report.html` displays the module summary, agent tool distribution and per-case table
  inline under expandable Execution statistics**; a raw JSON link is supplementary. A separate `statistics.md` is not required.
  Neither the exporter nor renderer scans session logs or expands helper-internal calls.

The renderer is a definitions-only script using PowerShell 7's built-in Markdown converter
for its own escaped supplementary sections (no additional packages):
`scripts\pt-verification-render.ps1`. Its exact API is:

```powershell
ConvertTo-PtVerificationHtml -State $state -DetailsName details.md `
    -ResultsName results.json -ManifestName artifact-manifest.json
```

It accepts a `Get-PtReportState` object or a previously exported `results.json` object and
returns **one HTML string**, without reading the live machine, reading artifact files,
writing files, or changing state/signoff gates. The caller supplies the output basenames,
including partial-export prefixes. Render paths as URL paths; escape text and link destinations
without rewriting descriptions or evidence claims. Synthetic infrastructure acceptance must
say **not a product signoff**. Never invent a date, build, assertion or no-friction conclusion.
Current exported states carry the loaded statistics, so the same pure renderer can reproduce
their inline tables. An older exported state with only artifact references must be reloaded
through `Get-PtReportState` to display the JSON data; otherwise it explicitly reports that
statistics are unavailable in the supplied state. Do not modify the original archive.

`ConvertTo-PtVerificationSummary` remains the legacy Markdown API. New exports do not write
`report.md`; their `Report` return value and manifest `ReportPath` point to `report.html`
(with the existing unique prefix for partial exports). Archive validation follows manifest
paths and continues to support historical Markdown reports. Never rename, replace or rescore
sealed reports; render an old `results.json` only into a separate sample/review location.

Keep history visible in the compact view: report attempt, Diagnostic and correction/invalidation
counts and link to details. Full details expose `<a id="item-<Id>"></a>` before each item and
the `Pre-flight`, `Cleanup performed` and `Retrospective` headings as stable link targets.

**Restoration is scoped, not inferred.** Use the current restoration projection when supplied;
for older results, select the last **Normal Cleanup** attempt ID and only its receipts. An
earlier PASS never fills a missing latest receipt. Display current **PASS / BLOCKED / MISSING**,
the current receipts' original verdicts/reasons, and the count of historical unsuccessful
receipts separately. Historical FAIL/BLOCKED receipts remain in details; their presence is not
a statement that current restoration failed. A current PASS proves only the receipt's stated
comparisons, not broader state equality. Keep the supplied signoff and its reasons unchanged,
even when an older result's withheld-signoff explanation refers to historical cleanup failures.

Run the portable offline acceptance without product/desktop interaction:

```powershell
& .\scripts\tests\Test-PtCompactReport.ps1 -Workspace C:\temp\compact-report-new
& .\scripts\tests\Test-PtHtmlReport.ps1 -Workspace C:\temp\html-report-new
```

Each workspace must be new. Both accept optional `-ArchivedResults <results.json>` for read-only
sample rendering. The legacy compact test exercises the authentic
27-item/111-child reference case read-only; optional `-OriginalReport <report.md>` additionally
compares sizes. Require all descriptions and children to remain present, compact output at most
200 KiB, and output less than 30% of the original report when supplied. The test writes samples
only under its workspace, never into the archive; a sample alone is not a complete signed-off
export.

## §A — Per-item table in details.md (one per checklist item)

```markdown
## Item L<line_num> — <verbatim description from the module's checklist> — **<PASS|FAIL|BLOCKED|SKIPPED>** <emoji>

**Admin**: <NO|YES>  |  **Clarity**: <CLEAR|VAGUE-*|REWRITTEN>  |  **Category**: <PASS: verification method (free text)  ·  FAIL: cause = product | checklist-stale | checklist-ambiguous  ·  BLOCKED: a BLK-* reason  ·  SKIPPED: SKIP-ADMIN | SKIP-POLICY>

### Verification steps performed

| # | Step | winapp / probe commands | Evidence / result |
|---|---|---|---|
| 1 | <what step 1 does> | `<exact command>`<br>`<another command if multiple>` | <what you observed; reference artifact filename> |
| 2 | <what step 2 does> | `<command>` | <evidence>; screenshot: `artifacts/L<line>/step-02-<name>.png` |
| 3 | ... | ... | ... |

### Artifacts produced
- `artifacts/L<line>/step-01-<name>.png` — <one-line description>
- `artifacts/L<line>/step-02-<name>.txt` — full inspect dump
- ...

### Verdict reasoning
- ✅ <assertion 1 that PASSed, with reference to the line of code / settings key / log line that proves it>
- ✅ <assertion 2>
- ❌ <if BLOCKED, the specific obstacle: "BLK-HARDWARE because MWB needs 2 physical PCs; this session has 1 ([System.Windows.Forms.Screen]::AllScreens.Count = 1)">

### Caveats (optional)
- <Any deviation from the user-documented flow, e.g. "Tested via settings.json write rather than UI checkbox because SelectionItemPattern.Select clobbers other selections in ListView.">
```

## §B — Exhaustive details summary (write LAST, after all per-item tables)

This is the full-trace template, not a requirement to duplicate step tables in `report.html`.
The compact view follows the contract above and links to these sections.

```markdown
# <Module> verification report — <YYYY-MM-DD HH:MM>

## Summary
- **PASS**: <n>  ·  **FAIL (product)**: <n>  ·  **FAIL (checklist)**: <n>  ·  **BLOCKED**: <n>  ·  **SKIPPED**: <n>  ·  **Total**: <n>  ·  **PASS%**: <n>
- **Top blocker categories**: <category>: <count>, <category>: <count>, ...
- **Items needing follow-up**: L<line> (<reason>), L<line> (<reason>), ...
- **State mutations performed + restored**: <count> settings.json edits restored, <count> registry keys removed, <count> fixture files deleted

## Pre-flight
- IsAdmin: <true|false>
- PT runner: PID=<n> Elevated=<true|false>
- <Module> settings file: <path> (exists=<true|false>)
- Interactive desktop: ForegroundOk=<true|false>  ShellComOk=<true|false>

## Items
<all per-item tables here, in line_num order>

## Cleanup performed
- <list of every restore action taken>

## Execution statistics
<inline module totals, agent tools and per-case execution table; no click-through required>

## Retrospective (self-reflection on the run — write LAST)
<Per §G. If the whole run was frictionless, write exactly: **Everything was smooth — no friction encountered.**>
```

## §C — Required rules for step tables in details.md

1. **Every `winapp ui ...` command goes in the "winapp / probe commands" cell, verbatim, in backticks**, including `-w <hwnd>` / `-a <appId>` arguments and full selector strings. Reviewers will paste these into their own shell to reproduce.
2. **Every visual-evidence path goes in the "Evidence" cell** of its producing step, formatted as `screenshot: artifacts/L<line>/step-NN-<name>.png` or `video: artifacts/L<line>/step-NN-<name>.mp4`. Use links, not embedded media inside table cells.
3. **If a step has multiple commands**, separate them in the same cell with `<br>` so they render as one cell with multiple lines.
4. **PowerShell scriptlets > 3 lines**: write them to a separate `.ps1` in the artifacts folder and reference as ``script: `artifacts/L<line>/step-NN.ps1` `` in the cell. Keep the table cell to 1-3 lines.
5. **`—` (em dash) is allowed for non-CLI steps** like "Read sign-off entry + diff", "Create validation folder", "Cleanup notepad". Don't fabricate a command for steps that were purely cognitive or file-system level.
6. **Numbered steps must be contiguous** (1, 2, 3, ...). Don't skip numbers.
7. **Match evidence to the assertion.** For a new Scenario A module checklist, the item passes
   when all its assertions have reviewed Normal PASS results. Do not require an extra screenshot
   or video just because the item is user-visible. For example, use process counters for memory
   use and inspect the actual rendered pane for a theme claim; a saved theme setting alone does
   not prove its appearance. **Scenario B is unchanged:** user-visible PASS items require
   Normal visual evidence, and required PR video flows need reviewed video from a completed
   Normal producing step. See [PR visual evidence](visual-evidence.md).

### Recorded-report rules

- Record **every** winapp command, including discovery, diagnostics and helper-internal
  probes, through the ambient attempt integration described in [Recorded execution](recorder-reference.md#recorded-execution).
  Preflight/cleanup use non-item contexts. Preserve the executed script version, resolved
  command, raw outputs/errors, timestamps, duration and unique artifact paths for each step.
- Retain **Normal and Diagnostic attempts separately**. A restart-recovered diagnostic
  PASS does not prove normal reopen. Normal product/checklist failures remain failures
  in that run; command completion/exit zero never assigns a product verdict.
- Select results per assertion, not per whole scenario. Only an attempt addressing that
  assertion can replace its result; a partial continuation leaves unrelated coverage intact.
  Delayed review is not a new execution. Keep source attempt/judgment IDs in structured
  results and details, and preserve pending review rather than reusing an older PASS.
- Show every registered child as **PASS / FAIL / BLOCKED / SKIPPED / NOT-OBSERVED**, with its reason
  and evidence, even under a failing parent. Missing observations cannot produce
  item PASS. Without a recorded failure, unfinished assertions leave the item **BLOCKED**,
  while an item whose assertions are all **SKIPPED** (`SKIP-ADMIN` or `SKIP-POLICY`) rolls up to
  **SKIPPED** (still withholding full sign-off). The HTML overview KPI cards report **checklist-item**
  counts (`PASS / FAIL / BLOCKED / SKIPPED`), while keeping assertion totals in the summary line and
  detail view. In Scenario A, an execution error or pending closeout remains visible and can withhold run
  signoff, but cannot turn an all-PASS item into **BLOCKED**. `BLK-INCOMPLETE` (missing coverage)
  and `BLK-INFRASTRUCTURE` (driver/recorder obstacle) are not product defects. These categories
  supplement, rather than replace, the existing environment/hardware BLOCKED reasons.
  Explicit child `BLOCKED / BLK-INCOMPLETE` is supported for unfinished coverage;
  `NOT-OBSERVED / not-observed` remains distinct. Neither establishes an infrastructure
  root cause. Describe proven test bugs as test bugs in the reason and retrospective;
  do not relabel a wrong selector, return-property misuse or recursive serialization as
  merely unclear documentation. Unexplained errors remain untriaged until evidence
  separates test defects from unavailable external conditions.
- An unmet condition is a stated execution/observation limitation, not an "optional"
  assertion. Unfinished work is not a product FAIL. Do not omit either from the inventory.
  New reports need no Required column; historical `Required=false` values, if present,
  are labeled as legacy metadata rather than offered as a current configuration. Current
  calculations include every declared assertion, even when reading an older inventory.
  Never rewrite an existing archived report to apply these rules retrospectively.
- Include **BITS**, explicit cleanup/restoration receipts and **Signoff: APPROVED or
  WITHHELD** in the summary. Withhold signoff for failed, blocked, unobserved or incomplete
  coverage, execution/cleanup errors, missing evidence or unrecorded restoration.
- Use the latest complete Normal Cleanup scope to judge restoration. Historical failures
  remain in the trace but do not veto a later verified full recovery. One current PASS
  cannot hide another current FAIL/BLOCKED, and old receipt imports are not fresh evidence.
- Never overwrite a screenshot or script revision. Associate screenshots with their
  producing step and Normal-path assertion. Synthetic fixtures are labeled and cannot
  substantiate a product signoff.
- When literal pipes/backticks/newlines would break the table, use safely encoded code
  spans and line breaks plus a link to the **unchanged raw command/script artifact** for
  copy/paste. Keep raw output outside Markdown. The structured results retain verbatim
  descriptions, observations and Unicode text.
- Export the mandatory full inventory, machine-readable results and artifact manifest.
  Validate every referenced file and SHA256, including **report.html and details.md** and input
  snapshots, before accepting the report and again after moving the whole workspace. A missing/corrupt artifact
  invalidates the export; an interrupted step remains explicitly incomplete.

## §D — Reporting style

- Be specific. "Verified via UIA inspect returned `itm-calculator-XXXX`" beats "verified UIA".
- Include exact UIA selectors, log line text, settings.json keys, and screenshot filenames so the user can audit.
- For BLOCKED items, the 1-sentence reason should name **what specifically blocks**, e.g.:
  - "BLK-HARDWARE: requires 2nd monitor; session has 1 (verified via `[System.Windows.Forms.Screen]::AllScreens.Count`)."
  - "BLK-DRAG-REQUIRED: synthetic mouse drag insufficient for FZ snap-and-drag; needs real cursor motion."
  - "BLK-ENV: SendInput returned ACCESS_DENIED (5) because Session $agentSession ≠ console Session $consoleSession. See `references/environment-setup.md`."
  - "BLK-EXTERNAL-APP: requires real OpenAI API key; no key provisioned in test env."

## §E — Reporting anti-patterns (extra strict)

- Do NOT collapse multiple probe commands in **details.md** into a single English sentence like "verified via UIA". List every `winapp ui ...` command verbatim in a step row. The compact view links to this trace instead of duplicating it.
- Do NOT skip the **details.md** step table for "trivial" items. Even a 1-step item (e.g. "Get-PtModuleSettings shows expected flag") gets a 1-row table.
- Do NOT write screenshot references as `![alt](path)` inside table cells (GitHub renders markdown images poorly in cells). Write them as plain text path: `screenshot: artifacts/<ItemId>/step-NN-<name>.png`.
- Do NOT use "the test passed" as a screenshot caption — describe what's visible (e.g. "Settings page with FZ template grid showing 7 templates").
- Do NOT reference screenshots that you didn't actually capture. The final wrap-up `Test-Path` loop (see `references/pre-flight.md` §Final wrap-up step 3) will catch missing files; failing that check means the report is invalid.
- Do NOT cite source code line numbers (e.g. `CharacterMappings.cs:273`) without having actually read that line. If you cite source, the path must be real and the line number must contain what you claim.

## §F — Example details.md item

```markdown
## Item QA-ARROWS — Activate Quick Accent (held letter + arrow/Space) on a character, verify accents popup — **PASS** ✅

**Admin**: NO  |  **Clarity**: CLEAR  |  **Category**: drove full UIA flow + asserted accents popup

### Verification steps performed

| # | Step | winapp / probe commands | Evidence / result |
|---|---|---|---|
| 1 | Locate Settings window | `winapp ui list-windows --json` | `hwnd=263304`, `PowerToys.Settings` PID 31740 |
| 2 | Navigate to Quick Accent + expand language flyout | `winapp ui invoke QuickAccentNavItem -w 263304`<br>`winapp ui invoke btn-choosecharacter-1c4d -w 263304` | Page loaded; flyout expanded |
| 3 | Enumerate language list + screenshot | `winapp ui inspect btn-choosecharacter-1c4d -w 263304 --depth 5`<br>`winapp ui screenshot -w 263304 -o "artifacts/QA-ARROWS/step-03-language-list.png"` | 38 spoken + 6 special languages, alphabetic. screenshot: `artifacts/QA-ARROWS/step-03-language-list.png` |
| 4 | Single-language (French) popup test | `winapp ui invoke itm-french-1cac -w 263304`<br>`winapp ui inspect characters -w <popupHwnd> --depth 3`<br>`winapp ui screenshot -w <popupHwnd> -o "artifacts/QA-ARROWS/step-04-popup-FR-E.png"` | Popup chars for **E** = `é è ê ë €` (5), matches `FR.VK_E` in `CharacterMappings.cs`. screenshot: `artifacts/QA-ARROWS/step-04-popup-FR-E.png` |
| 5 | Restore baseline | — | settings.json reverted to `selected_lang="ALL"` |

### Artifacts produced
- `artifacts/QA-ARROWS/step-03-language-list.png` — Settings page with expanded language flyout
- `artifacts/QA-ARROWS/step-03-language-list.txt` — full UIA inspect dump of the list
- `artifacts/QA-ARROWS/step-04-popup-FR-E.png` — Popup with French only: `é è ê ë €`

### Verdict reasoning
- ✅ Popup characters match `CharacterMappings.cs` entries exactly (5/5 for FR.VK_E)
- ✅ Popup appeared within 500ms of hold-A; no crash
- ✅ Language list ordering is alphabetic by localized name
```

## Agent-origin execution statistics

For every new module run, collect agent-origin execution statistics using
`scripts\pt-agent-statistics.ps1` (`Add-PtAgentExecutionStatistics`) inside the template's
`-Report` callback before `Complete-PtVerificationRun`. Do not write a run-local session-log
parser or open a second Cleanup attempt just to attach statistics.

- **Boundary:** count only the closed **Task 1** execution segment(s) (preflight through the
  final cleanup cutoff) and exclude Task 2 reporting/export/archive calls. For recovery separated
  by reporting, pass multiple ordered, nonoverlapping `ExecutionSegments`.
- **Privacy & integrity:** raw tool arguments, command text, and stdout/stderr payloads must
  never be copied into `statistics.json`. The exporter validates the registered JSON hash and
  run ID and renders module totals, agent tool counts, and per-case metrics inline in `report.html`.
- **Unavailability:** if session logs or attribution are unavailable, report partial/unavailable
  coverage explicitly rather than fabricating zeroes or modifying sealed historical archives.
### Report callback

Pass this block as `-Report` to the template for a continuous run. Supply the executing
agent's authorized session log, its verified session ID and any known outer entry call IDs.
The helper registers the sanitized statistics artifact; do not scan other sessions or
write a separate extractor. For recovery separated by reporting, supply distinct execution
segments instead of counting the intervening reporting time.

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

If reporting fails after cleanup, repair only this reporting step in the unsealed run.
Never fabricate missing counts, start another cleanup attempt merely to attach statistics,
or repeat the product interaction to fix the report.

## §G — Retrospective (self-reflection)

After the run, reflect on the **process** (not the product) so the skill itself gets better over time. **If nothing slowed you down, write exactly one line: `Everything was smooth — no friction encountered.`** Otherwise, list each friction as a row and assign a source + severity.

```markdown
## Retrospective

| # | Friction (what slowed you / what was wrong) | Source | Severity | Cost | Suggested fix |
|---|---|---|---|---|---|
| 1 | <concrete description — what you expected vs what happened> | <one source tag below> | <HIGH/MED/LOW> | <~min wasted · N attempts> | <the doc line / helper function / tool behavior to change> |
```

**Source** — classify each friction into exactly one bucket so the right owner can fix it:

| Source tag | Meaning |
|---|---|
| `SKILL-UNCLEAR` | This skill's `SKILL.md` / `references/pre-flight.md` / module profile guidance was missing, ambiguous, or wrong. |
| `WINAPP-TOOL-BUG` | The `winapp` CLI itself misbehaved (crash, wrong output, flag not honored) — a product defect in the tool. |
| `WINAPP-DOC-UNCLEAR` | `references/winapp-ui-testing.md` was unclear/incorrect about how to use the tool (the tool worked; the docs misled you). |
| `HELPER-FLAW` | A shipped `scripts/*.ps1` had a logic bug, bad default, or wrong assumption. Name the function. |
| `PT-PRODUCT` | A PowerToys behavior/quirk made driving hard (distinct from a product **FAIL** — this is friction, not a checklist failure). |
| `CHECKLIST` | The checklist item itself was wrong/stale/ambiguous (e.g. describes a renamed or removed control). Note: this usually *also* produces a `FAIL (cause: checklist-*)` verdict on the item; log it here too so the checklist owner sees it as a process-improvement signal. |
| `ENVIRONMENT` | RDP/session/desktop/elevation friction not already covered by `references/environment-setup.md`. |

**Severity** — judge by *impact on future agents*, not just yourself:
- **HIGH** — most agents will hit it; blocks progress or wastes >10 min, or you needed a non-obvious workaround.
- **MED** — many agents may hit it; cost a few minutes or 2-3 retries; workaround exists once known.
- **LOW** — edge case or cosmetic; <1 min; noted for completeness.

**Cost** — be concrete: approximate minutes wasted **and** number of attempts (e.g. `~8 min · 3 attempts`). This is the raw signal for prioritizing skill fixes.
Use the execution statistics below to identify expensive cases and repeated agent actions.
Separate measured intervals from estimated wasted time; call counts alone do not establish
whether the cause was the product, driver, reporting or environment.

**Suggested fix** — point at the specific artifact to change: a doc line/section, a helper function name, or a `winapp` behavior to file. Vague reflections ("docs could be clearer") are not actionable — cite the line.

Example:
```markdown
## Retrospective

| # | Friction | Source | Severity | Cost | Suggested fix |
|---|---|---|---|---|---|
| 1 | `winapp ui inspect --depth 7 -w $hwnd` threw "Cannot bind argument" until I moved `-w` after `--depth`. | `WINAPP-TOOL-BUG` | MED | ~6 min · 3 attempts | Already noted in pitfall #8, but the tool should parse flag order — file against winapp. |
| 2 | SKILL.md §2.A says "wait 4s debounce" but PowerRename needed a full `Restart-PtRunner`; the module-owned-file note (pitfall #12) wasn't cross-linked from §2.A. | `SKILL-UNCLEAR` | HIGH | ~12 min · 4 attempts | Add an explicit "shell-ext modules → see pitfall #12" pointer inside §2.A. |
```
