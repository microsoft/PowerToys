# Keyboard Manager - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with compatible foreground integrity.
- `[ADMIN: YES]` - requires separately authorized elevation.
- `[ID: ...]` - stable case identity.

## Fixtures & conventions

- Use collision-checked, disposable mappings and owned text/application fixtures. Preserve original enablement, editor choice, shortcuts, active profile, engine mappings and editor-side enabled/disabled entries; do not capture private mapping text or application paths.
- Snapshot before opening an editor: startup can reconcile its store with the engine profile. Restore through the UI first, then verify both stores, owned process/window closure and original Settings/desktop state. Use [shared ownership](../session-safety.md), [file preservation](../helper-workflow.md) and [owned fixtures](../owned-fixtures.md); byte rollback is cleanup, never a way to create a passing mapping.
- For paste cases, preserve the complete supported clipboard with the [clipboard session](../clipboard-guard.md), then use synthetic text. Never send Close, task switching, shell shortcuts or modifier holds into user windows. Keep input serial and release every owned key in `finally`.
- The classic editor and WinUI editor have different commit/recording controls. Test classic-only behavior in classic mode; do not mistake new-editor validation for the old warning dialog. Restore the original mode. New-editor features below require a build containing them; recording/dropdown refinements require the changes shipped in preview 0.102.3001.
- For every remapping matrix row below, observe a press/release and a held/repeated press separately. Where modifiers participate, exercise modifier-first and action-first release orders, then verify ordinary typing is not left modified. A tap does not cover a hold. Use an input observer when visible text cannot distinguish the events.

## Keyboard Manager (24 items)

### Settings and entry points

- [ ] **Open the configured editor** [ID: KM-ENTRY] [ADMIN: NO]
  Open Keyboard Manager from its Settings page and confirm the configured editor is usable. With the new editor selected and module enabled, separately test the configured editor shortcut and its Dashboard shortcut listing. Clear the editor shortcut through Settings and verify the old binding no longer opens it; restore and verify the original binding. Do not expect the removed independent service-toggle shortcut.
  - **KM-ENTRY.settings**: The Keyboard Manager Settings entry opens the configured usable editor.
  - **KM-ENTRY.shortcut**: With new editor selected and module enabled, the configured editor shortcut opens it through actual keyboard input.
  - **KM-ENTRY.dashboard**: With new editor selected and module enabled, Dashboard lists its configured editor shortcut.
  - **KM-ENTRY.clear-restore**: Clearing the editor shortcut stops its old binding from opening the editor; restoring it restores activation. The removed separate service-toggle shortcut is not required.

- [ ] **Choose the editor experience** [ID: KM-EDITOR-MODES] [ADMIN: NO]
  Switch between the new experience and classic Remap keys/Remap shortcuts through Settings and open each destination. Preserve existing mappings and the explicit preference across reopening.
  - **KM-EDITOR-MODES.switch**: Settings switches between new editor and both classic remap windows without losing mappings.
  - **KM-EDITOR-MODES.preference**: Reopening retains the explicitly selected editor preference and original preference is restored.

### Mapping creation and validation

- [ ] **Create, cancel, save and reopen mappings** [ID: KM-DRAFT] [ADMIN: NO]
  In classic Remap keys, add and remove rows; OK with blank rows warns about invalid mappings. Save valid mappings with OK and reopen both classic windows to check their persisted entries. In the new editor, create a valid owned key mapping, save it and observe the list plus persisted engine/editor entries; reopen the editor and verify the entry is retained. Cancel an unsaved add/edit and confirm the original stored mapping is unchanged. Empty new-editor drafts must not commit an invalid mapping.
  - **KM-DRAFT.classic-rows**: Classic Remap keys adds and removes rows through its corresponding buttons.
  - **KM-DRAFT.classic-invalid**: Classic OK with blank rows shows the invalid-mappings warning.
  - **KM-DRAFT.classic-keys-save**: Classic Remap keys OK saves valid owned mappings and reopening loads them.
  - **KM-DRAFT.classic-shortcuts-save**: Classic Remap shortcuts OK saves valid owned mappings and reopening loads them.
  - **KM-DRAFT.new-save**: Saving a valid owned key mapping in the new editor shows the list entry and corresponding persisted engine and editor entries.
  - **KM-DRAFT.new-reopen**: Closing and reopening the owned new editor retains the saved owned mapping in the list and both stores.
  - **KM-DRAFT.new-cancel**: Canceling an unsaved add and an unsaved edit leaves the original stored mappings unchanged.
  - **KM-DRAFT.new-invalid**: An empty new-editor mapping draft cannot commit an invalid mapping.

