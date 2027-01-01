# PowerToys Awake Module

A PowerToys utility that prevents Windows from sleeping and/or turning off the display.

**Author:** [Den Delimarsky](https://den.dev)

## Resources

- [Awake Website](https://awake.den.dev) - Official documentation and guides
- [Microsoft Learn Documentation](https://learn.microsoft.com/windows/powertoys/awake) - Usage instructions and feature overview
- [GitHub Issues](https://github.com/microsoft/PowerToys/issues?q=is%3Aissue+label%3AProduct-Awake) - Report bugs or request features

## Overview

The Awake module consists of three projects:

| Project | Purpose |
|---------|---------|
| `Awake/` | Main WinExe application with CLI support |
| `Awake.ModuleServices/` | Service layer for PowerToys integration |
| `AwakeModuleInterface/` | C++ native module bridge |

## How It Works

The module holds a Windows [power request](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-powercreaterequest) (`PowerCreateRequest()` / `PowerSetRequest()`) for as long as the system should remain awake:

- `PowerRequestSystemRequired` - Prevents system sleep
- `PowerRequestDisplayRequired` - Prevents display sleep

The request names the active mode, so `powercfg /requests` shows why the computer is kept awake. While Awake is off there is no request. While the screen stays on, the badge of the tray icon is gold. Awake renews the request when the computer resumes from sleep or its power source changes.

"Turn off screen now" uses the system command `SC_MONITORPOWER`, which also works while Awake keeps the screen on. Any input turns the screen on again, even the end of the click, so Awake first waits until the mouse and the keyboard have rested for a second. The choice is disabled while Awake is off, because a computer with Modern Standby would go to sleep then. On battery power, Windows waits [at most five minutes](https://learn.microsoft.com/windows-hardware/design/device-experiences/prepare-software-for-modern-standby) for the request of Awake before such a computer sleeps.

A request does not keep a laptop awake when somebody closes its lid, because the power plan says what happens then. With "Keep awake when the lid is closed", Awake changes that to "Do nothing" while it is on. It keeps the original actions in the registry value `AwakeLidActions` below `HKCU\Software\Microsoft\PowerToys` and puts them back when it is off, pauses or exits, when another plan is chosen, or after a crash at its next start. Awake changes nothing else in the power plan.

Windows acts on a closed lid as soon as the computer is unplugged. With "Allow sleep on battery power", Awake leaves alone what the plan says for battery power, so that a closed laptop sleeps then. Where a policy says what closing the lid does, Awake does not offer the option.

A laptop that goes on with its lid closed can overheat in a bag, where it is on battery power. Unless "Allow sleep on battery power" is on, the Settings page warns about that, and so does the flyout, in yellow while Awake is on. The tray menu has no room for it, so Awake shows a notification when the option is turned on there.

## Operating Modes

| Mode | Description |
|------|-------------|
| **PASSIVE** | Normal power behavior (off) |
| **INDEFINITE** | Keep awake until manually stopped |
| **TIMED** | Keep awake for a specified duration |
| **EXPIRABLE** | Keep awake until a specific date/time |
| **APP** | Keep awake until an app ends: the one that was chosen in the flyout, which Awake forgets when it exits, or one from the list in its settings |

Awake can also turn itself on. With a schedule, such as for work hours, it switches from **PASSIVE** to **EXPIRABLE** at the start of each scheduled time. For the apps in its settings, it switches to **APP** while the user runs one of them, no matter what that app does. What users choose themselves counts more, until that scheduled time is over, or until the app or Awake is started again.

Windows tells only administrators about new processes. Awake looks for the apps once a minute instead, while it is off and there are apps in its settings.

Administrators can forbid the modes without an end, **INDEFINITE** and **APP**, with the group policy `AllowAwakeIndefiniteMode`, and "Keep screen on" with `AllowAwakeKeepScreenOn`. Awake reads its policies when it starts.

## Command-Line Usage

Awake can also run without PowerToys. The installer puts its command on the `PATH`:

```
PowerToys.Awake.CLI [<duration>] [command] [options]

Arguments:
  <duration>  How long to keep the computer awake, such as 30m, 2h or 1h30m. A plain number is in seconds.

Options:
  -t, --time-limit <duration>      The same as <duration>
  -e, --expire-at, --until <time>  Keep the computer awake until this time, such as 18:00 or "2027-01-31 18:00"
  -d, --display-on                 Keep the screen on as well
  -p, --pid <id>                   Keep the computer awake until the process with this ID ends or the time is up
  -u, --use-parent-pid             Keep the computer awake until the process that started Awake ends or the time is up
  -n, --no-console                 Do not show the choices in a console
  -c, --use-pt-config              Use the settings of PowerToys instead of a time or --display-on

Commands:
  off     Turn off the Awake that is running, so that the computer can sleep again
  status  Show whether Awake keeps the computer awake. The exit code is 0 if it does, and 1 otherwise
```

Awake then shows the time that is left and the choices of the tray menu in the terminal, until Ctrl+C or the end of the time. Choose there with the arrow keys and Enter, or type another time, such as `1h30m` or `18:30`. With `--pid`, `--use-parent-pid` or `--no-console`, or when its output goes to a file, it only prints its state. Mistakes in the arguments are explained, and the exit code is 1.

`PowerToys.Awake.CLI` runs `PowerToys.Awake.exe` from the installation folder and [waits for it](../../../doc/devdocs/cli-conventions.md). Run that one directly to go on at once: Awake stays in the background, and opens a window for the choices.

### Examples

Keep system awake indefinitely:
```powershell
PowerToys.Awake.CLI
```

Keep awake for an hour and a half with the screen on:
```powershell
PowerToys.Awake.CLI 1h30m --display-on
```

Keep awake until a specific time:
```powershell
PowerToys.Awake.CLI --until 18:00
```

Keep awake for nine hours in the background, such as from Task Scheduler:
```powershell
PowerToys.Awake.exe 9h --no-console
```

Keep awake while another process is running, for two hours at most:
```powershell
PowerToys.Awake.CLI 2h --pid 1234
```

When Awake is already running, on its own or as part of PowerToys, it takes over the new time instead, or goes on without an end if there is none, and the command prints the new state and returns. The Awake of PowerToys also saves that in its settings. Without `--display-on`, the screen setting stays as it is, and so does what happens when the time is up. That does not work together with `--pid`, `--use-parent-pid` and `--use-pt-config`.

Keep awake for the working hours, and turn it off early:
```powershell
PowerToys.Awake.CLI 9h
PowerToys.Awake.CLI off
```

Find out in a script whether Awake keeps the computer awake:
```powershell
PowerToys.Awake.CLI status
if ($LASTEXITCODE -eq 0) { "Awake" }
```

## Architecture

### Design Highlights

1. **Pure Win32 API for Tray UI** - No WPF/WinForms dependencies, keeping the binary small. Uses the `Shell_NotifyIcon` API directly (`NOTIFYICON_VERSION_4`), a native popup menu, and a flyout made of Windows' own buttons. Awake only draws them, in the light, dark or contrast theme of Windows, so focus, keyboard and screen readers work as in any other menu or dialog.

2. **One Thread, One Message Loop** - Tray input, timers, power and session events, the exit event of the PowerToys runner, the process Awake is bound to, changes in the settings folder and keys in the console all arrive in the message loop of the one thread. Awake sleeps until one of them does.

3. **Dual-Mode Operation**
   - Standalone: Command-line arguments only
   - Integrated: PowerToys settings file + process binding

4. **Process Binding** - The `--pid` parameter keeps the system awake only while a target process runs, with auto-exit when the parent PowerToys runner terminates.

5. **Restart** - The module interface signals the exit event and waits until Awake has ended. When PowerToys itself restarts, the new Awake waits up to 250 ms for the previous one. An interval goes on where it was, because the settings say when it began.

6. **One List of Choices** - The flyout, the tray menu and the console all show what `Manager.Choices` contains.

7. **Native AOT** - The installer ships Awake as a native executable. See [Building](#building).

## Key Files

| File | Purpose |
|------|---------|
| `Program.cs` | Entry point, startup and exit |
| `CommandLine.cs` | The arguments and their validation |
| `Core/GroupPolicy.cs` | The group policies for Awake |
| `Core/Manager.cs` | Keep-awake modes, timer and state |
| `Core/Schedule.cs` | The times of the week when Awake turns itself on |
| `Core/Lid.cs` | What closing the lid of a laptop does |
| `Core/PowerRequest.cs` | The power request |
| `Core/Screen.cs` | Turns the screen off right away |
| `Core/MessageLoop.cs` | The hidden window and the message loop |
| `Core/SettingsFile.cs` | Reads, watches and writes the settings file |
| `Core/RunningAwake.cs` | Changes the Awake that is already running and reads its state |
| `Core/Logger.cs` | The log, in the file that PowerToys has for Awake |
| `Core/TrayIcon.cs`, `Core/TrayMenu.cs` | Tray icon and menu |
| `Core/Flyout.cs` | The window that a click on the tray icon or the keyboard shortcut opens |
| `Core/FlyoutPages.cs`, `Core/FlyoutPainter.cs` | What is on the pages of the flyout, and how it is drawn |
| `Core/TimeWheel.cs` | The wheels for a duration or a time of day |
| `Core/RunningApps.cs` | The apps that Awake can wait for |
| `Core/Style.cs`, `Core/Canvas.cs`, `Core/FourPixels.cs` | The colors, fonts and icons of Windows, and how Awake draws with them |
| `Core/ConsoleView.cs` | The state and the choices in a console |
| `Core/Models/` | Awake's own types: the choices and their commands |
| `Core/Native/Bridge.cs`, `Core/Native/Constants.cs` | Win32 functions and constants |
| `Core/Native/<library>/` | Win32 structures and enumerations, by the library that uses them |

## Building

### Prerequisites

- Visual Studio 2022 or 2026 with C++ and .NET workloads
- Windows SDK 10.0.26100.0 or later

### Build Commands

From the `src/modules/awake` directory:

```powershell
# Using the build script
.\scripts\Build-Awake.ps1

# Or with specific configuration
.\scripts\Build-Awake.ps1 -Configuration Debug -Platform x64
```

Or using MSBuild directly:

```powershell
msbuild Awake\Awake.csproj /p:Configuration=Release /p:Platform=x64
```

### Native AOT

The commands above make a managed build, which takes less time and is easier to debug. To make what the installer ships, publish Awake. The native executable replaces the managed build in the output folder:

```powershell
msbuild Awake\Awake.csproj /restore /t:Publish /p:Configuration=Release /p:Platform=x64 /p:PublishProfile=InstallationPublishProfile
```

## Dependencies

- **System.CommandLine** - Command-line parsing
- **PowerToys.ManagedTelemetry** - Telemetry events
- `AwakeProperties` and its enumerations from **PowerToys.Settings.UI.Lib**, linked as source files: the rest of the library is not needed

## Configuration

When running with PowerToys (`--use-pt-config`), settings are stored in:
```
%LOCALAPPDATA%\Microsoft\PowerToys\Awake\settings.json
```

Awake follows changes to this file. `customTrayTimes` has the intervals of the flyout, the tray menu and Command Palette, in seconds by name; the Awake page in Settings edits them. Without any, there are 30 minutes, 1 hour and 2 hours. `scheduleStart` and `scheduleEnd` are in minutes after midnight, and `scheduleSkippedUntil` is Awake's note that somebody has chosen something else until then. `activationShortcut` is for the runner, which reads it when it starts and when Settings changes it, and tells Awake when somebody presses it. The log is `%LOCALAPPDATA%\Microsoft\PowerToys\Awake\Logs\awake-log_<date>.log`.

## Known Limitations

### Task Scheduler Idle Detection ([#44134](https://github.com/microsoft/PowerToys/issues/44134))

When "Keep display on" is enabled, Awake holds a display power request, which Windows reports as the `ES_DISPLAY_REQUIRED` execution state. That state blocks Windows Task Scheduler from detecting the system as idle. This prevents scheduled maintenance tasks (like SSD TRIM, disk defragmentation, and other idle-triggered tasks) from running.

Per [Microsoft's documentation](https://learn.microsoft.com/en-us/windows/win32/taskschd/task-idle-conditions):

> "An exception would be for any presentation type application that sets the ES_DISPLAY_REQUIRED flag. This flag forces Task Scheduler to not consider the system as being idle, regardless of user activity or resource consumption."

**Workarounds:**

1. **Disable "Keep display on"** - With this setting off, Awake only requests the system (`ES_SYSTEM_REQUIRED`), which still prevents sleep but allows Task Scheduler to detect idle state.

2. **Manually run maintenance tasks** - For example, to run TRIM manually:
   ```powershell
   # Run as Administrator
   Optimize-Volume -DriveLetter C -ReTrim -Verbose
   ```

## Telemetry

The module emits telemetry events for:
- Keep-awake mode changes (indefinite, timed, expirable, passive)
- Commands on the command line, by name, and whether they worked
- Privacy-compliant event tagging via `Microsoft.PowerToys.Telemetry`
