// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Asks which to insert when a clipboard variable has two or more to choose from, such as two email addresses for
/// {{clipboard:email}}, or recent copies in clipboard history for {{clipboard:pick}}, in the choice window. Called on the
/// expansion worker, never the hook's thread.
/// </summary>
internal static class ClipboardChoiceDialog
{
    /// <summary>Returns the pick, or null when cancelled or unavailable, which cancels the whole snippet.</summary>
    /// <param name="choice">The choices to present.</param>
    /// <param name="target">The window being typed into; the window opens on its screen.</param>
    /// <param name="accepted">Runs on the window's thread as a pick is accepted, before the window hides.</param>
    /// <param name="uiHost">Optional UI host seam override for tests.</param>
    /// <param name="notifier">Optional notifier seam override for tests.</param>
    /// <param name="cancellationToken">Cancels waiting and closes an open choice window on shutdown.</param>
    public static string? Show(
        ClipboardChoice choice,
        IntPtr target,
        Action? accepted = null,
        IExpansionUiHost? uiHost = null,
        IUserNotifier? notifier = null,
        CancellationToken cancellationToken = default)
    {
        _ = TryShow(choice, target, accepted, out string? chosen, uiHost, notifier, cancellationToken);
        return chosen;
    }

    /// <summary>
    /// Shows the choice window if two or more options exist. Returns <see langword="true"/> only when a choice window
    /// actually opened; returns <see langword="false"/> when no window was needed or when the UI host was unavailable
    /// (failing closed with a notice and <paramref name="chosen"/> set to <see langword="null"/>).
    /// </summary>
    internal static bool TryShow(
        ClipboardChoice choice,
        IntPtr target,
        Action? accepted,
        out string? chosen,
        IExpansionUiHost? uiHost = null,
        IUserNotifier? notifier = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        cancellationToken.ThrowIfCancellationRequested();

        // Core asks only with two or more; anything less needs no window.
        if (choice.Options.Count < 2)
        {
            accepted?.Invoke();
            chosen = choice.Options.Count == 1 ? choice.Options[0] : string.Empty;
            return false;
        }

        IExpansionUiHost host = uiHost ?? WinUiExpansionUiHost.Instance;
        if (host.TryChoose(target, ClipboardChoiceText.Heading(choice), choice.Options, accepted, out chosen, cancellationToken))
        {
            return true;
        }

        // Fail closed: never silently accept Options[0] when the choice window could not open.
        cancellationToken.ThrowIfCancellationRequested();
        (notifier ?? NoticeBubbleNotifier.Instance).Show(
            target,
            EngineText.Get("Notice_Heading_ChoiceUnavailable", "Couldn't open the choice window"),
            EngineText.Get("Notice_ChoiceUnavailable", "Text Expander couldn't open the choice window, so the trigger was left as you typed it."));
        chosen = null;
        return false;
    }

    /// <summary>Waits for clipboard history read ahead, at most <paramref name="timeout"/> (default 2 seconds): unread if it isn't read by then.</summary>
    internal static ClipboardHistory Await(Task<ClipboardHistory> history, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(history);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return history.WaitAsync(timeout ?? ClipboardHistoryReader.DefaultTimeout, cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return ClipboardHistory.NotRead;
        }
    }
}