- [ ] **Record keys and shortcuts** [ID: KM-RECORDING] [ADMIN: NO]
  In both classic windows use only Type controls: the Remap keys source accepts keys, the Remap shortcuts source accepts shortcuts, and both targets accept keys and shortcuts. Verify hold-Enter acceptance and hold-Esc cancellation. In the new editor record trigger and action fields, including modifiers pressed out of order; display order is Win, Ctrl, Alt, Shift, action. While recording, type only owned text in a different foreground fixture and confirm it is not captured. Tab and Shift+Tab with no other keys held end recording and move focus forward/backward, retain captured keys and uncheck recording; stopping without a capture restores previous keys. Select lone Tab from the dropdown rather than recording it.
  - **KM-RECORDING.classic-key-source**: Using Type only, classic Remap keys source accepts keys rather than shortcuts.
  - **KM-RECORDING.classic-shortcut-source**: Using Type only, classic Remap shortcuts source accepts shortcuts rather than standalone keys.
  - **KM-RECORDING.classic-targets**: Using Type only in each classic window, its target accepts both keys and shortcuts.
  - **KM-RECORDING.hold-enter**: In each classic Type dialog, holding Enter accepts the recorded input.
  - **KM-RECORDING.hold-escape**: In each classic Type dialog, holding Escape cancels without committing the draft.
  - **KM-RECORDING.new-fields**: New editor trigger and action fields record their requested keys/shortcuts.
  - **KM-RECORDING.order**: New-editor recorded modifiers display Win, Ctrl, Alt, Shift, action regardless of press order.
  - **KM-RECORDING.foreground**: On builds with editor-scoped recording, owned text typed in another foreground process is not recorded.
  - **KM-RECORDING.tab**: On builds with recording focus exit, lone Tab ends recording, retains captured keys, unchecks recording and moves focus forward.
  - **KM-RECORDING.shift-tab**: On builds with recording focus exit, Shift+Tab ends recording, retains captured keys, unchecks recording and moves focus backward.
  - **KM-RECORDING.empty-stop**: Stopping new-editor recording without capturing keys restores the previous keys; lone Tab remains selectable through the dropdown.

- [ ] **Select keys without recording** [ID: KM-DROPDOWNS] [ADMIN: NO]
  Build key-to-key, key-to-shortcut, shortcut-to-key and shortcut-to-shortcut mappings using dropdowns, once with mouse interaction and once with keyboard navigation. New empty trigger/action fields offer Select key; choose a media key without pressing it, and build a shortcut by selecting a modifier followed by its added empty slot. Search keys case-insensitively, select with Enter, observe the no-match state and reopen with cleared search. Reject invalid selections without breaking subsequent dropdown updates; placeholder/None entries must not persist as keys.
  - **KM-DROPDOWNS.key-key**: Dropdowns create key-to-key mappings using mouse selection and, independently, keyboard navigation.
  - **KM-DROPDOWNS.key-shortcut**: Dropdowns create key-to-shortcut mappings using mouse selection and, independently, keyboard navigation.
  - **KM-DROPDOWNS.shortcut-key**: Dropdowns create shortcut-to-key mappings using mouse selection and, independently, keyboard navigation.
  - **KM-DROPDOWNS.shortcut-shortcut**: Dropdowns create shortcut-to-shortcut mappings using mouse selection and, independently, keyboard navigation.
  - **KM-DROPDOWNS.empty-slots**: On builds with empty-slot pickers, both empty fields offer Select key; a media key is selectable without pressing it and a selected modifier adds a slot for building a shortcut.
  - **KM-DROPDOWNS.search**: Key search is case-insensitive, Enter selects a match, no matches show an explicit state and reopening clears search.
  - **KM-DROPDOWNS.revert**: Invalid selection reverts without breaking later dropdown updates; placeholder/None is never persisted as a key.

