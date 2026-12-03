# Text Expander

## Quick Links

[All Issues](https://github.com/microsoft/PowerToys/issues?q=is%3Aopen%20label%3A%22Product-Text%20Expander%22)<br>
[Feature request #5074](https://github.com/microsoft/PowerToys/issues/5074)

## Overview

Text Expander replaces short triggers with longer snippets as the user types, in any app at the
user's integrity level. An engine process watches keys with a low-level hook. Its worker thread
erases each trigger and pastes or types the snippet. A separate editor manages the snippets file.

## Components

| Path | Role |
| --- | --- |
| `src/modules/textexpander/TextExpanderModuleInterface` | `PowerToys.TextExpanderModuleInterface.dll`, the runner's module, which starts and stops the engine. |
| `src/modules/textexpander/InputEngine` | `PowerToys.InputEngine.dll`, shared input-engine primitives: 64-bit PTIN v2 `InputTagProtocol`, `ForegroundTargetPolicy`, `NativeInput`, `TargetTimingProfile`, `EngineOptions`, `SharedFileIO`, `DebouncedFileWatcher`, `IExpansionUiHost`, and `IUserNotifier`. |
| `src/modules/textexpander/TextExpander` | The engine, `WinUI3Apps\PowerToys.TextExpander.exe`. |
| `src/modules/textexpander/TextExpander.Core` | Shared rules: `SnippetFile`, `SnippetTemplate`, `Variables`, `TriggerIndex`, `WordBoundaryRules`, `TextExpanderTriggerReach`, `SnippetPathResolution`, `TextExpanderStarter`, the clipboard rules `ClipboardFormats`, `ClipboardPrivacy`, `ClipboardLoan`, `ClipboardEntry` and `ClipboardHandBack`, and `InjectionPolicy`, which decides between pasting and typing. |
| `src/modules/textexpander/TextExpander.Editor` | The editor, `WinUI3Apps\PowerToys.TextExpander.Editor.exe`. |
| `src/settings-ui/Settings.UI/SettingsXAML/Views/TextExpanderPage.xaml`, `src/settings-ui/Settings.UI/ViewModels/TextExpanderViewModel.cs` | The Settings page. |
| `src/settings-ui/Settings.UI.Library/TextExpanderSettings.cs`, `TextExpanderProperties.cs`, `TextExpanderSettingsUtils.cs` | The flat `settings.json` schema and guarded atomic settings persistence. |
| `src/modules/textexpander/InputEngine.UnitTests`, `TextExpander.UnitTests`, `.Editor.UnitTests`, `.FuzzTests` | [Tests](#tests). |

- The engine references `PowerToys.InputEngine`, `TextExpander.Core`, and `GPOWrapper`. Core references neither Settings nor WinUI.
- The engine's own words (the prompt, its notices and the diagnostics report) come from
  `TextExpander\Strings\en-us\Resources.resw`, built into `PowerToys.TextExpander.pri` and read
  through `EngineText`. `PowerToysLanguage` reads `%LOCALAPPDATA%\Microsoft\PowerToys\language.json`
  to apply PowerToys' language override once (without mutating `CultureInfo.CurrentCulture`) and
  compute RTL layout for `NoticeBubble`. Both the engine and the editor deploy and load
  `WinUI3Apps\PowerToys.TextExpander.ico`.
- The module interface starts the engine, found relative to its own DLL (`__ImageBase`), with
  `<runner pid> --instance:powertoys --settings:"<settings.json>"` (resolved via
  `PTSettingsHelper::get_module_save_file_location`), created `CREATE_SUSPENDED`, attached to an
  anonymous Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK`)
  so runner crashes leave no orphan engine, and then resumed. An elevated runner makes the shell
  process the engine's parent, so no elevated token passes on; when started at logon before Explorer
  (`GetShellWindow() == nullptr`), `enable()` runs a bounded `std::condition_variable`-cancellable
  retry loop (10 attempts, 1 s apart), and calling `enable()` after an unexpected engine exit
  relaunches it. `set_config()` is an explicit no-op because `settings.json` is persisted atomically
  by Settings UI and the editor via `TextExpanderSettingsUtils`.
- On load, `enable()` and `disable()`, the module stops stray engines (`stop_other_engines_impl`,
  non-blocking on DLL load, waiting up to 1.5 s on `enable()`/`disable()`). It posts
  `PowerToys.TextExpander.RequestShutdown` to their `PowerToys.TextExpander.MessageWindow.powertoys`
  windows.
- `disable()` opens an existing `TEXT_EXPANDER_EXIT_EVENT` via `OpenEventW` (avoiding creating a
  high-IL event object), posts `RequestShutdown`, waits up to 7 s (`DISABLE_EXIT_TIMEOUT_MS`) for
  graceful exit before terminating, and closes the Job Object. `destroy()` cancels any pending shell
  retry immediately without calling `disable()` or emitting `Trace::EnableTextExpander(false)`,
  waiting within a short shutdown budget (1.5 s graceful plus 0.5 s terminate wait) before closing
  handles and the Job Object. The event is auto-reset, so it wakes only one engine.
- The mutex `Local\PowerToys.TextExpander.SingleInstance` plus `.<instance>` allows one engine per
  session (created only after the integrity ceiling check passes). The engine exits with the runner,
  on the exit event, or on `WM_ENDSESSION` (`wParam != 0`), with deterministic `try/finally` cleanup
  in `Program.Main`. Shutdown cancels unanswered prompts and choices, waits up to 5 s
  (`WorkerDrainTimeoutMs`) for the worker to finish any clipboard restoration, and shuts down the
  prompt and notice UI hosts within a bounded 300 ms budget.
- The engine opens the runner's process before anything that can be slow, such as reading the
  library, so a runner that closes while the engine starts is still seen to go. A runner already gone
  when the engine looks, or whose id a newer process now has, ends the engine at once. An engine
  asked to stop that is still running 6 s later (`ExitDeadlineMs`) ends itself.

## How an expansion works

### Keyboard hook and typed buffer

- `KeyboardHook` installs `WH_KEYBOARD_LL`, `WH_MOUSE_LL` and a foreground WinEvent hook. Each key
  event goes to `InsertionGuard.Swallows` first, and only key-downs reach matching. Events carrying
  `LLKHF_LOWER_IL_INJECTED` are ignored immediately by both `KeyboardHook` and `InsertionGuard`.
- `HostInputTags.Classify` delegates to `InputTagProtocol` (the 64-bit PTIN v2 tag protocol shared
  with `src/common/interop/shared_constants.h` and `src/runner/centralized_kb_hook.cpp`). Each
  engine instance generates a random 20-bit nonce under the `"PTIN"` (`0x5054494E`) magic with
  `SkipKbmSingleKey | SkipKbmShortcut | SkipCentralizedHook` set (preserving legacy bit `0x1` for
  Keyboard Manager single-key remaps), and uses typed subtypes for returned trigger keys (`0x100`),
  modifier cleanup (`0x200`), and expiry markers (`0x300`). Legacy `0x111` (Keyboard Manager
  suppressed) is ignored; `0x110` remains input here, including Quick Accent's edits.
- With `treat_remaps_as_typing` off, keys with Keyboard Manager's bit `0x1` aren't matched. Runtime
  options are stored in an immutable `EngineOptions` snapshot read atomically without locks.
- Keys count in the foreground window unless its check refused it, and never in standard `Edit`,
  `RichEdit`, or WinForms (`WindowsForms10.EDIT.*` / `WindowsForms10.RichEdit*`) password boxes.
  `ToUnicodeEx` uses that window's layout and flag `0x4`, which keeps dead-key state intact.
- The key after a dead key never releases or completes a trigger. The app keeps the accent until that
  key comes, so swallowing it would leave the accent to take the erase's first Backspace. When
  `ToUnicodeEx` returns only an uncomposed base character after a dead key, the buffer is cleared so
  unverified characters never form a false match. An accent that doesn't combine counts with the key
  after it, and Backspace after a dead key only drops it.
- The foreground event can name a window before Windows reports it in front, as Windows Terminal
  does for a new window. Then the first key typed there asks for the check, deduplicated per
  `(HWND, PID)` so concurrent foreground and key-path checks never race, reuse a recycled HWND's old
  PID authorization, or drop an already authorized result. Keys typed while it runs count, but
  nothing expands until the window passes.
- Navigation keys, shortcuts, clicks and focus changes clear the buffer, but AltGr types. The buffer
  holds max(256, 2 × (longest trigger + 2)) characters and keeps its newest half when full.
- Held `Ctrl+Z` auto-repeats are swallowed while a pending verified undo is in flight until the
  worker calls `CompletePendingUndo()` or `Z`/Ctrl is released.

### Trigger matching

- The hook reads `SnippetStore.Current`, an immutable snapshot, without locks, and takes the
  replacement from it.
- `TriggerIndex`, a reversed trie, finds the longest trigger ending the buffer without allocating.
- With `require_word_boundary` on (the default), only whitespace, punctuation or a symbol other than
  `_` fires a trigger. The match uses the text before that key.
- In that mode, a trigger that starts with a letter, digit or `_` must start a word.
  `WordBoundaryRules` counts a surrogate pair as one character, and a combining mark with the one
  before.
- With `case_sensitive` off, matching uses `StringComparer.OrdinalIgnoreCase`. On a match, the hook
  swallows the key and clears the buffer.

### Handoff to the worker

- The hook adds a `PendingExpansion` to `KeyboardHook.Pending`, which one worker thread drains in
  order. Each item captures the typed text, replacement, window and input generation.
- Each non-modifier key-down or click that reaches an app moves the input generation. The worker drops
  work whose generation moved, checking before prompts, the erase and each `SendInput`.

### Variables and prompts

- `{{date}}`, `{{time}}` and `{{datetime}}` use the culture's `d`, `t` and `g` formats, and
  `{{isodate}}` is `yyyy-MM-dd`. `{{date:<format>}}` takes a .NET format, or strftime if it has `%`.
  `/` and `:` stay literal. `WM_SETTINGCHANGE` with `intl` refreshes the culture.
- Questions come first, then `{{clipboard}}` reads the clipboard once. Values are literal: a `$|$` in
  an answer stays text.
- `{{prompt:…}}` needs an answer, and `{{prompt?:…}}` accepts a blank one.
- `PromptHost` (exposed through `WinUiExpansionUiHost` / `IExpansionUiHost`) shows the WinUI 3
  prompt and choice windows on a dedicated STA thread through a single-start lock-guarded
  bootstrapper. Both `PromptWindow` and `ClipboardChoiceWindow` are reused as a single hidden
  instance per process across expansions — clearing input/items, hiding on close, dynamically
  refitting on the next `ShowFor(...)`, and closing cleanly on shutdown — avoiding WinUI 3 per-window
  title-bar leaks without calling `GC.Collect()`. If the WinUI host is unavailable, both
  `PromptDialog` and `ClipboardChoiceDialog` fail closed, display a localized pure-Win32
  `NoticeBubble`, and cancel the expansion without inserting a fallback option. Meanwhile the hook is
  suspended, and only keys or clicks in the target window drop the work. The last prompt starts
  holding keys on acceptance to guard clipboard/history resolution; if a choice window opens next,
  `ReleaseHoldBeforeAWindow()` releases that hold (cancelling if the user already started typing).
- The question and choice windows open on the target window's screen. When that window reaches onto
  another screen, they open on the caret's instead, as the notice does (`PromptScreen`). The caret is
  looked for only then, since finding it can take up to 400 ms. Without one, it's the screen most of
  the window is on, and once the window has gone, the pointer's.
- Cancel drops the whole snippet. The swallowed key goes back, unless a modifier stays down for 1 s.
- Keys typed after the last answer land after the snippet. The worker waits up to 350 ms for the
  target to return.

### Clipboard variables

- `{{clipboard}}` inserts the text on the clipboard now. `{{clipboard:email}}`, `:link`, `:phone` and
  `:number` insert only that part of it. `{{clipboard:pick}}` and `{{clipboard:pick:<part>}}` take
  from clipboard history instead. Nothing else is a clipboard variable.
- `ClipboardParts.Find` finds each different part once, in order, in linear time, and reads only the
  first 1,000,000 characters. If the copy is longer, only complete lines ending in CR or LF within
  that budget are searched; an oversized single line produces no matches. This avoids treating a
  truncated address or number as a complete value. `{{clipboard}}` still inserts the whole copy.
  Control characters remain hard extraction boundaries before stripping so trailing ANSI codes never
  glue onto URLs. Links start with `https://`, `http://` or `www.` on a valid Unicode-rune boundary
  (rejecting word-prefixed or `@`-preceded links and hostless URLs, while handling backtick and
  emoji-adjacent Markdown delimiters). Phone numbers have 7 to 15 digits in groups (including
  international dash- and dot-grouped formats), or all together after a `+`, with symmetric leading
  and trailing word boundaries, without treating signed decimals (`+3.14159265`) as phone numbers.
  Numbers follow the region's separators, including CSV and space-grouped values adjacent to masked
  dates, IPs, or phones. Dates (including lowercase ISO-8601), times and IP addresses are neither,
  and nothing inside a link or an email address is either.
- One match or copy goes straight in. Two or more open the chooser (`ClipboardChoiceWindow`, on the
  prompt thread) with at most 100 options. Cancel cancels the snippet, as with a question. Its 420 DIP
  width grows with Windows' text size, up to its screen's. A long option wraps to a second line before
  it's cut short (without splitting surrogate pairs in `ClipboardChoiceText.OneLine`), and its tooltip
  has all of it.
- For history, the engine starts a single-level async read (`ClipboardHistoryReader.StartReadAsync`)
  of up to 25 non-whitespace text copies while any questions are asked, waiting at most 2 s
  (`DefaultTimeout`) with shutdown cancellation support and per-item exception isolation. One read
  runs at a time: while one that timed out still hangs, history counts as unreadable.
  `{{clipboard:pick:<part>}}` offers the different matches across the copies, newest first. What's read
  is used for that expansion only.
- None leaves the spot empty, and the rest goes in. `ExpandedSnippet.Gaps` says why: not found,
  history off, no copies (including copies that contained only stripped control characters), or
  unreadable. Once the insertion and its guard are done, the worker shows one
  [notice at the caret](#notice-at-the-caret). `ClipboardNotice` words it, with one sentence for
  each reason. It never shows what was copied.
- In the editor, each part under **Insert variable > Clipboard** has a tooltip saying what it needs.
  Clicking a clipboard variable, or F2 on it, opens the Clipboard panel to change its copy and part,
  with examples of what counts. Both come from `ClipboardPartExamples`, which a unit test holds to
  `Find` in five regions.

### Insertion guard

`SendInput` batches don't stay whole while any low-level hook runs, so `InsertionGuard` keeps user
keys out of an insertion.

- From the match on, the hook holds the user's key events, after the key it swallowed. The insertion
  takes them over at its start marker, so keys typed straight on land after the snippet. With no
  insertion within 2 s of the first key pressed since the match, or none at all, they go back as they
  came, the swallowed key first, and the snippet is dropped. With nothing pressed, the hold waits for
  the insertion. Another window coming to the front drops them.
- The match arms no timer, and the engine runs the hold once at startup, so the first trigger compiles
  nothing on the hook's thread. Windows gives the hook about 300 ms a key before passing it on.
- Before a question or choice window opens, a held key press other than a modifier cancels the
  snippet, and what was typed goes back as typed.
- The worker sends a start marker, a key-up of VK `0xFF` with the engine's tag and the insertion id.
  It waits up to 500 ms (`DefaultMarkerWaitMs`). Without it, as when another hook swallows it, the
  guard aborts safely and returns the swallowed trigger and held keys rather than erasing unguarded.
- At the marker, the hook goes on only if the input generation hasn't moved. Then it holds every key
  event that isn't the engine's, in order. Clicks aren't held.
- The worker releases the user's modifiers in the first erase call, and records only modifiers whose
  key-ups were actually dispatched so `pressAgain` restores them before held keys go back. Discarded
  modifier releases are sent asynchronously with PTIN v2 cleanup tags; `ReleaseModifier` waits for
  hook observation or `DownstreamConsumed`, and stale cleanup tags are swallowed.
- After the end marker, held keys go back in bounded drain rounds (`MaxDrainRounds = 8`, capped by
  wall-clock `HoldCapMs`), with their own tags, so a key-up never passes its key-down. Each replay
  batch stays active until drain-marker confirmation, with bounded lookahead in `Swallows`. They go
  back only to their window, still in front. A focus change cancels the insertion.
- The guard ends after 2 s without an engine event, or at 256 held key events. Expiry replay batches
  append a trailing 8-bit `ExpiryMarker` for prompt wakeup even if an upstream hook consumes a user
  key, and `ToResend` drops unclosed modifiers along with any non-modifier shortcuts typed under an
  unclosed Ctrl/Alt/Win modifier. Typing releases its guard after 2 s and continues only if no
  non-modifier input reached the app, including returned keys. Later Enter and Tab presses and final
  cursor moves can take a short guard to release and restore a held modifier. A slow clipboard borrow
  gets a new start marker before the erase.

### Erase

- For a verified native Edit range, the worker removes the matched text through the focused control
  (`EM_REPLACESEL`), retrying prefix verification up to 3 times (15 ms apart) if the control's input
  queue is still draining and collapsing `EM_SETSEL` back to the caret if post-select verification
  fails. Classic single-line Edit controls (lacking `ES_MULTILINE`) and Rich Edit controls are marked
  `SingleLineOnly`; classic Edit controls over 256 K characters, timed-out reads, or `ES_UPPERCASE`
  / `ES_LOWERCASE` controls fall back to Backspace erase for normal expansions, while `ES_PASSWORD`
  and verified undo still refuse. Other targets receive a Backspace per text element of the typed
  part. On Windows 11 Notepad (`TargetTimingProfile.Windows11Notepad`), up to 20 keys go one per
  call, 25 ms apart, since Windows 11 Notepad drops faster keys; on standard targets
  (`TargetTimingProfile.Standard`, `KeyDelayMs = 0`) and longer erases, Backspaces go out in batches
  of up to 1,000 events.
- No call carries over 1,000 events. Synthesized virtual-key events carry hardware scan codes from
  `MapVirtualKeyW` and `KEYEVENTF_EXTENDEDKEY` for extended keys (such as `VK_LEFT`, `VK_RCONTROL`,
  `VK_RMENU`, and Win keys). Before each call, the worker checks the window, focused control,
  integrity, input generation and clicks. A failed check stops the insertion.

### Paste or type

- Automatic pastes text with a line break, or text at least `clipboard_threshold_chars` (default 5)
  long, not counting the given-back key.
- In Windows Terminal (window class `CASCADIA_HOSTING_WINDOW_CLASS`), Automatic types any snippet
  without a line break, since Terminal's `trimPaste` would drop the given-back space. Snippets with
  line breaks still paste, and Always paste still pastes there, losing the space. So does text from a
  copy or with a control character, since Terminal filters a paste but acts on what's typed.
- Text from the clipboard or clipboard history loses its control characters but tabs and line breaks
  (`ControlCharacters`). Typing into Windows Terminal or the console (`ConsoleWindowClass`) leaves
  them out too, and lines a terminal couldn't get as a paste aren't typed: the trigger stays as typed,
  with the key the hook swallowed given back in any mode, and a notice says why. With Always type,
  lines that hold copied text aren't typed into a terminal either, while lines the user wrote are.
- Timing is target-scoped via `TargetTimingProfile`:
  - `TargetTimingProfile.Windows11Notepad` (detected by `NativeInput.IsWindows11NotepadWindow`):
    300 ms after physical Backspace erases (skipped for synchronous `EM_REPLACESEL`), 350 ms paste
    settle / 150 ms floor, 25 ms per typed character plus 25 ms after `.`, `!`, `?` and line breaks.
  - `TargetTimingProfile.Standard` (all other targets): 30 ms after physical Backspace erases,
    150 ms paste settle / 50 ms floor, 0 ms per typed character or sentence boundary.
- Ctrl goes down in its own call and stays down until the target opens the clipboard, at most the
  profile's `PasteSettleMs` after the V, ending early on focus change, click, or user input. Partial
  `V` key-downs always emit `V` key-up before releasing Ctrl. If the guard expired before the chord,
  Ctrl+V goes out in one call.
- If the clipboard can't be borrowed, the worker types under the same guard. After the first key,
  there's no fallback. `\n` and `\t` are Enter and Tab presses, and `\r` is skipped.

### Clipboard borrow and restore

- The order is: guard decision, snapshot, write, erase, Ctrl+V, settle, restore, end marker. A Ctrl+V
  the user presses meanwhile is held, so it pastes their own copy.
- The snapshot copies every restorable format, skipping OLE bookkeeping formats (`DataObject` and
  `Ole Private Data`) when restorable formats are present. It refuses above 32 MB or for formats it
  can't reproduce, and the snippet is typed. Owned write/restore opens (`TryOpen(requireOwner: true)`)
  retry only owned opens so transient contention never falls back to an unowned handle mid-loop.
- The snippet carries `ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory` = 0 and `CanUploadToCloudClipboard` = 0. On restore, snapshot
  entries are published first and privacy exclusions are published afterward when
  `ClipboardPrivacy.ShouldMarkRestore` returns true (when the snapshot had neither
  `ExcludeClipboardContentFromMonitorProcessing` nor a DWORD 0 on history/cloud exclusion formats).
- On the clipboard, each line break is CR LF (`ClipboardFormats.WithClipboardLineBreaks`), as text
  there has it: the console ran two lines pasted with a lone LF between them as one.
- The restore comes at least `PasteSettleFloorMs` (50 ms standard, 150 ms Windows 11 Notepad) after
  the V once the target reads, or at `PasteSettleMs` (150 ms standard, 350 ms Notepad) if the target
  answers `WM_NULL` within 50 ms. A busy target gets up to 5 s. Then the snippet stays, and the user
  is told once per run (suppressed on shutdown cancellation).
- The restore needs the clipboard sequence number from just after our write, so a newer copy wins. The
  number is read after the clipboard is closed, since closing adds the formats Windows makes from the
  text. It counts only if our window still owns the clipboard after that (`ClipboardLoan.TakeAfterWrite`),
  so a copy made in between isn't taken for ours. The restore checks before opening the clipboard, and
  again once it's open, before emptying it: the open may have waited for an app that was copying. A
  refusal counts as skipped, not lost.
- It tries 3 times, 40 ms apart, in Core's `ClipboardHandBack`. Only an
  attempt that emptied the clipboard takes the new sequence number. One that couldn't open it changed
  nothing, so it adopts nothing.

### Cursor marker and given-back key

- The first `$|$` sets the caret. The worker presses Left once per text element after it, unless that's
  over 2,000.
- In word mode, the swallowed terminator goes back after the snippet, unless
  `word_boundary_keeps_space` is off.

### Notice at the caret

- When a snippet leaves something out, the worker shows a small notice at the text cursor
  (`NoticeBubble.Show`), such as "No email address found". It never reads or shows the clipboard.
- It's a layered tool window that's never activated, on its own thread. Keys typed while it shows go
  on into the app, and a click on it only dismisses it. One shows at a time.
- It sits under the caret with its arrow pointing at it, or above it when there's no room, inside the
  monitor's work area. It follows the light, dark and high contrast themes, the monitor's DPI and the
  text size setting. Narrator reads it through a UI Automation notification, raised 250 ms after the
  notice shows: screen readers connect to the window as it appears, and one raised before they have
  reaches none, which left a new window's first notice unannounced.
- It fades after 4 s, or later if Windows keeps notifications up longer. The user's next key-down or
  click fades it sooner, but not before it has been up 1 s. The hooks report those with
  `NoticeBubble.OnUserInput()`, which costs one `volatile` read, or one `PostMessage` while a notice
  shows. The engine's own input doesn't count.
- `CaretLocator` finds the caret: the one Windows keeps for the window's thread; then, while the
  window is in front, UI Automation's active caret (`active != 0`) or selection in the focused
  element, or that element's bottom-left; then the window's bottom middle. UI Automation runs on its
  own thread with a 400 ms total wall-clock deadline enforced across chained UIA calls, so a hung
  app can't stall the engine.

### Undo with Ctrl+Z

- The engine records an undo range only after a Unicode Edit or single-line Rich Edit confirms the
  complete insertion. Other targets keep their own undo. Expansions with a prompt or clipboard
  variable never create a record.
- Ctrl+Z in the same focused control uses the recorded range. Other key presses that can change the
  text, clicks, and focus changes invalidate it. Held Ctrl+Z auto-repeats are suppressed until the
  undo finishes or the key is released. The worker waits for modifiers to go up and checks
  that the text and caret still match before replacing the range with the original trigger; if
  pre-edit verification refuses or modifier release times out while the target, focus and input are
  unchanged, it forwards the swallowed Ctrl+Z (`Injector.ForwardUndoChord`) to the target app.

## Snippets and settings

### settings.json

`%LOCALAPPDATA%\Microsoft\PowerToys\TextExpander\settings.json` keeps flat JSON options directly in
`properties` (no `{"value": …}` wrapper objects and no environment-variable overrides).

| Key | Default | UI setting |
| --- | --- | --- |
| `snippets_path` | empty | Editor |
| `injection_backend` | `auto` | Insertion method (`auto`, `clipboard`, `type`) |
| `clipboard_threshold_chars` | 5 | Minimum length to paste |
| `require_word_boundary` | true | Wait for space or punctuation |
| `word_boundary_keeps_space` | true | Keep word-boundary space/punctuation |
| `case_sensitive` | true | Case-sensitive snippets |
| `treat_remaps_as_typing` | true | Use PowerToys Keyboard Manager remaps… |

- Both the engine and the editor honor and preserve `word_boundary_keeps_space: false` without
  rewriting `settings.json` on startup.
- `DefaultClipboardThresholdChars` must match in `TextExpanderProperties` and `InjectionPolicy`. The
  on/off switch is `enabled.TextExpander` in the general settings, which Settings sends over IPC.
- Settings and the editor use `TextExpanderSettingsUtils` (in `Settings.UI.Library`) with a single
  outer lock per operation (`Local\PowerToys.Settings.AtomicFile.<hash>` named mutex with 10 s
  timeout for the real file system; an in-memory per-instance lock for `MockFileSystem`). A write
  re-reads the file, changes only its keys, writes a flushed `.tmp` staging file, and publishes via
  backup-free `File.Replace(..., destinationBackupFileName: null, ignoreMetadataErrors: true)` or
  create-only `File.Move` with up to 5 transient retries, removing `.tmp` best-effort on failure.
- Settings and the editor read options without writing defaults. If an existing file cannot be
  read, the editor preserves it and retries a transient read failure. The **Retry** action rereads
  the settings after a parse error. Settings UI uses `SettingsUtils.Default` without a redundant
  initial refresh, and General Settings backup exports Text Expander snippets with
  `UnsafeRelaxedJsonEscaping`.
- The engine watches `settings.json` via `DebouncedFileWatcher` (250 ms debounce, 30 s error
  recovery). A missing file on fresh startup starts watching quietly with no warning or retry storm;
  an unreadable existing file changes nothing and retries up to 4 times.

### Snippets file

The file looks like `{"version": 1, "snippets": [{"trigger": "!mysig", "replacement": "Best regards,\nYour name"}]}`.

- `SnippetFile` reads and writes it for both processes, in file order. It writes indented UTF-8
  without a BOM, keeping unknown properties but not comments.
- A replacement is exact text: real line breaks and tabs, and literal backslashes. The editor saves
  `\n`, and typing skips `\r`.
- Duplicate triggers may stay, and the engine uses the last one. With case sensitivity off, triggers
  differing only by case are duplicates.
- Triggers cannot contain control characters, including tabs. Existing rows containing an invalid
  trigger remain in the editor so they can be corrected.
- General Settings backup compares the default library in file order. When the live library is
  unreadable, a new backup keeps the last valid archived copy when available. Restore can replace
  a damaged local library with a valid archived copy.
- Reading allows a BOM, comments and trailing commas. A file that isn't JSON, or has no `snippets`
  list, throws `SnippetFileFormatException` (an `IOException`) and is never written over.
- A `version` above 1 reads, but the editor won't save it.

### Where the file lives

- The default is `snippets.json` in the settings folder (`TextExpanderSnippetFileNames.Current`).
  The bug report tool deletes `TextExpander\snippets.json` from the collected report archive and
  escapes `properties/snippets_path` in `TextExpander\settings.json` so user snippet content and
  custom paths are never leaked in bug reports.
- `snippets_path` holds a full file path, with any name. `SnippetPathResolution` trims quotes and
  expands environment variables in hand-written paths. A blank or relative value means the default.
  The editor stores a selected file containing a percent token as a literal path so the chosen file
  stays selected even when it is temporarily unavailable.
- A chosen file is never created. While it's missing (including when its custom folder does not yet
  exist), the engine clears `Current` to `Snapshot.Empty` so stale triggers from a prior library
  never stay active while slow recovery stays armed.
- Text Expander doesn't sync. **Move snippets database…** copies the file somewhere, such as OneDrive,
  and uses it. **Sync from another PC…** uses an existing file. Both save `snippets_path` first, so
  the engine follows.

### Starter file, reloads and safe writes

- `TextExpanderStarter.TryCreateFile` writes six snippets only when the engine or the editor starts
  on the default path and finds no file. It moves a temporary file in without overwrite, so the first
  writer wins, and cleans up the temporary file best-effort only when creation fails.
- A default file that disappears later isn't recreated; that would break editors that save by delete
  and rename.
- The engine's `SnippetStore` is a single-track desired-state reconciler built on `SharedFileIO` and
  `DebouncedFileWatcher`, with one lock-free `volatile Snapshot` for hook reads, one short lock never
  held across I/O, watcher changes, or callbacks, atomic `Configure(filePath, isDefault, caseSensitive)`,
  watch-before-read handoff, a single-read startup path (`StartWatchingAndLoad`), a SHA-256 unchanged
  fast path, and one timer that coalesces changes (250 ms), retries failed loads up to 4 times,
  degrades to 30 s recovery while not converged, and stops completely once loaded and watched.
- The editor watches the file and settings and polls every 2 s with coalesced UI dispatches. It
  retries on an unchanged file stamp only for transient sharing/lock/truncation read failures — a
  missing or unreachable custom file stays idle until `FileArrivalWatcher` observes it arrive. Both
  keep their snippets if the bytes match.
- Only the editor writes the file, apart from the starter. If the file no longer matches the bytes it
  loaded, it reloads and refuses the save. It never merges.
- It writes `<file>.tmp-<GUID>`, then uses `File.Replace` or a create-only move, removing `.tmp-*`
  best-effort on failure only when the target file still exists and cleaning up verified canonical
  `.backup-*` files best-effort. It keeps `<file>.backup-<yyyyMMdd-HHmmss>-<GUID>` when Move
  replaces a file, when a save conflicts, or when a first save would lose comments or layout.

## Snippet editor

**Manage snippets** starts `PowerToys.TextExpander.Editor.exe`, even with the engine off. It manages
snippets and moves or switches the file. The `AppInstance` key `PowerToys_TextExpander_Editor` keeps
one instance. A disabled policy blocks it, and as administrator it edits nothing.

Rules a change must keep:

- A trigger can't be empty, contain a line break, start with an invisible byte order mark
  (`\uFEFF`), have outer spaces or repeat another. Save stays off while a problem shows.
- **Never expands** marks a row whose trigger a later row repeats, or that another trigger fires
  first. `TextExpanderTriggerReach` uses the engine's matcher and word rules.
- **Ask a question…** opens `PromptFlyout` (aligned with `ClipboardFlyout`, using standard WinUI
  `ShouldConstrainToRootBounds="True"` placement and direct commit on Add/Update/Enter/valid
  light-dismiss without transient drafts or a window preview mockup). It inserts `{{prompt:…}}`;
  turning Required off writes `{{prompt?:…}}`. A question can't be empty or contain `}`.
- All `ContentDialog` and file picker flows share a UI-thread re-entrancy guard
  (`RunExclusiveDialogAsync`) so competing dialogs cannot crash `XamlRoot`, and Ctrl+F, Delete and
  Ctrl+D shortcuts stay disabled while any dialog or picker is open.
- **Insert variable** offers only what `Variables` implements. The date guide and the preview use
  Core's `Variables`, and never read the clipboard.
- Text that looks like a variable but isn't one, such as `{{Date}}` or `{{clipboard:link:2}}`, stays
  as typed. `TextExpanderNearMiss` says so under Replacement and in the row, and **Use** puts in the
  likely variable.
- A snippet that picks from clipboard history while it's off gets a note under Replacement and in the
  Clipboard panel, with a link to Windows Settings unless a policy turned history off.
- **Refresh** re-reads the file in the editor only.
- **Open in text editor** opens a `.json` file in the app Windows uses for `.json`, and any other file
  in Notepad. So a script or shortcut chosen as the database never runs. With no app set for `.json`,
  Notepad opens it too (`TextExpanderFileAssociation`), rather than Windows asking which app to use.
- A reload advances `SnippetRevision`, so an open edit of an existing snippet must be reopened to
  save.

Accessibility contracts, checked by `TextExpanderPageMarkup` and `TextExpanderRows`:

- A row is one Tab stop, and its menu items carry their snippet in `Tag="{x:Bind}"`.
- Shift+F10, the Menu key or a right-click on a row opens its **More options** menu, the same menu as
  the row's button. Delete and Ctrl+D delete (after asking) and duplicate the snippet whose row has the
  focus. The menu shows those keys.
- After **Save**, the focus goes to the saved row, scrolled into view: the edited one, or the new one
  after **New snippet** or **Duplicate**. After a delete it goes to the next row, or the one before at
  the end, or to **New snippet** when none is left or the row isn't in the search's results.
- A row's name is "*trigger*: *text*", plus "Never expands: *reason*" when that applies.
- The trigger box's full description is the current problem. Problem and error bars announce changes.
- The snippet dialog's content is as wide as the window allows, up to what its 808 DIP maximum leaves
  inside its border and padding (`TextExpanderSnippetDialogSize`). The trigger box wraps, so its
  placeholder stays whole with large text.
- Every visible string has an English resource. UI tests find controls by AutomationId; keep those
  stable.

## Threading

- Main thread (STA): the message window, the clipboard owner and all hook callbacks.
- Worker (`PowerToys Text Expander`): prompts, variables, the clipboard and `SendInput`.
- Prompt thread (`PowerToys Text Expander prompt`): WinUI 3 prompts, started lazily on first use. A
  single hidden `PromptWindow` and `ClipboardChoiceWindow` instance are reused across expansions
  (and closed cleanly on shutdown) without calling `GC.Collect()`.
- Notice threads (`PowerToys Text Expander notice` and `PowerToys Text Expander caret`, MTA): the
  notice window (whose `NoticeAutomation` COM wrapper is disposed on shutdown), and the UI
  Automation caret lookup.
- Thread pool and timers: foreground checks, file events, retries and guard expiry.
- The main thread must keep pumping. Windows silently removes a low-level hook that misses
  `LowLevelHooksTimeout`.
- Never on the hook thread: `SendInput`, the clipboard, files, process queries, UI, waits or logging.
- The per-key path doesn't allocate, and reads the snapshot and `EngineOptions` snapshot without locks.
- Only the worker and the guard's timer send input.

## Integrity levels and security

- The engine refuses to run above medium integrity. It checks before creating its single-instance
  mutex, message window, or loading settings or snippets.
- `SendInput` can't see UIPI drops, so `InputTarget.CanDrive` (via `ForegroundTargetPolicy`) refuses
  targets above the engine's level, capped at medium, using at most a single `OpenProcess` call.
- A thread-pool check authorizes each new foreground `(HWND, PID)`. Only there does a trigger expand,
  and a refused window's keys are dropped.
- Keys typed in `PowerToys.Settings.exe` or `PowerToys.TextExpander.Editor.exe` never expand.
- Both `KeyboardHook` and `InsertionGuard` ignore `LLKHF_LOWER_IL_INJECTED` input, which would gain
  the engine's level if replayed or trigger an expansion on behalf of a lower-integrity process.
- The `ConfigureEnabledUtilityTextExpander` policy forces the module on or off. Disabled, it also stops
  the engine and the editor at startup. `PowerToys.Settings.Cli` honors it.
- Elevated Settings disables **Manage snippets**.

Privacy:

- Keys, snippets, prompt answers and clipboard text are never logged.
- The buffer, held keys and clipboard copies are zeroed when dropped. Password boxes clear the buffer
  and the undo.
- `diagnostics.txt` (written atomically via temp file + rename) shows `snippets_location=default` or
  `custom`, never a path. `BugReportTool` excludes `TextExpander\snippets.json` and redacts
  `properties/snippets_path` in `TextExpander\settings.json`.

## Limitations

- Elevated windows never expand. If PowerToys runs elevated as another account, the engine runs as
  the desktop user and may not read that account's files.
- Only `Edit`, `RichEdit` and WinForms (`WindowsForms10.EDIT.*`, `WindowsForms10.RichEdit*`) password
  boxes are detected. Web, WPF and WinUI password fields still expand.
- The hook doesn't follow IME composition, so a trigger can fire while the user is composing.
- A key typed while a question or choice window is still opening reaches the app. That drops the
  snippet, and the swallowed key is lost.
- A click during the Ctrl hold becomes Ctrl+click.
- Clipboard managers may ignore the exclusion formats; only Always type avoids the clipboard.
- The first question or choice window loads WinUI into the engine for the rest of the session.

## Debugging

- Build `PowerToys.slnx`, start the runner and attach to `PowerToys.TextExpander.exe`.
- A second engine runs with `--settings:"<path>" --instance:<name>`, with its snippets beside
  that settings file. Both engines expand.
- `--diagnostics` shows the engine's counters, and `--diagnostics-file` writes `diagnostics.txt`. The
  engine has no log file; its `Trace` output shows in DebugView. The editor logs to
  `TextExpander\Editor\Logs`.

## Tests

- `InputEngine.UnitTests`: shared input-engine primitives (`InputTagProtocol`, `TargetTimingProfile`,
  `EngineOptions`, `ForegroundTargetPolicy`, `NativeInput`, `SharedFileIO`, `DebouncedFileWatcher`).
- `TextExpander.UnitTests`: the engine's rules, from matching to the clipboard, and `EngineText`.
- `TextExpander.Editor.UnitTests`: the editor's view model, storage, shared rules and page markup.
- `Settings.UI.UnitTests` (`TextExpanderSettingsTests`, `TextExpanderSettingsUtilsTests`,
  `TextExpanderBackupTests`): the Settings page, atomic settings persistence, and backup/restore.
- `TextExpander.FuzzTests`: OneFuzz targets `FuzzSnippetFile`, `FuzzExpandSnippet` and
  `FuzzClipboardParts`.
