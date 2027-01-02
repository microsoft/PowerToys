# PowerToys verification references

Directory layout and module profile catalog for the `powertoys-verification` skill.

> **Authoring rules:** When creating or editing any module profile (`modules/*.md`) or release
> checklist (`release-checklist/*.md`), follow
> [`.github/instructions/powertoys-verification-authoring.instructions.md`](../../../instructions/powertoys-verification-authoring.instructions.md)
> (auto-applied by Copilot for those paths), which documents the required 8-section profile format,
> the `Import-PtAssertionInventory` checklist parser contract, examples, and validation commands.

## Directory layout

| Folder | Contents | When to read |
|---|---|---|
| [`scenarios/`](scenarios/index.md) | Scenario router (`index.md`) and Scenario B PR validation workflow (`pr-validation.md`) | Step 0 of every run |
| [`guides/`](guides/pre-flight.md) | Shared operational guides (pre-flight, winapp toolchain/UIA, recording, reporting, session safety, visual evidence, fixtures, clipboard, shortcuts, lifecycle, etc.) | Before execution and on demand per capability |
| [`modules/`](#module-profile-catalog) | Per-module verification profiles (`<module>.md`) | Only the profile matching the module under test |
| [`release-checklist/`](release-checklist/index.md) | Scenario A release checklists (`<module>.md`) + index (`index.md`) | Scenario A runs only (parsed directly by `Import-PtAssertionInventory`) |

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
| Command Palette | [command-palette.md](modules/command-palette.md) | Global activation, built-in extensions, Settings search, Extensions Manager and Dock |
| Crop And Lock | [crop-and-lock.md](modules/crop-and-lock.md) | Mode events, selector lifetime and physical drag |
| Environment Variables | [environment-variables.md](modules/environment-variables.md) | Standard-user UI checks, private reads and guarded rollback |
| FancyZones | [fancyzones.md](modules/fancyzones.md) | Editor, overlays, placement, persistence and recovery |
| File Explorer Add-ons | [file-explorer-addons.md](modules/file-explorer-addons.md) | Preview Pane handlers, thumbnail providers, Settings options and HKCU shellex restoration |
| File Locksmith | [file-locksmith.md](modules/file-locksmith.md) | Shell entry, locking processes and elevation |
| Hosts File Editor | [hosts-file-editor.md](modules/hosts-file-editor.md) | Owned entries and conflict-aware file restoration |
| Image Resizer | [image-resizer.md](modules/image-resizer.md) | Explorer selection, options and output files |
| Keyboard Manager | [keyboard-manager.md](modules/keyboard-manager.md) | Editors, input fixtures and dual-store restoration |
| Light Switch | [light-switch.md](modules/light-switch.md) | Schedule modes, timeline, location dialog, physical/Quick Access/CLI theme toggles and theme registry restoration |
| Mouse Utilities | [mouse-utils.md](modules/mouse-utils.md) | Find My Mouse, Highlighter, Crosshairs/Gliding Cursor, Mouse Jump, CursorWrap, Auto Hide Cursor and Mouse Button Lock |
| Mouse Without Borders | [mouse-without-borders.md](modules/mouse-without-borders.md) | Resident worker lifecycle, SettingsSync pairing, named events, console-session boundaries, behavior/Easy Mouse/shortcuts and redacted restoration |
| New+ | [new-plus.md](modules/new-plus.md) | Menu registration, templates and creation |
| Peek | [peek.md](modules/peek.md) | Explorer activation and preview surfaces |
| Power Display | [power-display.md](modules/power-display.md) | Monitor identity, independent hardware readings and profiles |
| PowerRename | [power-rename.md](modules/power-rename.md) | Shell entry, rename preview and file changes |
| PowerToys Settings | [settings.md](modules/settings.md) | Main and secondary windows, Quick Access and hide versus exit |
| Quick Accent | [quick-accent.md](modules/quick-accent.md) | Held input, character drafts, guide and usage history |
| Registry Preview | [registry-preview.md](modules/registry-preview.md) | Editor, Regedit, external documents and Welcome |
| Screen Ruler | [screen-ruler.md](modules/screen-ruler.md) | On-demand toolbar, physical measurements and clipboard verification |
| Shortcut Guide | [shortcut-guide.md](modules/shortcut-guide.md) | Quick Access, activation, taskbar routing and app manifests |
| Text Extractor | [text-extractor.md](modules/text-extractor.md) | OCR fixtures, preferences and cache restoration |
| Window Hopper | [window-hopper.md](modules/window-hopper.md) | Runner-hosted overlay, same-app cycling, Shift reversal, live shortcuts, OOBE and visuals |
| Workspaces | [workspaces.md](modules/workspaces.md) | Application fixtures, capture, editing and launch |
| ZoomIt | [zoomit.md](modules/zoomit.md) | Hosted modes, input, recording and hardware constraints |
