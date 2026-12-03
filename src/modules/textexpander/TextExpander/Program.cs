// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using Microsoft.PowerToys.InputEngine;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.TextExpander;

internal static class Program
{
    private const string DiagnosticsSwitch = "--diagnostics";
    private const string DiagnosticsFileSwitch = "--diagnostics-file";
    private const string WindowClassName = "PowerToys.TextExpander.MessageWindow";
    private const uint WmEndSession = 0x0016;

    // Session-local, like the runner's instance mutex and the exit event: each signed-in session runs its own engine.
    private const string MutexName = @"Local\PowerToys.TextExpander.SingleInstance";

    // Keep below DISABLE_EXIT_TIMEOUT_MS (7000) in TextExpanderModuleInterface/dllmain.cpp:
    // a paste may settle for up to five seconds before restoring the clipboard.
    private const int WorkerDrainTimeoutMs = 5_000;

    // How long an engine asked to stop by its host gets before it ends itself: worker drain + bounded UI shutdown headroom.
    private const int ExitDeadlineMs = WorkerDrainTimeoutMs + 1_000;

    private static readonly TimeSpan UiShutdownTimeout = TimeSpan.FromMilliseconds(300);

    // How long, at most, the window a prompt was answered for gets to come back to the front.
    private const int PromptRefocusTimeoutMs = 350;

    // Timeout for --diagnostics / --diagnostics-file IPC ping to the running engine.
    private const uint DiagnosticsRequestTimeoutMs = 3_000;

    private static readonly uint RequestShutdownMessage =
        Native.RegisterWindowMessageW("PowerToys.TextExpander.RequestShutdown");

    private static readonly uint ShowDiagnosticsMessage =
        Native.RegisterWindowMessageW("PowerToys.TextExpander.ShowDiagnostics");

    // One diagnostics file write at a time.
    private static readonly object DiagnosticsFileLock = new();

    private static readonly IExpansionUiHost UiHost = WinUiExpansionUiHost.Instance;
    private static readonly IUserNotifier Notifier = NoticeBubbleNotifier.Instance;

    // Single immutable options snapshot published atomically to prevent config tearing across threads.
    private static EngineOptions _options = EngineOptions.Default;

    private static string _windowClassName = WindowClassName;
    private static Native.WndProc? _wndProcDelegate;
    private static SnippetStore? _store;
    private static KeyboardHook? _hook;
    private static Thread? _worker;
    private static HostLink? _hostLink;
    private static HostSettings? _hostSettings;
    private static int _clipboardLossReported;

