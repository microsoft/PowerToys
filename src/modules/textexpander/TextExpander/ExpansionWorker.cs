// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Drains queued trigger matches and Ctrl+Z undo requests on the dedicated expansion worker thread,
/// coordinating prompts, clipboard history reads, insertion guards, and target verification.
/// </summary>
internal static class ExpansionWorker
{
    // How long, at most, the window a prompt was answered for gets to come back to the front.
    private const int PromptRefocusTimeoutMs = 350;

    /// <summary>
    /// Erases and types for <see cref="TryExpand"/>: <see cref="Injector.Replace"/>, or a test's fake.
    /// </summary>
    internal delegate bool ReplaceText(
        int backspaceCount,
        string text,
        IntPtr targetWindow,
        int cursorLeftUnits,
        InsertionGuard guard,
        long inputGeneration,
        int givenBack,
        bool fromClipboard,
        string swallowed,
        NativeEdit.Operation? nativeEdit,
        Action? onUndoRefused);

    /// <summary>
    /// Runs the worker loop until <paramref name="cancellationToken"/> is cancelled or <see cref="KeyboardHook.Pending"/> completes.
    /// </summary>
    internal static void Run(KeyboardHook hook, CancellationToken cancellationToken)
    {
        try
        {
            foreach (PendingExpansion work in hook.Pending.GetConsumingEnumerable(cancellationToken))
            {
                try
                {
                    Expand(hook, work, () => TryExpand(hook, work, Callbacks.Production, cancellationToken));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Runs <paramref name="tryExpand"/> for <paramref name="work"/>, then lets go of what the guard still holds for it.
    /// Tests pass their own <paramref name="tryExpand"/>.
    /// </summary>
    internal static bool Expand(KeyboardHook hook, PendingExpansion work, Func<bool> tryExpand)
    {
        try
        {
            return tryExpand();
        }
        finally
        {
            // However the work ended, keys held since a prompt was answered or cancelled go back to their window, or are
            // dropped if it isn't in front. So do keys held since the match, when no insertion took them over: the key
            // the hook swallowed first, so what was typed stays as typed.
            hook.Guard.Abandon();
            hook.Guard.ReleaseAfterMatch(work.InputGeneration);
        }
    }

    /// <summary>
    /// Expands or undoes <paramref name="work"/>. Tests pass <see cref="Callbacks"/> so nothing is typed, read from the
    /// keyboard, clipboard or clipboard history, asked, chosen or shown.
    /// </summary>
    internal static bool TryExpand(
        KeyboardHook hook,
        PendingExpansion work,
        Callbacks? callbacks = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        callbacks ??= Callbacks.Production;
        Func<string?> readClipboard = callbacks.ReadClipboard ?? Clipboard.GetText;

        // A key press or click after this was queued may have moved the caret, so the work is dropped rather than
        // applied wherever the caret is now. The hook has the last word when the insertion starts.
        bool InputUnchanged() => hook.InputGeneration == work.InputGeneration;

        if (work.IsUndo)
        {
            void ForwardSwallowedUndo()
            {
                if (!InputUnchanged())
                {
                    return;
                }

                if (work.TargetWindow != IntPtr.Zero && Native.GetForegroundWindow() != work.TargetWindow)
                {
                    return;
                }

                if (callbacks.ForwardUndo is { } customForward)
                {
                    customForward();
                    return;
                }

                _ = Injector.ForwardUndoChord(work.TargetWindow, work.FocusedWindow, callbacks.IsKeyDown);
            }

            // Ctrl is normally still held from the Ctrl+Z that asked for this. Backspaces sent now
            // would arrive as Ctrl+Backspace, which deletes whole words in most editors.
            if (!Injector.WaitForModifierRelease(Injector.UndoModifierReleaseTimeoutMs, callbacks.IsKeyDown))
            {
                ForwardSwallowedUndo();
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (work.TargetWindow != IntPtr.Zero && Native.GetForegroundWindow() != work.TargetWindow)
            {
                return false;
            }

            bool refusedBeforeEdit = false;
            bool undone = ReplaceSnippet(
                Injector.CountDeletableUnits(work.Replacement),
                work.Trigger,
                cursorLeft: 0,
                givenBack: 0,
                fromClipboard: false,
                swallowed: string.Empty,
                typedPrefix: string.Empty,
                onUndoRefused: () => refusedBeforeEdit = true);
            if (!undone && refusedBeforeEdit)
            {
                ForwardSwallowedUndo();
            }

            return undone;
        }

        // Before any prompt, so nobody answers questions for an expansion that can no longer happen.
        if (!InputUnchanged() || (callbacks.Replace is null && !InputTarget.IsFocusedWindow(work.TargetWindow, work.FocusedWindow)))
        {
            return false;
        }

        IReadOnlyList<SnippetToken> tokens = SnippetTemplate.Parse(work.Replacement);
        int promptCount = 0;
        bool mayChoose = false;
        bool picksCopy = false;
        foreach (SnippetToken token in tokens)
        {
            if (token.Kind == SnippetTokenKind.Prompt)
            {
                promptCount++;
            }
            else if (token.Kind == SnippetTokenKind.Clipboard)
            {
                mayChoose |= token.Clipboard.MayAsk;
                picksCopy |= token.Clipboard.PickCopy;
            }
        }

        // Clipboard history is read now, while any questions are asked, so a choice doesn't wait for it: when no window
        // turns out to be needed, keys typed during the wait would reach the app before anything holds them, and cancel the
        // insertion.
        Func<ClipboardHistory>? readHistory = callbacks.ReadHistory;
        if (readHistory is null && picksCopy)
        {
            Task<ClipboardHistory> history = ClipboardHistoryReader.StartRead();
            readHistory = () => ClipboardHistoryReader.WaitForResult(history);
        }

        bool giveBack = false;
        ExpandedSnippet? expanded = promptCount > 0 || mayChoose
            ? ExpandWithPrompts(hook, tokens, promptCount, mayChoose, work.TargetWindow, work.InputGeneration, callbacks.Ask, callbacks.Choose, readClipboard, readHistory, callbacks.IsKeyDown, out giveBack, cancellationToken)
            : Variables.ExpandWithPromptRequests(tokens, static _ => string.Empty, readClipboard, history: readHistory);
        cancellationToken.ThrowIfCancellationRequested();
        if (expanded is null)
        {
            // A question was cancelled: nothing is erased or inserted, and the keystroke the hook swallowed goes back, so
            // what was typed stays as typed. Not while a modifier is still down: it would leave the app in menu mode.
            if (giveBack)
            {
                _ = ReplaceSnippet(0, work.SwallowedText, cursorLeft: 0, givenBack: work.SwallowedText.Length, fromClipboard: false, swallowed: string.Empty);
            }

            return false;
        }

        (string text, int cursor, _) = expanded.Value;
        if (work.Terminator is char terminator)
        {
            text += terminator;
        }

        if (work.TargetWindow != IntPtr.Zero && Native.GetForegroundWindow() != work.TargetWindow)
        {
            return false;
        }

        // The marker comes from the snippet's own text only; a "$|$" typed into a prompt or
        // copied to the clipboard stays as it is. One too far from the end stays at the end.
        int cursorLeft = cursor < 0 ? 0 : Injector.CountDeletableUnits(text[cursor..]);
        if (cursorLeft > Injector.MaxCaretMoves)
        {
            cursorLeft = 0;
        }

        // A physical key can produce text before the matched suffix. That text was swallowed too, so insert it once.
        string typedText = work.TypedText ?? work.Trigger;
        int swallowedMatchLength = typedText.Length - work.TypedPrefix.Length;
        string literalPrefix = work.SwallowedText[..(work.SwallowedText.Length - swallowedMatchLength)];
        text = literalPrefix + text;

        // Keep only verified native-edit insertions for Ctrl+Z, and never an answer or data read from the clipboard.
        string restore = literalPrefix + typedText;
        bool retainUndo = promptCount == 0 && !work.Replacement.Contains("{{clipboard", StringComparison.Ordinal);
        Action<NativeEdit.Undo>? recordNative = retainUndo
            ? undo => hook.RecordExpansion(restore, undo.Text, work.TargetWindow, work.InputGeneration, undo, work.FocusedWindow)
            : null;
        string caretSuffix = cursorLeft > 0 ? text[(literalPrefix.Length + cursor)..] : string.Empty;
        bool inserted = ReplaceSnippet(
            Injector.CountDeletableUnits(work.TypedPrefix),
            text,
            cursorLeft,
            givenBack: literalPrefix.Length + (work.Terminator is null ? 0 : 1),
            fromClipboard: expanded.Value.HasClipboardText,
            swallowed: work.SwallowedText,
            typedPrefix: work.TypedPrefix,
            caretSuffix: caretSuffix,
            recordNative: recordNative);

        // A spot a clipboard variable left empty is told once it's all in and the keys held meanwhile went back, so the
        // notice never comes between the snippet and them.
        if (inserted && expanded.Value.Gaps.Count > 0)
        {
            (callbacks.Notify ?? ClipboardNotice.Show)(work.TargetWindow, expanded.Value.Gaps);
        }

        return inserted;

        bool ReplaceSnippet(int backspaces, string input, int cursorLeft, int givenBack, bool fromClipboard, string swallowed, string? typedPrefix = null, string caretSuffix = "", Action<NativeEdit.Undo>? recordNative = null, Action? onUndoRefused = null)
        {
            NativeEdit? editor = typedPrefix is null ? null : (callbacks.NativeEditorFor ?? NativeEdit.ForWindow)(work.FocusedWindow);
            if (editor is { SingleLineOnly: true } && input.AsSpan().ContainsAny('\r', '\n'))
            {
                editor = null;
            }

            if (work.IsUndo && (editor is null || work.VerifiedUndo is null))
            {
                onUndoRefused?.Invoke();
                return false;
            }

            NativeEdit.Operation? edit = editor is null ? null : new(editor, typedPrefix!, caretSuffix, work.VerifiedUndo, recordNative);
            if (callbacks.Replace is { } customReplace)
            {
                return customReplace(backspaces, input, work.TargetWindow, cursorLeft, hook.Guard, work.InputGeneration, givenBack, fromClipboard, swallowed, edit, onUndoRefused);
            }

            return Injector.Replace(backspaces, input, work.TargetWindow, work.FocusedWindow, cursorLeft, hook.Guard, work.InputGeneration, givenBack, fromClipboard, swallowed, edit, onUndoRefused);
        }
    }

    private static ExpandedSnippet? ExpandWithPrompts(
        KeyboardHook hook,
        IReadOnlyList<SnippetToken> tokens,
        int promptCount,
        bool mayChoose,
        IntPtr target,
        long generation,
        Func<PromptRequest, IntPtr, Action?, string?>? ask,
        Func<ClipboardChoice, IntPtr, Action?, string?>? choose,
        Func<string?> readClipboard,
        Func<ClipboardHistory>? readHistory,
        Func<int, bool>? isKeyDown,
        out bool giveBack,
        CancellationToken cancellationToken)
    {
        ask ??= (request, window, accepted) => PromptHost.Ask(request, window, accepted, cancellationToken);
        choose ??= (choice, window, accepted) => PromptHost.Choose(choice, window, accepted, cancellationToken);

        // Once the last window is answered, keys typed right away are held for the expansion, so they land after it. A
        // clipboard choice may follow the questions, so then the last question doesn't hold; the choice says if it's last.
        int prompts = promptCount;
        bool cancelled = false;
        bool released = false;
        bool shown = false;
        bool holding = false;
        hook.SuspendFor(target);
        ExpandedSnippet expanded;
        try
        {
            expanded = Variables.ExpandWithPromptRequests(tokens, Answer, () => cancelled ? null : readClipboard(), Choose, () => cancelled || readHistory is null ? ClipboardHistory.NotRead : readHistory());

            // A window was answered, but the choice expected after it didn't need one, as with a single match: hold from
            // now, before keys reaching the app again can cancel the insertion.
            if (!cancelled && shown && !holding)
            {
                Hold();
            }
        }
        finally
        {
            hook.Suspended = false;
        }

        // Shutdown cancels the work itself, rather than returning a cancelled prompt to an app and taking focus back.
        cancellationToken.ThrowIfCancellationRequested();

        // Only once a window of ours took the front. A snippet that asked nothing, as with one match, never pulls the app
        // back in front: if the user went elsewhere meanwhile, the expansion is dropped instead.
        if (target != IntPtr.Zero && shown)
        {
            WindowFocus.Force(target);

            // Types as soon as the window is in front again, instead of after a fixed 350 ms. If it doesn't come back,
            // the keys held since the answer are dropped once the work ends.
            WindowFocus.WaitUntilInFront(target, PromptRefocusTimeoutMs);
        }

        giveBack = cancelled && released;
        return cancelled ? null : expanded;

        void Hold()
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                holding = true;
                hook.Guard.Hold(target);
            }
        }

        string? Answer(PromptRequest request)
        {
            if (cancelled || !WindowMayOpen())
            {
                return null;
            }

            shown = true;
            string? answer = ask(request, target, --prompts == 0 && !mayChoose ? Hold : null);
            cancellationToken.ThrowIfCancellationRequested();
            if (answer is null)
            {
                Cancel();
            }

            return answer;
        }

        string? Choose(ClipboardChoice choice)
        {
            if (cancelled || !WindowMayOpen())
            {
                return null;
            }

            shown = true;
            string? chosen = choose(choice, target, choice.IsLast ? Hold : null);
            cancellationToken.ThrowIfCancellationRequested();
            if (chosen is null)
            {
                Cancel();
            }

            return chosen;
        }

        bool WindowMayOpen()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!hook.Guard.Unchanged(generation))
            {
                cancelled = true;
                return false;
            }

            if (hook.Guard.ReleaseAfterMatchBeforeAWindow(generation))
            {
                return true;
            }

            cancelled = true;
            released = true;
            return false;
        }

        void Cancel()
        {
            cancelled = true;
            released = Injector.WaitForModifierRelease(Injector.UndoModifierReleaseTimeoutMs, isKeyDown);
            if (released)
            {
                hook.Guard.Hold(target);
            }
        }
    }

    /// <summary>Dependencies for <see cref="TryExpand"/>, defaulting to the live engine implementations.</summary>
    internal sealed record Callbacks
    {
        public static Callbacks Production { get; } = new();

        public ReplaceText? Replace { get; init; }

        public Func<int, bool>? IsKeyDown { get; init; }

        public Func<PromptRequest, IntPtr, Action?, string?>? Ask { get; init; }

        public Func<ClipboardChoice, IntPtr, Action?, string?>? Choose { get; init; }

        public Func<string?>? ReadClipboard { get; init; }

        public Func<ClipboardHistory>? ReadHistory { get; init; }

        public Action<IntPtr, IReadOnlyList<ClipboardGap>>? Notify { get; init; }

        public Action? ForwardUndo { get; init; }

        public Func<IntPtr, NativeEdit?>? NativeEditorFor { get; init; }
    }
}
