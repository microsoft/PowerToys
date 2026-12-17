# Quick Accent - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with an owned, non-elevated text fixture.
- `[ID: ...]` - stable case identifier; report the children independently.
- Environment-dependent children remain required and are reported separately when their fixture is unavailable. A configured value alone does not establish its effect.

## Fixtures & conventions

- Use an owned Notepad document, never an existing user tab. Record its exact window/process and keyboard layout. Keep a second owned text window for focus-transfer checks.
- Unless a case selects another mode, use **Left, Right or Space** with a mapped Latin letter; explicitly prepare each case rather than inheriting the previous mode or selection.
- Preserve original enablement, all Quick Accent settings, and the existence/bytes of `UsageInfo.json` before activation: opening the toolbar with frequency sorting off can clear usage history. Restore after the last module shutdown/startup.
- Change settings through the shipped Settings UI. Keep clipboard payloads private; reference-guide copying requires the supported preservation guard, not a text-only backup of arbitrary formats.
- Capture only owned text, the Quick Accent toolbar and its Settings surfaces. Keep screenshots as candidates, not accepted visual baselines. See the [fixture guide](../quick-accent-fixtures.md) for input, preservation and cleanup.
- Establish that the installed build supports the required toolbar, press-and-hold and reference-guide controls. Keep build/source applicability evidence in the run inputs, not inferred from a version prefix.

## Quick Accent (18 items)

### Activation and text entry

- [ ] **Trigger-key activation, navigation, and insertion** [ID: QA-ARROWS] [ADMIN: NO]
  Enable Quick Accent, select **Left, Right or Space** and French with frequency sorting off, and hold `a` in the owned Notepad document. Activate separately with Left and Right; the toolbar appears without taking text focus. Cycle in both directions, including wrapping, and release `a`. Exactly the selected accented letter replaces the base letter, and the toolbar disappears.
  With the same settings, start a fresh held-`a` gesture and activate with Space. Navigate forward with Space and backward with Shift+Space, including both wrap boundaries. Release the letter; insert the selected character exactly once and leave no held Shift state. Record Left, Right, Space-forward and Shift+Space-backward observations independently; one trigger path does not substitute for another.
  - **QA-ARROWS-LEFT**: Left activation shows the non-activating toolbar; bidirectional navigation wraps; release inserts exactly the selected accent.
  - **QA-ARROWS-RIGHT**: Right activation shows the non-activating toolbar; bidirectional navigation wraps; release inserts exactly the selected accent.
  - **QA-SPACE-FORWARD**: Space activates and advances, wrapping last to first.
  - **QA-SPACE-BACKWARD**: Shift+Space moves backward, wrapping first to last; release commits once without stuck Shift.

- [ ] **Enablement and activation choices** [ID: QA-MODES] [ADMIN: NO]
  Disable Quick Accent and verify ordinary letters/triggers no longer produce its toolbar or accented insertion. Re-enable and check Arrows only, Space only, and Either: each permitted trigger opens the toolbar, each disallowed trigger behaves normally. Revisit Settings and verify the selected mode persists.
  - **QA-MODES-DISABLED**: Disabled Quick Accent does not activate or insert accents.
  - **QA-MODES-ARROWS**: Both arrows activate in Arrows mode; Space passes through.
  - **QA-MODES-SPACE**: Space activates in Space mode; both arrows pass through.
  - **QA-MODES-EITHER**: All three triggers activate in Either mode; the selected mode persists after revisiting Settings.

