// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Puts a replacement into the focused window by pasting it or by typing it as layout-independent
/// KEYEVENTF_UNICODE input.
/// </summary>
internal static class Injector
{
    /// <summary>
    /// Gets or sets which injection path to use (<see cref="InjectionPolicy"/>). Backed by atomic <see cref="EngineOptions"/>.
    /// </summary>
    public static InjectionBackend Backend
    {
        get => EngineOptions.Current.Backend;
        set => EngineOptions.Update(options => options with { Backend = value });
    }

    /// <summary>
    /// Gets or sets the length at which a replacement is pasted instead of typed. Backed by atomic <see cref="EngineOptions"/>.
    /// </summary>
    public static int ClipboardThresholdChars
    {
        get => EngineOptions.Current.ClipboardThresholdChars;
        set => EngineOptions.Update(options => options with { ClipboardThresholdChars = value });
    }

    private static readonly int[] MouseButtons = [Native.VK_LBUTTON, Native.VK_RBUTTON, Native.VK_MBUTTON, Native.VK_XBUTTON1, Native.VK_XBUTTON2];
    private static readonly int[] ModifierVks = [Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_LCONTROL, Native.VK_RCONTROL, Native.VK_LMENU, Native.VK_RMENU, Native.VK_LWIN, Native.VK_RWIN];
    private static readonly int InputSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>();

    /// <summary>
    /// The upper bound, counted from the paste's V, on how long to let the target consume the paste before the
    /// clipboard is restored, and so on how long the paste keeps Ctrl down (see <see cref="HoldForRead"/>). Reached only when
    /// the target's read is never observed (see <see cref="WaitForPasteToSettle(IntPtr, Action, PasteHold)"/>).
    /// </summary>
    internal const int PasteSettleMs = 350;

    /// <summary>
    /// How long a target that isn't taking messages (busy or hung) may keep its paste pending. Its Ctrl+V is
    /// still queued, so the clipboard waits: handed back now, it would paste what the user copied instead of the snippet.
    /// Past this, the snippet stays on the clipboard and the user is told. Keys typed meanwhile are held until then, so a
    /// Ctrl+V among them waits for the clipboard too.
    /// </summary>
    internal const int PasteBusyCapMs = 5000;

    /// <summary>How long to wait for a target's answer when asking whether it's taking messages.</summary>
    internal const int ResponsiveProbeMs = 50;

    /// <summary>How often to check whether the target has picked the paste up.</summary>
    internal const int PasteSettlePollMs = 5;

    /// <summary>
    /// The shortest the settle may be cut to, however quickly the target's read is observed. It keeps a
    /// margin over the flat 120 ms that proved too short, so an early exit is never faster than a figure already known
    /// to be marginal.
    /// </summary>
    internal const int PasteSettleFloorMs = 150;

    /// <summary>
    /// Grace period after the target closes the clipboard again. It has the data by then; this
    /// only covers an application that reopens the clipboard immediately to read a second format.
    /// </summary>
    internal const int PasteSettleGraceMs = 20;

    /// <summary>
    /// The delay between injected characters on the typing path, and between the key presses of an erase up
    /// to <see cref="MaxPacedEraseKeys"/> long. Generous on purpose: Windows 11 Notepad drops and smears characters when
    /// synthetic input arrives faster, and now and then dropped a Backspace from an erase sent in one call (2 in 315
    /// expansions), leaving the trigger's first character in front of the snippet.
    /// </summary>
    internal const int KeyDelayMs = 25;

    /// <summary>
    /// The additional pause after sentence-ending characters, where editors do extra work
    /// (autocorrect, capitalization) and dropped characters cluster.
    /// </summary>
    internal const int SentenceBoundaryDelayMs = 25;

    /// <summary>
    /// The grace period before backspacing, so the erase doesn't race ahead of the target
    /// still processing the trigger's last keystrokes.
    /// </summary>
    internal const int PreBackspaceDelayMs = 15;

    /// <summary>
    /// The pause between the erase and the paste's Ctrl+V. Windows 11 Notepad keeps working on an edit for a
    /// while after it, and dropped a Ctrl+V that came meanwhile, pasting nothing. With the engine typing into Notepad, 5 in
    /// 100 pastes went wrong after 50 ms and 5 in 70 after 150 ms; after 300 ms, none in 315.
    /// </summary>
    internal const int PrePasteDelayMs = 300;

    /// <summary>
    /// How long an undo waits for the user to let go of Ctrl (and any other modifier) before it is
    /// abandoned. Backspaces sent while Ctrl is held arrive as Ctrl+Backspace, which deletes whole
    /// words in most editors.
    /// </summary>
    internal const int UndoModifierReleaseTimeoutMs = 1000;

    /// <summary>
    /// How long, after a click during an insertion, the keys held meanwhile wait for the mouse buttons to go up before
    /// they go back anyway.
    /// </summary>
    private const int ButtonReleaseTimeoutMs = 1000;

    private const int ReleasePollMs = 10;

    /// <summary>
    /// The most caret moves that place a snippet's $|$. One further back than that is left at the end of the text:
    /// placing it would take thousands of key presses.
    /// </summary>
    internal const int MaxCaretMoves = 2_000;

    /// <summary>The most key events one call sends: a longer erase or caret move goes out in parts.</summary>
    private const int MaxInputsPerCall = 1_000;

    /// <summary>
    /// The longest erase sent a key per call, <see cref="KeyDelayMs"/> apart, which takes under half a second. A longer one,
    /// such as undoing a long snippet, goes out at once.
    /// </summary>
    internal const int MaxPacedEraseKeys = 20;

    /// <summary>
    /// Gets or sets the callback invoked when the user's clipboard could not be handed back, so the loss is never silent.
    /// </summary>
    public static Action<string>? ClipboardRestoreFailed { get; set; }

    // The user's clipboard couldn't be handed back: told once the guard is over. Only the expansion worker touches it.
    private static bool _clipboardLost;

