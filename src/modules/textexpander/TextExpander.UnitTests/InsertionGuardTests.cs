// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class InsertionGuardTests
{
    private static readonly IntPtr Target = new(10);

    [TestMethod]
    public void MarkersAreAlwaysSwallowedAndOnlyTheInsertionsOwnCount()
    {
        using var guard = Guard(() => 1, []);

        // With no insertion being sent, a marker can only be a late one.
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(7)));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: false)));

        // The 0xFF key-up the runner sends so Start doesn't open isn't ours.
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserVk(InsertionGuard.MarkerVk, up: true) with { DwExtraInfo = HostInputTags.CentralizedHookDontTrigger }));

        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(0)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker((byte)(id + 1))));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: false)), "Neither is this insertion's.");
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('b', up: false)));
        Assert.IsTrue(guard.AwaitStart());
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('c', up: false)), "Over once what it held is back.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FromTheStartMarkerOtherKeysWaitAndGoBackAfterTheInsertion(bool keyFirst)
    {
        // Whether or not the insertion goes ahead (a key reached the app first), keys typed from the start marker on
        // go back after the end marker, in order.
        long generation = 5;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => generation, sent);
        byte id = guard.Begin(generation, Target);
        if (keyFirst)
        {
            generation++;
        }

        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.AreEqual(!keyFirst, guard.AwaitStart());
        Assert.IsFalse(guard.Swallows(OurKey(Native.VK_BACK, up: false)), "The insertion's own keys go through.");
        Assert.IsTrue("ab".All(ch => guard.Swallows(FakeTextBox.UserKey(ch, up: false)) && guard.Swallows(FakeTextBox.UserKey(ch, up: true))));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.AreEqual(0, sent.Count, "The hook only holds them: the worker sends them back.");
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual("a b Mark", FakeTextBox.Describe(sent.Single()), "They come through, and the marker after them ends the guard.");
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('c', up: false)));
    }

    [TestMethod]
    public void HeldKeysOnlyGoBackToTheirOwnWindow()
    {
        var sent = new List<Native.INPUT[]>();
        bool inFront = true;
        using var guard = Guard(() => 1, sent, _ => inFront);

        // Another window comes to the front: what's held is dropped, and the insertion stays cancelled.
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        guard.ForegroundChanged(Target);
        Assert.IsFalse(guard.Cancelled, "Its own window coming back changes nothing.");
        guard.ForegroundChanged(new IntPtr(11));
        Assert.IsTrue(guard.Cancelled);
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));

        // Not in front at the end marker: dropped too.
        id = guard.Begin(1, Target);
        Assert.IsFalse(guard.Cancelled);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('b', up: false)));
        inFront = false;
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('b', up: true)));
        Assert.AreEqual(0, sent.Count);
    }

    [TestMethod]
    public void InputALowerIntegrityAppInjectedIsNeverHeld()
    {
        // Sent back, it would carry our integrity level.
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 1, sent);
        Native.KBDLLHOOKSTRUCT lowIlKey = FakeTextBox.UserKey('a', up: false) with { Flags = Native.LLKHF_LOWER_IL_INJECTED | 0x10 };
        Assert.IsFalse(guard.HoldAfterMatch(Target, 1, lowIlKey), "A lower-IL injected key must never start a post-match hold.");
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsFalse(guard.Swallows(lowIlKey));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual(0, sent.Count);
    }

    [TestMethod]
    public void TheGuardEndsByItselfWhenTheInsertionStalls()
    {
        long now = 0;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 1, sent);
        guard.Clock = () => now;
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: false)));

        // Each event of ours starts the wait again.
        now = InsertionGuard.TimeoutMs - 1;
        Assert.IsFalse(guard.Swallows(OurKey(Native.VK_BACK, up: false)));
        now = InsertionGuard.TimeoutMs;
        guard.Expire();
        Assert.AreEqual(0, sent.Count);

        now = (2 * InsertionGuard.TimeoutMs) - 1;
        guard.Expire();
        Native.INPUT[] replayed = sent.Single();
        Assert.AreEqual("x Mark", FakeTextBox.Describe(replayed), "Sent back with trailing expiry marker, and let go of.");
        Assert.IsTrue(InputTagProtocol.IsExpiryMarkerTag(replayed[^1].U.Ki.DwExtraInfo, KeyboardHook.InjectionSignature));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('y', up: false)), "The user's keys pass again.");

        // The worker carries on: its end marker is swallowed, and it doesn't wait.
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual(1, sent.Count);
    }

    [TestMethod]
    public void ExpiryReplayWakesPromptlyOnTrailingExpiryMarkerWhenEarlierHookConsumesUserKey()
    {
        long now = 0;
        using var queued = new ManualResetEventSlim();
        Native.INPUT[]? batch = null;
        using var guard = new InsertionGuard(() => 1, _ => true)
        {
            Clock = () => now,
            MarkerWaitMs = 5_000,
            Resend = inputs =>
            {
                batch = [.. inputs];
                queued.Set();
                return (uint)inputs.Length;
            },
        };

        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: false)));
        now = InsertionGuard.TimeoutMs;

        Task expireTask = Task.Run(guard.Expire);
        Assert.IsTrue(queued.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsNotNull(batch);
        Assert.IsTrue(InputTagProtocol.IsExpiryMarkerTag(batch[^1].U.Ki.DwExtraInfo, KeyboardHook.InjectionSignature));
        Assert.IsFalse(expireTask.Wait(50), "Expire waits for the trailing expiry marker.");

        // Simulate an upstream hook swallowing the user key while only the trailing ExpiryMarker reaches our hook.
        Assert.IsTrue(guard.Swallows(FakeTextBox.ToHookEvent(batch[^1])));
        Assert.IsTrue(expireTask.Wait(TimeSpan.FromSeconds(5)), "The trailing ExpiryMarker must wake Expire immediately.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExpiryReplaysHeldKeysBeforeFreshKeys(bool sinceMatch)
    {
        long now = 0;
        int testThread = Environment.CurrentManagedThreadId;
        var delivered = new List<char>();
        using var guard = new InsertionGuard(() => 1, _ => true);
        guard.Clock = () => Environment.CurrentManagedThreadId == testThread ? now : 0;
        guard.Resend = inputs =>
        {
            foreach (Native.INPUT input in inputs)
            {
                Take(FakeTextBox.ToHookEvent(input));
            }

            return (uint)inputs.Length;
        };

        bool typedOn = false;
        guard.TargetInFront = _ =>
        {
            if (!typedOn)
            {
                // In the gap between timeout detaching its keys and their first dispatch.
                typedOn = true;
                Take(FakeTextBox.UserKey('b', up: false));
                Take(FakeTextBox.UserKey('b', up: true));
                Assert.AreEqual(0, delivered.Count);
            }

            return true;
        };

        if (sinceMatch)
        {
            Assert.IsTrue(guard.HoldAfterMatch(Target, 1, FakeTextBox.UserKey('x', up: false)));
            Take(FakeTextBox.UserKey('x', up: true));
        }
        else
        {
            byte marker = guard.Begin(1, Target);
            Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(marker)));
            Assert.IsTrue(guard.AwaitStart());
        }

        Take(FakeTextBox.UserKey('a', up: false));
        Take(FakeTextBox.UserKey('a', up: true));
        now = InsertionGuard.TimeoutMs;
        guard.Expire();

        Assert.IsTrue(typedOn);
        Take(FakeTextBox.UserKey('c', up: false));
        Assert.AreEqual(sinceMatch ? "xabc" : "abc", new string(delivered.ToArray()));

        void Take(Native.KBDLLHOOKSTRUCT key)
        {
            if (!guard.Swallows(key) && (key.Flags & Native.LLKHF_UP) == 0)
            {
                delivered.Add((char)key.ScanCode);
            }
        }
    }

    [TestMethod]
    public void TooManyHeldKeysEndTheGuard()
    {
        // The timer ends it at once and sends them back: the hook never sends.
        var sent = new TaskCompletionSource<int>();
        using var guard = new InsertionGuard(() => 1, _ => true);
        guard.Resend = inputs =>
        {
            foreach (Native.INPUT input in inputs)
            {
                _ = guard.Swallows(FakeTextBox.ToHookEvent(input));
            }

            sent.TrySetResult(inputs.Length);
            return (uint)inputs.Length;
        };
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        for (int i = 0; i < InsertionGuard.MaxHeld; i++)
        {
            Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: (i & 1) != 0)));
        }

        Assert.IsTrue(sent.Task.Wait(10_000));
        Assert.AreEqual(InsertionGuard.MaxHeld + 1, sent.Task.Result);
    }

    [TestMethod]
    public void HeldKeysGoBackAsTheyCameButForTheInjectedFlag()
    {
        // A key Keyboard Manager remapped (0x11) keeps its tag, so it isn't remapped a second time, and so does the
        // runner's replay (0x110). The user's own typing stays untagged. The injected flag is SendInput's to set.
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 1, sent);
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        var home = new Native.KBDLLHOOKSTRUCT { VkCode = 0x24, ScanCode = 0x47, Flags = Native.LLKHF_EXTENDED | 0x10, DwExtraInfo = 0x11 };
        Native.KBDLLHOOKSTRUCT[] keys =
        [
            home,
            home with { Flags = home.Flags | Native.LLKHF_UP },
            new() { VkCode = 0x41, ScanCode = 0x1E, Flags = 0x10, DwExtraInfo = HostInputTags.CentralizedHookDontTrigger },
            new() { VkCode = 0x41, ScanCode = 0x1E, Flags = 0x10 | Native.LLKHF_UP, DwExtraInfo = HostInputTags.CentralizedHookDontTrigger },
            FakeTextBox.UserKey('é', up: false),
            FakeTextBox.UserKey('é', up: true),
        ];
        Assert.IsTrue(keys.All(guard.Swallows));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);

        Native.KEYBDINPUT[] resend = [.. sent.Single().SkipLast(1).Select(input => input.U.Ki)];
        Assert.AreEqual(6, resend.Length);
        Assert.AreEqual((ushort)0x24, resend[0].WVk);
        Assert.AreEqual((ushort)0x47, resend[0].WScan);
        Assert.AreEqual(Native.KEYEVENTF_EXTENDEDKEY, resend[0].DwFlags);
        Assert.AreEqual(Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP, resend[1].DwFlags);
        Assert.AreEqual(new IntPtr(0x11), resend[1].DwExtraInfo);
        Assert.AreEqual(0u, resend[2].DwFlags);
        Assert.AreEqual(new IntPtr(HostInputTags.CentralizedHookDontTrigger), resend[3].DwExtraInfo);
        Assert.AreEqual((ushort)0, resend[4].WVk);
        Assert.AreEqual((ushort)'é', resend[4].WScan);
        Assert.AreEqual(Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP, resend[5].DwFlags);
        Assert.AreEqual(IntPtr.Zero, resend[5].DwExtraInfo);
    }

    [TestMethod]
    public void WithoutItsMarkersAKeyStillDownGetsAKeyUpAndAModifierStillDownIsDropped()
    {
        Native.INPUT[] resend = InsertionGuard.ToResend(
        [
            FakeTextBox.UserVk(Native.VK_LSHIFT, up: false), // Shift+A, both let go of in time: a capital A
            FakeTextBox.UserVk(0x41, up: false),
            FakeTextBox.UserVk(0x41, up: true),
            FakeTextBox.UserVk(Native.VK_LSHIFT, up: true),
            FakeTextBox.UserVk(0x42, up: true),              // B's key-up: it went down before the insertion
            FakeTextBox.UserVk(0x43, up: false),             // C, held down and repeating
            FakeTextBox.UserVk(0x43, up: false),
            FakeTextBox.UserVk(Native.VK_RSHIFT, up: false), // Shift, still down when the guard ended
        ]);

        // C is let go of after. The Shift still down is dropped: if its real key-up has gone by, it would stay down.
        Assert.AreEqual("LShift-down A LShift-up B-up C-down C", FakeTextBox.Describe(resend));
    }

    [TestMethod]
    public void ToResendDropsShortcutsUnderUnclosedNonShiftModifiersAndMapsGenericModifiers()
    {
        // Unclosed Ctrl/Alt/Win must also drop following non-modifier keys so shortcuts never replay as literal text.
        Native.INPUT[] unclosedCtrlV = InsertionGuard.ToResend(
        [
            FakeTextBox.UserVk(0x41, up: false),
            FakeTextBox.UserVk(0x41, up: true),
            FakeTextBox.UserVk(Native.VK_LCONTROL, up: false),
            FakeTextBox.UserVk(Native.VK_V, up: false),
            FakeTextBox.UserVk(Native.VK_V, up: true),
        ]);
        Assert.AreEqual("A", FakeTextBox.Describe(unclosedCtrlV), "Ctrl+V under unclosed Ctrl must not replay as literal V.");

        Native.INPUT[] unclosedAltAndWin = InsertionGuard.ToResend(
        [
            FakeTextBox.UserVk(Native.VK_LMENU, up: false),
            FakeTextBox.UserVk(0x46, up: false),
            FakeTextBox.UserVk(0x46, up: true),
            FakeTextBox.UserVk(Native.VK_LWIN, up: false),
            FakeTextBox.UserVk(0x52, up: false),
            FakeTextBox.UserVk(0x52, up: true),
        ]);
        Assert.AreEqual(string.Empty, FakeTextBox.Describe(unclosedAltAndWin));

        // A closed Ctrl+V stays intact.
        Native.INPUT[] closedCtrlV = InsertionGuard.ToResend(
        [
            FakeTextBox.UserVk(Native.VK_LCONTROL, up: false),
            FakeTextBox.UserVk(Native.VK_V, up: false),
            FakeTextBox.UserVk(Native.VK_V, up: true),
            FakeTextBox.UserVk(Native.VK_LCONTROL, up: true),
        ]);
        Assert.AreEqual("LCtrl-down V LCtrl-up", FakeTextBox.Describe(closedCtrlV));

        // Unclosed Shift is dropped, but text typed under it is still kept (Shift is not a shortcut modifier).
        Native.INPUT[] unclosedShiftA = InsertionGuard.ToResend(
        [
            FakeTextBox.UserVk(Native.VK_LSHIFT, up: false),
            FakeTextBox.UserVk(0x41, up: false),
            FakeTextBox.UserVk(0x41, up: true),
        ]);
        Assert.AreEqual("A", FakeTextBox.Describe(unclosedShiftA));

        // Generic VK_CONTROL with LLKHF_EXTENDED maps to VK_RCONTROL and pairs with VK_RCONTROL up.
        Native.INPUT[] genericRightCtrl = InsertionGuard.ToResend(
        [
            new Native.KBDLLHOOKSTRUCT { VkCode = Native.VK_CONTROL, Flags = Native.LLKHF_EXTENDED },
            FakeTextBox.UserVk(Native.VK_V, up: false),
            FakeTextBox.UserVk(Native.VK_V, up: true),
            new Native.KBDLLHOOKSTRUCT { VkCode = Native.VK_RCONTROL, Flags = Native.LLKHF_EXTENDED | Native.LLKHF_UP },
        ]);
        Assert.AreEqual(4, genericRightCtrl.Length, "Generic VK_CONTROL paired with VK_RCONTROL up is preserved.");
    }

    [TestMethod]
    public void AnAcceptedPromptAnswerHoldsKeysForTheInsertion()
    {
        // Typed at once after Enter, the first letter was lost, and the expansion with it. Held from the answer on,
        // it goes in after the expansion; the prompt going and its window coming back change nothing.
        var sent = new List<Native.INPUT[]>();
        bool inFront = true;
        using var guard = Guard(() => 3, sent, _ => inFront);
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('o', up: false)));
        guard.ForegroundChanged(new IntPtr(11));
        guard.ForegroundChanged(Target);

        byte id = guard.Begin(3, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.AwaitStart(), "Nothing reached the app.");
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual("o-down Mark", FakeTextBox.Describe(sent.Single()));

        // If the window doesn't come back, the work ends without inserting, and what's held is dropped.
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('p', up: false)));
        inFront = false;
        guard.Abandon();
        Assert.AreEqual(1, sent.Count);

        // Ended before the start marker came, as when the hold runs out, or no marker while keys are held: what was held
        // goes back where the erase would take it, so the insertion doesn't go ahead.
        inFront = true;
        guard.MarkerWaitMs = 0;
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('q', up: false)));
        guard.Begin(3, Target);
        guard.Abandon();
        Assert.IsFalse(guard.AwaitStart());
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('r', up: false)));
        guard.Begin(3, Target);
        Assert.IsFalse(guard.AwaitStart());
        Assert.AreEqual("q | r", string.Join(" | ", sent.Skip(1).Select(FakeTextBox.Describe)));
    }

    [TestMethod]
    public void ReleaseHoldBeforeAWindowReturnsHeldKeysAndReportsTypedInput()
    {
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 3, sent);

        // Only a modifier or key-up held during clipboard resolution: released cleanly and choice window may open.
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        Assert.IsTrue(guard.ReleaseHoldBeforeAWindow());
        Assert.AreEqual("LShift-down x-up", FakeTextBox.Describe(sent.Single()));
        Assert.IsFalse(guard.Holding);

        // Non-modifier key-down typed during resolution: returned to target and returns false so choice cancels.
        guard.Hold(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Assert.IsFalse(guard.ReleaseHoldBeforeAWindow());
        Assert.AreEqual("a-down", FakeTextBox.Describe(sent[1]));
        Assert.IsFalse(guard.Holding);
    }

    [TestMethod]
    public void DisposingTheGuardLetsTheWorkerGo()
    {
        using var guard = Guard(() => 1, []);
        guard.MarkerWaitMs = 60_000;
        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Task worker = Task.Run(() => guard.AwaitEnd(markerSent: true, []));
        guard.Dispose();
        Assert.IsTrue(worker.Wait(10_000));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('b', up: false)));
    }

    [TestMethod]
    public void OurTagIsKeyboardManagersBitAndClearOfTheOtherTags()
    {
        IntPtr signature = KeyboardHook.InjectionSignature;
        ulong raw = unchecked((ulong)signature.ToInt64());
        Assert.IsTrue(InputTagProtocol.IsPowerToysTag(signature));
        Assert.AreEqual(InputTagProtocol.Magic, raw & InputTagProtocol.MagicMask);
        Assert.AreEqual(
            InputTagProtocol.SkipKbmSingleKey | InputTagProtocol.SkipKbmShortcut | InputTagProtocol.SkipCentralizedHook,
            raw & 0xFFFUL);
        Assert.AreEqual(HostInputTags.KeyboardManagerInjected, signature.ToInt64() & HostInputTags.KeyboardManagerInjected);
        Assert.AreEqual(HostInputKind.Ignored, HostInputTags.Classify(signature, signature));
    }

    [TestMethod]
    public void ADiscardSendsOnlyItsMarkersAndDoesntBorrowTheClipboard()
    {
        // The user pressed Ctrl+V before the start marker reached the hook: their paste went in and the expansion stayed
        // out. With the clipboard borrowed first, it pasted the snippet, or nothing. The space that completed the trigger
        // isn't typed back.
        using var box = new FakeTextBox(";email") { Clipboard = "the user's" };
        box.BeforeCall = calls =>
        {
            if (calls == 0)
            {
                box.UserPresses((Native.VK_LCONTROL, false), (Native.VK_V, false), (Native.VK_V, true), (Native.VK_LCONTROL, true));
            }
        };

        Assert.IsFalse(Run(box, 6, "alex@contoso.com ", backend: InjectionBackend.Clipboard));
        Assert.AreEqual(";emailthe user's|", box.ToString());
        Assert.AreEqual("the user's", box.Clipboard);
        Assert.AreEqual("Mark | Mark", Calls(box));
    }

    [TestMethod]
    public void HeldKeysGoBackAfterTheUndoRecordAndTheUsersClipboard()
    {
        // A Ctrl+V right after a pasted expansion pasted the snippet again, and a Ctrl+Z ran the app's own undo: the
        // guard let them go before the clipboard went back and the verified undo record was kept.
        using var box = new FakeTextBox(";email") { Clipboard = "the user's" };
        box.BeforeCall = calls =>
        {
            if (calls == 1)
            {
                box.UserPresses((Native.VK_LCONTROL, false), (Native.VK_V, false), (Native.VK_V, true), (Native.VK_LCONTROL, true));
            }
        };

        Assert.IsTrue(Run(box, 6, "alex@contoso.com ", backend: InjectionBackend.Clipboard));
        Assert.AreEqual("Mark | BS BS BS BS BS BS | Ctrl-down | V | Ctrl-up | Mark | LCtrl-down V LCtrl-up Mark", Calls(box));
        Assert.AreEqual("alex@contoso.com the user's|", box.ToString());

        // Verified NativeEdit undo recording also runs before the end marker and held-key replay.
        using var editBox = new FakeTextBox(string.Empty);
        string editText = ";email";
        int selStart = editText.Length;
        int selEnd = editText.Length;
        var nativeEdit = new NativeEdit(
            read: () => new NativeEdit.Snapshot(editText, selStart, selEnd),
            select: (start, end) =>
            {
                selStart = start;
                selEnd = end;
                return true;
            },
            eraseSelection: () =>
            {
                editText = editText.Remove(selStart, selEnd - selStart);
                selEnd = selStart;
                return true;
            },
            singleLineOnly: false);
        editBox.AfterKey = key =>
        {
            if (key.VkCode == Native.VK_PACKET && (key.Flags & Native.LLKHF_UP) == 0)
            {
                editText = editText.Insert(selStart, ((char)key.ScanCode).ToString());
                selStart++;
                selEnd = selStart;
            }
        };
        editBox.BeforeCall = calls =>
        {
            if (calls == 1)
            {
                editBox.UserTypes("s");
            }
        };
        int recordedAt = -1;
        Assert.IsTrue(Run(
            editBox,
            6,
            "cat",
            backend: InjectionBackend.Typing,
            nativeEdit: new NativeEdit.Operation(nativeEdit, ";email", string.Empty, Undo: null, RecordUndo: _ => recordedAt = editBox.Batches.Count)));
        Assert.AreEqual("Mark | c | a | t | Mark | s Mark", Calls(editBox));
        Assert.AreEqual(4, recordedAt, "Kept before the end marker.");
        Assert.AreEqual("cats", editText);
    }

    [TestMethod]
    public void HeldKeysWaitForTheUsersClipboardWhileABusyTargetTakesThePaste()
    {
        // Busy for 3 s, between the guard's 2 s and the clipboard's 5 s, the target still had our Ctrl+V queued. With
        // nothing of ours sent meanwhile, the guard let go at 2 s, and a Ctrl+V pressed during the expansion pasted the
        // snippet a second time. Kept on while the clipboard waits, with the keep-alive the injector hands the paste, it
        // sends that Ctrl+V back after the user's clipboard.
        long now = 0;
        string? atHandBack = null;
        using var box = new FakeTextBox("!d") { Clipboard = "ORIGINAL" };
        box.Guard.Clock = () => now;
        PasteOutcome PasteIntoBusyTarget(string text, IntPtr target, Func<(bool Whole, bool SentAny, bool PasteQueued)> send, Action keepAlive) => box.Paste(
            text,
            target,
            () =>
            {
                (bool Whole, bool SentAny, bool PasteQueued) sent = send();
                box.UserPresses((Native.VK_LCONTROL, false), (Native.VK_V, false), (Native.VK_V, true), (Native.VK_LCONTROL, true));

                // The guard's timer runs at every poll.
                Assert.IsTrue(Injector.WaitForPasteToSettle(
                    () => false,
                    ms =>
                    {
                        now += Math.Max(ms, 15);
                        box.Guard.Expire();
                    },
                    () => now,
                    () => now >= 3_000,
                    keepAlive));
                atHandBack = box.ToString();
                return sent;
            },
            keepAlive);

        Assert.IsTrue(Run(box, 2, "SNIPPET ", backend: InjectionBackend.Clipboard, paste: PasteIntoBusyTarget));
        Assert.AreEqual("SNIPPET |", atHandBack, "Nothing went back before the user's clipboard.");
        Assert.AreEqual("SNIPPET ORIGINAL|", box.ToString());
        Assert.AreEqual("Mark | BS BS | Ctrl-down | V | Ctrl-up | Mark | LCtrl-down V LCtrl-up Mark", Calls(box));
    }

    [TestMethod]
    public void ModifiersHeldAtTheTriggerArePressedAgainBeforeTheHeldKeys()
    {
        // Shift held from typing the trigger is let go of for the erase. A capital typed meanwhile came out lowercase,
        // and Ctrl+Z, with Ctrl still down at the end, a "z": Shift is pressed again, and Ctrl comes back with Z. An "x"
        // typed while they go back waits for them: with Ctrl down, it would have been Ctrl+X.
        using var box = new FakeTextBox("!d");
        box.BeforeCall = calls =>
        {
            if (calls == 1)
            {
                box.UserPresses((0x48, false), (0x48, true), (Native.VK_LCONTROL, false), (0x5A, false), (0x5A, true));
            }
        };

        box.AfterKey = key =>
        {
            if (key.VkCode == Native.VK_LCONTROL && box.Batches.Count == 6 && !box.Text.Contains('x'))
            {
                box.UserTypes("x");
            }
        };

        Assert.IsTrue(Run(box, 2, "ab", keys: vk => vk == Native.VK_LSHIFT ? unchecked((short)0x8000) : (short)0));
        Assert.AreEqual("Mark | LShift-up BS BS | a | b | Mark | LShift-down H LCtrl-down Z Mark | x Mark", Calls(box));
        Assert.AreEqual("abx|", box.ToString());
    }

    [TestMethod]
    public void WhatKeyboardManagerSendsInPlaceOfAKeyGoingBackIsntHeld()
    {
        // Our hook runs before Keyboard Manager's. Caps Lock remapped to Ctrl went back, and came through as an injected
        // Ctrl the guard held, so Caps+V reached the app as V alone.
        using var box = new FakeTextBox("!d") { Clipboard = "copied", Remap = (Native.VK_CAPITAL, Native.VK_LCONTROL) };
        box.BeforeCall = calls =>
        {
            if (calls == 1)
            {
                box.UserPresses((Native.VK_CAPITAL, false), (Native.VK_V, false), (Native.VK_V, true), (Native.VK_CAPITAL, true));
            }
        };

        Assert.IsTrue(Run(box, 2, "ab"));
        Assert.AreEqual("abcopied|", box.ToString());
    }

    [TestMethod]
    public void AnInjectedKeyUpWaitsForItsKeyDownGoingBack()
    {
        // The Sandbox types by injecting, as the touch keyboard and AutoHotkey do. P went down during the insertion and
        // came up while it went back: let through, the key-up overtook the key-down, and P stayed down.
        using var box = new FakeTextBox("!d");
        var p = new Native.KBDLLHOOKSTRUCT { VkCode = 0x50, Flags = 0x10 };
        string order = string.Empty;
        box.AfterKey = key => order += key.VkCode == 0x50 ? ((key.Flags & Native.LLKHF_UP) != 0 ? "↑" : "↓") : string.Empty;
        box.BeforeCall = calls =>
        {
            if (calls is 1 or 5)
            {
                box.Take(calls == 1 ? p : p with { Flags = p.Flags | Native.LLKHF_UP });
            }
        };

        Assert.IsTrue(Run(box, 2, "ab"));
        Assert.AreEqual("Mark | BS BS | a | b | Mark | P-down Mark | P-up Mark", Calls(box));
        Assert.AreEqual("↓↑", order, "Nothing is left down.");
    }

    [TestMethod]
    public void TheClipboardIsBorrowedAfterTheDecision()
    {
        // So a refused paste is typed inside the same guard, and a key typed meanwhile goes in after it.
        using var box = new FakeTextBox("!d");
        Assert.IsTrue(Run(box, 2, "ab", backend: InjectionBackend.Clipboard, paste: (_, _, _, _) =>
        {
            box.UserTypes("u");
            return PasteOutcome.RefusedBeforeErase;
        }));
        Assert.AreEqual("Mark | BS BS | a | b | Mark | u Mark", Calls(box));
        Assert.AreEqual("abu|", box.ToString());

        // A click while it's borrowed isn't held, and may have moved the caret: nothing is erased.
        box.Batches.Clear();
        Assert.IsFalse(Run(box, 2, "cd", backend: InjectionBackend.Clipboard, paste: (text, target, send, keepAlive) =>
        {
            box.Hook.Click();
            return box.Paste(text, target, send, keepAlive);
        }));
        Assert.AreEqual("Mark | Mark", Calls(box));
        Assert.AreEqual("abu|", box.ToString());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AGuardThatRanOutDuringTheBorrowDecidesAgainBeforeTheErase(bool refused)
    {
        // Excel delay-renders a large clipboard: copying it outlasted the guard, a Ctrl pressed meanwhile reached the
        // app, and the Backspaces went in as Ctrl+Backspace. A new start marker decides again, and Ctrl is let go of
        // first. A refused paste, typed instead, goes the same way.
        long now = 0;
        bool ctrl = false;
        using var box = new FakeTextBox("!d");
        box.Guard.Clock = () => now;
        Assert.IsTrue(Run(box, 2, "ab", backend: InjectionBackend.Clipboard, keys: vk => ctrl && vk == Native.VK_LCONTROL ? unchecked((short)0x8000) : (short)0, paste: (text, target, send, keepAlive) =>
        {
            now = InsertionGuard.TimeoutMs;
            box.Guard.Expire();

            // Ctrl, pressed now, reaches the app, and as a modifier doesn't move the input generation.
            ctrl = true;
            Assert.IsFalse(box.Hook.ProcessKey(Native.VK_LCONTROL, 0, ctrl: false, alt: false, shift: false, win: false));
            return refused ? PasteOutcome.RefusedBeforeErase : box.Paste(text, target, send, keepAlive);
        }));
        Assert.AreEqual($"Mark | Mark | LCtrl-up BS BS | {(refused ? "a | b" : "Ctrl-down | V | Ctrl-up")} | Mark | LCtrl-down Mark", Calls(box));
        Assert.AreEqual("ab|", box.ToString());
    }

    [TestMethod]
    public void WithNoStartMarkerSeenTheInsertionAbortsSafelyWithoutErasing()
    {
        // Another hook swallowed the start marker before ours saw it: rather than erasing unguarded, the insertion
        // aborts safely and leaves the trigger intact.
        using var box = new FakeTextBox(";email");
        box.Guard.MarkerWaitMs = 0;
        var markers = new List<Native.INPUT>();
        uint WithoutMarkers(Native.INPUT[] inputs)
        {
            markers.AddRange(inputs.Where(input => input.U.Ki.WVk == InsertionGuard.MarkerVk));
            _ = box.Dispatch([.. inputs.Where(input => input.U.Ki.WVk != InsertionGuard.MarkerVk)]);
            return (uint)inputs.Length;
        }

        Assert.IsFalse(Run(box, 6, "alex@contoso.com", dispatch: WithoutMarkers));
        Assert.AreEqual(";email|", box.ToString(), "Nothing is erased when the start marker is never observed.");
        Assert.AreEqual(1, markers.Count, "Only the start marker was attempted.");
        Assert.IsTrue(box.Guard.Swallows(FakeTextBox.ToHookEvent(markers[0])));
        Assert.IsFalse(box.Guard.Swallows(FakeTextBox.UserKey('z', up: false)), "One turning up late after all changes nothing.");
    }

    [TestMethod]
    public void TypedCharactersGoOutOneACallPaced()
    {
        // Windows 11 Notepad smeared characters sent together, and even one a call without a pause: "Status: eeee".
        using var notepadBox = new FakeTextBox("Status: !d");
        var notepadSleeps = new List<int>();
        Assert.IsTrue(Run(notepadBox, 2, "Hi. Ok\n", cursorLeft: 1, sleep: notepadSleeps.Add, slowTarget: true));
        Assert.AreEqual("Mark | BS | BS | H | i | . |   | O | k | Enter | Left | Mark", Calls(notepadBox));
        Assert.AreEqual("15 25 25 25 50 25 25 25 50", string.Join(" ", notepadSleeps), "Windows 11 Notepad gets paced erase, per-character, and sentence pauses.");
        Assert.AreEqual("Status: Hi. Ok|\n", notepadBox.ToString());

        // Standard targets use TargetTimingProfile.Standard: batched erase and zero inter-character delay.
        using var standardBox = new FakeTextBox("Status: !d");
        var standardSleeps = new List<int>();
        Assert.IsTrue(Run(standardBox, 2, "Hi. Ok\n", cursorLeft: 1, sleep: standardSleeps.Add, slowTarget: false));
        Assert.AreEqual("Mark | BS BS | H | i | . |   | O | k | Enter | Left | Mark", Calls(standardBox));
        Assert.AreEqual("15", string.Join(" ", standardSleeps), "Standard targets only sleep PreBackspaceDelayMs.");
        Assert.AreEqual("Status: Hi. Ok|\n", standardBox.ToString());
    }

    [TestMethod]
    public void TheTargetIsCheckedBeforeEveryCharacterAndLosingItIsFinal()
    {
        // Checked every eight UTF-16 units, a run of emoji could skip every check.
        using var box = new FakeTextBox("!d");
        IntPtr foreground = Target;
        box.BeforeCall = calls =>
        {
            if (calls == 3)
            {
                foreground = new IntPtr(11);
            }
        };

        Assert.IsFalse(Run(box, 2, "😀😀😀", foreground: () => foreground, target: Target));
        Assert.AreEqual("😀😀|", box.ToString());
        Assert.AreEqual("Mark", FakeTextBox.Describe(box.Batches[^1]));
        Assert.IsTrue(box.Guard.Cancelled);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AClickWhileTypingStopsTheRestAndHeldKeysGoWhereItPutTheCaret(bool typeAfter)
    {
        // Typing "abc" for "!d" after "PREFIX ", a click at the start once the "a" was in sent "bc" to the start, before
        // "PREFIX a", and the expansion counted as done. A click isn't held, so nothing more goes in, and a key typed
        // after it goes back where it put the caret.
        using var box = new FakeTextBox("PREFIX !d");
        bool clicked = false;
        InjectionDiagnostics.Reset();
        try
        {
            bool completed = Run(
                box,
                2,
                "abc",
                sleep: _ =>
                {
                    if (!clicked && box.Text == "PREFIX a")
                    {
                        // What the mouse hook does on a click.
                        clicked = true;
                        box.Hook.Click();
                        box.Caret = 0;
                        if (typeAfter)
                        {
                            box.UserTypes("z");
                        }
                    }
                },
                slowTarget: true);
            Assert.AreEqual(typeAfter ? "z|PREFIX a" : "|PREFIX a", box.ToString());
            Assert.AreEqual("Mark | BS | BS | a | Mark" + (typeAfter ? " | z Mark" : string.Empty), Calls(box));
            Assert.IsFalse(completed);
            Assert.IsFalse(box.Guard.Cancelled, "Its window is still in front.");
            Assert.AreEqual(1, InjectionDiagnostics.TypingAbandoned, "Counted as cut short.");
        }
        finally
        {
            InjectionDiagnostics.Reset();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HeldKeysWaitForTheMouseButtonAfterAClick(bool pasting)
    {
        // RichEdit and Windows 11 Notepad drop typing while a mouse button is down. An "x" typed during the insertion went
        // back while an ordinary click, which stopped the typing or came while the paste settled, was still down, and was
        // lost. It goes back once the button is up, and a "y" typed meanwhile is held for it too.
        using var box = new FakeTextBox("PREFIX !d");
        var order = new List<string>();
        int downFor = -1;
        box.Guard.Resend = inputs =>
        {
            order.Add(FakeTextBox.Describe(inputs));
            return box.Dispatch(inputs);
        };

        short Buttons(int vk)
        {
            if (vk != Native.VK_LBUTTON || downFor < 0)
            {
                return 0;
            }

            order.Add(downFor > 0 ? "down" : "up");
            return downFor-- > 0 ? unchecked((short)0x8000) : (short)0;
        }

        // Typed, then a click at the start, down for three checks.
        void TypeAndClick()
        {
            box.UserTypes("x");
            box.Hook.Click();
            box.Caret = 0;
            downFor = 3;
        }

        (bool Whole, bool SentAny, bool PasteQueued) WhileItSettles((bool Whole, bool SentAny, bool PasteQueued) sent)
        {
            TypeAndClick();
            return sent;
        }

        bool completed = Run(
            box,
            2,
            "abc",
            backend: pasting ? InjectionBackend.Clipboard : InjectionBackend.Typing,
            keys: Buttons,
            sleep: _ =>
            {
                if (!pasting && downFor < 0 && box.Text == "PREFIX a")
                {
                    TypeAndClick();
                }
                else if (downFor == 2)
                {
                    box.UserTypes("y");
                }
            },
            paste: (text, target, send, keepAlive) => box.Paste(text, target, () => WhileItSettles(send()), keepAlive),
            slowTarget: true);

        Assert.AreEqual("down down down up x y Mark", string.Join(" ", order), "Sent back once the button is up.");
        Assert.AreEqual(pasting ? "xy|PREFIX abc" : "xy|PREFIX a", box.ToString());
        Assert.AreEqual(pasting, completed, "Only the paste was all in before the click.");
    }

    [TestMethod]
    public void AKeyThatStopsTheRestDoesntWaitForTheMouseButtons()
    {
        // A key the guard doesn't hold, as one a lower-integrity app injects, reaches the app and stops the rest too. It
        // leaves no button down: what's held goes back at once.
        using var box = new FakeTextBox("PREFIX !d");
        int checks = 0;
        bool completed = Run(
            box,
            2,
            "abc",
            keys: vk =>
            {
                checks += vk == Native.VK_LBUTTON ? 1 : 0;
                return 0;
            },
            sleep: _ =>
            {
                if (box.Text == "PREFIX a")
                {
                    box.UserTypes("x");
                    box.Hook.UnmatchedKey(Native.VK_LEFT);
                }
            },
            slowTarget: true);

        Assert.IsFalse(completed);
        Assert.AreEqual(0, checks, "No button checked.");
        Assert.AreEqual("Mark | BS | BS | a | Mark | x Mark", Calls(box));
    }

    [TestMethod]
    public void HeldKeysReturnedAtTheTypingLimitStopTheRestOfTheInsertion()
    {
        // Once held keys go back, they can change the text or caret just as fresh input does.
        long now = 0;
        using var box = new FakeTextBox(string.Empty);
        box.Guard.Clock = () => now;
        box.BeforeCall = calls =>
        {
            if (calls == 10)
            {
                box.UserTypes("u");
            }
        };

        bool completed = Run(box, 0, new string('x', 100), sleep: ms => now += ms, slowTarget: true);
        Assert.AreEqual(new string('x', 80) + "u|", box.ToString());
        Assert.IsFalse(completed);
        Assert.AreEqual("Mark", FakeTextBox.Describe(box.Batches[81]), "Ended after 2 s of typing.");
        Assert.AreEqual("u Mark", FakeTextBox.Describe(box.Batches[82]));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WithoutHeldKeysTypingContinuesUntilFreshInputArrives(bool typeAfter)
    {
        long now = 0;
        using var box = new FakeTextBox(string.Empty);
        box.Guard.Clock = () => now;
        box.BeforeCall = _ =>
        {
            if (typeAfter && box.Text.Length == 90)
            {
                box.UserTypes("v");
            }
        };

        bool completed = Run(box, 0, new string('x', 100), sleep: ms => now += ms, slowTarget: true);
        Assert.AreEqual(typeAfter ? new string('x', 90) + "vx|" : new string('x', 100) + "|", box.ToString());
        Assert.AreEqual(!typeAfter, completed);
    }

    [TestMethod]
    [DataRow(Native.VK_LEFT, "PREFIX |a")]
    [DataRow(Native.VK_BACK, "PREFIX |")]
    public void ReplayedNavigationOrEditingNeverRedirectsTheRestOfTheSnippet(int key, string expected)
    {
        long now = 0;
        bool queued = false;
        using var box = new FakeTextBox("PREFIX ");
        box.Guard.Clock = () => now;

        bool completed = Run(
            box,
            0,
            "abc",
            sleep: _ =>
            {
                if (!queued)
                {
                    queued = true;
                    box.UserPresses((key, false), (key, true));
                    now = InsertionGuard.HoldCapMs;
                }
            },
            slowTarget: true);

        Assert.IsFalse(completed);
        Assert.AreEqual(expected, box.ToString());
    }

    [TestMethod]
    [DataRow(Native.VK_LSHIFT, false)]
    [DataRow(Native.VK_LSHIFT, true)]
    [DataRow(Native.VK_LCONTROL, false)]
    [DataRow(Native.VK_LCONTROL, true)]
    public void CursorPlacementAfterTheTypingLimitReleasesAndRestoresModifiers(int modifier, bool heldAtStart)
    {
        long now = 0;
        bool queued = false;
        bool modifierDown = false;
        int leftPresses = 0;
        using var box = new FakeTextBox("PREFIX ");
        box.Guard.Clock = () => now;
        box.AfterKey = key =>
        {
            bool down = (key.Flags & Native.LLKHF_UP) == 0;
            if (key.VkCode == modifier)
            {
                modifierDown = down;
            }

            if (key.VkCode == Native.VK_LEFT && down)
            {
                Assert.IsFalse(modifierDown, "Cursor positioning must not select text or move by words.");
                leftPresses++;
            }
        };

        if (heldAtStart)
        {
            box.UserPresses((modifier, false));
        }

        bool completed = Run(
            box,
            0,
            "abc",
            cursorLeft: 2,
            keys: vk => vk == modifier && modifierDown ? unchecked((short)0x8000) : (short)0,
            sleep: _ =>
            {
                if (!queued)
                {
                    queued = true;
                    if (!heldAtStart)
                    {
                        box.UserPresses((modifier, false));
                    }

                    now = InsertionGuard.HoldCapMs;
                }
            },
            slowTarget: true);

        Assert.IsTrue(completed);
        Assert.AreEqual("PREFIX a|bc", box.ToString());
        Assert.AreEqual(2, leftPresses);
        Assert.IsTrue(modifierDown, "The user's held modifier must be restored after positioning.");
        box.UserPresses((modifier, true));
    }

    [TestMethod]
    [DataRow(Native.VK_RETURN, '\n')]
    [DataRow(Native.VK_TAB, '\t')]
    public void AChordAfterTheTypingLimitReleasesAndRestoresShift(int typingKey, char character)
    {
        long now = 0;
        int testThread = Environment.CurrentManagedThreadId;
        bool pressedShift = false;
        bool shiftDown = false;
        bool typedChord = false;
        using var box = new FakeTextBox(string.Empty);
        box.Guard.Clock = () => Environment.CurrentManagedThreadId == testThread ? now : 0;
        box.AfterKey = key =>
        {
            bool down = (key.Flags & Native.LLKHF_UP) == 0;
            if (key.VkCode == Native.VK_LSHIFT)
            {
                shiftDown = down;
            }
            else if (key.VkCode == typingKey && down)
            {
                Assert.IsFalse(shiftDown, "The synthetic key must go in without Shift.");
                typedChord = true;
            }
        };

        bool completed = Run(
            box,
            0,
            $"a{character}b",
            keys: vk => vk == Native.VK_LSHIFT && shiftDown ? unchecked((short)0x8000) : (short)0,
            sleep: _ =>
            {
                if (!pressedShift)
                {
                    pressedShift = true;
                    box.UserPresses((Native.VK_LSHIFT, false));
                    now = InsertionGuard.HoldCapMs;
                }
            },
            slowTarget: true);

        Assert.IsTrue(completed);
        Assert.IsTrue(typedChord);
        Assert.IsTrue(shiftDown, "The user's Shift is still physically held after the unmodified chord.");
        Assert.IsFalse(box.Guard.Holding, "The chord must not hold typing for the rest of the snippet.");
        box.UserPresses((Native.VK_LSHIFT, true));
    }

    [TestMethod]
    public void AClickWhileHeldKeysGoBackMidTypingStillStopsTheRest()
    {
        // A click while held keys go back must stop the rest even though the same window is still in front.
        long now = 0;
        using var box = new FakeTextBox(string.Empty);
        box.Guard.Clock = () => now;
        box.BeforeCall = calls =>
        {
            if (calls == 1)
            {
                box.UserTypes("u");
            }
        };

        box.Guard.Resend = inputs =>
        {
            // A click as the held keys go back.
            box.Hook.Click();
            box.Caret = 0;
            return box.Dispatch(inputs);
        };

        InjectionDiagnostics.Reset();
        try
        {
            // The "a" takes the typing to the hold cap.
            bool completed = Run(box, 0, "abc", sleep: _ => now = InsertionGuard.HoldCapMs, slowTarget: true);
            Assert.AreEqual("u|a", box.ToString(), "The held key goes where the click put the caret, and nothing after it.");
            Assert.AreEqual("Mark | a | Mark | u Mark", Calls(box));
            Assert.IsFalse(completed);
            Assert.AreEqual(0, InjectionDiagnostics.Typed, "Not counted as typed.");
            Assert.AreEqual(1, InjectionDiagnostics.TypingAbandoned, "Counted as cut short.");
        }
        finally
        {
            InjectionDiagnostics.Reset();
        }
    }

    [TestMethod]
    public void ALongEraseGoesOutInPartsWithTheTargetCheckedBeforeEach()
    {
        using var box = new FakeTextBox(new string('x', 600));
        int checks = 0;
        Assert.IsTrue(Run(box, 600, string.Empty, foreground: () =>
        {
            checks++;
            return new IntPtr(1);
        }));
        Assert.AreEqual("1 1000 200 1", string.Join(" ", box.Batches.Select(batch => batch.Length)));
        Assert.AreEqual("|", box.ToString());
        Assert.IsTrue(checks >= 4, "Before the work, before the start marker, and before each part.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void KeysTypedStraightAfterAMatchWaitForItsInsertion(bool clickFirst)
    {
        // Typed 20 ms a key, the one after a trigger reached the app before the insertion began: that dropped the
        // insertion and lost the key the hook had swallowed. Held from the match on, the keys go in after the insertion,
        // which gives that key back itself. If a click moved the caret first, it doesn't go ahead, and that key goes back
        // first, so what was typed stays as typed.
        long generation = 5;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => generation, sent);
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue("ab".All(ch => guard.Swallows(FakeTextBox.UserKey(ch, up: false)) && guard.Swallows(FakeTextBox.UserKey(ch, up: true))));
        if (clickFirst)
        {
            generation++;
        }

        byte id = guard.Begin(5, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.AreEqual(!clickFirst, guard.AwaitStart());
        Assert.IsFalse(guard.Swallows(OurKey(Native.VK_BACK, up: false)), "The insertion's own keys go through.");
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('c', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.AreEqual(0, sent.Count, "Only held, by the hook.");
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual(clickFirst ? "x-down a b c-down Mark" : "a b c-down Mark", FakeTextBox.Describe(sent.Single()));
        guard.ReleaseAfterMatch(5);
        Assert.AreEqual(1, sent.Count, "The insertion took them over.");
    }

    [TestMethod]
    public void KeysHeldSinceAMatchNoInsertionTookGoBackAsTheyCame()
    {
        // The work ended without inserting, as when the caret moved. The swallowed key goes first, and nothing is added or
        // left out: the Shift still down stays down, and A's key-up comes when the user lets go of it.
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(0x41, up: false)));
        guard.ReleaseAfterMatch(4);
        Assert.AreEqual(0, sent.Count, "Another match's.");
        guard.ReleaseAfterMatch(5);
        Assert.AreEqual("x-down LShift-down x-up A-down", FakeTextBox.Describe(sent.Single()));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserVk(0x41, up: true)), "Let go of.");
    }

    [TestMethod]
    public void KeysHeldSinceAMatchGoBackWhenItsInsertionIsTooLongComing()
    {
        long now = 0;
        long generation = 5;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => generation, sent);
        guard.Clock = () => now;
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        now = InsertionGuard.TimeoutMs - 1;
        guard.Expire();
        Assert.AreEqual(0, sent.Count);

        now = InsertionGuard.TimeoutMs;
        guard.Expire();
        Assert.AreEqual("x-down a-down Mark", FakeTextBox.Describe(sent.Single()), "The swallowed key first, with trailing expiry marker.");
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: true)), "Let go of.");

        // They reached the app, so the insertion that comes at last doesn't go ahead, and takes nothing to send again.
        generation++;
        byte id = guard.Begin(5, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsFalse(guard.AwaitStart());
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        guard.ReleaseAfterMatch(5);
        Assert.AreEqual(1, sent.Count);
    }

    [TestMethod]
    public void KeysHeldSinceAMatchAreDroppedWhenAnotherWindowComesToTheFront()
    {
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        guard.ForegroundChanged(Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: true)), "Its own window coming back changes nothing.");
        guard.ForegroundChanged(new IntPtr(11));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('b', up: false)), "Typed for the window in front now.");
        guard.ReleaseAfterMatch(5);
        guard.Expire();
        Assert.AreEqual(0, sent.Count, "Typed for a window that isn't in front, they can't go back.");
    }

    [TestMethod]
    public void BeforeAWindowOpensOnlyKeysTypedOnKeepTheHoldSinceTheMatch()
    {
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);

        // A key-up, and a Shift held through the trigger, repeating: the hold ends, and they go back as they came. The
        // swallowed key stays with the worker, which gives it back after the window as before.
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('.', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(0x54, up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('.', up: true)));
        Assert.IsTrue(guard.ReleaseAfterMatchBeforeAWindow(4), "Another match's: nothing to do.");
        Assert.AreEqual(0, sent.Count);
        Assert.IsTrue(guard.ReleaseAfterMatchBeforeAWindow(5));
        Assert.AreEqual("T-up LShift-down .-up", FakeTextBox.Describe(sent.Single()));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: false)), "The window takes what's typed now.");
        guard.ReleaseAfterMatch(5);
        Assert.AreEqual(1, sent.Count, "The swallowed key stays with the worker.");

        // A key typed on would go to the window: the hold stays, for the worker to cancel and give everything back.
        Assert.IsTrue(guard.HoldAfterMatch(Target, 6, FakeTextBox.UserKey('.', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Assert.IsFalse(guard.ReleaseAfterMatchBeforeAWindow(6));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: true)), "Still held.");
        guard.ReleaseAfterMatch(6);
        Assert.AreEqual(".-down a", FakeTextBox.Describe(sent[1]));
    }

    [TestMethod]
    public void AHoldSinceAMatchIsOnlyItsOwnInsertions()
    {
        long generation = 5;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => generation, sent);
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsFalse(guard.HoldAfterMatch(Target, 6, FakeTextBox.UserKey('y', up: false)), "Meanwhile only a lower-integrity app's keys reach the matcher.");
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('l', up: false) with { Flags = Native.LLKHF_LOWER_IL_INJECTED | 0x10 }), "Never held.");
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));

        // Another insertion takes none of it.
        generation = 7;
        byte id = guard.Begin(7, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.AwaitStart());
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        guard.AwaitEnd(markerSent: true, []);
        Assert.AreEqual(0, sent.Count);
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('b', up: false)), "Still held.");
        guard.ReleaseAfterMatch(5);
        Assert.AreEqual("x-down a-down b-down", FakeTextBox.Describe(sent.Single()));
    }

    [TestMethod]
    public void TooManyKeysHeldSinceAMatchEndTheHold()
    {
        // The timer sends them back at once, the swallowed key first: the hook never sends.
        var sent = new TaskCompletionSource<Native.INPUT[]>();
        using var guard = new InsertionGuard(() => 1, _ => true);
        guard.Resend = inputs =>
        {
            foreach (Native.INPUT input in inputs)
            {
                _ = guard.Swallows(FakeTextBox.ToHookEvent(input));
            }

            sent.TrySetResult([.. inputs]);
            return (uint)inputs.Length;
        };
        Assert.IsTrue(guard.HoldAfterMatch(Target, 1, FakeTextBox.UserKey('x', up: false)));
        for (int i = 1; i < InsertionGuard.MaxHeld; i++)
        {
            Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: (i & 1) == 0)));
        }

        Assert.IsTrue(sent.Task.Wait(10_000));
        Assert.AreEqual(InsertionGuard.MaxHeld + 1, sent.Task.Result.Length);
        Assert.AreEqual((ushort)'x', sent.Task.Result[0].U.Ki.WScan);
        Assert.IsTrue(InputTagProtocol.IsExpiryMarkerTag(sent.Task.Result[^1].U.Ki.DwExtraInfo, KeyboardHook.InjectionSignature));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WithNoStartMarkerTheInsertionAbortsAndReturnsSwallowedAndHeldKeys(bool typedOn)
    {
        // When another hook swallows the start marker, the guard aborts safely instead of erasing unguarded,
        // returning the swallowed trigger key and any held keys via ToResend.
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        guard.MarkerWaitMs = 0;
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        if (typedOn)
        {
            Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        }

        guard.Begin(5, Target);
        Assert.IsFalse(guard.AwaitStart());
        Assert.AreEqual(typedOn ? "x a" : "x", FakeTextBox.Describe(sent.Single()), "The Shift still down is dropped.");
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('b', up: false)), "The guard is over.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WhenTheTimerEndsAnInsertionWithNoStartMarkerItAbortsAndReturnsHeldKeys(bool typedOn)
    {
        long now = 0;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        guard.Clock = () => now;
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        if (typedOn)
        {
            Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        }

        guard.Begin(5, Target);
        now = InsertionGuard.TimeoutMs;
        guard.Expire();
        Assert.IsFalse(guard.AwaitStart());
        Assert.AreEqual(typedOn ? "x a Mark" : "x Mark", string.Join(" | ", sent.Select(FakeTextBox.Describe)));
    }

    [TestMethod]
    public void KeysThatRanOutAsTheirInsertionBeganDontGoInAgainAfterIt()
    {
        // The hold since the match ran out just as the worker came to it, and its start marker got to the hook before the
        // keys going back: the insertion went ahead and held them, so the key the hook swallowed went in after the snippet.
        long now = 0;
        byte id = 0;
        var sent = new List<Native.INPUT[]>();
        InsertionGuard? guard = null;
        guard = new InsertionGuard(() => 5, _ => true)
        {
            Clock = () => now,
            Resend = inputs =>
            {
                sent.Add([.. inputs]);
                if (sent.Count == 1)
                {
                    // The worker begins between the timer taking the keys and sending them, and its marker gets there first.
                    id = guard!.Begin(5, Target);
                    Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
                }

                foreach (Native.INPUT input in inputs)
                {
                    _ = guard!.Swallows(FakeTextBox.ToHookEvent(input));
                }

                return (uint)inputs.Length;
            },
        };

        using (guard)
        {
            Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
            Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
            now = InsertionGuard.TimeoutMs;
            guard.Expire();
            Assert.IsFalse(guard.AwaitStart(), "The keys went back to the app: it doesn't go ahead.");
            Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
            guard.AwaitEnd(markerSent: true, []);
            Assert.AreEqual("x-down a-down Mark | x-down a-down Mark", string.Join(" | ", sent.Select(FakeTextBox.Describe)), "Held as they came, and back once.");
            Assert.IsTrue(InputTagProtocol.IsExpiryMarkerTag(sent[0][^1].U.Ki.DwExtraInfo, KeyboardHook.InjectionSignature));
            Assert.AreEqual(KeyboardHook.InjectionSignature, sent[1][^1].U.Ki.DwExtraInfo);
        }
    }

    [TestMethod]
    public void WithNothingPressedSinceAMatchItsHoldWaitsForTheInsertion()
    {
        // Holding only the swallowed key delays nobody, and a busy machine can be slow to begin the insertion: it was dropped
        // after 2 s, with the key given back. The first key pressed since the match starts the 2 s; a key-up doesn't.
        long now = 0;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        guard.Clock = () => now;
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        now = 10 * InsertionGuard.TimeoutMs;
        guard.Expire();
        Assert.AreEqual(0, sent.Count);

        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        now += InsertionGuard.TimeoutMs - 1;
        guard.Expire();
        Assert.AreEqual(0, sent.Count);
        now++;
        guard.Expire();
        Assert.AreEqual("x a-down Mark", FakeTextBox.Describe(sent.Single()));
    }

    [TestMethod]
    public void AReleaseForAModifierThatAlreadyPassedStartsTheExistingDeadline()
    {
        long now = 0;
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        guard.Clock = () => now;
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        Assert.IsTrue(guard.HoldAfterMatch(Target, 5, FakeTextBox.UserKey('x', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('x', up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: true)));

        now = InsertionGuard.TimeoutMs - 1;
        guard.Expire();
        Assert.AreEqual(0, sent.Count);
        now++;
        guard.Expire();
        Assert.AreEqual("x LShift-up Mark", FakeTextBox.Describe(sent.Single()));
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('y', up: false)));
    }

    [TestMethod]
    public void AMidInsertionDrainKeepsItsMatchingRuleUntilTheTailMarkerArrives()
    {
        using var queued = new ManualResetEventSlim();
        long generation = 5;
        Native.INPUT[]? batch = null;
        using var guard = new InsertionGuard(() => Volatile.Read(ref generation), _ => true)
        {
            Clock = static () => 0,
            Resend = keys =>
            {
                batch = [.. keys];
                queued.Set();
                return (uint)keys.Length; // Queued, not synchronously processed by a hook.
            },
        };
        byte id = guard.Begin(5, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        bool drained = false;
        var worker = new Thread(() => drained = guard.AwaitEnd(markerSent: true, [], matchReturnedKeys: false));
        worker.Start();
        try
        {
            Assert.IsTrue(queued.Wait(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(SpinWait.SpinUntil(() => (worker.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(1)), "The send has returned; AwaitEnd is waiting for its queued marker.");
            Assert.IsNotNull(batch);
            Assert.IsFalse(guard.Swallows(FakeTextBox.ToHookEvent(batch[0]), observePassed: true, out bool mayMatch));
            Assert.IsFalse(mayMatch);
            Interlocked.Increment(ref generation); // The admitted replay reaches ordinary input processing.
            Assert.IsTrue(guard.Swallows(FakeTextBox.ToHookEvent(batch[^1])));
            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(drained);
            Assert.AreEqual(6L, Volatile.Read(ref generation));
            Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('b', up: false), observePassed: true, out mayMatch));
            Assert.IsTrue(mayMatch, "Fresh typing after the confirmed drain is no longer suppressed.");
            Interlocked.Increment(ref generation);
            Assert.IsFalse(guard.Unchanged(5L), "The caller must keep its original generation, not adopt typing after the drain.");
        }
        finally
        {
            guard.Drop();
            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(5)));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AwaitEndBoundsDrainRoundsAndWallClockDeadlineWhenInputKeepsArriving(bool advanceClock)
    {
        long now = 0;
        int drainRounds = 0;
        using var guard = new InsertionGuard(() => 1, _ => true) { Clock = () => now };
        guard.Resend = inputs =>
        {
            // Only count drain batches (ending with a marker); final Abandon() sends without a marker.
            bool hasMarker = inputs.Length > 0 && inputs[^1].U.Ki.WVk == InsertionGuard.MarkerVk;
            if (hasMarker)
            {
                drainRounds++;
            }

            foreach (Native.INPUT input in inputs)
            {
                if (input.U.Ki.WVk == InsertionGuard.MarkerVk)
                {
                    if (advanceClock)
                    {
                        now += InsertionGuard.HoldCapMs / 2;
                    }

                    // Keep injecting fresh user input before each drain marker arrives.
                    _ = guard.Swallows(FakeTextBox.UserKey('z', up: false));
                }

                _ = guard.Swallows(FakeTextBox.ToHookEvent(input));
            }

            return (uint)inputs.Length;
        };

        byte id = guard.Begin(1, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));

        bool completed = guard.AwaitEnd(markerSent: true, []);

        Assert.IsFalse(completed);
        Assert.AreEqual(advanceClock ? 2 : InsertionGuard.MaxDrainRounds, drainRounds);
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('c', up: false)), "The guard must exit Draining once bounded.");
    }

    [TestMethod]
    public void QueuedDrainKeepsReplayActiveUntilMarkerAndToleratesAnEarlierHookEatingAKey()
    {
        using var queued = new ManualResetEventSlim();
        Native.INPUT[]? batch = null;
        int sends = 0;
        using var guard = new InsertionGuard(() => 5, _ => true)
        {
            Clock = static () => 0,
            ModifierIsDown = static _ => true,
            Resend = keys =>
            {
                Interlocked.Increment(ref sends);
                batch = [.. keys];
                queued.Set();
                return (uint)keys.Length; // Queued asynchronously, like Windows SendInput.
            },
        };

        Assert.IsFalse(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: false)));
        byte id = guard.Begin(5, Target);
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: false)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserKey('a', up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.UserVk(Native.VK_LSHIFT, up: true)));
        Assert.IsTrue(guard.Swallows(FakeTextBox.Marker(id)));

        bool drained = false;
        var worker = new Thread(() => drained = guard.AwaitEnd(markerSent: true, []));
        worker.Start();
        try
        {
            Assert.IsTrue(queued.Wait(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(
                SpinWait.SpinUntil(() => (worker.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(1)),
                "AwaitEnd should keep waiting for the drain marker after Resend returns.");
            Assert.IsNotNull(batch);

            // Simulate an earlier hook eating batch[0] (a-down): a-up and LShift-up must still match and pass.
            Assert.IsFalse(guard.Swallows(FakeTextBox.ToHookEvent(batch[1])), "a-up must pass via lookahead instead of being re-held.");
            Assert.IsFalse(guard.Swallows(FakeTextBox.ToHookEvent(batch[2])), "LShift-up must still match the active replay batch.");
            Assert.IsTrue(guard.Swallows(FakeTextBox.ToHookEvent(batch[^1])), "The tail marker finishes the drain.");

            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(drained);
        }
        finally
        {
            guard.Dispose();
            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(5)));
        }

        Assert.AreEqual(1, Volatile.Read(ref sends), "No extra drain round or duplicate modifier cleanup should be sent.");
    }

    [TestMethod]
    public void WarmingUpTheHoldTouchesNothingElse()
    {
        // Run as the hook is installed, on a guard of its own.
        var sent = new List<Native.INPUT[]>();
        using var guard = Guard(() => 5, sent);
        InsertionGuard.WarmUp();
        Assert.IsFalse(guard.Swallows(FakeTextBox.UserKey('a', up: false)), "Nothing held.");
        Assert.AreEqual(0, sent.Count);
    }

    /// <summary>A guard with synchronous fake hook delivery; production uses markers to confirm queued delivery.</summary>
    private static InsertionGuard Guard(Func<long> generation, List<Native.INPUT[]> sent, Func<IntPtr, bool>? inFront = null)
    {
        var guard = new InsertionGuard(generation, inFront ?? (_ => true));
        guard.Resend = inputs =>
        {
            sent.Add([.. inputs]);
            foreach (Native.INPUT input in inputs)
            {
                _ = guard.Swallows(FakeTextBox.ToHookEvent(input));
            }

            return (uint)inputs.Length;
        };
        return guard;
    }

    private static Native.KBDLLHOOKSTRUCT OurKey(int vk, bool up) => FakeTextBox.UserVk(vk, up) with { DwExtraInfo = KeyboardHook.InjectionSignature };

    private static string Calls(FakeTextBox box) => string.Join(" | ", box.Batches.Select(FakeTextBox.Describe));

    private static bool Run(
        FakeTextBox box,
        int erase,
        string text,
        int cursorLeft = 0,
        InjectionBackend backend = InjectionBackend.Typing,
        Func<int, short>? keys = null,
        Action<int>? sleep = null,
        Func<IntPtr>? foreground = null,
        IntPtr target = default,
        Func<Native.INPUT[], uint>? dispatch = null,
        Func<string, IntPtr, Func<(bool Whole, bool SentAny, bool PasteQueued)>, Action, PasteOutcome>? paste = null,
        bool slowTarget = false,
        NativeEdit.Operation? nativeEdit = null)
    {
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = backend;
            return Injector.ReplaceCore(
                erase,
                text,
                target,
                cursorLeft,
                _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                foreground ?? (() => new IntPtr(1)),
                paste ?? box.Paste,
                dispatch ?? box.Dispatch,
                getAsyncKeyState: keys ?? (_ => 0),
                sleep: sleep ?? (_ => { }),
                isOpenByTarget: box.TookPaste,
                nativeEdit: nativeEdit,
                isSlowTarget: _ => slowTarget);
        }
        finally
        {
            Injector.Backend = original;
        }
    }
}
