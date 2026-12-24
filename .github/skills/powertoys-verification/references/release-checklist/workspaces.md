# Workspaces — PowerToys release checklist

## Legend

Each item is annotated with an admin-requirement tag:

**Admin requirement**:
- `[ADMIN: NO]` - runnable from a standard (non-elevated) shell
- `[ADMIN: YES]` - requires an elevated session (clean install, elevated PowerToys, or UAC-approved launch)
- `[ID: ...]` - stable scenario identifier; every frozen child remains required.

## Fixtures & conventions

- **Standard apps**: open one isolated unpackaged app (prefer `notepad.exe` with a unique temp
  file) and one packaged app (Calculator, Windows Terminal, or Settings). Avoid the user's existing
  VS Code and browser profiles, ODBC dialogs, and Control Panel pages: they reuse shared processes
  or create detached windows that can remain after the case.
- **Elevation fixture**: open a separate app with **Run as administrator**. Use an admin-capable
  Win32 app whose executable path is stable.
- **State fixture**: place the apps at visibly different coordinates; minimize one app and leave
  another restored. For position assertions, record each window rectangle before capture.
- **Multi-monitor fixtures**: the two-monitor items require two displays. The mixed-DPI item requires
  different scale factors (for example, 100% and 150%).
- **PWA fixture**: install an Edge or Chrome PWA in a non-default browser profile and record the
  profile and app identity.
- **State hygiene**: back up the Workspaces data and module settings before the run. For every case,
  record each exact fixture PID/HWND as it is launched, then close only those tracked fixtures in
  a `finally` block. Remove that case's temp files, shortcuts, and disposable workspace before
  moving on. Restore the activation shortcut and module state at final wrap-up.

- See the [module profile](../modules/workspaces.md) for operating guidance.

### Lower-layer witnesses

Run the existing Workspaces editor, launcher UI, native library and C# library test projects
before the desktop checklist. The profile's coverage table names their exact tests and runner
commands. The following stable assertion IDs move out of the manual inventory; their data
claims are covered by `WorkspaceEditorStorageTests.SaveOrBackThenReopenUsesOnlyCommittedDraftProperties`
in `WorkspacesEditor.UnitTests`, using real disposable files and a fresh view model:

| Migrated assertion ID | Required lower-layer proof | Retained desktop boundary |
|---|---|---|
| `WS19.reopen` | Save/reload preserves minimized and maximized flags together; Back preserves both original states. | `WS19.minimized`, `WS19.maximized`: actual field visibility and rendered preview. |
| `WS21.arguments-saved` | Quoted arguments survive Save/reload; Back leaves original bytes unchanged. | `WS21.arguments-applied`: the real process receives the arguments and opens the target. |
| `WS22.reopen` | Non-zero Left/Top/Width/Height (including negative Top) survive Save/reload for Custom, Maximized and Minimized. | `WS22.preview`, `WS22.launch-rectangle`: rendered preview and measured HWND bounds. |
| `WS23.save` | Rename and app-property changes commit together; history, parent links and the other workspace are preserved; Back does not write. | `WS07.saved-card`: Save returns to the list; `WS23.rename-shortcut` under WS26: renamed card/shortcut and obsolete-name removal. |

These are test obligations, not a record of execution. A passing model/file test is not a
desktop PASS. Keep every remaining live assertion enabled when the desktop is unavailable.
Use two connected smoke workflows without treating them as full release sign-off:
**capture/save/relaunch** (WS07 → WS22 → WS29 using the same owned capture) and
**existing-window reuse** (WS28). The other scenarios below remain required for their distinct
entry, UI, Shell, package, elevation and display boundaries; they are not unexecuted
“on-demand coverage.”

## Workspaces (33 items)

### Settings and entry points

- [ ] **Settings entry** [ID: WS01] [ADMIN: NO]
  Enable Workspaces, open Settings → Workspaces, click **Launch editor**, and confirm exactly one window titled **Workspaces Editor** opens and shows the workspace list.
  - **WS01.settings-entry**: Enable Workspaces and use Settings Launch editor: exactly one Workspaces Editor opens with the workspace list.

- [ ] **Quick Access entry** [ID: WS02] [ADMIN: NO]
  Open PowerToys Quick Access, select **Workspaces**, and confirm the same **Workspaces Editor** window opens.
  - **WS02.quick-access**: The real Quick Access Workspaces entry opens the same Workspaces Editor window.

