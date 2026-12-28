# Awake performance tests

A harness that measures a build of `PowerToys.Awake.exe` from the outside and compares builds with each other.
It does not reference Awake and needs nothing from the build under test, so one harness binary can measure
any version: point it at a folder that contains `PowerToys.Awake.exe`.

```powershell
# Your build against the one it is to be compared with (for example, a build of main). The first is the baseline.
Awake.PerformanceTests.exe compare --build main=C:\builds\main\x64\Release --build mine=x64\Release --out results
```

`compare` runs every scenario for each build in turn, and all of it several times over. It writes `<label>.json` for
every build and `report.md` to the folder, in place of those of an earlier comparison, and keeps what each turn
measured under `parts`. A machine is not the same from one half hour to the next: another program is busy, the
processor is warmer, an update is being looked for. Builds measured one after the other have that counted as a
difference between them; measured in turn, they all see the same machine. The order of the turns changes with every
round and every scenario, by a plan in which, for every scenario, every build has every turn equally often and comes
right after every other build equally often. The plan comes out even over as many rounds as there are builds, twice as
many when their number is odd, and that is how many rounds there are; `--rounds` asks for another number, best a
multiple of it. To see how far two measurements of one build are apart on your machine, give the baseline a second
label (`--build main-again=C:\builds\main\x64\Release`): its column in the report is what no change looks like. A
comparison that was cancelled, or in which a turn left no results, says so in the report, in the row "Rounds" and
beside every change that rests on unequal numbers of samples. One that was cut short, by Ctrl+C or by the machine, is
taken up where it stopped when the same command is given again with `--continue`, the builds being as they were: the
turns of that comparison that left results are kept, the others are measured, and the report says in how many goes it
was measured.

One build can also be measured by itself, and results put side by side afterwards:

```powershell
Awake.PerformanceTests.exe run --target x64\Release --label mine --out mine.json
Awake.PerformanceTests.exe report main.json mine.json --out comparison.md
```

