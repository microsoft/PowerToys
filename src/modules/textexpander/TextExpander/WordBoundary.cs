// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Runtime word-boundary options backed by the atomic <see cref="Microsoft.PowerToys.InputEngine.EngineOptions"/> snapshot.
/// </summary>
internal static class WordBoundary
{
    /// <summary>Gets or sets a value indicating whether a trigger must be followed by a word terminator before it fires.</summary>
    public static bool Required
    {
        get => Program.CurrentOptions.RequireWordBoundary;
        set => Program.UpdateOptions(options => options with { RequireWordBoundary = value });
    }

    /// <summary>
    /// Gets or sets a value indicating whether the terminator that released the trigger is given back after
    /// the replacement. Only consulted when <see cref="Required"/> is on.
    /// </summary>
    public static bool KeepTerminator
    {
        get => Program.CurrentOptions.KeepTerminator;
        set => Program.UpdateOptions(options => options with { KeepTerminator = value });
    }
}