- [ ] **Reject conflicting and forbidden mappings** [ID: KM-VALIDATION] [ADMIN: NO]
  Create an owned duplicate, then edit another entry into a duplicate/conflict; each must be rejected without changing the saved original. Distinguish the same key's Always and Alone conditions. Allow separate Left/Right modifier mappings but reject conflicting generic-versus-specific variants. Disable actions obey trigger validation too. Using dropdowns only, attempt Win+L and Win+Ctrl+L as source and target; both must be rejected without sending a workstation-lock gesture.
  - **KM-VALIDATION.add-duplicate**: Adding a duplicate mapping is rejected without changing the saved original.
  - **KM-VALIDATION.edit-conflict**: Editing an owned entry into another entry's identity/conflict is rejected without changing the saved original.
  - **KM-VALIDATION.conditions**: Always and Alone entries for the same key are treated as distinct identities.
  - **KM-VALIDATION.modifier-sides**: Distinct left/right modifier mappings are allowed; conflicting generic-versus-specific variants are rejected.
  - **KM-VALIDATION.disable**: Disable actions enforce valid nonempty triggers and duplicate/modifier-conflict rules.
  - **KM-VALIDATION.win-l**: Dropdown-created Win+L and Win+Ctrl+L sources and targets are rejected without physically injecting a workstation-lock gesture.

### Key and shortcut behavior

- [ ] **Remap keys to keys or disable them** [ID: KM-KEY-KEY] [ADMIN: NO]
  Test every row with the press/release, held-input and release-order conventions above. Observe the target event/action, suppression of the original and normal input afterward. Win conversions must not open Start accidentally; distinguish any deliberate target-Win behavior from an extra source-key side effect.

  | Source | Target | Observation fixture |
  |---|---|---|
  | A | B | Owned text editor: B replaces A |
  | Ctrl | A | Owned text editor: A, without residual Ctrl |
  | A | Ctrl | Owned text/key observer: target Ctrl participates normally |
  | Win | B | Owned text editor and Start-state observer |
  | B | Win | Owned key/Start-state observer |
  | A | Disable | Owned text/key observer: no A effect |
  | Win | Disable | Owned key/Start-state observer: no Start effect |
  - **KM-KEY-KEY.a-b-tap**: With an owned A to B mapping and ordinary text fixture, press/release A produces B instead of A and subsequent input is not left modified.
  - **KM-KEY-KEY.a-b-hold**: Holding/repeating A with A to B produces repeated target input without A leakage or stuck input after release.
  - **KM-KEY-KEY.ctrl-a-tap**: Ctrl to A press/release produces A; exercise applicable modifier/action release orders and verify ordinary input afterward.
  - **KM-KEY-KEY.ctrl-a-hold**: Ctrl to A held/repeated input produces the target without residual Ctrl, including applicable release orders.
  - **KM-KEY-KEY.a-ctrl-tap**: A to Ctrl press/release provides target Ctrl behavior in an owned observer, with applicable release orders and no stuck modifier.
  - **KM-KEY-KEY.a-ctrl-hold**: A to Ctrl held input participates in the target modifier combination and releases correctly in both orders.
  - **KM-KEY-KEY.win-b-tap**: Win to B press/release produces B without accidentally opening Start or leaving a modifier held.
  - **KM-KEY-KEY.win-b-hold**: Win to B held/repeated input produces the target without source Start leakage, including applicable release orders.
  - **KM-KEY-KEY.b-win-tap**: B to Win press/release produces intended target-Win behavior without an additional accidental Start activation; observe target key state.
  - **KM-KEY-KEY.b-win-hold**: B to Win held input participates in intended Win combinations, with both release orders and no accidental additional Start activation.
  - **KM-KEY-KEY.a-disable-tap**: A to Disable suppresses a press/release A in an owned text/key observer and normal input afterward works.
  - **KM-KEY-KEY.a-disable-hold**: A to Disable suppresses held/repeated A input and leaves no stuck state.
  - **KM-KEY-KEY.win-disable-tap**: Win to Disable suppresses press/release without opening Start or leaving a modifier held.
  - **KM-KEY-KEY.win-disable-hold**: Win to Disable suppresses held/repeated input without Start leakage or stuck modifiers; exercise applicable release orders.

