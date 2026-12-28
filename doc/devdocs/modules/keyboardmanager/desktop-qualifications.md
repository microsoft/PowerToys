# Keyboard Manager OS and view-adapter qualifications

These are **20 outstanding qualification groups**, not part of the two routine
desktop witnesses and not evidence that the full module is covered by two tests.
Their execution is independently required when signing off the corresponding
boundary. An unexecuted qualification stays unproved.

The [115-ID acceptance ledger](layered-coverage.md#acceptance-ledger) retains all
original claims and separates their tested core from these remainders. Do not
repeat native press/release/modifier/app-name matrices here: those belong to the
shared production dispatcher tests. Do not repeat draft/query/UUID/storage
permutations here: those belong to the production domain and real-file tests.
The remaining observations concern actual Windows effects or actual view wiring.
These groups mix original routine assertions with changed/unexecuted adapters; they
are not20 intrinsically irreducible OS-only cases. Their relocation does not establish
accepted desktop retirement or same-or-more total coverage. The historical audit below
distinguishes those obligations. Deterministic picker-list, eligibility and inline-error
rules are now production-shared headless tests, not reasons for additional desktop cases.

Use an owned isolated desktop by default. An explicitly human-authorized host run
must use the Keyboard Manager opt-in host harness, owned windows and exact-byte
settings/binary restoration; it must not clear or read an occupied clipboard.
Preserve both stores and Settings,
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
  Observe mouse and keyboard popup selection, media-key/empty-slot rendering, search/Enter/no-match/reset binding, and rejected-choice reversion followed by a working next selection. Native-zero exclusion, trimmed case-insensitive filtering, submitted-query first-result selection and accepted/rejected-choice policies are headless tests, not OS-only qualifications. The first routine witness has live mouse modifier and keyboard key/Enter selection evidence; the other popup/view obligations remain unproved. Original claims: KM-DROPDOWNS.*.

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
  Observe actual Unicode, whitespace, multiline and repeated text in owned text/chat fixtures, including no accidental submission/menu/Start and restored ordinary input after held modifiers. Actual clipboard paste for KM-KEY-SHORTCUT and KM-SHORTCUT-SHORTCUT also remains unproved: the routine witness observes Ctrl+B hook delivery/source suppression, not paste. Native UTF-16/newline batching is tested separately. Original claims: KM-TEXT.*; actual select/paste portions of KM-MODIFIER-CHAIN.*; paste portions of KM-KEY-SHORTCUT.* and KM-SHORTCUT-SHORTCUT.*.

- [ ] **Process and Shell launch receipt** [ID: KM-Q.launch] [ADMIN: NO]
  An owned process receipt establishes actual executable/arguments/working directory and visibility/lifetime. Qualify relevant Shell alias/shortcut/folder handling and picker ownership/cancellation. Mocked launch callbacks and persisted fields do not establish process creation. Original claims: KM-PROGRAM.normal, shell-targets, directories, hidden.

- [ ] **Normal launch from elevated PowerToys** [ID: KM-Q.launch-normal-from-admin] [ADMIN: YES]
  From separately authorized elevated PowerToys, an owned process token proves the requested normal launch was de-elevated; observe usable picker ownership in that context. Original claims: KM-PROGRAM.normal-from-admin, browse-admin.

- [ ] **Elevated launch receipt** [ID: KM-Q.launch-elevated] [ADMIN: YES]
  Human-approved elevation yields the exact owned target and its actual elevated token. Never automate the consent prompt. Original claim: KM-PROGRAM.elevated.

- [ ] **Different-user launch receipt** [ID: KM-Q.launch-other-user] [ADMIN: YES]
  With an explicitly supplied approved account, observe the exact owned process and account/token; never log credentials or infer identity from configuration flags. Original claim: KM-PROGRAM.different-user.

- [ ] **Actual URI handler** [ID: KM-Q.uri-handler] [ADMIN: NO]
  The configured handler receives the exact owned URL; blank-input guards have headless proof, but visible presentation still needs adapter evidence. Rejection of nonempty syntactically invalid URLs is not established: the existing draft checks nonempty values, not URI syntax. Resolve that historical requirement against intended product behavior rather than inventing a new validator or claiming it passed. Original claims: KM-URI.*.

- [ ] **Alone keyboard and mouse hooks** [ID: KM-Q.alone-hook] [ADMIN: NO]
  Real keyboard/mouse hook delivery distinguishes solo tap from keyboard/button/wheel cancellation and movement-only noncancellation. Observe the editor condition/badge/gating adapter. Native state transitions, mouse classification and deterministic trigger/action/slot eligibility remain lower-layer tests. Hidden Alone selection is preserved; whitespace draft completeness intentionally differs from dirty inline warnings. Original claims: KM-ALONE.*.

- [ ] **Normal versus system-key messages** [ID: KM-Q.normal-key-message] [ADMIN: NO]
  An owned message/text observer receives normal Backspace behavior rather than Alt/system-key menu behavior on tap and repeat, with no residual modifier state. Original claims: KM-MODIFIER-OUTPUT.*.

- [ ] **Actual appearance pixels** [ID: KM-Q.appearance] [ADMIN: NO]
  Capture actual client and caption glyph pixels under both Windows app modes in the same editor. No title-bar brightness proxy. Original claim: KM-APPEARANCE.theme.

- [ ] **Installed DSC identity and readback** [ID: KM-Q.installed-dsc] [ADMIN: NO]
  Read-only installed resource get/export/schema/manifest/test agree with the installed binary and both saved stores; preserve private entries. Do not run default-path resource mutation tests on a shared host. Original claim: KM-DSC.read.

- [ ] **Running-engine lifecycle adoption** [ID: KM-Q.lifecycle] [ADMIN: NO]
  The first routine witness has live real module-level Settings disable/enable, actual engine exit/start, ordinary source input while disabled, unchanged-store evidence, and saved Ctrl+B hook delivery/source suppression after enable. Category enable/disable/delete and immediate action adoption remain unproved beyond the shared transaction, real-file and callback/event tests. Original claims: KM-ENABLEMENT.*.

## Historical audit: not twenty new OS-only exceptions

No group above has full live sign-off or a before/after live comparison. Authorized
Windows 11 host execution observed part of entry, recording, picker and module lifecycle;
both routine witnesses passed in the final full two-test run without clipboard access.
The editor witness observes complete Ctrl+B hook release, source suppression and ordinary
C text after release; actual paste is still an explicit text-receipt qualification. Private coherent
editor staging plus the real Settings single-instance activation path is not proof of
a fresh installed candidate launch. “Old automated” below identifies source
assertions that existed, not a successful historical run. Each ID's full content is
the checklist item above; the parser appends `.behavior` for its implicit assertion.

| Stable ID | Before status and source | Changed or unchanged boundary still needing evidence |
|---|---|---|
| `KM-Q.entry` | Original manual entry/preference; old editor tests launched through Settings only. `.instance` became explicit in partial e37bb568, not upstream. | New instance/domain seams tested; real Settings activates the privately staged candidate singleton. Physical binding, Dashboard and fresh installed candidate launch remain unproved. |
| `KM-Q.unavailable` | Existing product behavior; `.service-down` first made explicit in e37bb568. | New mutation guards tested, but banner, disabled controls and actual recovery wiring not executed. |
| `KM-Q.recording` | Original manual recording/focus assertions and part of old `DialogSupportsRecordingDropdownsKeyboardAndValidation`. | Shared capture policy tested; live source A recording observed. Remaining focus/callback permutations and foreign-window adapter unproved. |
| `KM-Q.picker` | Original manual assertions and old mouse/keyboard/media picker automation, now deleted. | Shared policies proved, including compiled faults; live mouse LeftCtrl and keyboard B/Enter target construction observed. Media/empty/no-match/reset/reversion bindings unproved. |
| `KM-Q.validation-view` | Original manual and old input/validation plus partial-candidate rejection/cancel tests. | New draft/inline policy tests prove decisions, not actual dialog presentation/cancel bindings. |
| `KM-Q.query-selection-view` | Original manual and two old automated filter/bulk workflows, now deleted. | New shared projection/selection/transaction/storage tests prove core behavior; actual XAML bindings unexecuted. |
| `KM-Q.shell` | Original manual; some old disable/Win automation checked effects. | Shell APIs unchanged, production dispatch seam new; real Start/Quick Settings/Feedback Hub effects not executed. |
| `KM-Q.named-hosts` | Original manual Edge/Terminal matrix; old automated scope used Notepad/Calculator instead. | Foreground/host lookup unchanged; native synthetic names do not prove named hosts or their action receipt. |
| `KM-Q.elevated-foreground` | Original manual admin obligation, not a demonstrated former automated pass. | Unchanged UIPI boundary; actual elevated engine/Terminal tokens and receipt remain unproved. |
| `KM-Q.text-receipt` | Original manual text/chat effects; old special-action UI test persisted fields only. | Native emitted text and shared draft/storage tests do not observe receipt/submission/menu effects. |
| `KM-Q.launch` | Original manual process/Shell/picker effects; old special-action UI persisted fields only. | Existing launch/path policy tested; actual process creation, handler and picker adapters unexecuted. |
| `KM-Q.launch-normal-from-admin` | Original manual normal-from-admin and picker obligations. | Unchanged de-elevation boundary; actual target token and picker ownership unproved. |
| `KM-Q.launch-elevated` | Original manual human-approved elevation obligation. | Unchanged launch boundary; requested flag is not an observed elevated target token. |
| `KM-Q.launch-other-user` | Original manual separately approved account obligation. | Unchanged account boundary; no actual account/token receipt claimed. |
| `KM-Q.uri-handler` | Original manual handler/invalid-input and old URL-field persistence automation. | Handler unchanged; blank guards proved, nonempty-invalid requirement unresolved as explained above. |
| `KM-Q.alone-hook` | Original manual hook/condition/badge obligations. | Native transitions/classification and newly shared eligibility proved; actual hooks/view wiring unexecuted. |
| `KM-Q.normal-key-message` | Original manual Backspace-versus-system-key obligation. | Native flags/order proved, unchanged Windows message/visible-menu boundary unexecuted. |
| `KM-Q.appearance` | Original manual theme pixels; no old automated pixel witness identified. | Rendering unchanged; actual client/caption pixels unexecuted. |
| `KM-Q.installed-dsc` | Original manual installed resource agreement; default-path mutation suite unsafe on shared host. | Installed DSC implementation unchanged; no installed readback agreement claimed. |
| `KM-Q.lifecycle` | Original manual Settings/category action effects and partial old create/edit/toggle/delete/storage workflow. | Shared command/store tests and live module Settings exit/start/ordinary-input/unchanged-store/saved-chord evidence. Category runtime effects unproved; actual paste remains in text-receipt. |

This audit deliberately does not certify full retirement. An actual foreground HWND/PID
lookup cannot be replaced by a synthetic process string. Conversely, simple foreground
PID comparison remains within `KeyboardHookHelper.IsEditorForeground`; that residual
predicate is not independently extracted/proved by the new policy suite. Do not describe
all deterministic editor logic as exhausted or count these20 groups as accepted coverage.
