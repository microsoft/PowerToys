// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Hosts interactive prompts and option-selection dialogs requested during text expansion.
/// </summary>
public interface IExpansionUiHost
{
    /// <summary>
    /// Prompts the user for text input on behalf of an expansion targeting <paramref name="targetWindow"/>.
    /// </summary>
    /// <param name="targetWindow">The target window where the expansion was triggered.</param>
    /// <param name="question">The prompt label shown to the user.</param>
    /// <param name="required">Whether a non-empty answer is required before acceptance.</param>
    /// <param name="accepted">Optional callback invoked on acceptance before closing the dialog.</param>
    /// <param name="answer">Receives the user's answer, or <see langword="null"/> if cancelled or unable to show.</param>
    /// <param name="cancellationToken">Token that cancels the prompt and closes its dialog.</param>
    /// <returns><see langword="true"/> if the prompt dialog was shown; otherwise <see langword="false"/>.</returns>
    bool TryPrompt(IntPtr targetWindow, string question, bool required, Action? accepted, out string? answer, CancellationToken cancellationToken = default);

    /// <summary>
    /// Prompts the user to select one option from <paramref name="options"/> on behalf of an expansion targeting <paramref name="targetWindow"/>.
    /// </summary>
    /// <param name="targetWindow">The target window where the expansion was triggered.</param>
    /// <param name="heading">The dialog heading describing the choice.</param>
    /// <param name="options">The available choices presented to the user.</param>
    /// <param name="accepted">Optional callback invoked on acceptance before closing the dialog.</param>
    /// <param name="selected">Receives the chosen option, or <see langword="null"/> if cancelled or unable to show.</param>
    /// <param name="cancellationToken">Token that cancels the choice dialog and closes it.</param>
    /// <returns><see langword="true"/> if the choice dialog was shown; otherwise <see langword="false"/>.</returns>
    bool TryChoose(IntPtr targetWindow, string heading, IReadOnlyList<string> options, Action? accepted, out string? selected, CancellationToken cancellationToken = default);

    /// <summary>
    /// Shuts down the UI host and waits up to <paramref name="timeout"/> for its UI thread to exit cleanly.
    /// </summary>
    /// <param name="timeout">Maximum time to wait for clean shutdown.</param>
    void Shutdown(TimeSpan timeout);
}
