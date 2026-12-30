# Peek - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable scenario identifier; retain every required child/input observation.

## Fixtures & conventions

- **Opening Peek**: select a file in Explorer and press **Ctrl+Space** (default); Peek opens a window
  titled **`<file> - Peek`**.
- **Routine fixture**: one owned previewable file with a known default app. Automated content,
  unsupported metadata and concurrent CLI fixtures are maintained with their tests/profile.
- Preserve module settings, shortcut, pin/placement state and original windows. Track owned Peek,
  Explorer and default-app windows separately; do not close a user's shared app after an Open with action.
- See the [module profile](../modules/peek.md) for control interaction and restoration mechanics.
- **Routine manual work: 2 scenarios / 2 assertions** for shortcut rebinding and Enter from
  normal preview focus. The original **18 assertion IDs remain accounted for**: sixteen use the
  profile's [automated evidence mapping](../modules/peek.md#manual-work-substitution-gate), two
  are below. Missing, skipped, failed or mismatched automated
  evidence is **not verified**; obtain appropriate evidence or report it open/failed, rather
  than silently treating a test's existence as a pass. It does not create mandatory manual work.
- The profile retains the original scenario IDs, actions and UIA recipes as **optional
  diagnostics**, not release checkboxes or required fallbacks. Use assertion-bearing lower
  tests and relevant desktop observations from matching bits/platform; a suite name or
  historical pass alone is not evidence. A report containing only the two parsed assertions
  is not complete Peek coverage.
- Run the relevant `Peek.Common.UnitTests`, `Peek.UI.UnitTests`, `Peek.FilePreviewer.UnitTests`
  and `UITestAutomation.UnitTests` plus the five desktop cases as described in the profile.
  Routing/placement requests alone do not prove rendering, real pin state, Shell selection,
  focus or hotkeys. The profile accounts for the complete original IDs and diagnostic
  observations without changing the shared checklist parser.
- Markdown's actual prepared H1/strong/list HTML and shipped styles plus a visible real heading
  cover Peek's formatting/integration responsibility, not WebView conformance. The image golden
  comparisons and native two-size pin witness plus placement-policy tests cover image/pin
  behavior; a particular 200×150 bitmap and third image are incidental permutations, not gaps.
  PDF/HTML URI/bytes/modes have independent lower tests. Rendering requires the same desktop
  journey to observe the PDF page marker and zoom control, and the styled HTML fixture heading.
  Pending a matching live pass, report those assertions open or perform the profile's live checks.
  The folder test's three real direct CLI processes cover concurrent document ownership and exact
  unsupported metadata/visible icon, with normal exit and appended-log checks. The original
  folder-type assertion alone does not prove unsupported metadata.

## Peek (2 items)

### Activation

- [ ] **Change the activation shortcut** [ID: PEEK-REBIND] [ADMIN: NO]
  **Change the activation shortcut** — In Settings → Peek, change the activation shortcut (e.g. `Ctrl+Space` → `Ctrl+Shift+Space`). After the change takes effect (the runner re-registers the hook — it is **not** hot-reloaded), confirm the **new** chord opens Peek and the **old** chord no longer does. Restore the original shortcut afterward.

### Open with

- [ ] **Open the previewed file with Enter** [ID: PEEK-OPEN-ENTER] [ADMIN: NO]
  Open the owned file in Peek and keep its normal preview focus; do not click or focus the Open With
  button first. Press **Enter** and verify that the associated app opens the exact file, not just
  that an app window appears.
