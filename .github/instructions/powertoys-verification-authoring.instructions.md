---
description: 'Authoring format, parser rules, and validation steps for powertoys-verification module profiles and release checklists'
applyTo: '.github/skills/powertoys-verification/references/modules/*.md, .github/skills/powertoys-verification/references/release-checklist/*.md'
---

# PowerToys Verification – Module Profile & Checklist Authoring

Guidelines for creating or updating module verification profiles (`references/modules/<module>.md`) and Scenario A release checklists (`references/release-checklist/<module>.md`) for the `powertoys-verification` skill.

## Naming & Separation of Concerns

- Use one file per module in lowercase `kebab-case` (for example `color-picker.md`, `file-locksmith.md`, `new-plus.md`), matching across both `references/modules/<module>.md` and `references/release-checklist/<module>.md`.
- Keep **how** to drive, observe, troubleshoot, and restore a module in the **module profile**.
- Keep **what** Scenario A verifies (fixed inputs and pass/fail expectations) in the **release checklist**.
- Do not embed run verdicts, screenshots, or build-specific observations in either file; keep run evidence in the verification archive.
- Link shared operational guides under `../guides/<guide>.md` instead of duplicating them.

## Module Profile Format (`references/modules/<module>.md`)

Use these headings in order. Omit a section only when genuinely inapplicable (for example, no module-owned fixtures):

1. **`## Module facts`** — PowerToys module key, settings/log paths, runtime executable/host identity, activation model, and lifecycle class (`Resident`, `RunnerHosted`, or `OnDemand`). Distinguish shipped defaults from live settings.
2. **`## Entry paths`** — Supported drive routes (UI controls, Named Events, CLI, Explorer context menu, physical chords) and what each proves. State explicitly when a Named Event bypasses physical hotkey bindings.
3. **`## UI state-transition map`** — One destination per row; readiness identifies a surface, not a passing outcome:
   ```markdown
   | Current state | Trigger / condition | Next state | State landmarks |
   |---|---|---|---|
   ```
4. **`## Control locator and interaction index`** — Group controls by UI surface (Settings page, overlay/editor window, secondary dialog). State shared window/page prerequisites once above each table:
   ```markdown
   | Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
   |---|---|---|
   ```
   - Require one unique, current match; document runtime discovery for volatile or localized controls.
   - Distinguish UIA `AutomationId` values from XAML resource keys (`x:Uid`) and `settings.json` keys.
   - Document commit/cancel behavior and when to re-resolve controls after transitions.
5. **`## How to observe the results`** — Independent UI, storage, pixel, and runtime evidence boundaries and what each proves.
6. **`## Troubleshooting`** — Concrete symptoms, safe recovery steps, and interpretation limits.
7. **`## Fixtures and restoration`** — Resource inventory declaring ownership (`Owned` vs `Borrowed`), lifetime, original baseline capture, indirect writes (usage caches, module-owned JSON files), cleanup dependencies, and final readback checks.
8. **`## References`** — Relative links to shared guides under `../guides/` and PowerToys source citations (`src/...` file + symbol).

Keep inline PowerShell snippets short and limited to non-obvious sequences.

## Release Checklist Format (`references/release-checklist/<module>.md`)

Release checklists are **machine-parsed directly** by `Import-PtAssertionInventory` in `.github/skills/powertoys-verification/scripts/pt-verification-report.ps1`. Non-conforming headers or duplicate IDs throw parse errors at run startup.

### Document Structure

1. `# <Module> - PowerToys release checklist`
2. `## Legend` — explains `[ADMIN: NO|YES]`, `[ID: ...]`, and any optional `[CLARITY: ...]` tags.
3. `## Fixtures & conventions` — shared setup, disposable fixtures, preservation scope, optional layered unit-test witness table, and link to `../modules/<module>.md`.
4. `## <Module> (<N> items)` — grouped under `### <Functional category>` headings.

### Machine-Enforced Parser Contract (`Import-PtAssertionInventory`)

Every checklist is LF-normalized (`\r\n` → `\n`) before hashing and parsed strictly:

1. **Scenario blocks:** Start at column 0 with `- [ ] ` and end before the next `- [ ] `, `## `, `### `, or EOF. Every checklist requires at least one scenario.
2. **Required scenario header:**
   ```markdown
   - [ ] **<Title>** [ID: <ScenarioId>] [ADMIN: NO|YES]
   ```
   Optionally append `[CLARITY: CLEAR|REWRITTEN|VAGUE-<TAG>]` (`<TAG>` matches `[A-Z0-9-]+`; omitted defaults to `CLEAR`). Missing `[ADMIN: NO|YES]` or reordered tags fail parsing.
3. **Multi-assertion scenarios (inline child bullets):**
   - Put each child assertion on its own line with **exact 2-space indentation**, bold ID, colon, and space:
     ```markdown
       - **<ChildId>**: <Independent pass/fail expectation.>
     ```
   - Multi-line continuations collapse to single spaces until the next `  - **`, a blank line, or end of block.
   - When child bullets exist, **only** those child IDs become the scenario's required assertions.
4. **Single-assertion scenarios:** Omit `  - **...**:` bullets to emit one `<ScenarioId>.behavior` assertion automatically from the scenario body prose.
5. **Global uniqueness:** All scenario IDs must be unique (case-insensitive), all assertion IDs must be globally unique (case-insensitive) across the checklist, and every description must be non-empty.

### Good Example

```markdown
- [ ] **Explorer launch and end-to-end rename** [ID: PR-UI-LAUNCH] [ADMIN: NO]
  Invoke the real Explorer context menu on an owned two-file selection, confirm both rows load, then apply a rename and verify disk output.
  - **PR-UI-LAUNCH-SELECTION**: Explorer context menu launches PowerRename with both selected files populated via the selection pipe.
  - **PR-UI-LAUNCH-APPLY**: Search/Replace updates the preview and Apply renames both owned files on disk with contents preserved.

- [ ] **Single-assertion scenario** [ID: EX-OPEN] [ADMIN: NO]
  Trigger the module via its default shortcut and verify the window opens and closes via Escape.
```

### Bad Example

```markdown
<!-- FAILS Import-PtAssertionInventory: [ADMIN: NO] comes before title and ID uses parentheses instead of [ID: ...] -->
- [ ] **[ADMIN: NO]** (PR-UI-LAUNCH) Invoke the real Explorer context menu...
```

## Validation & Registration

Run these checks after creating or editing any module profile or release checklist:

1. **Parse the checklist with `Import-PtAssertionInventory` and verify counts:**
   ```powershell
   $skill = '.github\skills\powertoys-verification'
   . "$skill\scripts\pt-verification-report.ps1"
   $inv = Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\<module>.md"
   [pscustomobject]@{
       Scenarios  = $inv.Items.Count
       Assertions = ($inv.Items | ForEach-Object Assertions).Count
       Hash       = $inv.Hash
   }
   ```
2. **Keep indexes synchronized:**
   - Update `.github/skills/powertoys-verification/references/release-checklist/index.md` with the exact `Scenarios / required assertions` count.
   - Update the Module profile catalog in `.github/skills/powertoys-verification/references/README.md` when adding or renaming a profile.
3. **Register brand-new modules in the run template:**
   - Add the module key to `$inventoryKey` in `.github/skills/powertoys-verification/templates/verification-run.ps1` (and `$profileKey` if enforcing aligned `ResourcePlan`/`CleanupPlan` wiring).
4. **Verify relative links and LF line endings:** Ensure every relative Markdown link resolves to an existing file on disk and files use LF line endings.
