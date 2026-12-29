# Window Hopper - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session or elevated policy access.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Use disposable, identity-tracked owned top-level windows from two distinct executable image paths:
  one executable providing multiple same-image windows (including separate processes for cross-process
  same-application checks and distinct solid fill colors for preview membership) and a second executable
  providing a different-image window. Never cycle onto, close, or mutate pre-existing user windows.
- Preserve `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json`,
  `%LOCALAPPDATA%\Microsoft\PowerToys\AltWindowCycle\settings.json`, original `enabled.AltWindowCycle`,
  borrowed Settings navigation/placement, foreground, and pointer. Restore through the shipped Settings UI,
  verify persistence and runtime state, and close all owned fixture processes/windows in cleanup.
- Match actual PowerToys Runner and fixture integrity before shortcut input; do not replace installed
  binaries or edit product settings JSON to bypass Settings UI flows.
- See the [Window Hopper module profile](../modules/window-hopper.md),
  [session restoration](../guides/session-safety.md),
  [module lifecycle](../guides/module-lifecycle.md), and
  [shortcut recording](../guides/shortcut-recorder.md) for the operating contracts.
  Multi-monitor and admin-only GPO checks retain their stated prerequisites; unavailable conditions
  do not cancel independent standard-user coverage.

## Window Hopper (13 items)

### Enablement and Settings page

- [ ] **Settings page navigation, controls and attribution** [ID: WH-SETTINGS-UI] [ADMIN: NO]
  Navigate to Window Hopper under Windowing & Layouts in Settings. Verify the page exposes the module
  enable switch, the Activation group containing Next window and Previous window shortcut controls, and
  the `Wzhudev's work on AltBackTick` attribution link. Toggle Window Hopper off and on through the
  Settings switch and verify dependent control gating, Runner-hosted overlay HWND lifecycle, and retention
  after navigating away and returning.
  - **WH-SETTINGS-UI.page**: Window Hopper opens under Windowing & Layouts with the module enable toggle, Next window and Previous window shortcut controls, and the `Wzhudev's work on AltBackTick` attribution link.
  - **WH-SETTINGS-UI.disable-gating**: Disabling Window Hopper through the Settings switch disables the Activation shortcut controls and destroys both Runner-hosted module HWNDs (`AltWindowCycleOverlay`, `AltWindowCycleThumbHost`).
  - **WH-SETTINGS-UI.enable-ready**: Enabling Window Hopper through the Settings switch enables the Activation shortcut controls and creates both Runner-hosted module HWNDs (hidden while idle) without restarting PowerToys.
  - **WH-SETTINGS-UI.retained**: Navigating to another Settings page and returning retains Window Hopper's enablement state and configured shortcuts.

- [ ] **Live disable stops cycling and re-enable restores it** [ID: WH-DISABLE-LIVE] [ADMIN: NO]
  With three owned same-image windows prepared, verify cycling works while enabled, then disable Window
  Hopper through the Settings switch. Attempt both the next-window and previous-window shortcuts while
  disabled and confirm neither displays the switcher nor changes foreground. Re-enable Window Hopper
  through Settings without restarting PowerToys and confirm cycling works again.
  - **WH-DISABLE-LIVE.stopped**: After disabling Window Hopper via Settings, neither the next-window nor previous-window shortcut displays `AltWindowCycleOverlay` or changes the foreground window.
  - **WH-DISABLE-LIVE.reenabled**: Re-enabling Window Hopper via Settings without restarting PowerToys recreates the module HWNDs and restores live window cycling.

### Same-application cycling and direction control

