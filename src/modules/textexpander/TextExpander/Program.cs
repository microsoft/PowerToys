// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Runtime.InteropServices;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.TextExpander;

internal static class Program
{
    private const string WindowClassName = "PowerToys.TextExpander.MessageWindow";
    private const uint WmEndSession = 0x0016;

    // Session-local, like the runner's instance mutex and the exit event: each signed-in session runs its own engine.
    private const string MutexName = @"Local\PowerToys.TextExpander.SingleInstance";

    // Aligned with ModuleInterface's DISABLE_EXIT_TIMEOUT_MS (5 s) and Windows' 5 s WM_ENDSESSION limit,
    // leaving margin for message-window and PromptHost cleanup.
    private const int WorkerDrainTimeoutMs = 4_500;

    // Hard anti-orphan backstop if the host asks this engine to stop and shutdown stalls.
    private const int ExitDeadlineMs = 6_000;

    private static readonly uint RequestShutdownMessage =
        Native.RegisterWindowMessageW("PowerToys.TextExpander.RequestShutdown");

    private static readonly uint ShowDiagnosticsMessage =
        Native.RegisterWindowMessageW("PowerToys.TextExpander.ShowDiagnostics");

    // One diagnostics file write at a time.
    private static readonly object DiagnosticsFileLock = new();

    private static string _windowClassName = WindowClassName;
    private static Native.WndProc? _wndProcDelegate;
    private static SnippetStore? _store;
    private static KeyboardHook? _hook;
    private static Thread? _worker;
    private static HostLink? _hostLink;

    // The message window once it's up, which a request to stop is posted to.
    private static IntPtr _messageWindow;
    private static HostSettings? _hostSettings;
    private static int _clipboardLossReported;