    /// <summary>
    /// Counts the Backspaces that erase <paramref name="value"/>: text elements, not UTF-16 units, so an emoji or
    /// combining sequence isn't over-deleted.
    /// </summary>
    internal static int CountDeletableUnits(string value)
    {
        if (value.Length == 0)
        {
            return 0;
        }

        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(value);
        int count = 0;
        while (enumerator.MoveNext())
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Erases <paramref name="backspaceCount"/> characters, then inserts <paramref name="text"/>, with
    /// <paramref name="guard"/> keeping the user's keys out of it.
    /// </summary>
    /// <param name="targetWindow">
    /// The window the trigger was typed into, re-checked before anything is inserted, or
    /// <see cref="IntPtr.Zero"/> when unknown.
    /// </param>
    /// <param name="inputGeneration">
    /// The input generation when the trigger matched. A key pressed or a click since then may have moved the caret, so
    /// nothing is erased or inserted.
    /// </param>
    /// <param name="givenBack">
    /// How many characters at the end of <paramref name="text"/> are the user's own keystrokes given back, such as
    /// the space that released the trigger. They don't count toward <see cref="ClipboardThresholdChars"/>.
    /// </param>
    /// <param name="fromClipboard">Whether part of <paramref name="text"/> came from a copy (see <see cref="ExpandedSnippet.HasClipboardText"/>).</param>
    /// <param name="swallowed">
    /// The key the hook swallowed for the trigger: its last character, or the space or punctuation after it in word mode.
    /// If a terminal can't be given <paramref name="text"/>, nothing is erased and it goes back, so what was typed stays
    /// as typed. Empty when nothing was swallowed.
    /// </param>
    public static bool Replace(int backspaceCount, string text, IntPtr targetWindow, IntPtr focusedWindow, int cursorLeftUnits, InsertionGuard guard, long inputGeneration, int givenBack, bool fromClipboard, string swallowed, NativeEdit.Operation? nativeEdit, Action? onUndoRefused = null)
        => ReplaceCore(
            backspaceCount,
            text,
            targetWindow,
            cursorLeftUnits,
            guard,
            inputGeneration,
            Platform.System,
            givenBack: givenBack,
            fromClipboard: fromClipboard,
            swallowed: swallowed,
            nativeEdit: nativeEdit,
            focusUnchanged: () => InputTarget.IsFocusedWindow(targetWindow, focusedWindow),
            onUndoRefused: onUndoRefused);

    internal static bool ReplaceCore(
        int backspaceCount,
        string text,
        IntPtr targetWindow,
        int cursorLeftUnits,
        InsertionGuard guard,
        long inputGeneration,
        Platform? platform = null,
        int givenBack = 0,
        bool fromClipboard = false,
        string swallowed = "",
        NativeEdit.Operation? nativeEdit = null,
        Func<bool>? focusUnchanged = null,
        Action? onUndoRefused = null)
    {
        platform ??= Platform.System;
        focusUnchanged ??= static () => true;

        Func<IntPtr, bool> canDrive = platform.CanDrive;
        Func<IntPtr> getForegroundWindow = platform.GetForegroundWindow;
        Func<IntPtr, uint> getProcessId = platform.GetProcessId;
        Func<Native.INPUT[], uint> dispatch = platform.Dispatch;
        Func<int, short> getAsyncKeyState = platform.GetAsyncKeyState;
        Action<int> sleep = platform.Sleep;
        Func<long> clock = platform.Clock;
        Func<IntPtr, bool> isWindowsTerminal = platform.IsWindowsTerminal;
        Func<IntPtr, bool> isConsole = platform.IsConsole;
        Action<IntPtr, bool> refusedInTerminal = platform.RefusedInTerminal;
        Func<bool> isOpenByTarget = () => platform.IsOpenByTarget(targetWindow);

        // Read once, as Settings can change it meanwhile: whether to paste and whether to type must agree.
        EngineOptions options = EngineOptions.Current;
        InjectionBackend backend = options.Backend;

        // How the paste's Ctrl hold went, for the settle that carries on from it.
        PasteHold hold = default;
        Func<string, IntPtr, Func<(bool Whole, bool SentAny, bool PasteQueued)>, Action, PasteOutcome> tryPaste =
            platform.TryPaste ?? ((pasteText, window, send, keepAlive) => TryPaste(pasteText, window, send, keepAlive, () => hold));

        // Cache process-integrity verification per unchanged (window, pid) for this expansion's hot loop.
        IntPtr verifiedWindow = IntPtr.Zero;
        uint verifiedPid = 0;

        // Clicks aren't held: one from now on stops the insertion, and held keys wait for the mouse buttons to go up.
        long clicks = guard.Clicks;

        // The window must still be in front and drivable, and nothing since the match may have moved the caret.
        // When an erase pause follows, defer caching so integrity is re-checked right after PreBackspaceDelayMs.
        if (!Ready(useCache: backspaceCount <= 0))
        {
            InjectionDiagnostics.RecordAbandoned();
            return false;
        }

        // A grace period, so the erase doesn't race ahead of the target still processing the trigger's last keystrokes.
        if (backspaceCount > 0)
        {
            sleep(PreBackspaceDelayMs);
        }

        IntPtr window = targetWindow != IntPtr.Zero ? targetWindow : getForegroundWindow();
        bool windowsTerminal = isWindowsTerminal(window);

        // A terminal filters control characters out of a paste, but acts on them when they're typed, so they aren't typed
        // there. Then the caret moves would count characters that didn't go in, so the caret stays at the end.
        bool terminal = windowsTerminal || isConsole(window);
        string typed = terminal ? ControlCharacters.Remove(text) : text;
        if (!ReferenceEquals(typed, text))
        {
            cursorLeftUnits = 0;
        }

        bool pasting = text.Length > 0
            && InjectionPolicy.ShouldUseClipboard(text, options.ClipboardThresholdChars, backend, givenBack, windowsTerminal, fromClipboard);
        PasteOutcome? outcome = pasting ? PasteOutcome.TargetLost : null;
        bool sentAny = false;
        bool sentPhysicalErase = false;
        bool pasteQueued = false;
        bool guarded = false;
        bool succeeded = false;
        bool refused = false;
        bool editRefused = false;
        bool editSelected = false;
        NativeEdit.Snapshot? editBefore = null;
        int editStart = 0;
        int editEnd = 0;
        string? sentEditText = null;
        bool sentEditPaste = false;
        Native.INPUT marker = default;
        int[] modifiers = [];
        Native.INPUT[] pressAgain = [];
        bool modifiersReleased = false;

        // Asked again right before anything goes out.
        if (Ready(useCache: true) && Start())
        {
            if (pasting)
            {
                // With CR LF line breaks, as the clipboard has text: the console runs pasted lines with a lone LF as one.
                outcome = tryPaste(ClipboardFormats.WithClipboardLineBreaks(text), targetWindow, () => (Insert(paste: true), sentAny, pasteQueued), () => guard.Renew());
            }

            // Typing is the fallback, inside the same guard, only when the paste was refused before anything went out. Not
            // for lines into a terminal: each Enter would run one. Always type doesn't type them there either when part came
            // from a copy. Then only the key the hook swallowed goes back, so what was typed stays as typed.
            refused = Typing() && InjectionPolicy.RefusesTypedLines(text, terminal, backend, fromClipboard);
            succeeded = outcome == PasteOutcome.Pasted || (Typing() && !refused && Insert(paste: false));
            if ((refused || editRefused) && !editSelected && swallowed.Length > 0)
            {
                _ = GiveBack();
            }
        }

        if (succeeded && sentEditText is not null)
        {
            CompleteNativeEdit(sentEditText, sentEditPaste);
        }

        // RichEdit and Windows 11 Notepad drop typing while a mouse button is down: after a click, wait for buttons up
        // only when the guard actually has held keys or released modifiers to replay.
        if (guarded && guard.Clicks != clicks && (guard.HasHeldKeys || pressAgain.Length > 0))
        {
            AwaitButtonsUp();
        }

        _ = EndGuard();
        if (!succeeded && !sentAny && editRefused && nativeEdit?.Undo is not null)
        {
            onUndoRefused?.Invoke();
        }

        if (outcome is { } pasteOutcome)
        {
            InjectionDiagnostics.RecordOutcome(pasteOutcome);
        }

        if (succeeded && Typing())
        {
            InjectionDiagnostics.RecordTypingSucceeded();
        }
        else if (Typing())
        {
            InjectionDiagnostics.RecordTypingAbandoned();
        }

        // Only now: the message box takes the focus.
        if (_clipboardLost)
        {
            _clipboardLost = false;
            ReportClipboardLoss();
        }

        // Once the guard is done, as with every notice.
        if (refused)
        {
            refusedInTerminal(window, backend == InjectionBackend.Typing);
        }

        return succeeded;

        bool VerifyTarget(bool useCache)
        {
            IntPtr foreground = getForegroundWindow();
            if (foreground == IntPtr.Zero || (targetWindow != IntPtr.Zero && foreground != targetWindow))
            {
                return false;
            }

            uint pid = getProcessId(foreground);
            if (useCache && foreground == verifiedWindow && pid != 0 && pid == verifiedPid)
            {
                return true;
            }

            if (!canDrive(foreground))
            {
                return false;
            }

            if (useCache && pid != 0)
            {
                verifiedWindow = foreground;
                verifiedPid = pid;
            }

            return true;
        }

        bool Ready(bool useCache) => guard.Unchanged(inputGeneration) && VerifyTarget(useCache) && focusUnchanged();

        bool Typing() => outcome is null or PasteOutcome.RefusedBeforeErase;

        // The guard keeps the user's keys out (see InsertionGuard). The start marker goes out alone, and nothing else until
        // the hook has decided: a discarded insertion sends only its markers, and borrows no clipboard, so a Ctrl+V the
        // user pressed first pastes what they copied. The modifiers read after the decision are exactly the ones the user
        // holds: any pressed since is held.
        bool Start()
        {
            modifiers = [];
            pressAgain = [];
            modifiersReleased = false;

            marker = InsertionGuard.Marker(guard.Begin(inputGeneration, targetWindow != IntPtr.Zero ? targetWindow : getForegroundWindow()));
            if (!DispatchExactly(dispatch, [marker]))
            {
                guard.Abandon();
                return false;
            }

            guarded = true;
            if (!guard.AwaitStart())
            {
                return false;
            }

            modifiers = HeldModifiers(getAsyncKeyState);
            return true;
        }

        void RecordReleasedModifiers(int[] releasedModifiers, uint dispatchedCount)
        {
            int released = Math.Min((int)dispatchedCount, releasedModifiers.Length);
            if (released > 0)
            {
                pressAgain = Modifiers(releasedModifiers[..released], up: false);
                modifiersReleased = true;
            }
        }

        bool ReleaseHeldModifiers()
        {
            if (modifiersReleased || modifiers.Length == 0)
            {
                return true;
            }

            if (!OnTarget())
            {
                return false;
            }

            bool whole = SendCounted(Modifiers(modifiers, up: true), out uint count);
            RecordReleasedModifiers(modifiers, count);
            return whole;
        }

        // The erase, Ctrl+V or the text, the caret moves, and the undo record. A slow clipboard borrow can outlast the
        // guard, and a modifier pressed after it reaches the app: then a new start marker decides again, and the modifiers
        // are read again, rather than erase unguarded. Nothing is erased if a click, which isn't held, moved the caret.
        bool Insert(bool paste)
        {
            // Typing skips CR, including the CR in a CR LF pair. Undo and cursor placement count only what is typed;
            // the clipboard path keeps its original text and offset.
            int left = cursorLeftUnits;
            if (!paste && typed.Contains('\r'))
            {
                if (left > 0)
                {
                    int[] elements = System.Globalization.StringInfo.ParseCombiningCharacters(typed);
                    int suffixStart = elements[Math.Max(0, elements.Length - left)];
                    left = CountDeletableUnits(typed[suffixStart..].Replace("\r", string.Empty, StringComparison.Ordinal));
                }

                typed = typed.Replace("\r", string.Empty, StringComparison.Ordinal);
            }

            bool done = (guard.Renew() || (!guard.Cancelled && Start()))
                && guard.Unchanged(inputGeneration)
                && EraseTrigger()
                && (paste ? PasteChord() : TypeText(typed))
                && (editBefore.HasValue || PlaceCaret(left));
            if (done && editBefore.HasValue)
            {
                sentEditText = paste ? text : typed;
                sentEditPaste = paste;
            }

            return done;
        }

        // Only the key the hook swallowed, with nothing erased: the trigger's last character, or the space after it.
        bool GiveBack()
        {
            string returned = terminal ? ControlCharacters.Remove(swallowed) : swallowed;
            return returned.Length > 0
                && (guard.Renew() || (!guard.Cancelled && Start()))
                && guard.Unchanged(inputGeneration)
                && ReleaseHeldModifiers()
                && TypeText(returned);
        }

        // A key per call, paced like typing: Windows 11 Notepad dropped a Backspace now and then from an erase sent in one
        // call, leaving the trigger's first character in front of the snippet. A longer erase, such as undoing a long
        // snippet, still goes out at once rather than hold the user's keys for seconds.
        bool EraseTrigger()
        {
            sentPhysicalErase = false;
            if (nativeEdit is { } edit && SelectNativeRange(edit))
            {
                if (editStart != editEnd)
                {
                    if (!OnTarget())
                    {
                        return false;
                    }

                    // This edit is addressed to the exact control. A physical Backspace could reach a different
                    // control if focus changed after the check.
                    sentAny = true;
                    if (!edit.Editor.EraseSelection()
                        || edit.Editor.Read() is not { } erased || !erased.HasCaretAt(editStart)
                        || !string.Equals(editBefore!.Value.Text.Remove(editStart, editEnd - editStart), erased.Text, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                return ReleaseHeldModifiers();
            }

            if (editRefused)
            {
                return false;
            }

            int presses = Math.Max(0, backspaceCount);
            if (presses < 2 || presses > MaxPacedEraseKeys)
            {
                if (presses > 0)
                {
                    sentPhysicalErase = true;
                }

                int[] toRelease = modifiersReleased ? [] : modifiers;
                return SendChunks(Erase(toRelease, backspaceCount), toRelease);
            }

            sentPhysicalErase = true;
            for (int i = 0; i < presses; i++)
            {
                if (i > 0)
                {
                    sleep(KeyDelayMs);
                }

                Native.INPUT[] press = [KeyDown(Native.VK_BACK), KeyUp(Native.VK_BACK)];
                int[] toRelease = i == 0 && !modifiersReleased ? modifiers : [];
                Native.INPUT[] batch = toRelease.Length > 0 ? [.. Modifiers(toRelease, up: true), .. press] : press;
                if (!OnTarget())
                {
                    return false;
                }

                bool whole = SendCounted(batch, out uint count);
                if (toRelease.Length > 0)
                {
                    RecordReleasedModifiers(toRelease, count);
                }

                if (!whole)
                {
                    return false;
                }
            }

            return true;
        }

        bool SelectNativeRange(NativeEdit.Operation edit)
        {
            if (!OnTarget() || edit.Editor.IsPassword)
            {
                editRefused = true;
                return false;
            }

            NativeEdit.Snapshot? read = edit.Editor.Read();
            if (read is not { } current)
            {
                // Verified undo must refuse when the control cannot be read; normal expansion falls back to Backspace
                // (e.g., >256K classic Edit documents, ES_UPPERCASE/ES_LOWERCASE, multiline Rich Edit, or message timeout).
                editRefused = edit.Undo is not null;
                return false;
            }

            NativeEdit.Undo? undo = edit.Undo;
            string expected = undo?.Text ?? edit.TypedPrefix;
            int caret = undo?.Caret ?? current.SelectionEnd;
            int start = undo?.Start ?? caret - expected.Length;
            if (!current.HasCaretAt(caret)
                || start < 0 || start > current.Text.Length - expected.Length
                || !current.Text.AsSpan(start, expected.Length).SequenceEqual(expected)
                || (undo is not null && !NativeEdit.Hash(current.Text).AsSpan().SequenceEqual(undo.DocumentHash))
                || !OnTarget())
            {
                editRefused = true;
                return false;
            }

            if (expected.Length > 0)
            {
                // Once we set this range, a failed verification must not type the returned key over it.
                editSelected = true;
                if (!edit.Editor.Select(start, start + expected.Length)
                    || edit.Editor.Read() is not { } selected
                    || selected.SelectionStart != start || selected.SelectionEnd != start + expected.Length
                    || !string.Equals(current.Text, selected.Text, StringComparison.Ordinal))
                {
                    editRefused = true;
                    return false;
                }
            }

            editBefore = current;
            editStart = start;
            editEnd = start + expected.Length;
            return true;
        }

        void CompleteNativeEdit(string sent, bool pasted)
        {
            NativeEdit.Operation edit = nativeEdit!;
            if (edit.CaretSuffix.Length == 0 && edit.RecordUndo is null)
            {
                return;
            }

            NativeEdit.Snapshot before = editBefore!.Value;
            string expected = NativeEdit.WithEditLineBreaks(sent);
            int insertedEnd = editStart + expected.Length;
            string caretSuffix = pasted ? edit.CaretSuffix : edit.CaretSuffix.Replace("\r", string.Empty, StringComparison.Ordinal);
            int caret = insertedEnd - NativeEdit.WithEditLineBreaks(caretSuffix).Length;

            // Pacing and clipboard settle normally leave the text in the target already. An injected batch can still
            // be queued while a synchronous message is handled. Give it a short chance to arrive before reading again.
            for (int attempt = 0; attempt < 3 && OnTarget(); attempt++)
            {
                if (edit.Editor.Read() is { } current
                    && current.HasCaretAt(insertedEnd)
                    && current.Text.Length == before.Text.Length - (editEnd - editStart) + expected.Length
                    && current.Text.AsSpan(0, editStart).SequenceEqual(before.Text.AsSpan(0, editStart))
                    && current.Text.AsSpan(editStart, expected.Length).SequenceEqual(expected)
                    && current.Text.AsSpan(insertedEnd).SequenceEqual(before.Text.AsSpan(editEnd)))
                {
                    if (caret < editStart)
                    {
                        return;
                    }

                    if (caret != insertedEnd)
                    {
                        if (!guarded && !Start())
                        {
                            return;
                        }

                        if (!OnTarget() || !edit.Editor.Select(caret, caret)
                            || edit.Editor.Read() is not { } positioned || !positioned.HasCaretAt(caret)
                            || !string.Equals(current.Text, positioned.Text, StringComparison.Ordinal))
                        {
                            return;
                        }
                    }

                    if (OnTarget())
                    {
                        edit.RecordUndo?.Invoke(new NativeEdit.Undo(editStart, caret, expected, NativeEdit.Hash(current.Text)));
                    }

                    return;
                }

                if (attempt < 2)
                {
                    sleep(15);
                }
            }
        }

        // A long typed insertion may have returned held modifiers at its cap. Hold input again and release the current
        // modifiers before moving the caret, or Left would select text with Shift or move by words with Ctrl.
        bool PlaceCaret(int left)
        {
            if (left <= 0)
            {
                return true;
            }

            if (!guarded && (!OnTarget() || !Start() || !ReleaseHeldModifiers()))
            {
                return false;
            }

            return SendChunks(Presses(Native.VK_LEFT, left));
        }

        // The end marker, after the paste's settle and restore: the keys held meanwhile go back after it all.
        bool EndGuard(bool matchReturnedKeys = true)
        {
            Native.INPUT[] restore = pressAgain;
            modifiers = [];
            pressAgain = [];
            modifiersReleased = false;
            if (guarded)
            {
                guarded = false;
                return guard.AwaitEnd(DispatchExactly(dispatch, [marker]), restore, matchReturnedKeys);
            }

            return true;
        }

        // For a second at most, with the guard kept on: keys typed meanwhile are held too.
        void AwaitButtonsUp()
        {
            long deadline = Environment.TickCount64 + ButtonReleaseTimeoutMs;
            while (Array.Exists(MouseButtons, vk => (getAsyncKeyState(vk) & 0x8000) != 0) && guard.Renew() && Environment.TickCount64 < deadline)
            {
                sleep(ReleasePollMs);
            }
        }

        // Checked before each call: once the target has lost the front, the insertion goes no further, and what the
        // guard held is dropped. Once a click, which isn't held, may have moved the caret, it goes no further either, and
        // what's held goes back where the caret is now.
        bool OnTarget()
        {
            if (guard.Cancelled || !VerifyTarget(useCache: true))
            {
                guard.Drop();
                return false;
            }

            return guard.Unchanged(inputGeneration) && guard.Clicks == clicks && focusUnchanged();
        }

        bool Send(Native.INPUT[] keys, bool mayPaste = false)
            => SendCounted(keys, out _, mayPaste);

        bool SendCounted(Native.INPUT[] keys, out uint count, bool mayPaste = false)
        {
            bool whole = DispatchExactly(dispatch, keys, out count);
            sentAny |= count > 0;
            pasteQueued |= mayPaste && count > 0;
            return whole;
        }

        // A long run goes out in parts, with the target checked before each.
        bool SendChunks(Native.INPUT[] keys, int[]? leadingModifiers = null)
        {
            for (int at = 0; at < keys.Length; at += MaxInputsPerCall)
            {
                if (!OnTarget())
                {
                    return false;
                }

                bool whole = SendCounted(keys.Length <= MaxInputsPerCall ? keys : keys[at..Math.Min(keys.Length, at + MaxInputsPerCall)], out uint count);
                if (at == 0 && leadingModifiers is { Length: > 0 })
                {
                    RecordReleasedModifiers(leadingModifiers, count);
                }

                if (!whole)
                {
                    return false;
                }
            }

            return true;
        }

        // Ctrl goes down in a call of its own and stays down after the V until the target is seen reading the clipboard, or
        // until the settle's deadline for that read: Windows 11 Notepad, still busy with the erase when the V arrived, read Ctrl
        // as it was when it got to the V, after it had gone up, and typed a "v". Held only while the guard holds the user's
        // keys, which would otherwise go in with it, and while the window is in front.
        bool PasteChord()
        {
            // Only wait after physical erase keys; synchronous EM_REPLACESEL has already updated the control.
            if (sentPhysicalErase)
            {
                sleep(PrePasteDelayMs);
            }

            if (!OnTarget())
            {
                return false;
            }

            // Unguarded, nothing holds the user's keys: the chord goes out in one call, as short as it can be.
            if (!guard.Holding)
            {
                if (Send([KeyDown(Native.VK_CONTROL), KeyDown(Native.VK_V), KeyUp(Native.VK_V), KeyUp(Native.VK_CONTROL)], mayPaste: true))
                {
                    return true;
                }

                // Cut off: never leave Ctrl down.
                _ = dispatch([KeyUp(Native.VK_CONTROL)]);
                return false;
            }

            IntPtr window = getForegroundWindow();
            bool pasted = false;
            try
            {
                // The V is a call of its own, so the target is checked before it too. The hold is timed from it.
                if (Send([KeyDown(Native.VK_CONTROL)]) && OnTarget())
                {
                    long sentAt = clock();
                    if (Send([KeyDown(Native.VK_V), KeyUp(Native.VK_V)], mayPaste: true))
                    {
                        hold = HoldForRead(isOpenByTarget, () => guard.Renew() && guard.Holding && getForegroundWindow() == window, sleep, () => clock() - sentAt);
                        pasted = true;
                    }
                }
            }
            finally
            {
                // However it ends, Ctrl is let go of, with one more try if its key-up didn't go out.
                if (!Send([KeyUp(Native.VK_CONTROL)]))
                {
                    _ = dispatch([KeyUp(Native.VK_CONTROL)]);
                    pasted = false;
                }
            }

            return pasted;
        }

        // A character per call, paced: Windows 11 Notepad drops and smears characters that arrive faster.
        bool TypeText(string chars)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                char ch = chars[i];
                if (ch == '\r')
                {
                    continue;
                }

                // Before every character, however many UTF-16 units it takes.
                if (!OnTarget())
                {
                    return false;
                }

                Native.INPUT[] keys;
                int key = 0;
                bool guardChord = false;
                int[] chordModifiers = [];
                if (ch is '\n' or '\t')
                {
                    // Real key presses: many editors ignore a literal \n delivered as a Unicode event.
                    // While already guarded, held modifiers were already released before the erase or give-back.
                    int[] held = guard.Holding ? [] : HeldModifiers(getAsyncKeyState);
                    if (held.Length > 0)
                    {
                        // Only the guard can safely release these modifiers and restore them before replaying their
                        // physical key-ups. Hold again just for this chord if the rest of the text is going in unguarded.
                        if (!Start() || !guard.Holding || !OnTarget())
                        {
                            return false;
                        }

                        guardChord = true;
                        chordModifiers = modifiers;
                        held = modifiers;
                    }

                    key = ch == '\n' ? Native.VK_RETURN : Native.VK_TAB;
                    keys = held.Length > 0 ? [.. Modifiers(held, up: true), KeyDown(key), KeyUp(key)] : [KeyDown(key), KeyUp(key)];
                }
                else if (char.IsHighSurrogate(ch) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                {
                    // A surrogate pair must reach the target as a single uninterrupted unit.
                    char low = chars[++i];
                    keys = [UnicodeDown(ch), UnicodeUp(ch), UnicodeDown(low), UnicodeUp(low)];
                }
                else
                {
                    keys = [UnicodeDown(ch), UnicodeUp(ch)];
                }

                bool sent = SendCounted(keys, out uint count);
                if (chordModifiers.Length > 0)
                {
                    RecordReleasedModifiers(chordModifiers, count);
                }

                if (sent)
                {
                    sleep(KeyDelayMs + (IsSentenceBoundary(ch) ? SentenceBoundaryDelayMs : 0));
                }
                else if (key != 0)
                {
                    // Cut off part way, a typed Enter or Tab may be left down.
                    _ = DispatchExactly(dispatch, [KeyUp(key)]);
                }

                bool drained = !guardChord || EndGuard(matchReturnedKeys: false);
                if (!sent || !drained)
                {
                    return false;
                }

                // Keys are held for HoldCapMs at most. Keep the original generation: returned keys can move the caret
                // just like fresh input, so either stops the remaining insertion. With no input, typing can continue.
                if (guarded && guard.Overdue && guard.Unchanged(inputGeneration))
                {
                    if (!EndGuard(matchReturnedKeys: false))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    private static bool IsSentenceBoundary(char ch) => ch is '.' or '!' or '?' or '\n';

    private static bool IsAuthorizedTarget(IntPtr targetWindow, Func<IntPtr, bool> canDrive, Func<IntPtr> getForegroundWindow)
    {
        IntPtr foreground = getForegroundWindow();
        return foreground != IntPtr.Zero
            && (targetWindow == IntPtr.Zero || foreground == targetWindow)
            && canDrive(foreground);
    }

    /// <summary>
    /// Pastes via the clipboard, restoring whatever the user had there. It's borrowed only once the guard has decided,
    /// so a Ctrl+V the user pressed first pastes what they copied. Snapshot capture and text publication happen in one
    /// owned clipboard lock; only after confirming our window still owns the clipboard does <paramref name="send"/>
    /// erase the trigger and paste, checking the target before each call. The paste settles, with <paramref name="keepAlive"/>
    /// keeping the guard on, and the clipboard goes back before the end marker, so a Ctrl+V among the keys held meanwhile
    /// pastes what the user copied too. <paramref name="hold"/> tells the settle how the paste's Ctrl hold went, once
    /// <paramref name="send"/> is done.
    /// </summary>
    private static PasteOutcome TryPaste(string text, IntPtr targetWindow, Func<(bool Whole, bool SentAny, bool PasteQueued)> send, Action keepAlive, Func<PasteHold> hold)
    {
        // False when text contains NUL, clipboard can't be opened owned, is too large to copy, holds an uncapturable format, or failed publication.
        if (!Clipboard.BorrowForText(text, out Clipboard.Snapshot? saved) || saved is null)
        {
            return PasteOutcome.RefusedBeforeErase;
        }

        using (saved)
        {
            // Taken right after our own write, and only while the clipboard is still ours: a copy someone made in between
            // would pass for ours, and the restore would put the user's old copy over it. That copy stays, as one made during
            // the settle would, and the snippet is typed.
            if (!Clipboard.TryCaptureSequence(static () => Clipboard.SequenceNumber, static () => Clipboard.IsOurs, out uint expectedSequence))
            {
                InjectionDiagnostics.RecordClipboardRestoreSkipped();
                return PasteOutcome.RefusedBeforeErase;
            }

            bool handBack = true;
            try
            {
                (bool pasted, bool sentAny, bool pasteQueued) = send();

                // The target reads the clipboard asynchronously; restoring at once would paste the previous contents. One
                // still busy at the cap keeps the snippet, since its Ctrl+V may yet come.
                handBack = !pasteQueued || WaitForPasteToSettle(targetWindow, keepAlive, hold());

                // Not sent at all: focus moved, a click may have moved the caret, or deciding again dropped it. The trigger is intact.
                return !sentAny ? PasteOutcome.TargetLost : pasted ? PasteOutcome.Pasted : PasteOutcome.FailedAfterErase;
            }
            finally
            {
                if (handBack)
                {
                    RestoreClipboard(saved, expectedSequence);
                }
                else if (!saved.IsEmpty)
                {
                    InjectionDiagnostics.RecordClipboardRestoreFailure();
                    _clipboardLost = true;
                }
            }
        }
    }

    /// <summary>
    /// Waits for the target to take the paste: its process opening and then closing the clipboard is direct
    /// evidence the paste was consumed. Anything not attributable to the target falls back to waiting
    /// <see cref="PasteSettleMs"/>, and longer while the target isn't taking messages. Returns false if it still
    /// isn't after <see cref="PasteBusyCapMs"/>: the clipboard must not be handed back under a pending paste. Counted
    /// from the V, as the paste's Ctrl <paramref name="hold"/> was, and a read seen during the hold counts.
    /// </summary>
    private static bool WaitForPasteToSettle(IntPtr targetWindow, Action keepAlive, PasteHold hold)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        return WaitForPasteToSettle(() => Clipboard.IsOpenByTarget(targetWindow), Thread.Sleep, () => hold.ElapsedMs + (long)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, () => IsTakingMessages(targetWindow), keepAlive, hold.ReadSeen);
    }

    /// <summary>
    /// Keeps the paste's Ctrl down until the target is seen reading the clipboard, or for <see cref="PasteSettleMs"/> after
    /// the V at most: by then a target taking messages has had its chance and the user's clipboard goes back. Ends at once
    /// when <paramref name="keepHolding"/> turns false, as a key of the user's could then reach the app with Ctrl down.
    /// Windows 11 Notepad holds the clipboard open for well under a millisecond, so the polls seldom see its read; the
    /// deadline ends the hold then. Timed by <paramref name="elapsedMs"/>, counted from the V. A busy target's paste is
    /// still waited for by the settle, but without Ctrl, which would otherwise stay down for seconds.
    /// </summary>
    internal static PasteHold HoldForRead(Func<bool> isOpenByTarget, Func<bool> keepHolding, Action<int> sleep, Func<long> elapsedMs)
    {
        for (long waited = elapsedMs(); ; waited = elapsedMs())
        {
            if (isOpenByTarget())
            {
                return new PasteHold(ReadSeen: true, waited);
            }

            if (waited >= PasteSettleMs || !keepHolding())
            {
                return new PasteHold(ReadSeen: false, waited);
            }

            sleep(PasteSettlePollMs);
        }
    }

    /// <summary>
    /// Whether <paramref name="window"/>'s thread answers a message within <see cref="ResponsiveProbeMs"/>. A window
    /// that's gone counts as answering: nothing is left to paste into.
    /// </summary>
    private static bool IsTakingMessages(IntPtr window)
        => window == IntPtr.Zero
            || !Native.IsWindow(window)
            || Native.SendMessageTimeoutW(window, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero, Native.SMTO_BLOCK | Native.SMTO_ABORTIFHUNG, ResponsiveProbeMs, out _) != IntPtr.Zero;

    /// <summary>
    /// The wait behind <see cref="WaitForPasteToSettle(IntPtr, Action, PasteHold)"/>, with the clock and the target checks
    /// passed in for tests. Timed by the clock, not by counting polls: a short sleep lasts a whole timer tick (about 15 ms),
    /// so counted 5 ms polls held the clipboard for over a second. Returns whether the clipboard may be handed back.
    /// <paramref name="keepAlive"/> runs at every check, so the guard outlasts the wait, which sends nothing of ours.
    /// <paramref name="readSeen"/> is whether the target was already seen reading the clipboard while the paste held Ctrl.
    /// </summary>
    internal static bool WaitForPasteToSettle(Func<bool> isOpenByTarget, Action<int> sleep, Func<long> elapsedMs, Func<bool>? isTakingMessages = null, Action? keepAlive = null, bool readSeen = false)
    {
        long readBy = PasteSettleMs;
        bool observedRead = readSeen;
        bool wasBusy = false;

        for (long waited = elapsedMs(); ; waited = elapsedMs())
        {
            keepAlive?.Invoke();
            if (isOpenByTarget())
            {
                observedRead = true;
            }
            else if (observedRead && waited >= PasteSettleFloorMs)
            {
                // Opened and closed again: the target has the data.
                sleep(PasteSettleGraceMs);
                return true;
            }

            // Not seen reading by now. A target taking messages had its chance; a busy one still has the Ctrl+V queued,
            // to be handled right after it answers again, so the read gets the floor from then.
            if (waited >= readBy)
            {
                if (isTakingMessages?.Invoke() != false)
                {
                    if (!wasBusy)
                    {
                        return true;
                    }

                    wasBusy = false;
                    readBy = waited + PasteSettleFloorMs;
                }
                else if (waited >= PasteBusyCapMs)
                {
                    return false;
                }
                else
                {
                    wasBusy = true;
                }
            }

            sleep(PasteSettlePollMs);
        }
    }

    /// <summary>
    /// Hands the user's clipboard back, retrying while another process holds it. Refuses when someone else wrote to the
    /// clipboard after our own write: their newer data wins, and that's a skip, not a loss. A loss is reported once the
    /// guard is over.
    /// </summary>
    private static void RestoreClipboard(Clipboard.Snapshot saved, uint expectedSequence)
    {
        ClipboardRestore result = saved.Restore(expectedSequence);
        if (result == ClipboardRestore.Superseded)
        {
            InjectionDiagnostics.RecordClipboardRestoreSkipped();
        }
        else if (result != ClipboardRestore.Restored && !saved.IsEmpty)
        {
            // Nothing was lost if the clipboard was empty.
            InjectionDiagnostics.RecordClipboardRestoreFailure();
            _clipboardLost = true;
        }
    }

    /// <summary>
    /// Tells the user their clipboard is lost, on a thread of its own, and doesn't wait: the handler opens a message
    /// box, which on the worker held up every expansion after it until someone found and closed it. Never while the
    /// guard holds keys, as the box takes the focus.
    /// </summary>
    internal static void ReportClipboardLoss()
    {
        Action<string>? report = ClipboardRestoreFailed;
        if (report is not null)
        {
            new Thread(() => report(EngineText.Get(
                "ClipboardRestoreFailed",
                "Your clipboard couldn't be restored after a snippet expanded, so what you had copied is gone.\n\nTo keep snippets from using the clipboard, open PowerToys Settings > Text Expander > Advanced, and set Insertion method to Always type."))) { IsBackground = true }.Start();
        }
    }

    /// <summary>
    /// Waits until no modifier is physically held. Returns false if one is still held after
    /// <paramref name="timeoutMs"/>, in which case the caller must not send its input.
    /// </summary>
    internal static bool WaitForModifierRelease(int timeoutMs, Func<int, bool>? isKeyDown = null)
    {
        isKeyDown ??= static vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        long deadline = Environment.TickCount64 + timeoutMs;

        while (isKeyDown(Native.VK_CONTROL)
            || isKeyDown(Native.VK_MENU)
            || isKeyDown(Native.VK_SHIFT)
            || isKeyDown(Native.VK_LWIN)
            || isKeyDown(Native.VK_RWIN))
        {
            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(ReleasePollMs);
        }

        return true;
    }

    /// <summary>
    /// Forwards a swallowed Ctrl+Z to the target window when verified undo could not proceed without editing, so the
    /// application's own undo still runs instead of silently dropping the shortcut.
    /// </summary>
    internal static bool ForwardUndoChord(
        IntPtr targetWindow,
        IntPtr focusedWindow,
        Func<int, bool>? isKeyDown = null,
        Func<IntPtr, bool>? canDrive = null,
        Func<IntPtr>? getForegroundWindow = null,
        Func<bool>? focusUnchanged = null,
        Func<Native.INPUT[], uint>? dispatch = null)
    {
        isKeyDown ??= static vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        canDrive ??= InputTarget.CanDrive;
        getForegroundWindow ??= Native.GetForegroundWindow;
        focusUnchanged ??= () => focusedWindow == IntPtr.Zero || InputTarget.IsFocusedWindow(targetWindow, focusedWindow);
        dispatch ??= Dispatch;

        if (!IsAuthorizedTarget(targetWindow, canDrive, getForegroundWindow) || !focusUnchanged())
        {
            return false;
        }

        // Never inject while Shift, Alt, or Win is held (which would turn Ctrl+Z into Redo or another shortcut).
        if (isKeyDown(Native.VK_MENU) || isKeyDown(Native.VK_SHIFT) || isKeyDown(Native.VK_LWIN) || isKeyDown(Native.VK_RWIN))
        {
            return false;
        }

        if (isKeyDown(Native.VK_CONTROL))
        {
            // Ctrl is still physically held by the user: send only Z so Ctrl stays down.
            Native.INPUT[] zOnly = [KeyDown(Native.VK_Z), KeyUp(Native.VK_Z)];
            if (!DispatchExactly(dispatch, zOnly))
            {
                _ = dispatch([KeyUp(Native.VK_Z)]);
                return false;
            }

            return true;
        }

        Native.INPUT[] chord = [KeyDown(Native.VK_CONTROL), KeyDown(Native.VK_Z), KeyUp(Native.VK_Z), KeyUp(Native.VK_CONTROL)];
        if (!DispatchExactly(dispatch, chord))
        {
            _ = dispatch([KeyUp(Native.VK_Z), KeyUp(Native.VK_CONTROL)]);
            return false;
        }

        return true;
    }

    /// <summary>
    /// The modifiers the user holds, to let go of: Backspace with Ctrl deletes whole words, and Shift or AltGr turns
    /// Ctrl+V into "paste special".
    /// </summary>
    private static int[] HeldModifiers(Func<int, short> getAsyncKeyState)
        => Array.FindAll(ModifierVks, vk => (getAsyncKeyState(vk) & 0x8000) != 0);

    /// <summary>Key-ups that let go of <paramref name="modifiers"/>, or key-downs that press them again.</summary>
    private static Native.INPUT[] Modifiers(int[] modifiers, bool up)
    {
        var keys = new Native.INPUT[modifiers.Length];
        for (int i = 0; i < modifiers.Length; i++)
        {
            int vk = modifiers[i];
            keys[i] = up ? KeyUp(vk) : KeyDown(vk);
            if (vk is Native.VK_RCONTROL or Native.VK_RMENU or Native.VK_LWIN or Native.VK_RWIN)
            {
                keys[i].U.Ki.DwFlags |= Native.KEYEVENTF_EXTENDEDKEY;
            }
        }

        return keys;
    }

    /// <summary>
    /// The start of an insertion, in one array: the modifiers the user holds let go of, and the erase.
    /// </summary>
    private static Native.INPUT[] Erase(int[] modifiers, int backspaceCount)
    {
        Native.INPUT[] releases = Modifiers(modifiers, up: true);
        var keys = new Native.INPUT[releases.Length + (2 * Math.Max(0, backspaceCount))];
        releases.CopyTo(keys, 0);
        AddPresses(keys, releases.Length, Native.VK_BACK, backspaceCount);
        return keys;
    }

    private static Native.INPUT[] Presses(int vk, int count)
    {
        var keys = new Native.INPUT[Math.Max(0, count) * 2];
        AddPresses(keys, 0, vk, count);
        return keys;
    }

    /// <summary>Puts <paramref name="count"/> presses of <paramref name="vk"/> in <paramref name="keys"/> at <paramref name="next"/>, and returns where they end.</summary>
    private static int AddPresses(Native.INPUT[] keys, int next, int vk, int count)
    {
        for (int i = 0; i < count; i++)
        {
            keys[next++] = KeyDown(vk);
            keys[next++] = KeyUp(vk);
        }

        return next;
    }

    private static bool DispatchExactly(
        Func<Native.INPUT[], uint> dispatch,
        Native.INPUT[] inputs)
        => DispatchExactly(dispatch, inputs, out _);

    private static bool DispatchExactly(
        Func<Native.INPUT[], uint> dispatch,
        Native.INPUT[] inputs,
        out uint inserted)
    {
        inserted = dispatch(inputs);
        if (inserted == (uint)inputs.Length)
        {
            return true;
        }

        InjectionDiagnostics.RecordSendInputFailure();
        return false;
    }

    /// <summary>
    /// Hands input to the system. Returns the number of events actually inserted, which is zero
    /// when another thread has called BlockInput. A non-zero count is not proof of delivery:
    /// UIPI discards events further down without reporting anything.
    /// </summary>
    internal static uint Dispatch(Native.INPUT[] inputs)
    {
        if (inputs.Length == 0)
        {
            return 0;
        }

        return Native.SendInput((uint)inputs.Length, inputs, InputSize);
    }

    private static Native.INPUT KeyDown(int vk) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = (ushort)vk,
                DwFlags = 0,
                DwExtraInfo = KeyboardHook.InjectionSignature,
            },
        },
    };

    private static Native.INPUT KeyUp(int vk) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = (ushort)vk,
                DwFlags = Native.KEYEVENTF_KEYUP,
                DwExtraInfo = KeyboardHook.InjectionSignature,
            },
        },
    };

