// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Puts a replacement into the focused window by pasting it or by typing it as layout-independent
/// KEYEVENTF_UNICODE input.
/// </summary>
internal static class Injector
{
    private static readonly Action<int> DefaultSleep = Thread.Sleep;

    /// <summary>
    /// Gets or sets which injection path to use (<see cref="InjectionPolicy"/>).
    /// Backed by the atomic <see cref="EngineOptions"/> snapshot in <see cref="Program"/>.
    /// </summary>
    public static InjectionBackend Backend
    {
        get => InjectionPolicy.ParseBackend(Program.CurrentOptions.InjectionMode, InjectionBackend.Auto);
        set => Program.UpdateOptions(options => options with { InjectionMode = ToModeString(value) });
    }

    /// <summary>
    /// Gets or sets the length at which a replacement is pasted instead of typed.
    /// Backed by the atomic <see cref="EngineOptions"/> snapshot in <see cref="Program"/>.
    /// </summary>
    public static int ClipboardThresholdChars
    {
        get => Program.CurrentOptions.ClipboardThresholdChars;
        set => Program.UpdateOptions(options => options with { ClipboardThresholdChars = value });
    }

    /// <summary>
    /// Gets or sets how long a target that isn't taking messages (busy or hung) may keep its paste pending. Its Ctrl+V is
    /// still queued, so the clipboard waits: handed back now, it would paste what the user copied instead of the snippet.
    /// Past this, the snippet stays on the clipboard and the user is told. Keys typed meanwhile are held until then, so a
    /// Ctrl+V among them waits for the clipboard too.
    /// </summary>
    public static int PasteBusyCapMs { get; set; } = 5000;

    /// <summary>Gets or sets how long to wait for a target's answer when asking whether it's taking messages.</summary>
    public static int ResponsiveProbeMs { get; set; } = 50;

    /// <summary>Gets or sets how often to check whether the target has picked the paste up.</summary>
    public static int PasteSettlePollMs { get; set; } = 5;

    /// <summary>
    /// Gets or sets grace period after the target closes the clipboard again. It has the data by then; this
    /// only covers an application that reopens the clipboard immediately to read a second format.
    /// </summary>
    public static int PasteSettleGraceMs { get; set; } = 20;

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
    /// The longest erase sent a key per call, spaced by <see cref="TargetTimingProfile.KeyDelayMs"/> apart.
    /// A longer erase goes out at once.
    /// </summary>
    internal const int MaxPacedEraseKeys = 20;

    /// <summary>Gets or sets how many times to try handing the user's clipboard back before giving up.</summary>
    public static int RestoreAttempts { get; set; } = 3;

    /// <summary>Gets or sets pause between those attempts, to let whoever holds the clipboard let go.</summary>
    public static int RestoreRetryDelayMs { get; set; } = 40;

    /// <summary>
    /// Gets or sets the callback invoked when the user's clipboard could not be handed back, so the loss is never silent.
    /// </summary>
    public static Action<string>? ClipboardRestoreFailed { get; set; }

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

        var enumerator = StringInfo.GetTextElementEnumerator(value);
        int count = 0;
        while (enumerator.MoveNext())
        {
            count++;
        }

