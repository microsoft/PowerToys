// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Classifies a keyboard hook event based on its <c>dwExtraInfo</c> tag.
/// </summary>
public enum InputTagKind
{
    /// <summary>
    /// Ordinary user typing that participates in trigger matching.
    /// </summary>
    Typing,

    /// <summary>
    /// Synthetic input that must be ignored completely by the hook.
    /// </summary>
    Ignored,

    /// <summary>
    /// Input that reaches the target application and may move the caret, but must not participate in trigger matching.
    /// </summary>
    Unmatched,
}
