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
**Lifecycle**: `Resident` for Runner activation; direct CLI instances are `OnDemand` and exit after normal close.

## Entry paths

### 1. CLI back-door — fastest, no Explorer needed
```powershell
# MUST run non-elevated (see the elevation warning below) — from an elevated agent shell use:
#   . "$skill\scripts\pt-admin-probe.ps1"; Start-PtNonElevated -Exe $peekExe -Arguments '"<file>"'
Start-Process "$env:LOCALAPPDATA\PowerToys\WinUI3Apps\PowerToys.Peek.UI.exe" -ArgumentList '"<file>"'
```
**Source**: `Peek.UI\PeekXAML\App.xaml.cs`, `OnLaunched` / `TryHandleCliLaunch` — only
`--runner-pid <integer>` selects Runner mode. Other arguments are resolved as file or directory
paths; invalid paths are logged and skipped, and no valid paths exits with the invalid-arguments
code. One valid path creates `SelectedItemByPath`; several create `SelectedItemsByPaths`, preserving
argument order. CLI sets exit-after-close and bypasses the hotkey and Explorer selection.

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

**Cannot use for**: Explorer selection synchronization, hotkey recognition, focus recovery, or
resident pin-state-across-reopen tests. Current `MainWindowViewModel` supports multi-path CLI
navigation; it does not synchronize those paths back to Explorer. Launching the executable is
**not headless**: it creates a real window and requires an owned isolated desktop.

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
placement retention in the resident instance; process termination loses that state.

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
| Preview | Right/Left in CLI mode | Preview | The same window cycles through valid paths in argument order, wrapping at either end. One path wraps to itself. No Explorer selection write. |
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
  Pin is held by the resident title bar; do not infer cross-process or on-disk persistence.
  Unpinned switching resizes around Peek's center when Peek owns foreground, clamped to
  the monitor work area. Reopening resets the first-placement decision to monitor centering.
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

### Layered coverage and retained witnesses

Build `Peek.UI.UnitTests` with
`tools\build\build.cmd -Path src\modules\peek\Peek.UI.UnitTests -Platform x64 -Configuration Debug`,
then run `x64\Debug\tests\Peek.UI.UnitTests\net11.0-windows10.0.26100.0\Peek.UI.UnitTests.exe
--report-trx`. This is a noninteractive source-linked rules suite: it compiles the shipped
view-model, neighbor query/list and placement implementation with test-only Shell, dispatcher,
timer, resource and native-window adapters. It proves decisions and requested side effects,
not actual COM, keyboard timing, HWND placement, pin binding, rendering or focus.
`Peek.Common.UnitTests` already covers CLI classification (including numeric filenames and invalid
Runner argument shapes); this does not prove `App` path validation, activation or process exit.
`Peek.FilePreviewer.UnitTests.PreviewerFactoryTests` references the actual previewer assembly and
uses owned temporary fixtures. Its non-window WinAppSDK initialization permits real previewer
constructors; only unsupported-preview XAML construction is substituted at a narrow internal
factory boundary. Run the existing `PowerToys.Peek.FilePreviewer.UnitTests.exe` after building that
project. Format choice and browser Error signaling are not proof that the live preview control
replaced the failed renderer or rendered metadata.

The tables keep the live troubleshooting route even where a lower layer proves part of the
claim. Test names are in `Peek.UI.UnitTests` unless qualified otherwise. No desktop witness is
replaced by routing alone. The routine manual checklist contains **1 scenario / 1 assertion**;
**17 assertions are assigned to the automated layers below**, not repeated manually. The original
18 IDs remain the coverage denominator. Only shortcut rebinding remains a routine gap. Actual
unsupported metadata/concurrent CLI ownership are desktop probes. Document preparation is a
lower-layer contract; a matching live pass of each PDF/HTML phase is required to replace its
manual rendering observation.

### Manual-work substitution gate

This is a release-work allocation rule, **not a run result or automatic waiver**. Apply it
per assertion before omitting duplicate manual execution:

1. Archive the exact product/test commit, build configuration, test and product binary hashes,
   fixtures/assets, OS/build, architecture, DPI/work-area/monitor scope, locale, and CLI version.
   The binaries under verification and the mapped tests must match that revision and target
   platform; a checkout SHA without build provenance does not suffice. Do not reuse another
   revision's desktop pass, an installed unrelated binary, a different architecture/OS result,
   or source inspection as execution evidence. Requalify after relevant source/fixture changes.
2. Link passing TRX **and assertion-bearing logs/captures** for every mapped desktop phase and
   relevant lower test/row, not merely a green suite total. Code/image visual comparisons must
   actually execute with the supported configured platform, unchanged goldens and thresholds:
   ordinary-local `IsInPipeline == false` skips are **not** rendered-content evidence. Capture
   actual text/gutter/syntax scores, ZIP tree/bytes, native bounds, Pin tooltips, process identities,
   Shell scope/focus or associated-document identities as required by the mapping. A passing
   method with a disabled/absent phase does not qualify.
3. Use a standard-user approved desktop with lifecycle/restoration evidence. The real Explorer
   activation/focus recovery and distinct multi-selection phase remain in the desktop journey;
   pure view-model tests, direct CLI or Named Events cannot replace them. Pin tooltip/locale,
   OS association and display preconditions must match the test. Do not change settings or
   interrupt a borrowed session to manufacture evidence.
4. Account for **all 18 stable assertion IDs**: one routine observation from the checklist,
   and seventeen automated assertions below. The shared parser imports only the routine **1/1**,
   so its green report alone is **not complete Peek coverage**; link the per-ID automated
   evidence ledger. Missing, skipped, wrong-platform/revision or non-observing evidence means
   **not verified**. Obtain matching evidence or report the gap open; do not convert covered
   checks into mandatory manual repetition. Failed automated evidence remains failed until
   investigated, not silently erased by a manual observation. No shared parser/report rule
   is changed here.

The following preserve original scenario/assertion IDs, automated proof and **optional diagnostic
recipes** (`[ADMIN: NO]`). Recipes retain useful actions/UIA knowledge; they are not required
fallbacks, additional release checkboxes or a rule that restores the old manual workload when
test evidence is missing. Do not equate an implemented test with an observed pass.

