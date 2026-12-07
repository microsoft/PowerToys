// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class ClipboardBorrowTests
{
    private static readonly string[] CaptureCalls = ["read 13", "read 1"];
    private static readonly string[] BorrowCalls = ["open", "capture", "empty", "write", "close"];
    private static readonly string[] RollbackCalls = ["open", "capture", "empty", "write", "rollback", "close"];

    [TestMethod]
    public void Capture_ReadsEveryPlannedFormatInOrder()
    {
        var calls = new List<string>();
        using Clipboard.Snapshot? snapshot = Clipboard.Capture(
            [ClipboardFormats.CF_UNICODETEXT, ClipboardFormats.CF_TEXT],
            (format, _) =>
            {
                calls.Add($"read {format}");
                return [1, 0];
            });

        Assert.IsNotNull(snapshot);
        Assert.AreEqual(2, snapshot.Entries.Count);
        CollectionAssert.AreEqual(CaptureCalls, calls);
    }

    [TestMethod]
    public void BorrowForTextCore_CapturesEmptiesWritesAndClosesInSingleOpen()
    {
        var calls = new List<string>();
        bool heldOpen = false;
        byte[] original = Encoding.Unicode.GetBytes("Original copy\0");

        bool borrowed = Clipboard.BorrowForTextCore(
            "Snippet",
            () =>
            {
                calls.Add("open");
                heldOpen = true;
                return true;
            },
            () =>
            {
                Assert.IsTrue(heldOpen, "Capture must run while the clipboard is open.");
                calls.Add("capture");
                return new Clipboard.Snapshot([new ClipboardEntry(ClipboardFormats.CF_UNICODETEXT, original)]);
            },
            () =>
            {
                Assert.IsTrue(heldOpen, "Empty must run in the same open critical section.");
                calls.Add("empty");
                return true;
            },
            () =>
            {
                Assert.IsTrue(heldOpen, "Write must run in the same open critical section.");
                calls.Add("write");
                return true;
            },
            _ => Assert.Fail("Rollback must not run when publication succeeds."),
            () =>
            {
                Assert.IsTrue(heldOpen);
                heldOpen = false;
                calls.Add("close");
            },
            out Clipboard.Snapshot? snapshot);

        using (snapshot)
        {
            Assert.IsTrue(borrowed);
            Assert.IsNotNull(snapshot);
            Assert.AreEqual(1, snapshot.Entries.Count);
            Assert.IsFalse(heldOpen);
            CollectionAssert.AreEqual(BorrowCalls, calls);
        }
    }

    [TestMethod]
    public void BorrowForTextCore_EmbeddedNull_RefusesBeforeOpening()
    {
        int opens = 0;
        int closes = 0;

        bool borrowed = Clipboard.BorrowForTextCore(
            "before\0after",
            () =>
            {
                opens++;
                return true;
            },
            () => throw new AssertFailedException("Capture must not run."),
            () => throw new AssertFailedException("Empty must not run."),
            () => throw new AssertFailedException("Write must not run."),
            _ => throw new AssertFailedException("Rollback must not run."),
            () => closes++,
            out Clipboard.Snapshot? snapshot);

        Assert.IsFalse(borrowed);
        Assert.IsNull(snapshot);
        Assert.AreEqual(0, opens);
        Assert.AreEqual(0, closes);
    }

    [TestMethod]
    public void BorrowForTextCore_CannotOpen_RefusesWithoutClosing()
    {
        int captures = 0;
        int closes = 0;

        bool borrowed = Clipboard.BorrowForTextCore(
            "Snippet",
            () => false,
            () =>
            {
                captures++;
                return new Clipboard.Snapshot([]);
            },
            () => throw new AssertFailedException("Empty must not run."),
            () => throw new AssertFailedException("Write must not run."),
            _ => throw new AssertFailedException("Rollback must not run."),
            () => closes++,
            out Clipboard.Snapshot? snapshot);

        Assert.IsFalse(borrowed);
        Assert.IsNull(snapshot);
        Assert.AreEqual(0, captures);
        Assert.AreEqual(0, closes);
    }

    [TestMethod]
    public void BorrowForTextCore_CaptureReturnsNull_ClosesWithoutEmptying()
    {
        bool heldOpen = false;
        int empties = 0;
        int writes = 0;
        int rollbacks = 0;
        int closes = 0;

        bool borrowed = Clipboard.BorrowForTextCore(
            "Snippet",
            () =>
            {
                heldOpen = true;
                return true;
            },
            () => null,
            () =>
            {
                empties++;
                return true;
            },
            () =>
            {
                writes++;
                return true;
            },
            _ => rollbacks++,
            () =>
            {
                heldOpen = false;
                closes++;
            },
            out Clipboard.Snapshot? snapshot);

        Assert.IsFalse(borrowed);
        Assert.IsNull(snapshot);
        Assert.AreEqual(0, empties);
        Assert.AreEqual(0, writes);
        Assert.AreEqual(0, rollbacks);
        Assert.AreEqual(1, closes);
        Assert.IsFalse(heldOpen);
    }

    [TestMethod]
    public void BorrowForTextCore_EmptyFails_DisposesSnapshotAndClosesWithoutWriting()
    {
        byte[] capturedBytes = Encoding.Unicode.GetBytes("Secret\0");
        int writes = 0;
        int rollbacks = 0;
        int closes = 0;

        bool borrowed = Clipboard.BorrowForTextCore(
            "Snippet",
            () => true,
            () => new Clipboard.Snapshot([new ClipboardEntry(ClipboardFormats.CF_UNICODETEXT, capturedBytes)]),
            () => false,
            () =>
            {
                writes++;
                return true;
            },
            _ => rollbacks++,
            () => closes++,
            out Clipboard.Snapshot? snapshot);

        Assert.IsFalse(borrowed);
        Assert.IsNull(snapshot);
        Assert.AreEqual(0, writes);
        Assert.AreEqual(0, rollbacks);
        Assert.AreEqual(1, closes);
        Assert.IsTrue(capturedBytes.All(b => b == 0), "Captured clipboard bytes must be zeroed on failure.");
    }

    [TestMethod]
    public void BorrowForTextCore_WriteFails_RollsBackWhileOpenThenDisposesAndCloses()
    {
        var calls = new List<string>();
        byte[] capturedBytes = Encoding.Unicode.GetBytes("Original\0");
        byte[] expectedCopy = [.. capturedBytes];
        byte[]? rolledBackCopy = null;
        bool heldOpen = false;

        bool borrowed = Clipboard.BorrowForTextCore(
            "Snippet",
            () =>
            {
                calls.Add("open");
                heldOpen = true;
                return true;
            },
            () =>
            {
                calls.Add("capture");
                return new Clipboard.Snapshot([new ClipboardEntry(ClipboardFormats.CF_UNICODETEXT, capturedBytes)]);
            },
            () =>
            {
                calls.Add("empty");
                return true;
            },
            () =>
            {
                calls.Add("write");
                return false;
            },
            captured =>
            {
                Assert.IsTrue(heldOpen, "Rollback must run before closing the clipboard.");
                calls.Add("rollback");
                rolledBackCopy = [.. captured.Entries.Single().Data];
            },
            () =>
            {
                heldOpen = false;
                calls.Add("close");
            },
            out Clipboard.Snapshot? snapshot);

        Assert.IsFalse(borrowed);
        Assert.IsNull(snapshot);
        Assert.IsFalse(heldOpen);
        CollectionAssert.AreEqual(RollbackCalls, calls);
        CollectionAssert.AreEqual(expectedCopy, rolledBackCopy, "Rollback must receive the intact bytes before disposal.");
        Assert.IsTrue(capturedBytes.All(b => b == 0), "Captured clipboard bytes must be zeroed after rollback.");
    }
}