- [ ] **Default shortcut** [ID: WS03] [ADMIN: NO]
  With the default activation shortcut shown in Settings, close the editor, press that exact chord, and confirm **Workspaces Editor** opens.
  - **WS03.default-binding**: With the editor closed, the exact default chord displayed in Settings opens Workspaces Editor.

- [ ] **Change the activation shortcut** [ID: WS04] [ADMIN: NO]
  Change the activation shortcut to an unused chord, save it, and confirm the new chord opens the editor while the previous chord no longer does. Restore the original chord afterward.
  - **WS04.new-binding**: Save an unused activation chord and confirm the new physical chord opens the editor.
  - **WS04.old-binding**: The previous physical chord no longer opens the editor; restore the original afterward.

- [ ] **Disabled and re-enabled entry points** [ID: WS05] [ADMIN: NO]
  Disable Workspaces and confirm **Launch editor** is disabled, the activation shortcut does not open the editor, and Quick Access has no usable Workspaces launch action. Re-enable Workspaces and confirm Settings, Quick Access, and the configured shortcut work again without restarting Windows.
  - **WS05.disabled-settings**: Disable Workspaces and confirm Settings Launch editor is disabled.
  - **WS05.disabled-chord**: The activation chord does not open the disabled editor.
  - **WS05.disabled-quick-access**: Quick Access has no usable disabled-module launch action.
  - **WS05.reenabled**: Re-enable and verify Settings, Quick Access and the configured chord work without restarting Windows.

### Snapshot and capture

- [ ] **Snapshot capture and save** [ID: WS07] [ADMIN: NO]
  Prepare two restored apps at recorded non-zero rectangles, one packaged app maximized, and one minimized app. Click **Create Workspace**, open one restored fixture only after Snapshot Creator is waiting, then click **Capture**. Confirm every app present at Capture time appears once; the late app is included; restored apps expose matching **Left**, **Top**, **Width**, and **Height** values; minimized/maximized states and the preview are correct. Save with a unique name and confirm one card appears with that name, the correct app count, and all app icons/previews.
  - **WS07.capture-time**: Capture includes every prepared app once, including the restored fixture opened after Snapshot Creator started waiting.
  - **WS07.geometry**: Both restored apps expose matching recorded non-zero Left, Top, Width and Height.
  - **WS07.states**: The packaged maximized app, minimized app and preview reflect their captured states.
  - **WS07.saved-card**: Save a unique name: exactly one matching card appears with the correct app count and all icons/previews.

  Retain this same saved workspace for WS22 and WS29. Before launching, exclude every
  non-fixture entry through the editor, using independently tracked owned PID/HWND/title
  identities; do not identify an instance by executable path alone. Close only the tracked
  fixtures, then relaunch the saved capture and measure the resulting windows. Stored
  rectangles alone do not prove placement.

- [ ] **Elevated application capture** [ID: WS08] [ADMIN: YES]
  With an elevated fixture app open, capture once with PowerToys non-elevated and once with PowerToys elevated. Confirm the elevated app is omitted from the non-elevated capture, but appears in the elevated capture with **Launch as administrator** checked.
  - **WS08.nonelevated-capture**: Non-elevated PowerToys capture omits the elevated fixture.
  - **WS08.elevated-capture**: Elevated PowerToys capture includes that fixture with Launch as administrator checked.

- [ ] **Cancel capture** [ID: WS09] [ADMIN: NO]
  Record the workspace count, click **Create Workspace**, then **Cancel** in Snapshot Creator. Confirm the editor returns to the list and the count and persisted Workspaces data are unchanged.
  - **WS09.cancel-capture**: Cancel Snapshot Creator returns to the list without changing the recorded workspace count or persisted data.

### Workspace list

- [ ] **Workspace search** [ID: WS11] [ADMIN: NO]
  Create two workspaces with distinct names and app sets. In the title-bar **Search workspaces** box, type a substring of one workspace name and then an application name contained in only one workspace; for each query confirm the suggestions list shows only the matching workspace (and selecting/submitting opens it for editing), then clear Search and confirm the suggestions list dismisses with the full workspace list available.
  - **WS11.name-search**: Typing a unique workspace-name substring into the title-bar Search workspaces box shows only the matching workspace in the suggestions list (and submitting opens it for editing).
  - **WS11.app-search**: Typing an application name present in only one of two distinct workspaces shows only that workspace in the suggestions list.
  - **WS11.clear-search**: Clearing Search dismisses the suggestions list and leaves the full workspace list available.

