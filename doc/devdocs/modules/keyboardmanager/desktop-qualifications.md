# Keyboard Manager OS and view-adapter qualifications

These are **20 additional boundary qualifications**, not part of the two routine
desktop witnesses and not evidence that the full module is covered by two tests.
Their execution is independently required when signing off the corresponding
boundary. An unexecuted qualification stays unproved.

The [115-ID acceptance ledger](layered-coverage.md#acceptance-ledger) retains all
original claims and separates their tested core from these remainders. Do not
repeat native press/release/modifier/app-name matrices here: those belong to the
shared production dispatcher tests. Do not repeat draft/query/UUID/storage
permutations here: those belong to the production domain and real-file tests.
The observations below concern actual Windows effects or actual view wiring
that those lower layers cannot observe.

Use only an owned isolated desktop and fixtures, preserve both stores and Settings,
release owned input in `finally`, and apply the module
[verification profile](../../../../.github/skills/powertoys-verification/references/modules/keyboard-manager.md).
Elevation and different-user execution require their own explicit authorization.
The editor is WinUI 3 only.

## Recording and accounting

This file is separately parseable by `Import-PtAssertionInventory` using its absolute
path. It emits20 scenarios/20 required assertions. Include both inventories and their
statuses for full sign-off; a passing routine-only report cannot stand for this inventory.
`[ADMIN: YES]` requires separate authorization, not automated elevation or consent.

## Keyboard Manager OS/view qualifications (20 items)

- [ ] **Entry activation and preference** [ID: KM-Q.entry] [ADMIN: NO]
  Settings and configured physical editor shortcut reach the same visible editor PID/HWND; Dashboard reflects the binding; clearing/restoring it changes actual activation; the explicit editor preference survives reopening. Kernel-event tests do not observe these routes. Original claims: KM-ENTRY.settings, shortcut, dashboard, clear-restore, instance; KM-EDITOR-MODES.preference.

- [ ] **Unavailable-engine view** [ID: KM-Q.unavailable] [ADMIN: NO]
  Stop only the owned engine through the real lifecycle. Observe service-down banner, disabled list/search, no Save from an already-open draft, working Cancel and actual recovery. Compare both stores. Original claim: KM-ENTRY.service-down.

- [ ] **Recording callback and focus** [ID: KM-Q.recording] [ADMIN: NO]
  Observe actual trigger/action recording toggles, canonical display, foreign-foreground exclusion and forward/backward physical focus exit with Tab/Shift+Tab. Stopping an empty capture restores the visible baseline. Shared capture/navigation decisions are tested separately. Original claims: KM-RECORDING.*.

- [ ] **Key-picker view adapters** [ID: KM-Q.picker] [ADMIN: NO]
  Observe mouse and keyboard popup selection, media-key/empty-slot rendering, case-insensitive search/Enter/no-match/reset, and rejected-choice reversion followed by a working next selection. Shared four-mapping-shape and key-family permutations are not repeated. Original claims: KM-DROPDOWNS.*.

- [ ] **Validation and cancellation presentation** [ID: KM-Q.validation-view] [ADMIN: NO]
  Observe one duplicate/error/disabled-Save adapter and cancelled add/edit without changed stores; use dropdowns only for native-forbidden-chord presentation. Native legality, condition identity and modifier-side permutations are headless tests, never physically injected lock gestures. Original claims: KM-DRAFT.new-cancel, new-invalid; KM-VALIDATION.*.

- [ ] **Query and selected-row view bindings** [ID: KM-Q.query-selection-view] [ADMIN: NO]
  Observe XAML filter/no-match/clear bindings and actual current SelectedItems across two categories; cancel selection/confirmation, then delete only the confirmed owned selection and reopen. Query combinations, hidden unselected UUIDs and file/index permutations are headless tests. Original claims: KM-FILTER.*; KM-BULK.*.

- [ ] **Windows Shell effects** [ID: KM-Q.shell] [ADMIN: NO]
  Observe actual target-Win/Start behavior, source Start suppression, Quick Settings and Feedback Hub activation/suppression with owned surface cleanup. A benign F12 or a mocked INPUT stream is not a Shell observer. Missing Feedback Hub blocks only that observation. Original claims: Shell portions of KM-KEY-KEY.*, KM-KEY-SHORTCUT.*, KM-SHORTCUT-SHORTCUT.*, KM-SHORTCUT-KEY.*, KM-MODIFIER-CHAIN.win.

- [ ] **Named application and host resolution** [ID: KM-Q.named-hosts] [ADMIN: NO]
  Observe real foreground executable/host resolution in an owned editable Edge page and non-admin cmd in Windows Terminal, plus an unrelated foreground fixture. Observe paste/text/Shell effects where relevant; do not infer host lookup or any missing action from the synthetic seven-row native matrix. Original claims: real-app portions of KM-APP-SCOPE.edge, terminal-user.

- [ ] **Elevated foreground scope** [ID: KM-Q.elevated-foreground] [ADMIN: YES]
  With separately authorized elevated engine/Terminal, read actual token labels and observe real scoped receipt versus unrelated foreground. Standard-user token compatibility and synthetic process names do not prove UIPI. Original claim: KM-APP-SCOPE.terminal-admin.

- [ ] **Actual text and chat receipt** [ID: KM-Q.text-receipt] [ADMIN: NO]
  Observe actual Unicode, whitespace, multiline and repeated text in owned text/chat fixtures, including no accidental submission/menu/Start and restored ordinary input after held modifiers. Native UTF-16/newline batching is tested separately. Original claims: KM-TEXT.*; actual select/paste portions of KM-MODIFIER-CHAIN.*.

- [ ] **Process and Shell launch receipt** [ID: KM-Q.launch] [ADMIN: NO]
  An owned process receipt establishes actual executable/arguments/working directory and visibility/lifetime. Qualify relevant Shell alias/shortcut/folder handling and picker ownership/cancellation. Mocked launch callbacks and persisted fields do not establish process creation. Original claims: KM-PROGRAM.normal, shell-targets, directories, hidden.

- [ ] **Normal launch from elevated PowerToys** [ID: KM-Q.launch-normal-from-admin] [ADMIN: YES]
  From separately authorized elevated PowerToys, an owned process token proves the requested normal launch was de-elevated; observe usable picker ownership in that context. Original claims: KM-PROGRAM.normal-from-admin, browse-admin.

- [ ] **Elevated launch receipt** [ID: KM-Q.launch-elevated] [ADMIN: YES]
  Human-approved elevation yields the exact owned target and its actual elevated token. Never automate the consent prompt. Original claim: KM-PROGRAM.elevated.

- [ ] **Different-user launch receipt** [ID: KM-Q.launch-other-user] [ADMIN: YES]
  With an explicitly supplied approved account, observe the exact owned process and account/token; never log credentials or infer identity from configuration flags. Original claim: KM-PROGRAM.different-user.

- [ ] **Actual URI handler** [ID: KM-Q.uri-handler] [ADMIN: NO]
  The configured handler receives the exact owned URL, while invalid input is rejected visibly; distinguish persistence from actual navigation. Original claims: KM-URI.*.

- [ ] **Alone keyboard and mouse hooks** [ID: KM-Q.alone-hook] [ADMIN: NO]
  Real keyboard/mouse hook delivery distinguishes solo tap from keyboard/button/wheel cancellation and movement-only noncancellation. Observe the editor condition/badge/gating adapter. Native state transitions and mouse classification remain lower-layer tests. Original claims: KM-ALONE.*.

- [ ] **Normal versus system-key messages** [ID: KM-Q.normal-key-message] [ADMIN: NO]
  An owned message/text observer receives normal Backspace behavior rather than Alt/system-key menu behavior on tap and repeat, with no residual modifier state. Original claims: KM-MODIFIER-OUTPUT.*.

- [ ] **Actual appearance pixels** [ID: KM-Q.appearance] [ADMIN: NO]
  Capture actual client and caption glyph pixels under both Windows app modes in the same editor. No title-bar brightness proxy. Original claim: KM-APPEARANCE.theme.

- [ ] **Installed DSC identity and readback** [ID: KM-Q.installed-dsc] [ADMIN: NO]
  Read-only installed resource get/export/schema/manifest/test agree with the installed binary and both saved stores; preserve private entries. Do not run default-path resource mutation tests on a shared host. Original claim: KM-DSC.read.

- [ ] **Running-engine lifecycle adoption** [ID: KM-Q.lifecycle] [ADMIN: NO]
  Real Settings IPC and category enable/disable/delete cause immediate observed running-engine action stop/resume or ordinary typing. Stored flags and callback/event tests alone do not prove runtime adoption. Original claims: KM-ENABLEMENT.*.
