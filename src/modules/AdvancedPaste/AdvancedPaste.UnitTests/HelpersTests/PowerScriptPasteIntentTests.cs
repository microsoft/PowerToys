// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Threading;
using System.Threading.Tasks;
using AdvancedPaste.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AdvancedPaste.UnitTests.HelpersTests;

[TestClass]
public sealed class PowerScriptPasteIntentTests
{
    [TestMethod]
    [DataRow(3, 10, 1, false, false)] // The user switched windows before the script finished.
    [DataRow(2, 11, 1, false, false)] // A newer clipboard item must not be overwritten.
    [DataRow(2, 10, 3, false, true)] // Hiding the picker revealed another window.
    [DataRow(2, 10, 0, false, true)] // The original target closed.
    [DataRow(2, 10, 1, true, false)]
    public async Task WritesAndPastesOnlyToTheOriginalDestination(int foreground, int sequence, int revealed, bool expected, bool expectReveal)
    {
        var writes = 0;
        var pastes = 0;
        var reveals = 0;
        var intent = new PowerScriptPasteIntent(1, 10);
        var delivered = await intent.TryDeliverAsync(
            2,
            () => foreground,
            () => (uint)sequence,
            () => foreground = revealed,
            () => reveals++,
            expectedSequence =>
            {
                Assert.AreEqual(10U, expectedSequence);
                writes++;
                return Task.FromResult((uint)++sequence);
            },
            () => pastes++,
            CancellationToken.None);

        Assert.AreEqual(expected, delivered);
        Assert.AreEqual(expected ? 1 : 0, writes);
        Assert.AreEqual(expected ? 1 : 0, pastes);
        Assert.AreEqual(expectReveal ? 1 : 0, reveals);
    }

    [TestMethod]
    [DataRow(3, 11, 11)] // Focus changed during the clipboard write.
    [DataRow(1, 12, 11)] // The result was copied over before paste.
    [DataRow(1, 11, 0)] // Could not identify the result on the clipboard.
    public async Task DoesNotSendKeysIfContextChangesWhileCopying(int foregroundAfter, int sequenceAfter, int resultSequence)
    {
        var foreground = 1;
        uint sequence = 10;
        var copies = 0;
        var intent = new PowerScriptPasteIntent(1, sequence);
        var delivered = await intent.TryDeliverAsync(
            2,
            () => foreground,
            () => sequence,
            () => Assert.Fail("Picker was not foreground."),
            () => Assert.Fail("A picker hidden by the user must stay hidden."),
            _ =>
            {
                copies++;
                foreground = foregroundAfter;
                sequence = (uint)sequenceAfter;
                return Task.FromResult((uint)resultSequence);
            },
            () => Assert.Fail("Must not send Ctrl+V."),
            CancellationToken.None);

        Assert.IsFalse(delivered);
        Assert.AreEqual(1, copies);
    }
}
