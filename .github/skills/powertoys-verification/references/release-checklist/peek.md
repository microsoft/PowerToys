# Peek - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable scenario identifier; retain every required child/input observation.

## Fixtures & conventions

- **Opening Peek**: select a file in Explorer and press **Ctrl+Space** (default); Peek opens a window
  titled **`<file> - Peek`**.
- **Prepare a fixtures folder** with one file per previewer type, each carrying an in-file marker so you
  can confirm the *content* rendered (not just that a pane appeared): an **image** (PNG), a **source/text**
  file (e.g. `.cs`), a **markdown** file (H1 + bold + bullet list), a **PDF** with known marker text, an
  **HTML** file with an `<h1>` marker, a **`.zip`** containing ≥1 file, and an **unsupported** file
  (e.g. `.xyz` of random bytes). For the pin/position items prepare **3 differently-sized images**:
  reuse the 200×150 PNG image fixture first, plus e.g. 800×600 and 1920×1080 images.
- Preserve module settings, shortcut, pin/placement state and original windows. Track owned Peek,
  Explorer and default-app windows separately; do not close a user's shared app after an Open with action.
- See the [module profile](../modules/peek.md) for control interaction and restoration mechanics.
- **Routine manual work: 7 scenarios / 9 assertions**, the uncovered clauses below.
  The original **18 assertion IDs remain the release-coverage denominator**: nine assertions
  have exact automated replacements in the profile's
  [evidence gate and mandatory fallback table](../modules/peek.md#manual-work-substitution-gate).
  They are not optional/on-demand coverage. Use the mapped assertion-bearing lower tests plus
  desktop results from the **same revision and target platform**, with actual observations
  enabled; a suite name, source inspection or a historical pass is insufficient.
- Before sign-off, account for all 18 IDs in the evidence report: the nine below plus each
  of the nine mapped replacements. If a replacement's required evidence is absent, skipped,
  failed, from different bits/platform, or lacks its visual/native observations, **execute its
  full manual fallback under the original ID**. An automated failure remains a failure to
  investigate, not something a manual pass erases. If neither route can be completed, coverage
  remains blocked/open. A report containing only these nine parsed assertions is not complete
  Peek sign-off. With no qualifying replacement evidence the workload returns to **16 manual
  scenarios / 18 assertions**, not a reduced sign-off.
- Run the relevant `Peek.Common.UnitTests`, `Peek.UI.UnitTests`, `Peek.FilePreviewer.UnitTests`
  and `UITestAutomation.UnitTests` plus the five desktop cases as described in the profile.
  Routing/placement requests alone do not prove rendering, real pin state, Shell selection,
  focus or hotkeys. The profile accounts for the complete original IDs and exact fallback
  observations without changing the shared checklist parser.
- The routine gaps intentionally retain **visible H1/bold/bullets in Markdown**, PDF/HTML
  rendering, unsupported metadata, the source-sized 200×150 PNG/three-image pin sequence,
  concurrent CLI and shortcut rebinding. Lower prepared-HTML tests or one visible Markdown
  heading do not prove that whole formatting clause; two desktop pin images do not prove the
  specified three-image sequence. Reuse the initial pin preview for `PEEK-IMAGE.behavior` and
  the first concurrent launch for `PEEK-CLI.behavior`; do not add redundant preliminary launches.

## Peek (7 items)

### Previewers

- [ ] **Rendered Markdown** [ID: PEEK-MARKDOWN] [ADMIN: NO]
  **Markdown file** — Peek a `.md` file containing an H1, bold text, and a bullet list. Confirm the preview renders **formatted markdown** (H1 styled, bold applied, list bulleted) — not the raw `#`/`**` source.

- [ ] **PDF preview** [ID: PEEK-PDF] [ADMIN: NO]
  **PDF** — Peek a 1-page PDF with known marker text. Confirm the **PDF page renders** with the marker text visible and a PDF toolbar (zoom / page nav), not an error.

- [ ] **Rendered HTML** [ID: PEEK-HTML] [ADMIN: NO]
  **HTML** — Peek an `.html` file whose `<h1>` contains a marker. Confirm the HTML is **rendered** (heading shown as a styled heading), not shown as raw markup.

- [ ] **Unsupported-file metadata** [ID: PEEK-UNSUPPORTED] [ADMIN: NO]
  **Unsupported file** — Peek a file of an unhandled type (e.g. `unsupported.xyz` / `.exe`). Confirm the **unsupported-file view** is shown with **File Type / Size / Date Modified** metadata (and a generic icon) instead of a previewer, and Peek does not crash.

### Pinning and window placement

- [ ] **Pinned placement across files** [ID: PEEK-PIN-SWITCH] [ADMIN: NO]
  Open the 3-image selection on the 200×150 PNG, initially **unpinned**. Read the bitmap and
  title controls before pinning or moving it. Then pin, move to a known position/size and switch
  between every image. Reuse this first preview for the image-render assertion; do not launch
  another window just to inspect the same PNG.
  - **PEEK-IMAGE.behavior**: The image previewer renders the 200×150 bitmap, sized to the source, with the pin and "Open with" buttons visible.
  - **PEEK-PIN-SWITCH.behavior**: After pinning and moving, the same resident window stays at the same position and size across every different-sized image switch; it does not re-center or resize to each image.

### Activation and sessions

- [ ] **Multiple open sessions** [ID: PEEK-CONCURRENT] [ADMIN: NO]
  Use three owned marker-bearing files. Launch the **first** directly with
  `PowerToys.Peek.UI.exe "<file1>"` and verify its title and rendered file marker. Keep it open,
  launch `<file2>` and `<file3>` the same way, and retain every owned PID/HWND. The first launch
  is also the required CLI-entry witness; omit a separate preliminary CLI launch.
  - **PEEK-CLI.behavior**: The first direct file-path argument opens a `<file1> - Peek` window previewing that file.
  - **PEEK-CONCURRENT.behavior**: Each later launch opens its own window and previews the correct file while all prior windows remain open and correct, with no crash/hang or fatal errors in `Peek\Logs`.

- [ ] **Change the activation shortcut** [ID: PEEK-REBIND] [ADMIN: NO]
  **Change the activation shortcut** — In Settings → Peek, change the activation shortcut (e.g. `Ctrl+Space` → `Ctrl+Shift+Space`). After the change takes effect (the runner re-registers the hook — it is **not** hot-reloaded), confirm the **new** chord opens Peek and the **old** chord no longer does. Restore the original shortcut afterward.