- [ ] **Input delay and false starts** [ID: QA-DELAY] [ADMIN: NO]
  For trigger-key activation, compare input delays of 300 ms and 900 ms. Use timestamped input/observation well below and above each configured threshold, not a tight timing tolerance. An early release leaves normal text and passes the Space/arrow action through; a sustained gesture opens the toolbar. Rapid canceled gestures must not reveal a stale toolbar. Subsequent ordinary typing must not behave as if the owner letter were still down.
  - **QA-DELAY-300**: Below/above 300 ms observations distinguish false starts and sustained activation; Space and both arrow false starts retain normal behavior.
  - **QA-DELAY-900**: Below/above 900 ms observations distinguish false starts and sustained activation; Space and both arrow false starts retain normal behavior.
  - **QA-DELAY-REARM**: Rapid canceled gestures leave no stale popup or stuck-letter behavior in subsequent typing.

- [ ] **Press-and-hold activation** [ID: QA-HOLD] [ADMIN: NO]
  Choose **Press and hold the letter** and compare hold durations of 500 ms and 1000 ms. A quick tap produces one base letter; a sustained hold opens the toolbar without a trigger. Release without selecting to keep the base letter; navigate with Space/arrows and release to replace it. Ordinary Ctrl+A must remain a shortcut. A pre-threshold Space, Left or Right, or a different supported letter cancels the pending gesture; it must not reappear later or replace intervening text. A fresh gesture must still work.
  - **QA-HOLD-500**: At 500 ms configuration, quick tap, sustained hold, unselected release, navigation and selected release behave as specified.
  - **QA-HOLD-1000**: At 1000 ms configuration, quick tap, sustained hold, unselected release, navigation and selected release behave as specified.
  - **QA-HOLD-CANCEL**: Pre-threshold Space, Left, Right and a different supported letter independently cancel without delayed appearance or replacing intervening text; fresh activation succeeds.
  - **QA-HOLD-SHORTCUT**: Ctrl+A remains a normal shortcut without activating the toolbar.

- [ ] **Focus loss and repeated gestures** [ID: QA-FOCUS] [ADMIN: NO]
  With a visible toolbar, move focus to the second owned text window before releasing the letter. The toolbar cancels without inserting an accent in either window; return and activate again successfully. Repeat with a pending, not-yet-visible gesture. Test a different HWND in the same process separately from a different process when those owned fixtures are available.
  - **QA-FOCUS-PROCESS**: Visible and pending gestures cancel on transfer to an owned different process without accent insertion; fresh activation succeeds.
  - **QA-FOCUS-WINDOW**: Prerequisite: Two owned text HWNDs in the same process. Visible and pending gestures cancel on transfer to a different same-process HWND without accent insertion.

### Character sets and ordering

- [ ] **Character-set selection** [ID: QA-LANGUAGES] [ADMIN: NO]
  Select Currency alone: `a` has no toolbar while `s` offers currency characters. Select French and verify its `e` accents, then All available and verify both French `e` accents and a non-French mapping are available. Reopen the picker and verify persistence. In the character-set dialog, search for a set, change a selection, clear the search and verify hidden selections survive. Cancel must preserve the previous selection; Save commits it. With zero sets selected, Save is disabled rather than committing an unusable configuration.
  - **QA-LANGUAGES-CURRENCY**: Currency alone has no A mapping and has S currency mappings.
  - **QA-LANGUAGES-ALL**: French E accents and a non-French mapping are accessible with All available; selection persists.
  - **QA-LANGUAGES-DIALOG**: Filtering retains hidden selections; Cancel discards draft changes and Save commits; zero-selection Save is disabled.

