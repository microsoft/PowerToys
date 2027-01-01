# Release checklist — per-module index

One file per module; a verification run loads only its module's file.

> **Scope:** supplied and maintained module checklists. Inclusion is not a successful
> sign-off or proof that every conditional entry is executable on the current build.

| Module | Scenarios / required assertions | File |
|---|---:|---|
| Advanced Paste | 29 / 32 | `advanced-paste.md` |
| Always On Top | 16 / 56 | `always-on-top.md` |
| Awake | 15 / 43 | `awake.md` |
| Color Picker | 13 / 20 | `color-picker.md` |
| Command Palette | 30 / 52 | `command-palette.md` |
| Crop And Lock | 9 / 10 | `crop-and-lock.md` |
| Environment Variables | 3 / 8 | `environment-variables.md` |
| FancyZones | 31 / 138 | `fancyzones.md` |
| File Explorer Add-ons | 18 / 32 | `file-explorer-addons.md` |
| File Locksmith | 11 / 11 | `file-locksmith.md` |
| Hosts File Editor | 18 / 45 | `hosts-file-editor.md` |
| Image Resizer | 1 / 3 | `image-resizer.md` |
| Keyboard Manager | 24 / 123 | `keyboard-manager.md` |
| Light Switch | 12 / 32 | `light-switch.md` |
| Mouse Utilities | 25 / 56 | `mouse-utils.md` |
| New+ | 9 / 9 | `new-plus.md` |
| Peek | 2 / 2 routine manual; 16 automated assertions (18 IDs total; 5 desktop cases; optional diagnostics in profile) | `peek.md` |
| Power Display | 34 / 137 | `power-display.md` |
| PowerRename | 2 / 4 (2 desktop checks; engine/settings in CI unit tests) | `power-rename.md` |
| PowerToys Settings | 25 / 50 | `settings.md` |
| Quick Accent | 18 / 56 | `quick-accent.md` |
| Registry Preview | 13 / 27 | `registry-preview.md` |
| Screen Ruler | 13 / 41 | `screen-ruler.md` |
| Shortcut Guide | 17 / 90 | `shortcut-guide.md` |
| Text Extractor | 15 / 41 | `text-extractor.md` |
| Window Hopper | 13 / 29 | `window-hopper.md` |
| Workspaces | 2 / 5 (2 desktop smokes; editor, launcher, CLI, and Settings logic in CI unit tests) | `workspaces.md` |
| ZoomIt | 36 / 36 | `zoomit.md` |

Every checklist uses **Legend -> brief Fixtures & conventions -> functional categories**.
Multi-assertion scenarios declare stable child IDs inline as `  - **<id>**: <expectation>` sub-bullets (single-check scenarios emit one `<Id>.behavior` assertion automatically via `Import-PtAssertionInventory -ChecklistPath <md>`).
For the full checklist Markdown schema, parser rules, examples, and validation steps, see [`.github/instructions/powertoys-verification-authoring.instructions.md`](../../../../instructions/powertoys-verification-authoring.instructions.md).
Run every required input and entry route in a merged case, not a representative sample.
Keep source-history analysis in the original authoring/run inputs, not in a second checklist appendix.

Quick Access, ordinary/elevated scopes and different original-state variants
retain independent results. Conditional coverage, including theme/localization, remains in
its current module. Command Palette integration is excluded from module-only checklists and
module profiles here.
