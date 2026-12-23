# Text Extractor - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Use a disposable, clearly rendered text/blank scene. Guard OCR copies under the declared clipboard policy. Check cancellation and blank-region behavior against the immediately preceding clipboard state, before cleanup.
- Preserve original module enablement, shortcut, preferred language, Settings page/placement, pointer and foreground. Restore originals, not defaults; leave unrelated user windows and settings untouched.
- Measure physical display bounds and DPI. Mixed-DPI, negative-origin, additional OCR-language and non-English UI conditions require those actual environments; do not install languages or rearrange displays to manufacture coverage.
- Use the shared [session-safety](../guides/session-safety.md), [clipboard](../guides/clipboard-guard.md), [shortcut](../guides/shortcut-recorder.md) and [capture](../guides/helper-workflow.md) contracts. Keep per-condition observations even when cases share setup.
- WinUI-specific cases require a build containing the Text Extractor WinUI migration. Do not use legacy WPF control names or a named event as proof of a physical shortcut.

## Text Extractor (15 items)

### Activation and dismissal

- [ ] **Activate, cancel and reactivate** [ID: TE-ACTIVATION] [ADMIN: NO]
  Enable Text Extractor through Settings. From a normal-user owned foreground scene, press its current shortcut and observe the overlay. Press Escape and observe dismissal, activate again, then right-click the selection surface and choose Cancel. All overlays must disappear after each cancellation without changing the clipboard.
  - **TE-ACTIVATION.shortcut**: Enable through Settings and activate the current shortcut from a normal-user owned foreground scene; observe the overlay.
  - **TE-ACTIVATION.escape**: Escape closes all overlays and leaves the clipboard unchanged.
  - **TE-ACTIVATION.reopen**: The same shortcut reopens the overlay after Escape.
  - **TE-ACTIVATION.context-cancel**: Right-click the selection surface and choose Cancel; all overlays close without changing the clipboard.

- [ ] **Disable and restore activation** [ID: TE-DISABLE] [ADMIN: NO]
  First establish successful shortcut activation. Disable the module through Settings, verify the switch and persisted enabled state are off, and verify that the same shortcut no longer opens an overlay. Re-enable it and verify activation works again; restore the original enablement.
  - **TE-DISABLE.off**: After proven shortcut activation, disable through Settings; UI and persisted enabled state are off and the same shortcut does not open the overlay.
  - **TE-DISABLE.reenable**: Re-enable through Settings and observe successful activation; restore original enablement.

- [ ] **Named-event activation** [ID: TE-EVENT] [ADMIN: NO]
  With the module enabled and no overlay open, signal its existing show event. Observe the overlay and dismiss it. This checks the integration route, not the keyboard binding.
  - **TE-EVENT.show**: The enabled module's existing show event opens an overlay that can be dismissed; this is not keyboard-binding evidence.

### Text capture and formatting

- [ ] **Region, word and empty capture** [ID: TE-CAPTURE] [ADMIN: NO]
  Render `PowerToys Text Extractor` at a readable size on a plain background and select the text region. The clipboard must contain the fixture's words in order and the overlay must close. Reopen over the same fixture and click the word `PowerToys`; only that word must be copied. Over an owned blank region, capture must leave the clipboard unchanged and display a recoverable no-text message with the overlay still open.
  - **TE-CAPTURE.region**: Select rendered PowerToys Text Extractor; clipboard contains those words in order and the overlay closes.
  - **TE-CAPTURE.word**: Click the rendered PowerToys word; only that word is copied and the overlay closes.
  - **TE-CAPTURE.blank**: Capture a blank owned region; no clipboard change, recoverable no-text message, and overlay remains open.