- [ ] **Character mapping regressions** [ID: QA-MAPPINGS] [ADMIN: NO]
  Select each set in the matrix below independently. For every row, verify the stated characters in the toolbar and insert one stated character into owned text, comparing Unicode code points rather than glyph similarity. These are explicit regression probes, not a claim of exhaustively verifying every language/key mapping.

  | Set | Physical key | Required characters / condition |
  |---|---|---|
  | Currency | P; Z | P includes U+20B1; Z has no plain `z` pseudo-accent |
  | Icelandic | I | U+00ED |
  | Pitjantjatjara | L, N, R, T | U+1E3B, U+1E49, U+1E5F, U+1E6F respectively |
  | Belarusian Latin; Belarusian Cyrillic | U | U+016D; U+045E respectively |
  | Bulgarian | I, E, comma | U+045D (not U+0439); U+20AC; U+201E and U+201C |
  | Greek; Hebrew; Vietnamese | E; N; D | U+20AC; U+20AA; U+20AB respectively |
  | Greek polytonic | A | U+03B1 and U+1F00 |
  | Spanish; Catalan | 1, slash | U+00A1 and U+00BF in each set; record layout and Shift state |
  | Special characters | minus; N; Shift+N | U+2013 before U+2014; U+207F; U+1D3A |
  | Special characters | A; 9; P; slash; comma | U+1D43 and U+2090; U+208D and U+207D; U+2030 and U+2031; U+203D and U+2E18; U+27E8 and U+27E9 |
  | International Phonetic Alphabet | M; E; period | U+0271; U+025A; U+0361 and U+035C |
  | German | comma | U+201E and U+201C; no math-operator substitutions |
  - **QA-MAPPINGS-CURRENCY**: Verify every Currency row probe and insert its specified P character.
  - **QA-MAPPINGS-ICELANDIC**: Verify and insert the Icelandic I row.
  - **QA-MAPPINGS-PJT**: Verify and insert all four Pitjantjatjara row mappings.
  - **QA-MAPPINGS-BELARUSIAN**: Verify and insert both Belarusian U variants independently.
  - **QA-MAPPINGS-BULGARIAN**: Verify I correction, Euro and quote mappings; insert one stated character for each key.
  - **QA-MAPPINGS-MONEY**: Verify and insert Greek Euro, Hebrew Shekel and Vietnamese Dong independently.
  - **QA-MAPPINGS-GRC**: Verify Greek polytonic A row and insert a stated character.
  - **QA-MAPPINGS-INVERTED**: Verify and insert inverted exclamation/question marks for Spanish and Catalan; record layout/Shift.
  - **QA-MAPPINGS-SPECIAL**: Verify every Special matrix key/character and ordering condition; insert a stated character for each key.
  - **QA-MAPPINGS-IPA**: Verify every IPA matrix key/character; insert a stated character for each key.
  - **QA-MAPPINGS-QUOTES**: Verify German comma quotes without math substitutions and insert a quote.

- [ ] **Frequency ordering** [ID: QA-FREQUENCY] [ADMIN: NO]
  With preserved usage history and French selected, enable frequency ordering, select one accent repeatedly enough to exceed its measured baseline count, and reopen the toolbar. Its order must reflect usage; compare counters privately and actual displayed ordering. Disable sorting and verify the language's normal order returns. Do not erase existing usage data to create the fixture.
  - **QA-FREQUENCY-ON**: Usage ordering follows controlled increments relative to preserved counters and visible list.
  - **QA-FREQUENCY-OFF**: Disabling sorting restores normal language order; original usage history is restored after the run.

- [ ] **Initial arrow selection** [ID: QA-INITIAL] [ADMIN: NO]
  With a multi-character French list, turn Always start on the first character on. Both Left and Right activation must initially select the first item. Turn it off and verify Left and Right resume their respective middle-adjacent starting positions. Check the visible selection and committed character independently.
  - **QA-INITIAL-ON**: With start-from-left on, both arrows select the first item and commit that item.
  - **QA-INITIAL-OFF**: With start-from-left off, Left/Right select their middle-adjacent initial items and commit those items.

### Toolbar layout and appearance

- [ ] **Every toolbar position** [ID: QA-POSITIONS] [ADMIN: NO]
  Exercise Top center, Bottom center, Left, Right, Top right corner, Top left corner, Bottom right corner, Bottom left corner and Center. Each toolbar must appear at the chosen location within the active monitor's work area without clipping. Record geometry/DPI. Repeat on a second monitor with different DPI if available; keep that condition separate from the ordinary nine-position matrix.
  - **QA-POSITIONS-PRIMARY**: All nine named positions match active work-area geometry without clipping; retain each row's observation.
  - **QA-POSITIONS-MIXED-DPI**: Prerequisite: Two monitors with different DPI. All nine positions work on the second active monitor without scaling/placement drift.

