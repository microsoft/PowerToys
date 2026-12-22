# PowerToys verification references — layout & authoring guide

This directory holds all documentation consumed by the `powertoys-verification` skill.

## Directory layout

| Folder | Contents | When to read |
|---|---|---|
| [`scenarios/`](scenarios/index.md) | Scenario router (`index.md`) and Scenario B PR validation workflow (`pr-validation.md`) | Step 0 of every run |
| [`guides/`](guides/pre-flight.md) | 18 shared operational guides (pre-flight, winapp toolchain/UIA, recording, reporting, session safety, visual evidence, fixtures, clipboard, shortcuts, lifecycle, etc.) | Before execution and on demand per capability |
| [`modules/`](#module-profile-catalog) | 22 per-module verification profiles (`<module>.md`) | Only the profile matching the module under test |
| [`release-checklist/`](release-checklist/index.md) | 22 Scenario A release checklists (`<module>.md`) + index (`index.md`) | Scenario A runs only (parsed directly by `Import-PtAssertionInventory`) |

---

## Module profile catalog

Read only the profile for the module under test. The [checklist index](release-checklist/index.md)
defines what to verify and lists the current scenario and assertion counts. The profile
explains how to operate the module, observe the results, and restore state. Neither a
profile nor a checklist establishes live coverage or product sign-off.

If a profile is missing, use the [shared techniques](../SKILL.md) and runtime discovery.
Verification does not automatically maintain profiles or helpers. Keep discoveries,
limitations, and run-local drivers in the archive until maintenance is separately requested.

| Module | Profile | Focus |
|---|---|---|
| Advanced Paste | [advanced-paste.md](modules/advanced-paste.md) | Clipboard transforms, history, providers and custom actions |
| Always On Top | [always-on-top.md](modules/always-on-top.md) | Pin state, native windows and composed captures |
| Awake | [awake.md](modules/awake.md) | Settings, tray, CLI and power-state observations |
| Color Picker | [color-picker.md](modules/color-picker.md) | Sampling, history, editor and format settings |
| Crop And Lock | [crop-and-lock.md](modules/crop-and-lock.md) | Mode events, selector lifetime and physical drag |
| Environment Variables | [environment-variables.md](modules/environment-variables.md) | Standard-user UI checks, private reads and guarded rollback |
| FancyZones | [fancyzones.md](modules/fancyzones.md) | Editor, overlays, placement, persistence and recovery |
| File Locksmith | [file-locksmith.md](modules/file-locksmith.md) | Shell entry, locking processes and elevation |
| Hosts File Editor | [hosts-file-editor.md](modules/hosts-file-editor.md) | Owned entries and conflict-aware file restoration |
| Image Resizer | [image-resizer.md](modules/image-resizer.md) | Explorer selection, options and output files |
| Keyboard Manager | [keyboard-manager.md](modules/keyboard-manager.md) | Editors, input fixtures and dual-store restoration |
| New+ | [new-plus.md](modules/new-plus.md) | Menu registration, templates and creation |
| Peek | [peek.md](modules/peek.md) | Explorer activation and preview surfaces |
| Power Display | [power-display.md](modules/power-display.md) | Monitor identity, independent hardware readings and profiles |
| PowerRename | [power-rename.md](modules/power-rename.md) | Shell entry, rename preview and file changes |
| PowerToys Settings | [settings.md](modules/settings.md) | Main and secondary windows, Quick Access and hide versus exit |
| Quick Accent | [quick-accent.md](modules/quick-accent.md) | Held input, character drafts, guide and usage history |
| Registry Preview | [registry-preview.md](modules/registry-preview.md) | Editor, Regedit, external documents and Welcome |
| Shortcut Guide | [shortcut-guide.md](modules/shortcut-guide.md) | Quick Access, activation, taskbar routing and app manifests |
| Text Extractor | [text-extractor.md](modules/text-extractor.md) | OCR fixtures, preferences and cache restoration |
| Workspaces | [workspaces.md](modules/workspaces.md) | Application fixtures, capture, editing and launch |
| ZoomIt | [zoomit.md](modules/zoomit.md) | Hosted modes, input, recording and hardware constraints |

---

## Authoring a module profile (`references/modules/<module>.md`)

A module profile explains **how** to operate, observe, troubleshoot, and restore a PowerToys module. Fixed test inputs and pass/fail expectations belong in the module's checklist, not in the profile.

### File naming

- One file per module: `references/modules/<module>.md` in lowercase `kebab-case` (for example `color-picker.md`, `file-locksmith.md`, `new-plus.md`), matching the corresponding checklist filename in `references/release-checklist/<module>.md`.
- Register every new or renamed profile in the [Module profile catalog](#module-profile-catalog) above.

### Required headings (in order)

Omit a section only when genuinely inapplicable (for example, a module with no module-owned fixtures).

1. **`## Module facts`** — PowerToys module key, settings/log paths, runtime executable/host identity, activation model, and lifecycle class (`Resident`, `RunnerHosted`, or `OnDemand`). Distinguish shipped defaults from live settings.
2. **`## Entry paths`** — Supported ways to drive the module (UI controls, Named Events, CLI, Explorer context menu, physical chords) and what each proves. Note explicitly that a Named Event does not verify a physical hotkey binding.
3. **`## UI state-transition map`** — State table using the exact columns below, one destination per row. Treat readiness as surface identification, not a passing verdict:
   ```markdown
   | Current state | Trigger / condition | Next state | State landmarks |
   |---|---|---|---|
   ```
4. **`## Control locator and interaction index`** — Group controls by actual UI surface (Settings page, overlay/editor window, secondary dialog). State common window/page prerequisites once above each table, using:
   ```markdown
   | Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
   |---|---|---|
   ```
   - Require one unique, current match; describe runtime discovery for volatile or localized controls.
   - Distinguish UIA `AutomationId` values from XAML resource keys (`x:Uid`) and `settings.json` keys.
   - Document commit/cancel behavior and when to re-resolve after transitions.
5. **`## How to observe the results`** — Independent UI, storage, pixel, and runtime evidence boundaries and what each can and cannot establish.
6. **`## Troubleshooting`** — Concrete symptoms, safe recovery steps, and interpretation boundaries.
7. **`## Fixtures and restoration`** — Resource inventory declaring ownership (`Owned` vs `Borrowed`), lifetime, original baseline capture, indirect writes (such as usage caches or module-owned JSON files), cleanup phase dependencies, and final readback checks.
8. **`## References`** — Relative links to shared guides under `../guides/` (for example `../guides/session-safety.md`, `../guides/explorer-context-menu-flow.md`) and PowerToys source citations (`src/...` file + symbol) for non-obvious behavior.

### Profile boundaries

- Do **not** embed run verdicts, screenshots, build-specific observations, or per-item pass/fail expectations in a profile; those stay in the run archive or checklist.
- Do **not** duplicate shared guides — link to `../guides/<guide>.md` instead.
- Keep inline PowerShell snippets short and limited to non-obvious sequences.

---

## Authoring a release checklist (`references/release-checklist/<module>.md`)

A release checklist defines **what** Scenario A verifies. It is both human-readable and **machine-parsed directly** by `Import-PtAssertionInventory` in [`scripts/pt-verification-report.ps1`](../scripts/pt-verification-report.ps1).

### File naming & document sections

- One file per module: `references/release-checklist/<module>.md` in lowercase `kebab-case`, matching `references/modules/<module>.md`.
- Recommended top-level flow:
  1. `# <Module> - PowerToys release checklist`
  2. `## Legend` — explains `[ADMIN: NO|YES]`, `[ID: ...]`, and any optional `[CLARITY: ...]` tags used in the file.
  3. `## Fixtures & conventions` — shared setup, fixture files, preservation scope, and link to `../modules/<module>.md`.
  4. `## <Module> (<N> items)` — grouped under `### <Functional category>` headings.

### Machine-enforced parser contract (`Import-PtAssertionInventory`)

Every checklist is LF-normalized (`\r\n` → `\n`) before hashing and parsed strictly as follows:

1. **Scenario blocks** — Each scenario starts at column 0 with `- [ ] ` and runs until the next `- [ ] `, `## `, `### `, or end of file. A checklist must contain at least one scenario.
2. **Scenario header syntax (required exact match):**
   ```markdown
   - [ ] **<Title>** [ID: <ScenarioId>] [ADMIN: NO|YES]
   ```
   Optionally append `[CLARITY: CLEAR|REWRITTEN|VAGUE-<TAG>]` (where `<TAG>` matches `[A-Z0-9-]+`; omitted defaults to `CLEAR`). Any missing `[ADMIN: NO|YES]` tag or malformed header throws a parse error.
3. **Multi-assertion scenarios (inline child sub-bullets):**
   - Declare each required child assertion on its own line with **exact 2-space indentation**, bold ID, colon, and space:
     ```markdown
       - **<ChildId>**: <Independent pass/fail expectation.>
     ```
   - Multi-line descriptions are joined with single spaces until the next `  - **`, a blank line, or end of block.
   - When one or more child sub-bullets are present, **only** those child IDs become the scenario's required assertions.
4. **Single-assertion scenarios (no child sub-bullets):**
   - Omit `  - **...**:` bullets; the parser automatically emits one assertion with ID `<ScenarioId>.behavior` whose description is the scenario body prose below the header.
5. **Global uniqueness & non-empty text:**
   - All scenario IDs must be unique (case-insensitive) within the checklist.
   - All assertion IDs (explicit child IDs and implicit `<ScenarioId>.behavior` IDs) must be **globally unique** (case-insensitive) across the entire checklist, and every description must be non-empty.

### Minimal checklist example

```markdown
# Example Module - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage.
- `[ADMIN: YES]` - requires an elevated session (auto-recorded as `SKIP-ADMIN` when non-elevated).
- `[ID: ...]` - stable scenario identifier.

## Fixtures & conventions

- Preserve `%LOCALAPPDATA%\Microsoft\PowerToys\ExampleModule\settings.json` before mutations.
- See [Example Module profile](../modules/example-module.md) for control locators and cleanup.

## Example Module (2 items)

### Core flows

- [ ] **Single-assertion scenario** [ID: EX-OPEN] [ADMIN: NO]
  Trigger the module via its default shortcut. Confirm the window opens with the expected title and closes cleanly via Escape.

- [ ] **Multi-assertion scenario** [ID: EX-MODES] [ADMIN: NO]
  Verify both activation modes independently and confirm persistence after reopening Settings.
  - **EX-MODES-A**: Mode A activates on trigger A and ignores trigger B.
  - **EX-MODES-B**: Mode B activates on trigger B, ignores trigger A, and persists after reopening Settings.
```

---

## Validation & registration checklist

After creating or editing any module profile or release checklist:

1. **Validate checklist parsing and get exact counts:**
   ```powershell
   $skill = '<PT-repo>\.github\skills\powertoys-verification'
   . "$skill\scripts\pt-verification-report.ps1"
   $inv = Import-PtAssertionInventory -ChecklistPath "$skill\references\release-checklist\<module>.md"
   [pscustomobject]@{
       Scenarios  = $inv.Items.Count
       Assertions = ($inv.Items | ForEach-Object Assertions).Count
       Hash       = $inv.Hash
   }
   ```
2. **Update the indexes:**
   - Update [`release-checklist/index.md`](release-checklist/index.md) with the exact `Scenarios / required assertions` count.
   - Update the [Module profile catalog](#module-profile-catalog) in this file if adding or renaming a profile.
3. **Register new modules in the template (new modules only):**
   - Add the module key to `$inventoryKey` in [`templates/verification-run.ps1`](../templates/verification-run.ps1) (and to `$profileKey` if the module enforces aligned `ResourcePlan`/`CleanupPlan` wiring).
4. **Verify relative links:** confirm every relative link in the edited `.md` file resolves to an existing file on disk.
