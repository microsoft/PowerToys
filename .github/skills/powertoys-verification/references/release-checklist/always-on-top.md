# Always On Top - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session or elevated owned target.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Use identity-tracked, disposable top-level windows with an opaque synthetic backdrop.
  Never pin, exclude, change opacity on, or close a pre-existing user window.
- Preserve module settings, original enablement, borrowed Settings navigation/placement,
  foreground and pointer. Restore through the UI, verify persistence and runtime state,
  and unpin owned windows before closing them. Do not replace installed binaries or seed
  product settings to reach a test state.
- Match actual Runner/module/fixture integrity before shortcut input. Border pixels and
  topmost/opacity properties are different observations; a settings readback proves neither.
- See [shared fixture ownership](../guides/owned-fixtures.md),
  [session restoration](../guides/session-safety.md) and
  [shortcut recording](../guides/shortcut-recorder.md) for the operating contracts.
  Sound, Game Mode and session-end cases retain their
  stated prerequisites; unavailable conditions do not cancel ordinary coverage.

## Always On Top (16 items)

### Activation and window lifetime

- [ ] **Pin, unpin and highlight** [ID: AOT-PIN] [ADMIN: NO]
  Focus an ordinary owned window and use the configured pin shortcut. Verify its
  topmost state and visible highlight independently; focus an overlapping ordinary
  owned window and confirm the pinned window remains above it. Repeat the shortcut,
  verifying that topmost and highlight are removed and normal overlap resumes.
  - **AOT-PIN.topmost**: The configured shortcut pins the ordinary fixture, with actual WS_EX_TOPMOST and visible precedence over an overlapping owned ordinary window.
  - **AOT-PIN.border-on**: The pin action displays a composed border around the fixture when highlighting is enabled.
  - **AOT-PIN.unpin**: Repeating the configured shortcut removes topmost and restores ordinary overlapping-window precedence.
  - **AOT-PIN.border-off**: Unpin removes the fixture's border.

- [ ] **Minimize, restore and maximize** [ID: AOT-WINDOW-STATE] [ADMIN: NO]
  Pin the owned window with highlighting enabled. Minimize it: no border remains
  floating onscreen. Restore it: pinning and the surrounding border return. Maximize
  it and verify the border follows the visible frame rather than its former rectangle.
  Restore normal placement before releasing the fixture.
  - **AOT-WINDOW-STATE.minimize**: Minimizing the pinned fixture leaves no floating border.
  - **AOT-WINDOW-STATE.restore**: Restoring the minimized fixture retains pinning and restores its surrounding border.
  - **AOT-WINDOW-STATE.maximize**: Maximizing the pinned fixture moves the border to its visible frame, not the old bounds; restore normal placement afterward.

- [ ] **Virtual desktop isolation** [ID: AOT-VIRTUAL-DESKTOP] [ADMIN: NO]
  With an identity-checked original desktop and a safely owned temporary desktop,
  pin the fixture and switch away. Its border must not appear on the other desktop.
  Return to the original desktop and verify the fixture is still pinned with its
  surrounding border. Remove only the desktop created by this case.
  - **AOT-VIRTUAL-DESKTOP.away**: After switching to an identity-checked, safely owned temporary desktop, the original fixture's border is absent there.
  - **AOT-VIRTUAL-DESKTOP.return**: Returning to the original desktop shows the still-pinned fixture and its surrounding border; remove only the owned temporary desktop.

- [ ] **Enablement and Settings controls** [ID: AOT-ENABLE] [ADMIN: NO]
  With no user-owned pinned windows affected, disable Always On Top through Settings.
  Verify the module stops and its dependent activation/appearance controls are disabled.
  Re-enable it, verify controls and module readiness return, and perform an ordinary
  pin/unpin. Navigating away and back must retain configured values and enablement.
  - **AOT-ENABLE.disabled**: With no affected user pins, UI disable stops the module and disables dependent activation and appearance controls.
  - **AOT-ENABLE.enabled**: UI re-enable restores controls and module readiness; an ordinary pin/unpin works.
  - **AOT-ENABLE.retained**: Navigation away and back retains configured values and enablement.