- [ ] **Sort order and persistence** [ID: WS12] [ADMIN: NO]
  Create workspaces with known names, creation order, and launch history. Using the **Sort by** menu, confirm **Last launched** sorts newest-first, **Created** sorts newest-first, and **Name** sorts alphabetically ascending. Leave a non-default sort selected, close every editor window, reopen, and confirm the selection and card order persist.
  - **WS12.sort-launch**: Known launch history sorts Last launched newest-first.
  - **WS12.sort-created**: Known creation order sorts Created newest-first.
  - **WS12.sort-name**: Known names sort Name alphabetically ascending.
  - **WS12.sort-reopen**: After closing every owned editor and reopening, non-default selection and card order persist.

- [ ] **Remove a workspace** [ID: WS13] [ADMIN: NO]
  Open a workspace's editing page, click **Delete workspace**, confirm the confirmation dialog (**Are you sure?**) appears, and confirm **Remove**. Confirm the editor returns to the workspace list with the card removed, and verify its record is removed from the Workspaces data while other workspaces remain.
  - **WS13.remove-ui**: On the editing page, Delete workspace opens the Are you sure? confirmation dialog and confirming Remove returns to the list with the card removed.
  - **WS13.remove-data**: Only that record is removed from Workspaces data; other workspaces remain.

- [ ] **Edit-page entry via card body** [ID: WS14] [ADMIN: NO]
  Click a workspace card's body, not its **Launch** button, and confirm that workspace opens on the editing page with its correct name and applications.
  - **WS15.card-edit**: Clicking a workspace card body, not Launch, opens that workspace on the editing page with its correct name and applications.

- [ ] **Workspace list layout** [ID: WS16] [ADMIN: NO]
  Resize the editor wide and narrow with enough workspaces to scroll. Confirm cards stretch to the available content width, their **Launch** actions remain reachable, and vertical scrolling does not clip card content or create an unusable nested horizontal scroll area.
  - **WS16.resizing**: At wide and narrow editor sizes, cards stretch and Launch remains reachable.
  - **WS16.scrolling**: With enough workspaces to scroll, vertical scrolling neither clips content nor creates an unusable nested horizontal scroll area.

### Editing page

- [ ] **Remove and restore an application** [ID: WS17] [ADMIN: NO]
  In a workspace with at least two apps, remove one and confirm its removed-app state and absence from the monitor preview while the other app is unchanged. Then use Add back and confirm the same app returns to its original monitor group and preview position with saved launch properties restored.
  - **WS17.remove-app**: Removing one of at least two apps moves it to removed state and removes its preview while the other remains unchanged.
  - **WS18.add-back**: Add back restores the removed app's original monitor group, preview position and saved launch properties.

- [ ] **Minimized and maximized state** [ID: WS19] [ADMIN: NO]
  Set one restored app to **Minimized** and another to **Maximized**. Confirm their position fields and rendered preview states update appropriately. Save/reload of the flags is covered by the lower-layer witness.
  - **WS19.minimized**: Set a restored app to Minimized: position fields and preview update appropriately.
  - **WS19.maximized**: Set another restored app to Maximized: position fields and preview update appropriately.

- [ ] **Launch as administrator** [ID: WS20] [ADMIN: YES]
  For an admin-capable Win32 app, toggle **Launch as administrator**, save, launch the workspace, approve UAC, and confirm the process is elevated and arranged. Turn the option off, relaunch, and confirm the process is non-elevated and arranged.
  - **WS20.admin-on**: For an admin-capable Win32 fixture, save Launch as administrator on, launch and approve UAC: process is elevated and arranged.
  - **WS20.admin-off**: Turn it off, save and relaunch: process is non-elevated and arranged.

- [ ] **Win32 command-line arguments** [ID: WS21] [ADMIN: NO]
  Configure a Win32 app with command-line arguments that open a unique owned temp file or folder. Save, then launch and confirm the correct process receives them and opens the requested target. Argument persistence is covered by the lower-layer witness.
  - **WS21.arguments-applied**: Workspace launch passes those arguments to the correct process and opens that target.

