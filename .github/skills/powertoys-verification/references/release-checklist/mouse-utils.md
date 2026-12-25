# Mouse Utilities - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated Runner/session.
- `[ID: ...]` - stable scenario identifier; all retained children remain independently reportable.
- `[CLARITY: REWRITTEN]` - an existing baseline requirement normalized to the target build's controls and observable boundaries.

## Fixtures & conventions

- Preserve the general `settings.json` enabled states for all seven Mouse Utilities sub-modules (`AutoHideCursor`, `CursorWrap`, `FindMyMouse`, `MouseButtonLock`, `MouseHighlighter`, `MouseJump`, `MousePointerCrosshairs`), each sub-module's `settings.json` under `%LOCALAPPDATA%\Microsoft\PowerToys\<SubModule>\`, borrowed Settings UI navigation/placement, cursor position, and Windows client-area animation state (`SPI_GETCLIENTAREAANIMATION`) before mutation; restore and verify all baselines afterward.
- Close only test-owned windows (such as an owned Notepad fixture for exclusion or focus-loss checks); never close pre-existing user or Settings windows.
- Restore all configured shortcuts, toggles, and colors on exit and failure. Restore system cursors (`SPI_SETCURSORS`) **only** when the run actually mutated system cursors via `AutoHideCursor` (after stopping its worker via a permitted route and verifying a safe cursor-restoration plan); never reset untouched system cursors.
- Distinguish physical input delivery (chords, mouse clicks/drags, edge crossings, held buttons) from Named Event downstream triggers; never substitute a Named Event for a hotkey-binding or physical-gesture assertion.
- Conditional hardware or environment prerequisites (multi-monitor topology, display scaling/reordering, native fullscreen Game Mode, physical non-injected keyboard input) are scoped per assertion so unavailable conditions do not obscure independent standard-user coverage.
- Use the [module profile](../modules/mouse-utils.md) for interaction, observation, and restoration mechanics.

## Mouse Utilities (27 items)

### Find My Mouse

- [ ] **Find My Mouse activation, dismissal, and enablement lifecycle** [ID: MU-FMM-LIFECYCLE] [ADMIN: NO]
  Enable Find My Mouse with Left Ctrl double-press active. Without moving the mouse, double-press Left Ctrl to show the spotlight overlay, dismiss it with a keyboard key, trigger it again and dismiss it with a mouse click. Disable Find My Mouse, confirm double-pressing Left Ctrl no longer shows the overlay, then re-enable and confirm activation recovers.
  - **MU-FMM-LIFECYCLE.show-and-key-dismiss**: Double-pressing Left Ctrl shows the Find My Mouse overlay window, and pressing another keyboard key hides it.
  - **MU-FMM-LIFECYCLE.show-and-mouse-dismiss**: Double-pressing Left Ctrl shows the overlay again, and clicking a mouse button hides it.
  - **MU-FMM-LIFECYCLE.disable-and-reenable**: Disabling Find My Mouse prevents Left Ctrl double-press from showing the overlay (and tears down its trigger event); re-enabling restores Left Ctrl double-press activation.

- [ ] **Find My Mouse activation methods and Win-key gate** [ID: MU-FMM-ACTIVATION] [ADMIN: NO] [CLARITY: REWRITTEN]
  Exercise alternative Find My Mouse activation methods through Settings: Right Ctrl double-press, Require Windows key with double-Ctrl, Shake mouse (with sensitivity settings), and Custom shortcut (`Win+Shift+F` or an unused binding). Confirm each configured method activates the overlay and restore the original activation method.
  - **MU-FMM-ACTIVATION.right-ctrl**: Selecting Press Right Control twice activates the overlay on double Right Ctrl.
  - **MU-FMM-ACTIVATION.include-win-key**: Enabling Include Windows key blocks bare double-Ctrl activation and activates when holding Windows key during double-Ctrl.
  - **MU-FMM-ACTIVATION.shake**: Selecting Shake mouse activates the overlay when shaking the pointer beyond the configured minimum distance, interval, and shake factor.
  - **MU-FMM-ACTIVATION.custom-shortcut**: Selecting Custom shortcut activates the overlay via the configured shortcut chord.

