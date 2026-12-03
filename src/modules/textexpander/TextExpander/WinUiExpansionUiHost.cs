// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Adapts <see cref="PromptHost"/> to <see cref="IExpansionUiHost"/> so prompt and choice dialogs are accessed
/// through the neutral InputEngine seam.
/// </summary>
internal sealed class WinUiExpansionUiHost : IExpansionUiHost
{
    public static WinUiExpansionUiHost Instance { get; } = new();

    public bool TryPrompt(
        IntPtr targetWindow,
        string question,
        bool required,
        Action? accepted,
        out string? answer,
        CancellationToken cancellationToken = default)
        => PromptHost.TryAsk(new PromptRequest(question, required), targetWindow, accepted, out answer, cancellationToken);

    public bool TryChoose(
        IntPtr targetWindow,
        string heading,
        IReadOnlyList<string> options,
        Action? accepted,
        out string? selected,
        CancellationToken cancellationToken = default)
        => PromptHost.TryChoose(targetWindow, heading, options, accepted, out selected, cancellationToken);

    public void Shutdown(TimeSpan timeout)
        => PromptHost.Shutdown(timeout);
}
