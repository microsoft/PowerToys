// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Captures the clipboard sequence number after this app writes to the clipboard so a later restore can verify
/// nobody else copied over it in the meantime. Free of Win32 so the ordering rule is testable.
/// </summary>
internal static class ClipboardLoan
{
    /// <summary>
    /// Captures the clipboard's sequence number right after our own write, then checks whether our window still owns
    /// the clipboard. Asked in that order, a copy someone made in between can't pass for ours, since emptying the
    /// clipboard to write it made them its owner: this returns <see langword="false"/> and nothing may be put back over
    /// their copy. The number can't be taken while the clipboard is still open: closing it adds the formats Windows
    /// makes from the text, which move the number on.
    /// </summary>
    /// <param name="sequence">Reads the clipboard's sequence number.</param>
    /// <param name="stillOurs">Whether our window still owns the clipboard.</param>
    /// <param name="expectedSequence">The captured sequence number when the clipboard is still ours; otherwise 0.</param>
    public static bool TryCaptureSequence(Func<uint> sequence, Func<bool> stillOurs, out uint expectedSequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(stillOurs);

        uint seq = sequence();
        if (!stillOurs())
        {
            expectedSequence = 0;
            return false;
        }

        expectedSequence = seq;
        return true;
    }
}
