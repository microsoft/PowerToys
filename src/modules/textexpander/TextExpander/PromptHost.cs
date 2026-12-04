// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Runs the {{prompt}} window's XAML on a thread of its own, started the first time a snippet asks
/// for something, so an engine that never prompts never loads XAML. It is never the keyboard hook's
/// thread: the hook keeps answering Windows while a prompt is open. The expansion worker waits here
/// for each answer, so prompts are asked one at a time, in order.
/// </summary>
internal static class PromptHost
{
    private const int StartTimeoutMs = 10_000;

    private static readonly Starter<DispatcherQueue> Host = new(StartPromptThread, TimeSpan.FromMilliseconds(StartTimeoutMs));

    /// <summary>
    /// Asks <paramref name="request"/> in the prompt window. Returns false when the window can't be
    /// shown. Otherwise <paramref name="answer"/> is the answer, or null when the user cancelled.
    /// </summary>
    public static bool TryAsk(PromptRequest request, IntPtr target, Action? accepted, out string? answer, CancellationToken cancellationToken = default)
        => TryShow(
            (onAccepted, onDone) =>
            {
                var window = new PromptWindow(request, target, onAccepted, onDone);
                window.Open();
                return window.Cancel;
            },
            accepted,
            out answer,
            cancellationToken);

    /// <summary>
    /// Asks for <paramref name="choice"/> in the choice window. Returns false when the window can't be shown. Otherwise
    /// <paramref name="chosen"/> is what was picked, or null when the user cancelled.
    /// </summary>
    public static bool TryChoose(ClipboardChoice choice, IntPtr target, Action? accepted, out string? chosen, CancellationToken cancellationToken = default)
        => TryShow(
            (onAccepted, onDone) =>
            {
                var window = new ClipboardChoiceWindow(choice, target, onAccepted, onDone);
                window.Open();
                return window.Cancel;
            },
            accepted,
            out chosen,
            cancellationToken);

    /// <summary>
    /// Opens a window on the prompt thread with <paramref name="open"/>, which receives a callback to run before
    /// closing when accepted and a callback to call once after closing with the result, and returns an action that
    /// closes the open window on cancellation.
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
    /// result. If <paramref name="cancellationToken"/> fires while the window is open, dispatches its close action
    /// so an orphaned topmost window never stays on screen. Exposed for unit tests.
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

        // A window can complete after shutdown released the worker. Its callback must not signal a disposed wait handle.
        var done = new TaskCompletionSource<(bool Opened, string? Answer)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action? cancelWindow = null;
        int cancelDispatched = 0;

        void DispatchCancel()
        {
            if (Interlocked.Exchange(ref cancelDispatched, 1) != 0)
            {
                return;
            }

            _ = enqueue(() =>
            {
                Action? cancel = cancelWindow;
                cancelWindow = null;
                cancel?.Invoke();
            });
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
                    Action? cancel = cancelWindow;
                    cancelWindow = null;
                    cancel?.Invoke();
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
                    ready.TrySetResult(queue);
                });
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"Text Expander couldn't start its prompt host ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
            }
            finally
            {
                ready.TrySetResult(null);
            }
        })
        {
            IsBackground = true,
            Name = "PowerToys Text Expander prompt",
        };
        thread.SetApartmentState(ApartmentState.STA);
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