| Stable scenario → assertion ID | Assertion-bearing automated proof | Optional diagnostic recipe, not routine manual work |
|---|---|---|
| `PEEK-TEXT` → `PEEK-TEXT.behavior` | `PeekFilePreviewTests.TestSwitchFilesWithArrowKeys` → `AssertCodeContentRegion`: actual shipped C++ WebView text, separate line-number gutter and syntax-color gates, not just Loaded; plus `WebPreviewContentContractTests.CppPreview_PassesPeekOptionsToShippedEditorBootstrap`, `CppPreview_PreservesUtf8AndMarkupAsEditorData`, `.cpp` row of `BrowserLoad_PublishesGeneratedContentAndModeWithoutClaimingDomLoaded`, and all `PeekCodeCueContractTests` rejection controls. | Peek a source/dev file (e.g. `Program.cs`); observe actual code with syntax highlighting and line numbers, not raw/plain or blank content. Keep marker/content evidence, not only title/container. |
| `PEEK-MARKDOWN` → `PEEK-MARKDOWN.behavior` | `MarkdownPreview_UsesConfiguredPipelineAndWritesSemanticHtml` and the `.md` row of `BrowserLoad_PublishesGeneratedContentAndModeWithoutClaimingDomLoaded` execute Peek's shipped preparation/publication: H1/H2, strong, ordered bullet contents, escaping, code and shipped heading/bold styles. The shared desktop journey's `AssertMarkdownContent` observes a real exact visible heading under `PreviewBrowser`, alongside the one representative C++ WebView integration witness. This covers Peek's own formatting/content contract, not WebView's implementation of every HTML/CSS feature. | Open owned H1/bold/list Markdown and inspect formatting/content if diagnosing a failure. `PreviewBrowser` and Loaded alone are not a pass. No separate routine H1/bold/list browser-conformance run. |
| `PEEK-PDF` → `PEEK-PDF.behavior` | The `.pdf` row of `DirectDocument_PublishesOriginalEncodedFileUriAndStandardMode` verifies URI/bytes and standard modes, not rendering. In `TestSwitchFilesWithArrowKeys`, `AssertPdfContent` requires the exact visible page text from the valid one-page `6a.pdf` and the visible PDF viewer `Zoom in` button under the actual Peek `PreviewBrowser`. | Until the phase has a matching live pass, open a real one-page PDF with a known marker and observe its page text and PDF toolbar, or report it open. Neither the opaque unit fixture nor another format's live pass proves this assertion. |
| `PEEK-HTML` → `PEEK-HTML.behavior` | The `.html` and `.htm` direct-document rows verify URI/bytes and standard modes. The same desktop journey's `AssertHtmlContent` requires the exact visible `6b.html` heading and reference paragraph under `PreviewBrowser`, and a rendered heading at least twice the reference text height. | Until the phase has a matching live pass, open local HTML with a distinct styled H1 and observe the heading rendered rather than raw markup, or report it open. This is a rendering smoke check, not general HTML/CSS conformance. |
| `PEEK-PIN-SWITCH` → `PEEK-IMAGE.behavior` | The shared journey's `AssertImageContent` compares entire JPEG/QOI/PNG preview bodies with original unscaled goldens and checks `ImagePreview`, Pin and Open-with controls. Native image-dependent size changes are also observed in `RunPinSessionWitness`; placement math is covered below. This retains actual image fidelity and sizing, not routing alone. Exact 200×150 input dimensions are incidental, not a separate behavior. | For image diagnosis, inspect a known PNG (e.g. 200×150), its actual rendered pixels/size and title controls. Do not confuse native window dimensions, minimum-window chrome or DPI scaling with bitmap dimensions. |
| `PEEK-PIN-SWITCH` → `PEEK-PIN-SWITCH.behavior` | `TestPinWindowAndSwitchImages` → `RunPinSessionWitness`: two byte-preserved images with asserted different source dimensions, real Pin/Unpin tooltip, physical Right/Left, same HWND/PID/start and four stable unchanged native bounds while pinned after deliberate movement. `PreviewPlacementStateTests.PinSwitchAndReopenNeverRequestPositionOrSizeChanges` proves pinned preview updates never request placement across repeated switches/reset. The pinned policy does not depend on image ordinal; a third size is a duplicate permutation, not missing coverage. | If diagnosing pin binding/geometry, pin, move and traverse differently-sized images while recording native bounds, Pin tooltip and resident identity. A three-image 200×150/800×600/1920×1080 sweep remains useful optional diagnosis, not a release requirement. |
| `PEEK-ARCHIVE` → `PEEK-ARCHIVE.behavior` | Same desktop method → `AssertArchiveContent`: actual visible `TestAssets` tree and all four ZIP entries with exact names/raw sizes, one directory/four files, archive/extracted byte totals. Expected values are read independently from the owned ZIP. Factory selection alone does not qualify. | Peek a ZIP containing at least one known file. Observe the entry tree, directory/file counts and sizes (e.g. `0 directories \| 1 files \| … bytes`), not merely an archive pane. The original executable input is ZIP; neither this replacement nor that check claims TAR/RAR execution. |
| `PEEK-PIN-REOPEN` → `PEEK-PIN-REOPEN.behavior` | `TestPinWindowAndSwitchImages` → `RunPinSessionWitness`/`CloseAndReopenPinSession`: real pinned tooltip, deliberate +150/+75 placement, Escape hides the same HWND, unchanged resident PID/start, physical Explorer reopen on the same image, four stable pin/bounds samples; plus `PreviewPlacementStateTests.PinSwitchAndReopenNeverRequestPositionOrSizeChanges` and `SessionTests.DeferredSelectionUsesCapturedItemsAfterCloseAndReopen`. | Pin at a known position/size, Escape and reopen the same Explorer selection. Observe the same pinned position/size and actual pin state after normal close/reopen; do not terminate the resident or substitute a new CLI process. |
| `PEEK-UNPIN-SWITCH` → `PEEK-UNPIN-SWITCH.behavior` | Resident `TestPinWindowAndSwitchImages` phase: actual Unpin tooltip, physical arrows between differently-sized PNG/JPEG, same HWND/PID, size changes and current-center/work-area clamping checks; plus `PreviewPlacementStateTests.UnpinnedFirstPreviewCentersAndSwitchesKeepCenter`, `UnpinSwitchKeepsCenterButUnpinReopenCentersAgain`, `PlacementTests.NavigationKeepsPeekCenterWithinWorkArea`, `NavigationClampsToWorkArea` (both rows). Cold-process size-change results alone do not qualify. | From pinned, unpin and switch to a different-sized image in the same resident window. Record before/after native bounds, foreground HWND and work area: it resizes rather than retaining pinned dimensions; with Peek foreground its center is retained where possible and clamped inside the work area, not unconditionally recentered. Original clarity: `REWRITTEN`. |
| `PEEK-UNPIN-REOPEN` → `PEEK-UNPIN-REOPEN.behavior` | Resident pin method's off-center Unpin/Escape/reopen phase: original HWND/PID survives, unpinned tooltip, default center and source-preview size restored; plus `PreviewPlacementStateTests.UnpinSwitchKeepsCenterButUnpinReopenCentersAgain`, `PlacementTests.FirstPlacementCentersOnForegroundMonitorAndScalesOnce` (both DPI rows), `ReopenOrOtherForegroundDoesNotReusePreviousPeekCenter`. `TestUnpinWindowAndReopenThenSwitchFiles` additionally retains both genuinely cold-generation resets; it is not a replacement for the resident Escape phase. | With Peek unpinned, move it deliberately away from the default center, Escape and reopen normally. Confirm default position/size, not formerly pinned coordinates; record native bounds and actual unpinned state. |
| `PEEK-OPEN-CLICK` → `PEEK-OPEN-CLICK.behavior` | `TestOpenWithDefaultProgramByButtonAndEnter` → button phase: real `LaunchAppButton.Invoke`, distinct owned ZIP, destination title **and exact Shell archive path**, four stable HWND/PID samples, archive not already open. Calling the launch command below the control does not qualify. | With an owned file previewed, activate its `Open with <default app>` button. Observe that exact document in its associated app (file-matched window/title); an unrelated app PID/window is insufficient. Preserve shared app windows. |
| `PEEK-OPEN-ENTER` → `PEEK-OPEN-ENTER.behavior` | Same method → independent physical Enter phase: fresh Peek generation, second distinct byte-identical ZIP not already open, actual Peek foreground/button Focus/Enter, exact second destination title/Shell path and four stable samples. The button result cannot satisfy Enter. | With Peek focused, press Enter and independently observe that file in its associated app. Use a distinct owned marker file or safely close only the first owned document so the earlier button destination cannot produce a false pass. |
| `PEEK-FOLDER-NAVIGATION` → `PEEK-FOLDER-NAVIGATION.behavior` | `TestSwitchFilesWithArrowKeys`: real single-selection Explorer activation, all eight folder files forward in Shell order, first physical Left, exact native continuity and PNG caption/four-sample focus recovery without selection repair; **plus** `SessionTests.FolderCyclePreservesOrderAndDeferredSelectionInBothDirections` (1/2/6-item rows, two cycles each direction including both wraps) and `SingleSelectionUsesFolderOrderAndSynchronizesSelectionAfterPreview`. Lower wrap permutations compose with real Shell/key delivery; no claim that the desktop method physically wraps at both ends. | Select one file in a known ordered folder, activate through the physical shortcut, use Right/Left to visit **every** file in order and wrap at both ends. Observe selected/focused Shell paths. Preserve the real caption-click/four-stable-sample Explorer focus-recovery check with the original Peek still open when replacing the whole automated journey. |
| `PEEK-SELECTION-NAVIGATION` → `PEEK-SELECTION-NAVIGATION.behavior` | Same desktop method's **distinct** three-file 2/4/5 subset activation: physical hotkey/Left visits all selected files and no others, unchanged exact Shell subset/focused path and same original Explorer/resident HWND/PID; plus `SessionTests.MultipleSelectionKeepsShellOrderWrapsBothWaysAndNeverWritesSelection` for supplied order, both wraps and no selection writes. Single-selection folder proof alone does not qualify. | Select a proper multi-file subset in a larger folder, activate Peek, use both Right/Left to cycle only through the selected files (including wraps); never escape to unselected files. Observe exact Shell subset/focus, not just titles. |
| `PEEK-UNSUPPORTED` → `PEEK-UNSUPPORTED.behavior` | `PeekFolderFilePreview` → `RunCliSessionWitnessAsync`/`AssertUnsupportedCliContent`: actual unsupported view for the deterministic owned 4,097-byte file, exact title/metadata name, OS DisplayType, byte count and modified time, visible nonblank `FileIcon` pixels; normal exit and no new fatal/unhandled log entry. `PeekCliIconCueContractTests` rejects blank/low-contrast/invalid captures. The original folder-type assertion remains but is not used as unsupported-file proof. | Open an owned unsupported file with known type/bytes/time; inspect actual File Type/Size/Date Modified and visible icon. A folder, title or empty Image peer alone is insufficient. |
| `PEEK-CLI` → `PEEK-CLI.behavior` | Same method's first actual `PowerToys.Peek.UI.exe "<owned 8.png>"` process: exact native PID/HWND/title and actual full image-body comparison. `CommandLineHelper` unit classification alone does not qualify. | Launch an owned file directly by quoted path; observe that exact document/content in its owned Peek. Numeric base names must remain files, not be mistaken for runner IDs. |
| `PEEK-CONCURRENT` → `PEEK-CONCURRENT.behavior` | Same CLI phase actually launches `8.png`, `2.jpg`, then the unsupported file, retaining three distinct processes/windows. After every launch re-observe every prior PID/HWND/title and actual image pixels; the third window has exact metadata/icon. Require no new fatal/unhandled log entries, normal closure and zero exit codes. This reuses the unsupported visit and existing image goldens, not another renderer-conformance runner. | Keep the first direct window open, launch two more distinct owned files and recheck all prior document contents/identities after each launch. Inspect only relevant new log entries; close only the owned windows normally. One resident window or three generic titles is insufficient. |

