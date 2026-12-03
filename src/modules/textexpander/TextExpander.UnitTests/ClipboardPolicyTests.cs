// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class ClipboardPolicyTests
{
    private static readonly uint[] UnicodeTextOnly = [ClipboardFormats.CF_UNICODETEXT];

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

        // OLE bookkeeping formats (DataObject and Ole Private Data) are skipped when restorable data is present,
        // and refuse capture when they are the only formats on a non-empty clipboard.
        const uint dataObject = 0xC100;
        const uint olePrivateData = 0xC101;
        static uint OleFormat(string name) => name switch
        {
            "DataObject" => dataObject,
            "Ole Private Data" => olePrivateData,
            _ => 0,
        };
        CollectionAssert.AreEqual(
            UnicodeTextOnly,
            ClipboardFormats.PlanCapture([dataObject, ClipboardFormats.CF_UNICODETEXT, olePrivateData], OleFormat)!.ToArray());
        Assert.IsNull(ClipboardFormats.PlanCapture([dataObject, olePrivateData], OleFormat));
        Assert.AreEqual(0, ClipboardFormats.PlanCapture(Array.Empty<uint>(), OleFormat)!.Count);
    }

    [TestMethod]
    public void ClipboardLoanRefusesToOverwriteNewerClipboardContent()
    {
        var loan = new ClipboardLoan(sequenceAfterWrite: 41);
        Assert.IsTrue(loan.MayRestore(41));
        Assert.IsFalse(loan.MayRestore(42));
        loan.Rearm(43);
        Assert.IsTrue(loan.MayRestore(43));
    }

    [TestMethod]
    public void ClipboardLoanRearmKeepsRetriesFromLookingForeign()
    {
        var loan = new ClipboardLoan(sequenceAfterWrite: 41);
        Assert.IsFalse(loan.MayRestore(40));
        loan.Rearm(43);
        Assert.IsTrue(loan.MayRestore(43));
        Assert.IsFalse(loan.MayRestore(44));
    }

    [TestMethod]
    public void TheLoanIsTakenOnlyWhileTheClipboardIsStillOurs()
    {
        // Another app emptied the clipboard to copy between our write and the reading of its number, so the number was
        // theirs: taken for ours, it let the restore put the user's old copy over their new one.
        var asked = new List<string>();
        var loan = ClipboardLoan.TakeAfterWrite(
            () =>
            {
                asked.Add("number");
                return 42;
            },
            () =>
            {
                asked.Add("owner");
                return true;
            });
        Assert.IsNotNull(loan);
        Assert.IsTrue(loan.MayRestore(42));
        Assert.AreEqual("number owner", string.Join(" ", asked), "The owner is asked after the number, so a copy made before it is caught.");

        Assert.IsNull(ClipboardLoan.TakeAfterWrite(() => 43, () => false), "No loan once someone else owns the clipboard.");
    }

    [TestMethod]
    public void ACopyMadeWhileTheRestoreWaitsToOpenTheClipboardIsKept()
    {
        // The restore checked the clipboard was still ours, then waited to open it while another app held it, often to
        // write a new copy, then emptied the clipboard and put the old copy back over the new one. The check is asked
        // again once the clipboard is open.
        uint sequence = 41;
        int emptied = 0;
        ClipboardRestore CopiedDuringTheOpen(Func<uint, bool> stillOurs)
        {
            sequence++;
            if (!stillOurs(sequence))
            {
                return ClipboardRestore.Superseded;
            }

            emptied++;
            return ClipboardRestore.Restored;
        }

        Assert.AreEqual(ClipboardRestore.Superseded, Injector.HandBack(CopiedDuringTheOpen, new ClipboardLoan(41), () => sequence, () => true, _ => { }));
        Assert.AreEqual(0, emptied, "The new copy stays.");

        // Copied before the first attempt: nothing is opened at all.
        int attempts = 0;
        ClipboardRestore Counted(Func<uint, bool> stillOurs)
        {
            attempts++;
            return ClipboardRestore.Restored;
        }

        Assert.AreEqual(ClipboardRestore.Superseded, Injector.HandBack(Counted, new ClipboardLoan(41), () => 42, () => true, _ => { }));
        Assert.AreEqual(0, attempts);
    }

    [TestMethod]
    public void AnAttemptThatCouldntOpenTheClipboardDoesntAdoptACopyMadeMeanwhile()
    {
        // A failed attempt re-armed the loan with whatever the clipboard held next, so a copy made while the clipboard
        // couldn't be opened looked like ours, and the retry put the old copy back over it.
        uint sequence = 41;
        int calls = 0;
        ClipboardRestore HeldByAnAppThatCopied(Func<uint, bool> stillOurs)
        {
            if (++calls == 1)
            {
                sequence++;
                return ClipboardRestore.Untouched;
            }

            return stillOurs(sequence) ? ClipboardRestore.Restored : ClipboardRestore.Superseded;
        }

        Assert.AreEqual(ClipboardRestore.Superseded, Injector.HandBack(HeldByAnAppThatCopied, new ClipboardLoan(41), () => sequence, () => true, _ => { }));
        Assert.AreEqual(1, calls, "Not tried again over the new copy.");

        // Our own change still doesn't look like someone else's: an attempt that emptied the clipboard is retried.
        sequence = 41;
        calls = 0;
        ClipboardRestore PartlyThenWhole(Func<uint, bool> stillOurs)
        {
            if (!stillOurs(sequence))
            {
                return ClipboardRestore.Superseded;
            }

            if (++calls == 1)
            {
                sequence += 2;
                return ClipboardRestore.Incomplete;
            }

            return ClipboardRestore.Restored;
        }

        var sleeps = new List<int>();
        Assert.AreEqual(ClipboardRestore.Restored, Injector.HandBack(PartlyThenWhole, new ClipboardLoan(41), () => sequence, () => true, sleeps.Add));
        Assert.AreEqual(2, calls);
        CollectionAssert.AreEqual(new[] { Injector.RestoreRetryDelayMs }, sleeps);

        // But a copy made once that attempt closed the clipboard isn't taken for ours: the clipboard isn't ours any more.
        sequence = 41;
        calls = 0;
        Assert.AreEqual(ClipboardRestore.Superseded, Injector.HandBack(PartlyThenWhole, new ClipboardLoan(41), () => sequence, () => false, _ => { }));
        Assert.AreEqual(1, calls, "Not tried again over the new copy.");

        // Never able to open it: every attempt, then the failure, which the caller reports as a loss.
        calls = 0;
        ClipboardRestore NeverOpens(Func<uint, bool> stillOurs)
        {
            calls++;
            return ClipboardRestore.Untouched;
        }

        Assert.AreEqual(ClipboardRestore.Untouched, Injector.HandBack(NeverOpens, new ClipboardLoan(41), () => 41, () => true, _ => { }));
        Assert.AreEqual(Injector.RestoreAttempts, calls);
    }

    [TestMethod]
    public void TheSharedHandBackTriesAsOftenAsItsCallerSaysAndPausesOnlyBetweenTries()
    {
        // Core's clipboard hand-back loop tries as often as its caller says and pauses only between tries.
        int calls = 0;
        ClipboardRestore NeverOpens(Func<uint, bool> stillOurs)
        {
            calls++;
            return ClipboardRestore.Untouched;
        }

        var sleeps = new List<int>();
        Assert.AreEqual(ClipboardRestore.Untouched, ClipboardHandBack.Run(NeverOpens, new ClipboardLoan(41), () => 41, () => true, sleeps.Add, attempts: 4, retryDelayMs: 25));
        Assert.AreEqual(4, calls);
        Assert.AreEqual(3, sleeps.Count, "No pause after the last try.");
        Assert.IsTrue(sleeps.TrueForAll(ms => ms == 25));

        calls = 0;
        sleeps.Clear();
        Assert.AreEqual(ClipboardRestore.Untouched, ClipboardHandBack.Run(NeverOpens, new ClipboardLoan(41), () => 41, () => true, sleeps.Add, attempts: 2, retryDelayMs: 0));
        Assert.AreEqual(2, calls);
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

        // ExcludeClipboardContentFromMonitorProcessing is presence-only (any payload denies).
        Assert.IsFalse(ClipboardPrivacy.ShouldMarkRestore(
            [text, new ClipboardEntry(registered[ClipboardPrivacy.ExcludeFromMonitorProcessing], [1, 0, 0, 0])],
            name => registered[name]));

        // CanIncludeInClipboardHistory and CanUploadToCloudClipboard deny only on DWORD 0.
        foreach (string dwordFormat in new[] { ClipboardPrivacy.CanIncludeInClipboardHistory, ClipboardPrivacy.CanUploadToCloudClipboard })
        {
            uint mark = registered[dwordFormat];
            Assert.IsFalse(ClipboardPrivacy.ShouldMarkRestore([text, new ClipboardEntry(mark, [0, 0, 0, 0])], name => registered[name]), $"{dwordFormat} DWORD 0 already denies.");
            Assert.IsTrue(ClipboardPrivacy.ShouldMarkRestore([text, new ClipboardEntry(mark, [1, 0, 0, 0])], name => registered[name]), $"{dwordFormat} DWORD 1 allows history/cloud, so restore must still mark deny.");
            Assert.IsTrue(ClipboardPrivacy.ShouldMarkRestore([text, new ClipboardEntry(mark, [0, 0])], name => registered[name]), $"{dwordFormat} short payload is not a valid DWORD 0.");
        }

        // Format registration returning 0 is never treated as matching format 0.
        Assert.IsTrue(ClipboardPrivacy.ShouldMarkRestore([text, new ClipboardEntry(0, [0, 0, 0, 0])], static _ => 0));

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

        // Windows 11 Notepad timing profile (350 ms settle, 150 ms floor).
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(360, now, "Never read: the 350 ms Notepad budget, to the next tick.");

        now = 0;
        int checks = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => ++checks == 1, Sleep, () => now, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(170, now, "Read: the 150 ms Notepad floor, then the 20 ms grace period.");

        // Default Standard timing profile (150 ms settle, 50 ms floor).
        now = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now));
        Assert.AreEqual(150, now, "Never read: the 150 ms Standard budget.");

        now = 0;
        checks = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => ++checks == 1, Sleep, () => now));
        Assert.AreEqual(80, now, "Read: the 50 ms Standard floor (60 ms to next tick), then the 20 ms grace period.");
    }

    [TestMethod]
    public void TheClipboardWaitsForATargetThatIsntTakingMessages()
    {
        // A target busy for 800 ms still had the Ctrl+V queued when the clipboard went back at 350 ms, so it pasted what
        // the user had copied instead of the snippet.
        const int timerTick = 15;
        long now = 0;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => now >= 800, timing: TargetTimingProfile.Windows11Notepad));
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

        Assert.IsTrue(Injector.WaitForPasteToSettle(ReadOnceAnswering, Sleep, () => now, () => now >= 800, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(845, now, "Read at 810 ms, closed by 825 ms, then the grace period.");

        // Still busy at the cap: the snippet stays, since its paste may yet come.
        now = 0;
        Assert.IsFalse(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => false, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(5010, now, "The 5 s cap, to the next tick.");

        // Cancelled during settle: never restores prematurely while target has not yet settled.
        now = 0;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.IsFalse(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => false, timing: TargetTimingProfile.Standard, cancellationToken: cts.Token));

        // A target that's taking messages but not seen reading gets the clipboard back at the budget, as before.
        now = 0;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => true, timing: TargetTimingProfile.Windows11Notepad));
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
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, ms => now += Math.Max(ms, timerTick), () => now, () => now >= 3000, () => keptOn.Add(now), timing: TargetTimingProfile.Windows11Notepad));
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

        Assert.AreEqual(
            new PasteHold(ReadSeen: false, 360),
            Injector.HoldForRead(() => false, () => true, Sleep, () => now, TargetTimingProfile.Windows11Notepad.PasteSettleMs),
            "Never seen: the 350 ms Notepad budget, to the next tick.");

        now = 0;
        Assert.AreEqual(
            new PasteHold(ReadSeen: false, 150),
            Injector.HoldForRead(() => false, () => true, Sleep, () => now),
            "Never seen: the 150 ms Standard budget.");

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
        // another budget wait, so the hold adds nothing to the borrow.
        const int timerTick = 15;
        long now = 360;
        void Sleep(int ms) => now += Math.Max(ms, timerTick);

        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => true, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(360, now);

        // A read seen during the hold counts: the floor, counted from the V, then the grace period.
        now = 90;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, readSeen: true, timing: TargetTimingProfile.Windows11Notepad));
        Assert.AreEqual(170, now);

        // Standard profile carries on from its 150 ms budget / 50 ms floor too.
        now = 150;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, () => true));
        Assert.AreEqual(150, now);

        now = 30;
        Assert.IsTrue(Injector.WaitForPasteToSettle(() => false, Sleep, () => now, readSeen: true));
        Assert.AreEqual(80, now);
    }

    [TestMethod]
    public void ASnapshotThatCantBeTakenZeroesWhatItCopied()
    {
        // Text, then a format that renders nothing: the text was copied, then dropped as it was, the user's clipboard
        // left in memory.
        byte[] text = [104, 0, 105, 0, 0, 0];
        uint[] plan = [ClipboardFormats.CF_UNICODETEXT, 0xC123];
        Assert.IsNull(Clipboard.Capture(plan, (format, _) => format == ClipboardFormats.CF_UNICODETEXT ? text : null, () => 0));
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
            },
            () => 0))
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
