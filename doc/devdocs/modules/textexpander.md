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
| `src/modules/textexpander/TextExpander` | The engine, `WinUI3Apps\PowerToys.TextExpander.exe`. |
| `src/modules/textexpander/TextExpander.Core` | Shared rules: `SnippetFile`, `SnippetTemplate`, `Variables`, `TriggerIndex`, `WordBoundaryRules`, `SnippetPathResolution`, `SingleFileWatcher`, `TextExpanderStarter`, `ControlCharacters`, and `ClipboardParts`/`ClipboardVariable` value parsing. |
| `src/modules/textexpander/TextExpander.Editor` | The editor, `WinUI3Apps\PowerToys.TextExpander.Editor.exe`. |
| `src/settings-ui/Settings.UI/SettingsXAML/Views/TextExpanderPage.xaml`, `src/settings-ui/Settings.UI/ViewModels/TextExpanderViewModel.cs` | The Settings page. |
| `src/settings-ui/Settings.UI.Library/TextExpanderSettings.cs`, `TextExpanderProperties.cs`, `TextExpanderSettingsUtils.cs` | The `settings.json` schema and guarded `settings.json` access. |
| `src/modules/textexpander/TextExpander.UnitTests`, `.Editor.UnitTests`, `.FuzzTests` | [Tests](#tests). |

- The engine references only Core and `GPOWrapper`. Core references neither Settings nor WinUI.
- The engine's own words (the prompt, its notices and its error dialogs) come from
  `TextExpander\Strings\en-us\Resources.resw`, built into `PowerToys.TextExpander.pri` and read
  through `EngineText`. `PowerToysLanguage` reads `%LOCALAPPDATA%\Microsoft\PowerToys\language.json`
  to apply PowerToys' language override once (without mutating `CultureInfo.CurrentCulture`) and
  compute RTL layout for `NoticeBubble`. Both the engine and the editor deploy and load
  `WinUI3Apps\PowerToys.TextExpander.ico`.
- The module interface starts the engine, found relative to its own DLL, with
  `<runner pid> --instance:powertoys --settings:"<settings.json>"`, created
  `CREATE_SUSPENDED`, attached to an anonymous Job Object
  (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK`) so runner crashes
  leave no orphan engine, and then resumed. An elevated runner (or one whose token cannot be read,
  failing closed) launches the engine via `run_non_elevated` with the shell process as parent so no
  elevated token passes on; when started at logon before Explorer (`GetShellWindow() == nullptr`),
  `enable()` runs a bounded cancellable retry loop (10 attempts, 1 s apart), and calling `enable()`
  after an unexpected engine exit relaunches it.
- `disable()` and `destroy()` share one shutdown path that cancels any pending shell retry, signals
  the auto-reset `TEXT_EXPANDER_EXIT_EVENT`, waits up to 5 s on `disable()` or 1.5 s on `destroy()`
  when signaled (terminating immediately if signaling fails), then terminates with a 0.5 s wait if
  the engine has not exited, and closes the process and Job Object handles only after the wait
  completes. `destroy()` does not emit `Trace::EnableTextExpander(false)`.
- The mutex `Local\PowerToys.TextExpander.SingleInstance` plus `.<instance>` allows one engine per
  session. The engine exits with the runner, on the exit event, or on `WM_ENDSESSION` (`wParam != 0`),
  with deterministic `try/finally` cleanup in `Program.Main`. Shutdown cancels unanswered prompts and
  choices, then waits up to 10 s for the worker to finish any clipboard restoration.
- The engine opens the runner's process before anything that can be slow, such as reading the
  library, and follows it from then on, before its message window and any error it shows. A runner
  that closes while the engine starts is still seen to go: before the message window exists, the
  engine just ends, since nothing has started that needs undoing. A runner already gone when the
  engine looks, or whose id a newer process now has, ends the engine at once. An engine asked to stop
  that is still running 15 s later ends itself.

## How an expansion works

### Keyboard hook and typed buffer

- `KeyboardHook` installs `WH_KEYBOARD_LL`, `WH_MOUSE_LL` and a foreground WinEvent hook. Each key
  event goes to `InsertionGuard.Swallows` first, and only key-downs reach matching.
- `HostInputTags.Classify` ignores the engine's tag and Keyboard Manager's suppressed keys (`0x111`).
  `0x110` bypasses the runner's hotkeys but remains input here, including Quick Accent's edits.
  Other injected input, like the touch keyboard, is typing.
- With `treat_remaps_as_typing` off, keys with Keyboard Manager's bit `0x1` aren't matched. The
  engine's random tag sets that bit, so Keyboard Manager's key remaps skip it.
- Keys count in the foreground window unless its check refused it, and never in standard password
  boxes. `ToUnicodeEx` uses that window's layout and flag `0x4`, which keeps dead-key state intact.
- The key after a dead key never releases or completes a trigger. The app keeps the accent until that
  key comes, so swallowing it would leave the accent to take the erase's first Backspace. An accent
  that doesn't combine counts with the key after it, and Backspace after a dead key only drops it.
- The foreground event can name a window before Windows reports it in front, as Windows Terminal
  does for a new window. Then the first key typed there asks for the check, deduplicated per
  `(HWND, PID)` so concurrent foreground and key-path checks never race or drop an already
  authorized result. Keys typed while it runs count, but nothing expands until the window passes.
- Navigation keys, shortcuts, clicks and focus changes clear the buffer, but AltGr types. The buffer
  holds max(256, 2 × (longest trigger + 2)) characters and keeps its newest half when full.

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
- `PromptHost` shows a single lazily-created reusable WinUI 3 `PromptWindow` (switching between
  question and clipboard-choice panels) on its own thread through a single-start bootstrapper. If
  the WinUI prompt host is unavailable, `PromptHost.Ask` / `PromptHost.Choose` displays a localized
  pure-Win32 `NoticeBubble` and cancels the expansion. Meanwhile the hook is suspended, and only keys
  or clicks in the target window drop the work. On completion, `PromptWindow` invokes acceptance
  before hiding, clears `IsAlwaysOnTop` and hides before clearing input/undo history/options, and
  completes its task only after hiding finishes (avoiding focus-return races and eliminating
  window-destruction leaks/GC pauses).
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
  Links start with `https://`, `http://` or `www.` on a valid boundary (rejecting word-prefixed or
  `@`-preceded links and hostless URLs, while handling backtick delimiters). Phone numbers have 7
  to 15 digits in groups, or all together after a `+`, with symmetric leading and trailing word
  boundaries. Numbers follow the region's separators. Dates, times and IP addresses are neither, and
  nothing inside a link or an email address is either.
- One match or copy goes straight in. Two or more open the chooser (`PromptWindow`, on the
  prompt thread) with at most 100 options. Cancel cancels the snippet, as with a question. Its 420 DIP
  width grows with Windows' text size, up to its screen's. A long option wraps to a second line before
  it's cut short, and its tooltip has all of it.
- For history, the engine reads up to 25 text copies on another thread while any questions are asked,
  waiting at most 2 s. One read runs at a time: while one that timed out still hangs, history counts
  as unreadable. `{{clipboard:pick:<part>}}` offers the different matches across the copies,
  newest first. What's read is used for that expansion only.
- None leaves the spot empty, and the rest goes in. `ExpandedSnippet.Gaps` says why: not found,
  history off, no copies, or unreadable. Once the insertion and its guard are done, the worker shows
  one [notice at the caret](#notice-at-the-caret). `ClipboardNotice` words it, with one sentence for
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
  It waits up to 2 s. Without it, as when another hook swallows it, the insertion goes in unguarded,
  unless a key other than a modifier was pressed since the match: then what was typed goes back.
- At the marker, the hook goes on only if the input generation hasn't moved. Then it holds every key
  event that isn't the engine's, in order. Clicks aren't held.
- The worker releases the user's modifiers in the first erase call, and presses them again before held
  keys go back.
- After the end marker, held keys go back in bounded drain rounds (`MaxDrainRounds = 8`, capped by
  wall-clock `HoldCapMs`), with their own tags, so a key-up never passes its key-down. Each replay
  batch stays active until drain-marker confirmation, with bounded lookahead in `Swallows`. They go
  back only to their window, still in front. A focus change cancels the insertion.
- The guard ends after 2 s without an engine event, or at 256 held key events. Typing releases its
  guard after 2 s and continues only if no non-modifier input reached the app, including returned
  keys. Expiry keeps newer keys behind the replay of older held keys. Later Enter and Tab presses
  and final cursor moves can take a short guard to release and restore a held modifier.
  A slow clipboard borrow gets a new start marker before the erase.

### Erase

- For a verified native Edit range, the worker removes the matched text through the focused control
  (`EM_REPLACESEL`). Classic Edit controls over 256 K characters, timed-out reads, or `ES_UPPERCASE`
  / `ES_LOWERCASE` controls fall back to Backspace erase for normal expansions, while `ES_PASSWORD`
  and verified undo still refuse. Other targets receive a Backspace per text element of the typed
  part. Up to 20 keys go one per call, 25 ms apart, since Windows 11 Notepad drops faster keys. Longer
  erases go at once.
- No call carries over 1,000 events. Before each call, the worker checks the window, focused control,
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
- Ctrl+V goes 300 ms after physical Backspace erases, since Notepad drops a Ctrl+V during an edit
  (skipped when synchronous `EM_REPLACESEL` erased the trigger without sending Backspaces). Ctrl goes
  down in its own call. Notepad reads it late, so it stays down until the target opens the clipboard,
  at most 350 ms after the V. Unguarded, Ctrl+V is one call.
- If the clipboard can't be borrowed, the worker types under the same guard. After the first key,
  there's no fallback.
- Typing sends one character per call, 25 ms apart, plus 25 ms after `.`, `!`, `?` and line breaks.
  `\n` and `\t` are Enter and Tab presses, and `\r` is skipped.

### Clipboard borrow and restore

- The order is: guard decision, single-lock snapshot + write, erase, Ctrl+V, settle, restore, end
  marker. A Ctrl+V the user presses meanwhile is held, so it pastes their own copy.
- The borrow opens the clipboard once as our message window, snapshots every format (refusing above
  32 MB or for formats it can't reproduce, in which case the snippet is typed), and writes the
  snippet under that same lock.
- The snippet carries `ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory` = 0 and `CanUploadToCloudClipboard` = 0. So does the restored
  clipboard, unless it had one already.
- On the clipboard, each line break is CR LF (`ClipboardFormats.WithClipboardLineBreaks`), as text
  there has it: the console ran two lines pasted with a lone LF between them as one.
- The restore comes at least 150 ms after the V, once the target reads. Otherwise, it comes at 350 ms,
  if the target answers `WM_NULL` within 50 ms. A busy target gets up to 5 s. Then the snippet stays,
  and the user is told once per run.
- The restore needs the clipboard sequence number from just after our write, so a newer copy wins. The
  number is read after the clipboard is closed, since closing adds the formats Windows makes from the
  text. It counts only if our window still owns the clipboard after that (`Clipboard.TryCaptureSequence`),
  so a copy made in between isn't taken for ours. `Clipboard` performs a single-layer restore loop,
  comparing `Clipboard.SequenceNumber` against the captured sequence number before opening and again
  once open before emptying, so a newer copy always wins and counts as skipped, not lost.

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
  window is in front, UI Automation's caret or selection in the focused element, or that element's
  bottom-left; then the window's bottom middle. UI Automation runs on its own thread and is given up
  after 400 ms, so a hung app can't stall the engine.

### Undo with Ctrl+Z

- The engine records an undo range only after a Unicode Edit or single-line Rich Edit confirms the
  complete insertion. Other targets keep their own undo. Expansions with a prompt or clipboard
  variable never create a record.
- Ctrl+Z in the same focused control uses the recorded range. Other key presses that can change the
  text, clicks, and focus changes invalidate it. The worker waits for modifiers to go up and checks
  that the text and caret still match before replacing the range with the original trigger; if
  pre-edit verification refuses or modifier release times out while the target, focus and input are
  unchanged, it forwards the swallowed Ctrl+Z (`Injector.ForwardUndoChord`) to the target app.

## Snippets and settings

### settings.json

`%LOCALAPPDATA%\Microsoft\PowerToys\TextExpander\settings.json` keeps the options as bare JSON
values in `properties`.

| Key | Default | UI |
| --- | --- | --- |
| `snippets_path` | empty | Editor |
| `injection_backend` | `auto` | Insertion method |
| `clipboard_threshold_chars` | 5 | Minimum length to paste |
| `require_word_boundary` | true | Wait for space or punctuation |
| `word_boundary_keeps_space` | true | — |
| `case_sensitive` | true | Case-sensitive snippets |
| `treat_remaps_as_typing` | true | Use PowerToys Keyboard Manager remaps… |

- Backends are `auto`, `clipboard` and `type`.
- Both the engine and the editor honor and preserve `word_boundary_keeps_space: false` without
  rewriting `settings.json` on startup.
- `DefaultClipboardThresholdChars` must match in `TextExpanderSettings` and `InjectionPolicy`. The
  on/off switch is `enabled.TextExpander` in the general settings, which Settings sends over IPC.
- Settings and the editor use `TextExpanderSettingsUtils`, where writes serialize through an exclusive
  `settings.json.lock` file beside `settings.json` with a bounded retry timeout via `IFileSystem`,
  while reads retry transient `IOException`s lock-free against atomic file replacement. A write re-reads
  the file, changes only its keys, writes a flushed `.tmp` staging file, and publishes atomically via
  `File.Move(..., overwrite: true)` with transient retries, removing `.tmp` best-effort on failure.
  `TextExpanderSettings` and `TextExpanderProperties` serialize only the defined schema properties.
- Settings and the editor read options without writing defaults. If an existing file cannot be
  read, the editor preserves it and retries a transient read failure. The **Retry** action rereads
  the settings after a parse error. Both read and write the flat settings shape. Settings UI uses
  `SettingsUtils.Default` without a redundant initial refresh, and General Settings backup exports
  Text Expander snippets with `UnsafeRelaxedJsonEscaping`.
- The engine reads 250 ms after a change. An unreadable file changes nothing, and it retries 4 times.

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
  list, throws `SnippetFileFormatException` (an `IOException`) and is never written over. Write
  failures propagate standard `IOException` / `UnauthorizedAccessException`.
- A `version` above 1 reads, but the editor won't save it.

### Where the file lives

- The default is `snippets.json` in the settings folder. The bug report tool allow-lists only
  `TextExpander\settings.json` (with `properties/snippets_path` masked), `TextExpander\diagnostics.txt`,
  `TextExpander\Editor\Logs`, and `TextExpander\ModuleInterface\Logs`, excluding snippets, backups,
  temporary files, and `settings.json.lock`.
- `snippets_path` holds a standard Windows full file path, with any name. `SnippetPathResolution`
  trims outer whitespace and expands environment variables only when the trimmed path is not already
  fully qualified. A blank or relative value means the default.
- A chosen file is never created. While it's missing, there are no snippets.
- Text Expander doesn't sync. **Move snippets database…** copies the file somewhere, such as OneDrive,
  and uses it. **Sync from another PC…** uses an existing file. Both save `snippets_path` first, so
  the engine follows.

### Starter file, reloads and safe writes

- `TextExpanderStarter.TryCreateFile` writes six snippets only when the engine or the editor starts
  on the default path and finds no file. It moves a temporary file in without overwrite, so the first
  writer wins, and cleans up the temporary file best-effort only when creation fails.
- A default file that disappears later isn't recreated; that would break editors that save by delete
  and rename.
- The engine's `SnippetStore` publishes an immutable `volatile Snapshot` for lock-free hook reads,
  serializes reloads under `_reloadLock` while using a short `_stateLock` (never held across I/O or
  callbacks) to coordinate state and its `FileSystemWatcher`, and uses a timer to coalesce changes
  (250 ms), retry failed loads up to 4 times, and poll every 30 s while the library or watcher is
  unavailable.
- The editor watches the file and settings through `SingleFileWatcher` with coalesced UI dispatches,
  stopping background polling while the directory `FileSystemWatcher` is healthy on a local volume and
  polling every 2 s only when the watcher is unavailable, the path is a UNC share, or a transient
  sharing/lock/truncation read failure requested a retry. A missing or unreachable custom file stays
  idle until `SingleFileWatcher` observes it arrive. The editor keeps its snippets if the file bytes match.
- Only the editor writes the file, apart from the starter. If the file no longer matches the bytes it
  loaded, it reloads and refuses the save. It never merges.
- It writes and flushes `<file>.tmp-<GUID>`, then publishes it with `File.Move(temp, target, overwrite)`
  (with `overwrite: false` when creating a new file or rebuilding a missing default file) and cleans up
  `.tmp-*` on failure. It keeps `<file>.backup-<yyyyMMdd-HHmmss>-<GUID>` when Move replaces a file or
  when a first save of a hand-edited file would lose comments or layout.

## Snippet editor

**Manage snippets** starts `PowerToys.TextExpander.Editor.exe`, even with the engine off. It manages
snippets and moves or switches the file. The `AppInstance` key `PowerToys_TextExpander_Editor` keeps
one instance. A disabled policy blocks it, and as administrator it edits nothing. Settings passes
`--runner-pid:<runner pid>`, and the editor closes when that runner exits, as Settings does. It closes
as its close button does, so a snippet with changes not saved yet asks first. An editor opened again
from a newer PowerToys closes with that one too.

Rules a change must keep:

- A trigger can't be empty, contain a line break or control character, have outer spaces, or repeat
  another. Save stays off while a problem shows.
- **Never expands** marks a row whose trigger a later row repeats, or that another trigger fires
  first. `TriggerIndex.FindBlocker` uses the engine's matcher and word rules.
- **Ask a question…** opens `PromptFlyout` (aligned with `ClipboardFlyout`, using standard WinUI
  `ShouldConstrainToRootBounds="True"` placement and direct commit on Add/Update/Enter/valid
  light-dismiss without transient drafts or a window preview mockup). It inserts `{{prompt:…}}`;
  turning Required off writes `{{prompt?:…}}`. A question can't be empty or contain `}`.
- All `ContentDialog` and file picker flows share a UI-thread reentrancy guard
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
- Prompt thread (`PowerToys Text Expander prompt`): hosts one reusable hidden WinUI 3 `PromptWindow`,
  started on first use and closed cleanly during engine shutdown (avoiding repeated window teardown
  and microsoft/microsoft-ui-xaml#12210 title-bar leaks).
- Notice threads (`PowerToys Text Expander notice` and `PowerToys Text Expander caret`, MTA): the
  notice window, and the UI Automation caret lookup.
- Thread pool and timers: foreground checks, file events, retries and guard expiry.
- The main thread must keep pumping. Windows silently removes a low-level hook that misses
  `LowLevelHooksTimeout`.
- Never on the hook thread: `SendInput`, the clipboard, files, process queries, UI, waits or logging.
- The per-key path doesn't allocate, and reads the snapshot and `volatile` options without locks.
- Only the worker and the guard's timer send input.

## Integrity levels and security

- The engine refuses to run above medium integrity. It checks before it loads settings or snippets.
- `SendInput` can't see UIPI drops, so `InputTarget.CanDrive` refuses targets above the engine's level,
  capped at medium.
- A thread-pool check authorizes each new foreground window. Only there does a trigger expand, and a
  refused window's keys are dropped.
- Keys typed in `PowerToys.Settings.exe` or `PowerToys.TextExpander.Editor.exe` never expand.
- The guard never holds `LLKHF_LOWER_IL_INJECTED` input, which would gain the engine's level if sent
  again. Matching doesn't check this flag.
- The `ConfigureEnabledUtilityTextExpander` policy forces the module on or off. Disabled, it also stops
  the engine and the editor at startup. `PowerToys.Settings.Cli` honors it.
- Elevated Settings disables **Manage snippets**.

Privacy:

- Keys, snippets, prompt answers and clipboard text are never logged.
- The buffer, held keys and clipboard copies are zeroed when dropped. Password boxes clear the buffer
  and the undo.
- `diagnostics.txt` shows `snippets_location=default` or `custom`, never a path.

## Limitations

- Elevated windows never expand. If PowerToys runs elevated as another account, the engine runs as
  the desktop user and may not read that account's files.
- Only `Edit`, `RichEdit` and WinForms password boxes are detected. Web, WPF and WinUI password fields
  still expand.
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
- Posting the registered window message `PowerToys.TextExpander.ShowDiagnostics` with `wParam = 1`
  to the engine's message window exports machine-readable counters to `diagnostics.txt` (used by UI
  tests). The engine has no log file; its `Trace` output shows in DebugView. The editor logs to
  `TextExpander\Editor\Logs`.

## Tests

- `TextExpander.UnitTests`: the engine's rules, from matching to the clipboard, and `EngineText`.
  `EngineLifecycleTests` start `PowerToys.TextExpander.exe` itself for a runner that closes, before
  the engine starts or while it reads its settings, and fail if the engine outlives it.
- `TextExpander.Editor.UnitTests`: the editor's view model, storage, shared rules and page markup.
- `Settings.UI.UnitTests` (`TextExpanderSettingsTests`): the Settings page.
- `TextExpander.FuzzTests`: OneFuzz targets `FuzzSnippetFile`, `FuzzExpandSnippet` and
  `FuzzClipboardParts`.