- [ ] **Find My Mouse appearance, transparency, zoom, and animation** [ID: MU-FMM-APPEARANCE] [ADMIN: NO] [CLARITY: REWRITTEN]
  Configure Find My Mouse appearance settings through Settings: semi-transparent background color and spotlight color (alpha encoded in color values, replacing the removed separate opacity slider), spotlight radius, spotlight initial zoom (`1x` vs `9x`), and animation duration. Enable client-area animations temporarily if disabled by the session (restoring afterward) and observe rendered pixels over a stable surface.
  - **MU-FMM-APPEARANCE.colors-alpha-radius**: Configured background color/alpha, spotlight color/alpha, and spotlight radius blend accurately at interior and exterior pixel probes.
  - **MU-FMM-APPEARANCE.initial-zoom**: Setting spotlight initial zoom to `1x` keeps an exterior probe outside the spotlight immediately on show, whereas `9x` initially covers the exterior probe before shrinking.
  - **MU-FMM-APPEARANCE.animation-duration**: Configuring a long animation duration produces a correspondingly longer transition time from initial zoomed spotlight to final radius when Windows client-area animations are enabled.

- [ ] **Find My Mouse excluded apps** [ID: MU-FMM-EXCLUSIONS] [ADMIN: NO]
  Add a target process name to Find My Mouse Excluded apps in Settings. Focus that excluded application and trigger Find My Mouse to confirm activation is suppressed. Focus a non-excluded test-owned Notepad window and confirm activation succeeds. Clear the temporary exclusion and close only the owned Notepad fixture.
  - **MU-FMM-EXCLUSIONS.blocked-when-excluded**: Activation is suppressed while a window belonging to an app listed in Excluded apps owns the foreground.
  - **MU-FMM-EXCLUSIONS.allowed-otherwise**: Activation succeeds once a non-excluded foreground window takes focus.

- [ ] **Find My Mouse Game Mode suppression** [ID: MU-FMM-GAMEMODE] [ADMIN: NO]
  Requires a fullscreen Direct3D/CG native fullscreen game fixture that triggers Windows Game Mode / `QUERY_USER_NOTIFICATION_STATE`. Confirm the Do not activate on Game Mode checkbox persists, blocks activation when enabled during native fullscreen play, and permits activation when disabled.
  - **MU-FMM-GAMEMODE.setting-persists**: Toggling Do not activate on Game Mode persists to `FindMyMouse\settings.json`.
  - **MU-FMM-GAMEMODE.suppress-when-enabled**: With Game Mode suppression enabled and a native fullscreen game running, double-pressing Left Ctrl does not show the overlay.
  - **MU-FMM-GAMEMODE.allow-when-disabled**: With Game Mode suppression disabled and the same native fullscreen game running, double-pressing Left Ctrl shows the overlay.

### Mouse Highlighter

- [ ] **Mouse Highlighter click, drag, toggle-off, and disable lifecycle** [ID: MU-MH-LIFECYCLE] [ADMIN: NO]
  Enable Mouse Highlighter in Circle highlight mode. Activate with the configured shortcut, verify left-click and right-click draw distinct highlight circles, drag with left button held and then right button held so each highlight follows the cursor, press the activation shortcut again to deactivate and confirm clicks no longer highlight, then disable Mouse Highlighter and confirm the shortcut no longer activates.
  - **MU-MH-LIFECYCLE.clicks**: Left-click and right-click render visible highlights using their configured click colors while Mouse Highlighter is active.
  - **MU-MH-LIFECYCLE.left-drag**: Holding the left mouse button and dragging moves the left-button highlight with the cursor.
  - **MU-MH-LIFECYCLE.right-drag**: Holding the right mouse button and dragging moves the right-button highlight with the cursor.
  - **MU-MH-LIFECYCLE.toggle-off-and-disable**: Pressing the activation shortcut again stops click highlights, and disabling Mouse Highlighter prevents the shortcut from activating it.

- [ ] **Mouse Highlighter shortcut rebinding and auto-activate** [ID: MU-MH-SHORTCUT] [ADMIN: NO]
  Rebind Mouse Highlighter's activation shortcut through Settings to an unused chord, confirm the new chord toggles the overlay while the old chord does not, and restore the original binding. Enable Automatically activate on utility startup and confirm the overlay becomes active automatically when the module enables.
  - **MU-MH-SHORTCUT.rebind**: Changing the activation shortcut updates persisted settings, activates and deactivates with the new chord, and rejects the former chord.
  - **MU-MH-SHORTCUT.auto-activate**: Enabling Automatically activate starts Mouse Highlighter visible upon module enable without pressing the activation shortcut.