- [ ] **Remap keys to shortcuts** [ID: KM-KEY-SHORTCUT] [ADMIN: NO]
  Test A to Ctrl+V with protected synthetic clipboard text, and B to Win+A with a supported Quick Settings observer. Each target action replaces the source, including held-input/release conditions, and leaves no stuck modifiers. Close only the shell surface opened by the case.
  - **KM-KEY-SHORTCUT.a-paste-tap**: A to Ctrl+V press/release pastes protected synthetic text instead of A, with no residual modifiers.
  - **KM-KEY-SHORTCUT.a-paste-hold**: A to Ctrl+V held/repeated input performs target paste behavior and releases target modifiers correctly.
  - **KM-KEY-SHORTCUT.b-win-a-tap**: B to Win+A press/release invokes Quick Settings rather than B, with owned shell-surface cleanup.
  - **KM-KEY-SHORTCUT.b-win-a-hold**: B to Win+A held/repeated input routes to the target, releases modifiers correctly and does not leak B.

- [ ] **Remap shortcuts to shortcuts** [ID: KM-SHORTCUT-SHORTCUT] [ADMIN: NO]
  Test Ctrl+A to Ctrl+V, Win+A to Ctrl+V, Ctrl+V to Win+A, and Win+A to Win+F. Observe paste or the intended Windows surface instead of the original action for every tap/hold and both modifier-release orders. Win+F needs an installed Feedback Hub and owned launch/closure plan; its absence must not obscure the other rows.
  - **KM-SHORTCUT-SHORTCUT.ctrl-a-paste-tap**: Ctrl+A to Ctrl+V taps paste synthetic text instead of Select all; exercise modifier-first and action-first release orders.
  - **KM-SHORTCUT-SHORTCUT.ctrl-a-paste-hold**: Ctrl+A to Ctrl+V held/repeated input and both release orders preserve target behavior without stuck modifiers.
  - **KM-SHORTCUT-SHORTCUT.win-a-paste-tap**: Win+A to Ctrl+V taps paste synthetic text instead of Quick Settings; both release orders leave ordinary input working.
  - **KM-SHORTCUT-SHORTCUT.win-a-paste-hold**: Win+A to Ctrl+V held/repeated input and both release orders preserve target paste behavior without shell leakage.
  - **KM-SHORTCUT-SHORTCUT.ctrl-v-win-a-tap**: Ctrl+V to Win+A taps open the intended Windows surface rather than paste; test both release orders.
  - **KM-SHORTCUT-SHORTCUT.ctrl-v-win-a-hold**: Ctrl+V to Win+A held/repeated input and both release orders preserve target behavior without stuck modifiers.
  - **KM-SHORTCUT-SHORTCUT.win-a-win-f-tap**: With Feedback Hub installed and owned activation/closure, Win+A to Win+F taps open the intended target instead of Quick Settings, with both release orders.
  - **KM-SHORTCUT-SHORTCUT.win-a-win-f-hold**: With Feedback Hub and owned lifecycle available, Win+A to Win+F held/repeated input and both release orders route correctly and restore ordinary input.

- [ ] **Remap shortcuts to single keys** [ID: KM-SHORTCUT-KEY] [ADMIN: NO]
  Test Ctrl+A to B, Ctrl+A to Win, and Win+A to B. Verify the target text/key behavior, original shortcut suppression and modifier release for each tap/hold and both release orders; use the owned key/Start observer for the Win target.
  - **KM-SHORTCUT-KEY.ctrl-a-b-tap**: Ctrl+A to B taps produce B rather than Select all, with both modifier/action release orders.
  - **KM-SHORTCUT-KEY.ctrl-a-b-hold**: Ctrl+A to B held/repeated input produces the target and both release orders leave no stuck modifiers.
  - **KM-SHORTCUT-KEY.ctrl-a-win-tap**: Ctrl+A to Win taps produce target-Win behavior in an owned key/Start observer, with both release orders and no extra source action.
  - **KM-SHORTCUT-KEY.ctrl-a-win-hold**: Ctrl+A to Win held input and both release orders produce intended target combinations without stuck modifiers.
  - **KM-SHORTCUT-KEY.win-a-b-tap**: Win+A to B taps produce B rather than Quick Settings, with both release orders.
  - **KM-SHORTCUT-KEY.win-a-b-hold**: Win+A to B held/repeated input and both release orders preserve target behavior without shell leakage or stuck modifiers.

