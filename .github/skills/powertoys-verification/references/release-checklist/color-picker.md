# Color Picker - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated Runner/session.
- `[ID: ...]` - stable scenario identifier; all retained children remain independently reportable.
- `[CLARITY: REWRITTEN]` - an existing requirement has an explicit executable interpretation.

## Fixtures & conventions

- Use a test-owned known-color surface and disposable history colors. Preserve settings,
  history, window placement and any companion state before mutation; restore the exact
  original values and close only test-owned surfaces. Declare and verify the [clipboard policy](../guides/clipboard-guard.md).
- Confirm the installed UI stack and activation model. The three picker/editor user flows
  can be configured through activation and mouse-button settings, not necessarily three
  identically named options. A later WinUI artifact requires its migration inclusion to be
  recorded; an earlier WPF observation is not WinUI evidence.
- Missing elevation blocks only that condition. Do not disrupt the shared session or
  manufacture registry/elevation fallback conditions without authorization.
- Use the [module profile](../modules/color-picker.md) for interaction/restoration.

## Color Picker (13 items)

### Activation and entry points

- [ ] **Configured shortcut, rebinding and narrow Settings layout** [ID: CP-BINDINGS] [ADMIN: NO] [CLARITY: REWRITTEN]
  Start PowerToys normally and verify its non-elevated token. Enable Color Picker through Settings and use the displayed original shortcut; confirm the configured surface opens. Change to an unused chord, confirm it activates and the previous chord does not, then restore and exercise the original. At a supported narrow Settings width, confirm the shortcut edit control remains visible and usable; restore placement. Physical-key observations cannot be replaced by a Named Event.
  - **CP01**: With normally started, non-elevated PowerToys, enable Color Picker through Settings and use its configured shortcut. The selected activation surface opens. Record runner integrity, configured chord and actual surface. Source L84-L85.
  - **CP04**: Change the activation shortcut through the shortcut editor. The new chord activates Color Picker and the former chord does not; restore the original chord and confirm activation again. Do not substitute a named event for keyboard-binding observations. Source L88.
  - **CP23**: At a supported narrow Settings window size, inspect the Color Picker activation shortcut control. Its edit action remains visible and usable rather than collapsing due to the removed page-level minimum width. Restore window placement. Source #46035; the width is supplied by the common shortcut control, not by every page.

- [ ] **Elevated startup** [ID: CP-ELEVATED-START] [ADMIN: YES] [CLARITY: REWRITTEN]
  Start PowerToys elevated, enable Color Picker and use its configured shortcut. Confirm the selected activation surface opens and record the actual Runner integrity.
  - **CP02**: Start PowerToys elevated, enable Color Picker and use its configured shortcut. The selected activation surface opens. Source L84/L86.

- [ ] **Restart as administrator** [ID: CP-ELEVATION-RESTART] [ADMIN: YES] [CLARITY: REWRITTEN]
  Use Settings' Restart as administrator action, confirm the new Runner's integrity, and activate Color Picker with its configured shortcut. Confirm the selected surface opens; elevated startup alone does not prove this restart route.
  - **CP03**: Use Settings' Restart as administrator action, then activate Color Picker with its configured shortcut. Record the new runner's integrity and actual surface. Source L84/L87.

- [ ] **Picker/editor transitions** [ID: CP-ACTIVATION-FLOWS] [ADMIN: NO] [CLARITY: REWRITTEN]
  On the controlled surface, separately exercise picker then editor after selection, direct editor, and picker-only copy then close without editor. Close each surface before the next activation. Also invoke the editor's actual Pick color action and confirm it samples the controlled surface and returns the new color to the editor. Restore the original activation/mouse-button settings.
  - **CP05**: Configure and exercise all three baseline activation flows: picker followed by editor after selecting a color; editor directly; picker-only that copies the selected color and closes without opening the editor. Use activation and mouse-button settings as exposed by the installed version. Close each surface before the next activation and restore the original settings. Source L89.
  - **CP12**: Use Pick color in the editor. The picker appears, can sample the controlled surface and returns the new color to the editor. Source L96.

- [ ] **Welcome launch guard** [ID: CP-WELCOME] [ADMIN: NO]
  Navigate to Color Picker in Welcome while the module is disabled and confirm Launch is disabled. Enable the module and navigate to that page again; Launch must be enabled and open the configured surface. Observe on page navigation, not an unspecified live-update condition. Restore enablement and close only owned Welcome windows.
  - **CP22**: Navigate to the Color Picker page in Welcome to PowerToys while the module is disabled: Launch is disabled. Enable the module and navigate to that page again: Launch is enabled and opens the configured surface. The claim is evaluated on page navigation, not an undocumented live-update requirement. Restore the original enabled state and close only the test-opened Welcome window. Source #44736.

- [ ] **Editor Settings link** [ID: CP-SETTINGS-LINK] [ADMIN: NO] [CLARITY: REWRITTEN]
  With Settings closed or showing another module, use the installed editor's Open settings action. Confirm the same installation's Settings becomes foreground on Color Picker, then restore its previous page/visibility. This covers normal installed-path resolution, not missing/misdirected registry or elevated fallback branches requiring a disposable environment.
  - **CP25**: From the installed Color Picker editor, use Open settings while Settings is closed or showing another module. The Color Picker Settings page becomes the foreground destination in the same installation. This is the normal installed-path regression for #48905, not proof of missing/misdirected registry or elevated fallback branches; those require a separately authorized disposable environment. Restore the previous Settings page/visibility.

