# File Locksmith — module verification profile

## Module facts

**PT module**: `File Locksmith` (shows which processes are using selected files/dirs and lets you kill them)
**Source**: `<PT-repo>\src\modules\FileLocksmith\` (PT repo)
**Settings file (module)**: `%LOCALAPPDATA%\Microsoft\PowerToys\File Locksmith\settings.json` (`{"properties":{"bool_show_extended_menu":{...}}}`) and `file-locksmith-settings.json` (`{"showInExtendedContextMenu":bool}`)
**Enable flag**: `%LOCALAPPDATA%\Microsoft\PowerToys\settings.json` → `enabled."File Locksmith"` (general settings; runner-owned; **read-only for verification** — flip enable/disable via the Settings-UI toggle)
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\File Locksmith\FileLocksmithUI\Logs\…`
**Exes**: UI = `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.FileLocksmithUI.exe`; CLI = `%LOCALAPPDATA%\PowerToys\FileLocksmithCLI.exe`
**Context menu**: Win11 packaged `IExplorerCommand` CLSID `{AAF1E27D-4976-49C2-8895-AAFA743C0A7E}` (sparse pkg `Microsoft.PowerToys.FileLocksmithContextMenu`); legacy `FileLocksmithExt.dll`. Caption resource = "What's using this file?".
**Named Event / DSC**: no Named Event. DSC resource `microsoft.powertoys.FileLocksmith.settings` exists (controls module settings, not the master enable flag).
**No global hotkey** — entry is the Explorer context menu only.

## Entry paths

**Context-menu routing (File Locksmith-specific):** appears on a **selected file OR a selected folder**
(verified both) — but **NOT** on the folder-background menu. Select the file/folder first
(`Select-PtExplorerFiles`, Shell COM) then open its menu with `Open-PtExplorerContextMenu -FileName <f>`
(see `references/guides/explorer-context-menu-flow.md`). Verified visible caption:
**`Unlock with File Locksmith`** (the resource string "What's using this file?" is not what renders).
Confirm at runtime with `Get-PtContextMenuItems`.

### 1. `FileLocksmithCLI.exe` — engine path without Explorer
Accepts paths as args; `--json`, `--kill`, `--wait`, `--timeout`. Uses the **same** `find_processes_recursive` engine as the UI.
```powershell
$cli = "$env:LOCALAPPDATA\PowerToys\FileLocksmithCLI.exe"
& $cli "<file|dir|drive>" --json | ConvertFrom-Json   # {processes:[{pid,name,user,files[]}]}
& $cli "<path>" --kill                                  # terminate lockers (== End task)
```
Detection = open **File handles** + **loaded modules** under the path (exact file, exact dir, dir-prefix recursive). `FileLocksmith.cpp:18-113`.
Use owned fixtures and identify their locking processes independently. The CLI shares the
product engine; it is not an independent oracle for that engine's correctness. Do not use
`--kill` unless every affected locker is test-owned and authorized to terminate.

