// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Runs the prompt and clipboard-choice WinUI 3 window on a lazily-started STA thread of its own, so an engine
/// that never prompts never loads XAML. It is never the keyboard hook's thread: the hook keeps answering Windows
/// while a window is open. The expansion worker waits here for each answer, so prompts are asked one at a time.
/// </summary>
internal static class PromptHost
{
    private const int StartTimeoutMs = 10_000;
    private const int ShutdownTimeoutMs = 500;

    private static readonly Starter<DispatcherQueue> Host = new(StartPromptThread, TimeSpan.FromMilliseconds(StartTimeoutMs));

    // Owned and touched exclusively on the prompt STA thread.
    private static PromptWindow? _window;

    /// <summary>
    /// Asks <paramref name="request"/> in the prompt window, or shows a pure-Win32 notice at the caret if the
    /// WinUI prompt host couldn't open. Returns null when cancelled or unavailable.
    /// </summary>
    public static string? Ask(PromptRequest request, IntPtr target, Action? accepted = null, CancellationToken cancellationToken = default)
    {
        if (TryAsk(request, target, accepted, out string? answer, cancellationToken))
        {
            return answer;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ShowUnavailableNotice(target);
        return null;
    }

    /// <summary>
    /// Asks for <paramref name="choice"/> in the choice window, or shows a pure-Win32 notice at the caret if the
    /// WinUI prompt host couldn't open. Returns null when cancelled or unavailable.
    /// </summary>
    public static string? Choose(ClipboardChoice choice, IntPtr target, Action? accepted = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        cancellationToken.ThrowIfCancellationRequested();
        Debug.Assert(choice.Options.Count >= 2, "Core asks for a choice only when two or more options exist.");

        if (TryChoose(choice, target, accepted, out string? chosen, cancellationToken))
        {
            return chosen;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ShowUnavailableNotice(target);
        return null;
    }

    /// <summary>
    /// Asks <paramref name="request"/> in the prompt window. Returns false when the window can't be
    /// shown. Otherwise <paramref name="answer"/> is the answer, or null when the user cancelled.
    /// </summary>
    public static bool TryAsk(PromptRequest request, IntPtr target, Action? accepted, out string? answer, CancellationToken cancellationToken = default)
        => TryShow(
            (onAccepted, onDone) =>
            {
                PromptWindow window = _window ??= new PromptWindow();
                window.ShowPrompt(request, target, onAccepted, onDone);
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
                PromptWindow window = _window ??= new PromptWindow();
                window.ShowChoice(choice, target, onAccepted, onDone);
                return window.Cancel;
            },
            accepted,
            out chosen,
            cancellationToken);

    /// <summary>
    /// Closes the reusable prompt window and exits the prompt WinUI loop during engine shutdown, only if the
    /// prompt host was ever started.
    /// </summary>
    public static void Shutdown()
    {
        if (!Host.TryGetReady(out DispatcherQueue? dispatcher) || dispatcher is null)
        {
            return;
        }

        using var done = new ManualResetEventSlim();
        if (dispatcher.TryEnqueue(() =>
        {
            try
            {
                PromptWindow? window = _window;
                _window = null;
                window?.DestroyForShutdown();
                Application.Current?.Exit();
            }
            finally
            {
                done.Set();
            }
        }))
        {
            _ = done.Wait(ShutdownTimeoutMs);
        }
    }

    internal static void ShowUnavailableNotice(IntPtr target)
        => NoticeBubble.Show(
            target,
            EngineText.Get("Notice_Heading_PromptUnavailable", "Couldn't open the prompt window"),
            EngineText.Get("Notice_PromptUnavailable", "Text Expander couldn't open the prompt window, so the trigger was left as you typed it."));

    /// <summary>
    /// Opens a window on the prompt thread with <paramref name="open"/>, which receives a callback to run before
    /// hiding when accepted and a callback to call once after hiding with the result, and returns an action that
    /// cancels the open window on cancellation.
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
    /// result. If <paramref name="cancellationToken"/> fires while the window is open, dispatches its cancel action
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
            (bool opened, string? result) = done.Task.WaitAsync(cancellationToken).GetAwaiter().GetResult();
            cancellationToken.ThrowIfCancellationRequested();
            answer = result;
            return opened;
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
        private readonly Lazy<Task<T?>> _start;
        private readonly TimeSpan _timeout;
        private int _timedOut;

        public Starter(Action<TaskCompletionSource<T?>> launch, TimeSpan timeout)
        {
            _timeout = timeout;
            _start = new Lazy<Task<T?>>(
                () =>
                {
                    var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        launch(tcs);
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceWarning($"Text Expander couldn't launch its prompt thread ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
                        tcs.TrySetResult(null);
                    }

                    return tcs.Task;
                },
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public bool TryGetReady(out T? value)
        {
            if (_start.IsValueCreated && _start.Value.IsCompletedSuccessfully)
            {
                value = _start.Value.Result;
                return value is not null;
            }

            value = null;
            return false;
        }

        public T? EnsureStarted(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Task<T?> readyTask = _start.Value;
            if (readyTask.IsCompleted)
            {
                return readyTask.GetAwaiter().GetResult();
            }

            if (Volatile.Read(ref _timedOut) != 0)
            {
                return null;
            }

            try
            {
                return readyTask.WaitAsync(_timeout, cancellationToken).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                Volatile.Write(ref _timedOut, 1);
                Trace.TraceWarning($"Text Expander's prompt host timed out after {(int)_timeout.TotalMilliseconds} ms.");
                return null;
            }
        }
    }
}