- [ ] **Pin shortcut editing** [ID: AOT-PIN-SHORTCUT] [ADMIN: NO]
  Record a collision-checked temporary shortcut in the pin shortcut editor. Save and
  verify its complete persisted binding, actual activation, and that the former binding
  no longer pins the fixture. Cancel a different draft and verify the saved binding
  remains unchanged. Restore the original binding and demonstrate pin/unpin with it.
  The editor must show its shortcut and Save/Cancel controls without clipping.
  - **AOT-PIN-SHORTCUT.save**: Save a collision-checked temporary pin binding; its key and all modifiers persist and the editor's shortcut/Save/Cancel controls are not clipped.
  - **AOT-PIN-SHORTCUT.new**: The saved temporary pin shortcut actually pins and unpins the owned fixture.
  - **AOT-PIN-SHORTCUT.old**: The former binding no longer pins the fixture while the temporary binding is saved.
  - **AOT-PIN-SHORTCUT.cancel**: Canceling a different draft preserves the saved binding.
  - **AOT-PIN-SHORTCUT.restore**: Restoring the original binding restores actual pin/unpin with that binding.

### Border appearance

- [ ] **Live border customization** [ID: AOT-BORDER] [ADMIN: NO]
  Keep the same ordinary fixture pinned throughout the live settings changes, without
  restarting the module. Turn highlighting off and on: the border disappears/returns
  while the fixture stays topmost. Select custom color, change it from `#00CC66` to
  `#FF00FF`, and change thickness from 4 to 18; independently observe the saved values
  and changed composed border pixels/geometry. Compare custom color with Windows
  accent mode using the current accent as the independent reference.
  At 100% frame opacity the straight border interior is solid, not mottled or
  translucent; at 50% it blends with the known backdrop without filling the target's
  interior. On Windows 11 compare rounded corners on/off, retaining the surrounding
  frame and transparent interior. Assess available monitor/DPI conditions individually.
  - **AOT-BORDER.toggle-off**: Disabling highlighting removes the border without unpinning the fixture or restarting the module.
  - **AOT-BORDER.toggle-on**: Re-enabling highlighting restores the border on the same still-pinned fixture.
  - **AOT-BORDER.color**: Changing custom color from #00CC66 to #FF00FF updates saved values and composed pixels live on the pinned fixture.
  - **AOT-BORDER.thickness**: Changing thickness from 4 to 18 updates saved values and observed physical border geometry live; record the available monitor/DPI conditions.
  - **AOT-BORDER.accent**: Switching from custom to Windows accent mode produces the independently read current accent color.
  - **AOT-BORDER.solid**: At frame opacity 100%, straight border interior is solid without mottling or translucent fill; the target interior remains unobscured.
  - **AOT-BORDER.opacity**: At frame opacity 50%, the border blends with a known opaque backdrop and does not fill the target interior.
  - **AOT-BORDER.corners**: On Windows 11, rounded-corners on and off produce their respective surrounding contour while retaining transparent interior.

- [ ] **Preserve configured border thickness** [ID: AOT-DEFAULTS] [ADMIN: NO]
  Retain an existing non-default thickness through ordinary module disable/enable
  and Settings reopen/navigation; the configured value must not be reset.
  - **AOT-DEFAULTS.existing**: An existing non-default thickness survives ordinary module disable/enable and Settings reopen or navigation without being reset.

### Exclusions, sound and Game Mode

- [ ] **Excluded applications** [ID: AOT-EXCLUDE] [ADMIN: NO]
  Add only the collision-checked fixture executable to the existing exclusion list.
  Attempt pinning: the fixture must stay unpinned without a border. Remove that entry
  and pin it, then add the entry while it is pinned: topmost and border must be removed
  without another shortcut or module restart. Restore the exact original list.
  - **AOT-EXCLUDE.block**: Adding only the collision-checked fixture executable to the existing exclusions prevents its pin and border.
  - **AOT-EXCLUDE.unpin**: After removing the test exclusion and pinning, adding it again immediately removes topmost and border without another shortcut or restart; restore the original list.

