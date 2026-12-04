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

    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    // Set only while a read is running, even after its caller times out; never keeps the result.
    private static int _reading;

    /// <summary>
    /// Starts reading the text copies in clipboard history, newest first and each different one once.
    /// Returns a completed result immediately when history is off or another read is still in flight.
    /// </summary>
    public static Task<ClipboardHistory> StartRead() => StartRead(WinClipboard.IsHistoryEnabled, ReadAsync);

    /// <summary>
    /// Starts reading clipboard history with <paramref name="readAsync"/>, one read at a time. A read that timed out
    /// may still be running, as when Windows' clipboard service hangs. Another isn't started next to it, where it would
    /// hang too: until it ends, history can't be read.
    /// </summary>
    internal static Task<ClipboardHistory> StartRead(Func<bool> isEnabled, Func<Task<ClipboardHistory>> readAsync)
    {
        try
        {
            if (!isEnabled())
            {
                return Task.FromResult(ClipboardHistory.TurnedOff);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            LogReadFailure(ex);
            return Task.FromResult(ClipboardHistory.NotRead);
        }

        if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0)
        {
            return Task.FromResult(ClipboardHistory.NotRead);
        }

        return Task.Run(async () =>
        {
            try
            {
                return await readAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogReadFailure(ex);
                return ClipboardHistory.NotRead;
            }
            finally
            {
                Volatile.Write(ref _reading, 0);
            }
        });
    }

    /// <summary>Waits up to <see cref="DefaultTimeout"/> for <paramref name="task"/>; returns <see cref="ClipboardHistory.NotRead"/> on timeout.</summary>
    public static ClipboardHistory WaitForResult(Task<ClipboardHistory> task) => WaitForResult(task, DefaultTimeout);

    /// <summary>Waits up to <paramref name="timeout"/> for <paramref name="task"/>; returns <see cref="ClipboardHistory.NotRead"/> on timeout.</summary>
    internal static ClipboardHistory WaitForResult(Task<ClipboardHistory> task, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Wait(timeout) ? task.Result : ClipboardHistory.NotRead;
    }

    private static void LogReadFailure(Exception ex)
        => Trace.TraceWarning($"Text Expander couldn't read clipboard history (0x{ex.HResult:X8}), so nothing was inserted from it.");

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

            if (item.Content.Contains(WinStandardDataFormats.Text))
            {
                string text = await item.Content.GetTextAsync();
                if (!string.IsNullOrEmpty(text) && seen.Add(text))
                {
                    texts.Add(text);
                }
            }
        }

        return new ClipboardHistory(ClipboardHistoryState.Read, texts);
    }
}