### 2. `last-run.log` IPC + launch UI — exercises the REAL UI code path
The context-menu handler writes selected paths to `…\File Locksmith\last-run.log` then launches the UI; the UI reads them in `MainViewModel()` ctor. Reproduce it:
```powershell
# UTF-16LE, each path + WCHAR \n, trailing empty-line terminator, NO BOM
function Write-LastRun([string[]]$Paths){
  $f="$env:LOCALAPPDATA\Microsoft\PowerToys\File Locksmith\last-run.log"; $ms=[IO.MemoryStream]::new()
  foreach($p in $Paths){$b=[Text.Encoding]::Unicode.GetBytes($p);$ms.Write($b,0,$b.Length);$n=[Text.Encoding]::Unicode.GetBytes("`n");$ms.Write($n,0,$n.Length)}
  $n=[Text.Encoding]::Unicode.GetBytes("`n");$ms.Write($n,0,$n.Length);[IO.File]::WriteAllBytes($f,$ms.ToArray())
}
Write-LastRun @("C:\path\to\file"); Start-Process "$env:LOCALAPPDATA\PowerToys\WinUI3Apps\PowerToys.FileLocksmithUI.exe"
```
Source: `ExplorerCommand.cpp:182-227`, `dllmain.cpp:94-159`, `IPC.cpp`, `NativeMethods.cpp:62-97`.

Preserve the original `last-run.log` bytes/existence before this explicit IPC fixture and
restore them afterward. A direct IPC launch is not evidence of Explorer menu wiring.
The same entry accepts a file, directory or drive root; choose the scope required by the
checklist rather than treating every scan as a different UI control.

### 3. Explorer menu and integrity-specific launch
For menu claims, use the real selected-file/folder menu described below. For non-elevated
coverage from an elevated shell, use `Start-PtNonElevated` and verify the resulting integrity.
Elevated coverage requires separately authorized consent and a known target; ordinary
scope does not authorize clicking through UAC.

### Real right-click verification — works on an unlocked desktop

**Use the shared flow: `references/guides/explorer-context-menu-flow.md` + `scripts/pt-explorer.ps1`.** FL's shipped caption is **"Unlock with File Locksmith"** (not the checklist's "What's using this file?"). The disable-removes-menu item is behaviorally verifiable; `GetState` re-reads `enabled."File Locksmith"` live (no Explorer restart). The right-click test needs an unlocked interactive desktop (idle auto-lock → `GetForegroundWindow()=0` → BLK-ENV).
```powershell
. "$skill\scripts\pt-explorer.ps1"
$menu = Open-PtExplorerContextMenu -ExplorerHwnd $hwnd -FileName 'target.txt'   # synthetic right-click (+retry)
(Get-PtContextMenuItems -MenuHwnd $menu) -contains 'Unlock with File Locksmith'  # true enabled / false disabled
Invoke-PtContextMenuItem -MenuHwnd $menu -ItemName 'Unlock with File Locksmith'  # launches PowerToys.FileLocksmithUI.exe (non-elevated)
```
- Don't expect `Shell.Application.Verbs()` to show the FL entry — Win11 packaged command, invisible to classic verbs. Don't kill by name (`Stop-Process -Id <pid>`). For the disable test, flip enable/disable with `Set-PtModuleEnabledViaSettingsUI -PageTag FileLocksmith` and **restore the original enabled value**; close only the UI/Settings windows created by the test.

## UI state-transition map

Source-derived routes for one File Locksmith scan window. **Closed** means that window
is absent, not that the module is disabled. **Results** is the scan-complete surface,
including its empty-list presentation. Integrity is a property of the identified process,
not a separate copy of every UI state.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Closed | Launch the UI through the selected-path route; page Loaded starts its scan | Scanning | Exact File Locksmith HWND with active loading indicator; process-list area hidden. |
| Scanning | `LoadProcessesAsync` completes | Results | Loading indicator inactive; `ProcessesListView` or the empty-list message is visible. |
| Scanning | Close the owned window | Closed | Original HWND absent; do not assume pending work or fixtures were restored. |
| Results | Reload | Scanning | Loading indicator active again; result area hidden during the new scan. |
| Results | End task or an external owned-locker exit is handled | Results | Same scan window; watcher updates the list/empty presentation without requiring Reload. Verify actual process exit separately. |
| Results | Authorized Restart as administrator launches the replacement successfully | Scanning | New elevated process/window begins loading; original process exits. Re-resolve PID/start time/HWND. |
| Results | Elevation consent is cancelled or relaunch fails | Results | Original non-elevated process/window remains; no elevated replacement established. |
| Results | Close the owned window | Closed | Original HWND absent. |

Source: `src\modules\FileLocksmith\FileLocksmithUI\ViewModels\MainViewModel.cs`
(`LoadProcessesAsync`, `EndTask`, `WatchProcess`, `RestartElevated`);
`FileLocksmithXAML\Views\MainPage.xaml` (Loaded command, loading/list visibility);
`FileLocksmithXAML\MainWindow.xaml.cs` (integrity-specific title); and
`FileLocksmithLibInterop\NativeMethods.cpp` (`StartAsElevated`).
The elevation row requires actual replacement-window readiness, not merely a launch
return value. Do not equate an empty view with a correct scan, or a removed row with
successful termination; those are independent observations.

## Control locator and interaction index

Use `Invoke-PtWinApp` on the exact window/menu HWND. English labels are examples, not
locale-independent selectors; confirm current Name, type, AutomationId and supported
pattern. Source card/control names are anchors to verify in the tree, not guaranteed IDs.
`x:Uid` is not a selector and `>` means scoped search, not executable CSS.
Never reuse a generated `btn-…` or list-row identifier after refresh/scroll.

**Settings and Explorer.**

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| File Locksmith - enable switch | File Locksmith Settings page > enable card with the localized module label > its toggle. | Use `Set-PtModuleEnabledViaSettingsUI -PageTag FileLocksmith -EnabledKey 'File Locksmith' -Enabled <bool>`. Read state first and restore the original value; inspect Explorer separately. |
| Unlock with File Locksmith | Fresh selected-file/folder Explorer menu > MenuItem with the observed localized caption. | Invoke with `Invoke-PtContextMenuItem`; identify the launched UI. Do not substitute the historical resource wording "What's using this file?" or a background-menu entry. |

**File Locksmith window.** Confirm `File Locksmith` versus `Administrator: File Locksmith`
and actual process integrity. Wait for the scan/list readiness before locating row actions.
Match a row to the owned locker's PID, not just a repeated executable name.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Reload | Main page top-right action region > Button `AutomationId=ReloadBtn`, with current Reload Name/tooltip. | Invoke to rescan; wait for completion before reading rows. Distinguish this from the additional empty-state reload button. |
| Process list - scroll | Main page > ListView `ProcessesListView`, confirmed at runtime. | Use supported Scroll/ScrollItem patterns, or the scoped `winapp ui scroll` command. Virtualized rows must be re-resolved after scrolling. |
| End task | `ProcessesListView` > row matched to the owned locker > Button containing the localized End task label, not the label Text itself. | Expand row details if needed to confirm PID; invoke once for that owned locker. Verify exact PID exit and row removal separately. |
| Restart as administrator | Main page action region > Button `RestartAsAdminBtn` with the current shield tooltip. | Only exposed in the non-elevated UI. Invoke only with explicit elevation authorization; re-resolve the new process/window after consent. |

## How to observe the results

- **Scan inputs:** the header path-label Button (historically `btn-<pathname>-…`) opens
  the selected-paths dialog. Its contents identify inputs, not detected lockers.
- **Detection:** compare displayed ListItems/PIDs with independently established file-handle
  or loaded-module relationships for the selected file, directory tree or drive. A large
  list has no fixed expected count; retain CLI errors separately from GUI observations.
- **End task / external exit:** observe exact PID/start-time termination, `WatchProcess`
  row removal and the empty state. External exit must be observed without Reload.
- **Reload:** record the new owned locker's identity before rescanning, then identify its
  row afterward; a completed Invoke does not prove discovery.
- **Scrolling:** observe both the list's movement and the UI's process liveness/responsiveness.
  A missing offscreen row may be virtualized, not absent.
- **Elevation:** use the independently observed worker/target integrity and the semantics
  below; a shield icon or window title alone is not proof of scan privileges.
- **Menu enablement:** read the real menu and the enabled/registration evidence separately.
  The gate below explains dynamic hiding, not whether a rendered menu was inspected.

The checklist supplies fixture values and expected results. New selectors and limitations
belong in the run artifacts until a separate profile-maintenance task.

### Elevation semantics (non-elevated FL visibility)

A medium-IL File Locksmith can't `DuplicateHandle`/read modules of higher-integrity processes, so the **elevated PowerToys.exe runner is invisible** to a non-elevated FL and **visible** to an elevated FL (which also calls `SetDebugPrivilege`, `App.xaml.cs:53-61`). For both scans, use the directory containing the verified Runner executable; a per-user install may be under `%LOCALAPPDATA%\PowerToys` rather than `Program Files`.

### Context-menu disable gate

`GetEnabled()` reads general `enabled."File Locksmith"` (`Settings.cpp:53-77`). When false: Win11 `GetState→ECS_HIDDEN` (`dllmain.cpp:81-84`); legacy `QueryContextMenu→E_FAIL` (`ExplorerCommand.cpp:116-119`). Disabling does NOT unregister the sparse package (stays `Status Ok`) — the entry is hidden dynamically. The packaged `IExplorerCommand` is **not** enumerable via Shell `Verbs()` and **not** `CoCreate`-able from a non-Explorer host (`REGDB_E_CLASSNOTREGISTERED`), so the pixel-level render is the only un-automatable bit (`BLK-VISUAL-RENDER` if you need it).

## Troubleshooting
- **Nested timeouts**: a `winapp wait-for --timeout` is in milliseconds, while
  `Invoke-PtWinApp -TimeoutSeconds` bounds the whole CLI process. Keep the outer timeout
  longer than the requested wait, particularly for a drive scan; otherwise the wrapper
  terminates the observer before its own wait expires. Record this as a driver error,
  not a File Locksmith crash.
- **Fixture and shell readiness**: wait for the actual drive row after navigating an owned
  Explorer window to This PC; the namespace can become current before its items populate.
  Record installer PID/start-time liveness again when collecting scan results. An early
  image/module oracle alone cannot distinguish an empty scan from a fixture that exited.
- **Menu tiers**: if a settled directory menu lacks the entry, record that observation and
  try the real Show more options menu. Keep the two tier results separate; successful
  classic-menu launch does not prove modern-menu presence.
- **Medium-worker cleanup returning to an elevated caller**: use the current `Remove-PtExplorerFixture`,
  which restores the pointer before closing the owned Explorer, followed by exact desktop comparison.
  Do not close the last ordinary window, reactivate an elevated Terminal, and only then attempt
  `SetCursorPos`. A successful file scan is separate from a failed cleanup; preserve both outcomes.
- **A disappearing UI is not necessarily a stale selector**: correlate the exact PID/start time with
  Application Error/WER before repeating inspection. An interop access violation is a product failure,
  not readiness to poll indefinitely; retain the faulting module/code and restore owned resources.
- **Don't BLOCK the lock-detection / End-task / scroll-doesn't-crash items as "needs a real installer / right-click"** — both the CLI and the `last-run.log`+UI back-door fully drive them with any locked file. The context menu literally just writes `last-run.log` + launches the same exe.
- **Launching the UI from an elevated shell makes it elevated** (title "Administrator: …") and hides the `RestartAsAdminBtn`. For non-elevated coverage, launch via a **scheduled task with `-RunLevel Limited` / LogonType Interactive** — it lands on the user's desktop at medium IL.
- **Reload is an Invoke/command action, not a text edit.** Resolve the Reload button in its action region rather than applying `set-value`.

### Recorder and borrowed-Settings caveats

Check the actual loaded shell helper before driving: legacy `pt-explorer.ps1`
functions still contain direct `winapp ui` calls. An ambient attempt alone does not record
those native calls. Route them through `Invoke-PtWinApp`, retain the executed adapter source
and actual executable identity, and verify that nested commands appear in the journal.
Do not reconstruct missing commands after the run.

The Settings snapshot helper compares scroll percentages exactly. A provider may return
the float32-quantized form of a previously captured double after `SetScrollPercent`, causing
a false restoration timeout. Preserve the original snapshot and both raw values; only use
a documented precision-aware comparison when the values actually agree at that provider
precision and all other captured state matches. Never round away an arbitrary scroll
displacement or change the baseline to make cleanup pass.

## Fixtures and restoration

### Elevated Runner fixture

For the visibility pair, use an already elevated test shell. Identify the installed Runner in the current
session by executable path, PID, start time and elevation before deciding how to prepare it.

- **Already elevated:** use that Runner for both scans and leave it running.
- **Non-elevated:** close it through its tray only in a disposable session where the caller authorizes
  leaving PowerToys stopped and no user work will be lost. Verify that process exited before starting
  the test Runner. Otherwise leave it untouched and mark the dependent check `BLK-ENV`.
- **No Runner running:** start the installed `PowerToys.exe` from the elevated shell. Record the new
  process identity, verify it is elevated and keep it alive through the last applicable visibility check.

Do not force a shutdown or change the persistent elevation setting. If setup requires human consent,
mark the dependent check `BLK-ENV` for unattended execution. In cleanup, even if a scan failed, close
only the test-started Runner through its tray and verify that process exited.

### Fixture files

None pre-canned. Create a temp file and lock it with a helper process (pwsh holding `File.Open(path, OpenOrCreate, Read, ReadWrite)` so multiple lockers coexist).

For the installer-entry case, record the owned installer processes and their executable,
module and file-handle relationships before inspecting the result. `find_processes_recursive`
matches handles and loaded modules to the selected path, not the installer's entire process
tree. A separate out-of-process `wixstdba.exe` does not imply a second row for the installer
image. Do not infer expected lockers from File Locksmith's own list, or equate an unavailable
CLI scan with a successful independent oracle; retain CLI failures separately from UI results.

### External locker lifetime

For external-exit auto-removal, close only an independently identified, owned locker and
observe File Locksmith without pressing Reload. This is fixture/process control, not a
File Locksmith control; do not terminate arbitrary processes discovered by a drive scan.

## References
- `src\modules\FileLocksmith\FileLocksmithUI\FileLocksmithXAML\Views\MainPage.xaml` — explicit `ReloadBtn`, row-scoped End task, virtualized list and selected-path dialog.
- `FileLocksmithLibInterop\FileLocksmith.cpp:18-113` — `find_processes_recursive` (handles + modules, recursive).
- `FileLocksmithLibInterop\NativeMethods.cpp:62-140` — `ReadPathsFromFile`, `StartAsElevated` (runas/--elevated).
- `FileLocksmithLib\IPC.cpp`, `Constants.h` — last-run.log format/path.
- `FileLocksmithUI\…\MainViewModel.cs:80-183` — load/EndTask/WatchProcess/RestartElevated.
- `FileLocksmithUI\…\MainPage.xaml` — control layout + RestartAsAdminBtn visibility.
- `FileLocksmithExt\ExplorerCommand.cpp`, `FileLocksmithContextMenu\dllmain.cpp`, `FileLocksmithLib\Settings.cpp` — enable gate.
