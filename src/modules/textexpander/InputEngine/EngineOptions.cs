// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Immutable runtime configuration options for the input engine.
/// </summary>
public sealed record EngineOptions(
    string InjectionMode = "auto",
    int ClipboardThresholdChars = 5,
    bool AcceptRemappedInput = true,
    bool RequireWordBoundary = true,
    bool KeepTerminator = true)
{
    /// <summary>
    /// Gets the default engine options.
    /// </summary>
    public static EngineOptions Default { get; } = new();
}