### Clipboard and color formats

- [ ] **Picker and editor clipboard formats** [ID: CP-COPY-FORMATS] [ADMIN: NO] [CLARITY: REWRITTEN]
  Select each of two clipboard formats in Settings and pick a known color; independently compare actual clipboard text with that color's expected representation. In the editor, copy at least two displayed format rows for the same color and compare each actual clipboard value with its own row. Preserve both routes, restore the original default format and complete the declared clipboard policy.
  - **CP06**: Change Color format for clipboard in Settings and pick a known color. The actual clipboard text uses the selected format and represents the sampled color. Exercise two different formats and restore the original. Source L90.
  - **CP07**: Copy at least two displayed formats from the editor for the same selected color. Each actual clipboard value matches that row's representation and the selected color. Source L91.

- [ ] **Format list and label rendering** [ID: CP-FORMAT-LIST] [ADMIN: NO] [CLARITY: REWRITTEN]
  Enable one disabled format, disable an enabled format and reorder enabled formats through Settings. Reopen the editor and separately confirm presence, absence and order. Inspect rendered HEX/RGB labels for legibility rather than washed-out secondary text; capture the actual image and record its theme. Restore the original enabled set, format strings and order.
  - **CP09**: Enable a previously disabled format, disable an enabled format, and reorder enabled formats through Settings. Reopen the editor and confirm presence, absence and ordering separately. Restore the original enabled set, format strings and order. Source L93.
  - **CP17**: In the Color Picker editor, inspect format labels such as HEX and RGB. Their foreground is legible against the rendered background, without the washed-out secondary-text appearance addressed by the change. Capture the actual image and state the theme tested. Source #45367.

- [ ] **CIELAB rounding** [ID: CP-CIELAB] [ADMIN: NO]
  Edit a CIELAB format through Settings. For the same known picked color, compare `%Lc`, `%Ca`, `%Cb` with `%Lci`, `%Cai`, `%Cbi`: defaults retain two-decimal rounding, `i` forms round to integers, and a negative fraction rounding to zero produces `0`, not `-0`. Use the independently defined near-gray fixture where needed. Confirm format help describes `i` and restore the original format.
  - **CP16**: Edit a CIELAB format through Settings. For the same picked color, compare default `%Lc`, `%Ca`, `%Cb` with `%Lci`, `%Cai`, `%Cbi`: default values retain the existing two-decimal rounding, the `i` forms round to integers, and an integer-rounded zero is `0`, not `-0`. Confirm the Settings format help describes `i`; restore the original format. Source #42986.

### Picker display and sampling

- [ ] **Color name and magnifier** [ID: CP-PICKER-VISUALS] [ADMIN: NO] [CLARITY: REWRITTEN]
  Over one controlled surface, toggle Show color name on/off and confirm the sampled color's name appears/is hidden. Zoom in and inspect the magnified pixels: the picker's own UI corner must not be included. After zooming in/out, confirm the picker is visible in a normal screen capture. Restore the original setting.
  - **CP08**: Turn Show color name on, activate the picker and observe a name for the sampled color; turn it off and confirm the name is hidden. Restore the original value. Source L92.
  - **CP18**: Zoom into a known-color surface using the picker. The magnified image does not contain the picker's own UI corner; after zooming in/out, the picker remains visible in a normal screen capture. Observe the magnified pixels as well as the restored capture behavior. Source #48762.

### History and adjustment

- [ ] **Select, remove and reopen history** [ID: CP-HISTORY] [ADMIN: NO] [CLARITY: REWRITTEN]
  Select a non-current owned history color and confirm the swatch and displayed values change without removing other entries. Remove an owned color, confirm it is absent and unrelated entries remain, then reopen and verify persistence. Restore the original history.
  - **CP10**: Select a non-current color from editor history. The selected swatch and displayed values change to that entry, without removing other entries. Source L94.
  - **CP11**: Remove a test-owned color from editor history. That entry is absent and other entries remain; verify the history after reopening, then restore the original history. Source L95.

- [ ] **Adjustment popup** [ID: CP-ADJUST] [ADMIN: NO] [CLARITY: REWRITTEN]
  Open Adjust color for the editor's selected color. Confirm the popup shows that color and its editing controls; dismiss without leaving an unintended color/history change.
  - **CP13**: Open Adjust color for the editor's selected color. The adjustment UI shows that color and exposes its editing controls; dismiss it without leaving an unintended color/history change. Source L97.

### Diagnostics

- [ ] **Run-scoped logs** [ID: CP-LOGS] [ADMIN: NO] [CLARITY: REWRITTEN]
  After actual Color Picker execution, examine logs generated during this run and report new errors with timestamps and responsible actions. Historical errors are not new failures; an empty interval without module execution is insufficient.
  - **CP14**: Examine Color Picker logs generated during this run. Report any new errors with timestamps and the responsible action; absence of historical errors is not required. An empty interval with no module execution is insufficient. Source L98.