- [ ] **Custom geometry and launch** [ID: WS22] [ADMIN: NO]
  Using an owned app from WS07's saved capture, set **Custom** with known non-zero **Left**, **Top**, **Width**, and **Height** values. Confirm the preview updates immediately; save and launch that workspace, and confirm the real window rectangle matches within recorded normal frame tolerance. Geometry deserialization is covered by the lower-layer witness.
  - **WS22.preview**: Known non-zero Custom Left, Top, Width and Height update the preview immediately.
  - **WS22.launch-rectangle**: The launched real window matches the saved rectangle within recorded normal frame tolerance.

- [ ] **Discard edits via Back button** [ID: WS24] [ADMIN: NO]
  Change the name or an app property and click the title-bar **Back** button. Confirm the editor returns to the workspace list and reopening the workspace shows the original value.
  - **WS24.cancel-edit**: Change a name/app property and click the title-bar Back button: return to the list and reopen with the original value.

- [ ] **Desktop shortcut lifecycle** [ID: WS26] [ADMIN: NO]
  Check **Create desktop shortcut**, save, and confirm `<workspace name>.lnk` appears and the checkbox is checked after reopening. Rename the workspace to a unique name, save, and confirm the card and existing shortcut use the new name while the obsolete shortcut name is removed. Close the fixture apps, invoke the renamed shortcut, and confirm it launches the same app set and placement as the editor's **Launch** button. Delete the shortcut, reopen again, and confirm the checkbox is unchecked.
  - **WS26.create-shortcut**: Check Create desktop shortcut and save: the named .lnk appears and the reopened checkbox is checked.
  - **WS23.rename-shortcut**: The card and existing desktop shortcut use the new name; the obsolete shortcut name is removed.
  - **WS26.invoke-shortcut**: With fixture apps closed, invoking .lnk launches the same app set and placement as editor Launch.
  - **WS26.delete-shortcut**: Delete the test shortcut and reopen: the checkbox is unchecked.

- [ ] **Launch, edit and recapture** [ID: WS27] [ADMIN: NO]
  Use a workspace with enough applications to scroll. Click **Launch and edit**, wait for its apps, open one additional fixture, and click **Capture**. Confirm the additional app is added and existing apps remain represented once each. Resize the editing page wide and narrow and confirm **Save**, title-bar **Back**, the preview, project properties, and expanded app controls remain reachable without horizontal clipping.
  - **WS27.recapture**: Launch and edit a scrollable workspace, wait for its apps, open an additional fixture and Capture: additional app included and existing apps represented once each.
  - **WS27.edit-layout**: Wide/narrow editing views keep Save, title-bar Back, preview, project properties and expanded app controls reachable without horizontal clipping.

- [ ] **Move existing windows** [ID: WS28] [ADMIN: NO]
  Record the matching fixture's exact PID and HWND and measured starting rectangle, distinct from the target. Toggle **Move existing windows**, save, leave that fixture open at the wrong coordinates, and launch. When enabled, verify that exact PID/HWND moves to the saved rectangle and no replacement process/window is created. When disabled, verify that same original PID/HWND remains at its starting rectangle; track and clean up any separately launched instance independently.
  - **WS28.reuse-on**: Save Move existing windows enabled, leave a matching app at wrong coordinates, launch: that exact window moves to the saved rectangle.
  - **WS28.reuse-off**: Save Move existing windows disabled, leave a matching app at wrong coordinates, launch: that exact window remains in place.

### Launcher

- [ ] **Launch app identities and placement** [ID: WS29] [ADMIN: NO]
  Use a workspace containing an isolated unpackaged Win32 app and a packaged app. Close both, click **Launch**, and confirm each configured app starts exactly once, the correct executable/package identity is used, neither is duplicated, and both windows are moved to their saved states and monitors.
  - **WS29.unpacked**: Close the isolated Win32 app then Launch: correct executable starts exactly once and moves to its saved state/monitor.
  - **WS29.packaged**: Close the packaged app then Launch: correct package starts exactly once and moves to its saved state/monitor.

