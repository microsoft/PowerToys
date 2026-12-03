// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Per-target timing delays (in milliseconds) for keystroke injection and clipboard paste settling.
/// </summary>
public readonly record struct TargetTimingProfile(
    int KeyDelayMs,
    int SentenceBoundaryDelayMs,
    int PreBackspaceDelayMs,
    int PrePasteDelayMs,
    int PasteSettleMs,
    int PasteSettleFloorMs)
{
    /// <summary>
    /// Gets the default timing profile for standard responsive applications.
    /// </summary>
    public static TargetTimingProfile Standard { get; } = new(0, 0, 15, 30, 150, 50);

    /// <summary>
    /// Gets the conservative timing profile calibrated for Windows 11 Notepad.
    /// </summary>
    public static TargetTimingProfile Windows11Notepad { get; } = new(25, 25, 15, 300, 350, 150);
}
