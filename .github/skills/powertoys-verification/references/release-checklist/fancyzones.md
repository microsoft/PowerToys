# FancyZones - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - ordinary standard-user coverage.
- `[ADMIN: YES]` - requires separately authorized elevation.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Use uniquely named disposable layouts and owned windows, never user documents. Preserve
  original enablement, settings, layout assignments, templates, defaults, hotkeys and history,
  including original absence and editor-generated files. Restore and verify after final writes.
- Use the [shared ownership](../guides/owned-fixtures.md), [selected-file preservation](../guides/directory-snapshots.md#selected-file-preservation)
  and [lifecycle](../guides/module-lifecycle.md) contracts. Establish a normal-integrity foreground
  fixture before keyboard or drag judgments. Native zone stamps/history corroborate snapping;
  they do not prove overlay colors, visibility, opacity or label placement.
- Read only owned history entries into evidence. The legacy clean-history prerequisite needs
  an isolated, authorized empty-history environment; do not clear live user history to obtain it.
  Keep the ordinary owned-window checks independently executable.
- Share fixtures and one action's observations only when initial state, settings, input order
  and spanning mode match. Evaluate each retained assertion separately. Reuse a save/reopen,
  drag/drop or window creation for its applicable observations; do not repeat it solely for
  another assertion, or invent a Cartesian product of otherwise independent option matrices.
- Run the single-monitor Dragging, Snapping, Snapped window behavior, Window switching,
  Windows Snap, Layout switching/application and Layout reset cases on one monitor with
  spanning off. Two-monitor, mixed-DPI, cross-monitor and spanning-on coverage is grouped
  under **Multi-monitor** below so single-monitor runs can pass core scenarios cleanly.
- Display reconnection, resolution/scaling changes, lock/wake/RDP, restart, registry-reset,
  installation, policy, telemetry and locale variants require their stated fixtures and authority.
  Do not interrupt this shared desktop or move unrelated windows merely to satisfy a matrix.
  Missing conditions remain individually reported, not removed from the inventory.

## FancyZones (31 items)

### Settings and editor entry

- [ ] **Open and disable the editor** [ID: FZ-ENTRY] [ADMIN: NO]
  Open the editor from Settings and from the current configured keyboard shortcut, closing
  only the owned editor between routes. Verify the monitor/layout surface appears.
  Launch it through Quick Access as a separate route. Disable FancyZones through Settings;
  verify its process exits, shortcuts do not activate it, and Quick Access removes the
  launch entry and updates its enabled grouping. Re-enable and verify the entry returns.
  - **FZ-ENTRY.settings**: Settings Launch layout editor opens the monitor/layout surface.
  - **FZ-ENTRY.shortcut**: The current configured physical editor shortcut opens the editor from a compatible foreground fixture.
  - **FZ-ENTRY.quick-access**: Quick Access launches the FancyZones editor.
  - **FZ-ENTRY.disabled**: Disabling through Settings exits FancyZones, prevents editor hotkey activation and removes its Quick Access launch entry; enabling restores the entry and enabled grouping.

- [ ] **Edit activation shortcuts** [ID: FZ-SHORTCUT] [ADMIN: NO]
  Save a collision-checked editor shortcut and verify the new binding activates the editor
  while the old one does not. Cancel another draft and verify the saved binding is unchanged.
  In Quick Access reset the shortcut, save it and verify default activation without a crash.
  Hold a non-modifier and then the Windows key in the recorder; it must remain stable.
  Repeatedly open/dismiss the recorder, including an authorized theme transition when available;
  no duplicate dialog or parent crash is expected. Restore the original binding and theme.
  - **FZ-SHORTCUT.save**: A saved collision-checked new shortcut activates the editor; the old binding does not; the restored original binding works.
  - **FZ-SHORTCUT.cancel**: Canceling a shortcut draft preserves the previously saved binding.
  - **FZ-SHORTCUT.reset**: Quick Access shortcut Reset and Save restore working default activation without crashing the parent.
  - **FZ-SHORTCUT.held-input**: Holding a non-modifier and holding the Windows key are separate recorder conditions; neither produces abnormal blinking or unstable dialog state.
  - **FZ-SHORTCUT.dialog-lifetime**: Repeated open/dismiss is safe; separately, with authorized theme switching, opening during a theme transition does not create duplicate dialogs or crash the parent.

### Layout authoring

- [ ] **Create, edit and commit owned layouts** [ID: FZ-CREATE] [ADMIN: NO]
  Create one owned grid and one owned canvas layout, with distinct Unicode names.
  Use those fixtures for their geometry and commit checks. On canvas, independently move,
  resize, add and delete a zone; on grid, independently split, merge and resize zones.
  Save and reopen after each geometry operation to verify its particular change persists.
  The same Save and apply/reopen also verifies the layout's name, type, geometry and
  selected-work-area assignment. For both types, separately Cancel a draft and verify the
  previous geometry and assignment remain. Finally delete owned layouts and verify their
  cards and definitions disappear without deleting unrelated layouts.
  - **FZ-CREATE.grid**: Create an owned Unicode-named grid, save and reopen; name, type and geometry persist.
  - **FZ-CREATE.canvas**: Create an owned Unicode-named canvas, save and reopen; name, type and geometry persist.
  - **FZ-CANVAS.move**: Moving an owned canvas zone changes its persisted and reopened position.
  - **FZ-CANVAS.resize**: Resizing an owned canvas zone changes its persisted and reopened size.
  - **FZ-CANVAS.add**: Adding a canvas zone persists the additional zone after reopening.
  - **FZ-CANVAS.delete**: Deleting a canvas zone removes only that zone after reopening.
  - **FZ-GRID.split**: Splitting an owned grid zone persists the split after reopening.
  - **FZ-GRID.merge**: Merging owned grid zones persists the merged geometry after reopening.
  - **FZ-GRID.resize**: Moving a grid edge persists resized zone geometry after reopening.
  - **FZ-COMMIT.grid-save**: Grid Save and apply commits geometry and applies that layout to the selected work area.
  - **FZ-COMMIT.grid-cancel**: Grid Cancel preserves previous geometry and assignment.
  - **FZ-COMMIT.canvas-save**: Canvas Save and apply commits geometry and applies that layout to the selected work area.
  - **FZ-COMMIT.canvas-cancel**: Canvas Cancel preserves previous geometry and assignment.
  - **FZ-COMMIT.delete**: Deleting an owned layout removes its card and stored definition while retaining unrelated layouts.

- [ ] **Duplicate the intended layout** [ID: FZ-DUPLICATE] [ADMIN: NO]
  Duplicate a template and a custom layout and verify independent custom copies retain
  their geometry. Select X, right-click a different Y, and duplicate Y; verify Y rather
  than X was copied for all four template/custom combinations of X and Y.
  - **FZ-DUPLICATE.template**: Creating a custom copy of a template retains its geometry as an independent custom layout.
  - **FZ-DUPLICATE.custom**: Duplicating a custom layout retains geometry with an independent identity.
  - **FZ-DUPLICATE.context-target**: Select X then right-click different Y and duplicate Y. Observe all X/Y type pairs: template/template, template/custom, custom/template, custom/custom. The copy comes from Y, not selected X.

- [ ] **Edit template parameters** [ID: FZ-TEMPLATE] [ADMIN: NO]
  Change zone count, spacing and highlight distance on a template. Save, reopen the editor,
  and independently verify each setting is retained and reflected in the layout.
  - **FZ-TEMPLATE.count**: Changed template zone count survives editor reopen and appears in layout geometry.
  - **FZ-TEMPLATE.spacing**: Changed template spacing survives editor reopen and appears between zones.
  - **FZ-TEMPLATE.highlight**: Changed template highlight distance survives editor reopen and affects adjacent-zone selection.

- [ ] **Set orientation defaults** [ID: FZ-ASSIGN] [ADMIN: NO]
  Set horizontal and vertical defaults and verify both selections persist after reopening the editor.
  - **FZ-ASSIGN.horizontal**: An assigned horizontal default persists and is selected as the horizontal default after reopen.
  - **FZ-ASSIGN.vertical**: An assigned vertical default persists and is selected as the vertical default after reopen.

- [ ] **Apply custom edits live** [ID: FZ-LIVE-EDIT] [ADMIN: NO]
  On builds including the live-custom-edit fix, apply an owned layout and snap a window.
  Edit grid spacing, highlight distance and canvas zone count separately. Without restarting
  or reapplying, verify each affects the existing work area's snapping/highlight behavior;
  enable the layout-change window movement option when observing snapped-window geometry.
  - **FZ-LIVE-EDIT.spacing**: On an already applied custom grid, editing spacing changes the existing work area's gap without restart or reapply; observe geometry with layout-change movement enabled.
  - **FZ-LIVE-EDIT.sensitivity**: Editing an applied custom layout's highlight distance changes adjacent-zone activation on the existing work area without restart or reapply.
  - **FZ-LIVE-EDIT.canvas-count**: Adding or deleting zones on an applied custom canvas changes the active zone set without restart or reapply.

### Appearance and exclusions

- [ ] **Configure zone appearance** [ID: FZ-APPEARANCE] [ADMIN: NO]
  Change highlight, inactive-zone and border colors independently, change opacity, and test
  Show zone number off/on. Observe an active drag overlay for each change, not only saved
  settings. Restore every original value.
  - **FZ-APPEARANCE.highlight**: A changed highlight color is rendered in the active overlay.
  - **FZ-APPEARANCE.zone**: A changed inactive-zone color is rendered in the overlay.
  - **FZ-APPEARANCE.border**: A changed border color is rendered in the overlay.
  - **FZ-APPEARANCE.opacity**: A changed zone opacity affects the rendered overlay, not merely settings readback.
  - **FZ-APPEARANCE.numbers**: Show zone number off and on separately hide and display zone numbers.

- [ ] **Exclude applications** [ID: FZ-EXCLUDE] [ADMIN: NO]
  Add an owned fixture executable to Excluded apps, verify it no longer snaps, then remove
  the owned exclusion and verify snapping returns. Scroll to and edit the Excluded apps
  field; the Settings page must remain usable without repeated scroll bounce.
  - **FZ-EXCLUDE.behavior**: An owned executable does not snap while excluded and snaps again after its owned exclusion is removed.
  - **FZ-EXCLUDE.scroll**: Scrolling to and editing Excluded apps remains usable without repeated Settings scroll bounce.

### Dragging

For each row, use a real title-bar drag, observe the overlay during the gesture, then
observe the drop/unsnap result. Release owned buttons and modifiers even after failure.

| Shift to activate | Non-primary toggle | Input sequence and expected behavior |
|---|---|---|
| On | Off | Start drag, press Shift: zones appear; release Shift: hide; drop in an active zone snaps and hides them. |
| On | Off | Hold Shift before starting drag: zones appear; releasing Shift or completing a snap hides them. |
| Off | On | Start drag: zones appear; non-primary click or Shift deactivates them; test both inputs separately. |
| Off | Off | Start drag: zones appear; press Shift: zones hide. |
| On | On | Start drag without Shift: zones hidden; Shift activates; non-primary click toggles the active state. |

- [ ] **Drag activation, display and release behavior** [ID: FZ-DRAG] [ADMIN: NO]
  Exercise every row of the drag matrix, preserving input order and separate observations
  of activation, deactivation and release. On compatible gestures, also observe the actual
  overlay and window opacity before, during and after the action instead of repeating the
  same drag just to collect another assertion. Create overlapping canvas zones of unequal
  sizes and test every exposed overlap selection option against those geometries. Test
  dragged-window transparency off/on and verify opacity is restored after drop and
  cancellation. These display-option variants remain independently observed; they do not
  require multiplying every activation row by every display-option combination.
  - **FZ-DRAG.shift-during**: Spanning off and on separately: Shift activation on, mouse toggle off; start drag then press Shift, observe visible zones, release Shift to hide, and separately drop while active to snap/hide.
  - **FZ-DRAG.shift-before**: Spanning off and on separately: Shift activation on, mouse toggle off; hold Shift before drag, observe zones, then independently verify Shift-release hide and active-drop snap/hide.
  - **FZ-DRAG.mouse-toggle**: Spanning off and on separately: Shift activation off, mouse toggle on; initial zones visible, non-primary click deactivates; separately Shift deactivates.
  - **FZ-DRAG.immediate**: Spanning off and on separately: Shift activation and mouse toggle off; initial zones visible, pressing Shift hides them.
  - **FZ-DRAG.both**: Spanning off and on separately: both options on; initial zones hidden, Shift activates and non-primary click toggles the active state.
  - **FZ-DRAG-DISPLAY.overlap**: Spanning off and on separately: unequal overlapping canvas zones honor each available overlap option (smallest, largest, positional, closest center); establish independent geometric targets for all four.
  - **FZ-DRAG-DISPLAY.transparency**: Spanning off and on separately: transparent-drag off/on retains or reduces window opacity during drag and restores the original opacity after drop and cancellation.

### Snapping

- [ ] **Snap and unsnap: history and original size** [ID: FZ-HISTORY] [ADMIN: NO]
  Record an owned window's unsnapped size before arranging each condition.
  In an isolated clean-history fixture, snap an owned window by drag and by keyboard and
  check the corresponding app/work-area/zone entries. Snap to multiple zones and verify
  all indices. Snap the same app on two owned virtual desktops, unsnap one assignment and
  verify only that desktop's record is removed. Unsnap a single assignment and verify its
  record disappears. Ordinary owned-entry observations remain useful but do not claim the
  empty-history setup was exercised.
  On the same snap/unsnap transitions when their starting conditions match, independently
  inspect history and window size. Test restore-size enabled throughout, disabled
  throughout, and disabled at snap time but enabled before unsnap. Only the first
  condition restores the original size; the other two retain the snapped size.
  The size checks do not require clearing user history.
  - **FZ-HISTORY.drag**: Spanning off and on separately: with authorized isolated empty history, a drag snap records the owned app, correct work area and zone index; retain ordinary owned-entry coverage separately.
  - **FZ-HISTORY.keyboard**: Spanning off and on separately: with authorized isolated empty history, keyboard snapping records the owned app, correct work area and zone index; retain ordinary owned-entry coverage separately.
  - **FZ-HISTORY.multizone**: Spanning off and on separately: snapping to several zones records their complete correct index set.
  - **FZ-HISTORY.unsnap**: Spanning off and on separately: unsnapping an owned single assignment removes its history record, not unrelated records.
  - **FZ-HISTORY.desktops**: Spanning off and on separately, with two owned virtual desktops: snap the same app on both, unsnap one and verify only that desktop's history is removed.
  - **FZ-UNSNAP.enabled**: Spanning off and on separately: restore-size enabled before snap and through unsnap restores the original size.
  - **FZ-UNSNAP.disabled**: Spanning off and on separately: restore-size disabled throughout retains snapped size after unsnap.
  - **FZ-UNSNAP.enabled-late**: Spanning off and on separately: restore-size disabled at snap and enabled before unsnap still retains snapped size.

- [ ] **Respect elevated-window boundaries** [ID: FZ-ELEVATION] [ADMIN: YES]
  With an authorized elevated owned window, an unelevated PowerToys drag must show the
  privilege notification rather than silently claiming a successful snap. With an
  authorized elevated PowerToys instance, verify the elevated window can be assigned.
  - **FZ-ELEVATION.medium-runner**: Spanning off and on separately, with an authorized elevated owned target: medium-integrity PowerToys shows the privilege notification when attempting assignment.
  - **FZ-ELEVATION.high-runner**: Spanning off and on separately, with authorized elevated PowerToys and owned elevated target: assignment succeeds.

- [ ] **Allow or reject child-window snapping** [ID: FZ-CHILD] [ADMIN: NO]
  Use an owned application with a genuine child/tool window, not a second unrelated
  top-level window. Enable Allow child windows snapping and verify snapping, then disable
  it and verify that the same class of window is not snapped.
  - **FZ-CHILD.enabled**: Spanning off and on separately, with an owned genuine child/tool window: enabling child snapping allows assignment.
  - **FZ-CHILD.disabled**: Spanning off and on separately, using the same child-window class: disabling child snapping prevents assignment.

- [ ] **Snap windows shared across virtual desktops** [ID: FZ-PINNED] [ADMIN: NO]
  In Task View set Show this window on all desktops on an owned window and verify snapping.
  Separately set Show windows from this app on all desktops and verify snapping.
  Restore both original pin states and remove only owned virtual desktops.
  - **FZ-PINNED.window**: Spanning off and on separately: an owned window with Task View Show this window on all desktops enabled can be snapped.
  - **FZ-PINNED.app**: Spanning off and on separately: owned app windows with Show windows from this app on all desktops enabled can be snapped.

### Snapped window behavior

- [ ] **Follow changed zone geometry** [ID: FZ-RELAYOUT] [ADMIN: NO]
  Prepare layouts with one and three differently sized/positioned zones. With layout-change
  window movement enabled, verify zone 1 follows new geometry, zone 3 stays put when its
  index is absent, zones 1-2 reduce to zone 1, and returning to the three-zone layout restores
  the 1-2 assignment. Judge the reduced window's geometry, not an assumed intermediate
  native stamp value; the requested index set may be retained for the return transition.
  With the option off, an assigned zone-1 window stays put.
  - **FZ-RELAYOUT.existing**: Spanning off and on separately: with layout-change movement on, zone 1 follows new position/size between one-zone and three-zone layouts.
  - **FZ-RELAYOUT.absent**: Spanning off and on separately: with layout-change movement on, a zone-3 window stays put when the destination layout lacks that index.
  - **FZ-RELAYOUT.reduce**: Spanning off and on separately: with layout-change movement on, a zones-1-2 window fits zone 1 on a one-zone layout.
  - **FZ-RELAYOUT.return**: Spanning off and on separately: after reducing zones 1-2 to zone 1, returning to the three-zone layout restores the 1-2 assignment.
  - **FZ-RELAYOUT.disabled**: Spanning off and on separately: with layout-change movement off, a zone-1 window stays put when changing layouts.

- [ ] **Reopen windows: history and special windows** [ID: FZ-LAST-ZONE] [ADMIN: NO]
  Enable Move newly created windows to their last known zone. Verify close/reopen on the
  primary monitor. Snap, disable FancyZones, move the window and re-enable: it returns to
  its zone. Switch away and back between owned virtual desktops: a manually resized snapped
  window retains its resized size. For an owned genuine popup, close/reopen returns it to
  its zone.
  - **FZ-LAST-ZONE.primary**: Spanning off and on separately: with last-zone placement enabled, closing/reopening an owned primary-monitor window restores its zone.
  - **FZ-LAST-ZONE.reenable**: Spanning off and on separately: snap, disable FancyZones, move the owned window, re-enable; the window returns to its recorded zone.
  - **FZ-LAST-ZONE.resized-desktop**: Spanning off and on separately, with owned virtual desktops: a manually resized snapped window keeps its resized size after switching away and back.
  - **FZ-LAST-ZONE.popup**: Spanning off and on separately, with an owned genuine popup application fixture: close/reopen restores its zone.

### Window switching

- [ ] **Cycle windows within a zone** [ID: FZ-CYCLE] [ADMIN: NO]
  Place several owned windows in one zone and use the configured previous/next shortcuts
  (defaults Win+PgUp/PgDown). Verify both directions; switch virtual desktop and return,
  then repeat. Disable window switching and verify the shortcuts no longer cycle these windows.
  - **FZ-CYCLE.enabled**: Spanning off and on separately: several owned windows in one zone cycle in both previous and next shortcut directions.
  - **FZ-CYCLE.desktop**: Spanning off and on separately: after switching owned virtual desktops away/back, both window-cycle directions still work.
  - **FZ-CYCLE.disabled**: Spanning off and on separately: disabling window switching prevents both shortcuts from cycling the owned zoned windows.

### Windows Snap

- [ ] **Move by zone index** [ID: FZ-INDEX] [ADMIN: NO]
  With Override Windows Snap off, verify Windows snapping is not replaced by a FancyZones
  assignment. Enable it and select Zone index. From an unsnapped window, Right enters
  the first zone and Left the last; subsequent Left/Right moves to previous/next indices.
  Up/Down keep their ordinary Windows behavior. With one monitor, test wraparound with
  cross-monitor movement both on and off.
  - **FZ-INDEX.override-off**: Spanning off and on separately: Override Windows Snap off preserves ordinary Windows snapping without a FancyZones assignment.
  - **FZ-INDEX.enter**: Spanning off and on separately: with Zone index override, a fresh Right enters the first zone and a fresh Left enters the last, as independent conditions.
  - **FZ-INDEX.previous-next**: Spanning off and on separately: Left moves to previous and Right to next zone indices.
  - **FZ-INDEX.vertical**: Spanning off and on separately: Up and Down retain ordinary Windows behavior in index mode.
  - **FZ-INDEX.single-cycle**: Spanning off and on separately where applicable: on one physical monitor, both Left/Right wrap with cross-monitor movement enabled and disabled; spanning-on needs a multi-monitor fixture and cannot be substituted for this one-monitor condition.

- [ ] **Move and extend by relative position** [ID: FZ-POSITION] [ADMIN: NO]
  Enable Override Windows Snap and Relative position. From an unsnapped window, test
  each Win+arrow direction. Extend using Ctrl+Alt+Win+arrows until all zones are included;
  while holding the modifiers, use opposite arrows to reverse the extension. With
  cross-monitor movement off, each of Left/Right/Up/Down wraps within the current monitor.
  - **FZ-POSITION.enter**: Spanning off and on separately: with relative-position override, each of Left/Right/Up/Down snaps a previously unsnapped window.
  - **FZ-POSITION.extend**: Spanning off and on separately: Ctrl+Alt+Win+arrows extends assignment across all zones.
  - **FZ-POSITION.reverse**: Spanning off and on separately: opposite arrows reverse extension while Ctrl+Alt+Win remain held.
  - **FZ-POSITION.local**: Spanning off and on separately: cross-monitor movement off wraps Left, Right, Up and Down within the current work area; observe every direction.

### Layout switching and application

- [ ] **Assign and use quick-layout keys** [ID: FZ-QUICK] [ADMIN: NO]
  Assign distinct digits to custom layouts and verify persisted mappings. Enable quick
  switching and use Win+Ctrl+Alt+digit while idle and during a drag; both apply the chosen
  layout. Test flash-zones on/off and verify the visible flash, then disable quick switching
  and verify bindings do not switch layouts.
  - **FZ-QUICK.assign**: Spanning off and on separately: assigning different digits to owned custom layouts persists the correct mappings.
  - **FZ-QUICK.idle**: Spanning off and on separately: enabled quick switching applies each owned layout through Win+Ctrl+Alt+digit while idle.
  - **FZ-QUICK.drag-chord**: Spanning off and on separately: enabled quick switching applies the owned layout through Win+Ctrl+Alt+digit during an active drag.
  - **FZ-QUICK.flash**: Spanning off and on separately: flash-on visibly flashes zones after switching and flash-off does not; retain both time-aware observations.
  - **FZ-QUICK.disabled**: Spanning off and on separately: disabled quick switching prevents the mapped shortcuts from applying layouts.

- [ ] **Apply layouts across desktop changes** [ID: FZ-LAYOUT] [ADMIN: NO]
  Disable spacing on a grid and verify adjacent zones have no gap while dragging.
  Create an owned virtual desktop: it starts with the previous desktop's assignments.
  Change its layout and separately edit its applied layout; verify the other desktop's
  assignment/geometry is unchanged. Delete an applied owned custom layout and verify
  No layout replaces it.
  - **FZ-LAYOUT.no-spacing**: Spanning off and on separately: disabling grid spacing produces no gap between adjacent zones during drag.
  - **FZ-LAYOUT.new-desktop**: Spanning off and on separately: a newly owned virtual desktop begins with the previous desktop's layout assignments.
  - **FZ-LAYOUT.desktop-isolation**: Spanning off and on separately: changing a new desktop's assignment and editing its applied layout are independent conditions; the other desktop's assignment/geometry remains unchanged.
  - **FZ-LAYOUT.delete-applied**: Spanning off and on separately: deleting an applied owned custom layout leaves No layout assigned.

### Input recovery

- [ ] **Recover from interrupted input** [ID: FZ-RECOVERY] [ADMIN: NO]
  On builds with drag-abort handling, normally close an owned fixture during an active
  drag: overlays/transparency clear, subsequent digits reach an owned input fixture, and
  another drag works. Shift+other-key input must not be swallowed as bare Shift.
  Observe ordinary module disable/enable during a drag for clean teardown, no crash and
  usable subsequent input.
  - **FZ-RECOVERY.destroy**: Normally closing an owned dragged window clears overlays/transparency; subsequent digits reach an owned input fixture and a new drag works.
  - **FZ-RECOVERY.shift-combination**: Shift plus another key is not swallowed as bare Shift during drag; verify actual delivery to a compatible owned input observer.
  - **FZ-RECOVERY.teardown**: Ordinary module disable/enable during drag: no crash, clean overlay teardown and usable subsequent input.

### Wheel switching and layout label

- [ ] **Switch layouts during drag and observe the name indicator** [ID: FZ-WHEEL] [ADMIN: NO]
  On builds exposing Mouse wheel layout switch, enable it and drag with zones visible.
  Wheel down selects next and up previous, including both wraparounds, on the monitor
  under the cursor; dropping uses the newly selected layout. With at least two assigned
  digits, order follows the digits; with fewer than two, it follows custom-layout order.
  With the setting off or hidden zones, no switch occurs and ordinary wheel input is not
  consumed. On builds exposing the name indicator, observe the selected layout and its displayed
  name on the same wheel transitions; independently exercise the quick-switch-key entry.
  Verify disabling the label suppresses it and ending the
  drag clears it. Exercise all seven offered positions, text/background colors, size,
  padding and display duration through Settings and observe live changes without restart.
  Rapid switching resets the display timer. Use timestamped frames for duration behavior,
  not a settled screenshot or an invented millisecond tolerance.
  - **FZ-WHEEL.directions**: With wheel switching enabled and zones visible, down selects next and up previous, including both wraparounds, on the monitor under the cursor; drop uses the selected layout.
  - **FZ-WHEEL.hotkey-order**: With at least two mapped custom layouts, wheel order follows assigned digit order.
  - **FZ-WHEEL.custom-order**: With zero assigned digits and separately one assigned digit, wheel order falls back to all custom layouts in editor order.
  - **FZ-WHEEL.disabled**: Wheel switching off neither changes layouts nor consumes normal wheel input.
  - **FZ-WHEEL.hidden**: With zones hidden, wheel input remains ordinary and does not change layouts.
  - **FZ-INDICATOR.entries**: During visible-zone dragging, wheel and keyboard quick switches separately show the current custom layout name.
  - **FZ-INDICATOR.disabled**: Disabling the label suppresses it; ending a drag clears an enabled label.
  - **FZ-INDICATOR.positions**: All seven positions apply live: top-left, top-center, top-right, center, bottom-left, bottom-center, bottom-right.
  - **FZ-INDICATOR.colors**: Text color and background color independently apply live and persist through Settings.
  - **FZ-INDICATOR.size-padding**: Text size and padding independently affect the rendered label live and persist through Settings.
  - **FZ-INDICATOR.duration**: Configured duration changes observed label lifetime and rapid switching restarts its timer; use timestamped captures without an invented exact timing tolerance.

### Command-line integration

- [ ] **Read CLI information and help** [ID: FZ-CLI-READ] [ADMIN: NO]
  On builds with FancyZonesCLI, exercise root and per-command help, monitor enumeration,
  layout enumeration including template/custom ASCII previews, active-layout and hotkey
  queries. Verify observations agree with independently read UI/data. Exercise each documented
  alias as well as canonical commands.
  - **FZ-CLI-READ.help**: Root and every documented subcommand help describe usable commands/options/aliases.
  - **FZ-CLI-READ.monitors**: Canonical and alias monitor queries agree with actual monitor identities and geometry.
  - **FZ-CLI-READ.layouts**: Canonical and alias layout queries show template and owned custom layouts with corresponding ASCII previews.
  - **FZ-CLI-READ.active**: Canonical and alias active-layout queries agree with independently observed applied assignments.
  - **FZ-CLI-READ.hotkeys**: Canonical and alias hotkey queries agree with independently observed mappings.

- [ ] **Apply layouts and hotkeys through the CLI** [ID: FZ-CLI-WRITE] [ADMIN: NO]
  Apply a template and an owned custom layout, targeting a specific monitor and all
  monitors separately. Pass custom GUIDs both quoted-with-braces and bare in PowerShell.
  Verify live applied geometry and persisted assignment. Assign a digit to an owned custom
  layout, verify the physical shortcut, then remove it and verify it no longer applies.
  Invalid GUIDs, unknown layouts, invalid monitor indices, out-of-range digits and attempts
  to assign a template hotkey must report errors without modifying unrelated state.
  Use CLI editor and Settings launch commands as separate entry assertions.
  - **FZ-CLI-WRITE.template**: CLI applies a template to one selected monitor and to all monitors independently, with live geometry and persisted assignment; exercise canonical command and documented alias.
  - **FZ-CLI-WRITE.custom**: CLI applies owned grid and canvas layouts, each to one selected monitor and all monitors, with live geometry and persistence.
  - **FZ-CLI-WRITE.guid**: Quoted braced and bare custom GUID arguments from PowerShell both select the intended layout.
  - **FZ-CLI-WRITE.hotkey**: CLI canonical/alias set-hotkey assign a custom layout to a digit and physical activation works; remove-hotkey canonical/alias removes the assignment and activation no longer selects it.
  - **FZ-CLI-WRITE.invalid**: Invalid GUID, unknown layout, invalid monitor, out-of-range digit and template-hotkey requests independently report errors without unrelated mutations.
  - **FZ-CLI-WRITE.editor**: CLI open-editor and its documented aliases open the editor.
  - **FZ-CLI-WRITE.settings**: CLI open-settings and its documented alias open the FancyZones Settings page.

### Servicing and policy

- [ ] **Preserve configuration during upgrade** [ID: FZ-UPGRADE] [ADMIN: YES]
  Requires an authorized isolated previous-version installation. Create a two-zone canvas
  with a Unicode name and a four-zone grid with one zone split. Apply canvas on the primary
  desktop, grid on a second desktop and, with two monitors, distinct templates per
  monitor/desktop. Upgrade and verify all settings, names, geometry and assignments survive.
  - **FZ-UPGRADE.layouts**: In an authorized isolated previous-version upgrade fixture, two-zone Unicode canvas and four-zone grid with one split retain settings, names and geometry.
  - **FZ-UPGRADE.desktops**: In the isolated upgrade fixture, primary-desktop canvas and second-desktop grid assignments survive.
  - **FZ-UPGRADE.monitors**: With two monitors in the isolated upgrade fixture, distinct per-monitor/per-desktop template assignments survive.

- [ ] **Honor forced module policy** [ID: FZ-POLICY] [ADMIN: YES]
  In an authorized policy fixture, force FancyZones disabled and restart PowerToys:
  the module stays off, Settings and Quick Access cannot enable it, Quick Access cannot
  launch it, and direct editor launch is refused with a policy log message. Force enabled:
  it runs and neither surface can disable it. With conflicting computer/user policy,
  computer policy wins. Restore captured values and existence, not an assumed Not Configured state.
  - **FZ-POLICY.disabled**: Authorized forced-disabled policy keeps FancyZones off after restart and prevents enabling in Settings and Quick Access.
  - **FZ-POLICY.entries**: Forced-disabled policy prevents direct editor launch with a policy log message and prevents Quick Access launch.
  - **FZ-POLICY.enabled**: Authorized forced-enabled policy runs FancyZones after restart and prevents disabling in Settings and Quick Access.
  - **FZ-POLICY.precedence**: With authorized conflicting computer/user policies, computer policy wins; exact original values/existence are restored.

- [ ] **Apply declarative FancyZones settings** [ID: FZ-DSC] [ADMIN: YES]
  In an isolated authorized DSC environment with required PowerShell, DSC and WinGet
  versions, apply the supplied configuration.winget sample and verify FancyZones enabled
  with Shift+Ctrl+Alt+F editor activation. Keep the sample's other module mutations
  isolated and restore them too. With PowerToys initially running it restarts after
  configuration; when initially stopped it remains stopped.
  - **FZ-DSC.settings**: In an isolated authorized environment with required PowerShell/DSC/WinGet, configuration.winget enables FancyZones and its physical Shift+Ctrl+Alt+F editor shortcut.
  - **FZ-DSC.running**: Applying the sample while PowerToys is running closes/reopens it; restore every affected module, not only FancyZones.
  - **FZ-DSC.stopped**: Applying the sample while PowerToys is stopped does not automatically reopen it.

### Multi-monitor (2+ displays)

- [ ] **Per-monitor layouts, mixed DPI, spanning and reconnect** [ID: FZ-MM-LAYOUTS] [ADMIN: NO]
  With two or more monitors, apply a distinct layout to each and verify independent
  assignments after reopening. On a mixed-DPI multi-monitor fixture, inspect each editor
  overlay against its actual work area: it must not shift, clip or spill onto the wrong monitor.
  Switch **Allow zones to span across monitors** off and on and verify separate per-monitor
  versus combined work-area assignments and overlays. Test **Show zones on all monitors** off
  and on while dragging an owned window to confirm overlays appear only on the active monitor
  or across all displays. With **Keep windows in their zones** enabled, disconnect and reconnect
  the secondary display and verify an assigned window returns to its zone.
  - **FZ-ASSIGN.monitors**: With two or more monitors, distinct per-monitor layouts remain independently assigned after editor reopen.
  - **FZ-ASSIGN.mixed-dpi**: With multiple monitors at different DPI, each editor overlay aligns with its actual work area without shifted, clipped or wrong-monitor zones.
  - **FZ-SPAN.model**: With two compatible monitors, switching Allow zones to span across monitors off and on produces separate per-monitor versus combined work-area layouts and overlays.
  - **FZ-DRAG-DISPLAY.all-monitors**: With two monitors, Show zones on all monitors off/on limits drag overlays to the active monitor or displays them across all monitors.
  - **FZ-DISPLAY.reconnect**: With Keep windows in their zones enabled and authorized physical secondary-monitor disconnect/reconnect, an assigned window returns to its zone when the display returns.

- [ ] **Cross-monitor snapping and monitor placement** [ID: FZ-MM-NAVIGATION] [ADMIN: NO]
  With **Override Windows Snap** and cross-monitor movement enabled on two or more monitors,
  verify Left/Right wrap across monitor boundaries in **Zone index** mode (including
  outermost-monitor wraparound) and Left, Right, Up and Down wrap across the multi-monitor
  arrangement in **Relative position** mode. With **Move newly created windows to the current
  active monitor** enabled, verify a never-snapped owned window opens on the active monitor.
  With **Move newly created windows to their last known zone** enabled and history only on the
  secondary monitor, verify reopening restores the window to its secondary-monitor zone.
  - **FZ-MM-SNAP.cross**: With Override Windows Snap and cross-monitor movement on across multiple monitors, Left/Right wrap across monitor boundaries in Zone index mode (including outermost wraparound) and Left/Right/Up/Down wrap across monitors in Relative position mode.
  - **FZ-ACTIVE-MONITOR.new**: On two monitors with active-monitor placement on, a never-snapped owned window opens on the active monitor.
  - **FZ-LAST-ZONE.secondary-only**: On two monitors with last-zone placement on and history only on the secondary monitor, reopening restores the secondary-monitor zone.

- [ ] **Rotate windows between monitors** [ID: FZ-ROTATION] [ADMIN: NO]
  Requires two monitors and a desktop where every processable window is owned or explicitly
  authorized for movement. Enable monitor rotation, hold the configured chord, and verify
  numbered content previews appear; press Left and Right to rotate windows in opposite
  directions while preserving work-area-relative placement and coherent content numbers, and
  confirm releasing the chord dismisses the preview. Disable monitor rotation and verify the
  chord no longer rotates windows. Do not test this on a shared desktop by moving unknown windows.
  - **FZ-ROTATION.rotate**: With two monitors and ownership/authority for every processable window, holding the rotation chord shows numbered content previews, Left/Right rotate windows in opposite directions retaining work-area-relative placement, and releasing dismisses the preview.
  - **FZ-ROTATION.disabled**: Disabling monitor rotation prevents the chord from rotating windows.
