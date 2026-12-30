# Workspaces — PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user smoke, subject to the stated fixtures.
- `[ID: ...]` - stable scenario identifier; every child assertion remains required.

## Fixtures & conventions

- **Standard apps**: open one isolated unpackaged Win32 app (prefer `notepad.exe` with a unique temp
  file) placed at a recorded non-zero rectangle and one packaged app (Calculator, Windows Terminal,
  or Settings). Avoid the user's existing VS Code and browser profiles, ODBC dialogs, and Control
  Panel pages.
- **State hygiene**: back up the Workspaces data (`workspaces.json`) and module settings
  (`settings.json`) before the run. Record each exact fixture PID and HWND as it is launched, close
  only those tracked fixtures in a `finally` block, and remove only owned temp files and disposable
  workspaces before restoring original state.
- **Scope**: this routine checklist covers the **2 standard-user desktop smoke scenarios** below
  (`WS-SMOKE-CAPTURE-RELAUNCH` and `WS-SMOKE-REUSE`); passing this checklist attests only those
  live desktop boundaries, not full release sign-off on its own. Deterministic editor search/sort,
  draft save/discard, conflict/lock recovery, custom vs. minimized/maximized geometry validation,
  Settings ViewModel IPC/hotkey persistence, Launcher UI status transitions, and CLI argument/exit-code
  contracts are verified by CI unit suites (`WorkspacesEditor.UnitTests`, `WorkspacesLauncherUI.UnitTests`,
  `WorkspacesCsharpLibrary.UnitTests`, `WorkspacesLib.UnitTests`, and `Settings.UI.UnitTests`).
  Targeted OS/hardware checks where Windows is part of the claim (elevated `[ADMIN: YES]` capture
  and launch, non-default browser-profile PWA, mixed-DPI/multi-monitor topology, and Light/Dark/High
  Contrast themes) are tracked separately in the [module profile](../modules/workspaces.md) alongside
  full UIA locators and the complete 65-assertion migration table.

## Workspaces (2 items)

### Live desktop smoke witnesses

- [ ] **Capture, save, and relaunch real window placement** [ID: WS-SMOKE-CAPTURE-RELAUNCH] [ADMIN: NO]
  Open Workspaces Editor from Settings or its activation shortcut with one isolated unpackaged Win32
  fixture at a recorded non-zero rectangle and one packaged app running. Click **Create Workspace**
  and **Capture**, exclude any non-fixture entries using independently tracked PID/HWND/title
  identities, and save with a unique name. Close only the tracked fixtures, then click **Launch** on
  the saved workspace card and measure the resulting windows (stored DIP JSON geometry alone does
  not prove real placement).
  - **WS-SMOKE-CAPTURE-RELAUNCH.capture-save**: Capture records the owned unpackaged and packaged fixtures with their stored DIP geometry/states, and Save creates one card with the expected name and apps.
  - **WS-SMOKE-CAPTURE-RELAUNCH.relaunch-placement**: Launching the saved capture starts each owned fixture once with the correct executable/package identity and moves each real HWND to its observed placement matching stored geometry within normal frame tolerance.
  - **WS-SMOKE-CAPTURE-RELAUNCH.launcher-status**: `WorkspacesLauncherUI` displays per-app launch progress/completion states and exits when the native launcher completes.

- [ ] **Move existing windows reuses process and HWND** [ID: WS-SMOKE-REUSE] [ADMIN: NO]
  Record an owned fixture's exact PID, HWND, and measured starting rectangle distinct from the saved
  target. Toggle **Move existing windows** on, save, leave that fixture at the wrong coordinates, and
  launch. Repeat with **Move existing windows** disabled and saved.
  - **WS-SMOKE-REUSE.reuse-on**: With Move existing windows enabled, launching moves that exact original PID and HWND to the saved rectangle without creating a replacement process or window.
  - **WS-SMOKE-REUSE.reuse-off**: With Move existing windows disabled, launching leaves that exact original PID and HWND at its starting rectangle (track and clean up any separately launched instance independently).