- [ ] **Restrict shortcuts to applications** [ID: KM-APP-SCOPE] [ADMIN: NO]
  Run every row in the following matrix independently in owned Edge (`msedge`) and non-admin cmd hosted by Windows Terminal (`windowsterminal`). Use both tap/hold and both modifier-release orders for each row. Observe the target action inside the named application, original-action suppression and ordinary typing afterward; with an unrelated owned foreground application, verify that the same source retains its original behavior. Single-key source mappings are global and are not part of this application-specific matrix.

  | Source | Target | Required observation in each application |
  |---|---|---|
  | Ctrl+A | Ctrl+V | Protected synthetic text is pasted, not selected |
  | Win+A | Ctrl+V | Protected synthetic text is pasted; Quick Settings does not open |
  | Ctrl+V | Win+A | Quick Settings opens; synthetic text is not pasted |
  | Win+A | Win+F | Owned Feedback Hub opens, not Quick Settings |
  | Ctrl+A | B | B replaces Select all |
  | Ctrl+A | Win | Target Win/Start behavior replaces Select all, without residual modifiers |
  | Win+A | B | B arrives; Quick Settings does not open |

  Edge uses an owned editable test page and Terminal a disposable cmd prompt; do not execute submitted fixture text. Missing Feedback Hub blocks only its row; a clipboard-preservation failure blocks only paste-dependent rows, not the remaining rows or applications. Record all seven row outcomes per application; an application child is PASS only when every row and condition passes. Separately map an owned shortcut to Alt+Tab and Alt+F4 in owned windows: focus loss/closure must not leave modifiers stuck or route subsequent remaps to the wrong application.
  - **KM-APP-SCOPE.edge**: In an owned editable Edge page targeted as msedge, all seven KM-APP-SCOPE matrix rows (Ctrl+A to Ctrl+V, Win+A to Ctrl+V, Ctrl+V to Win+A, Win+A to Win+F, Ctrl+A to B, Ctrl+A to Win, Win+A to B) work only in that foreground app. Observe every tap/hold and both release orders, source suppression, ordinary input afterward and original source behavior in an unrelated owned app. Preserve individual blocked rows; no subset establishes this child's PASS.
  - **KM-APP-SCOPE.terminal-user**: In an owned non-admin cmd prompt hosted by Windows Terminal targeted as windowsterminal, all seven KM-APP-SCOPE matrix rows (Ctrl+A to Ctrl+V, Win+A to Ctrl+V, Ctrl+V to Win+A, Win+A to Win+F, Ctrl+A to B, Ctrl+A to Win, Win+A to B) work only in that foreground app. Observe every tap/hold and both release orders, source suppression, ordinary input afterward and original source behavior in an unrelated owned app, without submitting fixture text. Preserve individual blocked rows; no subset establishes this child's PASS.
  - **KM-APP-SCOPE.alt-tab**: An app-specific Alt+Tab target in owned fixtures changes focus without stuck modifiers or subsequent remaps going to the wrong application.
  - **KM-APP-SCOPE.alt-f4**: An app-specific Alt+F4 target closes only an owned window and leaves subsequent input/remap routing correct.

- [ ] **Restrict shortcuts to elevated Terminal** [ID: KM-APP-SCOPE-ADMIN] [ADMIN: YES]
  With authorized elevated PowerToys and an elevated cmd prompt hosted in an owned Windows Terminal window targeted as `windowsterminal`, run all seven rows of the `KM-APP-SCOPE` matrix above using both tap/hold and both modifier-release orders. Verify target action, source suppression, ordinary typing afterward and original source behavior in an unrelated owned foreground application; do not submit fixture text or infer PASS from the non-admin variant or a subset.
  - **KM-APP-SCOPE.terminal-admin**: Requires authorized elevated PowerToys and elevated cmd in an owned Windows Terminal window targeted as windowsterminal. Run all seven KM-APP-SCOPE rows (Ctrl+A to Ctrl+V, Win+A to Ctrl+V, Ctrl+V to Win+A, Win+A to Win+F, Ctrl+A to B, Ctrl+A to Win, Win+A to B), every tap/hold and both release orders. Verify source suppression, ordinary input afterward and original behavior in an unrelated owned app; do not submit fixture text or infer PASS from the non-admin variant or a subset.

- [ ] **Switch remaps while keeping a modifier held** [ID: KM-MODIFIER-CHAIN] [ADMIN: NO]
  Configure Ctrl+D to Ctrl+A and Ctrl+E to Ctrl+V. Hold Ctrl, press/release D then E in an owned text editor; all fixture text is selected then replaced by synthetic clipboard text. Repeat an equivalent Windows-key source pair (Win+D to Ctrl+A, Win+E to Ctrl+V) while holding Win. Release the modifier and verify ordinary typing and no unintended source shell action.
  - **KM-MODIFIER-CHAIN.ctrl**: Hold Ctrl across D then E with Ctrl+D to Ctrl+A and Ctrl+E to Ctrl+V: select all then paste synthetic text; after release ordinary typing works.
  - **KM-MODIFIER-CHAIN.win**: Hold Win across D then E with Win+D to Ctrl+A and Win+E to Ctrl+V: select all then paste synthetic text without source shell actions; ordinary input works after release.