- [ ] **Mouse Highlighter circle colors, alpha, radius, and fade timing** [ID: MU-MH-CIRCLE] [ADMIN: NO] [CLARITY: REWRITTEN]
  Configure primary (left) button click color, secondary (right) button click color, color alpha/opacity, highlight radius, fade delay, and fade duration through Settings. With client-area animations enabled (restoring afterward if changed), observe blended interior/exterior pixels and post-release fade delay and fade duration timing.
  - **MU-MH-CIRCLE.colors-alpha-radius**: Configured left/right button colors, alpha transparency, and highlight radius match blended pixel observations inside and outside the circle.
  - **MU-MH-CIRCLE.fade-timing**: Releasing a mouse button holds the highlight through the configured fade delay and fades smoothly back to the desktop over the configured fade duration.

- [ ] **Mouse Highlighter Spotlight mode** [ID: MU-MH-SPOTLIGHT] [ADMIN: NO]
  Switch Mouse Highlighter appearance mode to Spotlight and configure Always highlight color and radius. Activate the overlay over a stable desktop surface and move the pointer to confirm a transparent inner circle surrounded by the configured Always highlight color that tracks cursor movement smoothly.
  - **MU-MH-SPOTLIGHT.render-and-follow**: Spotlight mode renders a transparent circle around the pointer, tints outside pixels with Always highlight color, and tracks pointer movement smoothly.

- [ ] **Mouse Highlighter Ripple mode** [ID: MU-MH-RIPPLE] [ADMIN: NO]
  Switch Mouse Highlighter appearance mode to Ripple and configure ripple size, intensity, duration, drag trail, and release pulse. Confirm quick clicks expand and clear within the configured size/duration, held drags follow or stay pinned per Show drag trail, and releasing a right-button hold draws the release pulse when enabled.
  - **MU-MH-RIPPLE.quick-click**: A quick click renders an expanding ripple matching the configured size, intensity, and duration and clears afterward.
  - **MU-MH-RIPPLE.drag-trail**: Toggling Show drag trail controls whether the held ripple indicator follows cursor movement during a drag or stays at the press point.
  - **MU-MH-RIPPLE.release-pulse**: With Show release pulse enabled, releasing a held right click draws the release pulse effect.

### Mouse Pointer Crosshairs

- [ ] **Mouse Pointer Crosshairs activation, tracking, toggle-off, and disable lifecycle** [ID: MU-MPC-LIFECYCLE] [ADMIN: NO]
  Enable Mouse Pointer Crosshairs, press its activation shortcut, verify the crosshairs appear around the cursor and follow cursor movement, press the shortcut again to hide them, then disable the module and confirm the shortcut no longer activates.
  - **MU-MPC-LIFECYCLE.show-and-follow**: Pressing the activation shortcut displays the crosshairs centered on the cursor and updates their position as the cursor moves.
  - **MU-MPC-LIFECYCLE.toggle-off-and-disable**: Pressing the shortcut again hides the crosshairs, and disabling the module prevents shortcut activation.

- [ ] **Mouse Pointer Crosshairs shortcut rebinding** [ID: MU-MPC-SHORTCUT] [ADMIN: NO]
  Change Mouse Pointer Crosshairs' activation shortcut through Settings to an unused chord, confirm the new chord toggles crosshairs while the former chord does not, and restore the original binding.
  - **MU-MPC-SHORTCUT.rebind**: The newly saved shortcut activates and hides crosshairs while the previous shortcut does not.

- [ ] **Mouse Pointer Crosshairs color, opacity, geometry, and border settings** [ID: MU-MPC-APPEARANCE] [ADMIN: NO]
  Configure Crosshairs color, Crosshairs opacity, Center radius, Thickness, Border color, and Border size through Settings and inspect rendered pixels around the cursor.
  - **MU-MPC-APPEARANCE.color-and-opacity**: Configured Crosshairs color and opacity blend accurately over the background surface.
  - **MU-MPC-APPEARANCE.geometry-and-border**: Configured center radius (gap), line thickness, border color, and border size match pixel measurements across the crosshair arms.

