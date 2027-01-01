# Peek — module verification profile

## Module facts

**PT module**: `Peek` (file previewer activated on Ctrl+Space with Explorer file selected)
**Source**: `<PT-repo>\src\modules\peek\` (PT repo)
**Settings file**: `%LOCALAPPDATA%\Microsoft\PowerToys\Peek\settings.json`
**Logs**: `%LOCALAPPDATA%\Microsoft\PowerToys\Peek\Logs\v<ver>\log_<date>.log`
**Exes**: `%LOCALAPPDATA%\PowerToys\WinUI3Apps\PowerToys.Peek.UI.exe`
**Default hotkey**: `Ctrl+Space` (modifiers=`ctrl`, code=32; see `settings.json` → `ActivationShortcut`)
**Named Event**: `Local\ShowPeekEvent` (friendly name: `Peek.Show` in `pt-shared-events.ps1` catalog)
**DSC resource**: `Microsoft.PowerToys/PeekSettings`

## Entry paths

### 1. CLI back-door — fastest, no Explorer needed
```powershell
# MUST run non-elevated (see the elevation warning below) — from an elevated agent shell use:
#   . "$skill\scripts\pt-admin-probe.ps1"; Start-PtNonElevated -Exe $peekExe -Arguments '"<file>"'
Start-Process "$env:LOCALAPPDATA\PowerToys\WinUI3Apps\PowerToys.Peek.UI.exe" -ArgumentList '"<file>"'
```

Use a single path to test preview rendering, opening the default app and CLI path handling.
For arrow-key navigation, pass multiple paths in one invocation with
`-ArgumentList '"<file1>" "<file2>"'`. Peek cycles through the valid paths in argument order.

> **⚠️ ELEVATION — launch Peek NON-ELEVATED for previewer tests.** If you `Start-Process` the exe
> from an **elevated** agent shell, Peek runs at high IL and its **WebView2** host fails to
> initialize: `BrowserControl.xaml.cs::PreviewWV2_Loaded` logs *"WebView2 loading failed. Object
> reference not set to an instance of an object."* and the dev/text, **markdown, PDF and HTML**
> previews spin forever on the "Busy" `ProgressBar` (only the non-WebView2 **image** previewer works).
> This is **not** a product bug — a real user's Peek is spawned non-elevated by the runner. Launch it
> the same way for CLI tests via `Start-PtNonElevated -Exe <peekExe> -Arguments '"<file>"'`
> (`scripts/pt-admin-probe.ps1`), and confirm medium IL with `Test-ProcessElevated`. Verified 2026-07-07
> on 0.100.1.0: elevated → NRE + endless Busy; non-elevated → `PreviewBrowser` + `RootWebArea` render.
> The Shell-COM + Ctrl+Space path (entry-path 2) already spawns Peek non-elevated via the runner.

For explicitly requested concurrent CLI sessions, track each test-started process/window
separately; opening another file this way is not navigation in the existing window.

### 2. Shell.Application COM + Ctrl+Space — Explorer-driven, supports navigation
The CLI process exits when you close Peek. Use Explorer for tests that reopen the same
Peek instance or depend on the Explorer selection.

```powershell
# Dot-source helpers first
. "$skill\scripts\pt-explorer.ps1"
. "$skill\scripts\pt-sendinput-chord.ps1"

# Set up multi-file selection in Explorer + trigger Peek in one call:
$peekHwnd = Invoke-PtPeekWithExplorerSelection `
    -FolderPath 'D:\fixtures' `
    -FileNames 'test-markdown.md','test-html.html','test-source.cs'

