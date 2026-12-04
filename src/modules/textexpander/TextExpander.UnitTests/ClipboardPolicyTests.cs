// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class ClipboardPolicyTests
{
    private static readonly int[] SingleRetryDelay = [Clipboard.RestoreRetryDelayMs];

    [TestMethod]
    public void CapturePlanPreservesRestorableFormatsAndRefusesHandles()
    {
        CollectionAssert.AreEqual(new uint[] { ClipboardFormats.CF_UNICODETEXT, ClipboardFormats.CF_TEXT, ClipboardFormats.CF_LOCALE }, ClipboardFormats.PlanCapture([ClipboardFormats.CF_UNICODETEXT, ClipboardFormats.CF_TEXT, ClipboardFormats.CF_LOCALE])!.ToArray());
        CollectionAssert.AreEqual(new uint[] { ClipboardFormats.CF_HDROP }, ClipboardFormats.PlanCapture([ClipboardFormats.CF_HDROP])!.ToArray());
        CollectionAssert.AreEqual(new uint[] { ClipboardFormats.CF_DIB, ClipboardFormats.CF_DIBV5 }, ClipboardFormats.PlanCapture([ClipboardFormats.CF_BITMAP, ClipboardFormats.CF_DIB, ClipboardFormats.CF_DIBV5])!.ToArray());
        Assert.IsNull(ClipboardFormats.PlanCapture([ClipboardFormats.CF_BITMAP]));
        Assert.IsNull(ClipboardFormats.PlanCapture([ClipboardFormats.CF_DIB, ClipboardFormats.CF_PALETTE]));
        Assert.IsNull(ClipboardFormats.PlanCapture([ClipboardFormats.CF_DIB, ClipboardFormats.CF_DSPBITMAP]));
        Assert.IsNotNull(ClipboardFormats.PlanCapture(Array.Empty<uint>()));
    }

    [TestMethod]
    public void TryCaptureSequence_ReadsSequenceBeforeCheckingOwner()
    {
        // Another app emptied the clipboard to copy between our write and the reading of its number, so the number was
        // theirs: taken for ours, it let the restore put the user's old copy over their new one.
        var asked = new List<string>();
        bool captured = ClipboardLoan.TryCaptureSequence(
            () =>
            {
                asked.Add("number");
                return 42;
            },
            () =>
            {
                asked.Add("owner");
                return true;
            },
            out uint expectedSequence);

        Assert.IsTrue(captured);
        Assert.AreEqual(42u, expectedSequence);
        Assert.AreEqual("number owner", string.Join(" ", asked), "The owner is asked after the number, so a copy made before it is caught.");

        Assert.IsFalse(
            ClipboardLoan.TryCaptureSequence(() => 43, () => false, out uint lostSequence),
            "Capture must refuse once someone else owns the clipboard.");
        Assert.AreEqual(0u, lostSequence);
    }

    [TestMethod]
    public void RestoreCore_SupersededBeforeFirstAttempt_NeverOpensClipboard()
    {
        int opens = 0;
        int writes = 0;
        int closes = 0;
        var sleeps = new List<int>();

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => 42,
            open: () =>
            {
                opens++;
                return true;
            },
            write: () =>
            {
                writes++;
                return true;
            },
            close: () => closes++,
            sleep: sleeps.Add,
            attempts: Clipboard.RestoreAttempts,
            retryDelayMs: Clipboard.RestoreRetryDelayMs);

        Assert.AreEqual(ClipboardRestore.Superseded, result);
        Assert.AreEqual(0, opens);
        Assert.AreEqual(0, writes);
        Assert.AreEqual(0, closes);
        Assert.AreEqual(0, sleeps.Count);
    }

    [TestMethod]
    public void RestoreCore_SupersededWhileOpening_ClosesWithoutWriting()
    {
        // The restore checked the clipboard was still ours, then waited to open it while another app held it, often to
        // write a new copy. The sequence is re-checked once the clipboard is open before anything is written.
        uint sequence = 41;
        int writes = 0;
        int closes = 0;

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => sequence,
            open: () =>
            {
                sequence++;
                return true;
            },
            write: () =>
            {
                writes++;
                return true;
            },
            close: () => closes++,
            sleep: _ => { },
            attempts: Clipboard.RestoreAttempts,
            retryDelayMs: Clipboard.RestoreRetryDelayMs);

        Assert.AreEqual(ClipboardRestore.Superseded, result);
        Assert.AreEqual(0, writes, "The new copy stays.");
        Assert.AreEqual(1, closes);
    }

    [TestMethod]
    public void RestoreCore_SupersededBetweenRetries_DoesNotRetryOverNewCopy()
    {
        uint sequence = 41;
        int opens = 0;
        int writes = 0;
        var sleeps = new List<int>();

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => sequence,
            open: () =>
            {
                opens++;
                sequence++;
                return false;
            },
            write: () =>
            {
                writes++;
                return true;
            },
            close: () => Assert.Fail("Close must not run when OpenClipboard failed."),
            sleep: sleeps.Add,
            attempts: Clipboard.RestoreAttempts,
            retryDelayMs: Clipboard.RestoreRetryDelayMs);

        Assert.AreEqual(ClipboardRestore.Superseded, result);
        Assert.AreEqual(1, opens, "Not tried again over the new copy.");
        Assert.AreEqual(0, writes);
        CollectionAssert.AreEqual(SingleRetryDelay, sleeps);
    }

    [TestMethod]
    public void RestoreCore_TransientOpenFailureThenSuccess_RestoresAfterRetry()
    {
        int opens = 0;
        int writes = 0;
        int closes = 0;
        var sleeps = new List<int>();

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => 41,
            open: () => ++opens >= 2,
            write: () =>
            {
                writes++;
                return true;
            },
            close: () => closes++,
            sleep: sleeps.Add,
            attempts: Clipboard.RestoreAttempts,
            retryDelayMs: Clipboard.RestoreRetryDelayMs);

        Assert.AreEqual(ClipboardRestore.Restored, result);
        Assert.AreEqual(2, opens);
        Assert.AreEqual(1, writes);
        Assert.AreEqual(1, closes);
        CollectionAssert.AreEqual(SingleRetryDelay, sleeps);
    }

    [TestMethod]
    public void RestoreCore_WriteFailure_ClosesAndReturnsFailedWithoutRetrying()
    {
        int opens = 0;
        int closes = 0;
        var sleeps = new List<int>();

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => 41,
            open: () =>
            {
                opens++;
                return true;
            },
            write: () => false,
            close: () => closes++,
            sleep: sleeps.Add,
            attempts: Clipboard.RestoreAttempts,
            retryDelayMs: Clipboard.RestoreRetryDelayMs);

        Assert.AreEqual(ClipboardRestore.Failed, result);
        Assert.AreEqual(1, opens);
        Assert.AreEqual(1, closes);
        Assert.AreEqual(0, sleeps.Count);
    }

    [TestMethod]
    public void RestoreCore_NeverOpens_RetriesUpToAttemptsAndPausesOnlyBetweenTries()
    {
        int opens = 0;
        var sleeps = new List<int>();

        ClipboardRestore result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => 41,
            open: () =>
            {
                opens++;
                return false;
            },
            write: () => true,
            close: () => Assert.Fail("Close must not run when OpenClipboard failed."),
            sleep: sleeps.Add,
            attempts: 4,
            retryDelayMs: 25);

        Assert.AreEqual(ClipboardRestore.Failed, result);
        Assert.AreEqual(4, opens);
        Assert.AreEqual(3, sleeps.Count, "No pause after the last try.");
        Assert.IsTrue(sleeps.TrueForAll(ms => ms == 25));

        opens = 0;
        sleeps.Clear();
        result = Clipboard.RestoreCore(
            expectedSequence: 41,
            sequence: () => 41,
            open: () =>
            {
                opens++;
                return false;
            },
            write: () => true,
            close: () => Assert.Fail("Close must not run when OpenClipboard failed."),
            sleep: sleeps.Add,
            attempts: 2,
            retryDelayMs: 0);

        Assert.AreEqual(ClipboardRestore.Failed, result);
        Assert.AreEqual(2, opens);
        Assert.AreEqual(0, sleeps.Count, "No pause asked for, none taken.");
    }

    [TestMethod]
    public void ClipboardPrivacyPublishesDocumentedExclusionFormats()
    {
        Assert.AreEqual(3, ClipboardPrivacy.FormatNames.Count);
        Assert.IsTrue(ClipboardPrivacy.FormatNames.Contains("ExcludeClipboardContentFromMonitorProcessing"));
        Assert.IsTrue(ClipboardPrivacy.FormatNames.Contains("CanIncludeInClipboardHistory"));
        Assert.IsTrue(ClipboardPrivacy.FormatNames.Contains("CanUploadToCloudClipboard"));
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 0 }, ClipboardPrivacy.DenyPayload());
        Assert.AreNotSame(ClipboardPrivacy.DenyPayload(), ClipboardPrivacy.DenyPayload());
    }

    [TestMethod]
    public void RegisteredClipboardFormatsArePreservedWithText()
    {
        const uint protectedMark = 0xC001;
        const uint protectedMark2 = 0xC002;
        Assert.AreEqual(ClipboardFormatHandling.Copy, ClipboardFormats.Classify(protectedMark));
        IReadOnlyList<uint>? plan = ClipboardFormats.PlanCapture([ClipboardFormats.CF_UNICODETEXT, protectedMark, protectedMark2]);
        Assert.IsNotNull(plan);
        Assert.IsTrue(plan.Contains(protectedMark));
        Assert.IsTrue(plan.Contains(protectedMark2));
    }

    [TestMethod]
    public void TheRestoredClipboardIsMarkedSoItIsNotKeptAsANewCopy()
    {
        // Windows takes the restore for a new copy: every pasted expansion added the user's last copy to
        // Clipboard History again and synced it to Cloud Clipboard again.
        var registered = new Dictionary<string, uint>
        {
            [ClipboardPrivacy.ExcludeFromMonitorProcessing] = 0xC0A0,
            [ClipboardPrivacy.CanIncludeInClipboardHistory] = 0xC0A1,
            [ClipboardPrivacy.CanUploadToCloudClipboard] = 0xC0A2,
        };
        var text = new ClipboardEntry(ClipboardFormats.CF_UNICODETEXT, [65, 0, 0, 0]);

        Assert.IsTrue(ClipboardPrivacy.ShouldMarkRestore([text], name => registered[name]));

        // A copy that came with markings of its own goes back with them, whatever they say.
        foreach (uint mark in registered.Values)
        {
            Assert.IsFalse(ClipboardPrivacy.ShouldMarkRestore([text, new ClipboardEntry(mark, [1, 0, 0, 0])], name => registered[name]), $"0x{mark:X}");
        }

        Assert.IsFalse(ClipboardPrivacy.ShouldMarkRestore([], name => registered[name]), "An empty clipboard stays empty.");
    }

    [TestMethod]
    public void TheClipboardIsHandedBackByTheClockNotByCountingShortSleeps()
    {
        // A 5 ms Thread.Sleep lasts a whole timer tick, about 15 ms, so counting polls held the clipboard about
        // three times as long as intended: over a second instead of 350 ms.
        const int timerTick = 15;
        long now = 0;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now));
        Assert.AreEqual(360, now, "Never read: the 350 ms budget, to the next tick.");

        // Opened by the target at the first check and closed by the next.
        now = 0;
        int checks = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => ++checks == 1, Sleep, () => now));
        Assert.AreEqual(170, now, "Read: the 150 ms floor, then the 20 ms grace period.");
    }

    [TestMethod]
    public void TheClipboardWaitsForATargetThatIsntTakingMessages()
    {
        // A target busy for 800 ms still had the Ctrl+V queued when the clipboard went back at 350 ms, so it pasted what
        // the user had copied instead of the snippet.
        const int timerTick = 15;
        long now = 0;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => now >= 800));
        Assert.AreEqual(960, now, "Busy until 810 ms, then the 150 ms floor for its Ctrl+V.");

        // It reads the paste as soon as it answers again, and has it once the clipboard is closed.
        now = 0;
        bool read = false;
        bool ReadOnceAnswering()
        {
            if (read || now < 800)
            {
                return false;
            }

            read = true;
            return true;
        }

        Assert.IsTrue(Injector.WaitForPasteToSettle(ReadOnceAnswering, Sleep, () => now, () => now >= 800));
        Assert.AreEqual(845, now, "Read at 810 ms, closed by 825 ms, then the grace period.");

        // Still busy at the cap: the snippet stays, since its paste may yet come.
        now = 0;
        Assert.IsFalse(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => false));
        Assert.AreEqual(5010, now, "The 5 s cap, to the next tick.");

        // A target that's taking messages but not seen reading gets the clipboard back at the budget, as before.
        now = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => true));
        Assert.AreEqual(360, now);
    }

    [TestMethod]
    public void TheGuardIsKeptOnWhileTheClipboardWaits()
    {
        // Busy for 3 s, between the guard's 2 s and the 5 s cap: with nothing of ours sent meanwhile, the guard let go of
        // the keys it held while the clipboard still had the snippet. It's kept on at every check.
        const int timerTick = 15;
        long now = 0;
        var keptOn = new List<long>();
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, ms => now += Math.Max(ms, timerTick), () => now, () => now >= 3000, () => keptOn.Add(now)));
        Assert.AreEqual(3150, now, "Busy until 3 s, then the 150 ms floor for its Ctrl+V.");
        Assert.AreEqual(0L, keptOn.FirstOrDefault(-1));
        Assert.AreEqual(now, keptOn.LastOrDefault(-1));
        Assert.IsTrue(keptOn.Zip(keptOn.Skip(1)).All(pair => pair.Second - pair.First <= timerTick), "Never longer apart than a check.");
    }

    [TestMethod]
    public void ThePastesCtrlIsHeldUntilTheTargetReadsOrTheClipboardWouldGoBack()
    {
        // Windows 11 Notepad, still busy with the erase, got to the V 70 to 290 ms after it was sent and read Ctrl as it was
        // then. Ctrl stays down until the target is seen reading the clipboard, and no longer than the settle waits for it.
        const int timerTick = 15;
        long now = 0;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.AreEqual(new PasteHold(ReadSeen: false, 360), Injector.HoldForRead(() => false, () => true, Sleep, () => now), "Never seen: the 350 ms budget, to the next tick.");

        now = 0;
        Assert.AreEqual(new PasteHold(ReadSeen: true, 90), Injector.HoldForRead(() => now >= 80, () => true, Sleep, () => now), "Seen at the first check after the read.");

        // A key of the user's could now reach the app with Ctrl down: let go at once.
        now = 0;
        Assert.AreEqual(new PasteHold(ReadSeen: false, 30), Injector.HoldForRead(() => false, () => now < 30, Sleep, () => now));
    }

    [TestMethod]
    public void TheSettleCarriesOnFromThePastesCtrlHold()
    {
        // Timed from the V, as the hold was. Held to the budget unseen, the clipboard goes back at once rather than after
        // another 350 ms, so the hold adds nothing to the borrow.
        const int timerTick = 15;
        long now = 360;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => true));
        Assert.AreEqual(360, now);

        // A read seen during the hold counts: the floor, counted from the V, then the grace period.
        now = 90;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, readSeen: true));
        Assert.AreEqual(170, now);
    }

    [TestMethod]
    public void ASnapshotThatCantBeTakenZeroesWhatItCopied()
    {
        // Text, then a format that renders nothing: the text was copied, then dropped as it was, the user's clipboard
        // left in memory.
        byte[] text = [104, 0, 105, 0, 0, 0];
        uint[] plan = [ClipboardFormats.CF_UNICODETEXT, 0xC123];
        Assert.IsNull(Clipboard.Capture(plan, (format, _) => format == ClipboardFormats.CF_UNICODETEXT ? text : null));
        Assert.IsTrue(text.All(b => b == 0));

        // No more than 32 MB in all: each format is told how much may still be copied.
        var budgets = new List<long>();
        uint[] two = [ClipboardFormats.CF_UNICODETEXT, ClipboardFormats.CF_LOCALE];
        using (ClipboardSnapshot? taken = Clipboard.Capture(
            two,
            (_, budget) =>
            {
                budgets.Add(budget);
                return new byte[1024];
            }))
        {
            Assert.AreEqual(2, taken?.Entries.Count);
        }

        Assert.AreEqual(32L * 1024 * 1024, budgets[0]);
        Assert.AreEqual((32L * 1024 * 1024) - 1024, budgets[1]);
    }

    [TestMethod]
    public void ClipboardTextIsReadNoFurtherThanItsBlock()
    {
        // An app can leave out the terminator: reading to a null past the block took whatever lay beyond it.
        Assert.AreEqual("abc", Read("abc", bytes: 6));
        Assert.AreEqual("ab", Read("abc", bytes: 5), "Half a character isn't read.");
        Assert.AreEqual("ab", Read("ab\0cd", bytes: 10), "It stops at the first null.");
        Assert.AreEqual(string.Empty, Read("abc", bytes: 0));
        Assert.AreEqual(string.Empty, ClipboardFormats.ReadUnicodeText(IntPtr.Zero, 10));

        static string Read(string block, nuint bytes)
        {
            char[] memory = block.ToCharArray();
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(memory, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                return ClipboardFormats.ReadUnicodeText(pinned.AddrOfPinnedObject(), bytes);
            }
            finally
            {
                pinned.Free();
            }
        }
    }

    [TestMethod]
    [DataRow("echo one\necho two", "echo one\r\necho two")]
    [DataRow("\nfirst\n\nlast\n", "\r\nfirst\r\n\r\nlast\r\n")]
    [DataRow("already\r\nwindows\r\n", "already\r\nwindows\r\n")]
    [DataRow("mixed\r\nand\nlone", "mixed\r\nand\r\nlone")]
    [DataRow("a lone\rCR stays", "a lone\rCR stays")]
    [DataRow("CR then\r\rLF\n", "CR then\r\rLF\r\n")]
    [DataRow("", "")]
    public void ClipboardTextHasCrLfLineBreaks(string text, string expected)
    {
        // The console runs two lines pasted with a lone LF between them as one. A lone CR is a control character: kept.
        Assert.AreEqual(expected, ClipboardFormats.WithClipboardLineBreaks(text));
    }

    [TestMethod]
    public void ClipboardTextWithoutLoneLineFeedsIsTheSameString()
    {
        const string text = "one line\r\nand a tab\t";
        Assert.AreSame(text, ClipboardFormats.WithClipboardLineBreaks(text));
    }
}