- [ ] **Mouse Pointer Crosshairs orientation, fixed length, auto-hide, and auto-activate** [ID: MU-MPC-OPTIONS] [ADMIN: NO]
  Configure Orientation (Both, Vertical only, Horizontal only), Fixed length toggle and length, Auto-hide when cursor is hidden, and Automatically activate on startup through Settings and verify each setting's persistence and observable rendering behavior.
  - **MU-MPC-OPTIONS.orientation-and-fixed-length**: Horizontal-only and vertical-only orientations render only the selected axis, and enabling Fixed length constrains arm reach to the configured pixel length.
  - **MU-MPC-OPTIONS.auto-hide-and-auto-activate**: Enabling Auto-hide persists to settings and hides/restores the crosshairs when the cursor hides and reappears, and enabling Automatically activate starts crosshairs visible upon module enable without pressing the shortcut.

- [ ] **Gliding Cursor activation, motion, speed settings, and Escape cancellation** [ID: MU-MPC-GLIDING] [ADMIN: NO]
  With Mouse Pointer Crosshairs enabled, activate Gliding Cursor via its shortcut (`Win+Alt+.`), confirm crosshairs appear and the cursor glides automatically across the axis, press Escape to cancel and verify the overlay hides and cursor stops moving, and confirm Travel speed and Delay speed settings persist.
  - **MU-MPC-GLIDING.activate-and-escape**: Pressing the Gliding Cursor shortcut shows the gliding crosshairs and moves the cursor automatically; pressing Escape dismisses the overlay and halts cursor motion.
  - **MU-MPC-GLIDING.speed-settings**: Adjusting Gliding Cursor travel speed and delay speed persists to `MousePointerCrosshairs\settings.json`.

### Mouse Jump

- [ ] **Mouse Jump activation, click-to-jump, dismissal, and disable lifecycle** [ID: MU-MJ-LIFECYCLE] [ADMIN: NO]
  Enable Mouse Jump and confirm `PowerToys.MouseJump.WinUI3.exe` starts. Press the activation shortcut to show the screen preview, click a target point in the preview and verify the preview closes and the cursor jumps to the corresponding screen location, re-open and verify Escape and focus-loss dismiss the preview, then disable Mouse Jump and confirm the process exits and the shortcut no longer activates.
  - **MU-MJ-LIFECYCLE.show-and-jump**: Pressing the activation shortcut displays the Mouse Jump preview window, and clicking a point inside the preview closes it and moves the cursor to the matching desktop coordinates.
  - **MU-MJ-LIFECYCLE.dismiss-escape-and-focus-loss**: Pressing Escape dismisses the visible preview, and switching foreground to an owned Notepad window also dismisses the preview.
  - **MU-MJ-LIFECYCLE.disable-exits**: Disabling Mouse Jump terminates `PowerToys.MouseJump.WinUI3.exe` and prevents the activation shortcut from reopening the preview.

- [ ] **Mouse Jump shortcut rebinding** [ID: MU-MJ-SHORTCUT] [ADMIN: NO]
  Change Mouse Jump's activation shortcut through Settings to an unused chord, confirm the new chord opens the screen preview while the previous chord does not, and restore the original binding.
  - **MU-MJ-SHORTCUT.rebind**: The changed shortcut opens the Mouse Jump preview and the old shortcut no longer triggers it.

- [ ] **Mouse Jump thumbnail size and customizable appearance** [ID: MU-MJ-APPEARANCE] [ADMIN: NO]
  Edit Maximum thumbnail size (width/height) via the Thumbnail size edit flyout and verify the preview window bounds match the style-aware expected outer dimensions (scaled monitor content plus fixed borders/padding) without restarting the Mouse Jump process. Switch Preview type across Compact, Bezelled, and Custom, configure custom background, border, and bezel colors/thicknesses, and verify the live preview renders the configured colors.
  - **MU-MJ-APPEARANCE.thumbnail-size**: Updating maximum thumbnail width and height resizes the rendered preview window to the style-aware expected outer bounds (accounting for fixed preview borders and padding around scaled monitor content) while keeping the existing process alive.
  - **MU-MJ-APPEARANCE.preview-style-colors**: Selecting Custom preview type and configuring background, border, and bezel colors renders those configured colors in the live preview window.

