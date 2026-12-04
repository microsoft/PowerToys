// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Asks which to insert when a clipboard variable has two or more to choose from, such as two email addresses for
/// {{clipboard:email}}, or recent copies in clipboard history for {{clipboard:pick}}, in the choice window, or shows
/// a notice at the caret if the window couldn't open. Called on the expansion worker, never the hook's thread.
/// </summary>
internal static class ClipboardChoiceDialog
{
    /// <summary>Returns the pick, or null when cancelled or unavailable, which cancels the whole snippet.</summary>
    /// <param name="target">The window being typed into; the window opens on its screen.</param>
    /// <param name="accepted">Runs on the window's thread as a pick is accepted, before the window goes.</param>
    public static string? Show(ClipboardChoice choice, IntPtr target, Action? accepted = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        cancellationToken.ThrowIfCancellationRequested();
        Debug.Assert(choice.Options.Count >= 2, "Core asks for a choice only when two or more options exist.");

        if (PromptHost.TryChoose(choice, target, accepted, out string? chosen, cancellationToken))
        {
            return chosen;
        }

        cancellationToken.ThrowIfCancellationRequested();
        PromptDialog.ShowUnavailableNotice(target);
        return null;
    }

    /// <summary>Gets whether <paramref name="tokens"/> picks from clipboard history, as {{clipboard:pick}} does.</summary>
    internal static bool PicksCopy(IReadOnlyList<SnippetToken> tokens)
    {
        foreach (SnippetToken token in tokens)
        {
            if (token.Kind == SnippetTokenKind.Clipboard && token.Clipboard.PickCopy)
            {
                return true;
            }
        }

        return false;
    }
}