- [ ] **Enable, disable and remove mappings** [ID: KM-ENABLEMENT] [ADMIN: NO]
  Disable/re-enable the module through Settings and observe mapping behavior stop/resume without losing saved rows. For each new-editor category (key/shortcut remap, text, program and URL), toggle an owned row off/on, observe its action stop/resume, then delete it while disabled and confirm it stays absent after reopen. Deleting an enabled owned key mapping also restores ordinary input immediately. Other entries and their enabled states must remain unchanged.
  - **KM-ENABLEMENT.module**: Settings module disable/re-enable stops/resumes mapping behavior without losing saved rows; restore original enabled state.
  - **KM-ENABLEMENT.remap**: An owned key/shortcut remap row stops/resumes when toggled off/on; deleting it while disabled remains absent after reopen, preserving other entries.
  - **KM-ENABLEMENT.text**: An owned text row stops/resumes when toggled off/on; deleting it while disabled remains absent after reopen, preserving other entries.
  - **KM-ENABLEMENT.program**: An owned program row stops/resumes when toggled off/on; deleting it while disabled remains absent after reopen, preserving other entries and launched-process ownership.
  - **KM-ENABLEMENT.url**: An owned URL row stops/resumes when toggled off/on; deleting it while disabled remains absent after reopen, preserving other entries and browser state.
  - **KM-ENABLEMENT.delete-key**: Deleting an enabled owned key mapping removes it from both stores and immediately restores ordinary source-key input without changing other entries.

### Text, program and URL actions

- [ ] **Replace input with text** [ID: KM-TEXT] [ADMIN: NO]
  Create key-to-text and shortcut-to-text mappings with synthetic content; verify exact text in an owned editor and after save/reopen. Exercise single-line, multiline and whitespace-only replacements, plus consecutive activations without dropping or duplicating replacements or crashing the engine. With an owned chat-style fixture, newlines must not submit the message. Activate single-key text replacement while Alt, Win, Ctrl and Shift are held, independently: text still arrives, no accidental menu/Start activation occurs and released modifiers do not remain stuck. If the tested build uses clipboard-based insertion, preserve its complete clipboard first. For a build independently established to use direct text input, keep the clipboard untouched; clipboard-backup capability is not a prerequisite for these text-only actions.
  - **KM-TEXT.key**: A saved/reopened key-to-text mapping inserts exact synthetic single-line text.
  - **KM-TEXT.shortcut**: A saved/reopened shortcut-to-text mapping inserts exact synthetic single-line text.
  - **KM-TEXT.multiline**: Multiline replacement preserves requested line breaks in an owned editor and does not submit an owned chat-style fixture.
  - **KM-TEXT.whitespace**: Whitespace-only text is accepted, persisted and inserted exactly rather than rejected as empty.
  - **KM-TEXT.consecutive**: Consecutive activations insert each requested replacement without drops, duplicates or engine crash.
  - **KM-TEXT.alt**: Single-key text replacement still inserts while Alt is held, without unintended menu activation or stuck Alt afterward.
  - **KM-TEXT.win**: Single-key text replacement while Win is held inserts text without accidental Start activation or stuck Win afterward.
  - **KM-TEXT.ctrl**: Single-key text replacement while Ctrl is held inserts text and does not leave released Ctrl stuck.
  - **KM-TEXT.shift**: Single-key text replacement while Shift is held inserts text and does not leave released Shift stuck.

