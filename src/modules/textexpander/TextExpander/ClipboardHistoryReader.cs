// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;

using WinClipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using WinClipboardHistoryItemsResultStatus = global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus;
using WinStandardDataFormats = global::Windows.ApplicationModel.DataTransfer.StandardDataFormats;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Reads the text of recent copies from Windows clipboard history (Windows logo key + V) for a snippet that picks from it,
/// as {{clipboard:pick}} does. Windows lets the engine read it while the user's app is in front, so it's read before any
/// window opens. What's read is used for that one expansion only: it's never logged or kept.
/// </summary>
internal static class ClipboardHistoryReader
{
    /// <summary>The most copies read, as many as Windows keeps.</summary>
    internal const int MaxCopies = 25;

    /// <summary>Unified timeout for reading Windows clipboard history.</summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    // Set only while a read is running, even after its caller times out; never keeps the result.
    private static int _reading;

    /// <summary>
    /// Starts reading clipboard history asynchronously on the thread pool without nested <see cref="Task.Run"/> calls.
    /// Exceptions are handled inside the task so timed-out or cancelled reads never produce unobserved task exceptions.
    /// </summary>
    public static Task<ClipboardHistory> StartReadAsync()
        => StartReadAsync(WinClipboard.IsHistoryEnabled, ReadAsync);

    internal static Task<ClipboardHistory> StartReadAsync(Func<bool> isEnabled, Func<Task<ClipboardHistory>> readAsync)
    {
        try
        {
            if (!isEnabled())
            {
                return Task.FromResult(ClipboardHistory.TurnedOff);
            }

            if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
            {
                return Task.FromResult(ClipboardHistory.NotRead);
            }

            return Task.Run(() => RunGuardedReadAsync(readAsync));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning($"Text Expander couldn't read clipboard history (0x{ex.HResult:X8}), so nothing was inserted from it.");
            return Task.FromResult(ClipboardHistory.NotRead);
        }
    }

    /// <summary>
    /// Gets the text copies in clipboard history, newest first and each different one once; or that history is off, or
    /// couldn't be read within 2 seconds.
    /// </summary>
    public static ClipboardHistory Read(CancellationToken cancellationToken = default)
        => Read(WinClipboard.IsHistoryEnabled, ReadAsync, DefaultTimeout, cancellationToken);

    /// <summary>
    /// Reads clipboard history with <paramref name="readAsync"/>, one read at a time. A read that timed out may still be
    /// running, as when Windows' clipboard service hangs. Another isn't started next to it, where it would hang too: until
    /// it ends, history can't be read.
    /// </summary>
    internal static ClipboardHistory Read(Func<bool> isEnabled, Func<Task<ClipboardHistory>> readAsync, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<ClipboardHistory> read = StartReadAsync(isEnabled, readAsync);
        try
        {
            return read.WaitAsync(timeout, cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return ClipboardHistory.NotRead;
        }
    }

    private static async Task<ClipboardHistory> RunGuardedReadAsync(Func<Task<ClipboardHistory>> readAsync)
    {
        try
        {
            return await readAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning($"Text Expander couldn't read clipboard history (0x{ex.HResult:X8}), so nothing was inserted from it.");
            return ClipboardHistory.NotRead;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Text Expander couldn't read clipboard history ({ex.GetType().Name}, 0x{ex.HResult:X8}), so nothing was inserted from it.");
            return ClipboardHistory.NotRead;
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    private static async Task<ClipboardHistory> ReadAsync()
    {
        var result = await WinClipboard.GetHistoryItemsAsync();
        switch (result.Status)
        {
            case WinClipboardHistoryItemsResultStatus.Success:
                break;
            case WinClipboardHistoryItemsResultStatus.ClipboardHistoryDisabled:
                return ClipboardHistory.TurnedOff;
            default:
                return ClipboardHistory.NotRead;
        }

        var texts = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in result.Items)
        {
            if (texts.Count >= MaxCopies)
            {
                break;
            }

            try
            {
                if (item.Content.Contains(WinStandardDataFormats.Text))
                {
                    string text = await item.Content.GetTextAsync();
                    if (!string.IsNullOrWhiteSpace(text) && seen.Add(text))
                    {
                        texts.Add(text);
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Skip individual unreadable or evicted history entries so the remaining copies still work.
            }
        }

        return new ClipboardHistory(ClipboardHistoryState.Read, texts);
    }
}