    public static string DiagnosticsFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "TextExpander", "diagnostics.txt");

    internal static EngineOptions CurrentOptions => Volatile.Read(ref _options);

    internal static void UpdateOptions(Func<EngineOptions, EngineOptions> update)
    {
        ArgumentNullException.ThrowIfNull(update);

        while (true)
        {
            EngineOptions current = Volatile.Read(ref _options);
            EngineOptions next = update(current);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _options, next, current), current))
            {
                return;
            }
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string instanceSuffix = HostLink.ParseInstanceSuffix(args);
        _windowClassName = WindowClassName + instanceSuffix;

        if (args.Contains(DiagnosticsFileSwitch, StringComparer.OrdinalIgnoreCase))
        {
            return RequestDiagnostics(toFile: true);
        }

        if (args.Contains(DiagnosticsSwitch, StringComparer.OrdinalIgnoreCase))
        {
            return RequestDiagnostics(toFile: false);
        }

        // The runner doesn't start a utility that group policy turns off; starting the engine directly mustn't either.
        if (!PolicyAllowsStart(GPOWrapper.GetConfiguredTextExpanderEnabledValue()))
        {
            return 0;
        }

        // Enforce the integrity ceiling BEFORE creating any named kernel objects (mutex) or message windows so an
        // elevated instance never leaves a High-IL DACL mutex blocking a medium-integrity engine.
        if (!InputTarget.ApplyIntegrityCeiling())
        {
            Error(EngineText.Get("Error_Elevated", "Text Expander can't run as administrator. Restart PowerToys without administrator rights."));
            return 1;
        }

        Mutex mutex;
        bool createdNew;
        try
        {
            mutex = new Mutex(true, InstanceMutexName(instanceSuffix), out createdNew);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Trace.TraceWarning($"Text Expander could not open its single-instance mutex ({ex.GetType().Name}).");
            return 0;
        }

        using (mutex)
        {
            if (!createdNew)
            {
                return 0;
            }

            IntPtr hwnd = IntPtr.Zero;
            CancellationTokenSource? shutdown = null;
            try
            {
                // Before anything that can take a while, such as reading a library on a drive that's slow to answer: a runner that
                // closes meanwhile is still seen to go. One that's already gone leaves this engine nothing to run for.
                _hostLink = HostLink.Create(args);
                if (_hostLink is { HostExited: true })
                {
                    return 0;
                }

                hwnd = CreateMessageWindow();
                if (hwnd == IntPtr.Zero)
                {
                    Error(EngineText.Get("Error_MessageWindow", "Text Expander couldn't start because Windows didn't let it create a window it needs. Restart PowerToys to try again."));
                    return 1;
                }

                Clipboard.OwnerWindow = hwnd;

                // A request to stop that comes while the engine is still starting waits for the message loop, or closes the error
                // below. The deadline ends an engine that is held up for longer, as by that library.
                _hostLink?.Start(
                    () => Native.PostMessageW(hwnd, RequestShutdownMessage, IntPtr.Zero, IntPtr.Zero),
                    ExitDeadlineMs,
                    static () => _ = Native.TerminateProcess(Native.GetCurrentProcess(), 1));

                _hostSettings = HostSettings.Create(args);

                // One read for both the snippets library and the options. Settings that can't be read here, not written yet or
                // broken, mean the defaults, since no library is in use yet to keep.
                HostSettings.Values? settings = _hostSettings?.Read();
                SnippetPathResolution resolution = SnippetStore.ResolveConfiguredPathInfo(
                    settings?.SnippetsPath,
                    HostSettings.DataFolder(_hostSettings?.FilePath));
                _store = new SnippetStore(resolution.FilePath, resolution.IsDefault, settings?.CaseSensitive ?? true);

                // Start watching before reading so startup performs a single disk read without missing changes. A snippets
                // file that can't be loaded yet (e.g., OneDrive before sign-in) leaves Text Expander running and retrying quietly.
                SnippetStore.TransitionResult initialLoad = _store.StartWatchingAndLoad();
                if (!initialLoad.Succeeded)
                {
                    ReportSnippetTransitionFailure("load the initial snippet library", initialLoad);
                }

                // The runner may have closed while the library loaded: then nothing is hooked, and the exit is the ordinary one.
                if (_hostLink is { StopRequested: true })
                {
                    return 0;
                }

                ConfigureInjection(settings);

                // Re-read once after watching starts only when settings.json already existed (catching edits made during
                // initial library load or a half-written save), avoiding a retry/warning storm on fresh installs.
                bool settingsFileExists = _hostSettings is not null && (settings is not null || File.Exists(_hostSettings.FilePath));
                _hostSettings?.StartWatching(OnHostSettingsChanged, readAgain: settingsFileExists);

                _hook = new KeyboardHook(_store, Notifier);
                if (!_hook.Install())
                {
                    Error(EngineText.Get("Error_KeyboardHook", "Text Expander couldn't start watching what you type. Another app may be blocking it. Restart PowerToys to try again."));
                    return 1;
                }

                shutdown = new CancellationTokenSource();
                CancellationToken shutdownToken = shutdown.Token;
                _worker = new Thread(() => ExpansionLoop(shutdownToken))
                {
                    IsBackground = true,
                    Name = "PowerToys Text Expander",
                };
                _worker.Start();

                RunMessageLoop();
                return 0;
            }
            finally
            {
                shutdown?.Cancel();
                _hook?.Dispose();
                _hook = null;
                _worker?.Join(WorkerDrainTimeoutMs);
                _worker = null;
                shutdown?.Dispose();

                UiHost.Shutdown(UiShutdownTimeout);
                Notifier.Shutdown(UiShutdownTimeout);

                _hostLink?.Dispose();
                _hostLink = null;
                _store?.Dispose();
                _store = null;
                _hostSettings?.Dispose();
                _hostSettings = null;

                Clipboard.OwnerWindow = IntPtr.Zero;
                if (hwnd != IntPtr.Zero)
                {
                    _ = Native.DestroyWindow(hwnd);
                }
            }
        }
    }

    /// <summary>Only a policy that turns Text Expander off stops the engine; one that isn't configured leaves it to the user.</summary>
    internal static bool PolicyAllowsStart(GpoRuleConfigured configured) => configured != GpoRuleConfigured.Disabled;

    internal static string InstanceMutexName(string instanceSuffix) => MutexName + instanceSuffix;

    private static void ConfigureInjection(HostSettings.Values? settings)
    {
        if (settings is { } values)
        {
            ApplyHostSettings(values);
        }

        Injector.ClipboardRestoreFailed = message =>
        {
            if (Interlocked.Exchange(ref _clipboardLossReported, 1) == 0)
            {
                Error(message);
            }
        };
    }

    private static void ApplyHostSettings(HostSettings.Values values)
    {
        UpdateOptions(current =>
        {
            InjectionBackend currentBackend = InjectionPolicy.ParseBackend(current.InjectionMode, InjectionBackend.Auto);
            InjectionBackend nextBackend = values.InjectionBackend is string backend
                ? InjectionPolicy.ParseBackend(backend, currentBackend)
                : currentBackend;

            return new EngineOptions(
                InjectionMode: Injector.ToModeString(nextBackend),
                ClipboardThresholdChars: values.ClipboardThresholdChars is int threshold && threshold >= 1 ? threshold : current.ClipboardThresholdChars,
                AcceptRemappedInput: values.TreatRemapsAsTyping ?? current.AcceptRemappedInput,
                RequireWordBoundary: values.RequireWordBoundary ?? current.RequireWordBoundary,
                KeepTerminator: values.WordBoundaryKeepsSpace ?? current.KeepTerminator);
        });
    }

    private static bool OnHostSettingsChanged()
        => _hostSettings is null || ApplyChangedSettings(_hostSettings, _store);

    /// <summary>
    /// Reads <paramref name="settings"/> after the file changed and applies it atomically, snippets library included.
    /// A file that can't be read, such as a save caught half-written or a hand edit with a mistake, changes nothing:
    /// the options and the library in use stay as they are.
    /// </summary>
    /// <returns>Whether the file could be read.</returns>
    internal static bool ApplyChangedSettings(HostSettings settings, SnippetStore? store)
    {
        if (settings.Read() is not { } values)
        {
            return false;
        }

        ApplyHostSettings(values);
        ConfigureSnippetStore(values, store, HostSettings.DataFolder(settings.FilePath));
        return true;
    }

    private static void ConfigureSnippetStore(HostSettings.Values values, SnippetStore? store, string? hostDataFolder)
    {
        if (store is null)
        {
            return;
        }

        try
        {
            SnippetPathResolution resolution = SnippetStore.ResolveConfiguredPathInfo(values.SnippetsPath, hostDataFolder);
            SnippetStore.TransitionResult result = store.Configure(resolution.FilePath, resolution.IsDefault, values.CaseSensitive);
            if (!result.Succeeded)
            {
                ReportSnippetTransitionFailure("switch the snippet library", result);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Trace.TraceWarning($"Text Expander could not resolve the requested snippet library: {ex.Message}");
        }
    }

    private static void ReportSnippetTransitionFailure(string action, SnippetStore.TransitionResult result)
        => Trace.TraceWarning(
            $"Text Expander could not {action}. Status: {result.Status}; path: '{result.AttemptedPath}'; error: {result.Error?.Message}");

    private static IntPtr CreateMessageWindow()
    {
        _wndProcDelegate = MessageWndProc;

        var windowClass = new Native.WNDCLASSEXW
        {
            CbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
            LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            HInstance = Native.GetModuleHandleW(null),
            LpszClassName = _windowClassName,
        };

        if (Native.RegisterClassExW(ref windowClass) == 0 && Marshal.GetLastWin32Error() != Native.ERROR_CLASS_ALREADY_EXISTS)
        {
            return IntPtr.Zero;
        }

        return Native.CreateWindowExW(Native.WS_EX_TOOLWINDOW, _windowClassName, "PowerToys Text Expander", Native.WS_OVERLAPPED, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandleW(null), IntPtr.Zero);
    }

    private static IntPtr MessageWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == RequestShutdownMessage)
        {
            Native.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        if (msg == ShowDiagnosticsMessage)
        {
            bool toFile = wParam != IntPtr.Zero;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (toFile)
                    {
                        WriteDiagnosticsFile();
                    }
                    else
                    {
                        ShowDiagnostics();
                    }
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"Text Expander diagnostics failed ({ex.GetType().Name}).");
                }
            });
            return IntPtr.Zero;
        }

        if (msg == WmEndSession)
        {
            if (ShouldQuitOnSessionEnd(msg, wParam))
            {
                Native.PostQuitMessage(0);
            }

            return IntPtr.Zero;
        }

        if (msg == Native.WM_DESTROY)
        {
            Native.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        _ = RefreshCultureOnRegionChange(msg, lParam);
        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    internal static bool ShouldQuitOnSessionEnd(uint msg, IntPtr wParam)
        => msg == WmEndSession && wParam != IntPtr.Zero;

    /// <summary>
    /// Reads the user's culture again when Region settings change. .NET keeps it, with the date and time formats,
    /// from when it was first read, so expansions would go on typing the old formats until the engine restarted.
    /// </summary>
    /// <returns>Whether <paramref name="msg"/> was that change.</returns>
    internal static bool RefreshCultureOnRegionChange(uint msg, IntPtr lParam)
    {
        if (msg != Native.WM_SETTINGCHANGE || lParam == IntPtr.Zero || !string.Equals(Marshal.PtrToStringUni(lParam), "intl", StringComparison.Ordinal))
        {
            return false;
        }

        CultureInfo.CurrentCulture.ClearCachedData();
        return true;
    }

    private static void RunMessageLoop()
    {
        while (Native.GetMessageW(out Native.MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }
    }

    private static void ExpansionLoop(CancellationToken cancellationToken)
    {
        if (_hook is null || _store is null)
        {
            return;
        }

        try
        {
            foreach (PendingExpansion work in _hook.Pending.GetConsumingEnumerable(cancellationToken))
            {
                try
                {
                    Expand(work, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Log only the exception type name so no user-typed text, prompt answers, or clipboard content can leak.
                    Trace.TraceWarning($"Text Expander expansion failed ({ex.GetType().Name}).");
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static void Expand(PendingExpansion work, CancellationToken cancellationToken)
        => Expand(_hook!, work, () => TryExpand(_hook!, work, cancellationToken: cancellationToken));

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
        string swallowed);

    /// <summary>
    /// Expands or undoes <paramref name="work"/>. Tests pass fakes so nothing touches the keyboard, clipboard, or UI.
    /// </summary>
    internal static bool TryExpand(
        KeyboardHook hook,
        PendingExpansion work,
        ReplaceText? replace = null,
        Func<int, bool>? isKeyDown = null,
        Func<PromptRequest, IntPtr, Action?, string?>? ask = null,
        Func<ClipboardChoice, IntPtr, Action?, string?>? choose = null,
        Func<string?>? readClipboard = null,
        Func<ClipboardHistory>? readHistory = null,
        Action<IntPtr, IReadOnlyList<ClipboardGap>>? notify = null,
        Action? forwardUndo = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        readClipboard ??= Clipboard.GetText;

        // A key press or click after this was queued may have moved the caret, so the work is dropped rather than
        // applied wherever the caret is now. The hook has the last word when the insertion starts.
        bool InputUnchanged() => hook.InputGeneration == work.InputGeneration;

        if (work.IsUndo)
        {
            try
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

                    if (forwardUndo is not null)
                    {
                        forwardUndo();
                        return;
                    }

                    // Unit tests supplying a fake replace without forwardUndo should never inject real global input.
                    if (replace is not null)
                    {
                        return;
                    }

                    _ = Injector.ForwardUndoChord(work.TargetWindow, work.FocusedWindow, isKeyDown);
                }

                // Ctrl is normally still held from the Ctrl+Z that asked for this. Backspaces sent now
                // would arrive as Ctrl+Backspace, which deletes whole words in most editors.
                if (!Injector.WaitForModifierRelease(Injector.UndoModifierReleaseTimeoutMs, isKeyDown, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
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
            finally
            {
                hook.CompletePendingUndo();
            }
        }

        // Before any prompt, so nobody answers questions for an expansion that can no longer happen.
        if (!InputUnchanged() || (replace is null && !InputTarget.IsFocusedWindow(work.TargetWindow, work.FocusedWindow)))
        {
            return false;
        }

        // Parse template once per expansion instead of repeatedly scanning for prompts, choices, history, and sensitivity.
        IReadOnlyList<SnippetToken> tokens = SnippetTemplate.Parse(work.Replacement);
        int promptCount = 0;
        bool mayChoose = false;
        bool picksFromHistory = false;
        bool hasClipboardToken = false;
        foreach (SnippetToken token in tokens)
        {
            switch (token.Kind)
            {
                case SnippetTokenKind.Prompt:
                    promptCount++;
                    break;
                case SnippetTokenKind.Clipboard:
                    hasClipboardToken = true;
                    if (token.Clipboard.MayAsk)
                    {
                        mayChoose = true;
                    }

                    if (token.Clipboard.PickCopy)
                    {
                        picksFromHistory = true;
                    }

                    break;
            }
        }

        bool mayAsk = promptCount > 0 || mayChoose;
        bool usesSensitiveRuntimeInput = promptCount > 0
            || hasClipboardToken
            || work.Replacement.Contains("{{clipboard", StringComparison.Ordinal);

        // Clipboard history is read now, while any questions are asked, so a choice doesn't wait for it.
        if (mayAsk && picksFromHistory && readHistory is null)
        {
            Task<ClipboardHistory> history = ClipboardHistoryReader.StartReadAsync();
            readHistory = () => ClipboardChoiceDialog.Await(history, cancellationToken: cancellationToken);
        }

        bool giveBack = false;
        ExpandedSnippet? expanded = mayAsk
            ? ExpandWithPrompts(hook, work.Replacement, promptCount, work.TargetWindow, work.InputGeneration, ask, choose, readClipboard, readHistory, isKeyDown, out giveBack, cancellationToken)
            : Variables.ExpandWithPromptRequests(work.Replacement, static _ => string.Empty, readClipboard);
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

        (string text, int cursor) = expanded.Value;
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

        // Keep only confirmed inserted text for Ctrl+Z, and never an answer or data read from the clipboard.
        string restore = literalPrefix + typedText;
        Action<NativeEdit.Undo>? recordNative = !usesSensitiveRuntimeInput
            ? undo => hook.RecordExpansion(restore, undo.Text, work.TargetWindow, work.InputGeneration, work.FocusedWindow, undo)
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
            (notify ?? ClipboardNotice.Show)(work.TargetWindow, expanded.Value.Gaps);
        }

        return inserted;

        bool ReplaceSnippet(
            int backspaces,
            string input,
            int cursorLeft,
            int givenBack,
            bool fromClipboard,
            string swallowed,
            string? typedPrefix = null,
            string caretSuffix = "",
            Action<NativeEdit.Undo>? recordNative = null,
            Action? onUndoRefused = null)
        {
            if (replace is not null)
            {
                bool replaced = replace(backspaces, input, work.TargetWindow, cursorLeft, hook.Guard, work.InputGeneration, givenBack, fromClipboard, swallowed);
                if (!replaced && work.IsUndo)
                {
                    onUndoRefused?.Invoke();
                }

                return replaced;
            }

            NativeEdit? editor = typedPrefix is null ? null : NativeEdit.ForWindow(work.FocusedWindow);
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
            return Injector.Replace(backspaces, input, work.TargetWindow, work.FocusedWindow, cursorLeft, hook.Guard, work.InputGeneration, givenBack, fromClipboard, swallowed, edit, onUndoRefused, cancellationToken);
        }
    }

    /// <summary>
    /// Asks the snippet's questions, one at a time, then the choices its clipboard variables ask for, and expands it. Null
    /// if one is cancelled; <paramref name="giveBack"/> then says whether the keystroke the hook swallowed can go back.
    /// </summary>
    private static ExpandedSnippet? ExpandWithPrompts(
        KeyboardHook hook,
        string replacement,
        int prompts,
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
        bool cancelled = false;
        bool released = false;
        bool shown = false;
        bool holding = false;
        hook.SuspendFor(target);
        ExpandedSnippet expanded;
        try
        {
            expanded = Variables.ExpandWithPromptRequests(
                replacement,
                Answer,
                () => cancelled ? null : readClipboard(),
                Choose,
                () => cancelled || readHistory is null ? ClipboardHistory.NotRead : readHistory());

            // A window was answered, but no choice window ended up opening: ensure keys are held before resuming.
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

        // Only once a window of ours actually opened and took the front. A snippet that asked nothing (or whose UI host
        // failed to open a window) never pulls the app back in front.
        if (target != IntPtr.Zero && shown)
        {
            _ = WindowFocus.Force(target);

            // Types as soon as the window is in front again, instead of after a fixed 350 ms. If it doesn't come back,
            // the keys held since the answer are dropped once the work ends.
            _ = WindowFocus.WaitUntilInFront(target, PromptRefocusTimeoutMs);
        }

        giveBack = cancelled && released;
        return cancelled ? null : expanded;

        void Hold()
        {
            if (!cancellationToken.IsCancellationRequested && hook.Guard.Unchanged(generation))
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

            // Hold keys when the last prompt is accepted even if mayChoose is true so the clipboard/history resolution
            // gap before any choice window cannot leak user typing into the target and cancel the expansion.
            Action? onAccepted = --prompts == 0 ? Hold : null;
            string? answer;
            if (ask is not null)
            {
                shown = true;
                answer = ask(request, target, onAccepted);
            }
            else if (PromptDialog.TryShow(request, target, onAccepted, out answer, UiHost, Notifier, cancellationToken))
            {
                shown = true;
            }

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

            // If the last prompt started holding keys to guard clipboard/history resolution, release that hold before
            // opening the choice window (cancelling if the user already started typing into the target).
            if (holding)
            {
                holding = false;
                if (!hook.Guard.ReleaseHoldBeforeAWindow())
                {
                    cancelled = true;
                    return null;
                }
            }

            Action? onAccepted = choice.IsLast ? Hold : null;
            string? chosen;
            if (choose is not null)
            {
                shown = true;
                chosen = choose(choice, target, onAccepted);
            }
            else if (ClipboardChoiceDialog.TryShow(choice, target, onAccepted, out chosen, UiHost, Notifier, cancellationToken))
            {
                shown = true;
            }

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
            released = Injector.WaitForModifierRelease(Injector.UndoModifierReleaseTimeoutMs, isKeyDown, cancellationToken);
            if (released && !cancellationToken.IsCancellationRequested && hook.Guard.Unchanged(generation))
            {
                hook.Guard.Hold(target);
            }
            else
            {
                released = false;
            }
        }
    }

    private static void ShowDiagnostics()
    {
        EngineOptions options = CurrentOptions;
        InjectionBackend backend = InjectionPolicy.ParseBackend(options.InjectionMode, InjectionBackend.Auto);
        Info(EngineText.Get("Diagnostics_Title", "Text Expander diagnostics") + "\n\n"
            + InjectionDiagnostics.BuildReport(backend, options.ClipboardThresholdChars));
    }

    /// <summary>
    /// Writes the diagnostics file atomically via a temporary file and rename. Bug reports copy this file as-is, so
    /// where the snippets file is shows only as default or custom, never as a path.
    /// </summary>
    internal static void WriteDiagnosticsFile(SnippetStore? store = null, string? path = null)
    {
        store ??= _store;
        path ??= DiagnosticsFilePath;
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        EngineOptions options = CurrentOptions;
        InjectionBackend backend = InjectionPolicy.ParseBackend(options.InjectionMode, InjectionBackend.Auto);
        string source = store is null
            ? "snippets_location=(none)\nsnippets_file_exists=false\nsnippet_count=0\nwatching=false\n"
            : $"snippets_location={(store.IsDefaultPath ? "default" : "custom")}\n"
                + $"snippets_file_exists={(File.Exists(store.FilePath) ? "true" : "false")}\n"
                + $"snippet_count={store.Current.Map.Count}\nwatching={(store.IsWatching ? "true" : "false")}\n";

        source += $"word_boundary={(options.RequireWordBoundary ? "true" : "false")}\n"
            + $"word_boundary_keeps_space={(options.KeepTerminator ? "true" : "false")}\n";

        string content = source + InjectionDiagnostics.BuildMachineReport(backend, options.ClipboardThresholdChars);
        lock (DiagnosticsFileLock)
        {
            string tempPath = Path.Combine(directory, $".diagnostics.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempPath, content);
                File.Move(tempPath, path, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static IntPtr FindEngineWindow()
    {
        IntPtr exact = Native.FindWindowW(_windowClassName, null);
        if (exact != IntPtr.Zero)
        {
            return exact;
        }

        if (!string.Equals(_windowClassName, WindowClassName, StringComparison.Ordinal))
        {
            return IntPtr.Zero;
        }

        IntPtr found = IntPtr.Zero;
        var buffer = new char[256];
        Native.EnumWindows(
            (hwnd, _) =>
            {
                int written = Native.GetClassNameW(hwnd, buffer, buffer.Length);
                if (written > 0)
                {
                    var name = new string(buffer, 0, written);
                    if (name.StartsWith(WindowClassName, StringComparison.Ordinal))
                    {
                        found = hwnd;
                        return false;
                    }
                }

                return true;
            },
            IntPtr.Zero);

        return found;
    }

    private static int RequestDiagnostics(bool toFile)
    {
        IntPtr hwnd = FindEngineWindow();
        if (hwnd == IntPtr.Zero)
        {
            if (!toFile)
            {
                Error(EngineText.Get("Diagnostics_NotRunning", "Text Expander isn't running, so there's nothing to report."));
            }

            return 1;
        }

        IntPtr mode = toFile ? new IntPtr(1) : IntPtr.Zero;
        if (Native.SendMessageTimeoutW(
            hwnd,
            ShowDiagnosticsMessage,
            mode,
            IntPtr.Zero,
            Native.SMTO_ABORTIFHUNG | Native.SMTO_ERRORONEXIT,
            DiagnosticsRequestTimeoutMs,
            out _) == IntPtr.Zero)
        {
            if (!toFile)
            {
                Error(EngineText.Get("Diagnostics_NoAnswer", "Text Expander is running but didn't answer."));
            }

            return 1;
        }

        return 0;
    }

    // The same name as the prompt window's title.
    private static string MessageTitle => EngineText.Get("Message_Title", "PowerToys Text Expander");

    private static void Info(string message)
        => _ = Native.MessageBoxW(IntPtr.Zero, message, MessageTitle, Native.MB_OK | Native.MB_ICONINFORMATION | Native.MB_SETFOREGROUND);

    private static void Error(string message)
        => _ = Native.MessageBoxW(IntPtr.Zero, message, MessageTitle, Native.MB_OK | Native.MB_ICONERROR | Native.MB_SETFOREGROUND);
}