- [ ] **Run programs with standard context** [ID: KM-PROGRAM] [ADMIN: NO]
  Map a shortcut to an owned harmless executable; verify actual launch, requested arguments and working directory, not just Shell dispatch. Separately test a `.lnk`, app execution alias and associated owned file with their installed handlers. An empty Start in uses an executable's containing directory; an explicit valid directory is honored and an invalid one is rejected. Hidden retains its intended hidden launch behavior with an owned harmless process and explicit hidden-lifetime observer.
  - **KM-PROGRAM.normal**: A saved Run program mapping launches an owned harmless executable with requested arguments and actual ordinary process context.
  - **KM-PROGRAM.shell-targets**: With installed handlers and owned resources, .lnk, app execution alias and associated-file mappings each launch their intended targets.
  - **KM-PROGRAM.directories**: An executable uses its containing directory for blank Start in, honors explicit valid Start in and rejects an invalid configured directory.
  - **KM-PROGRAM.hidden**: With an owned harmless process and explicit hidden-lifetime observer, Hidden launches preserve intended hidden-window behavior.

- [ ] **Run programs with elevated or alternate context** [ID: KM-PROGRAM-ADMIN] [ADMIN: YES]
  Under separately authorized elevated PowerToys, Normal visible launches remain non-elevated (verified on actual target tokens) and both program/folder browse dialogs open and support selection/cancel. Explicit Elevated and Different user require their own authorized accounts/prompts and owned-process cleanup. Do not infer these results from the ordinary executable route.
  - **KM-PROGRAM.normal-from-admin**: Requires authorized elevated PowerToys: Normal visible executable and supported Shell targets launch non-elevated, verified on actual target tokens.
  - **KM-PROGRAM.browse-admin**: Requires authorized elevated editor: both program-file and Start in folder pickers open, support selection and support cancellation.
  - **KM-PROGRAM.elevated**: Requires authorized elevation: explicitly Elevated mappings retain their intended elevated launch behavior and owned-process cleanup.
  - **KM-PROGRAM.different-user**: Requires an authorized alternative account and credential-entry path: Different user retains its selected account context without disclosing credentials.

- [ ] **Open URLs** [ID: KM-URI] [ADMIN: NO]
  Map an owned shortcut to an approved non-sensitive URL, save/reopen and activate it. The intended URL opens in the configured handler; an invalid/empty URL cannot be committed as a valid mapping. Own only the resulting test tab/window and restore it without closing unrelated browser content.
  - **KM-URI.launch**: A saved/reopened URL mapping opens the approved synthetic URL in its configured handler, with owned tab/window cleanup.
  - **KM-URI.invalid**: Empty/invalid URL input cannot commit a valid URL mapping or replace the original saved entry.

### Conditions and list management

- [ ] **Use an Alone tap condition** [ID: KM-ALONE] [ADMIN: NO]
  With the new editor's single-key to key/shortcut action, select Alone (tap), save and reopen; the condition and Alone badge persist. A solo release fires the target once, including after a long hold (there is no hold-timeout contract). Combining the held source with another key, mouse button or wheel preserves the original modifier combination and does not fire the solo action. Mouse movement alone must not cancel the tap. Independently verify that the condition control is unavailable for each unsupported text/program/URL action. Same-key Always/Alone identity and Left/Right conflicts belong to Reject conflicting and forbidden mappings, not this control-availability assertion.
  - **KM-ALONE.persistence**: On a supporting build, single-key to key/shortcut Alone condition and list badge survive save/reopen.
  - **KM-ALONE.solo**: Solo release fires its target once, including after a long hold; no timeout-based cancellation is assumed.
  - **KM-ALONE.keyboard**: Combining a held Alone source with another key preserves original modifier combination and suppresses the solo action.
  - **KM-ALONE.mouse-button**: With an owned mouse-capable fixture, combining a held Alone source with a button preserves the modifier-click and suppresses the solo action.
  - **KM-ALONE.wheel**: With an owned wheel observer, combining a held Alone source with wheel input preserves the modified wheel action and suppresses the solo action.
  - **KM-ALONE.mouse-move**: Mouse movement alone while the Alone source is held does not cancel its release-triggered solo action.
  - **KM-ALONE.gating**: Independently selecting each unsupported text, program and URL action exposes no usable Alone condition control. Same-key Always/Alone identity and Left/Right conflicts are covered only by KM-VALIDATION.conditions and KM-VALIDATION.modifier-sides.

