// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Asks the user for a {{prompt:Label}} answer in the Windows 11 prompt window, or shows a notice
/// at the caret if the prompt window couldn't open. Called on the expansion worker, never the hook's thread.
/// </summary>
internal static class PromptDialog
{
    /// <summary>Returns the answer, or null when cancelled or unavailable, which cancels the whole snippet.</summary>
    /// <param name="request">The snippet's question.</param>
    /// <param name="target">The window being typed into; the prompt opens on its screen.</param>
    /// <param name="accepted">Runs on the prompt's thread as an answer is accepted, before the prompt hides.</param>
    /// <param name="uiHost">Optional UI host seam override for tests.</param>
    /// <param name="notifier">Optional notifier seam override for tests.</param>
    /// <param name="cancellationToken">Cancels waiting and closes an open prompt window on shutdown.</param>
    public static string? Show(
        PromptRequest request,
        IntPtr target,
        Action? accepted = null,
        IExpansionUiHost? uiHost = null,
        IUserNotifier? notifier = null,
        CancellationToken cancellationToken = default)
    {
        _ = TryShow(request, target, accepted, out string? answer, uiHost, notifier, cancellationToken);
        return answer;
    }

    /// <summary>
    /// Shows the prompt window. Returns <see langword="true"/> only when the prompt window actually opened;
    /// returns <see langword="false"/> when unavailable (showing a notice and setting <paramref name="answer"/> to <see langword="null"/>).
    /// </summary>
    internal static bool TryShow(
        PromptRequest request,
        IntPtr target,
        Action? accepted,
        out string? answer,
        IExpansionUiHost? uiHost = null,
        IUserNotifier? notifier = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IExpansionUiHost host = uiHost ?? WinUiExpansionUiHost.Instance;
        if (host.TryPrompt(target, request.Label, request.Required, accepted, out answer, cancellationToken))
        {
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        (notifier ?? NoticeBubbleNotifier.Instance).Show(
            target,
            EngineText.Get("Notice_Heading_PromptUnavailable", "Couldn't open the prompt window"),
            EngineText.Get("Notice_PromptUnavailable", "Text Expander couldn't open the prompt window, so the trigger was left as you typed it."));
        answer = null;
        return false;
    }
}
