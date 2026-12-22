# Screen Ruler - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user checks; observe the prerequisites beside each case.
- `[ID: ...]` - stable scenario ID. Record each named result and each specified display separately.

## Fixtures & conventions

- Start enabled with no borrowed ruler session. Use a normal-user opaque test surface, known physical edges and pixels only unless testing extra units.
- Preserve enablement, preferences, shortcut, clipboard and desktop state. Only waive original clipboard contents with explicit permission; protect history separately. Without safe publication, measure visually and cancel **before** committing. Never infer a copy from an overlay.
- Follow the [Screen Ruler fixture and restoration rules](../modules/screen-ruler.md#fixtures-and-restoration). Restore the originals and verify them; close only owned surfaces.

## Screen Ruler (19 items)

### Activation and Settings

- [ ] **Toggle the toolbar and module** [ID: SR-START] [ADMIN: NO]
  Press the configured shortcut twice. Disable in Settings, test the shortcut, re-enable, test again and choose Close.
  - **SR-START.open**: The first press shows the ruler toolbar.
  - **SR-START.hide**: The second press removes it.
  - **SR-START.off**: Settings shows disabled and the same shortcut no longer opens the toolbar.
  - **SR-START.on**: Settings shows enabled again and the shortcut opens the toolbar.
  - **SR-START.isolation**: Neither enablement change alters another module's enabled value.
  - **SR-START.close**: Close dismisses the toolbar and exits its utility.

- [ ] **Change the shortcut** [ID: SR-KEY] [ADMIN: NO]
  Save a different conflict-free chord, test both bindings, then restore the original and test it.
  - **SR-KEY.save**: Settings displays and stores the new key and modifiers.
  - **SR-KEY.new**: The new shortcut opens the toolbar.
  - **SR-KEY.old**: The former shortcut no longer opens it.
  - **SR-KEY.restore**: The original binding works again after restoration.

- [ ] **Distinguish Clear and Reset** [ID: SR-RESET] [ADMIN: NO]
  On builds with separate actions, clear an assigned shortcut, then reset it.
  - **SR-RESET.clear**: Clear removes the assignment in Settings and storage.
  - **SR-RESET.default**: Reset restores Win+Ctrl+Shift+M in Settings and storage without crashing.
  - **SR-RESET.invoke**: The default opens the toolbar after Reset.

- [ ] **Launch from Quick Access** [ID: SR-QUICK] [ADMIN: NO]
  With the entry visible, open Quick Access and select Screen Ruler. The toolbar opens.

- [ ] **Launch without Explorer** [ID: SR-SHELL] [ADMIN: NO]
  In an isolated session already running without Explorer, activate Screen Ruler. The toolbar opens without a crash.

- [ ] **View the Welcome demonstration** [ID: SR-WELCOME] [ADMIN: NO]
  On builds with video heroes, open Screen Ruler in Welcome to PowerToys.
  - **SR-WELCOME.play**: With media playback available, the demonstration plays muted and loops.
  - **SR-WELCOME.fallback**: On a system without the required media support, the PowerToys logo replaces the unavailable video.

- [ ] **Read the module configuration** [ID: SR-CONFIG] [ADMIN: NO]
  Use the installed interfaces without changing state.
  - **SR-CONFIG.dsc**: With DSC available, `dsc resource get --resource Microsoft.PowerToys/MeasureToolSettings` returns the module configuration matching current preferences.
  - **SR-CONFIG.status**: On builds shipping Settings CLI, status for Measure Tool reports the effective enabled state.

### Measuring and copying

- [ ] **Bounds** [ID: SR-BOUNDS] [ADMIN: NO]
  Select Bounds. Drag with the left button between known endpoints; release to copy. Right-click in idle Bounds.
  - **SR-BOUNDS.size**: The live box measures the inclusive physical width and height.
  - **SR-BOUNDS.copy**: Releasing copies both dimensions to the clipboard.
  - **SR-BOUNDS.dismiss**: Right-click with no pending selection dismisses the measurement overlay.

- [ ] **Spacing** [ID: SR-XY] [ADMIN: NO]
  Hover inside a contrasting rectangle. Left-click to copy; reselect the tool if necessary and right-click.
  - **SR-XY.size**: Both axes span the rectangle and the readout gives its width and height.
  - **SR-XY.copy**: Left-click copies both dimensions.
  - **SR-XY.dismiss**: Right-click dismisses the measurement overlay.

- [ ] **Horizontal spacing** [ID: SR-X] [ADMIN: NO]
  Hover on the same fixture in horizontal mode. Left-click, then right-click in an active measurement session.
  - **SR-X.size**: The horizontal readout matches the rectangle width.
  - **SR-X.copy**: Left-click copies the width alone.
  - **SR-X.dismiss**: Right-click dismisses the measurement overlay.

- [ ] **Vertical spacing** [ID: SR-Y] [ADMIN: NO]
  Repeat in vertical mode on the same fixture.
  - **SR-Y.size**: The vertical readout matches the rectangle height.
  - **SR-Y.copy**: Left-click copies the height alone.
  - **SR-Y.dismiss**: Right-click dismisses the measurement overlay.

- [ ] **Single-pixel features in Paint** [ID: SR-PAINT] [ADMIN: NO]
  In a disposable Paint canvas at 100%, draw a straight one-pixel-thick line and place a separate pencil dot. Use Spacing on each.
  - **SR-PAINT.line**: The line measures one pixel across its thickness.
  - **SR-PAINT.dot**: The isolated pixel measures 1 by 1.

### Edge detection and appearance

- [ ] **Control edge sensitivity** [ID: SR-EDGE] [ADMIN: NO]
  Measure from the center of a uniform patch with a slightly different adjacent strip and a sharply contrasting outer border.
  - **SR-EDGE.wheel**: In Spacing, scroll up through the strip's threshold and back down. The measured span expands then contracts.
  - **SR-EDGE.tolerance**: Set low then high pixel tolerance around that threshold in Settings; new measurements exclude then include the strip.
  - **SR-EDGE.channel**: Set a tolerance above each channel difference but below their sum. Total mode stops at the strip; per-channel mode includes it.
  - **SR-EDGE.sum**: In total mode at tolerance 30, white stops at `#A9A9A9` rather than treating the difference of 258 as 2.
  - **SR-EDGE.origin**: On an owned edge-to-edge fixture, a contrasting first column and first row are each excluded when measuring the adjoining patch.

- [ ] **Continuous capture** [ID: SR-LIVE] [ADMIN: NO]
  Change the rectangle's width after entering Spacing. Use a live observer when the overlay is excluded from capture.
  - **SR-LIVE.off**: With continuous mode off, the measurement still reflects the initial frame.
  - **SR-LIVE.on**: With it on, the measurement follows the new edge without reactivation.

- [ ] **Style the measuring lines** [ID: SR-STYLE] [ADMIN: NO]
  Change each preference in Settings and use a fresh Spacing overlay on a high-contrast patch.
  - **SR-STYLE.feet**: Turning feet off removes endpoint ticks; turning them on restores them.
  - **SR-STYLE.color**: A different chosen line color is visible on the measured cross.

- [ ] **Read moving measurements** [ID: SR-PILL] [ADMIN: NO]
  Observe a sequence of rendered frames while moving over the fixture, not just the final frame.
  - **SR-PILL.bounds**: While resizing Bounds the measurement pill, text and shadow remain visible without flashing out.
  - **SR-PILL.spacing**: While moving the Spacing cross the pill, text and shadow remain visible without flashing out.

### Units and displays

- [ ] **Extra units** [ID: SR-UNITS] [ADMIN: NO]
  On DIP-capable builds choose device-independent pixels, leave and reopen the page, and measure a known length.
  - **SR-UNITS.select**: DIP remains selected and stored after navigation.
  - **SR-UNITS.scale**: Physical pixels remain primary; the parenthesized DIP length equals physical pixels times 96 divided by the measuring display's effective DPI, to displayed precision.
  - **SR-UNITS.mixed**: On differently scaled monitors, repeat on each; each DIP value uses its own monitor's DPI.
  - **SR-UNITS.mm**: With physical monitor dimensions unavailable, select millimeters. The fallback gives 25.4 mm per 96 pixels.

- [ ] **Open upgraded preferences** [ID: SR-UPGRADE] [ADMIN: NO]
  Use separate isolated upgrade fixtures on DIP-capable builds. Open Screen Ruler Settings, navigate away and return without a crash.
  - **SR-UPGRADE.legacy**: Legacy unit value 8 is repaired to millimeters (index 3) and persists.
  - **SR-UPGRADE.invalid**: An invalid value such as 99 is repaired to pixels only (index 0) and persists.

- [ ] **Measure across mixed DPI displays** [ID: SR-DISPLAYS] [ADMIN: NO]
  Use adjacent monitors with different scaling. For each mode (Bounds, Spacing, horizontal, vertical), check the appropriate physical dimensions on each screen.
  - **SR-DISPLAYS.off**: All four modes measure correctly on each display with continuous capture off.
  - **SR-DISPLAYS.on**: All four modes measure correctly on each display with continuous capture on.
  - **SR-DISPLAYS.width**: With no windows over a solid desktop, horizontal spacing matches each monitor's physical pixel width.
  - **SR-DISPLAYS.cross**: Move rapidly back and forth across the seam in each mode. Measurements still work on both sides without stranded overlays or a crash.
