// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Runs the {{prompt}} and clipboard choice XAML windows on a dedicated STA thread, started lazily the first time a
/// snippet needs interactive UI. Reuses a single hidden <see cref="PromptWindow"/> and <see cref="ClipboardChoiceWindow"/>
/// instance across expansions to avoid WinUI 3 per-window title bar leaks without invoking <see cref="GC.Collect()"/>.
/// </summary>
internal static class PromptHost
{
    private const int StartTimeoutMs = 10_000;

    private static readonly Starter<DispatcherQueue> Host = new(StartPromptThread, TimeSpan.FromMilliseconds(StartTimeoutMs));

    // Accessed only on the prompt STA thread.
    private static PromptWindow? _promptWindow;
    private static ClipboardChoiceWindow? _choiceWindow;

    private static Thread? _promptThread;
    private static DispatcherQueue? _dispatcher;
    private static long _showGeneration;

    /// <summary>
    /// Asks <paramref name="request"/> in the prompt window. Returns false when the window can't be
    /// shown. Otherwise <paramref name="answer"/> is the answer, or null when the user cancelled.
    /// </summary>
    public static bool TryAsk(PromptRequest request, IntPtr target, Action? accepted, out string? answer, CancellationToken cancellationToken = default)
        => TryShow(
            (onAccepted, onDone) =>
            {
                _promptWindow ??= new PromptWindow(static () => _promptWindow = null);
                return _promptWindow.ShowFor(request, target, onAccepted, onDone);
            },
            accepted,
            out answer,
            cancellationToken);

    /// <summary>
    /// Asks for <paramref name="choice"/> in the choice window. Returns false when the window can't be shown. Otherwise
    /// <paramref name="chosen"/> is what was picked, or null when the user cancelled.
    /// </summary>
    public static bool TryChoose(ClipboardChoice choice, IntPtr target, Action? accepted, out string? chosen, CancellationToken cancellationToken = default)
        => TryChoose(target, ClipboardChoiceText.Heading(choice), choice.Options, accepted, out chosen, cancellationToken);

    /// <summary>
    /// Asks the user to choose one of <paramref name="options"/> under <paramref name="heading"/> in the reusable choice window.
    /// </summary>
    public static bool TryChoose(
        IntPtr target,
        string heading,
        IReadOnlyList<string> options,
        Action? accepted,
        out string? chosen,
        CancellationToken cancellationToken = default)
        => TryShow(
            (onAccepted, onDone) =>
            {
                _choiceWindow ??= new ClipboardChoiceWindow(static () => _choiceWindow = null);
                return _choiceWindow.ShowFor(heading, options, target, onAccepted, onDone);
            },
            accepted,
            out chosen,
            cancellationToken);

    /// <summary>
    /// Closes any cached windows, exits the XAML application loop, and joins the prompt STA thread up to <paramref name="timeout"/>.
    /// </summary>
    public static void Shutdown(TimeSpan timeout)
    {
        Thread? thread = Volatile.Read(ref _promptThread);
        if (thread is null)
        {
            return;
        }

        DispatcherQueue? dispatcher = Volatile.Read(ref _dispatcher);
        if (dispatcher is not null)
        {
            _ = dispatcher.TryEnqueue(() =>
            {
                try
                {
                    _promptWindow?.CloseForShutdown();
                    _promptWindow = null;
                    _choiceWindow?.CloseForShutdown();
                    _choiceWindow = null;
                }
                catch (Exception ex) when (ex is COMException or ObjectDisposedException)
                {
                }

                try
                {
                    Application.Current?.Exit();
                }
                catch (Exception ex) when (ex is COMException or ObjectDisposedException)
                {
                }
            });
        }

        if (timeout > TimeSpan.Zero)
        {
            _ = thread.Join(timeout);
        }
    }

    /// <summary>
    /// Opens a window on the prompt thread with <paramref name="open"/>, which receives a callback to run before
    /// hiding when accepted and a callback to call once after hiding with the result, and returns a generation-checked
    /// action that hides the open window on cancellation.
    /// </summary>
    private static bool TryShow(Func<Action, Action<string?>, Action?> open, Action? accepted, out string? answer, CancellationToken cancellationToken)
    {
        answer = null;
        DispatcherQueue? dispatcher = Host.EnsureStarted(cancellationToken);
        if (dispatcher is null)
        {
            return false;
        }

        return TryShowOnDispatcher(action => dispatcher.TryEnqueue(() => action()), open, accepted, out answer, cancellationToken);
    }