- [ ] **Same-application filtering and preview membership** [ID: WH-SAME-APP-FILTER] [ADMIN: NO]
  Prepare three separate owned processes from the same executable image (each painted a distinct solid
  color) and one owned process from a different executable image interleaved in Z-order. Focus the first
  same-image window and hold the next-window shortcut to inspect the composed overlay previews, then step
  through the cycle and confirm only same-image windows participate.
  - **WH-SAME-APP-FILTER.previews**: Composed pixels of the visible overlay contain all three same-image window colors (aggregated across pages when the display's `PageSize` is smaller than 3) and exclude the interleaved different-image window color on every page.
  - **WH-SAME-APP-FILTER.cycle-only-same-app**: Cycling across all slots activates only the three same-image windows and never activates the interleaved different-image window.

- [ ] **Forward cycling, hold-before-commit and wraparound** [ID: WH-CYCLE-FORWARD-WRAP] [ADMIN: NO]
  Arrange three owned same-image windows in known MRU Z-order with a different-image window interleaved.
  From the anchor window, hold the next-window modifier and press the key 1, 2, 3, and 4 times across
  separate cycles. Confirm the overlay stays visible and the anchor remains foreground until modifier
  release, then confirm each release activates the exact expected target including wraparound.
  - **WH-CYCLE-FORWARD-WRAP.hold-no-commit**: Across 1, 2, 3, and 4 forward presses while the hold modifier stays pressed, the overlay remains visible and the anchor window remains foreground.
  - **WH-CYCLE-FORWARD-WRAP.targets**: Releasing the hold modifier after 1, 2, 3, and 4 forward presses hides the overlay and activates the exact expected MRU same-image window (including wraparound to anchor on 3 and next on 4).

- [ ] **Reverse cycling and wraparound** [ID: WH-CYCLE-REVERSE-WRAP] [ADMIN: NO]
  Arrange three owned same-image windows in known MRU Z-order with a different-image window interleaved.
  From the anchor window, invoke the previous-window shortcut 1, 2, 3, and 4 times while keeping the
  stable hold modifier pressed. Confirm no premature activation occurs before release, then confirm each
  release activates the exact expected reverse MRU target including wraparound.
  - **WH-CYCLE-REVERSE-WRAP.hold-no-commit**: Across 1, 2, 3, and 4 reverse presses while the hold modifier stays pressed, the overlay remains visible and the anchor window remains foreground.
  - **WH-CYCLE-REVERSE-WRAP.targets**: Releasing the hold modifier after 1, 2, 3, and 4 reverse presses hides the overlay and activates the exact expected reverse MRU same-image window (including wraparound).

- [ ] **Mid-cycle direction reversal without premature commit** [ID: WH-DIRECTION-SHIFT] [ADMIN: NO]
  Snapshot both shortcuts; if customized, collision-check and temporarily set the default ``Alt + ` ``
  (Next window) and ``Alt + Shift + ` `` (Previous window) bindings through Settings, and restore and
  verify the original bindings inside this case's `finally` block (clearing completed receipts before any
  later Runner restart). Start a forward cycle with ``Alt + ` ``, step forward again, then hold `Shift`
  and press `` ` `` to reverse direction. Release only `Shift` while keeping `Alt` held and verify the
  overlay stays visible without committing. Press `` ` `` once more and release `Alt` to verify final
  target activation.
  - **WH-DIRECTION-SHIFT.shift-release-stays-open**: Releasing Shift while Alt stays held keeps the overlay visible and preserves the anchor foreground without prematurely committing.
  - **WH-DIRECTION-SHIFT.commit-after-reverse**: Stepping forward again and releasing Alt hides the overlay and activates the expected final window.

- [ ] **Escape cancellation and single-window guard** [ID: WH-CANCEL-AND-SINGLE] [ADMIN: NO]
  Open the switcher over the three same-image windows, press `Escape` while the modifier is still held,
  release modifiers, and verify foreground did not change and a subsequent cycle still commits normally.
  Then focus the single-window different-image application and trigger both next and previous shortcuts,
  confirming the switcher never appears and foreground does not leave that window.
  - **WH-CANCEL-AND-SINGLE.escape-cancel**: Pressing Escape while the overlay is visible dismisses it immediately, keeps the anchor foreground after modifier release, and allows a subsequent cycle to succeed.
  - **WH-CANCEL-AND-SINGLE.single-window**: Focusing a single-window application and invoking either shortcut never shows the overlay and keeps that window in the foreground.

### Window states, overlay visuals and pagination

- [ ] **Minimized same-app window inclusion and restoration** [ID: WH-MINIMIZED-RESTORE] [ADMIN: NO]
  With three owned same-image windows open, minimize one of the non-anchor windows (`IsIconic` true).
  Trigger Window Hopper from the anchor window, cycle to the minimized window, and release the modifier;
  confirm the minimized window restores out of iconic state and acquires foreground.

- [ ] **Overlay presentation, focus highlight, click-through and pagination** [ID: WH-OVERLAY-VISUALS] [ADMIN: NO]
  Inspect the live overlay geometry, styles, and composed visuals on both a 3-window cycle and a
  multi-page same-image window set exceeding the anchor monitor's uncapped single-page capacity
  (`MaxSinglePageCapacity + 1` test-owned top-level windows with no Win32 owner window). Verify centered
  placement within the anchor monitor work area, dark card chrome with a moving accent focus ring,
  non-activating click-through window styles, and multi-page pagination without a solid opaque footer bar.
  - **WH-OVERLAY-VISUALS.chrome-and-focus**: The visible overlay is centered within the anchor monitor work area with dark rounded cards and a distinct accent focus highlight that moves to the next tile when stepping.
  - **WH-OVERLAY-VISUALS.click-through**: `AltWindowCycleThumbHost` exposes `WS_DISABLED` and `WS_EX_NOACTIVATE` while `AltWindowCycleOverlay` exposes `WS_EX_NOACTIVATE` and `WS_EX_LAYERED`, keeping focus on the anchor window.
  - **WH-OVERLAY-VISUALS.pagination**: With more same-image windows than fit on one page, the overlay paginates across pages, renders the `current / total` footer without a solid opaque bar across the bottom margin, and activates a page-2 window on release.

### Shortcut customization

- [ ] **Customizing both shortcuts live through Settings** [ID: WH-CUSTOM-SHORTCUTS] [ADMIN: NO]
  Using the shipped Settings shortcut editors, assign collision-checked temporary shortcuts to Next
  window (e.g., `Ctrl+F9`) and Previous window (e.g., `Ctrl+F10`). Verify JSON persistence, accessible
  button text, live activation on `Ctrl` release without restarting PowerToys, and that the old bindings
  no longer trigger. Also verify Cancel discards a draft chord, and restore the original bindings and
  confirm they work again.
  - **WH-CUSTOM-SHORTCUTS.save-and-persist**: Saving temporary shortcuts updates both controls' accessible `HelpText` and persists all six fields (`win`, `ctrl`, `alt`, `shift`, `code`, `key`) in `AltWindowCycle\settings.json`.
  - **WH-CUSTOM-SHORTCUTS.new-active**: Both temporary shortcuts display the overlay while `Ctrl` is held and activate the expected forward and reverse windows on release without restarting PowerToys.
  - **WH-CUSTOM-SHORTCUTS.old-inactive**: While temporary shortcuts are active, the previous bindings do not display the overlay or change foreground.
  - **WH-CUSTOM-SHORTCUTS.cancel**: Capturing a different draft chord in the shortcut dialog and invoking Cancel preserves the saved binding and UI text unchanged.
  - **WH-CUSTOM-SHORTCUTS.restore**: Restoring the original bindings through Settings restores persisted JSON, UI display, and live cycling with the original shortcuts.

### Welcome, multi-monitor and policy

- [ ] **Welcome (OOBE) page and Settings link** [ID: WH-OOBE-ENTRY] [ADMIN: NO]
  Open Welcome to PowerToys (`OOBE`) and select Window Hopper. Verify its title and configured next and
  previous shortcuts are displayed, and that invoking Open Settings (`AltWindowCycleOpenSettingsButton`)
  navigates main Settings to the Window Hopper page. Close only an owned OOBE window afterward.

- [ ] **Multi-monitor anchor centering** [ID: WH-MULTI-MONITOR] [ADMIN: NO]
  *(Requires 2+ active monitors)* Place the anchor same-image window on a secondary monitor and trigger
  Window Hopper. Verify the overlay centers inside the secondary monitor's work area rather than on the
  primary monitor, and commits to the selected window cleanly.

- [ ] **Group Policy enabled/disabled enforcement** [ID: WH-GPO-POLICY] [ADMIN: YES]
  *(Requires authorized elevated policy access; declare `AllowRunnerRestart=$true` on the Settings
  resource before capture and record original existence, kind, and data of
  `HKLM\Software\Policies\PowerToys\ConfigureEnabledUtilityAltWindowCycle`)* Configure
  `ConfigureEnabledUtilityAltWindowCycle` to Disabled (`0`) and Enabled (`1`) in turn, reloading Runner
  policy via the shared `Restart-PtRunner` contract after each registry write and re-acquiring fresh
  post-restart Settings/Runner identities. Unconditionally restore the exact original registry
  existence/kind/value and reload Runner before lifecycle cleanup even on failure. Verify Settings displays
  the GPO warning and locks the Window Hopper toggle accordingly, and confirm Runner honors each policy state.
  - **WH-GPO-POLICY.enforced-disabled**: Policy value `0` (after policy reload via `Restart-PtRunner`) locks Window Hopper disabled in Settings with the GPO warning and prevents module runtime activation.
  - **WH-GPO-POLICY.enforced-enabled**: Policy value `1` (after policy reload via `Restart-PtRunner`) locks Window Hopper enabled in Settings with the GPO warning and allows module runtime activation; original registry state is restored and reloaded afterward.