    private static Native.INPUT UnicodeDown(char ch) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = 0,
                WScan = ch,
                DwFlags = Native.KEYEVENTF_UNICODE,
                DwExtraInfo = KeyboardHook.InjectionSignature,
            },
        },
    };

    private static Native.INPUT UnicodeUp(char ch) => new()
    {
        Type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            Ki = new Native.KEYBDINPUT
            {
                WVk = 0,
                WScan = ch,
                DwFlags = Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP,
                DwExtraInfo = KeyboardHook.InjectionSignature,
            },
        },
    };

    /// <summary>Platform dependencies for <see cref="ReplaceCore"/>, defaulting to the live Win32 implementations.</summary>
    internal sealed record Platform
    {
        public static Platform System { get; } = new();

        public Func<IntPtr, bool> CanDrive { get; init; } = InputTarget.CanDrive;

        public Func<IntPtr> GetForegroundWindow { get; init; } = Native.GetForegroundWindow;

        public Func<IntPtr, uint> GetProcessId { get; init; } = static hwnd => Native.GetWindowThreadProcessId(hwnd, out uint pid) == 0 ? 0 : pid;

        public Func<string, IntPtr, Func<(bool Whole, bool SentAny, bool PasteQueued)>, Action, PasteOutcome>? TryPaste { get; init; }

        public Func<Native.INPUT[], uint> Dispatch { get; init; } = Injector.Dispatch;

        public Func<int, short> GetAsyncKeyState { get; init; } = Native.GetAsyncKeyState;

        public Action<int> Sleep { get; init; } = Thread.Sleep;

        public Func<IntPtr, bool> IsOpenByTarget { get; init; } = Clipboard.IsOpenByTarget;

        public Func<long> Clock { get; init; } = static () => (long)global::System.Diagnostics.Stopwatch.GetElapsedTime(0).TotalMilliseconds;

        public Func<IntPtr, bool> IsWindowsTerminal { get; init; } = InputTarget.IsWindowsTerminal;

        public Func<IntPtr, bool> IsConsole { get; init; } = InputTarget.IsConsole;

        public Action<IntPtr, bool> RefusedInTerminal { get; init; } = TerminalNotice.ShowRefusal;
    }
}