- [ ] **Sound follows the setting and result** [ID: AOT-SOUND] [ADMIN: NO]
  With a usable audio endpoint and a process-attributed audio observer or human listener,
  enable sound and verify feedback for successful pin and successful unpin separately.
  Disable sound and repeat both actions, verifying no feedback.
  A sound-file open or a log statement alone is not proof of audible output.
  - **AOT-SOUND.pin-on**: With sound enabled and a usable process-attributed audio observer or human listener, successful pin produces feedback; a sound-file open alone is insufficient.
  - **AOT-SOUND.unpin-on**: With sound enabled and a usable audio observer/listener, successful unpin produces feedback.
  - **AOT-SOUND.pin-off**: With sound disabled and a usable audio observer/listener, successful pin produces no feedback.
  - **AOT-SOUND.unpin-off**: With sound disabled and a usable audio observer/listener, successful unpin produces no feedback.

- [ ] **No success sound on failed elevated-target pin** [ID: AOT-SOUND-FAILED] [ADMIN: YES]
  With an explicitly authorized elevated owned target, a non-elevated module, enabled
  sound and a usable process-attributed audio observer or human listener, establish
  that the requested state change failed and verify there is no success sound.
  - **AOT-SOUND.failed**: Given an explicitly authorized elevated owned target, a non-elevated module, enabled sound and a usable observer, an independently established failed state change produces no success sound.

- [ ] **Game Mode blocking** [ID: AOT-GAME] [ADMIN: NO]
  Use an owned exclusive Direct3D fullscreen fixture and independently confirm Windows
  reports `QUNS_RUNNING_D3D_FULL_SCREEN`; enabling Windows' Game Mode preference alone
  is not this prerequisite. With blocking enabled, the shortcut must not mark the
  fixture pinned. With blocking disabled under the same detected condition, it must
  pin. Exit fullscreen and verify normal pin/unpin with blocking enabled.
  Restore fullscreen/device state and the original setting even when a condition fails.
  - **AOT-GAME.blocked**: With an owned exclusive D3D fullscreen fixture independently reporting QUNS_RUNNING_D3D_FULL_SCREEN, enabled Game Mode blocking prevents a pin marker.
  - **AOT-GAME.allowed**: Under the same independently detected fullscreen condition, disabling Game Mode blocking permits pinning.
  - **AOT-GAME.normal**: After leaving fullscreen, normal pin/unpin works with Game Mode blocking enabled; restore device/window and original setting.

### Window opacity and shortcut independence

- [ ] **Pinned-window opacity** [ID: AOT-OPACITY] [ADMIN: NO]
  On a layered-alpha-compatible owned window, pin and decrease opacity, then increase
  it with the configured shortcuts. Check actual alpha and visible composition, not
  just shortcut delivery. Unpin and verify the original non-layered state returns.
  Repeat restoration on a fixture that was already layered with a known non-default
  alpha before pinning; preserve its original alpha/flags rather than forcing opacity.
  On an unpinned key-observing fixture, both opacity shortcuts must leave opacity
  unchanged and pass their keys to the application. Special renderer incompatibility
  is conditional, not a failure of the supported ordinary-window path.
  - **AOT-OPACITY.decrease**: The configured decrease shortcut reduces actual alpha and visible opacity of a pinned layered-alpha-compatible fixture.
  - **AOT-OPACITY.increase**: Away from maximum opacity, the configured increase shortcut raises actual alpha and visible opacity of the pinned compatible fixture.
  - **AOT-OPACITY.restore-plain**: Unpinning the originally non-layered fixture restores its original non-layered state after opacity edits.
  - **AOT-OPACITY.restore-layered**: On a fixture originally layered with known non-default alpha, unpin restores the original alpha and layered flags rather than forcing opaque.
  - **AOT-OPACITY.pass-through**: On an unpinned key-observing fixture, both increase and decrease shortcuts leave alpha unchanged and deliver their keys to the application.