- [ ] **Mouse Jump multi-monitor, scaling, and display topology changes** [ID: MU-MJ-DISPLAY] [ADMIN: NO]
  Conditional display-hardware checks: reorder displays in Windows Display settings, change display scaling, and unplug/reconnect additional monitors, confirming Mouse Jump updates its preview layout and cursor mapping accurately after each change.
  - **MU-MJ-DISPLAY.reorder-screens**: After reordering monitors in Display settings, Mouse Jump reflects the updated arrangement and jumps accurately.
  - **MU-MJ-DISPLAY.change-scaling**: After changing monitor DPI scaling, Mouse Jump renders cleanly and jumps accurately.
  - **MU-MJ-DISPLAY.unplug-monitors**: After disconnecting additional monitors, Mouse Jump reflects the remaining monitor(s) without error and jumps accurately.

### Cursor Wrap

- [ ] **Cursor Wrap default state, shortcut toggle, edge wrapping, and disable lifecycle** [ID: MU-CW-LIFECYCLE] [ADMIN: NO]
  Confirm Cursor Wrap ships disabled by default (`DefaultEnabled::No`). Enable Cursor Wrap, toggle wrapping on via its activation shortcut (`Win+Alt+U`), confirm moving the pointer across screen edges wraps to the opposite edge without error, toggle off with the shortcut and confirm wrapping stops, rebind the shortcut and verify the new chord works, then disable Cursor Wrap and confirm wrapping stops.
  - **MU-CW-LIFECYCLE.default-disabled**: Verify Cursor Wrap's shipped default enablement is disabled (`DefaultEnabled::No` / disabled on fresh settings).
  - **MU-CW-LIFECYCLE.toggle-wrap-and-disable**: Enabling Cursor Wrap and pressing the activation shortcut wraps cursor movement across screen edges; pressing the shortcut again and disabling the module both stop wrapping.
  - **MU-CW-LIFECYCLE.rebind-shortcut**: Changing Cursor Wrap's activation shortcut toggles wrapping with the new chord and ignores the former chord.

- [ ] **Cursor Wrap modes and modifier activation** [ID: MU-CW-MODES] [ADMIN: NO]
  Configure Cursor Wrap Wrap mode (Both, Vertical only, Horizontal only) and Activation mode (Always, While holding Ctrl, While holding Shift) through Settings and confirm each combination wraps only the permitted edges under the required modifier state.
  - **MU-CW-MODES.wrap-direction**: Both wraps all four edges, Horizontal only wraps left/right without wrapping top/bottom, and Vertical only wraps top/bottom without wrapping left/right.
  - **MU-CW-MODES.modifier-activation**: Holding Ctrl mode wraps only while Ctrl is held, and Holding Shift mode wraps only while Shift is held.

- [ ] **Cursor Wrap drag, single-monitor, auto-activate, and Game Mode guards** [ID: MU-CW-GUARDS] [ADMIN: NO]
  Exercise Cursor Wrap guard options through Settings: Disable wrap during drag, Disable on single monitor, Automatically activate on startup, and Disable in Game Mode.
  - **MU-CW-GUARDS.drag-suppression**: With Disable wrap during drag enabled, holding the left mouse button while crossing an edge prevents wrapping; releasing restores wrapping.
  - **MU-CW-GUARDS.single-monitor-suppression**: On a single-monitor host, enabling Disable on single monitor suppresses edge wrapping on all edges.
  - **MU-CW-GUARDS.auto-activate**: Enabling Automatically activate starts Cursor Wrap active upon module enable without pressing the activation shortcut.
  - **MU-CW-GUARDS.game-mode-setting**: Toggling Disable in Game Mode persists to `CursorWrap\settings.json`.
  - **MU-CW-GUARDS.game-mode-suppression**: With Disable in Game Mode enabled and an exclusive-fullscreen Direct3D fixture active (such as `PtAotD3DFixture` verified via `Get-PtAlwaysOnTopGameMode`), Cursor Wrap suppresses wrapping while the fullscreen surface is active.

- [ ] **Cursor Wrap multi-monitor operation** [ID: MU-CW-MULTIMON] [ADMIN: NO]
  Requires a multi-monitor setup (2+ displays). Enable Cursor Wrap and cross the outer perimeter edges across multiple monitors, verifying wrapping works cleanly without cursor trapping or errors.
  - **MU-CW-MULTIMON.outer-edge-wrap**: Across 2+ monitors, moving past outer display edges wraps cleanly to the opposite outer edge without error.

### Auto Hide Cursor

