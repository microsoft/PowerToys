# PowerToys Awake Module

A PowerToys utility that prevents Windows from sleeping and/or turning off the display.

**Author:** [Den Delimarsky](https://den.dev)

## Resources

- [Awake Website](https://awake.den.dev) - Official documentation and guides
- [Microsoft Learn Documentation](https://learn.microsoft.com/windows/powertoys/awake) - Usage instructions and feature overview
- [GitHub Issues](https://github.com/microsoft/PowerToys/issues?q=is%3Aissue+label%3AProduct-Awake) - Report bugs or request features

## Overview

The Awake module consists of three projects, plus their tests:

| Project | Purpose |
|---------|---------|
| `Awake/` | Main WinExe application with CLI support |
| `Awake.ModuleServices/` | Service layer for PowerToys integration |
| `AwakeModuleInterface/` | C++ native module bridge |
| `Awake.UnitTests/`, `Awake.ModuleServices.UnitTests/` | Unit tests |
| `Awake.UITests/` | UI tests for Settings, the tray menu and the command line |
| `Awake.PerformanceTests/` | Benchmark harness that measures a build and compares builds ([README](Awake.PerformanceTests/README.md)) |

## How It Works

The module holds a Windows [power request](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-powercreaterequest) (`PowerCreateRequest()` / `PowerSetRequest()`) for as long as the system should remain awake:

- `PowerRequestSystemRequired` - Prevents system sleep
- `PowerRequestDisplayRequired` - Prevents display sleep

The request carries a reason that names the active mode, so `powercfg /requests` shows why the computer is being kept awake. While Awake is off there is no request at all, and the power plan is never changed. Awake renews the request when the computer resumes from sleep or its power source changes.

## Operating Modes

| Mode | Description |
|------|-------------|
| **PASSIVE** | Normal power behavior (off) |
| **INDEFINITE** | Keep awake until manually stopped |
| **TIMED** | Keep awake for a specified duration |
| **EXPIRABLE** | Keep awake until a specific date/time |

## Command-Line Usage

Awake can be run standalone with the following options:

```
PowerToys.Awake.exe [options]

Options:
  -c, --use-pt-config    Use PowerToys configuration file
  -d, --display-on       Keep display on (default: false)
  -t, --time-limit       Time limit in seconds
  -p, --pid              Process ID to bind to
  -e, --expire-at        Expiration date/time
  -u, --use-parent-pid   Bind to parent process
```

### Examples

Keep system awake indefinitely:
```powershell
PowerToys.Awake.exe
```

Keep awake for 1 hour with display on:
```powershell
PowerToys.Awake.exe --time-limit 3600 --display-on
```

Keep awake until a specific time:
```powershell
PowerToys.Awake.exe --expire-at "2024-12-31 23:59:59"
```

Keep awake while another process is running:
```powershell
PowerToys.Awake.exe --pid 1234
```

## Architecture

### Design Highlights

1. **Pure Win32 API for Tray UI** - No WPF/WinForms dependencies, keeping the binary small. Uses the `Shell_NotifyIcon` API directly (`NOTIFYICON_VERSION_4`) and a native popup menu. The menu follows the light or dark mode that Windows is set to for apps, opens beside the icon without covering the taskbar, and hands the keyboard focus back to the icon when it was closed with a key.

2. **One Thread, One Message Loop** - Everything Awake reacts to arrives as a window message on the main thread: tray input, timers (`SetCoalescableTimer`), power and session events, and the kernel objects it waits on. The exit event of the PowerToys runner, the process Awake is bound to and the change notification of the settings folder are thread pool waits (`CreateThreadpoolWait`) whose callbacks only post a message, so no thread of Awake's own sits blocked. The messages Awake posts to itself carry a key only this process knows, and a tray notification has to name Awake's icon, so a message from another program is not taken for either.

3. **Small Startup** - Awake reads and writes `settings.json` with a JSON reader and writer of its own, parses the usual command lines itself, reads group policy from the registry and writes the shared PowerToys log format directly. It loads none of the PowerToys settings, interop or logging libraries, and System.CommandLine only for `--help`, errors and unusual command lines. Each of these pieces has unit tests that hold it against the library it stands in for. Work nothing waits for (the console window, telemetry, log cleanup) is done after the tray icon is up.

4. **Nothing Waits That Does Not Have To**
   - A choice made in the tray menu, or a timer that runs out, takes effect first and is written to `settings.json` afterwards. When the file is busy the write is tried again for half a second, and after that whenever the settings are next needed; until it succeeds Awake goes by its own settings, not by the file.
   - The settings file is read when its folder reports a change, not each time the settings are needed. When another program holds the file so that a change cannot be read, Awake tries again for about a third of a second, and after that whenever the settings are next needed.
   - The tray menu is put together when the pointer reaches the icon, along with what only the first menu of a process waits for (the font of the menus). The menu is kept until the settings it shows change. A click acts on what the menu showed, also when the settings file changed while the menu was open.
   - Where the icon sits among the hidden icons is something only Explorer knows; Awake remembers the answer once Explorer has given the same one twice.

5. **Dual-Mode Operation**
   - Standalone: Command-line arguments only
   - Integrated: PowerToys settings file + process binding

6. **Process Binding** - The `--pid` parameter keeps the system awake only while a target process runs, with auto-exit when the parent PowerToys runner terminates.

7. **Clean Exit and Restart** - Awake exits on the runner's exit event, when the process it is bound to ends, on `WM_CLOSE` and when the session ends. It gives up the mutex that makes it the only Awake of the session before it does anything else, and an Awake that finds the mutex taken waits up to 250 ms for it: PowerToys turning Awake off and on again gets the new Awake, not a message that one is running already.

## Key Files

| File | Purpose |
|------|---------|
| `Program.cs` | Entry point, startup sequence & exit paths |
| `Core/Manager.cs` | Keep-awake modes, timers & state |
| `Core/PowerRequest.cs` | The power request |
| `Core/TrayHelper.cs` | Message window, tray icon & menu |
| `Core/Settings/SettingsController.cs` | Reads, watches & writes the settings file |
| `Core/Settings/SettingsSerializer.cs` | The format of the settings file |
| `Core/FastArgumentParser.cs`, `Core/CommandLineFallback.cs` | CLI parsing: the usual forms directly, everything else through System.CommandLine |
| `Core/Logger.cs` | Buffered log in the shared PowerToys format |
| `Core/Models/` | Awake's own types: modes, tray commands, timers |
| `Core/Native/Bridge.cs`, `Core/Native/Constants.cs` | Win32 functions and constants |
| `Core/Native/<library>/` | Win32 structures and enumerations, by the library that uses them |
| `Core/Native/MenuTheme.cs` | Dark menus |
| `Core/Native/NativeWait.cs` | Thread pool waits that post to the message loop |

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

The installer ships Awake as a native executable, compiled ahead of time. The commands above make the managed build, which takes less time and is easier to debug. To make what ships, publish Awake; the native executable replaces the managed build in the output folder:

```powershell
msbuild Awake\Awake.csproj /restore /t:Publish /p:Configuration=Release /p:Platform=x64 /p:PublishProfile=InstallationPublishProfile
```

It needs only the icons in `Assets\Awake` next to it, starts in less than half the time and uses less memory.

### Tests and Benchmarks

From the repository root:

```powershell
# Unit tests
tools\build\build.cmd -Path src\modules\awake\Awake.UnitTests -Platform x64 -Configuration Release
.\x64\Release\tests\Awake.UnitTests\Awake.UnitTests.exe
```

`Awake.PerformanceTests` measures startup, memory, idle cost and reaction times of any build of `PowerToys.Awake.exe` from the outside and compares two builds with each other. Run it before and after a change that could affect performance; see its [README](Awake.PerformanceTests/README.md).

## Dependencies

- **System.CommandLine** - Help, error messages and uncommon command lines
- **PowerToys.ManagedTelemetry** - Telemetry events

`Awake.UnitTests` additionally references **PowerToys.ManagedCommon**, **PowerToys.Settings.UI.Lib** and **PowerToys.Interop**: Awake itself no longer loads them, and the tests compare its own settings, log, policy and constant handling with theirs.

## Configuration

When running with PowerToys (`--use-pt-config`), settings are stored in:
```
%LOCALAPPDATA%\Microsoft\PowerToys\Awake\settings.json
```

Logs are written to `%LOCALAPPDATA%\Microsoft\PowerToys\Awake\Logs\<version>\`, in the shared PowerToys format. Entries are collected in memory and written when Awake is done with what it was doing; errors are written right away, and everything is before Awake exits.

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
- Privacy-compliant event tagging via `Microsoft.PowerToys.Telemetry`
