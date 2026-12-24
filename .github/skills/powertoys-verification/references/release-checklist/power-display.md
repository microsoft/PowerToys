# Power Display - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session or privileged fixture.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Preserve original monitor hardware values, module/general/Light Switch settings, profiles,
  discovery state, window ownership and desktop state. Restore the original values, not defaults.
  See [fixtures and restoration](../modules/power-display.md#fixtures-and-restoration) and the [shared recording workflow](../guides/recording-workflow.md).
- Use collision-checked owned profiles/mappings. Do not expose existing profile names,
  monitor identifiers, clipboard content or unrelated desktop pixels in shared evidence.
- Real hardware readback is required for hardware effects; a slider, cached CLI value or
  saved JSON alone is insufficient. Keep DDC/CI, WMI, multi-monitor, mixed-DPI and touch
  conditions independently reportable.
- Record every declared matrix row under its existing child assertion, with a local
  monitor alias, actual observations and unmet prerequisites. Partial rows do not pass
  the whole child; see [condition recording](../modules/power-display.md#condition-recording).
- Input-source, color-temperature, power-state, rotation, hot-plug, sleep, crash recovery,
  policy and migration cases require an appropriate disposable setup and recovery authority.
  Never risk the only remote-control display, induce a crash, bypass a blacklist or seed
  crash flags on the ordinary shared desktop. Retain unavailable conditions as unexecuted.

## Power Display (34 items)

### Settings and entry points

- [ ] **Enable and disable** [ID: PD-ENABLE] [ADMIN: NO]
  From its Settings page, cancel the enable warning and check that it stays disabled;
  then explicitly accept the warning and check that the module starts. Disable it and
  confirm the resident process stops and the saved enabled state agrees. Restore the
  original enabled state.
  - **PD-ENABLE.cancel**: Cancel the Settings enable warning; UI and saved enabled state remain disabled.
  - **PD-ENABLE.accept**: Accept the Settings enable warning; saved enabled state and resident process become enabled.
  - **PD-ENABLE.disable**: Disable through Settings; the resident process exits and saved state agrees; restore original enablement.

- [ ] **Open the flyout** [ID: PD-ENTRY] [ADMIN: NO]
  With the module enabled and ready, independently open it from Settings, Quick Access,
  its tray icon and the current configured shortcut. Each route must show the flyout.
  Separately, when no module instance exists, launch the installed GUI without Runner
  arguments: standalone mode shows its window. Do not count standalone or a named event
  as proof of a Settings, tray, Quick Access or keyboard route.
  - **PD-ENTRY.settings**: With the enabled module ready, Settings launch opens the flyout.
  - **PD-ENTRY.quick-access**: With the enabled module ready, the real Quick Access entry opens the flyout.
  - **PD-ENTRY.tray**: With the enabled module ready and tray icon visible, clicking the actual tray icon opens the flyout.
  - **PD-ENTRY.shortcut**: With compatible foreground integrity, the current configured shortcut opens the flyout.
  - **PD-ENTRY.standalone**: With no existing module instance, launching the installed GUI without Runner arguments shows its standalone window.

- [ ] **Change the activation shortcut** [ID: PD-SHORTCUT] [ADMIN: NO]
  Cancel a shortcut draft, then save an unused valid binding. Check cancellation preserves
  the original, every saved modifier/key persists, the new binding toggles the flyout and
  the old binding no longer does. Restore the original and verify its actual activation.
  - **PD-SHORTCUT.cancel**: Cancel a shortcut draft without changing the saved original modifiers/key.
  - **PD-SHORTCUT.save**: Save an unused valid binding; every modifier/key persists and the new binding toggles the flyout.
  - **PD-SHORTCUT.old**: After saving the new binding, the old binding no longer activates Power Display.
  - **PD-SHORTCUT.restore**: Restore the original binding through Settings and observe its actual activation.

- [ ] **Dismiss and reopen** [ID: PD-DISMISS] [ADMIN: NO]
  Press Escape in the foreground flyout and separately move focus to an owned ordinary
  window. Both hide the flyout without terminating the module. Reopen through the same
  tested trigger and check that the surface is usable, without accumulating instances.
  - **PD-DISMISS.escape**: Escape in the foreground flyout hides its window while the module process remains resident.
  - **PD-DISMISS.focus**: Moving focus from the flyout to an owned ordinary window hides the flyout without terminating the module.
  - **PD-DISMISS.reopen**: Reopen with the same tested trigger; the flyout is usable and no extra resident instance accumulates.

- [ ] **Flyout and identify presentation** [ID: PD-PRESENTATION] [ADMIN: NO]
  Toggle tray-icon, profile-switcher and identify-button visibility in Settings, checking
  the corresponding surface and restoring each option. The profile button additionally
  requires saved profiles. With real monitors, identify them and check that each number
  appears on the matching display and the temporary overlays close. On two displays with
  different DPI, including a non-primary/negative-coordinate display, reopen the flyout:
  it stays within the target work area without covering the taskbar or clipping controls.
  - **PD-PRESENTATION.tray**: Changing tray-icon visibility in Settings changes the actual tray entry and can be restored.
  - **PD-PRESENTATION.profiles**: With saved profiles, profile-switcher visibility controls the flyout button; restore the original option.
  - **PD-PRESENTATION.identify-option**: Identify-button visibility controls the refresh menu's identify entry and can be restored.
  - **PD-PRESENTATION.identify**: With real monitors, identify overlays show each correct display number on its display and close afterward.
  - **PD-PRESENTATION.geometry**: On two differently scaled displays including non-primary/negative coordinates, repeated flyout entry stays within the target work area without taskbar overlap or clipped controls.

### Discovery and per-monitor controls

- [ ] **Refresh and display changes** [ID: PD-DISCOVERY] [ADMIN: NO]
  Use the flyout's refresh menu and observe a completed discovery rather than merely a
  successful click. With no controllable monitor, show the settled no-monitors state
  rather than fabricated controls. On an authorized hardware setup, unplug/reconnect and
  wake a display; stale controls are unavailable while discovery runs, then current
  displays return after the configured refresh delay. Stable device/port identities keep
  preferences associated with the right physical display, including identical models.
  - **PD-DISCOVERY.refresh**: Invoke the real flyout refresh menu; observe discovery completing and current controls returning, not merely command acceptance.
  - **PD-DISCOVERY.empty**: When no controllable monitor is present, settled discovery shows a no-monitors state without fabricated hardware controls.
  - **PD-DISCOVERY.hotplug**: On an authorized hardware setup, unplug/reconnect triggers discovery after the configured delay and returns the current display set.
  - **PD-DISCOVERY.wake**: On an authorized display-sleep setup, wake disables stale interaction during discovery and restores current monitor controls afterward.
  - **PD-DISCOVERY.identity**: Across rediscovery/reordering, stable device/port identities preserve the correct physical monitor's preferences, including identical models.

- [ ] **Built-in displays** [ID: PD-INTERNAL] [ADMIN: NO]
  With a WMI-brightness-capable panel, show the localized Built-in Display identity and
  adjust/read back brightness without duplicate DDC controls. Repeat on a dual-GPU laptop
  whose discrete GPU drives the internal panel; nominal connector classification must not
  prevent the WMI-capable panel from being controlled.
  - **PD-INTERNAL.wmi**: A WMI-brightness-capable panel has localized Built-in Display identity, working brightness with independent readback, and no duplicate DDC controls.
  - **PD-INTERNAL.discrete-gpu**: On a dual-GPU laptop with its internal panel driven by the discrete GPU, WMI capability still permits detection and brightness control.

- [ ] **Monitor preferences and visibility** [ID: PD-PREFERENCES] [ADMIN: NO]
  In a monitor's Settings section, enable/disable its supported controls and hide/unhide
  that monitor; the flyout reflects the choices and unsupported feature options stay
  unavailable. Reopen Settings and rediscover the device to check preferences survive.
  With file-write/event instrumentation, verify only edits to the seven persisted monitor
  preferences cause save/notification, in save then IPC then module-event order; runtime
  readings, derived-property notifications and disk reloads do not write back.
  - **PD-PREFERENCES.controls**: Supported per-monitor control options change the flyout; unsupported feature options stay unavailable.
  - **PD-PREFERENCES.hidden**: Hide/unhide a monitor through Settings; only that monitor's flyout visibility changes.
  - **PD-PREFERENCES.persist**: Monitor preferences survive Settings reopening and rediscovery.
  - **PD-PREFERENCES.write-boundary**: With file-write/event instrumentation, only seven user-editable monitor preferences cause save then IPC then module-event; runtime/derived notifications and disk reload do not write back.

- [ ] **Confirm potentially disruptive features** [ID: PD-GUARDED] [ADMIN: NO]
  For a newly discovered compatible monitor, input-source, color-temperature and power-state
  controls default off. For each feature separately, cancel its enable warning and check
  the option remains off; accept it and check the option persists and its supported control
  appears. Enabling a control is not permission to change the hardware. Restore all options.
  - **PD-GUARDED.input-cancel**: On a newly discovered compatible monitor input-source control defaults off; cancel enable and it stays off.
  - **PD-GUARDED.input-enable**: Accept input-source enable; the option persists and supported control appears; restore the option without switching hardware.
  - **PD-GUARDED.color-cancel**: On a newly discovered compatible monitor color-temperature control defaults off; cancel enable and it stays off.
  - **PD-GUARDED.color-enable**: Accept color-temperature enable; the option persists and supported control appears; restore the option without changing hardware.
  - **PD-GUARDED.power-cancel**: On a newly discovered compatible monitor power-state control defaults off; cancel enable and it stays off.
  - **PD-GUARDED.power-enable**: Accept power-state enable; the option persists and supported control appears; restore the option without changing hardware.

- [ ] **Brightness, contrast and volume** [ID: PD-LEVELS] [ADMIN: NO]
  For each supported setting, read its real starting value, choose a distinct safe
  percentage, wait for the user edit to settle and independently read back the hardware.
  The intended monitor changes, other monitors do not, and the original value can be
  restored. Initial volume must reflect a successful device read rather than a placeholder.
  - **PD-LEVELS.brightness**: On supported hardware, a distinct safe brightness edit reaches only the intended monitor and independent hardware readback confirms change and restoration.
  - **PD-LEVELS.contrast**: On supported hardware, a distinct safe contrast edit reaches only the intended monitor and independent hardware readback confirms change and restoration.
  - **PD-LEVELS.volume**: On supported hardware, initial volume reflects the successful device read; a safe edit and restoration are confirmed by independent hardware readback without changing another monitor.

- [ ] **Slider input and wheel increments** [ID: PD-SLIDER-INPUT] [ADMIN: NO]
  On each available brightness/contrast/volume slider, separately exercise mouse drag,
  keyboard arrows, touchscreen drag/tap-on-track, and wheel input. Each settled change
  reaches hardware; wheel input does not also scroll the parent. Select each advertised
  increment preset (1, 2, 5, 10, 15, 20, 25) and verify both wheel directions, with clamping
  at 0 and 100 on a safe instrumented fixture. Tray-wheel Off must not disable slider input.

  | Row key | Required dimensions / fixture | Observe |
  |---|---|---|
  | SI-MOUSE | Each available monitor/feature slider; safe drag | Settled independent hardware change |
  | SI-KEY | Each available slider; keyboard arrows | Settled independent hardware change |
  | SI-TOUCH | Each available slider on touch hardware; drag and track tap separately | Settled independent hardware change for each gesture |
  | SI-STEP | Each available slider; each listed increment; up and down away from boundaries | Actual signed hardware change for that increment |
  | SI-SCROLL | Wheel rows with a scrollable parent positioned away from its limits | Slider changes; parent scroll position does not, rather than a non-scrollable scene appearing unchanged |
  | SI-CLAMP | Each available slider; lower/outward-down and upper/outward-up on a safe instrumented fixture | Hardware clamps at 0/100; missing safe extremes remain unobserved |
  | SI-OFF | Tray-wheel Off; each available slider | Slider input still reaches hardware independently of tray mode |
  - **PD-SLIDER-INPUT.mouse**: Mouse drag of each available brightness/contrast/volume slider reaches hardware after settling.
  - **PD-SLIDER-INPUT.keyboard**: Keyboard arrows on each available brightness/contrast/volume slider reach hardware after settling.
  - **PD-SLIDER-INPUT.touch**: With a touchscreen, both drag and tap-on-track on each available slider reach hardware after settling.
  - **PD-SLIDER-INPUT.wheel**: For each available slider and increment 1,2,5,10,15,20,25, both wheel directions change hardware by that step without parent scrolling; safe instrumented boundaries clamp at 0/100 and tray-wheel Off does not disable sliders.

- [ ] **Non-100 native ranges** [ID: PD-NATIVE-RANGE] [ADMIN: NO]
  On an instrumented DDC fixture advertising a maximum other than 100, test brightness,
  contrast and volume independently at 0%, 50% and 100%. The raw write/read uses that
  feature's native range while the UI and persistence remain percentages. Restore hardware;
  do not use unsafe physical brightness/volume extremes merely to cover this matrix.
  - **PD-NATIVE-RANGE.brightness**: On an instrumented DDC fixture with non-100 brightness maximum, 0/50/100 percent map to the native range; UI/storage stay percentages and original hardware is restored.
  - **PD-NATIVE-RANGE.contrast**: On an instrumented DDC fixture with non-100 contrast maximum, 0/50/100 percent map to the native range; UI/storage stay percentages and original hardware is restored.
  - **PD-NATIVE-RANGE.volume**: On an instrumented DDC fixture with non-100 volume maximum, 0/50/100 percent map to the native range; UI/storage stay percentages and original hardware is restored.

- [ ] **Discrete monitor settings and orientation** [ID: PD-DISCRETE] [ADMIN: NO]
  With advertised capabilities and a physical recovery route, select an input source,
  color preset and power state, observing each actual hardware result separately.
  On hardware that supports DDC wake, select On after standby and verify the monitor wakes.
  Test 0/90/180/270 orientation through the shipped CLI on a disposable secondary display,
  checking Windows display configuration and restoring it. Do not require commented-out
  flyout rotation buttons on builds that expose orientation through the CLI instead.
  - **PD-DISCRETE.input**: With an advertised safe input and physical recovery, select input source and independently verify the actual input, then restore it.
  - **PD-DISCRETE.color**: With advertised color presets and physical recovery, select a preset and independently verify hardware, then restore it.
  - **PD-DISCRETE.power**: With a secondary recoverable DDC-wake-capable monitor, standby changes hardware and selecting On wakes it; restore its original power state.
  - **PD-DISCRETE.orientation**: On an authorized disposable secondary display, shipped CLI orientation 0/90/180/270 matches Windows display configuration and can be restored; no absent flyout rotation-button requirement.

- [ ] **Linked brightness** [ID: PD-LINKED] [ADMIN: NO]
  With two or more brightness-capable monitors, enable linking and check the master starts
  from the linked display with the lowest Windows display number. Changing it affects
  included monitors; exclude one and check its independent slider works without following
  the master. Check individual-card expansion, linked mode and exclusions survive reopening
  and restart. Apply a per-monitor profile: linking turns off before its distinct values
  are applied. A new monitor is included unless explicitly excluded.
  - **PD-LINKED.seed**: With at least two brightness-capable monitors, linking seeds the master from the linked monitor with lowest Windows display number.
  - **PD-LINKED.master**: Master brightness changes all included monitors with independent hardware readback; individual cards remain expandable.
  - **PD-LINKED.exclusion**: An excluded monitor does not follow the master and retains its working independent slider.
  - **PD-LINKED.persist**: Linked mode and stable-ID exclusions survive reopen/restart; a newly connected monitor is included unless excluded.
  - **PD-LINKED.profile**: Applying a per-monitor profile turns linking off before applying distinct per-monitor hardware values.

- [ ] **Tray-wheel brightness** [ID: PD-TRAY-WHEEL] [ADMIN: NO]
  With a visible tray icon, compare Off, Primary display and All displays. Off leaves
  brightness and ordinary wheel delivery unchanged. Primary adjusts only the eligible
  primary monitor; All adjusts eligible visible brightness-capable monitors. Verify the
  configured increment and safe boundary clamping, exclusion of hidden/unreadable targets,
  and no flyout activation as feedback. Restore mode and all hardware values.

  | Row key | Required dimensions / fixture | Observe |
  |---|---|---|
  | TW-OFF | Off; actual icon hover plus an established downstream wheel observer | Neither brightness nor ordinary wheel delivery is changed |
  | TW-PRIMARY | Primary display; eligible primary and any non-target monitors | Only the intended primary changes; no flyout appears |
  | TW-ALL | All displays; eligible and hidden/unreadable targets | Eligible visible targets change, excluded targets do not; no flyout appears |
  | TW-STEP | Enabled mode; recorded configured increment and direction | Actual signed brightness change, not only saved configuration |
  | TW-CLAMP | Enabled mode; safe instrumented lower/upper boundary | Outward input remains at the respective boundary |
  - **PD-TRAY-WHEEL.off**: With tray mode Off, wheel over the icon leaves brightness and ordinary wheel delivery unchanged.
  - **PD-TRAY-WHEEL.primary**: Primary display mode adjusts only the eligible primary monitor without opening the flyout.
  - **PD-TRAY-WHEEL.all**: All displays mode adjusts eligible visible brightness monitors and excludes hidden/unreadable targets without opening the flyout.
  - **PD-TRAY-WHEEL.increment**: Tray wheel uses the configured increment and clamps at safe instrumented boundaries; restore mode and hardware.

### Profiles and integration

- [ ] **Profile creation, editing and deletion** [ID: PD-PROFILES] [ADMIN: NO]
  With a controllable monitor, create an owned named profile with selected fields; reopen
  it and check exact selections/values. Cancel a new/edit draft without persisting it.
  Rename an existing owned profile without changing its ID or creation time. Create two
  profiles with the same name and check distinct stable IDs. Cancel deletion, then confirm
  deletion of only the selected owned ID. Invalid empty selections/names cannot be saved.
  - **PD-PROFILES.create**: With a controllable monitor, create an owned named profile and reopen its exact selected fields/values.
  - **PD-PROFILES.cancel**: Cancel both a new-profile draft and an existing owned-profile edit without persistence changes.
  - **PD-PROFILES.rename**: Rename an owned profile while retaining its stable ID and creation time.
  - **PD-PROFILES.duplicates**: Two profiles with the same name retain distinct stable numeric IDs.
  - **PD-PROFILES.delete-cancel**: Cancel deletion and retain the exact selected owned profile.
  - **PD-PROFILES.delete**: Confirm deletion of one owned ID; unrelated profiles remain unchanged.
  - **PD-PROFILES.validation**: An invalid empty name or empty selection cannot be saved as a new profile.

- [ ] **Apply saved profiles** [ID: PD-PROFILE-APPLY] [ADMIN: NO]
  Apply an owned profile independently from Settings and from the flyout switcher.
  Verify the included monitor fields against hardware; omitted fields and unrelated
  monitors remain unchanged. Preserve per-monitor values rather than treating a profile
  as a linked master level, and restore the pre-test hardware values.
  - **PD-PROFILE-APPLY.settings**: Settings Apply for an owned profile changes its included monitor fields as verified on hardware.
  - **PD-PROFILE-APPLY.flyout**: Selecting an owned profile from the flyout changes its included monitor fields as verified on hardware.
  - **PD-PROFILE-APPLY.omitted**: Profile application preserves omitted fields and unrelated monitors, retaining distinct per-monitor values; restore pre-test hardware.

- [ ] **Preserve unavailable profile contents** [ID: PD-PROFILE-PRESERVE] [ADMIN: NO]
  Using an owned existing profile, make one referenced monitor unavailable, then rename
  and save: retain its row, fields, ID and creation time. Repeat with temporarily unavailable
  capabilities and unsupported saved color presets. Explicitly deselecting a preserved
  monitor/field removes only that selection. Capability names/values changing without a
  list-size change refresh the editor; cleared selections, restored support and selected
  color values stay consistent. Newly chosen unsupported values cannot be saved.
  - **PD-PROFILE-PRESERVE.missing**: Rename/save an owned profile with a missing monitor; retain its saved row, fields, ID and creation time.
  - **PD-PROFILE-PRESERVE.capability**: Rename/save with temporarily unavailable capabilities or unsupported saved color presets; retain original included fields.
  - **PD-PROFILE-PRESERVE.remove**: Explicitly deselect a preserved monitor or field; remove only that selection.
  - **PD-PROFILE-PRESERVE.refresh**: Same-size capability name/value updates refresh the editor; cleared selections, restored support and selected color values stay consistent; newly chosen unsupported values cannot be saved.

- [ ] **Reorder profiles** [ID: PD-PROFILE-ORDER] [ADMIN: NO]
  Create three owned profiles. Move the middle one up/down through its menu and, in an
  ordinary process, drag it to another position. Reopen and verify persisted order with
  IDs, creation times and monitor settings unchanged. The flyout, CLI list and Light Switch
  pickers use the same order. Restore original order.

  | Row key | Independently observed condition |
  |---|---|
  | PO-MENU | Middle owned row moves up and down, preserving identity/content |
  | PO-DRAG | Ordinary-process drag persists after page reopen |
  | PO-FLYOUT | Flyout picker ordered IDs match persisted array order |
  | PO-CLI | CLI profiles ordered IDs match persisted array order |
  | PO-LIGHT / PO-DARK | Each enabled Light Switch picker independently matches that order |
  - **PD-PROFILE-ORDER.menu**: Move the middle of three owned profiles up/down via menu; persisted order changes without changing IDs, creation times or monitor settings.
  - **PD-PROFILE-ORDER.drag**: In ordinary Settings, drag an owned profile to another position and verify order after reopening without changing profile identity/content.
  - **PD-PROFILE-ORDER.consumers**: Flyout, CLI profiles and Light Switch pickers use the same persisted order; restore the original ordering.

- [ ] **Reorder profiles in elevated Settings** [ID: PD-PROFILE-ORDER-ADMIN] [ADMIN: YES]
  In an authorized elevated Settings session with owned profiles present, verify dragging
  is disabled with guidance while Move up/down menu reordering remains available. Restore
  original order.

  | Row key | Independently observed condition |
  |---|---|
  | PO-ELEVATED | Authorized elevated Settings disables drag with guidance but permits menu reorder |
  - **PD-PROFILE-ORDER.elevated**: In an authorized elevated Settings session, dragging is disabled with guidance while Move up/down remains usable.

- [ ] **Custom VCP names** [ID: PD-MAPPINGS] [ADMIN: NO]
  Add, edit and delete owned input-source/color-preset name mappings; cancel drafts without
  saving. Verify the exact code/value/name persists. On matching hardware, global mappings
  rename the advertised value across applicable monitors, and monitor-specific mappings
  affect only the targeted identity. Remove the mapping and check the normal label returns;
  naming must not change the underlying VCP value.
  - **PD-MAPPINGS.crud**: Add, edit and delete owned input-source/color-preset mappings; exact code/value/name persists and deletion removes only the owned mapping.
  - **PD-MAPPINGS.cancel**: Cancel new/edit mapping drafts without saving changes.
  - **PD-MAPPINGS.global**: On matching hardware, a global mapping renames the advertised value across applicable monitors without changing its VCP value; deletion restores the normal label.
  - **PD-MAPPINGS.specific**: On matching hardware, a monitor-specific mapping affects only its target identity and leaves other monitors' labels/values unchanged.

- [ ] **Light Switch profiles** [ID: PD-LIGHT-SWITCH] [ADMIN: NO]
  With authorized theme changes and two owned monitor profiles, configure distinct light
  and dark profile IDs. Exercise successive Light Switch transitions in both directions;
  each applies the corresponding hardware values, including the second hotkey transition.
  Renaming/reordering retains the association; deleting an assigned owned profile clears
  its reference. When Power Display is disabled, show the configuration warning rather
  than implying a successful apply. Restore theme, bindings, profiles and hardware.
  - **PD-LIGHT-SWITCH.transitions**: With authorized theme changes and two owned profiles, successive light/dark transitions apply the matching hardware values, including the second hotkey transition.
  - **PD-LIGHT-SWITCH.identity**: Rename/reorder preserves stable profile associations; deleting an assigned owned profile clears its reference.
  - **PD-LIGHT-SWITCH.disabled**: When Power Display is disabled, Light Switch configuration shows its warning rather than implying successful apply; restore theme/bindings/profiles/hardware.

### Persistence, compatibility and recovery

- [ ] **Startup restoration** [ID: PD-STARTUP] [ADMIN: NO]
  On a recoverable hardware fixture, establish saved value A different from independently
  observed physical value B while the module is stopped, then compare startup restoration
  off and on. Off retains B without replaying A; on restores saved supported A. Re-establish
  the differential fixture for each condition. Equal starting values prove neither path.
  Null/unread settings
  are not treated as zero, while a genuine saved zero is retained. With a failed initial
  read and a saved value equal to the displayed placeholder, restore still sends the write.
  Make a final edit and cooperatively exit/reopen: the last change survives in valid state
  storage. Restore original startup behavior and hardware before ending the run.
  - **PD-STARTUP.off**: On recoverable hardware with saved A different from independently observed physical B before launch, startup with restoration off retains B without replaying A.
  - **PD-STARTUP.on**: On recoverable hardware with saved A different from independently observed physical B before launch, startup with restoration on restores saved supported A; re-establish the differential fixture independently.
  - **PD-STARTUP.null-zero**: With an isolated state fixture, null/unread saved values are not applied as zero, while a genuine saved zero remains valid.
  - **PD-STARTUP.placeholder**: With an instrumented failed initial read and saved value equal to its displayed placeholder, restore still sends the hardware write.
  - **PD-STARTUP.final-save**: A final edit survives cooperative exit/reopen in valid monitor-state storage; restore original startup behavior and hardware.

- [ ] **Maximum compatibility mode** [ID: PD-COMPATIBILITY] [ADMIN: NO]
  Cancel and then accept the compatibility warning; only acceptance enables the setting
  and triggers rediscovery. With an instrumented monitor whose capabilities are empty or
  unparsable, recover supported continuous controls without exposing unsupported brightness.
  On transient read failure, bounded retries can recover and successful probe readings
  initialize the UI without being replaced by failed rereads. A previously valid cached
  value for the same stable identity can support later compatibility discovery; a monitor
  that never supplied a valid value must not acquire fabricated support from another device.
  - **PD-COMPATIBILITY.warning**: Cancel compatibility warning without enabling; acceptance enables it and triggers rediscovery.
  - **PD-COMPATIBILITY.probe**: On an instrumented empty/unparsable-capabilities monitor, compatibility mode recovers supported continuous controls without exposing unsupported brightness.
  - **PD-COMPATIBILITY.transient**: On an instrumented transient failure, bounded retries recover and successful probe readings initialize UI rather than being replaced by failed rereads.
  - **PD-COMPATIBILITY.cache**: A valid cached VCP reading supports later compatibility discovery for the same stable identity; never-successful or different-device data cannot fabricate support.

- [ ] **Retain preferences and migrate identities** [ID: PD-MIGRATION] [ADMIN: NO]
  In an isolated upgrade fixture, migrate legacy monitor IDs only to the exact matching
  EDID/display-number identity; ambiguous/unmatched entries must not attach to another
  monitor. Cover Settings, profiles and monitor-state sidecars. Upgrade name-addressed
  profiles/Light Switch references to stable numeric IDs without losing valid associations.
  Under an instrumented clock/discovery fixture, temporarily absent recent monitor entries
  retain preferences; stale entries expire under the retention rule and hidden entries remain.
  - **PD-MIGRATION.monitor-ids**: In an isolated upgrade fixture, Settings/profiles/state legacy monitor IDs migrate only on exact EDID/display-number matches; ambiguous/unmatched entries do not attach to another monitor.
  - **PD-MIGRATION.profile-ids**: In an isolated upgrade fixture, name-addressed profiles and Light Switch references migrate to stable numeric IDs without losing valid associations.
  - **PD-MIGRATION.retention**: With an instrumented clock/discovery fixture, absent recent entries retain preferences, stale entries expire under the retention rule, and hidden entries remain.

- [ ] **Crash protection and cooperative exit** [ID: PD-RECOVERY] [ADMIN: NO]
  In a disposable, explicitly authorized fault fixture, an orphan capability-discovery
  marker causes auto-disable and a locked Settings warning before new DDC queries. Ignore
  clears the warning but does not silently re-enable the module. With an instrumented
  blacklisted identity, discovery must skip it before capability access; do not attach
  known-bad hardware merely for this check. Separately use normal tray Exit: process,
  tray icon and CLI service are released, and a cooperative exit during discovery must
  not leave a false crash marker on the next launch.
  - **PD-RECOVERY.orphan**: In an explicitly authorized disposable fault fixture, an orphan discovery marker auto-disables before DDC access and locks Settings; Ignore clears the warning without silently enabling.
  - **PD-RECOVERY.blacklist**: An instrumented blacklisted monitor identity is excluded before capability access; do not attach known-bad hardware to provoke a crash.
  - **PD-RECOVERY.tray-exit**: Normal tray Exit releases the exact owned module process, tray icon and CLI service.
  - **PD-RECOVERY.cooperative**: With a controlled discovery-in-progress fixture, cooperative exit leaves no false crash marker and next launch does not auto-disable.

### Command line

- [ ] **CLI discovery and read-out** [ID: PD-CLI-READ] [ADMIN: NO]
  Use the installed CLI's help/version and list/get/capabilities/profiles commands.
  Check list identities/transports against actual discovery, get's supported/unread
  distinctions, capability values against the advertised device, and profile IDs/order
  against saved owned profiles. Exercise selectors by display number and stable ID;
  when both are supplied the stable ID takes precedence without falling back from an
  unknown ID to a valid number. One real monitor suffices for the selector matrix below.
  The installed native shim forwards arguments and the exit code to the same CLI.

  Use `get` with its actual `--monitor-number` / `--monitor-id` options. N and I refer to
  one current monitor; X is a valid positive but undiscovered number, and J an absent
  nonempty ID. Retain the identity mapping privately; no hardware write is needed.

  | Row key | Selectors | Observe |
  |---|---|---|
  | CR-N | N only | The expected monitor |
  | CR-I | I only | The same monitor |
  | CR-ID-WINS | I and X | Success for I, despite X being absent |
  | CR-NO-FALLBACK | J and N | Unknown-ID rejection; no fallback to N |
  - **PD-CLI-READ.help**: Installed CLI help/version reports usable command syntax and its actual version.
  - **PD-CLI-READ.list**: CLI list returns identities/transports matching actual discovery, including an empty result when no controllable monitor exists.
  - **PD-CLI-READ.get**: With real monitors, CLI get retains supported/unread distinctions rather than presenting a placeholder as a read.
  - **PD-CLI-READ.capabilities**: With a capable monitor, CLI capabilities reports its advertised values.
  - **PD-CLI-READ.profiles**: CLI profiles returns saved owned profile IDs and display order.
  - **PD-CLI-READ.selectors**: With at least one real monitor, number and stable-ID selectors resolve correctly; a valid ID wins over an undiscovered positive number, and an unknown ID with a valid number is rejected without number fallback (CR-N/CR-I/CR-ID-WINS/CR-NO-FALLBACK).
  - **PD-CLI-READ.shim**: The installed native shim forwards arguments and the resulting CLI exit code.

- [ ] **CLI hardware and profile actions** [ID: PD-CLI-WRITE] [ADMIN: NO]
  On recoverable hardware, set each supported continuous/discrete setting and orientation,
  observing the actual target rather than trusting stdout. Exercise up/down with an
  explicit step and the configured wheel increment, including zero-step no-op and clamping.
  Select multiple monitor numbers with duplicates and verify each target once; retain
  per-target successes/failures. Apply an owned profile by numeric ID. Standby/off requires
  `--confirm-power-off`; omitting it must not change power state. Test this rejection
  with a valid target and advertised blanking value: unsupported-feature or invalid-value
  rejection is not the confirmation guard. Even this negative case needs physical recovery
  if a product defect allows the write. Keep authorized confirmed standby/off actions in
  the positive set matrix, with independent hardware observation and recovery.
  - **PD-CLI-WRITE.set**: On recoverable hardware, CLI set reaches each supported continuous/discrete setting and orientation, independently observed on the intended target; authorized confirmed standby/off actions require --confirm-power-off and the physical recovery plan.
  - **PD-CLI-WRITE.adjust**: CLI up/down uses explicit step or configured wheel increment, including zero-step no-op and clamping; observe actual hardware.
  - **PD-CLI-WRITE.batch**: With multiple recoverable monitors, duplicate monitor-number selectors apply each target once and preserve per-target success/failure reporting.
  - **PD-CLI-WRITE.profile**: CLI apply-profile uses the owned stable numeric ID and applies its hardware settings.
  - **PD-CLI-WRITE.power-guard**: With a valid power-capable target, advertised standby/off value and physical recovery plan, omission of --confirm-power-off reaches the confirmation guard and is rejected without hardware change; unsupported-feature/invalid-value rejection is not guard evidence.

- [ ] **CLI errors** [ID: PD-CLI-ERRORS] [ADMIN: NO]
  Check the matrix below with safe invalid inputs and appropriate observer/IPC fixtures.
  A rejected request must not change hardware; keep timeout/hardware/internal failures
  conditional rather than causing real faults. With the provider absent, a command reports
  unavailability instead of starting it or claiming success.

  | Condition | Exit code |
  |---|---:|
  | Unknown monitor | 1 |
  | Continuous value outside 0..100 | 2 |
  | Discrete value not advertised | 3 |
  | Unsupported feature | 4 |
  | Controlled hardware failure | 5 |
  | Missing required monitor selector | 6 |
  | Parse error, negative step, malformed number list or multiple setting options | 7 |
  | Controlled request timeout | 8 |
  | Controlled internal error | 9 |
  | Provider unavailable | 10 |
  - **PD-CLI-ERRORS.monitor**: An unknown monitor request yields exit 1 without hardware writes.
  - **PD-CLI-ERRORS.range**: A continuous value outside 0..100 yields exit 2 without hardware writes.
  - **PD-CLI-ERRORS.discrete**: On an appropriate capability fixture, a discrete value not advertised yields exit 3 without hardware writes.
  - **PD-CLI-ERRORS.unsupported**: On an appropriate monitor fixture, an unsupported feature yields exit 4 without hardware writes.
  - **PD-CLI-ERRORS.selector**: A request requiring a monitor selector but missing it yields exit 6 without hardware writes.
  - **PD-CLI-ERRORS.arguments**: Parse errors, negative step, malformed monitor-number lists and multiple setting options yield exit 7 without hardware writes; observe every matrix input.
  - **PD-CLI-ERRORS.hardware**: On a controlled hardware fixture only, hardware failure yields exit 5 rather than fabricated success.
  - **PD-CLI-ERRORS.timeout**: On a controlled IPC fixture only, request timeout yields exit 8 rather than fabricated success.
  - **PD-CLI-ERRORS.internal**: On a controlled IPC fixture only, internal error yields exit 9 rather than fabricated success.
  - **PD-CLI-ERRORS.unavailable**: With the provider absent, a CLI request reports ProviderUnavailable and exit 10 without starting the provider.

- [ ] **CLI JSON Lines** [ID: PD-CLI-JSON] [ADMIN: NO]
  Compare default text output with `--json` on read commands and an authorized mutation.
  Each structured result is compact JSON Lines on stdout; structured parse/IPC errors go
  to stderr with the matching exit code, not mixed human text. Verify `--json` works as
  a global presence flag before/after a subcommand without swallowing its argument.
  Help/version retain their documented human-readable behavior.

  | Row key | Input / prerequisite | Observe |
  |---|---|---|
  | J-READ-POS | `--json list` and `list --json`, with provider ready | Structured stdout in both positions |
  | J-ARG-POS | `--json apply-profile ID`, `apply-profile --json ID`, `apply-profile ID --json`; owned ID and authorized hardware fixture | The same numeric argument is retained; structured result and actual hardware effect |
  | J-MISSING | `--json set --brightness` and `set --brightness --json` | Both reject missing value with exit 7 and JSON Lines stderr, not human error text |
  | J-INVALID | `--json up --brightness --step -1` and `up --brightness --step -1 --json` | Parse rejection stays structured, with exit 7 and no hardware change |
  | J-HELP | `--json --help` and `--json --version` | Documented human-readable help/version |

  Keep J-MISSING/J-INVALID as parse-error observations and J-READ-POS/J-ARG-POS/J-HELP
  as flag-position observations. A shared underlying defect is not an additional
  independent failure of an unexecuted combination.
  - **PD-CLI-JSON.read**: Default read output remains text; --json read results are compact JSON Lines on stdout.
  - **PD-CLI-JSON.write**: For an authorized hardware mutation, --json result is compact JSON Lines on stdout with independently confirmed hardware behavior.
  - **PD-CLI-JSON.parse-error**: Missing-value and invalid-step parse errors in J-MISSING/J-INVALID are JSON Lines on stderr with matching exit 7 and no mixed human stdout, with --json in both declared positions.
  - **PD-CLI-JSON.ipc-error**: Structured IPC errors are JSON Lines on stderr with matching exit codes and no mixed human stdout.
  - **PD-CLI-JSON.position**: Global --json before/after a subcommand and before/after its owned profile ID does not consume that argument (J-READ-POS/J-ARG-POS); help/version keep documented human-readable behavior (J-HELP).
### Policy and appearance

- [ ] **Group Policy** [ID: PD-POLICY] [ADMIN: YES]
  In an authorized isolated policy fixture, force disabled and check Settings cannot
  enable the module and direct GUI activation cannot bypass policy. Force enabled and
  check the policy-controlled Settings state; return to Not configured and recover normal
  user control. Restore exact policy value existence/kind and original runtime state.
  - **PD-POLICY.disabled**: In an authorized policy fixture, forced-disabled prevents Settings enable and direct GUI activation.
  - **PD-POLICY.enabled**: In an authorized policy fixture, forced-enabled produces policy-controlled Settings state.
  - **PD-POLICY.unconfigured**: Returning to Not configured restores normal user control; restore exact original policy existence/kind and runtime state.

- [ ] **Appearance and localization** [ID: PD-APPEARANCE] [ADMIN: NO]
  With authorized theme/language changes, inspect light/dark flyout, Settings and dialogs
  for readable controls and unclipped content. In another installed locale, user-facing
  labels and Built-in Display are localized while the Power Display product name and CLI
  command/option literals remain intact. Check OOBE identity and shortcut presentation
  against current Settings. Record PowerToys theme, Windows app/system themes and each
  actual surface separately; changing only PowerToys theme does not establish flyout or
  dialog coverage. Restore the original theme/language and visible UI.
  - **PD-APPEARANCE.theme**: With authorized theme changes, light/dark flyout, Settings and dialogs remain readable and unclipped.
  - **PD-APPEARANCE.locale**: In another installed locale, UI/Built-in Display labels localize while Power Display and CLI syntax literals remain intact; restore original language/theme.
  - **PD-APPEARANCE.oobe**: OOBE presents the correct module identity and current configured shortcut; restore original visible UI.

- [ ] **VCP capability details** [ID: PD-CAPABILITIES] [ADMIN: NO]
  With a monitor advertising VCP capabilities, open its Settings details and compare code
  names/values with the independently captured capability string. Copy the VCP list and
  verify the selected monitor's text privately, then complete the [clipboard policy](../guides/clipboard-guard.md)
  during cleanup. This is not the separately introduced diagnostics-copy feature.
  - **PD-CAPABILITIES.details**: For an advertised VCP-capable monitor, Settings details match independently captured capability code names/values.
  - **PD-CAPABILITIES.copy**: The copied VCP list matches the selected monitor's independently observed capabilities.

- [ ] **Settings navigation while active** [ID: PD-SETTINGS-LIVE] [ADMIN: NO]
  Open the Power Display page while its module is running, navigate away and return,
  then change an owned non-hardware option. The current controls and persistence remain
  usable without duplicate saves caused by runtime monitor notifications. Verify the
  flyout receives the option change and restore it; report process/resource leak claims
  only with suitable instrumentation, not a single successful navigation.
  - **PD-SETTINGS-LIVE.option**: Navigate away/return while the module runs, change an owned non-hardware option and observe usable controls, persistence and flyout update; restore it without duplicate runtime-notification saves.