- [ ] **Auto Hide Cursor lifecycle and worker supervision** [ID: MU-AHC-LIFECYCLE] [ADMIN: NO]
  Enable Auto Hide Cursor (CursorHide) in Settings and confirm `PowerToys.AutoHideCursor.exe` runs when at least one trigger (Hide on typing or Hide on idle) is enabled, stops when both triggers are off or when the module is disabled, disables its behavior expander when the module is off, and leaves visible system cursors restored after disabling.
  - **MU-AHC-LIFECYCLE.toggle-and-worker**: Enabling Auto Hide Cursor with an active trigger starts `PowerToys.AutoHideCursor.exe`; disabling both triggers or disabling the module stops the worker and restores normal system cursors.
  - **MU-AHC-LIFECYCLE.expander-state**: The Behavior SettingsExpander is disabled while Auto Hide Cursor is off and enabled while it is on.

- [ ] **Auto Hide Cursor hide-on-idle, idle delay boundaries, and hide-on-typing** [ID: MU-AHC-IDLE-TYPING] [ADMIN: NO]
  Verify Hide on typing and Hide on idle checkboxes persist independently, Idle delay is enabled only when Hide on idle is checked and persists boundary values (`1` s -> `1000` ms and `60` s -> `60000` ms), enabling Hide on idle hides the system cursor after the configured idle delay and restores it on mouse movement, and note that Hide on typing ignores synthetic injected keystrokes (`LLKHF_INJECTED`) and requires physical keyboard input for live hide confirmation.
  - **MU-AHC-IDLE-TYPING.settings-and-delay-bounds**: Hide on typing and Hide on idle persist independently; Idle delay enables only with Hide on idle and persists `1` s (`1000` ms) and `60` s (`60000` ms).
  - **MU-AHC-IDLE-TYPING.idle-hide-and-mouse-restore**: With Hide on idle enabled at `1` s, leaving input idle hides the system cursor and subsequent mouse movement restores a visible system cursor.
  - **MU-AHC-IDLE-TYPING.typing-hide-physical**: With Hide on typing enabled, physical non-injected keyboard input hides the cursor and mouse movement restores it (synthetic `SendInput` keys are filtered by `LLKHF_INJECTED`).

### Mouse Button Lock

- [ ] **Mouse Button Lock settings, button checkboxes, and boundary persistence** [ID: MU-MBL-SETTINGS] [ADMIN: NO]
  Enable Mouse Button Lock and verify its Options expander enables/disables with the module toggle. Toggle Left, Right, and Middle mouse button lock checkboxes independently and confirm each persists to `MouseButtonLock\settings.json`. Set Hold duration slider to boundaries (`200` ms and `2200` ms) and Move-cancel pixels NumberBox to boundaries (`0` and `100`) and confirm persisted values match.
  - **MU-MBL-SETTINGS.enable-and-checkboxes**: Module toggle enables/disables the Options expander, and LMB, RMB, and MMB lock checkboxes persist independently.
  - **MU-MBL-SETTINGS.thresholds-persist**: Hold duration (`200`–`2200` ms) and Move-cancel pixels (`0`–`100`) persist accurately to `MouseButtonLock\settings.json`.

- [ ] **Mouse Button Lock hold-to-lock, release gestures, and cancellation** [ID: MU-MBL-BEHAVIOR] [ADMIN: NO]
  With Mouse Button Lock enabled and a short hold duration (e.g., `300` ms) configured for an enabled button (e.g., Left or Middle button on an empty/safe area), verify holding past the threshold keeps the button logically locked down after physical release (`GetAsyncKeyState`), tapping the same button or pressing another button releases the lock cleanly, releasing before the threshold does not lock, moving beyond Move-cancel pixels during the hold cancels the lock, disabled buttons do not lock, and disabling the module stops locking.
  - **MU-MBL-BEHAVIOR.lock-and-release**: Holding an enabled button past the hold threshold locks it down upon release, and tapping the same button (or pressing another button) releases the lock cleanly.
  - **MU-MBL-BEHAVIOR.under-threshold-and-move-cancel**: Releasing before the hold threshold or moving the pointer beyond Move-cancel pixels during the hold prevents locking.
  - **MU-MBL-BEHAVIOR.disabled-button-and-module**: Holding a button whose checkbox is off, or holding any button after disabling Mouse Button Lock, does not lock the button.