- [ ] **Formatting modes** [ID: TE-FORMAT] [ADMIN: NO]
  Capture two distinct rendered lines in single-line mode and verify their words are joined without a line break. Capture a clearly spaced two-row, two-column table in table mode and verify row order and tab-separated columns. Independently press S and T twice and verify each corresponding toolbar toggle changes and returns to its initial state.
  - **TE-FORMAT.single-line**: Single-line capture joins both rendered lines in order without line breaks.
  - **TE-FORMAT.table**: Table capture preserves two rendered rows and tab-separated columns in a clearly spaced two-column fixture.
  - **TE-FORMAT.s**: S changes the single-line toolbar toggle; a second S restores its initial value.
  - **TE-FORMAT.t**: T changes the table toolbar toggle; a second T restores its initial value.

- [ ] **Selection interaction and release** [ID: TE-SELECTION] [ADMIN: NO]
  Drag an owned selection, hold Shift while moving it, and verify that it translates without resizing before capture. During a separate drag, cancel with Escape and verify all overlays close, no text is copied, and cursor clipping returns to its original bounds. Move the pointer across the selection interior and verify the crosshair stays visible; exclude toolbar and display edges from this check.
  - **TE-SELECTION.shift**: While dragging, Shift-movement translates the selected region without resizing before capture.
  - **TE-SELECTION.cancel-clip**: Escape during a drag closes overlays, copies nothing, and restores the original cursor clipping bounds.
  - **TE-SELECTION.crosshair**: The crosshair remains visible while moving through the selection interior, excluding toolbar and display edges.

- [ ] **Recovery after empty capture** [ID: TE-ERROR] [ADMIN: NO]
  On WinUI builds, capture an owned blank region. The error message must appear below, not over, the language/mode/Settings/Cancel controls. Without refocusing the toolbar, exercise S, T and each available numbered language shortcut (up to nine), observing their state changes, then cancel.
  - **TE-ERROR.layout**: On WinUI builds, the blank-capture error appears below every toolbar control without overlap.
  - **TE-ERROR.keyboard**: After blank capture and without refocusing, S, T and every available language number among 1-9 change the corresponding state; cancellation remains usable.

### OCR language and displays

- [ ] **Overlay language selection** [ID: TE-LANGUAGE] [ADMIN: NO]
  With at least two installed OCR languages, right-click and select a different language; verify the checked menu item and toolbar selection agree and capture a known readable sample in that language. Independently choose a language from the toolbar and verify the menu agrees. For every installed language among the first nine, press its displayed number shortcut and verify the corresponding selection.
  - **TE-LANGUAGE.context**: With at least two OCR languages, a right-click language change updates checked menu and toolbar state and recognizes a known sample in the selected language.
  - **TE-LANGUAGE.toolbar**: With at least two OCR languages, change the toolbar language and verify the context-menu checked item agrees.
  - **TE-LANGUAGE.numbers**: For every installed OCR language among the first nine, press its displayed number shortcut and observe the corresponding selected language.

- [ ] **Capture across displays** [ID: TE-DISPLAYS] [ADMIN: NO]
  In a multi-monitor environment, capture an owned text sample separately on every display and verify its words. Repeat across displays with different DPI, retaining each display's physical bounds and scale; if a display has a negative virtual-desktop origin, verify capture there too. While overlays coexist, change language and formatting on one display and verify the state is synchronized on the others.
  - **TE-DISPLAYS.all**: With multiple monitors, capture owned known text separately on every monitor and verify the words.
  - **TE-DISPLAYS.mixed-dpi**: With multiple monitors at different DPI, verify capture on each, recording physical bounds and scale separately.
  - **TE-DISPLAYS.negative-origin**: With a negative-origin display, verify correct text capture on that display.
  - **TE-DISPLAYS.synchronized**: With multiple overlays open, change language and formatting on one monitor and observe synchronized state on every other overlay.

### Settings and entry points