- [ ] **Descriptions, list sizing, and selection visibility** [ID: QA-DESCRIPTIONS] [ADMIN: NO]
  Toggle Unicode descriptions off and on for a short list. All character cells, including the last selection, remain fully visible without unnecessary horizontal scrolling. With descriptions on, select a single-code-point accent and the Special `C` entry U+00B0 U+0043; the code-point/name description must correspond to the selected text and remain readable.
  Then use All available and a key whose list is wider than the current work area. Navigate to the last item and back to the first, with descriptions both off and on. The horizontal scrollbar appears only for overflow; the selected item scrolls into view and its highlight is actually painted at each boundary. Verify insertion of the final selected character. A selected UIA flag alone is not proof of a visible highlight. Retain independent observations for short and overflowing lists with descriptions off and on; neither list-size condition replaces the other.
  - **QA-DESCRIPTIONS-OFF**: Short-list cells and last highlight remain visible without unnecessary scrolling.
  - **QA-DESCRIPTIONS-ON**: Single-code-point and U+00B0 U+0043 descriptions correspond to selection; short-list cells remain visible.
  - **QA-OVERFLOW-OFF**: With descriptions off, scrollbar appears for overflow only; both edge selections scroll into view with painted highlights and selected insertion.
  - **QA-OVERFLOW-ON**: With descriptions on, scrollbar appears for overflow only; both edge selections scroll into view with painted highlights and selected insertion.

- [ ] **First frame and theme** [ID: QA-RENDER] [ADMIN: NO]
  Record activation of different short and overflowing lists, dismiss, then reactivate. The first visible toolbar must show the current list rather than blank/stale contents or a clipped intermediate layout. Check ordinary light/dark appearance where a reversible supported theme control is available. Record frame cadence; a settled screenshot cannot establish first-frame behavior.
  - **QA-RENDER-FIRST**: Recorded first-visible frames for alternating lists have current, nonblank, unclipped content; record capture cadence.
  - **QA-RENDER-THEME**: Prerequisite: Reversible supported light/dark theme control. Both themes render legibly without losing selection or activation.

### Exclusions and integration

- [ ] **Application exclusion** [ID: QA-EXCLUSIONS] [ADMIN: NO]
  Add the owned Notepad executable to exclusions through Settings. Activation must be suppressed there but continue in a different, unexcluded owned text process. Remove only the test entry and verify Notepad activation returns. Preserve pre-existing exclusions and report both applications independently.
  - **QA-EXCLUSIONS-BLOCK**: Owned excluded Notepad suppresses activation while a separate unexcluded owned process still activates.
  - **QA-EXCLUSIONS-RESTORE**: Removing only the added exclusion restores Notepad activation and preserves prior exclusions.

- [ ] **Game-mode suppression** [ID: QA-GAME] [ADMIN: NO]
  When an authorized game-mode foreground fixture is available, enable prevention in game mode and verify no toolbar there; disable prevention and verify activation. Outside game mode, normal activation must still work. Do not install a game or change system gaming policy to manufacture this condition.
  - **QA-GAME-NORMAL**: Prevention enabled does not block the ordinary non-game text fixture.
  - **QA-GAME-ACTIVE**: Prerequisite: Authorized active game-mode fixture. Prevention on suppresses activation in game mode; prevention off permits it.