Measure the native executable that ships, not the managed build: publish Awake first, as its [README](../README.md#native-aot)
says.

Build the harness with `tools\build\build.cmd -Path src\modules\awake\Awake.PerformanceTests -Configuration Release`; the binary
lands in `<Platform>\<Configuration>\tests\Awake.PerformanceTests\`.

Close PowerToys first. Awake allows one instance per session, and the run rewrites
`%LOCALAPPDATA%\Microsoft\PowerToys\Awake\settings.json` while it measures. The file is saved before the first
scenario and restored at the end, also when the run fails, is cancelled with Ctrl+C or loses its console window. While
a measurement is at work the saved file also lies beside it, as `settings.json.before-performance-tests`; a run that
the machine cut short leaves it there, and the next run puts the settings back from it and says so. A full `run` takes
about 35 minutes, most of it watching an idle process: six launches per mode, each observed for a minute. `compare`
takes a little longer than that for every build, and longer still with five builds or more, which take more rounds.
`--quick` gives a 2 minute smoke run with too few samples to compare.

Two scenarios click the tray icon with the mouse pointer, so leave the mouse alone while they run, and have the icon
on the taskbar. Windows 11 puts the icon of a program it has not seen at that path among the hidden icons; start the
build once and turn its icon on under Settings > Personalization > Taskbar > Other system tray icons.

## What is measured

Run `Awake.PerformanceTests.exe list` for the scenario IDs; `--scenario <id>` runs a subset.

| Scenario | What it answers |
|---|---|
| `startup-runner-passive` | How long does the launch at sign-in take, and what does it cost, when Awake is enabled and set to Off (its default)? |
| `startup-runner-indefinite` | The same with a saved keep-awake mode: when is the machine actually protected from sleeping? |
| `startup-cli` | Standalone use from a script (`--pid <process> --display-on`): when is the machine protected? |
| `steady-passive`, `steady-indefinite`, `steady-timed`, `steady-expirable` | What does a running Awake occupy (memory, threads, handles, binaries) and what does it cost per minute while nothing happens, in each mode? |
| `steady-control` | What does Explorer use in the same period without Awake? |
| `latency-settings` | How long after the Settings app saves a mode does the machine follow? |
| `latency-settings-new` | The same when the saved file holds content it never held before, which an antivirus program takes longer to let through. |
| `latency-tray-command` | How long after picking a tray menu item does the machine follow? |
| `latency-tray-menu` | How long after a right click on the tray icon is the menu on screen? |
| `latency-tray-menu-first` | The same for the first click in the life of a process, which pays for whatever a build puts off until the menu is needed. |
| `latency-exit-pid` | How quickly does Awake go away when the process it is bound to ends? |
| `cli-help`, `cli-invalid` | How long do `--help` and a rejected command line take? Their output is recorded so builds can be checked for identical text. |

Startup scenarios also measure from when a request to exit is heard, the exit after the runner's exit signal, and
check that the tray icon is gone afterwards.

## How it is measured

- **The launch is the runner's launch.** The target is started with `CreateProcess`, the bare file name as `argv[0]`
  and `--use-pt-config --pid <harness>`, by a process that has no console. The last point matters: Awake attaches to its
  parent's console when there is one, which costs time the real launch never pays. `run` therefore re-launches the
  harness detached from the console and relays its output.
- **Time zero is the call to `CreateProcess`**, not the process's own creation time, so image mapping and the antivirus
  scan of the binaries count. They differ a lot between a build with one executable and a build with dozens of DLLs.
- **Readiness is observed, never reported by the target.**
  - *Tray window created*: a top-level window of class `Awake.MessageWindow` owned by the new process exists.
  - *Tray icon registered*: `Shell_NotifyIconGetRect` succeeds for that window and icon ID 1000, that is, Explorer has
    accepted the icon. Explorer is left alone for a millisecond after each answer, because the question lands on the
    thread that also has to process Awake's request to add the icon.
  - *Machine protected*: `CallNtPowerInformation(SystemExecutionState)` reports the display as required. That is the
    kernel's own view of all keep-awake requests, the same signal `powercfg /requests` is built on. A scenario refuses
    to start while another program holds the display awake.
  - *Exit event exists*: the named event through which the runner asks Awake to exit can be opened. The runner sets
    that event and resets it right away, so a request made before this moment is lost and Awake keeps running.
  - *Startup work finished*: the last moment the process consumed CPU before staying idle for 500 ms.
- **Looking has a price, and the target pays it.** Every question the harness asks is answered by something the
  target needs at that moment: the window manager, the shell, the kernel's power manager. Asked as fast as a core can
  ask, they make the target slower and the measurement wrong; an early version of this harness made a tray menu look
  several times slower than it is that way. So the exit event and the execution state are looked at ten thousand times
  a second while a process starts, the window list two thousand times, and where Windows reports something by itself
  the harness waits for the report.
- **CPU time comes from cycle counters** (`QueryProcessCycleTime`), converted with a calibrated cycles-per-millisecond
  rate. `GetProcessTimes` is sampled at the 15.6 ms clock tick and reads 0 for a process that starts in a few
  milliseconds.
- **Memory** is read 30 s after launch (`--steady-delay`), when threads that a runtime only uses while starting have
  retired: private bytes (commit charge), working set, private working set.
  *Application files mapped* lists every file from the install folder that is mapped into the process, DLLs loaded by
  the runtime itself included, with their size on disk: this is what a cold start has to read.
- **Idle cost** is the CPU time, context switches (wake-ups) and page faults of the process over windows of
  `--idle-seconds`. Context switches are sampled once per second from the system thread list, so the last moments of
  a thread that exits inside a window are not counted. During these windows the harness only sleeps; it does not raise
  the timer resolution and does not poll.
- **The scenarios that wait for an effect** (`latency-settings`, `latency-tray-command`) end when the kernel
  execution state has changed. It is looked at twenty thousand times a second, so the resolution is 0.05 ms.
- **A settings change is written the way the runner writes it**: the file is truncated and rewritten in place. A
  program that opens the file right after that waits until the antivirus program has examined what was written.
  Windows Defender takes about 2 ms over content it has seen in the file before and 10 ms or more over content it has
  not. `latency-settings` goes back and forth between two contents, as switching Awake on and off does;
  `latency-settings-new` also changes the date in the file with every write, as picking another interval does. What the
  second takes longer than the first is the antivirus program's time.
- **The tray menu is opened by a click.** The harness brings the pointer to the icon a few pixels at a time, lets it
  rest there for 0.3 s, presses the right button, holds it for about 70 ms and lets it go, as a hand does that came to
  click: the tooltip of the icon, which Windows 11 shows three quarters of a second after the pointer came, is not up
  yet when a measured click is made. A message posted straight to the tray window would leave out the shell, and with
  it the moment the pointer arrives, which a build can use to get its menu ready. The pointer is moved with input that
  names the place it goes to, as a tablet or the pointer of a virtual machine sends it: the notification area of
  Windows 11 tells a program that the pointer is on its icon only when input moved it there, and input that says how
  far to move goes through the pointer speed, where one unit need not move the pointer at all. Time zero is the
  release of the button, which is when the notification area of Windows 11 passes a click on. Windows 10 passes the
  press on: one menu that is up before the release shows that, and time zero is then the press for every click of the
  run; the scenario records which of the two it was. The first click of a scenario, which is not measured, holds the
  button for up to a second, so that a menu that comes at the press is seen however slow the machine is at that
  moment. The end is the event with which Windows reports a popup menu of the target as displayed
  (`EVENT_SYSTEM_MENUPOPUPSTART`), the one screen readers go by. Most of that time is the shell's and the window
  manager's, the same for every build; it is measured because it is what a person waits for. The pointer is put back
  where it was afterwards.
- **Warm by default.** Each scenario starts with `--warmup` unmeasured launches, so the file cache and the antivirus
  cache are populated and the numbers are repeatable. `--cold` empties the standby list before every launch instead
  (needs an elevated prompt); hard page faults and file data read then show the disk cost.

`latency-tray-command` is the one scenario that knows something about Awake's internals: the command IDs of the tray
menu. The others only rely on the command line, the settings file, the exit event and the tray window class.

## Reading the report

Every number in the report is the median of its samples, and lower is better for every metric. The median is used
because launch times have a long tail (scheduling, antivirus) that drags a mean around. The JSON files keep every
sample.

When builds are compared, a difference is called out only if a two-sided Mann-Whitney U test separates the two sets of
samples at p < 0.01; otherwise the report says "no measurable change". The test makes no assumption about how the
samples are distributed, and up to 56 samples in both sets together, which the defaults stay within when up to four
builds are compared, it is exact: the p-value is counted out over every way the ranks could have fallen. Six samples a
side, what a `run` takes of the steady-state scenarios by default, are enough when the two sets barely overlap. With
fewer than five a side the test cannot reach that level however far apart the sets are, and the report then says "too
few samples" rather than "no measurable change". Values that came out the same in every sample (threads, mapped files)
are compared as they are. The test takes the samples of a build together, whichever round they are from: a machine
that changes much from one round to the next spreads the samples of every build out alike, and that makes the test
slower to call a difference, never quicker.

To see what the harness makes of two measurements of the same build, give `compare` that build under two labels. With
1 in 100 as the level, about one line in a hundred should claim a difference that is not there. More than that, and
the machine was not the same for both: something else was running that did not treat the two alike. Cold starts are
the exception. The two labels are the same files, a launch leaves more behind than emptying the standby list takes
away, and the label whose turn comes right after the other's has fewer hard page faults for it.

Results that `run` produced can be put side by side with `report` when they come from the same machine and the same
session; check the "Test machine" section of the report, which flags any difference between them. For numbers you
intend to publish, use `compare`, leave the machine alone meanwhile, and use the default iteration counts.