        return count;
    }

    internal static string ToModeString(InjectionBackend backend) => backend switch
    {
        InjectionBackend.Clipboard => "clipboard",
        InjectionBackend.Typing => "type",
        _ => "auto",
    };

    /// <summary>
    /// Erases <paramref name="backspaceCount"/> characters, then inserts <paramref name="text"/>, with
    /// <paramref name="guard"/> keeping the user's keys out of it.
    /// </summary>
    public static bool Replace(
        int backspaceCount,
        string text,
        IntPtr targetWindow,
        IntPtr focusedWindow,
        int cursorLeftUnits,
        InsertionGuard guard,
        long inputGeneration,
        int givenBack,
        bool fromClipboard,
        string swallowed,
        NativeEdit.Operation? nativeEdit,
        Action? onUndoRefused = null,
        CancellationToken cancellationToken = default)
        => ReplaceCore(
            backspaceCount,
            text,
            targetWindow,
            cursorLeftUnits,
            InputTarget.CanDrive,
            guard,
            inputGeneration,
            givenBack: givenBack,
            fromClipboard: fromClipboard,
            swallowed: swallowed,
            nativeEdit: nativeEdit,
            focusUnchanged: () => InputTarget.IsFocusedWindow(targetWindow, focusedWindow),
            onUndoRefused: onUndoRefused,
            cancellationToken: cancellationToken);

    internal static bool ReplaceCore(
        int backspaceCount,
        string text,
        IntPtr targetWindow,
        int cursorLeftUnits,
        Func<IntPtr, bool> canDrive,
        InsertionGuard guard,
        long inputGeneration,
        Func<IntPtr>? getForegroundWindow = null,
        Func<string, IntPtr, Func<(bool Whole, bool SentAny, bool PasteQueued)>, Action, PasteOutcome>? tryPaste = null,
        Func<Native.INPUT[], uint>? dispatch = null,
        Func<int, short>? getAsyncKeyState = null,
        Action<int>? sleep = null,
        int givenBack = 0,
        Func<bool>? isOpenByTarget = null,
        Func<long>? clock = null,
        Func<IntPtr, bool>? isWindowsTerminal = null,
        bool fromClipboard = false,
        Func<IntPtr, bool>? isConsole = null,
        Action<IntPtr, bool>? refusedInTerminal = null,
        string swallowed = "",
        NativeEdit.Operation? nativeEdit = null,
        Func<bool>? focusUnchanged = null,
        Action? onUndoRefused = null,
        Func<IntPtr, bool>? isSlowTarget = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canDrive);

        getForegroundWindow ??= Native.GetForegroundWindow;
        dispatch ??= Dispatch;
        getAsyncKeyState ??= Native.GetAsyncKeyState;
        sleep ??= DefaultSleep;
        isOpenByTarget ??= () => Clipboard.IsOpenByTarget(targetWindow);
        clock ??= static () => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;
        isWindowsTerminal ??= InputTarget.IsWindowsTerminal;
        isConsole ??= InputTarget.IsConsole;
        refusedInTerminal ??= TerminalNotice.ShowRefusal;
        focusUnchanged ??= static () => true;
        isSlowTarget ??= InputTarget.IsWindows11Notepad;

        // Read options once so backend and clipboard threshold stay consistent throughout this insertion.
        EngineOptions options = Program.CurrentOptions;
        InjectionBackend backend = InjectionPolicy.ParseBackend(options.InjectionMode, InjectionBackend.Auto);
        int clipboardThresholdChars = options.ClipboardThresholdChars;

        // Clicks aren't held: one from now on stops the insertion, and held keys wait for the mouse buttons to go up.
        long clicks = guard.Clicks;

        // The window must still be in front and drivable, and nothing since the match may have moved the caret.
        if (!Ready())
        {
            InjectionDiagnostics.RecordOutcome(PasteOutcome.TargetLost);
            return false;
        }

        IntPtr window = targetWindow != IntPtr.Zero ? targetWindow : getForegroundWindow();
        TargetTimingProfile timing = isSlowTarget(window) ? TargetTimingProfile.Windows11Notepad : TargetTimingProfile.Standard;

        // How the paste's Ctrl hold went, for the settle that carries on from it.
        PasteHold hold = default;
        bool clipboardLost = false;
        tryPaste ??= (pasteText, target, send, keepAlive) => TryPaste(pasteText, target, send, keepAlive, () => hold, timing, () => clipboardLost = true, cancellationToken);

        // A grace period, so the erase doesn't race ahead of the target still processing the trigger's last keystrokes.
        if (backspaceCount > 0 && timing.PreBackspaceDelayMs > 0)
        {
            sleep(timing.PreBackspaceDelayMs);
        }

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
            && InjectionPolicy.ShouldUseClipboard(text, clipboardThresholdChars, backend, givenBack, windowsTerminal, fromClipboard);
        PasteOutcome outcome = pasting ? PasteOutcome.TargetLost : PasteOutcome.NotAttempted;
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
        int editCaret = 0;
        string? sentEditText = null;
        bool sentEditPaste = false;
        Native.INPUT marker = default;
        int[] modifiers = [];
        Native.INPUT[] pressAgain = [];

        // Asked again right before anything goes out.
        if (Ready() && Start())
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
        else
        {
            outcome = PasteOutcome.TargetLost;
        }

        if (succeeded && sentEditText is not null)
        {
            CompleteNativeEdit(sentEditText, sentEditPaste);
        }

        // RichEdit and Windows 11 Notepad drop typing while a mouse button is down: after a click, what's held goes back
        // once none is.
        if (guarded && guard.Clicks != clicks)
        {
            AwaitButtonsUp();
        }

        _ = EndGuard();
        if (!succeeded && !sentAny && editRefused && nativeEdit?.Undo is not null)
        {
            onUndoRefused?.Invoke();
        }

        // Pre-delivery refusals or target loss where nothing was sent count as TargetLost, not mid-delivery TypingAbandoned.
        if (!succeeded && !sentAny && Typing())
        {
            outcome = PasteOutcome.TargetLost;
        }

        InjectionDiagnostics.RecordOutcome(outcome);
        if (succeeded && Typing())
        {
            InjectionDiagnostics.RecordTypingSucceeded();
        }
        else if (Typing() && sentAny)
        {
            InjectionDiagnostics.RecordTypingAbandoned();
        }

        // Only now: the message box takes the focus. Never pop a modal dialog during shutdown cancellation.
        if (clipboardLost && !cancellationToken.IsCancellationRequested)
        {
            ReportClipboardLoss();
        }

        // Once the guard is done, as with every notice.
        if (refused)
        {
            refusedInTerminal(window, backend == InjectionBackend.Typing);
        }

        return succeeded;

        bool Ready() => guard.Unchanged(inputGeneration) && IsAuthorizedTarget(targetWindow, canDrive, getForegroundWindow) && focusUnchanged();

        bool Typing() => outcome is PasteOutcome.NotAttempted or PasteOutcome.RefusedBeforeErase;

        // The guard keeps the user's keys out (see InsertionGuard). The start marker goes out alone, and nothing else until
        // the hook has decided: a discarded insertion sends only its markers, and borrows no clipboard, so a Ctrl+V the
        // user pressed first pastes what they copied. Modifiers are sampled here, and pressAgain is populated only after
        // modifier key-ups are actually dispatched.
        bool Start()
        {
            pressAgain = [];
            marker = InsertionGuard.Marker(guard.Begin(inputGeneration, targetWindow != IntPtr.Zero ? targetWindow : getForegroundWindow()));
            if (!DispatchExactly(dispatch, [marker]))
            {
                guard.Abandon();
                return false;
            }

            if (!guard.AwaitStart())
            {
                guarded = guard.Holding;
                return false;
            }

            guarded = true;

            modifiers = HeldModifiers(getAsyncKeyState);
            return true;
        }

        void RecordReleasedModifiers(int[] vks, int count)
        {
            if (count <= 0)
            {
                return;
            }

            var restored = new List<Native.INPUT>(pressAgain.Length + count);
            restored.AddRange(pressAgain);
            for (int i = 0; i < count; i++)
            {
                ushort vk = (ushort)vks[i];
                bool exists = false;
                for (int j = 0; j < restored.Count; j++)
                {
                    if (restored[j].U.Ki.WVk == vk)
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    restored.Add(KeyDown(vk));
                }
            }

            pressAgain = [.. restored];
        }

        bool ReleaseModifiers(int[] toRelease)
        {
            if (toRelease.Length == 0)
            {
                return true;
            }

            if (!OnTarget())
            {
                return false;
            }

            bool whole = SendWithCount(Modifiers(toRelease, up: true), out uint count);
            RecordReleasedModifiers(toRelease, (int)Math.Min(count, (uint)toRelease.Length));
            return whole;
        }

        // The erase, Ctrl+V or the text, and the caret moves. A slow clipboard borrow can outlast the
        // guard, and a modifier pressed after it reaches the app: then a new start marker decides again, and the modifiers
        // are read again, rather than erase unguarded. Nothing is erased if a click, which isn't held, moved the caret.
        bool Insert(bool paste)
        {
            // Typing skips CR, including the CR in a CR LF pair. Caret placement counts only what is typed;
            // the clipboard path keeps its original text and offset.
            int left = cursorLeftUnits;
            if (!paste && typed.Contains('\r'))
            {
                if (left > 0)
                {
                    int[] elements = StringInfo.ParseCombiningCharacters(typed);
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
            => (guard.Renew() || (!guard.Cancelled && Start()))
                && guard.Unchanged(inputGeneration)
                && TypeText(terminal ? ControlCharacters.Remove(swallowed) : swallowed);

        // A key per call on slow targets (Windows 11 Notepad), or in chunks on standard targets.
        bool EraseTrigger()
        {
            sentPhysicalErase = false;
            if (nativeEdit is { } edit && SelectNativeRange(edit))
            {
                if (editStart != editEnd)
                {
                    if (!OnTarget())
                    {
                        _ = edit.Editor.Select(editCaret, editCaret);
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

                return ReleaseModifiers(modifiers);
            }

            if (editRefused)
            {
                return false;
            }

            int presses = Math.Max(0, backspaceCount);
            if (presses < 2 || presses > MaxPacedEraseKeys || timing.KeyDelayMs <= 0)
            {
                if (presses > 0)
                {
                    sentPhysicalErase = true;
                }

                Native.INPUT[] keys = Erase(modifiers, presses);
                for (int at = 0; at < keys.Length; at += MaxInputsPerCall)
                {
                    if (!OnTarget())
                    {
                        return false;
                    }

                    Native.INPUT[] chunk = keys.Length <= MaxInputsPerCall ? keys : keys[at..Math.Min(keys.Length, at + MaxInputsPerCall)];
                    bool whole = SendWithCount(chunk, out uint count);
                    if (at == 0 && modifiers.Length > 0 && count > 0)
                    {
                        RecordReleasedModifiers(modifiers, (int)Math.Min(count, (uint)modifiers.Length));
                    }

                    if (!whole)
                    {
                        return false;
                    }
                }

                return true;
            }

            sentPhysicalErase = true;
            for (int i = 0; i < presses; i++)
            {
                if (i > 0)
                {
                    sleep(timing.KeyDelayMs);
                }

                if (!OnTarget())
                {
                    return false;
                }

                Native.INPUT[] press = [KeyDown(Native.VK_BACK), KeyUp(Native.VK_BACK)];
                Native.INPUT[] batch = i == 0 ? [.. Modifiers(modifiers, up: true), .. press] : press;
                bool whole = SendWithCount(batch, out uint count);
                if (i == 0 && modifiers.Length > 0 && count > 0)
                {
                    RecordReleasedModifiers(modifiers, (int)Math.Min(count, (uint)modifiers.Length));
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
            NativeEdit.Undo? undo = edit.Undo;
            string expected = undo?.Text ?? edit.TypedPrefix;
            NativeEdit.Snapshot current = default;
            int start = 0;
            int caret = 0;
            bool matched = false;

            // A synchronous WM_GETTEXT/EM_GETSEL can run before the last typed prefix characters finish
            // draining into the control's input queue. Retry briefly before refusing.
            int maxAttempts = undo is null && expected.Length > 0 ? 3 : 1;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                if (!OnTarget() || edit.Editor.IsPassword)
                {
                    editRefused = true;
                    return false;
                }

                NativeEdit.Snapshot? read = edit.Editor.Read();
                if (read is not { } snapshot)
                {
                    // Verified undo must refuse when the control cannot be read; normal expansion falls back to Backspace
                    // (e.g., >256K classic Edit documents, ES_UPPERCASE/ES_LOWERCASE, multiline Rich Edit, or message timeout).
                    editRefused = undo is not null;
                    return false;
                }

                caret = undo?.Caret ?? snapshot.SelectionEnd;
                start = undo?.Start ?? caret - expected.Length;
                if (snapshot.HasCaretAt(caret)
                    && start >= 0 && start <= snapshot.Text.Length - expected.Length
                    && snapshot.Text.AsSpan(start, expected.Length).SequenceEqual(expected)
                    && (undo is null || NativeEdit.Hash(snapshot.Text).AsSpan().SequenceEqual(undo.DocumentHash)))
                {
                    if (!OnTarget())
                    {
                        editRefused = true;
                        return false;
                    }

                    current = snapshot;
                    matched = true;
                    break;
                }

                if (attempt + 1 < maxAttempts)
                {
                    sleep(15);
                }
            }

            if (!matched)
            {
                editRefused = true;
                return false;
            }

            if (expected.Length > 0)
            {
                // Once we set this range, a failed verification collapses EM_SETSEL back to the caret
                // and does not type the returned key over an uncertain selection state.
                editSelected = true;
                if (!edit.Editor.Select(start, start + expected.Length))
                {
                    editRefused = true;
                    return false;
                }

                if (edit.Editor.Read() is not { } selected
                    || selected.SelectionStart != start || selected.SelectionEnd != start + expected.Length
                    || !string.Equals(current.Text, selected.Text, StringComparison.Ordinal)
                    || !OnTarget())
                {
                    _ = edit.Editor.Select(caret, caret);
                    editRefused = true;
                    return false;
                }
            }

            editBefore = current;
            editStart = start;
            editEnd = start + expected.Length;
            editCaret = caret;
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
            string expected = ClipboardFormats.WithClipboardLineBreaks(sent);
            int insertedEnd = editStart + expected.Length;
            string caretSuffix = pasted ? edit.CaretSuffix : edit.CaretSuffix.Replace("\r", string.Empty, StringComparison.Ordinal);
            int caret = insertedEnd - ClipboardFormats.WithClipboardLineBreaks(caretSuffix).Length;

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

            if (!guarded && (!OnTarget() || !Start() || !ReleaseModifiers(modifiers)))
            {
                return false;
            }

            return SendChunks(Presses(Native.VK_LEFT, left));
        }

        // The end marker, after the paste's settle and restore: the keys held meanwhile go back after it all.
        bool EndGuard(bool matchReturnedKeys = true)
        {
            Native.INPUT[] toRestore = pressAgain;
            pressAgain = [];
            if (guarded)
            {
                guarded = false;
                return guard.AwaitEnd(DispatchExactly(dispatch, [marker]), toRestore, matchReturnedKeys);
            }

            return true;
        }

        // For a second at most, with the guard kept on: keys typed meanwhile are held too.
        void AwaitButtonsUp()
        {
            int[] buttons = [Native.VK_LBUTTON, Native.VK_RBUTTON, Native.VK_MBUTTON, Native.VK_XBUTTON1, Native.VK_XBUTTON2];
            long deadline = Environment.TickCount64 + ButtonReleaseTimeoutMs;
            while (Array.Exists(buttons, vk => (getAsyncKeyState(vk) & 0x8000) != 0) && guard.Renew() && Environment.TickCount64 < deadline)
            {
                sleep(ReleasePollMs);
            }
        }

        // Checked before each call: once the target has lost the front, the insertion goes no further, and what the
        // guard held is dropped. Once a click, which isn't held, may have moved the caret, it goes no further either, and
        // what's held goes back where the caret is now.
        bool OnTarget()
        {
            if (guard.Cancelled || !IsAuthorizedTarget(targetWindow, canDrive, getForegroundWindow))
            {
                guard.Drop();
                return false;
            }

            return guard.Unchanged(inputGeneration) && guard.Clicks == clicks && focusUnchanged();
        }

        bool SendWithCount(Native.INPUT[] keys, out uint count, bool mayPaste = false)
        {
            bool whole = DispatchExactly(dispatch, keys, out count);
            sentAny |= count > 0;
            pasteQueued |= mayPaste && count > 0;
            return whole;
        }

        bool Send(Native.INPUT[] keys, bool mayPaste = false)
            => SendWithCount(keys, out _, mayPaste);

        // A long run goes out in parts, with the target checked before each.
        bool SendChunks(Native.INPUT[] keys)
        {
            for (int at = 0; at < keys.Length; at += MaxInputsPerCall)
            {
                if (!OnTarget() || !Send(keys.Length <= MaxInputsPerCall ? keys : keys[at..Math.Min(keys.Length, at + MaxInputsPerCall)]))
                {
                    return false;
                }
            }

            return true;
        }

        // Ctrl goes down in a call of its own and stays down after the V until the target is seen reading the clipboard, or
        // until the settle's deadline for that read. Held only while the guard holds the user's keys, the window is in front,
        // and no click/input/focus change occurred.
        bool PasteChord()
        {
            // Only wait after physical erase keys; synchronous EM_REPLACESEL has already updated the control.
            if (sentPhysicalErase && timing.PrePasteDelayMs > 0)
            {
                sleep(timing.PrePasteDelayMs);
            }

            if (!OnTarget())
            {
                return false;
            }

            // Unguarded, nothing holds the user's keys: the chord goes out in one call, as short as it can be.
            if (!guard.Holding)
            {
                if (SendWithCount([KeyDown(Native.VK_CONTROL), KeyDown(Native.VK_V), KeyUp(Native.VK_V), KeyUp(Native.VK_CONTROL)], out uint count, mayPaste: true))
                {
                    return true;
                }

                // Cut off part way: release only keys that were actually pressed down.
                if (count == 2)
                {
                    _ = DispatchExactly(dispatch, [KeyUp(Native.VK_V), KeyUp(Native.VK_CONTROL)]);
                }
                else if (count is 1 or 3)
                {
                    _ = DispatchExactly(dispatch, [KeyUp(Native.VK_CONTROL)]);
                }

                return false;
            }

            IntPtr foreground = getForegroundWindow();
            bool ctrlDown = false;
            bool pasted = false;
            try
            {
                // The V is a call of its own, so the target is checked before it too. The hold is timed from it.
                if (SendWithCount([KeyDown(Native.VK_CONTROL)], out uint ctrlSent))
                {
                    ctrlDown = true;
                    if (OnTarget())
                    {
                        long sentAt = clock();
                        if (SendWithCount([KeyDown(Native.VK_V), KeyUp(Native.VK_V)], out uint vSent, mayPaste: true))
                        {
                            hold = HoldForRead(
                                isOpenByTarget,
                                () => guard.Renew() && guard.Holding && getForegroundWindow() == foreground && guard.Clicks == clicks && guard.Unchanged(inputGeneration) && focusUnchanged(),
                                sleep,
                                () => clock() - sentAt,
                                timing.PasteSettleMs);
                            pasted = true;
                        }
                        else if (vSent == 1)
                        {
                            // Partial [V down, V up]: release V so it is never left stuck down.
                            _ = DispatchExactly(dispatch, [KeyUp(Native.VK_V)]);
                        }
                    }
                }
                else if (ctrlSent > 0)
                {
                    ctrlDown = true;
                }
            }
            finally
            {
                if (ctrlDown)
                {
                    // Release Ctrl via DispatchExactly without polluting sentAny, with one retry if the first key-up failed.
                    if (!DispatchExactly(dispatch, [KeyUp(Native.VK_CONTROL)]))
                    {
                        _ = DispatchExactly(dispatch, [KeyUp(Native.VK_CONTROL)]);
                        pasted = false;
                    }
                }
            }

            return pasted;
        }

        // A character per call, paced per the target's timing profile.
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
                int[] held = [];
                int key = 0;
                bool guardChord = false;
                if (ch is '\n' or '\t')
                {
                    // Real key presses: many editors ignore a literal \n delivered as a Unicode event.
                    held = HeldModifiers(getAsyncKeyState);
                    if (held.Length > 0 && !guard.Holding)
                    {
                        // Only the guard can safely release these modifiers and restore them before replaying their
                        // physical key-ups. Hold again just for this chord if the rest of the text is going in unguarded.
                        if (!Start() || !guard.Holding || !OnTarget())
                        {
                            return false;
                        }

                        guardChord = true;
                        held = modifiers;
                    }

                    key = ch == '\n' ? Native.VK_RETURN : Native.VK_TAB;
                    keys = [.. Modifiers(held, up: true), KeyDown(key), KeyUp(key)];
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

                bool sent = SendWithCount(keys, out uint count);
                if (held.Length > 0 && count > 0)
                {
                    RecordReleasedModifiers(held, (int)Math.Min(count, (uint)held.Length));
                }

                if (sent)
                {
                    int delay = timing.KeyDelayMs + (IsSentenceBoundary(ch) ? timing.SentenceBoundaryDelayMs : 0);
                    if (delay > 0)
                    {
                        sleep(delay);
                    }
                }
                else if (key != 0 && count == (uint)(held.Length + 1))
                {
                    // Cut off after KeyDown(key) without KeyUp(key): release Enter/Tab so it is never left down.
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
    /// Pastes via the clipboard, restoring whatever the user had there.
    /// </summary>
    private static PasteOutcome TryPaste(
        string text,
        IntPtr targetWindow,
        Func<(bool Whole, bool SentAny, bool PasteQueued)> send,
        Action keepAlive,
        Func<PasteHold> hold,
        TargetTimingProfile timing,
        Action onClipboardLost,
        CancellationToken cancellationToken)
    {
        // Null when the clipboard can't be read, is too large to copy, or holds something we couldn't put back.
        using ClipboardSnapshot? saved = Clipboard.Snapshot();
        if (saved is null)
        {
            return PasteOutcome.RefusedBeforeErase;
        }

        ClipboardWrite write = Clipboard.SetText(text, saved);
        if (write == ClipboardWrite.Refused)
        {
            return PasteOutcome.RefusedBeforeErase; // clipboard untouched; nothing to put back
        }

        // Taken right after our own write, and only while the clipboard is still ours: a copy someone made in between
        // would pass for ours, and the restore would put the user's old copy over it. That copy stays, as one made during
        // the settle would, and the snippet is typed.
        if (ClipboardLoan.TakeAfterWrite(() => Clipboard.SequenceNumber, () => Clipboard.IsOurs) is not { } loan)
        {
            InjectionDiagnostics.RecordClipboardRestoreSkipped();
            return PasteOutcome.RefusedBeforeErase;
        }

        bool handBack = true;
        try
        {
            // Verified, not assumed: SetClipboardData can succeed and still leave other data on the clipboard.
            if (write == ClipboardWrite.Failed || !Clipboard.HoldsText(text))
            {
                return PasteOutcome.RefusedBeforeErase;
            }

            (bool pasted, bool sentAny, bool pasteQueued) = send();

            // The target reads the clipboard asynchronously; restoring at once would paste the previous contents. One
            // still busy at the cap (or on shutdown cancellation while hung) keeps the snippet, since its Ctrl+V may yet come.
            handBack = !pasteQueued || WaitForPasteToSettle(targetWindow, keepAlive, hold(), timing, cancellationToken);

            // Not sent at all: focus moved, a click may have moved the caret, or deciding again dropped it. The trigger is intact.
            return !sentAny ? PasteOutcome.TargetLost : pasted ? PasteOutcome.Pasted : PasteOutcome.FailedAfterErase;
        }
        finally
        {
            if (handBack)
            {
                RestoreClipboard(saved, loan, onClipboardLost);
            }
            else if (!saved.IsEmpty)
            {
                InjectionDiagnostics.RecordClipboardRestoreFailure();
                onClipboardLost();
            }
        }
    }

    private static bool WaitForPasteToSettle(IntPtr targetWindow, Action keepAlive, PasteHold hold, TargetTimingProfile timing, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        return WaitForPasteToSettle(
            () => Clipboard.IsOpenByTarget(targetWindow),
            DefaultSleep,
            () => hold.ElapsedMs + (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds,
            () => IsTakingMessages(targetWindow),
            keepAlive,
            hold.ReadSeen,
            timing,
            cancellationToken);
    }

    /// <summary>
    /// Keeps the paste's Ctrl down until the target is seen reading the clipboard, or for <paramref name="pasteSettleMs"/>
    /// after the V at most. Ends at once when <paramref name="keepHolding"/> turns false.
    /// </summary>
    internal static PasteHold HoldForRead(
        Func<bool> isOpenByTarget,
        Func<bool> keepHolding,
        Action<int> sleep,
        Func<long> elapsedMs,
        int? pasteSettleMs = null)
    {
        int settleBudget = pasteSettleMs ?? TargetTimingProfile.Standard.PasteSettleMs;
        int poll = Math.Max(1, PasteSettlePollMs);
        for (long waited = elapsedMs(); ; waited = elapsedMs())
        {
            if (isOpenByTarget())
            {
                return new PasteHold(ReadSeen: true, waited);
            }

            if (waited >= settleBudget || !keepHolding())
            {
                return new PasteHold(ReadSeen: false, waited);
            }

            sleep(poll);
        }
    }

    /// <summary>
    /// Whether <paramref name="window"/>'s thread answers a message within <see cref="ResponsiveProbeMs"/>. A window
    /// that's gone counts as answering: nothing is left to paste into.
    /// </summary>
    private static bool IsTakingMessages(IntPtr window)
        => window == IntPtr.Zero
            || !Native.IsWindow(window)
            || Native.SendMessageTimeoutW(window, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero, Native.SMTO_BLOCK | Native.SMTO_ABORTIFHUNG, (uint)Math.Max(1, ResponsiveProbeMs), out _) != IntPtr.Zero;

    /// <summary>
    /// Waits for the target to consume the paste using <paramref name="timing"/>'s settle budget and floor.
    /// Respects <paramref name="cancellationToken"/> while preserving the safety invariant: never returns
    /// <see langword="true"/> (which would restore the clipboard prematurely) if the target is still hung or unsettled.
    /// </summary>
    internal static bool WaitForPasteToSettle(
        Func<bool> isOpenByTarget,
        Action<int> sleep,
        Func<long> elapsedMs,
        Func<bool>? isTakingMessages = null,
        Action? keepAlive = null,
        bool readSeen = false,
        TargetTimingProfile? timing = null,
        CancellationToken cancellationToken = default)
    {
        TargetTimingProfile profile = timing ?? TargetTimingProfile.Standard;
        int budget = profile.PasteSettleMs;
        if (budget <= 0)
        {
            return true;
        }

        int poll = Math.Max(1, PasteSettlePollMs);
        int floor = Math.Min(profile.PasteSettleFloorMs, budget);
        long cap = Math.Max(budget, PasteBusyCapMs);
        long readBy = budget;
        bool observedRead = readSeen;
        bool wasBusy = false;

        for (long waited = elapsedMs(); ; waited = elapsedMs())
        {
            keepAlive?.Invoke();
            if (isOpenByTarget())
            {
                observedRead = true;
            }
            else if (observedRead && waited >= floor)
            {
                // Opened and closed again: the target has the data.
                if (PasteSettleGraceMs > 0)
                {
                    sleep(PasteSettleGraceMs);
                }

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
                    readBy = waited + floor;
                }
                else if (waited >= cap || cancellationToken.IsCancellationRequested)
                {
                    // Never restore clipboard prematurely while a target is still hung.
                    return false;
                }
                else
                {
                    wasBusy = true;
                }
            }
            else if (cancellationToken.IsCancellationRequested)
            {
                // Cancelled before paste settled: leave snippet on clipboard rather than restoring prematurely.
                return false;
            }

            if (cancellationToken.CanBeCanceled && ReferenceEquals(sleep, DefaultSleep))
            {
                if (cancellationToken.WaitHandle.WaitOne(poll))
                {
                    return false;
                }
            }
            else
            {
                sleep(poll);
            }
        }
    }

    /// <summary>
    /// Hands the user's clipboard back, retrying while another process holds it. Refuses when someone else wrote to the
    /// clipboard after our own write: their newer data wins, and that's a skip, not a loss.
    /// </summary>
    private static void RestoreClipboard(ClipboardSnapshot saved, ClipboardLoan loan, Action onClipboardLost)
    {
        ClipboardRestore result = HandBack(saved.Restore, loan, () => Clipboard.SequenceNumber, () => Clipboard.IsOurs, Thread.Sleep);
        if (result == ClipboardRestore.Superseded)
        {
            InjectionDiagnostics.RecordClipboardRestoreSkipped();
        }
        else if (result != ClipboardRestore.Restored && !saved.IsEmpty)
        {
            // Nothing was lost if the clipboard was empty.
            InjectionDiagnostics.RecordClipboardRestoreFailure();
            onClipboardLost();
        }
    }

    /// <summary>
    /// The attempts behind <see cref="RestoreClipboard"/>: Core's <see cref="ClipboardHandBack.Run"/> with this class's
    /// <see cref="RestoreAttempts"/> and <see cref="RestoreRetryDelayMs"/>.
    /// </summary>
    internal static ClipboardRestore HandBack(Func<Func<uint, bool>, ClipboardRestore> restore, ClipboardLoan loan, Func<uint> sequence, Func<bool> stillOurs, Action<int> sleep)
        => ClipboardHandBack.Run(restore, loan, sequence, stillOurs, sleep, RestoreAttempts, RestoreRetryDelayMs);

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
    /// <paramref name="timeoutMs"/> or if <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    internal static bool WaitForModifierRelease(int timeoutMs, Func<int, bool>? isKeyDown = null, CancellationToken cancellationToken = default)
    {
        isKeyDown ??= static vk => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        long deadline = Environment.TickCount64 + timeoutMs;

        while (isKeyDown(Native.VK_CONTROL)
            || isKeyDown(Native.VK_MENU)
            || isKeyDown(Native.VK_SHIFT)
            || isKeyDown(Native.VK_LWIN)
            || isKeyDown(Native.VK_RWIN))
        {
            if (cancellationToken.IsCancellationRequested || Environment.TickCount64 >= deadline)
            {
                return false;
            }

            if (cancellationToken.CanBeCanceled)
            {
                if (cancellationToken.WaitHandle.WaitOne(ReleasePollMs))
                {
                    return false;
                }
            }
            else
            {
                Thread.Sleep(ReleasePollMs);
            }
        }

        return !cancellationToken.IsCancellationRequested;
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
    {
        int[] modifiers = [Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_LCONTROL, Native.VK_RCONTROL, Native.VK_LMENU, Native.VK_RMENU, Native.VK_LWIN, Native.VK_RWIN];
        return Array.FindAll(modifiers, vk => (getAsyncKeyState(vk) & 0x8000) != 0);
    }

    /// <summary>Key-ups that let go of <paramref name="modifiers"/>, or key-downs that press them again.</summary>
    private static Native.INPUT[] Modifiers(int[] modifiers, bool up)
    {
        var keys = new Native.INPUT[modifiers.Length];
        for (int i = 0; i < modifiers.Length; i++)
        {
            keys[i] = up ? KeyUp(modifiers[i]) : KeyDown(modifiers[i]);
        }

        return keys;
    }

    /// <summary>The start of an insertion, in one array: the modifiers the user holds let go of, and the erase.</summary>
    private static Native.INPUT[] Erase(int[] modifiers, int backspaceCount)
    {
        Native.INPUT[] releases = Modifiers(modifiers, up: true);
        int backspaces = Math.Max(0, backspaceCount);
        var keys = new Native.INPUT[releases.Length + (2 * backspaces)];
        releases.CopyTo(keys, 0);
        _ = AddPresses(keys, releases.Length, Native.VK_BACK, backspaces);
        return keys;
    }

    private static Native.INPUT[] Presses(int vk, int count)
    {
        var keys = new Native.INPUT[Math.Max(0, count) * 2];
        _ = AddPresses(keys, 0, vk, count);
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

        return Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
    }

    private static Native.INPUT KeyDown(int vk)
    {
        ushort key = (ushort)vk;
        return new Native.INPUT
        {
            Type = Native.INPUT_KEYBOARD,
            U = new Native.InputUnion
            {
                Ki = new Native.KEYBDINPUT
                {
                    WVk = key,
                    WScan = NativeInput.MapVirtualKeyToScanCode(key),
                    DwFlags = NativeInput.IsExtendedKey(key) ? Native.KEYEVENTF_EXTENDEDKEY : 0,
                    DwExtraInfo = KeyboardHook.InjectionSignature,
                },
            },
        };
    }

    private static Native.INPUT KeyUp(int vk)
    {
        ushort key = (ushort)vk;
        return new Native.INPUT
        {
            Type = Native.INPUT_KEYBOARD,
            U = new Native.InputUnion
            {
                Ki = new Native.KEYBDINPUT
                {
                    WVk = key,
                    WScan = NativeInput.MapVirtualKeyToScanCode(key),
                    DwFlags = Native.KEYEVENTF_KEYUP | (NativeInput.IsExtendedKey(key) ? Native.KEYEVENTF_EXTENDEDKEY : 0),
                    DwExtraInfo = KeyboardHook.InjectionSignature,
                },
            },
        };
    }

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
}