- [ ] **Independent opacity shortcuts** [ID: AOT-OPACITY-SHORTCUTS] [ADMIN: NO]
  Give increase and decrease distinct collision-checked shortcuts with modifiers
  different from the pin binding. For each, Save, verify the complete stored binding,
  drive its effect on a pinned compatible fixture and confirm its former binding no
  longer changes alpha. Editing either must not change the other or the pin binding.
  Cancel a draft and verify all saved bindings remain. Restore all three originals
  and observe increase/decrease again. Keep increases away from maximum opacity so
  an unchanged alpha is not mistaken for a failed shortcut.
  - **AOT-OPACITY-SHORTCUTS.increase-save**: Save a distinct collision-checked increase binding with modifiers different from pin; all key/modifier fields persist without changing decrease or pin.
  - **AOT-OPACITY-SHORTCUTS.increase-drive**: Below maximum alpha, the new increase binding changes opacity and the former binding no longer does so.
  - **AOT-OPACITY-SHORTCUTS.decrease-save**: Save a distinct collision-checked decrease binding with modifiers different from pin; all key/modifier fields persist without changing increase or pin.
  - **AOT-OPACITY-SHORTCUTS.decrease-drive**: The new decrease binding changes opacity and the former binding no longer does so.
  - **AOT-OPACITY-SHORTCUTS.cancel**: Canceling an opacity-shortcut draft preserves all three saved bindings.
  - **AOT-OPACITY-SHORTCUTS.restore**: Restore all three original bindings and observe both increase and decrease again on a pinned compatible fixture.

### Window menu and external entry points

- [ ] **Window system menu** [ID: AOT-SYSTEM-MENU] [ADMIN: NO]
  On an owned classic top-level window, turn the system-menu option off and verify
  Always On Top is absent; turn it on and open the real title-bar system menu.
  Verify exactly one command appears, including after reopening the menu.
  Invoke it to pin and unpin, checking actual state and the menu checkmark each time.
  With a separate owned fixture whose existing command uses the same command ID,
  verify its original caption/action is preserved and no replacement Always On Top
  command is injected. Restore the option before closing the fixtures.
  - **AOT-SYSTEM-MENU.off**: With the option off, the owned classic window's actual system menu has no Always On Top command.
  - **AOT-SYSTEM-MENU.on**: Enabling the option adds exactly one Always On Top command to the owned window's real title-bar system menu.
  - **AOT-SYSTEM-MENU.reopen**: Reopening that system menu retains exactly one command, without duplication.
  - **AOT-SYSTEM-MENU.pin**: Invoking the menu command pins the actual fixture and the reopened menu shows it checked.
  - **AOT-SYSTEM-MENU.unpin**: Invoking again unpins the fixture and the reopened menu shows it unchecked.
  - **AOT-SYSTEM-MENU.collision**: An owned fixture's pre-existing command with the colliding ID retains its original caption and action, without a replacement Always On Top item; restore the option.

- [ ] **Read-only Settings refresh** [ID: AOT-REFRESH] [ADMIN: NO]
  With an explicitly recorded non-default Always On Top enabled state, use Check for
  updates without downloading/installing an update. Verify the module's enabled
  value and runtime state remain unchanged through the check. Restore navigation;
  do not change update-channel or automatic-update settings to manufacture this case.
  - **AOT-REFRESH.preserved**: Check for updates without install/download preserves recorded non-default Always On Top enablement and runtime state; no channel or automatic-update changes.

### Conditional release integration

- [ ] **Windows session ending** [ID: AOT-SESSION-END] [ADMIN: NO]
  In a separately authorized disposable Windows session, cancel a session-end attempt
  and verify Always On Top remains usable. In a distinct confirmed logoff/shutdown,
  verify its message loop exits without a quiesce hang. Preserve the two conditions
  separately. Ordinary module disable is not a substitute; do not log off this shared
  desktop or inject shutdown messages into its borrowed processes.
  - **AOT-SESSION-END.cancel**: In a separately authorized disposable Windows session, a canceled session-end attempt leaves Always On Top usable.
  - **AOT-SESSION-END.confirm**: In a separately authorized disposable session, confirmed logoff/shutdown exits the module message loop without a quiesce hang; ordinary disable is not equivalent.
