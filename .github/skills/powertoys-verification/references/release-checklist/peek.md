# Peek - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable scenario identifier; retain every required child/input observation.

## Fixtures & conventions

- **Opening Peek**: select a file in Explorer and press **Ctrl+Space** (default); Peek opens a window
  titled **`<file> - Peek`**.
- **Routine fixtures**: two distinguishable owned **PNG/JPEG** images and an **unsupported** file
  (e.g. `.xyz` of random bytes) with known file type, byte size and modified time. These same three
  files supply the concurrent CLI observations; do not preview them separately first.
  Reuse an owned file for shortcut testing.
- Preserve module settings, shortcut, pin/placement state and original windows. Track owned Peek,
  Explorer and default-app windows separately; do not close a user's shared app after an Open with action.
- See the [module profile](../modules/peek.md) for control interaction and restoration mechanics.
- **Routine manual work: 2 scenarios / 4 assertions** covering unsupported metadata,
  actual CLI/concurrency and shortcut rebinding.
  The original **18 assertion IDs remain accounted for**: fourteen use the profile's
  [automated evidence mapping](../modules/peek.md#manual-work-substitution-gate), four are below.
  Covered behavior is not repeated manually. Missing, skipped, failed or mismatched automated
  evidence is **not verified**; obtain appropriate evidence or report it open/failed, rather
  than silently treating a test's existence as a pass. It does not create mandatory manual work.
- The profile retains the original scenario IDs, actions and UIA recipes as **optional
  diagnostics**, not release checkboxes or required fallbacks. Use assertion-bearing lower
  tests and relevant desktop observations from matching bits/platform; a suite name or
  historical pass alone is not evidence. A report containing only these four parsed assertions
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
  Actual PDF/HTML URI/bytes/modes have independent lower tests plus representative real WebView
  integration; browser PDF parsing/toolbar and HTML/CSS conformance are not Peek logic.
  Unsupported metadata, direct concurrent CLI sessions and rebinding still need the observations
  below. Retire the first journey only after its implemented CLI/metadata replacement has matching
  live assertion-bearing proof; compilation or the earlier folder-type check alone is insufficient.

## Peek (2 items)

### Previewers, activation and sessions

- [ ] **CLI preview and concurrent sessions** [ID: PEEK-CONCURRENT] [ADMIN: NO]
  Launch the owned PNG directly with `PowerToys.Peek.UI.exe "<png>"`, verify its title and
  actual image, and keep it open. Launch the owned JPEG and recheck the first window's title/content.
  Launch the unsupported file, inspect its metadata/icon,
  and recheck both earlier windows. Retain the exact three owned PIDs/HWNDs and their file
  identities; a title or three generic panes is insufficient. These are the three launches
  required for CLI/concurrency, not additional image-conformance runs. Close only these
  owned windows normally after evidence capture, before testing shortcut absence.
  - **PEEK-UNSUPPORTED.behavior**: The unhandled file shows the unsupported-file view with correct File Type / Size / Date Modified and a generic icon, instead of a previewer, without crashing.
  - **PEEK-CLI.behavior**: The first direct file-path argument opens a `<png> - Peek` window previewing that exact file.
  - **PEEK-CONCURRENT.behavior**: Each later launch opens its own window and previews the correct file while all prior windows remain open and correct, with no crash/hang or fatal errors in `Peek\Logs`.

- [ ] **Change the activation shortcut** [ID: PEEK-REBIND] [ADMIN: NO]
  **Change the activation shortcut** — In Settings → Peek, change the activation shortcut (e.g. `Ctrl+Space` → `Ctrl+Shift+Space`). After the change takes effect (the runner re-registers the hook — it is **not** hot-reloaded), confirm the **new** chord opens Peek and the **old** chord no longer does. Restore the original shortcut afterward.