- [ ] **Search and filter the mapping list** [ID: KM-FILTER] [ADMIN: NO]
  Use owned rows spanning key names, replacement text, URL, program path and target app. Case-insensitive substring search matches each field. Win/Ctrl/Alt/Shift filters use trigger modifiers, multiple modifier filters combine with OR, app choices distinguish All apps, Global only and a named app, and different filter categories combine with AND. A no-match view offers Clear filters and is distinct from an actually empty configuration. Clearing restores rows; filtering does not change saved mappings or persist as configuration.
  - **KM-FILTER.text**: Case-insensitive substring search matches owned key names, replacement text, URL, program path and target app.
  - **KM-FILTER.modifiers**: Win/Ctrl/Alt/Shift filters use trigger modifiers and multiple selected modifiers combine with OR.
  - **KM-FILTER.apps**: All apps, Global only and a named app produce the corresponding owned rows.
  - **KM-FILTER.combined**: Text, modifier and app categories combine with AND.
  - **KM-FILTER.empty-clear**: No matches exposes Clear filters, differs from an empty configuration, and clearing restores all owned rows.
  - **KM-FILTER.nonpersistent**: Filtering does not mutate persisted mappings or become persisted configuration.

- [ ] **Delete only selected visible rows** [ID: KM-BULK] [ADMIN: NO]
  Enter Select mode on a filtered owned list, select multiple rows across sections and verify the selected count. Cancel selection and separately cancel the delete confirmation: both retain all rows. Confirm deletion and verify only selected visible rows disappear from UI and both stores; hidden/unselected entries survive. Reopen to check persistence, then restore the owned fixture.
  - **KM-BULK.selection-cancel**: Select mode counts selected visible rows across sections; canceling selection preserves all rows.
  - **KM-BULK.confirmation-cancel**: Canceling the bulk delete confirmation preserves every saved row.
  - **KM-BULK.delete**: Confirming deletes only selected visible rows from UI and both stores, preserving hidden and unselected rows.
  - **KM-BULK.reopen**: Reopening retains the bulk deletion and surviving entries before owned-fixture restoration.

### Modifier compatibility and presentation

- [ ] **Remap a modifier without system-key side effects** [ID: KM-MODIFIER-OUTPUT] [ADMIN: NO]
  Map Left Alt to Backspace in an owned editor with known text. Tapping deletes one character, not an Alt+Backspace action/whole word; holding repeats the intended deletion and releasing leaves no Alt/menu state. Where a message-level observer is used, distinguish normal target-key input from unintended system-key delivery.
  - **KM-MODIFIER-OUTPUT.tap**: Left Alt to Backspace tap deletes one character in known owned text, not an unintended Alt+Backspace/whole-word action.
  - **KM-MODIFIER-OUTPUT.hold**: Left Alt to Backspace held input repeats intended deletion and leaves no Alt/menu state after release; message-level evidence distinguishes unintended system-key delivery where available.

- [ ] **Theme the new editor** [ID: KM-APPEARANCE] [ADMIN: NO]
  With the new editor open, use Windows Settings > Personalization > Colors to change the default app mode between Light and Dark, preserving Windows mode and other personalization settings. First observe the editor's client area actually changing theme; then verify that the active title bar's minimize, maximize/restore and close glyphs remain visible with the corresponding dark-on-light or light-on-dark foreground. Keep the same activation/hover state for both captures, and verify the current mapping remains intact. PowerToys Settings' own app theme and title-bar background brightness alone do not establish this result. Restore the original app mode and affected Settings windows.
  - **KM-APPEARANCE.theme**: Changing Windows default app mode between Light and Dark through Personalization > Colors changes the open new editor's client theme; its active minimize, maximize/restore and close glyphs use visible dark-on-light or light-on-dark foreground with unchanged activation/hover conditions. Mapping state stays intact. Restore app mode, preserve Windows mode and unrelated personalization, and restore affected Settings windows. A PowerToys Settings-only theme change or caption-background measurement is insufficient.

### Deployment

- [ ] **Inspect declarative profile resource** [ID: KM-DSC] [ADMIN: NO]
  Independently exercise the installed PowerToys profile resource's read-only get/export/schema/manifest commands and test against its just-read current profile. Verify the resource identity and schema, matching get/export content and a true desired-state result, without changing either mapping store or exporting private entries. Direct read-only resource calls do not require a standalone DSC v3 installation or a replacement fixture.
  - **KM-DSC.read**: Direct installed PowerToys profile resource get/export/schema/manifest calls expose the KeyboardManagerProfile identity and schema; get/export content agrees and test of the just-read profile reports true. Both mapping stores remain unchanged and private entries are not exported. Standalone DSC v3 and a replacement fixture are not prerequisites for these reads; empty-profile reads do not prove friendly-key round trips or deployment.