- [ ] **Downstream shortcut state** [ID: QA-HOOKS] [ADMIN: NO]
  When Keyboard Manager is enabled and its active profile JSON is preserved via `Get-PtFileSnapshot`, configure a temporary collision-checked shortcut-to-shortcut remap (e.g. `LCtrl+LShift+F9 → LCtrl+LShift+K`, verified active before testing) alongside an owned input-event observer (`Show-PtDesktopFixture.ps1`). Perform false-start Quick Accent gestures, then trigger the remapped shortcut: every owner key-up must reach the observer and the remap must still execute. During a Quick Accent commit, observe injected Backspace/Unicode/arrow events via a read-only `WH_KEYBOARD_LL` capture (`Invoke-PtQuickAccentLlKeyCapture`) to verify they carry `dwExtraInfo = 0x110` (`CENTRALIZED_KEYBOARD_HOOK_DONT_TRIGGER_FLAG`) and do not retrigger unrelated centralized shortcuts. Restore the exact KBM profile bytes, signal reload, and verify live runtime undo. Retain as `BLOCKED` only if Keyboard Manager is disabled or store preservation fails.
  - **QA-HOOKS-KEYUP**: With Keyboard Manager enabled and its active profile preserved/restored, a temporary shortcut-to-shortcut remap and Show-PtDesktopFixture.ps1 observer confirm false-start owner key-up reaches downstream and the remap still executes; verify byte-exact file restoration and live runtime undo.
  - **QA-HOOKS-INJECTION**: Using Invoke-PtQuickAccentLlKeyCapture during a Quick Accent commit, verify injected Backspace and Unicode/arrow events carry dwExtraInfo = 0x110 (CENTRALIZED_KEYBOARD_HOOK_DONT_TRIGGER_FLAG) and do not retrigger unrelated centralized shortcuts.

### Reference guide and Settings

- [ ] **Reference-guide browsing** [ID: QA-GUIDE] [ADMIN: NO]
  Open **Character reference guide** from Quick Accent Settings. Selected sets appear first, other sets beneath alphabetically within their language/special groups. Filter by a single character and the sequence U+00B0 U+0043; only sets containing that query remain, with their other mappings retained. A query with no mappings shows the empty state, and clearing it restores the list. Hover a character for its Unicode description; combining marks use a dotted-circle display aid. Closing/back navigation returns to the originating Settings surface.
  - **QA-GUIDE-ORDER**: Guide opens with selected sets first and others alphabetically within language/special groups; return restores originating Settings surface.
  - **QA-GUIDE-FILTER**: Single-character and multi-code-point queries retain only matching sets, keeping all mappings inside them; no-match and cleared queries show empty/restored content.
  - **QA-GUIDE-DESCRIPTION**: Hover shows the correct Unicode description; combining marks have dotted-circle display aid.

- [ ] **Reference-guide copying** [ID: QA-COPY] [ADMIN: NO]
  With the supported private clipboard guard, click an ordinary character and then a combining mark in the guide. Each copies its exact underlying text; the dotted-circle display aid is not copied. Restore and verify the original clipboard formats and payloads without exposing them in evidence.
  - **QA-COPY-ORDINARY**: Prerequisite: Clipboard formats supported by preservation guard. Click copies exact ordinary character and restores private baseline.
  - **QA-COPY-COMBINING**: Prerequisite: Clipboard formats supported by preservation guard. Click copies underlying combining mark without dotted circle and restores private baseline.

- [ ] **Settings sizing and localization** [ID: QA-SETTINGS] [ADMIN: NO]
  Resize the owned/reversibly positioned Settings surface smaller and larger. Character-set selection, search and Save/Cancel remain reachable without the old clipped fixed-column layout. In an existing non-English Windows/app locale, verify the module's Settings labels, set names and attribution wording are localized where translations ship; proper names remain intact. Do not change Windows language or sign out as part of ordinary coverage.
  - **QA-SETTINGS-SIZE**: At smaller/larger supported sizes all character-set selection/search/Save/Cancel controls remain reachable.
  - **QA-SETTINGS-LOCALE**: Prerequisite: Existing non-English Windows/app locale with shipped translations. Module Settings/set/attribution labels use available translations and preserve proper names.
