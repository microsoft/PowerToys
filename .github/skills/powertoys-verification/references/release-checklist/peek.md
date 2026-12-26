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
- The profile's layered-coverage table maps each stable assertion to the smallest trustworthy
  tests and its remaining live boundary. Run `Peek.Common.UnitTests`, `Peek.UI.UnitTests`,
  `Peek.FilePreviewer.UnitTests`, and `UITestAutomation.UnitTests` before desktop verification.
  Headless routing/placement requests
  do not prove rendered content, actual pin/placement, Shell selection, focus or hotkeys.
  All 18 live assertions remain required in 16 scenarios. Avoid two redundant launches: verify
  `PEEK-IMAGE.behavior` in the initial unpinned preview of `PEEK-PIN-SWITCH`, and
  `PEEK-CLI.behavior` in the first of the three `PEEK-CONCURRENT` launches. These are required
  observations in executions already needed, not optional/on-demand checks. Do not count an
  unavailable desktop as a pass.
- The previewer suite verifies actual generated C++/Markdown content and published URI/modes.
  The shared UI automation suite verifies the code/image-cue rejection controls. Use the matching
  product revision and archive the TRX from both suites. These contracts are not routing-only
  evidence. The desktop journey retains one shipped
  code WebView witness, image pixels and actual archive-tree observations; lower tests own
  Markdown preprocessing/HTML/mode contracts rather than repeating dependency rendering.
  The manual PDF/HTML assertions below remain independent and required.

## Peek (16 items)

### Previewers

- [ ] **Syntax-highlighted text preview** [ID: PEEK-TEXT] [ADMIN: NO]
  **Text or dev file** — Peek a source file (e.g. `Program.cs`). Confirm the **developer/text previewer** renders the code with **syntax highlighting and line numbers** (not raw plain text, not blank).

- [ ] **Rendered Markdown** [ID: PEEK-MARKDOWN] [ADMIN: NO]
  **Markdown file** — Peek a `.md` file containing an H1, bold text, and a bullet list. Confirm the preview renders **formatted markdown** (H1 styled, bold applied, list bulleted) — not the raw `#`/`**` source.

- [ ] **PDF preview** [ID: PEEK-PDF] [ADMIN: NO]
  **PDF** — Peek a 1-page PDF with known marker text. Confirm the **PDF page renders** with the marker text visible and a PDF toolbar (zoom / page nav), not an error.

- [ ] **Rendered HTML** [ID: PEEK-HTML] [ADMIN: NO]
  **HTML** — Peek an `.html` file whose `<h1>` contains a marker. Confirm the HTML is **rendered** (heading shown as a styled heading), not shown as raw markup.

- [ ] **Archive contents** [ID: PEEK-ARCHIVE] [ADMIN: NO]
  **Archive files (.zip, .tar, .rar)** — Peek a `.zip` containing ≥1 file. Confirm the **archive previewer** lists the entries in a tree and shows directory/file counts + sizes (e.g. `0 directories | 1 files | … bytes`). The same previewer handles `.tar`/`.rar`.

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

- [ ] **Pinned placement after reopen** [ID: PEEK-PIN-REOPEN] [ADMIN: NO]
  **Pin, close and reopen** — With the window pinned at a known place/size, close Peek (`Esc`) and reopen it on the same selection. Confirm the new window opens at the **same pinned place and size**.

- [ ] **Unpinned placement across files** [ID: PEEK-UNPIN-SWITCH] [ADMIN: NO] [CLARITY: REWRITTEN]
  **Unpin, switch file** — From the pinned window, **unpin**, then switch within that same
  resident window to a different-sized image. Confirm it **resizes for the new preview**, rather
  than retaining the pinned size. With Peek in foreground, resizing keeps its current center
  where possible, clamped inside the monitor work area; it does not unconditionally recenter.
  Record native bounds before/after, the foreground HWND and the monitor work area.

- [ ] **Unpinned placement after reopen** [ID: PEEK-UNPIN-REOPEN] [ADMIN: NO]
  **Unpin, close and reopen** — With the window unpinned, close (`Esc`) and reopen Peek. Confirm the new window opens at the **default place/size**, not the previously-pinned coordinates.

### Opening the default application

- [ ] **Open through the button** [ID: PEEK-OPEN-CLICK] [ADMIN: NO]
  **By clicking a button** — With a file peeked, click the **"Open with <default app>"** button. Confirm the file opens in its default application (a new app process/window for that file appears; match by the file's window title).

- [ ] **Open through Enter** [ID: PEEK-OPEN-ENTER] [ADMIN: NO]
  **By pressing Enter** — With the Peek window focused, press **Enter**. Confirm the file opens in its default application (same result as L712).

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

### File navigation

- [ ] **Folder-wide navigation** [ID: PEEK-FOLDER-NAVIGATION] [ADMIN: NO]
  **Folder navigation with Left/Right arrows** — With a **single** file selected in a folder, open Peek and press `RightArrow` / `LeftArrow`. Confirm you can cycle through **all files in the folder** (in order, wrapping at the ends).

- [ ] **Selection-scoped navigation** [ID: PEEK-SELECTION-NAVIGATION] [ADMIN: NO]
  **Selection-scoped navigation** — Select **multiple** files (a subset of a folder), open Peek and press `RightArrow` / `LeftArrow`. Confirm navigation cycles **only among the selected files** and never escapes into the folder's other files.