    /// <summary>
    /// Dispatches <paramref name="open"/> onto the prompt thread via <paramref name="enqueue"/> and waits for the
    /// result. If <paramref name="cancellationToken"/> fires while the window is open, dispatches its generation-checked
    /// cancel action so an orphaned topmost window never stays on screen and a stale cancel never affects a later session.
    /// Exposed for unit tests.
    /// </summary>
    internal static bool TryShowOnDispatcher(
        Func<Action, bool> enqueue,
        Func<Action, Action<string?>, Action?> open,
        Action? accepted,
        out string? answer,
        CancellationToken cancellationToken)
    {
        answer = null;
        cancellationToken.ThrowIfCancellationRequested();

        long requestGeneration = Interlocked.Increment(ref _showGeneration);

        // A window can complete after shutdown released the worker. Its callback must not signal a disposed wait handle.
        var done = new TaskCompletionSource<(bool Opened, string? Answer)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action? cancelWindow = null;
        int cancelDispatched = 0;

        void InvokeCancelForRequest()
        {
            if (Volatile.Read(ref _showGeneration) != requestGeneration)
            {
                cancelWindow = null;
                return;
            }

            Action? cancel = cancelWindow;
            cancelWindow = null;
            cancel?.Invoke();
        }

        void DispatchCancel()
        {
            if (Interlocked.Exchange(ref cancelDispatched, 1) != 0)
            {
                return;
            }

            _ = enqueue(InvokeCancelForRequest);
        }

        bool queued = enqueue(() =>
        {
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref cancelDispatched) != 0)
            {
                return;
            }

            try
            {
                cancelWindow = open(
                    () =>
                    {
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            accepted?.Invoke();
                        }
                    },
                    typed =>
                    {
                        cancelWindow = null;
                        done.TrySetResult((Opened: true, Answer: typed));
                    });

                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref cancelDispatched) != 0)
                {
                    InvokeCancelForRequest();
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Text Expander couldn't open its prompt window ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
                done.TrySetResult((Opened: false, Answer: null));
            }
        });

        if (!queued)
        {
            Trace.TraceWarning("Text Expander couldn't enqueue its prompt window onto the prompt thread.");
            return false;
        }

        using (cancellationToken.Register(DispatchCancel))
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                (bool opened, string? result) = done.Task.WaitAsync(cancellationToken).GetAwaiter().GetResult();
                cancellationToken.ThrowIfCancellationRequested();
                answer = result;
                return opened;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                DispatchCancel();
                throw;
            }
        }
    }

    private static void StartPromptThread(TaskCompletionSource<DispatcherQueue?> ready)
    {
        var thread = new Thread(() =>
        {
            try
            {
                WinRT.ComWrappersSupport.InitializeComWrappers();
                Application.Start(callbackParams =>
                {
                    _ = callbackParams;
                    DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
                    SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
                    _ = new PromptApp();
                    Volatile.Write(ref _dispatcher, queue);
                    ready.TrySetResult(queue);
                });
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Text Expander couldn't start its prompt host ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
            }
            finally
            {
                Volatile.Write(ref _dispatcher, null);
                ready.TrySetResult(null);
            }
        })
        {
            IsBackground = true,
            Name = "PowerToys Text Expander prompt",
        };
        thread.SetApartmentState(ApartmentState.STA);
        Volatile.Write(ref _promptThread, thread);
        thread.Start();
    }

    /// <summary>
    /// Guarantees the prompt host is launched at most once per process, even if a caller cancels or times out while
    /// startup is still running, and reuses the single ready signal once startup finishes.
    /// </summary>
    internal sealed class Starter<T>
        where T : class
    {
        private readonly object _lock = new();
        private readonly Action<TaskCompletionSource<T?>> _launch;
        private readonly TimeSpan _timeout;
        private TaskCompletionSource<T?>? _ready;
        private volatile bool _timedOut;

        public Starter(Action<TaskCompletionSource<T?>> launch, TimeSpan timeout)
        {
            _launch = launch;
            _timeout = timeout;
        }

        public T? EnsureStarted(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Task<T?> readyTask;
            lock (_lock)
            {
                if (_ready is null)
                {
                    var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _ready = tcs;
                    try
                    {
                        _launch(tcs);
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceWarning($"Text Expander couldn't launch its prompt thread ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
                        tcs.TrySetResult(null);
                    }
                }

                readyTask = _ready.Task;
            }

            if (readyTask.IsCompleted)
            {
                return readyTask.GetAwaiter().GetResult();
            }

            if (_timedOut)
            {
                return null;
            }

            try
            {
                return readyTask.WaitAsync(_timeout, cancellationToken).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                _timedOut = true;
                Trace.TraceWarning($"Text Expander's prompt host timed out after {(int)_timeout.TotalMilliseconds} ms.");
                return null;
            }
        }
    }
}
