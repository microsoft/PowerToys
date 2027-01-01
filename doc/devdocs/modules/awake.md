# Awake

[Public overview - Microsoft Learn](https://learn.microsoft.com/en-us/windows/powertoys/awake)

## Quick Links

[All Issues](https://github.com/microsoft/PowerToys/issues?q=is%3Aopen%20label%3AProduct-Awake)<br>
[Bugs](https://github.com/microsoft/PowerToys/issues?q=is%3Aopen%20label%3AIssue-Bug%20%20label%3AProduct-Awake)<br>
[Pull Requests](https://github.com/microsoft/PowerToys/pulls?q=is%3Apr+is%3Aopen++label%3A%22Product-Awake%22+)

## Overview
Awake is a PowerToys utility designed to keep your computer awake without permanently modifying system power settings. It prevents the computer from sleeping and can keep the monitor on, providing a convenient alternative to changing system power configurations.

## Key Features
- Temporarily override system sleep settings
- Keep monitor on (prevent display from turning off)
- Turn the monitor off right away while the system stays awake
- Set time intervals for keeping the system awake
- Keep the system awake on a schedule, such as during work hours
- Keep the system awake while chosen apps run
- One-time setup with no need to revert power settings afterward

## Advantages Over System Power Settings
- **Convenience**: Easy UI for quick toggling of sleep prevention
- **Flexibility**: Support for different time intervals (indefinitely, for specific duration)
- **Non-persistent**: Changes are temporary and don't require manual reversion
- **Quick Access**: Available directly from the system tray

## Architecture

### Components
- **System Tray UI**: Provides user interface for controlling Awake settings
- **Flyout**: Shows the state and the choices after a click on the tray icon or the keyboard shortcut, which the runner registers. It is a native window with the controls of Windows, so Awake needs no UI framework
- **Console View**: Shows the state and offers the same choices when Awake runs without PowerToys, in the terminal or in a window of its own
- **Message Loop**: One thread runs everything. Tray input, timers, power and session events, the exit event of the runner, the bound process and changes to the settings file all arrive there
- **Power Request**: Keeps the system, or the system and the display, awake while a mode asks for it
- **Command Line Interface**: Supports various commands for controlling Awake functionality programmatically

## Technical Implementation
Awake works by preventing system sleep through Windows power management APIs. The module runs as a background process that holds a power request (`PowerCreateRequest` / `PowerSetRequest`) according to user preferences; `powercfg /requests` shows it with the active mode. The power plan stays as it is, except for what closing the lid does while Awake is on, if users ask for that.

The installer ships Awake as a Native AOT executable. A plain build makes a managed one, which is easier to debug. [README.md](../../../src/modules/awake/README.md) describes the code.

## User Experience
Users can access Awake through the PowerToys system tray icon or a keyboard shortcut, Win+Ctrl+Shift+A by default. From there, they can:
1. Toggle Awake on/off
2. Set a specific duration for keeping the system awake
3. Keep the system awake for as long as an app runs
4. Choose whether to keep the display on or allow it to turn off
5. Turn the display off right away
6. Access additional configuration options

## Command Line Support
Awake includes command-line functionality for power users and automation scenarios, allowing programmatic control of the utility's features. `PowerToys.Awake.CLI --help` lists the options.

## Versions
Awake has the version of PowerToys. The help, `--version` and the log also name the build of Awake, such as `GUILTYSPARK_12312026`. `Awake.csproj` sets it: a name from Halo for every large update, and the day of the build. Names so far: ARBITER, LIBRARIAN, ATRIOX, DAISY023, VISEGRADRELAY, PROMETHEAN, TILLSON, DIDACT, GUILTYSPARK.

## Logs
Awake and the part of PowerToys that starts and stops it write to the same file, a new one for each day: `%LOCALAPPDATA%\Microsoft\PowerToys\Awake\Logs\awake-log_<date>.log`. They keep them for 30 days.

## UI tests

`src\modules\awake\Awake.UITests` uses `Microsoft.PowerToys.UITest` and winappcli.
The suite covers Settings lifecycle and modes, display requests, duration and expiration edits,
native tray actions, and standalone CLI help, errors, timers, process binding, and configuration
hot reload. Timer checks include minimum durations, and power-state checks read the Windows kernel's
execution-state requests without changing the active power plan. The lid test does change that plan:
until it ends, closing the lid does nothing.

Build the project with the repository script:

```powershell
tools\build\build.cmd -Path src\modules\awake\Awake.UITests -Platform x64 -Configuration Release
```

Run the resulting executable from a dedicated interactive test desktop:

```powershell
& .\x64\Release\tests\Awake.UITests\net11.0-windows10.0.26100.0\Awake.UITests.exe `
    --report-trx --report-trx-filename Awake.UITests.trx --results-directory .\TestResults\Awake
```

Prefer the persistent VM workflow in
[ui-tests-local-vm](../../../.github/skills/ui-tests-local-vm/SKILL.md), including complete Windows 10
and Windows 11 default and constrained runs. The suite starts and stops PowerToys, temporarily
rewrites module/general settings, and uses the clipboard to enter commands in the default terminal.
Fixtures restore their settings and clipboard snapshots. A quiet power baseline is required:
unrelated media or maintenance applications can hold system/display requests, so startup waits
allow up to three minutes for those requests to clear. Do not run the suite on a desktop used for
other work.