- [ ] **Per-app launch status** [ID: WS30] [ADMIN: NO]
  Launch a workspace containing at least one valid and one intentionally invalid app entry. Confirm **Workspaces Launcher** lists every app and transitions each row through the correct **launching**, **launched**, or **failed/not launched** state.
  - **WS30.launcher-rows**: Launcher lists every configured valid and intentionally invalid app.
  - **WS30.launcher-states**: Each row transitions through the appropriate launching, launched or failed/not-launched state.

- [ ] **Cancel launching** [ID: WS31] [ADMIN: NO]
  Launch a multi-app workspace and click **Cancel launch** before completion. Confirm no further apps start, already-opened apps remain open, and the launcher window closes.
  - **WS31.cancel-launch**: Cancel launch before multi-app completion closes the launcher, prevents further starts and preserves already-opened apps.

- [ ] **Dismiss launcher** [ID: WS32] [ADMIN: NO]
  Launch a multi-app workspace and click **Dismiss** before completion. Confirm the launcher window closes but the remaining apps continue launching to completion.
  - **WS32.dismiss-launch**: Dismiss before multi-app completion closes the launcher while remaining apps continue launching to completion.

### Application compatibility

- [ ] **Browser-profile PWA** [ID: WS33] [ADMIN: NO]
  Capture an Edge or Chrome PWA installed in a non-default browser profile, close it, and launch the workspace. Confirm the same PWA and profile open, not a generic browser window or the PWA from another profile.
  - **WS33.pwa-profile**: Capture, close and relaunch an Edge/Chrome PWA installed in a non-default profile: same PWA/profile, not a generic browser or another profile.

- [ ] **Elevated packaged app** [ID: WS34] [ADMIN: YES]
  For a packaged app that supports elevation, enable **Launch as administrator**, launch it, approve UAC, and confirm the elevated process/window is associated with the correct workspace entry.
  - **WS34.packaged-admin**: For an elevation-capable packaged app, enable Launch as administrator, launch and approve UAC: elevated process/window is associated with the correct workspace entry.

- [ ] **Packaged-app arguments** [ID: WS35] [ADMIN: NO]
  For a packaged app that accepts command-line arguments, configure an observable argument and confirm the launched app applies it.
  - **WS35.packaged-arguments**: A packaged app supporting command-line arguments applies the configured observable argument on launch.

### Monitor topology (2+ displays)

- [ ] **Mixed-DPI capture overlays** [ID: WS10] [ADMIN: NO]
  On two monitors with different DPI scale factors, click **Create Workspace** and inspect the capture overlays. Confirm each overlay exactly covers its monitor's bounds with no scaled offset, gap, overlap, or spill onto the other display.
  - **WS10.mixed-dpi-overlays**: On two differently scaled monitors, each capture overlay exactly covers its monitor without offset, gap, overlap or spill.

- [ ] **Connect another monitor** [ID: WS36] [ADMIN: NO]
  Capture a workspace while only monitor 1 is connected, then connect monitor 2 and launch. Confirm every app remains on monitor 1 at the captured relative position.
  - **WS36.monitor-added**: Capture on monitor 1 only, connect monitor 2 and launch: every app remains on monitor 1 at the captured relative position.

- [ ] **Disconnect a captured monitor** [ID: WS37] [ADMIN: NO]
  Capture apps across two monitors, disconnect one monitor, then launch. Confirm every app is recovered onto the remaining monitor and no window is left off-screen.
  - **WS37.monitor-removed**: Capture across two monitors, disconnect one and launch: every app recovers onto the remaining monitor; none remains off-screen.

### Fluent UI regression

- [ ] **Fluent themes and layout** [ID: WS40] [ADMIN: NO]
  Switch Windows between Light, Dark, and a High Contrast theme, reopening **Workspaces Editor** and **Workspaces Launcher** after each change. Confirm both use the current system theme, readable Fluent control states, and a Mica/system backdrop where supported, with no legacy ModernWpf/ControlzEx-styled islands or unreadable text.
  - **WS40.light**: Under Windows Light, reopen Editor and Launcher: both follow the theme with readable Fluent controls, supported Mica/system backdrop and no legacy islands/unreadable text.
  - **WS40.dark**: Under Windows Dark, reopen Editor and Launcher: both follow the theme with readable Fluent controls, supported Mica/system backdrop and no legacy islands/unreadable text.
  - **WS40.high-contrast**: Under Windows High Contrast, reopen Editor and Launcher: both follow the theme with readable Fluent controls, supported backdrop and no legacy islands/unreadable text.