- [ ] **Change the activation shortcut** [ID: TE-SHORTCUT] [ADMIN: NO]
  Choose a collision-checked temporary binding through the Settings shortcut recorder and Save. Verify the persisted key and all modifiers, activation by the new binding, and nonactivation by the old binding. Restore the exact original shortcut through the recorder and verify it activates again.
  - **TE-SHORTCUT.save**: Save a collision-checked temporary shortcut through Settings; verify persisted code and all modifiers.
  - **TE-SHORTCUT.new**: The saved temporary shortcut activates the overlay.
  - **TE-SHORTCUT.old**: The former shortcut does not activate after the replacement is saved.
  - **TE-SHORTCUT.restored**: Restore the exact original shortcut through the recorder and verify activation.

- [ ] **Set the preferred OCR language** [ID: TE-PREFERRED] [ADMIN: NO]
  With a second OCR language available, change the preferred language through Settings and verify its persisted native name. Open a new overlay and verify it starts in that language and captures a known sample correctly. Restore the original preference and verify a fresh overlay uses the original preference or its documented input-language fallback.
  - **TE-PREFERRED.save**: With a second installed OCR language, change the Settings preference and verify the persisted native language name.
  - **TE-PREFERRED.applied**: A new overlay starts in the new preferred language and captures a known sample correctly.
  - **TE-PREFERRED.restored**: Restore the original preference; a fresh overlay uses that preference or the documented input-language fallback.

- [ ] **Open Settings from the overlay** [ID: TE-SETTINGS-ENTRY] [ADMIN: NO]
  On WinUI builds, activate and use the toolbar Settings button; verify the Text Extractor Settings page opens and overlays close. Repeat using the right-click Settings item. Preserve the original Settings window's page, expansion, scroll and placement.
  - **TE-SETTINGS-ENTRY.toolbar**: On WinUI builds, the toolbar Settings button closes overlays and opens the Text Extractor Settings page.
  - **TE-SETTINGS-ENTRY.context**: On WinUI builds, the right-click Settings item closes overlays and opens the Text Extractor Settings page.

- [ ] **Localized attribution link** [ID: TE-ATTRIBUTION] [ADMIN: NO]
  On builds with localizable Settings attribution links, inspect Text Extractor's attribution label in an available non-English UI and activate it in an owned browser tab. Verify it reaches the Text-Grab project; close only the owned tab and restore the original language/Settings state.
  - **TE-ATTRIBUTION.localized-link**: With non-English Settings UI on a build containing localizable attribution links, inspect the localized label and open Text-Grab in an owned browser tab; restore tab/language/Settings state.

### Appearance and conditional release checks

- [ ] **Theme and translated overlay** [ID: TE-APPEARANCE] [ADMIN: NO]
  In light and dark Windows app themes, independently inspect the overlay toolbar, menu and error message for readable labels/icons and unclipped, nonoverlapping controls. In an installed non-English UI, verify the overlay labels/tooltips/error text are translated rather than resource keys. Theme/language transitions require a reversible UI route and original-state restoration.
  - **TE-APPEARANCE.light**: In light Windows app theme, inspect toolbar, context menu and error text for readable, unclipped, nonoverlapping controls.
  - **TE-APPEARANCE.dark**: In dark Windows app theme, inspect toolbar, context menu and error text for readable, unclipped, nonoverlapping controls.
  - **TE-APPEARANCE.localized**: With installed non-English UI, inspect translated overlay labels, tooltips and error text; resource keys must not appear.

- [ ] **Managed enablement** [ID: TE-POLICY] [ADMIN: YES]
  In an authorized disposable policy fixture, verify forced-disabled Text Extractor cannot be enabled or activated, and forced-enabled Text Extractor cannot be disabled and still activates. Retain these as separate conditions; preserve exact original policy presence, type and value. Do not modify organization-managed policy on a shared machine.
  - **TE-POLICY.disabled**: In an authorized disposable policy fixture, forced-disabled Text Extractor cannot be enabled or activated; restore exact original policy state.
  - **TE-POLICY.enabled**: In an authorized disposable policy fixture, forced-enabled Text Extractor cannot be disabled and can activate; restore exact original policy state.