The only remaining routine assertion is `PEEK-REBIND.behavior`: actual Settings registration and
both physical old/new chords are not proved by default Explorer activation or argument/policy tests.
The legacy unsupported/CLI/concurrent scenario actions remain above as diagnostics, not mandatory
manual duplicates or fallbacks.

`PeekFolderFilePreview` retains the real folder-type input, then phases three direct processes for
byte-preserved `8.png`, `2.jpg` and an owned 4,097-byte `.peekunsupported` file. It rechecks every
prior PID/HWND/title and actual image after each launch, then exact metadata/visible icon, new-log
fatal errors and normal process exit. This is native entry/ownership proof, not unit routing or
compilation presented as execution. Require its assertion-bearing evidence under the gate above.

The default desktop suite has 5 methods/cases, down from 16. One real Explorer journey
retains meaningful image/code/archive content and both folder/subset input scenarios.
The noninteractive module suites contain 125 methods / 173 rows
(Common 49/49, session/query/placement 19/24, previewers 57/100), up from 92/114.
The shared framework suite separately contains 137 methods / 263 rows, including
the image/code and source-linked CLI-icon comparator controls. Comparator controls belong
in that existing framework test graph, not the self-contained WinUI previewer graph.
`TestSwitchFilesWithArrowKeys` visits all eight actual Shell items forward and retains the original
first reverse transition (`8.png` → `7.zip`) for physical Left delivery. The remaining four reverse
transitions are replaced by `FolderCyclePreservesOrderAndDeferredSelectionInBothDirections`
(1-, 2- and 6-item rows, two complete cycles each way, exact item/index/count and deferred Shell
selection requests). The two direct-document visits add two forward inputs to the six-input
consolidated folder journey without adding a desktop method. Lower tests do not establish actual Shell selection
writes or keyboard delivery.
An index-specific reverse-direction mutation in a removed permutation must fail the six-item row.

