// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander.Editor.ViewModels
{
    /// <summary>The typed result of switching Text Expander to an existing snippets file.</summary>
    /// <param name="Outcome">Whether switching succeeded, refused a non-snippets file, or failed.</param>
    /// <param name="Status">The localized status message to display when <paramref name="Outcome"/> is <see cref="UseSnippetsOutcome.Success"/>, or null.</param>
    /// <param name="Error">The localized error message when <paramref name="Outcome"/> is not <see cref="UseSnippetsOutcome.Success"/>, or null.</param>
    public readonly record struct UseSnippetsResult(UseSnippetsOutcome Outcome, string Status, string Error);
}