    public static string DiagnosticsFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "TextExpander", "diagnostics.txt");

    [STAThread]
    private static int Main(string[] args)
    {
        string instanceSuffix = HostLink.ParseInstanceSuffix(args);
        _windowClassName = WindowClassName + instanceSuffix;

        // The runner doesn't start a utility that group policy turns off; starting the engine directly mustn't either.
        if (!PolicyAllowsStart(GPOWrapper.GetConfiguredTextExpanderEnabledValue()))
        {
            return 0;
        }

        using var mutex = new Mutex(true, InstanceMutexName(instanceSuffix), out bool createdNew);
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

            // Followed from here on, so no error below shows while the runner goes unwatched. The deadline ends an engine
            // that is held up for longer than the ordinary shutdown takes, as by that library.
            _hostLink?.Start(RequestShutdown, ExitDeadlineMs, static () => _ = Native.TerminateProcess(Native.GetCurrentProcess(), 1));

            hwnd = CreateMessageWindow();
            if (hwnd == IntPtr.Zero)
            {
                Error(EngineText.Get("Error_MessageWindow", "Text Expander couldn't start because Windows didn't let it create a window it needs. Restart PowerToys to try again."));
                return 1;
            }

            Volatile.Write(ref _messageWindow, hwnd);
            Clipboard.OwnerWindow = hwnd;

            if (!InputTarget.ApplyIntegrityCeiling())
            {
                Error(EngineText.Get("Error_Elevated", "Text Expander can't run as administrator. Restart PowerToys without administrator rights."));
                return 1;
            }

            _hostSettings = HostSettings.Create(args);
            _hostSettings?.ArmWatch();

            // One read for both the snippets library and the options. Settings that can't be read here, not written yet or
            // broken, mean the defaults, since no library is in use yet to keep; they're read again shortly, and on each change.
            HostSettings.Values? settings = _hostSettings?.Read();
            SnippetPathResolution resolution = SnippetStore.ResolveConfiguredPathInfo(
                settings?.SnippetsPath,
                HostSettings.DataFolder(_hostSettings?.FilePath));
            _store = new SnippetStore(resolution.FilePath, resolution.IsDefault, settings?.CaseSensitive ?? true);

            // Start watching before reading so startup performs a single disk read without missing changes. A snippets
            // file that can't be loaded yet (e.g., OneDrive before sign-in) leaves Text Expander running and retrying quietly.
            _ = _store.StartWatching();

            // The runner may have closed while the library loaded: then nothing is hooked, and the exit is the ordinary one.
            if (_hostLink is { StopRequested: true })
            {
                return 0;
            }

            ConfigureInjection(settings);

            // ArmWatch already observed any edit arriving while the snippet library loaded; only force a re-read when the initial read failed.
            _hostSettings?.StartWatching(OnHostSettingsChanged, readAgain: settings is null);

            _hook = new KeyboardHook(_store);
            if (!_hook.Install())
            {
                Error(EngineText.Get("Error_KeyboardHook", "Text Expander couldn't start watching what you type. Another app may be blocking it. Restart PowerToys to try again."));
                return 1;
            }

            shutdown = new CancellationTokenSource();
            CancellationToken shutdownToken = shutdown.Token;
            KeyboardHook activeHook = _hook;
            _worker = new Thread(() => ExpansionWorker.Run(activeHook, shutdownToken))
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
            PromptHost.Shutdown();
            shutdown?.Dispose();

            _hostLink?.Dispose();
            _hostLink = null;
            _hostSettings?.Dispose();
            _hostSettings = null;
            _store?.Dispose();
            _store = null;

            Clipboard.OwnerWindow = IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                Volatile.Write(ref _messageWindow, IntPtr.Zero);
                _ = Native.DestroyWindow(hwnd);
            }
        }
    }

    /// <summary>
    /// Asks the engine to stop. Once the message window is up, through the message loop: the ordinary shutdown, which puts
    /// back a clipboard a paste borrowed. Before that, nothing has started that needs undoing, so the engine just ends.
    /// </summary>
    private static void RequestShutdown()
    {
        IntPtr window = Volatile.Read(ref _messageWindow);
        if (window == IntPtr.Zero || !Native.PostMessageW(window, RequestShutdownMessage, IntPtr.Zero, IntPtr.Zero))
        {
            _ = Native.TerminateProcess(Native.GetCurrentProcess(), 0);
        }
    }

    /// <summary>Only a policy that turns Text Expander off stops the engine; one that isn't configured leaves it to the user.</summary>
    internal static bool PolicyAllowsStart(GpoRuleConfigured configured) => configured != GpoRuleConfigured.Disabled;

    internal static string InstanceMutexName(string instanceSuffix) => MutexName + instanceSuffix;

    private static void ConfigureInjection(HostSettings.Values? settings)
    {
        if (settings is { } values)
        {
            // CaseSensitive was already passed to SnippetStore's constructor, so avoid a redundant reload on startup.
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
        EngineOptions defaults = EngineOptions.Default;
        EngineOptions.Current = new EngineOptions(
            Backend: values.InjectionBackend is string backend ? InjectionPolicy.ParseBackend(backend, defaults.Backend) : defaults.Backend,
            ClipboardThresholdChars: values.ClipboardThresholdChars is int threshold && threshold >= 1 ? threshold : defaults.ClipboardThresholdChars,
            AcceptRemappedInput: values.TreatRemapsAsTyping ?? defaults.AcceptRemappedInput,
            RequireWordBoundary: values.RequireWordBoundary ?? defaults.RequireWordBoundary,
            WordBoundaryKeepTerminator: values.WordBoundaryKeepsSpace ?? defaults.WordBoundaryKeepTerminator);
    }

    private static bool OnHostSettingsChanged()
        => _hostSettings is null || ApplyChangedSettings(_hostSettings, _store);

    /// <summary>
    /// Reads <paramref name="settings"/> after the file changed and applies it, snippets library included. A file that
    /// can't be read, such as a save caught half-written or a hand edit with a mistake, changes nothing: the options and
    /// the library in use stay as they are.
    /// </summary>
    /// <returns>Whether the file could be read.</returns>
    internal static bool ApplyChangedSettings(HostSettings settings, SnippetStore? store)
    {
        if (settings.Read() is not { } values)
        {
            return false;
        }

        ApplyHostSettings(values);
        if (store is not null)
        {
            SnippetPathResolution resolution = SnippetStore.ResolveConfiguredPathInfo(values.SnippetsPath, HostSettings.DataFolder(settings.FilePath));
            _ = store.Configure(resolution.FilePath, resolution.IsDefault, values.CaseSensitive ?? true);
        }

        return true;
    }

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
            if (wParam != IntPtr.Zero)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        WriteDiagnosticsFile();
                    }
                    catch
                    {
                    }
                });
            }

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

    /// <summary>
    /// Erases and types for <see cref="TryExpand"/>: <see cref="Injector.Replace"/>, or a test's fake.
    /// </summary>
    internal delegate bool ReplaceText(int backspaceCount, string text, IntPtr targetWindow, int cursorLeftUnits, InsertionGuard guard, long inputGeneration, Action<string, int>? inserted, int givenBack, bool fromClipboard, string swallowed);

    internal static bool Expand(KeyboardHook hook, PendingExpansion work, Func<bool> tryExpand)
        => ExpansionWorker.Expand(hook, work, tryExpand);

    internal static bool TryExpand(KeyboardHook hook, PendingExpansion work, ReplaceText? replace = null, Func<int, bool>? isKeyDown = null, Func<PromptRequest, IntPtr, Action?, string?>? ask = null, Func<ClipboardChoice, IntPtr, Action?, string?>? choose = null, Func<string?>? readClipboard = null, Func<ClipboardHistory>? readHistory = null, Action<IntPtr, IReadOnlyList<ClipboardGap>>? notify = null, Action? forwardUndo = null, CancellationToken cancellationToken = default)
        => ExpansionWorker.TryExpand(hook, work, replace, isKeyDown, ask, choose, readClipboard, readHistory, notify, forwardUndo, cancellationToken);

    /// <summary>
    /// Writes the diagnostics file, which bug reports copy as it is: so where the snippets file is shows only as the
    /// default location or a custom one, never as a path. <paramref name="store"/> and <paramref name="path"/> are for tests.
    /// </summary>
    internal static void WriteDiagnosticsFile(SnippetStore? store = null, string? path = null)
    {
        store ??= _store;
        path ??= DiagnosticsFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        string source = store is null
            ? "snippets_location=(none)\nsnippets_file_exists=false\nsnippet_count=0\nwatching=false\n"
            : $"snippets_location={(store.IsDefaultPath ? "default" : "custom")}\n"
                + $"snippets_file_exists={(File.Exists(store.FilePath) ? "true" : "false")}\n"
                + $"snippet_count={store.Current.Map.Count}\nwatching={(store.IsWatching ? "true" : "false")}\n";

        source += $"word_boundary={(WordBoundary.Required ? "true" : "false")}\n"
            + $"word_boundary_keeps_space={(WordBoundary.KeepTerminator ? "true" : "false")}\n";

        lock (DiagnosticsFileLock)
        {
            File.WriteAllText(path, source + InjectionDiagnostics.BuildMachineReport(Injector.Backend, Injector.ClipboardThresholdChars));
        }
    }

    // The same name as the prompt window's title.
    private static string MessageTitle => EngineText.Get("Message_Title", "PowerToys Text Expander");

    private static void Error(string message)
        => _ = Native.MessageBoxW(IntPtr.Zero, message, MessageTitle, Native.MB_OK | Native.MB_ICONERROR | Native.MB_SETFOREGROUND);
}