# Now Peek is open over a 3-file IShellItemArray. Test:
winapp ui invoke 'PinButton' -w $peekHwnd        # pin
# (move window via SetWindowPos)
Send-PtChord -Key 0x27                           # Right arrow → switch file
# verify the pinned position stuck
```

**Use for**: pin behavior, multi-file navigation and file switching. Use only the owned
Explorer selection required by the checklist; folder contents and selected files are not
interchangeable navigation scopes.

**Requires**: interactive desktop session (`Test-PtInteractiveDesktop` must show both `ForegroundOk=True` and `ShellComOk=True`).

### 3. Named Event signal — quick smoke
```powershell
Invoke-PtSharedEvent -Name 'Peek.Show'
```
Wakes the resident Peek process (different from CLI back-door — respects current Explorer foreground selection). Used by some framework tests for the "Peek is enabled and listening" assertion.

### Keyboard and window operations within an opened preview

Use `Assert-PtForegroundOrAbort` on the exact preview HWND before guarded `Send-PtChord`.
Enter opens the default app. Right/Left navigates the items from Explorer or the CLI.
Escape closes through the normal handler. These keyboard paths are not UIA locators,
and clicking a button does not prove a key binding.
For pin-placement checks, move only an owned Peek window and record its bounds before
switching files. Close gracefully and reopen through the same Explorer route to test
placement persistence; process termination bypasses the pin-save handler.

## UI state-transition map

Source-derived lifecycle for one owned Peek instance. **Not running** means that instance
has exited. **Resident hidden** means its process remains available with no visible preview;
the HWND may not yet have been created on first activation. **Preview** has an explicit
Explorer-driven or CLI origin, which determines navigation and close behavior. Pin state
is an independent property, not a duplicate set of states.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Not running | Runner starts its resident Peek instance | Resident hidden | Identified resident process available; no visible preview window. |
| Not running | Launch the CLI with one or more valid owned paths and wait for the preview to load | Preview | New CLI process and visible preview HWND for the first valid path. The process exits on close. |
| Resident hidden | Activate with a valid Explorer selection | Preview | Resident preview HWND becomes visible with file title and title-bar controls. |
| Preview | Right/Left in Explorer-driven mode; navigation completes | Preview | Same window and navigation/title controls remain; selected file identity is read independently. |
| Preview | Right/Left in CLI mode with multiple valid paths | Preview | The same window shows the next or previous item in argument order, wrapping at either end. |
| Preview | Toggle Pin/Unpin | Preview | Same title bar with the current pin tooltip/icon; placement behavior is a separate observation. |
| Preview | Reactivate resident mode with a different single selected item | Preview | Existing window is initialized for the new item and activated, not replaced by a CLI instance. |
| Preview | Reactivate resident mode without a different single selected item | Resident hidden | Visible preview hides; original resident process remains. |
| Preview | Normal close/Escape in resident mode | Resident hidden | Preview hidden after teardown; original process still available for reopening. |
| Preview | Normal close/Escape in CLI mode | Not running | CLI process exits through its exit-after-close path. |

Source: `src\modules\peek\Peek.UI\PeekXAML\App.xaml.cs` (`OnLaunched`, `OnShowPeek`);
`PeekXAML\MainWindow.xaml.cs` (`Toggle`, `Initialize`, `Uninitialize`,
`AppWindow_Closing`, `IsNewSingleSelectedItem`); `MainWindowViewModel.cs`
(`InitializeFromExplorer`, `InitializeFromCli`, `InitializeFromCliPaths`, `Navigate`); and
`PeekXAML\Views\TitleBar.xaml.cs` (`Pin`).
Observe visibility and process lifetime separately. If CloseAfterLosingFocus is enabled,
deactivation uses the same teardown path and origin-specific lifetime as normal close.
CLI and resident instances are tracked independently; an unrelated Peek process does
not satisfy another instance's hidden/exited landmark.

## Control locator and interaction index

English labels/purposes are reader aids; use `Invoke-PtWinApp` to inspect the exact HWND
and match its current UIA type, Name, AutomationId and supported pattern. Named XAML controls
below are candidates to confirm in the tree; source card names and `x:Uid` values are not
automatically UIA IDs. `>` describes scoped search, not executable CSS.
Resolve the actual Peek preview, not the PinButton teaching-tip `PopupHost`.

**Peek window.** Use Explorer for selection and pin persistence tests.
The default-app caption depends on file association; narrow layouts can hide its text
or the entire button. Do not invoke a stale ID after switching files.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Open with default app | Preview title bar > Button `LaunchAppButton`, with current app-specific accessible Name/tooltip. | Invoke once for the owned file. Observe the correct associated app/document separately; this does not prove the Enter route. |
| Pin / Unpin | Same preview title bar > Button `PinButton`, with current Pin/Unpin tooltip. | Read the current state/tooltip, then invoke if a change is required. Observe placement independently when switching or reopening. |
| Close | Same preview HWND > native caption Close Button; resolve its current Name/ID (`CloseButton` in prior observations). | Invoke the supported close action. Use guarded Escape separately when the checklist requires it; do not kill the process to simulate close. |

**Settings window.** Open Peek Settings and preserve the activation mode and original
binding. Enablement and customized-shortcut mode are prerequisites for the shortcut editor,
not extra named states.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Activation shortcut | Peek Settings > `ActivationShortcut` card > scoped Edit Button; then the current shortcut dialog's Save/Cancel buttons. | Use the [shared shortcut recorder](../guides/shortcut-recorder.md). Save commits; Cancel discards. Exercise new and old chords before restart, then restore the original binding. |

## How to observe the results

- **Preview content:** inspect the type-specific surface: `ImagePreview` for images,
  `PreviewBrowser`/WebView content for text, code, Markdown, PDF or HTML as applicable,
  archive entries for ZIP, and File-Type/Size/Date for unsupported input. Prefer a known
  fixture marker in UIA over OCR; a present container alone is not rendered-content proof.
- **Open with:** identify the associated app window and the requested file. An existing
  app may reuse a process or tab, so a PID difference alone is insufficient.
- **Pin/Unpin:** record physical bounds and pin state across file switching and graceful
  close/reopen. Keep pinned persistence and unpinned/default-placement checks separate.
- **Navigation:** read each file identity/title and selection count after Right/Left,
  including wrapping at either end. Compare CLI previews with the valid paths supplied
  in that invocation. For Explorer, check the folder contents for a single selection
  or the selected items for a multi-file selection.
- **Concurrent CLI previews:** retain each owned process/window identity and file association;
  read errors/logs for each session rather than assuming multiple windows share one resident.
- **Shortcut editing:** distinguish saved `ActivationShortcut`, actual new/old chord behavior
  and explicit restart persistence. A Named Event cannot establish binding recognition.

The checklist owns test inputs and expected outcomes. Preserve discoveries in run artifacts;
do not automatically add catalog rows during verification.

## Troubleshooting

If CLI navigation appears stuck, check that Peek received at least two valid paths in
the same call. For pin or selection tests, try entry-path 2 before marking the test BLOCKED.

If the agent tried Shell COM + Ctrl+Space and got `GetForegroundWindow()=0` + `SendInput → ACCESS_DENIED (5)` → **environment**, not framework. The session has no attached input desktop (RDP minimized, screen locked, screensaver). See `SKILL.md` pitfall #7 and `references/guides/environment-setup.md`. Mark BLK-ENV with mitigation citation.

Module quirks that mislead driving:
- **Elevated Peek breaks WebView2 previews.** Launching `Peek.UI.exe` from an elevated shell → high-IL Peek → `PreviewWV2_Loaded` NRE + endless "Busy" for dev/md/PDF/HTML (image still works). Launch **non-elevated** (`Start-PtNonElevated`); NOT a product bug. See entry-path 1 warning.
- **A direct JSON edit is not the shortcut-recorder path.** Use the shipped Settings UI and observe real binding behavior before restarting. Only a separately specified full-restart persistence case uses the shared [Restart-PtRunner contract](../guides/module-lifecycle.md#full-powertoys-restart); a restart cannot conceal a failed immediate binding update.
- **PinButton spawns a `PopupHost` teaching-tip** (~192x63) that surfaces first in `list-windows`. Match by title suffix `- Peek`, or cache the Peek HWND before invoking PinButton.
- **Win11 Notepad tabs/session-restore** muddy open-with-default tests: spawned Notepad restores prior tabs. Match the opened document's title explicitly, with or without its extension: Notepad 11.2605 shows `"<name>.txt - Notepad"` even when File Explorer hides extensions, while earlier builds show `"<name> - Notepad"`.
- **Don't `Stop-Process PowerToys.Peek.UI`** to close between iterations — bypasses the pin-save handler. Use Esc / `winapp ui invoke CloseButton`.
- Don't OCR when UIA exposes `ImagePreview`/`PreviewBrowser`/`PinButton`.

## Fixtures and restoration

### Fixture files

Put these in a workspace `fixtures/` folder before starting:
- `small-image.png` (any 200x150 PNG)
- `Program.cs` (any C# file)
- `readme.md` (markdown with H1 + bold + bullet list)
- `test-pdf.pdf` (PDF with embedded text "PDF_FIXTURE_OK" + "PDF_MARKER_42")
- `page.html` (HTML with `<h1>` containing "HTMLPEEKMARKER")
- `archive.zip` (zip containing 1 small text file)
- `unsupported.xyz` (any small binary)
- 3 differently-sized images for the pin-position tests (e.g. 320x240, 800x600, 1920x1080)

## References

- `src\modules\peek\Peek.UI\PeekXAML\Views\TitleBar.xaml` — LaunchAppButton, Enter accelerator, PinButton and width-dependent visibility.
- `src\settings-ui\Settings.UI\SettingsXAML\Views\PeekPage.xaml` — activation mode, shortcut visibility and Settings card scopes.
- `src\modules\peek\Peek.UI\PeekXAML\App.xaml.cs` — `TryHandleCliLaunch` collects valid paths. `OnShowPeek` passes `_launchedFromCli` to `MainWindow.Toggle` as `exitAfterClose`.
- `src\modules\peek\Peek.UI\PeekXAML\MainWindow.xaml.cs` — `Uninitialize` exits the process when `_exitAfterClose` is set.
- `src\modules\peek\Peek.UI\MainWindowViewModel.cs` — `InitializeFromCliPaths` builds the item list. `AttemptPreviousNavigation` and `AttemptNextNavigation` call `Navigate`.
- `src\common\interop\shared_constants.h` — `ShowPeekEvent` name.