`Peek.FilePreviewer.UnitTests.WebPreviewContentContractTests` exercises the actual shipped
Monaco/Markdown helpers and `WebBrowserPreviewer.LoadPreviewAsync` with owned `.cpp`/`.md`
files. Node.js (the repository's build prerequisite) executes the generated classic and module
bootstrap scripts, substituting only the DOM/Monaco constructor boundary. Assert decoded UTF-8
input, `cpp` language, theme/wrap/font/minimap/sticky-scroll options and actual asset URLs/files.
Markdown assertions inspect the prepared heading, strong, bullet-list item order, escaped
inline/fenced code, YAML removal and shipped styles. Actual-load rows also require the generated
file URI, developer/context-menu modes and forwarded settings. A prepared URI is **not** DOM loaded:
the previewer remains `Loading` until the real browser callback. These nonparallel tests redirect
only their process's `USERPROFILE` to owned fixtures before product temp cleanup and restore it
in `finally`; they do not initialize a window or alter user settings.
Use tests/assets from the revision under verification and retain their TRX; unrelated-source
results are not evidence for an installed build.

`TestSwitchFilesWithArrowKeys` calls `RunRenderedNavigationWitness` in
`PeekRenderedNavigationWitness.cs`. It observes one actual shipped code WebView during the
folder journey, comparing unscaled content regions from the unchanged platform golden:
text, line-number gutter and syntax colors have separate gates.
`PeekCodeCueContractTests` lives in the noninteractive shared framework suite and rejects blank content,
missing line numbers and lost syntax colors while permitting unrelated frame/canvas changes.
The journey also compares every JPEG/QOI/PNG preview-body pixel against the unchanged golden
without scaling, excluding only native frame/title pixels; image and title-bar controls must be
visible. ZIP requires exact visible tree entries, counts and raw bytes, not the old frame geometry.
At PNG, physically click the same Explorer caption and observe four stable exact PNG
selection/focus samples without repair while the original Peek stays open. Retain the first
reverse arrow, then normally close only owned Peek, establish the original three-file subset
in the same Explorer, reactivate through the physical hotkey and visit all selected files.
Require unchanged subset/focus and the same Explorer, resident PID and Peek HWND.
Changing the incidental focus-test starting activation to the actual PNG visit removes setup,
not the foreground/selection/focus witness. The multi-selection phase is a distinct OS input
scenario; do not pretend single-selection folder navigation proves it.
Desktop-method consolidation requires accepted opt-in live journeys before retirement, not routing alone.
Reusing their results to remove duplicate manual work separately requires the revision/platform gate above.
PDF/HTML have independent preparation rows and format-specific observations in the shared
journey. Neither the Markdown phase nor a passing preparation row substitutes for those
matching live observations.

### Fixture maintenance

Use the existing test executables and their TRX/assertion-bearing output, not a second probe runner
or a raw log dump. Build the corresponding projects with
`tools\build\build.cmd -Path <project-directory> -Platform x64 -Configuration Debug`.
Use output executables from the same configuration, architecture and revision:

```powershell
$previewers = ".\x64\Debug\tests\Peek.FilePreviewer.Tests\PowerToys.Peek.FilePreviewer.UnitTests.exe"
$framework = ".\x64\Debug\tests\UITestAutomation.UnitTests\net11.0-windows10.0.26100.0\UITestAutomation.UnitTests.exe"
$ui = ".\x64\Debug\tests\Peek.UITests\net11.0-windows10.0.26100.0\Peek.UITests.exe"
& $previewers --filter 'FullyQualifiedName~WebPreviewContentContractTests' --report-trx
& $framework --filter 'FullyQualifiedName~Peek' --report-trx
```

The following focused UI commands require the supported isolated standard-user desktop/lifecycle
from the UI-test maintenance skill. Never run the ordinary harness on a borrowed shared desktop.
After focused evidence passes, run the complete five-method suite with `$ui --report-trx`.
Archive per-phase results and restoration, not merely the total:

| Automated check | Focused executable/filter | Authoritative fixture and expected signal |
|---|---|---|
| PDF/HTML preparation and Markdown/C++ content contracts | `$previewers --filter 'FullyQualifiedName~WebPreviewContentContractTests' --report-trx` | Inline UTF-8/Markdown inputs and shipped assets/options in that class. Direct `.pdf/.html/.htm` preserve exact escaped original URI/bytes, reset developer modes and remain Loading; generated code/Markdown have asserted actual content/assets/semantic HTML. The opaque PDF bytes deliberately do not test PDF parsing. |
| Actual image/code/archive/Markdown and both Explorer scopes | `$ui --filter 'FullyQualifiedName~TestSwitchFilesWithArrowKeys' --report-trx` | Original `TestAssets` order `2.jpg → 4.qoi → 5.cpp → 6.md → 7.zip → 8.png`; unscaled whole-body image goldens, separate code text/gutter/syntax, visible Markdown H1, ZIP row names/raw bytes/counts/totals; original Shell/PID/HWND, PNG focus recovery and distinct 2/4/5 subset. |
| Native resident Pin/Unpin/switch/reopen | `$ui --filter 'FullyQualifiedName~TestPinWindowAndSwitchImages' --report-trx` | Original byte-preserved `8.png` and `2.jpg`, actually different dimensions; physical Pin tooltip, same resident identity, stable pinned bounds, actual unpinned resize and normal Escape/reopen reset. Placement-policy lower tests do not replace these observations. |
| Both cold resets | `$ui --filter 'FullyQualifiedName~TestUnpinWindowAndReopenThenSwitchFiles' --report-trx` | Original PNG/JPEG, both independently exited generations, fresh PIDs/start times and original placement/size assertions. |
| Button and independent Enter association routes | `$ui --filter 'FullyQualifiedName~TestOpenWithDefaultProgramByButtonAndEnter' --report-trx` | Two distinct owned ZIP paths; exact associated-document Shell path and stable HWND/PID, not just an application appearing. Keep STA execution for live Shell COM inspection. |
| CLI/concurrency/unsupported | `$ui --filter 'FullyQualifiedName~PeekFolderFilePreview' --report-trx` | Original folder-type assertion, then three actual direct launches `8.png`, `2.jpg`, deterministic 4,097-byte unsupported file (local modified time `2020-02-03 04:05:06`). Every earlier native window/content remains correct; actual OS DisplayType, exact size/date/name and visible nonblank icon, appended-log fatal checks and normal exit. The icon is a visibility cue, not OS icon artwork conformance. |
| Comparator controls | `$framework --filter 'FullyQualifiedName~Peek' --report-trx` | Existing platform image/code goldens reject blank/changed content, missing gutter and lost syntax. Source-linked `PeekCliIconCueContractTests` reject uniform light/dark and low-contrast backgrounds, accept known ink, and reject invalid crops. |

When red, first inspect the owned screenshot/UIA, native identity and configured OS/DPI/theme,
then distinguish a real Peek regression from changed fixture/platform expectations. Fix a regression;
do not regenerate to bless it. For an intentional reviewed visual change, compose the original
`TestAssets/{2,4,8}` image and `5.cpp` on the matching platform, inspect the real UI, and update the
corresponding `Baseline/PeekFilePreviewTests_TestSingleFilePreview_<fixture>_<Platform>.png`.
Keep unscaled content regions, thresholds and all rejection controls unless a separately justified
contract change is reviewed. The C++ cue uses the original golden's `(1,49,420,128)` content crop,
not work-area geometry. Preserve text, gutter and syntax as independent signals.

Semantic/metadata expectations derive from the authoritative source/owned fixture or current OS
DisplayType; they have no opaque golden to regenerate. If their inputs intentionally change, review
the new source bytes, exact expected URI/text/ZIP contents and locale/time behavior before updating
the fixture/assertion together. Re-run the focused lower tests and comparator rejection controls,
then explicitly verify the affected focused **real UI** command above and the full five-method live
suite after any intentional regeneration or acceptance-behavior change. Code comments beside the
image/code/icon cues preserve these inputs and rerun obligations where a future edit can invalidate
them. A failed, skipped or unrun phase remains open; fixture maintenance never silently waives it.

The first two smoke candidates are Explorer activation/selection/focus recovery and a rendered
image; they are **not** substitutes for the remaining rendering, association, pin or shortcut
boundaries. Whole-method retirement requires complete replacement on an explicitly approved
live desktop, not merely a model test or source inspection.

`TestPinWindowAndSwitchImages`, implemented with `Peek.UITests/PeekPinSessionWitness.cs`,
preserves the original two-image move/pin/close/different-file-reopen assertion, then observes
same-HWND/PID pin/switch, pinned normal close/reopen, real Unpin, resize around the current center
(work-area clamping allowed), and unpinned normal close/reset/reopen. It copies the original PNG
and JPEG into an owned two-file folder, verifies identical bytes and different source dimensions,
and observes actual Shell selection/focus without repairing it after arrows or close.
Pin state requires the shipped en-US tooltip physically revealed by hovering `PinButton`:
`Unpin the window` means pinned, and `Pin the window to the current size` means unpinned.
The tooltip must belong to the original Peek process; the button's absent `HelpText` is not
state evidence. Missing/localized state is not a pass.
Require the exact resident native window hidden after Escape and visible/uncloaked after reopening,
four stable samples of each expected state/bounds, and a deliberately off-center position before
the placement-reset check. Process replacement or HWND replacement fails the witness.
Use the real `winapp ui hover` pointer driver and dwell; merely positioning the OS cursor did
not reliably reveal the WinUI tooltip. Never accept a missing tooltip as the expected state.

`TestUnpinWindowAndReopenThenSwitchFiles`, with `Peek.UITests/PeekColdUnpinWitness.cs`, preserves
both cold-process cases. It moves the original PNG by +250/+125, pins/unpins, terminates that
owned Peek generation and reopens the same PNG. The original default-position assertion is
unchanged. That genuinely fresh PNG becomes the next case's initial PNG: move +200/+100,
pin/unpin, terminate, and open the original JPEG. Preserve the original >10-pixel size-change
and >50-pixel center-change assertions. Hold each original process handle and require actual
exit, a different PID and a later start time at both cold boundaries; a hidden resident is not
a replacement. Reusing the Runner does not replace cold-Runner startup proof: retain the
the real Explorer activation in the consolidated journey.

| Retired standalone method | Exact retained replacement |
|---|---|
| `TestPinWindowAndReopen` | Resident witness: original PNG at the original +150/+75 offset, actual pin, Escape/same-file reopen, unchanged native bounds and same PID/start/HWND. The original pinned different-file window-close/reopen remains before it; both window close and Escape reach shipped `Uninitialize`. |
| `TestUnpinWindowAndSwitchFiles` | Cold combined witness's second phase: original PNG/JPEG, +200/+100 move, real Pin/Unpin, actual process replacement, and both original size/center assertions. Its first phase retains the original same-file cold reopen assertion at +250/+125. |
| `TestOpenWithDefaultProgramByEnter` (button case renamed) | `TestOpenWithDefaultProgramByButtonAndEnter`: actual button Invoke then button Focus/physical Enter, two distinct byte-identical ZIP fixtures, independent exact associated-document title and Shell-path observations, a fresh Peek process for Enter, and the same original Runner/source Explorer HWND throughout. |
| `PeekCPPSourceCodePreview` | Existing C++ visit: actual shipped `PreviewBrowser`, unchanged-golden code text/gutter/syntax pixels and original HWND/PID. Real preprocessing/options/assets/load-mode contracts are proved by `WebPreviewContentContractTests`. |
| `PeekMarkdownDocumentPreview` | `WebPreviewContentContractTests` proves actual prepared heading/strong/list/code/styles and actual published Markdown URI/non-developer mode. The same journey's Markdown visit also requires the fixture's exact visible rendered heading under `PreviewBrowser`, not only Loaded/container readiness; the representative code/syntax WebView witness remains at C++. This is not routing-only substitution or a PDF/HTML rendering claim. |
| `PeekZIPArchivePreview` | Existing ZIP visit: exact visible root/four entries/raw sizes, directory/file counts and archive/extracted bytes; no independent launch or whole-window geometry assertion. |
| `PeekJPEGImagePreview`, `PeekQOIImagePreview`, `PeekPNGImagePreview` | Existing respective visits: all original preview-body golden pixels, unscaled, plus visible image/Pin/Open-with controls. `PeekImageCueContractTests` rejects missing images and permits only unasserted title/canvas changes. |
| `ExplorerRegainsForegroundWithoutClosingPeek` | Actual PNG visit: same owned Explorer caption click, four stable selected/focused PNG samples without repair and untouched original Peek HWND. |
| `TestSwitchBetweenSelectedFiles` | After normal owned-Peek close: explicitly establish original 2/4/5 subset with5 focused in the same Explorer, physical activation/Left navigation, all expected selected files and no escape, unchanged Shell subset/focus and same resident HWND/PID. |

These replacements were exercised as opt-in candidates against the still-enabled legacy
methods before default retirement. Pin/unpin preview activations decrease from 8 to 7:
four in the resident journey plus three in the two cold phases, rather than four independent
two-activation methods. This is a genuine launch reduction, not a measured wall-clock speedup;
the stronger native/tooltip observations can take longer. Image/code content, archive entries,
Explorer focus recovery, selection/subset navigation and default-app button/Enter remain required
in the desktop suite, with their shared setup consolidated. Real shortcut editing and concurrent CLI launches remain required
routine manual witnesses. The two-size resident witness plus placement-policy tests cover
pinned switching; its third-image permutation is optional diagnosis. The twelve automated
assertions use the evidence mapping above rather than repeated manual execution.

`TestOpenWithDefaultProgramByButtonAndEnter`, in `Peek.UITests/PeekOpenWithWitness.cs`, reuses
one Runner and one source Explorer for button Invoke and physical Enter. It holds their native
process identities and exact source HWND/folder, and uses distinct byte-identical ZIP fixtures
so the first destination cannot satisfy the second input's assertion. Each destination requires
the original title match plus its exact Shell archive path for four stable HWND/PID samples.
Close/stop only the first owned Peek and require its exit before opening a fresh Peek for Enter;
preserve the actual button Focus and physical Enter after asserting exact foreground ownership.
The exact second archive must not already be open before its input. This removes one real
Runner/Settings startup and one source Explorer launch, not either input route, either
associated-document observation, or either fresh Peek activation. Both original routes and the
consolidated journey require approved-live-desktop proof before retirement; no speedup is implied.

| Scenario/assertion ID | Scenario | UIA path (window > parent > control) or native observable | Optional headless command/test | Expected observation / when live is required |
|---|---|---|---|---|
| PEEK-IMAGE.behavior | Bitmap, sizing and title bar | Owned Peek HWND > preview > `ImagePreview`; title bar > `PinButton`, `LaunchAppButton`; composed pixels | `PreviewerFactoryTests.Create_SpecializedFile_TakesPriorityOverTextFallback` (PNG/QOI rows); routing only | Actual JPEG/QOI/PNG whole preview-body unscaled golden pixels and visible controls remain in the shared desktop journey. Native resizing and placement tests complement image fidelity. The old 200×150 fixture is optional diagnosis, not additional routine coverage. |
| PEEK-TEXT.behavior | Code rendering | Owned Peek HWND > preview > `PreviewBrowser` > current WebView document; composed pixels | `WebPreviewContentContractTests.CppPreview_PassesPeekOptionsToShippedEditorBootstrap`, `CppPreview_PreservesUtf8AndMarkupAsEditorData`, `BrowserLoad_PublishesGeneratedContentAndModeWithoutClaimingDomLoaded` | Lower tests prove Peek's actual input/options/assets/mode, not Monaco tokenization. The consolidated journey retains meaningful code text/syntax/line-number pixels from the unchanged golden. |
| PEEK-MARKDOWN.behavior | Formatted Markdown | Owned Peek HWND > preview > `PreviewBrowser` > rendered document | `WebPreviewContentContractTests.MarkdownPreview_UsesConfiguredPipelineAndWritesSemanticHtml`, `BrowserLoad_PublishesGeneratedContentAndModeWithoutClaimingDomLoaded` | Actual prepared H1/strong/list/code/styles and published URI plus the journey's exact visible heading cover Peek's content/integration responsibility. H1/bold/list browser conformance is not repeated manually. |
| PEEK-PDF.behavior | PDF rendering | Owned Peek HWND > `PreviewBrowser` > PDF page text and viewer button | `DirectDocument_PublishesOriginalEncodedFileUriAndStandardMode` (`.pdf`); preparation only | The shared journey requires the visible `Peek PDF rendering marker` and `Zoom in` from `6a.pdf`. |
| PEEK-HTML.behavior | HTML rendering | Owned Peek HWND > `PreviewBrowser` > heading and body text | `DirectDocument_PublishesOriginalEncodedFileUriAndStandardMode` (`.html`, `.htm`); preparation only | The shared journey requires the visible `Peek HTML heading marker` from `6b.html`, at least twice the height of its visible body text. |
| PEEK-ARCHIVE.behavior | Archive entries and totals | Owned Peek HWND > archive `ListControl` (Tree) > root and leaf TreeItems; leaf > byte-size Text; `ArchiveDirectoryCount` / `ArchiveFileCount` | `PreviewerFactoryTests.Create_SpecializedFile_TakesPriorityOverTextFallback` (ZIP); selection only | Shared journey verifies actual visible entries, directory/file counts and raw byte sizes. Expanded rows are UIA siblings under the Tree, not descendants of the directory TreeItem; scope row sizes to each exact leaf. |
| PEEK-UNSUPPORTED.behavior | Unsupported-file metadata | Owned Peek HWND > unsupported preview > File Type / Size / Date Modified and icon | `PreviewerFactoryTests.CreateDefaultPreviewer_EvenForKnownExtension_UsesUnsupportedPreviewer`, `Create_UnrecognizedFile_ContentFailureSignalsError`, `Create_UnrecognizedFile_PreCancelledLoadDoesNotSignalFailure` | Default routing and Error/cancellation signaling only. Live control-driven replacement, actual metadata and no crash remain required. |
| PEEK-PIN-SWITCH.behavior | Pinned switching | Owned Peek HWND > title bar > `PinButton`; native bounds before/after each arrow | `PinSwitchAndReopenNeverRequestPositionOrSizeChanges` | Real two-size resident switches assert actual pin tooltip, same HWND/PID/start and four stable unchanged native bounds after movement. Lower policy covers repeated pinned updates/reset independently of image count; a third size adds no distinct branch. |
| PEEK-PIN-REOPEN.behavior | Pinned reopening | Same resident PID; normal Escape then Explorer hotkey; native bounds and pin tooltip | `PinSwitchAndReopenNeverRequestPositionOrSizeChanges`; `DeferredSelectionUsesCapturedItemsAfterCloseAndReopen` | Policy honors pin input after reset; model teardown is separate. Live same-process pin/bounds retention remains required; never substitute process termination or a new CLI instance. |
| PEEK-UNPIN-SWITCH.behavior | Unpinned sizing | Same Peek HWND > title bar > `PinButton`; native bounds/foreground/monitor work area | `UnpinnedFirstPreviewCentersAndSwitchesKeepCenter`, `UnpinSwitchKeepsCenterButUnpinReopenCentersAgain`, `NavigationKeepsPeekCenterWithinWorkArea`, `NavigationClampsToWorkArea` | Policy distinguishes first placement from switching; live pin binding and actual resize still required. Unpinned switching preserves current center where possible, not unconditional recentering. |
| PEEK-UNPIN-REOPEN.behavior | Unpinned reopening | Resident PID + new visible activation; native physical bounds | `UnpinSwitchKeepsCenterButUnpinReopenCentersAgain`, `FirstPlacementCentersOnForegroundMonitorAndScalesOnce`, `ReopenOrOtherForegroundDoesNotReusePreviousPeekCenter` | Live first-placement reset and monitor centering remain required; policy/math do not prove that the close event and title-bar binding supplied the right state. |
| PEEK-OPEN-CLICK.behavior | Default-app button | Owned Peek HWND > title bar > `LaunchAppButton`; associated app's owned document/window | None for OS association | Keep button witness; match requested file, not just another PID. |
| PEEK-OPEN-ENTER.behavior | Enter accelerator | Exact Peek foreground HWND; associated app's owned document/window | None for physical key binding | Keep Enter witness independently from button invocation. |
| PEEK-CLI.behavior | CLI launch | Exact launched PID > preview HWND/title/content; process exit after normal close | `Peek.Common.UnitTests.LaunchArgumentsClassifierTests`; `CliPathsUseOwnedDirectoryAndFileFixturesInArgumentOrder` | Headless tests prove classification, item construction and navigation order only. Use the first `PEEK-CONCURRENT` launch for actual CLI entry and rendered marker; no preliminary launch. App path filtering, activation and exit remain live boundaries. |
| PEEK-CONCURRENT.behavior | Concurrent CLI instances | Each owned PID > its own HWND/title/rendered marker; per-instance logs | None for concurrent windows | Keep every owned instance associated with its file; an unrelated resident PID is not evidence. |
| PEEK-REBIND.behavior | Changed physical shortcut | Settings > Peek > `ActivationShortcut` card > Edit > shortcut dialog > Save/Cancel; exact preview HWND after each chord | None for hook registration | Live old/new physical chord behavior and restored setting; Named Event bypasses this boundary. |
| PEEK-FOLDER-NAVIGATION.behavior | Single-selection folder scope | Explorer `CabinetWClass` HWND > current Shell view; exact selected/focused paths; same Peek HWND/title after arrows | `FolderCyclePreservesOrderAndDeferredSelectionInBothDirections`, `SingleSelectionUsesFolderOrderAndSynchronizesSelectionAfterPreview`, `RowNavigationUsesShellStepCount`, `NavigationIsThrottledUntilTimerTick`, `ShellSelectionFailureDoesNotRollBackCurrentPreview` | Lower cycles prove supplied order, both wraps and deferred selection requests; the desktop method checks all eight real Shell items forward, first reverse and actual selection/focus. Their qualified combination covers the behavior without duplicate manual execution; missing evidence stays unverified. |
| PEEK-SELECTION-NAVIGATION.behavior | Multi-selection scope/order/wrap | Owned Explorer HWND > Shell selected path set/focused path; Peek HWND/title sequence | `MultipleSelectionKeepsShellOrderWrapsBothWaysAndNeverWritesSelection` | Rules preserve selected-array order, wrap both ways and never request a selection rewrite; live Explorer witness verifies the actual array and unchanged subset. |
| Desktop witness: `AssertExplorerForegroundRecovery` in folder journey | Foreground recovery | Native `GetForegroundWindow` equals original Explorer HWND; `ExplorerShell.TryGetSelection` selected set and focused path; original Peek HWND still exists | No headless substitute | At the actual PNG visit, physically click the exposed owned Explorer caption. Observe four stable selection/focus samples without another activation or selection write. Peek must remain open. |

For renderer readiness, use owned Peek HWND > `PreviewStateAutomationPeer` value `Loaded` and
`LoadingIndicator` gone, then verify the marker or composed visual baseline. Readiness alone
is not a rendering assertion.

## Troubleshooting

If CLI navigation appears stuck, check that Peek received at least two valid paths in
the same call. For pin or selection tests, try entry-path 2 before marking the test BLOCKED.

If the agent tried Shell COM + Ctrl+Space and got `GetForegroundWindow()=0` + `SendInput → ACCESS_DENIED (5)` → **environment**, not framework. The session has no attached input desktop (RDP minimized, screen locked, screensaver). See `SKILL.md` pitfall #7 and `references/guides/environment-setup.md`. Mark BLK-ENV with mitigation citation.

Module quirks that mislead driving:
- **Elevated Peek breaks WebView2 previews.** Launching `Peek.UI.exe` from an elevated shell → high-IL Peek → `PreviewWV2_Loaded` NRE + endless "Busy" for dev/md/PDF/HTML (image still works). Launch **non-elevated** (`Start-PtNonElevated`); NOT a product bug. See entry-path 1 warning.
- **Stage the shared Monaco payload for partial builds.** Peek in `WinUI3Apps` resolves the shared `Assets\Monaco` directory in its parent. Build `tools\build\build.cmd -Path src\modules\previewpane\MonacoPreviewHandler -Platform x64 -Configuration Debug /restore` as well as Peek, and verify `index.html`, `monaco_languages.json`, `monaco.js` and `monaco.css` exist in the owned output. Test-directory assets alone do not establish a complete runnable app payload. Missing preparation assets and an installed COM fallback's failure are not proof that Peek's own WebView controller failed. Do not repair this with shared-profile deletion or global WebView environment changes.
- **A direct JSON edit is not the shortcut-recorder path.** Use the shipped Settings UI and observe real binding behavior before restarting. Only a separately specified full-restart persistence case uses the shared [Restart-PtRunner contract](../guides/module-lifecycle.md#full-powertoys-restart); a restart cannot conceal a failed immediate binding update.
- **PinButton spawns a `PopupHost` teaching-tip** (~192x63) that surfaces first in `list-windows`. Match by title suffix `- Peek`, or cache the Peek HWND before invoking PinButton.
- **Win11 Notepad tabs/session-restore** muddy open-with-default tests: spawned Notepad restores prior tabs. Match `"<file> - Notepad"` explicitly.
- **Exact Shell-path observation needs the correct COM apartment.** If the associated ZIP actually opened but `ExplorerShell.TryGetFolderPath` reports null, inspect the native Shell tab and `IShellBrowser.GetWindow` result. `0x8001010D` in an MTA observer is not proof of a launch failure; the Open-with test uses `STATestMethod` for this Shell boundary. Keep exact document/HWND/PID checks, not a title-only workaround or repeated launch.
- **Don't terminate Peek** to simulate close/reopen — it loses resident pin state and bypasses normal teardown. Use Esc / the owned window's Close button.
- CLI multi-path navigation is not Explorer navigation. Use Shell COM + Ctrl+Space for selection synchronization and focus proof.
- Don't OCR when UIA exposes `ImagePreview`/`PreviewBrowser`/`PinButton`.

## Fixtures and restoration

### Fixture files

The Explorer journey copies `Peek.UITests/TestAssets/6a.pdf` and `6b.html` beside its
existing fixtures. Keep the PDF one page with a readable marker and valid byte offsets
(LF line endings). Keep the HTML marker in an H1 visibly larger than its reference paragraph.

For the profile's manual CLI/format diagnostics, own these three files; the PDF can also be
reused for shortcut testing after closing the three owned CLI windows:
- `test-pdf.pdf` (PDF with embedded text "PDF_FIXTURE_OK" + "PDF_MARKER_42")
- `page.html` (HTML with `<h1>` containing "HTMLPEEKMARKER")
- `unsupported.xyz` (small binary with known file type, byte size and modified time)

For optional diagnosis of covered behavior, retain these recipes as needed; they are
not additional routine release setup:
- `small-image.png` (e.g. 200x150 PNG with known pixels)
- `Program.cs` (C# with visible content marker)
- `readme.md` (markdown with H1 + bold + bullet list)
- `archive.zip` (zip containing 1 small text file)
- Differently-sized pin-position images; a three-size sweep (200x150, 800x600 and
  1920x1080) is an optional troubleshooting permutation

All fixture files/folders and test-launched windows are **Owned** and disposable. The user's
settings, Explorer windows, associations and resident session are **Borrowed**, not fixtures.
Use an isolated standard-user desktop. Capture original Peek settings, shortcut and resident
pin/bounds before changes; keep those settings until every owned preview and associated document
has closed gracefully. Restore settings/shortcut, then read them back and verify no owned windows
or fixture files remain. Do not terminate or close unrelated Explorer/default-app windows.

## References

- `src\modules\peek\Peek.UI\PeekXAML\Views\TitleBar.xaml` — LaunchAppButton, Enter accelerator, PinButton and width-dependent visibility.
- `src\settings-ui\Settings.UI\SettingsXAML\Views\PeekPage.xaml` — activation mode, shortcut visibility and Settings card scopes.
- `src/modules/peek/Peek.UI/PeekXAML/App.xaml.cs` — `OnLaunched`, `TryHandleCliLaunch`, `TryResolveExistingPath`; `OnShowPeek` passes the CLI exit-after-close flag to `MainWindow.Toggle`.
- `src/modules/peek/Peek.UI/PeekXAML/MainWindow.xaml.cs` — `Uninitialize` exits the process when `_exitAfterClose` is set.
- `src/modules/peek/Peek.Common/Helpers/LaunchArgumentsClassifier.cs` — explicit Runner versus CLI classification.
- `src/modules/peek/Peek.UI/MainWindowViewModel.cs` — `InitializeFromCliPaths`, `AttemptPreviousNavigation`, `AttemptNextNavigation`, `Navigate`, `Uninitialize`.
- `src/modules/peek/Peek.UI/Services/NeighboringItemsQuery.cs` — selection-versus-folder query and selection-write policy.
- `src/modules/peek/Peek.UI/Extensions/WindowExtensions.cs` — `CenterOnMonitor`, DPI and work-area clamping.
- `src/modules/peek/Peek.UI/Models/PreviewPlacementState.cs` — `ApplyPreviewSize` and `Reset`, shared by MainWindow and the headless pin/session tests.
- `src/modules/peek/Peek.UI.UnitTests/` — source-linked decision tests and explicit test-only boundary adapters.
- `src/modules/peek/Peek.UITests/PeekFilePreviewTests.cs` — retained Shell/focus, pin, association, navigation and format-rendering witnesses.
- `src\common\interop\shared_constants.h` — `ShowPeekEvent` name.
