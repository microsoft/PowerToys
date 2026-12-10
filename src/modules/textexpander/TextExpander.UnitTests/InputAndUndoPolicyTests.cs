// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class InputAndUndoPolicyTests
{
    [TestMethod]
    public void PendingExpansionCarriesTypedTextForOneStepUndo()
    {
        var expansion = new PendingExpansion("btw", "btw", "by the way ", IntPtr.Zero, TypedText: "btw ");
        Assert.AreEqual("btw ", expansion.TypedText);
        Assert.IsFalse(expansion.IsUndo);

        var undo = new PendingExpansion("btw ", string.Empty, "by the way ", IntPtr.Zero, IsUndo: true);
        Assert.IsTrue(undo.IsUndo);
    }

    [TestMethod]
    public void IntegrityCeilingNeverExceedsMedium()
    {
        Assert.AreEqual(InputTarget.MediumIntegrity, InputTarget.TrustCeiling);
    }

    [TestMethod]
    public void CtrlKeyDownBeforeZKeepsTheExpansionUndoable()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);
        hook.RecordExpansion("!mysig", "Best regards", IntPtr.Zero, hook.InputGeneration, VerifiedUndo("Best regards"));

        // The low-level hook sees each modifier as its own key-down before Z, first without and
        // then (on auto-repeat) with the modifier reported as held.
        Assert.IsFalse(hook.ProcessKey(Native.VK_LCONTROL, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(hook.ProcessKey(Native.VK_LCONTROL, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));

        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion undo));
        Assert.IsTrue(undo.IsUndo);
        Assert.AreEqual("!mysig", undo.Trigger);
        Assert.AreEqual("Best regards", undo.Replacement);

        // Undo is one-step: a second Ctrl+Z belongs to the application.
        Assert.IsFalse(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.AreEqual(0, hook.Pending.Count);
    }

    [TestMethod]
    public void ShiftKeyDownDoesNotDiscardUndoButOtherKeysDo()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);

        hook.RecordExpansion("!mysig", "Best regards", IntPtr.Zero, hook.InputGeneration, VerifiedUndo("Best regards"));
        Assert.IsFalse(hook.ProcessKey(Native.VK_RSHIFT, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(hook.ProcessKey(Native.VK_RCONTROL, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.Pending.TryTake(out _));

        hook.RecordExpansion("!mysig", "Best regards", IntPtr.Zero, hook.InputGeneration, VerifiedUndo("Best regards"));
        Assert.IsFalse(hook.ProcessKey(Native.VK_RETURN, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(hook.ProcessKey(Native.VK_LCONTROL, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.AreEqual(0, hook.Pending.Count);
    }

    [TestMethod]
    public void LateExpansionCannotRestoreUndoAfterNewUserInput()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);

        long staleGeneration = hook.InputGeneration;
        Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, 'x', ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(hook.RecordExpansion("!old", "old replacement", IntPtr.Zero, staleGeneration, VerifiedUndo("old replacement")));
        Assert.IsFalse(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.AreEqual(0, hook.Pending.Count);
    }

    [TestMethod]
    public void AfterAPromptTypingWaitsOnlyUntilTheWindowIsInFront()
    {
        // PERF-9: every prompted snippet used to wait a fixed 350 ms before typing.
        var target = new IntPtr(42);
        var sleeps = new List<int>();
        long now = 0;
        void Sleep(int ms)
        {
            sleeps.Add(ms);
            now += ms;
        }

        Assert.IsTrue(WindowFocus.WaitUntilInFront(target, 350, () => target, Sleep, () => now));
        Assert.AreEqual(WindowFocus.SettleMs, sleeps.Single(), "Already in front: only the settle.");

        sleeps.Clear();
        now = 0;
        int checks = 0;
        Assert.IsTrue(WindowFocus.WaitUntilInFront(target, 350, () => ++checks > 3 ? target : IntPtr.Zero, Sleep, () => now));
        Assert.AreEqual((3 * 5) + WindowFocus.SettleMs, now, "Three short checks, then the settle.");

        now = 0;
        Assert.IsFalse(WindowFocus.WaitUntilInFront(target, 350, () => IntPtr.Zero, Sleep, () => now));
        Assert.AreEqual(350, now, "Gives up at the cap; the caller then doesn't type.");
    }

    // The brute-force cases (FUZZ-3): from an empty buffer, 257 in the default mode and 256 in
    // word mode used to wrap on the last keystroke. After other typing, anything past 126 could.
    [TestMethod]
    [DataRow(false, 257, 0)]
    [DataRow(true, 256, 0)]
    [DataRow(false, 127, 200)]
    [DataRow(true, 127, 200)]
    [DataRow(false, 600, 1000)]
    [DataRow(true, 600, 1000)]
    public void ATriggerLongerThanHalfTheDefaultBufferStillFires(bool wordMode, int length, int typedBefore)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "snippets.json");
        string trigger = new('a', length);
        File.WriteAllText(path, SnippetJson.Of(trigger + "=long"));
        using var store = new SnippetStore(path);
        Assert.AreEqual(1, store.Load().Count);
        using var hook = new KeyboardHook(store);

        bool original = WordBoundary.Required;
        try
        {
            WordBoundary.Required = wordMode;

            // Whole words ending in a space, so the trigger still starts a word in word mode.
            string before = string.Concat(Enumerable.Repeat("word ", (typedBefore + 4) / 5));
            Assert.IsFalse(Type(hook, before));
            Assert.AreEqual(!wordMode, Type(hook, trigger), "The default mode fires on the trigger's last character.");
            if (wordMode)
            {
                Assert.IsTrue(Type(hook, " "), "Word mode fires on the space after it.");
            }

            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion expansion));
            Assert.AreEqual(trigger, expansion.Trigger);
            Assert.AreEqual(0, hook.Pending.Count);
        }
        finally
        {
            WordBoundary.Required = original;
        }
    }

    [TestMethod]
    public void TheBufferHoldsTheLongestTriggerWithRoomOnBothSides()
    {
        Assert.AreEqual(256, KeyboardHook.CapacityFor(0));
        Assert.AreEqual(256, KeyboardHook.CapacityFor(126));
        Assert.AreEqual(258, KeyboardHook.CapacityFor(127));

        // A full buffer keeps its newest half: the trigger, the character in front of it and the
        // space after it must all survive that.
        for (int length = 1; length < 2000; length += 37)
        {
            Assert.IsTrue(KeyboardHook.CapacityFor(length) / 2 >= length + 2, $"length {length}");
        }
    }

    [TestMethod]
    public void RedoAndAltGrChordsDoNotReplayTheTrigger()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);
        hook.RecordExpansion("!mysig", "Best regards", IntPtr.Zero, hook.InputGeneration, VerifiedUndo("Best regards"));

        Assert.IsFalse(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: true, win: false));
        Assert.IsFalse(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: true, shift: false, win: false));
        Assert.AreEqual(0, hook.Pending.Count);

        Assert.IsTrue(KeyboardHook.IsUndoChord(Native.VK_Z, ctrl: true, alt: false, shift: false, win: false));
        Assert.IsFalse(KeyboardHook.IsUndoChord(Native.VK_Z, ctrl: true, alt: false, shift: false, win: true));
        foreach (int modifier in new[] { Native.VK_SHIFT, Native.VK_CONTROL, Native.VK_MENU, Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_LCONTROL, Native.VK_RCONTROL, Native.VK_LMENU, Native.VK_RMENU, Native.VK_LWIN, Native.VK_RWIN })
        {
            Assert.IsTrue(KeyboardHook.IsModifierKey((uint)modifier), $"0x{modifier:X2}");
        }

        Assert.IsFalse(KeyboardHook.IsModifierKey(Native.VK_CAPITAL));
        Assert.IsFalse(KeyboardHook.IsModifierKey(Native.VK_Z));
    }

    [TestMethod]
    public void UndoWaitsForHeldModifiersAndAbandonsWhenTheyStayDown()
    {
        Assert.IsTrue(Injector.WaitForModifierRelease(50, _ => false));

        int ctrlChecks = 0;
        Assert.IsTrue(Injector.WaitForModifierRelease(Injector.UndoModifierReleaseTimeoutMs, vk => vk == Native.VK_CONTROL && ++ctrlChecks <= 3));
        Assert.AreEqual(4, ctrlChecks);

        Assert.IsFalse(Injector.WaitForModifierRelease(30, vk => vk == Native.VK_CONTROL));
    }

    [TestMethod]
    public void HookOnlyCapturesKeysForCurrentAuthorizedWindowAndProcess()
    {
        var authorized = new KeyboardHook.TargetAuthorization(new IntPtr(10), 20, KeyboardHook.ForegroundCapture.Authorized);

        Assert.IsTrue(KeyboardHook.IsAuthorizedForeground(new IntPtr(10), 20, authorized));
        Assert.IsFalse(KeyboardHook.IsAuthorizedForeground(new IntPtr(11), 20, authorized));
        Assert.IsFalse(KeyboardHook.IsAuthorizedForeground(new IntPtr(10), 21, authorized));
        Assert.IsFalse(KeyboardHook.IsAuthorizedForeground(new IntPtr(10), 20, authorized with { State = KeyboardHook.ForegroundCapture.Refused }));
        Assert.IsFalse(KeyboardHook.IsAuthorizedForeground(IntPtr.Zero, 0, authorized));
    }

    [TestMethod]
    public void AWindowInFrontThatWasNeverCheckedIsCheckedOnce()
    {
        // The foreground event checked the window being left (10): AttachThreadInput activation,
        // as when a prompt hands focus back, reports the change before GetForegroundWindow does.
        var stale = new KeyboardHook.TargetAuthorization(new IntPtr(10), 20, KeyboardHook.ForegroundCapture.Authorized);
        var pending11 = new KeyboardHook.TargetAuthorization(new IntPtr(11), 21, KeyboardHook.ForegroundCapture.Pending);
        var pending12 = new KeyboardHook.TargetAuthorization(new IntPtr(12), 22, KeyboardHook.ForegroundCapture.Pending);

        Assert.IsTrue(KeyboardHook.NeedsAuthorization(new IntPtr(11), 21, stale), "The window actually in front gets checked.");
        Assert.IsFalse(KeyboardHook.NeedsAuthorization(new IntPtr(11), 21, pending11), "Once, not on every key while the check runs.");
        Assert.IsTrue(KeyboardHook.NeedsAuthorization(new IntPtr(11), 21, pending12), "An older request doesn't hold it up.");
        Assert.IsFalse(KeyboardHook.NeedsAuthorization(new IntPtr(10), 20, stale with { State = KeyboardHook.ForegroundCapture.Refused }), "A refused window isn't asked about again.");
        Assert.IsTrue(KeyboardHook.NeedsAuthorization(new IntPtr(10), 99, stale with { State = KeyboardHook.ForegroundCapture.Refused }), "A recycled handle belonging to a new process is re-checked.");
        Assert.IsFalse(KeyboardHook.NeedsAuthorization(IntPtr.Zero, 0, stale));
    }

    [TestMethod]
    public void WhatWasTypedInAnotherWindowDoesntCarryIntoOneBeingChecked()
    {
        // The foreground event can come while the old window is still in front, and what's typed there stays in the
        // buffer. The first key in the new window, which asks for its check, starts afresh, or "!ab" there and "c " here
        // would erase three characters this window never had.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        var requests = new List<IntPtr>();
        using var hook = new KeyboardHook(store) { RequestAuthorization = requests.Add };

        bool original = WordBoundary.Required;
        try
        {
            WordBoundary.Required = true;
            foreach (char ch in "!ab")
            {
                Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false));
            }

            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(new IntPtr(11), 21));
            CollectionAssert.AreEqual(new[] { new IntPtr(11) }, requests);
            foreach (char ch in "c ")
            {
                Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false), $"'{ch}'");
            }

            Assert.AreEqual(0, hook.Pending.Count);

            // Asked once, not for every key while the check runs, and a trigger typed whole in the new window still counts.
            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(new IntPtr(11), 21));
            Assert.AreEqual(1, requests.Count);
            foreach (char ch in "!abc")
            {
                Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false), $"'{ch}'");
            }

            Assert.IsTrue(hook.ProcessKey(Native.VK_PACKET, ' ', ctrl: false, alt: false, shift: false, win: false));
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion expansion));
            Assert.AreEqual("!abc", expansion.Trigger);
        }
        finally
        {
            WordBoundary.Required = original;
        }
    }

    [TestMethod]
    public void KeysTypedWhileTheWindowInFrontIsCheckedAreKeptButExpandNothing()
    {
        // Windows Terminal raises the foreground event for a new window before showing it, so the event checked the
        // window being left (10), and the first key typed in the new one (11) asked for its check.
        var authorized = new KeyboardHook.TargetAuthorization(new IntPtr(10), 20, KeyboardHook.ForegroundCapture.Authorized);
        var pending = new KeyboardHook.TargetAuthorization(new IntPtr(11), 21, KeyboardHook.ForegroundCapture.Pending);
        var refused = new KeyboardHook.TargetAuthorization(new IntPtr(10), 20, KeyboardHook.ForegroundCapture.Refused);

        Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, KeyboardHook.CaptureFor(new IntPtr(11), 21, pending));
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Authorized, KeyboardHook.CaptureFor(new IntPtr(10), 20, authorized));
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Refused, KeyboardHook.CaptureFor(new IntPtr(10), 20, refused), "A refused window drops its keys.");
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Refused, KeyboardHook.CaptureFor(new IntPtr(11), 21, authorized), "Only a window matching the current authorization keeps keys.");
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Refused, KeyboardHook.CaptureFor(IntPtr.Zero, 0, authorized));
    }

    [TestMethod]
    public void ATriggerTypedFirstInANewWindowExpandsOnceTheWindowPasses()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, ";teecho=echo spaced-out");
        using var hook = new KeyboardHook(store);

        bool original = WordBoundary.Required;
        try
        {
            WordBoundary.Required = true;

            // The ';' is typed while the window is being checked, and the rest once it passed.
            Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ';', ctrl: false, alt: false, shift: false, win: false, mayExpand: false));
            foreach (char ch in "teecho")
            {
                Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false), $"'{ch}'");
            }

            Assert.IsTrue(hook.ProcessKey(Native.VK_PACKET, ' ', ctrl: false, alt: false, shift: false, win: false));
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion expansion));
            Assert.AreEqual(";teecho", expansion.Trigger);

            // Before the check answers, nothing expands: the trigger stays as typed, and the space goes on to the app.
            foreach (char ch in ";teecho ")
            {
                Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false, mayExpand: false), $"'{ch}'");
            }

            Assert.AreEqual(0, hook.Pending.Count);
            Assert.IsFalse(hook.ProcessKey(Native.VK_PACKET, ' ', ctrl: false, alt: false, shift: false, win: false), "What was typed before is gone.");
            Assert.AreEqual(0, hook.Pending.Count);
        }
        finally
        {
            WordBoundary.Required = original;
        }
    }

    [TestMethod]
    public void ClipboardSnapshotZeroesCopiedBytesWhenDisposed()
    {
        byte[] data = [1, 2, 3, 4];
        using (var snapshot = new Clipboard.Snapshot([new ClipboardEntry(ClipboardFormats.CF_UNICODETEXT, data)]))
        {
            Assert.IsFalse(snapshot.IsEmpty);
        }

        CollectionAssert.AreEqual(new byte[data.Length], data);
    }

    [TestMethod]
    [DataRow("Email: {{prompt:address}}", false)]
    [DataRow("Copied: {{clipboard}}", false)]
    [DataRow("Link: {{clipboard:email}}", false)]
    [DataRow("Lookalike: {{clipboard:Link}}", false)]
    [DataRow("Date: {{isodate}}", true)]
    public void RuntimeInputSnippetsAreNotEligibleForUndoRetention(string replacement, bool retainsUndo)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);
        NativeEdit.Operation? capturedEdit = null;
        var work = new PendingExpansion("!x", "!", replacement, IntPtr.Zero, InputGeneration: hook.InputGeneration, SwallowedText: "x");
        var editor = new NativeEdit(
            read: () => new NativeEdit.Snapshot("!", 1, 1),
            select: (_, _) => true,
            eraseSelection: () => true,
            singleLineOnly: false);

        var callbacks = new ExpansionWorker.Callbacks
        {
            Replace = (_, _, _, _, _, _, _, _, _, nativeEdit, _) =>
            {
                capturedEdit = nativeEdit;
                return true;
            },
            IsKeyDown = static _ => false,
            Ask = static (_, _, _) => "value",
            ReadClipboard = static () => "user@example.com",
            Notify = static (_, _) => { },
            NativeEditorFor = _ => editor,
        };

        Assert.IsTrue(ExpansionWorker.TryExpand(hook, work, callbacks));
        Assert.IsNotNull(capturedEdit);
        Assert.AreEqual(retainsUndo, capturedEdit.RecordUndo is not null, replacement);
    }

    [TestMethod]
    public void UnauthorizedTargetIsRejectedBeforeTypingClipboardOrUndoInjection()
    {
        InjectionBackend originalBackend = Injector.Backend;
        int sends = 0;
        uint Send(Native.INPUT[] inputs)
        {
            sends++;
            return (uint)inputs.Length;
        }

        try
        {
            using var guard = new InsertionGuard(() => 0, _ => true);
            Injector.Backend = InjectionBackend.Typing;
            int typingAuthorizationChecks = 0;
            Assert.IsFalse(Injector.ReplaceCore(
                3,
                "typing route",
                new IntPtr(10),
                0,
                guard,
                0,
                FakeTextBox.HeadlessPlatform with
                {
                    CanDrive = _ => ++typingAuthorizationChecks == 1,
                    GetForegroundWindow = () => new IntPtr(10),
                    Dispatch = Send,
                }));
            Assert.AreEqual(2, typingAuthorizationChecks);
            Assert.AreEqual(0, sends);

            Injector.Backend = InjectionBackend.Clipboard;
            int clipboardAuthorizationChecks = 0;
            int pasteAttempts = 0;
            Assert.IsFalse(Injector.ReplaceCore(
                3,
                "clipboard route",
                new IntPtr(10),
                0,
                guard,
                0,
                FakeTextBox.HeadlessPlatform with
                {
                    CanDrive = _ => ++clipboardAuthorizationChecks == 1,
                    GetForegroundWindow = () => new IntPtr(10),
                    TryPaste = (_, _, _, _) =>
                    {
                        pasteAttempts++;
                        return PasteOutcome.RefusedBeforeErase;
                    },
                    Dispatch = Send,
                }));
            Assert.AreEqual(0, pasteAttempts, "Refused before the clipboard is borrowed.");
            Assert.AreEqual(2, clipboardAuthorizationChecks);
            Assert.AreEqual(0, sends);

            // Undo uses Replace as well, so it must pass the same authorization gate.
            Injector.Platform denied = FakeTextBox.HeadlessPlatform with { CanDrive = static _ => false };
            Injector.Backend = InjectionBackend.Typing;
            Assert.IsFalse(Injector.ReplaceCore(5, "original replacement", IntPtr.Zero, 0, guard, 0, denied));

            // Empty replacements can still erase a trigger or move the cursor.
            Assert.IsFalse(Injector.ReplaceCore(3, string.Empty, IntPtr.Zero, 0, guard, 0, denied));
            Assert.IsFalse(Injector.ReplaceCore(0, string.Empty, IntPtr.Zero, 4, guard, 0, denied));
        }
        finally
        {
            Injector.Backend = originalBackend;
        }
    }

    [TestMethod]
    public void EditControlClassDetectionMatchesStandardAndWinFormsEditControls()
    {
        Assert.IsTrue(KeyboardHook.IsEditControlClass("Edit"));
        Assert.IsTrue(KeyboardHook.IsEditControlClass("RichEdit20W"));
        Assert.IsFalse(KeyboardHook.IsEditControlClass("Button"));

        // WinForms text boxes, by class name prefix only.
        Assert.IsTrue(KeyboardHook.IsEditControlClass("WindowsForms10.EDIT.app.0.141b42a_r6_ad1"));
        Assert.IsTrue(KeyboardHook.IsEditControlClass("windowsforms10.edit.app.0.2bf8098_r6_ad1"));
        Assert.IsFalse(KeyboardHook.IsEditControlClass("WindowsForms10.BUTTON.app.0.141b42a_r6_ad1"));
        Assert.IsFalse(KeyboardHook.IsEditControlClass("WindowsForms10.EDITOR"));

        // Not detectable this way, which is why the notice says snippets can still expand there.
        Assert.IsFalse(KeyboardHook.IsEditControlClass("Chrome_RenderWidgetHostHWND"));
    }

    [TestMethod]
    public void CursorMarkerLeavesCleanTextAndCountsSurrogatePairAsTwoDeletes()
    {
        string text = "abc$|$de😀";
        int marker = text.IndexOf("$|$", StringComparison.Ordinal);
        Assert.AreEqual(3, Injector.CountDeletableUnits(text[(marker + 3)..]));
        Assert.AreEqual("abcde😀", text.Remove(marker, 3));
    }

    [TestMethod]
    public void PowerToysSettingsIsNeverATargetButOtherProcessesAre()
    {
        // Expanding inside Settings would rewrite the trigger being typed into the snippet editor.
        Assert.IsTrue(InputTarget.IsPowerToysSettingsImage(@"C:\Program Files\PowerToys\WinUI3Apps\PowerToys.Settings.exe"));
        Assert.IsTrue(InputTarget.IsPowerToysSettingsImage(@"c:\pt\arm64\debug\winui3apps\powertoys.settings.EXE"));
        Assert.IsFalse(InputTarget.IsPowerToysSettingsImage(@"C:\Program Files\PowerToys\PowerToys.exe"));
        Assert.IsFalse(InputTarget.IsPowerToysSettingsImage(@"C:\Windows\System32\notepad.exe"));
        Assert.IsFalse(InputTarget.IsPowerToysSettingsImage(@"C:\Temp\PowerToys.Settings.exe.bak"));
        Assert.IsTrue(InputTarget.IsPowerToysSettingsImage(@"C:\Program Files\PowerToys\WinUI3Apps\PowerToys.TextExpander.Editor.exe"));
        Assert.IsTrue(InputTarget.IsPowerToysSettingsImage(@"C:\pt\POWERTOYS.TEXTEXPANDER.EDITOR.EXE"));
        Assert.IsFalse(InputTarget.IsPowerToysSettingsImage(@"C:\Temp\PowerToys.TextExpander.Editor.exe.bak"));
        Assert.IsFalse(InputTarget.IsPowerToysSettingsImage(null));

        // Reads a real process's image path, the way the foreground check does.
        Assert.IsFalse(InputTarget.CanExpandInProcess(0));
        Assert.AreEqual(InputTarget.ApplyIntegrityCeiling(), InputTarget.CanExpandInProcess((uint)Environment.ProcessId));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AKeyOrClickAfterTheMatchDropsTheExpansionAndLeavesItsSpaceOut(bool click)
    {
        // The worker erased wherever the caret was by then: "Before !abc " and a Left arrow, or a click, that put the
        // caret before the "c" came out as "BeforeEXPANDED c". Dropped, it leaves the space that completed the trigger
        // out too, as the hook swallowed it.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);

        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        bool InputUnchanged() => hook.InputGeneration == work.InputGeneration;

        // Focus changing on its own, as when it comes back after a prompt, moves no caret.
        hook.ForegroundChanged(IntPtr.Zero, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, 0, 0, 0, 0);
        Assert.IsTrue(InputUnchanged());

        if (click)
        {
            hook.Click();
        }
        else
        {
            Assert.IsFalse(hook.ProcessKey(Native.VK_LEFT, 0, ctrl: false, alt: false, shift: false, win: false));
        }

        box.Caret--;
        Assert.IsFalse(InputUnchanged());

        // Nothing is erased, inserted or typed back.
        Assert.IsFalse(ReplaceIn(box, Injector.CountDeletableUnits(work.TypedPrefix), "EXPANDED ", generation: work.InputGeneration));
        Assert.AreEqual("Before !ab|c", box.ToString());

        // Pasting doesn't even borrow the clipboard.
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Clipboard;
            bool pasted = false;
            Assert.IsFalse(Injector.ReplaceCore(
                Injector.CountDeletableUnits(work.TypedPrefix),
                "EXPANDED ",
                IntPtr.Zero,
                0,
                hook.Guard,
                work.InputGeneration,
                box.CreatePlatform() with
                {
                    TryPaste = (_, _, _, _) =>
                    {
                        pasted = true;
                        return PasteOutcome.Pasted;
                    },
                }));
            Assert.IsFalse(pasted);
        }
        finally
        {
            Injector.Backend = original;
        }

        Assert.AreEqual(0, box.Batches.Count, "Nothing sent at all.");
    }

    [TestMethod]
    public void ThePasteGoesOutBetweenTheMarkers()
    {
        // The paste pressed Ctrl, V and let go of Ctrl in separate calls with pauses between them; a key typed in
        // between became Ctrl+A or Ctrl+S, and the paste replaced the whole document or opened Save As. They still go out
        // apart, as Ctrl waits for the target to read the clipboard, but between the markers, where the guard holds the
        // user's keys.
        using var box = new FakeTextBox("Before !abc") { Clipboard = "the user's" };
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Clipboard;
            Assert.IsTrue(Injector.ReplaceCore(
                4,
                "Ab XYZ ",
                IntPtr.Zero,
                4,
                box.Guard,
                box.Hook.InputGeneration,
                box.CreatePlatform()));
        }
        finally
        {
            Injector.Backend = original;
        }

        Assert.AreEqual("Mark | BS | BS | BS | BS | Ctrl-down | V | Ctrl-up | Left Left Left Left | Mark", string.Join(" | ", box.Batches.Select(FakeTextBox.Describe)));
        Assert.AreEqual("Before Ab |XYZ ", box.ToString());
        Assert.AreEqual("the user's", box.Clipboard);
    }

    [TestMethod]
    public void TheWorkerHandsTheInjectorTheGuardAndTheGenerationOfTheMatch()
    {
        // The guard decides when the insertion starts whether a key or click since the match drops it. A key typed
        // before the worker gets to it drops it outright, and nothing is typed back.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);
        using var box = new FakeTextBox(string.Empty, hook);
        NativeEdit nativeEdit = box.CreateNativeEdit();
        var calls = new List<string>();
        var callbacks = new ExpansionWorker.Callbacks
        {
            NativeEditorFor = _ => nativeEdit,
            IsKeyDown = static _ => false,
            Replace = (backspaces, text, _, _, guard, generation, givenBack, fromClipboard, swallowed, edit, _) =>
            {
                calls.Add($"{backspaces} \"{text}\" {guard == hook.Guard} {generation} {edit?.RecordUndo is not null} {givenBack} {fromClipboard} [{swallowed}]");
                edit?.RecordUndo?.Invoke(VerifiedUndo(text));
                return true;
            },
        };

        Assert.IsTrue(Type(hook, "!abc "));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        Assert.IsTrue(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, callbacks));

        Assert.IsTrue(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion undo));
        Assert.IsTrue(ExpansionWorker.TryExpand(hook, undo, callbacks));

        Assert.IsTrue(Type(hook, "!abc "));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion late));
        Assert.IsFalse(hook.ProcessKey(Native.VK_LEFT, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(ExpansionWorker.TryExpand(hook, late with { TargetWindow = IntPtr.Zero }, callbacks));

        Assert.AreEqual($"4 \"EXPANDED \" True {work.InputGeneration} True 1 False [ ], 9 \"!abc \" True {undo.InputGeneration} False 0 False []", string.Join(", ", calls), "Only the space added after the expansion is given back.");
    }

    [TestMethod]
    public void ACaretFarFromTheEndStaysAtTheEnd()
    {
        // A $|$ at the start of a huge snippet took millions of Left presses.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "snippets.json");
        File.WriteAllText(path, SnippetJson.Of("!far=$|$" + new string('x', Injector.MaxCaretMoves)));
        using var store = new SnippetStore(path);
        Assert.AreEqual(1, store.Load().Count);
        using var hook = new KeyboardHook(store);
        using var box = new FakeTextBox(string.Empty, hook);
        NativeEdit nativeEdit = box.CreateNativeEdit();
        var calls = new List<string>();
        var callbacks = new ExpansionWorker.Callbacks
        {
            NativeEditorFor = _ => nativeEdit,
            Replace = (_, _, _, left, _, _, _, _, _, edit, _) =>
            {
                calls.Add($"{left} {edit?.RecordUndo is not null}");
                return true;
            },
        };

        Assert.IsTrue(Type(hook, "!far "));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        Assert.IsTrue(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, callbacks));
        Assert.AreEqual("0 True", calls.Single());
    }

    [TestMethod]
    [DataRow("abcd", false)]
    [DataRow("abcde", true)]
    public void TheSpaceGivenBackDoesntCountTowardTheMinimumLengthToPaste(string replacement, bool pasted)
    {
        // With Automatic and the minimum of 5, a 4-character snippet and the space after it came to 5 and were pasted,
        // though Settings says one-line snippets shorter than that are typed.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=" + replacement);
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

        InjectionBackend backend = Injector.Backend;
        int threshold = Injector.ClipboardThresholdChars;
        bool usedClipboard = false;
        try
        {
            Injector.Backend = InjectionBackend.Auto;
            Injector.ClipboardThresholdChars = 5;
            var callbacks = new ExpansionWorker.Callbacks
            {
                Replace = Into(box, (text, window, send, keepAlive) =>
                {
                    usedClipboard = true;
                    return box.Paste(text, window, send, keepAlive);
                }),
            };
            Assert.IsTrue(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, callbacks));
        }
        finally
        {
            Injector.Backend = backend;
            Injector.ClipboardThresholdChars = threshold;
        }

        Assert.AreEqual(pasted, usedClipboard, replacement);
        Assert.AreEqual($"Before {replacement} |", box.ToString());
    }

    [TestMethod]
    [DataRow("you@example.com", "auto", false, "you@example.com")]
    [DataRow("Hello {{prompt:Name}}", "auto", false, "Hello Ada")]
    [DataRow("echo first-line\necho second-line", "auto", true, "echo first-line\necho second-line")]
    [DataRow("you@example.com", "clipboard", true, "you@example.com")]
    [DataRow("echo first-line\necho second-line", "type", false, "echo first-line\necho second-line")]
    public void WindowsTerminalGetsOneLineTypedSoTheSpaceGivenBackStays(string replacement, string insertion, bool pasted, string inserted)
    {
        // Windows Terminal trims trailing whitespace from a one-line paste, so the space given back after a pasted snippet
        // was lost there. With Automatic, one line is typed instead, after a question's answer too. Lines still paste, so
        // Terminal's multi-line paste warning still guards them, and Always paste and Always type still decide.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=" + replacement);
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

        InjectionBackend original = Injector.Backend;
        int threshold = Injector.ClipboardThresholdChars;
        bool usedClipboard = false;
        var asked = new List<IntPtr>();
        try
        {
            Injector.Backend = InjectionPolicy.ParseBackend(insertion, InjectionBackend.Auto);
            Injector.ClipboardThresholdChars = 5;
            ExpansionWorker.ReplaceText insert = Into(
                box,
                (text, window, send, keepAlive) =>
                {
                    usedClipboard = true;
                    return box.Paste(text, window, send, keepAlive);
                },
                isWindowsTerminal: window =>
                {
                    asked.Add(window);
                    return true;
                });
            Assert.IsTrue(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, new ExpansionWorker.Callbacks { Replace = insert, IsKeyDown = static _ => false, Ask = static (_, _, _) => "Ada" }));
        }
        finally
        {
            Injector.Backend = original;
            Injector.ClipboardThresholdChars = threshold;
        }

        Assert.AreEqual(pasted, usedClipboard, replacement);
        Assert.AreEqual($"Before {inserted} |", box.ToString());
        CollectionAssert.AreEqual(new[] { new IntPtr(1) }, asked, "Asked once, about the window in front.");
    }

    [TestMethod]
    public void TextFromACopyGoesIntoWindowsTerminalAsAPaste()
    {
        // Typed, a Ctrl+O hidden in a copied link ran the line in bash. Terminal filters a paste and brackets it.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=Reply to {{clipboard:email}}");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

        bool usedClipboard = false;
        ExpansionWorker.ReplaceText insert = Into(
            box,
            (text, window, send, keepAlive) =>
            {
                usedClipboard = true;
                return box.Paste(text, window, send, keepAlive);
            },
            isWindowsTerminal: _ => true);
        Assert.IsTrue(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, new ExpansionWorker.Callbacks { Replace = insert, IsKeyDown = static _ => false, ReadClipboard = static () => "Write to you@example.com\u000F" }));

        Assert.IsTrue(usedClipboard);
        Assert.AreEqual("Before Reply to you@example.com |", box.ToString());
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void ControlCharactersAreNotTypedIntoATerminal(bool windowsTerminal, bool console)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);

        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            ExpansionWorker.ReplaceText insert = Into(box, isWindowsTerminal: _ => windowsTerminal, isConsole: _ => console);
            Assert.IsTrue(insert(0, "echo \u001B[2Jhi\u000F\u007F\u0085 there", IntPtr.Zero, 0, box.Guard, hook.InputGeneration, 0, fromClipboard: false, swallowed: string.Empty, nativeEdit: null, onUndoRefused: null));
            Assert.AreEqual("Before echo [2Jhi there|", box.ToString());

            // Anywhere else, the snippet goes in as written.
            box = new FakeTextBox("Before ", hook);
            insert = Into(box);
            Assert.IsTrue(insert(0, "a\u000Fb", IntPtr.Zero, 0, box.Guard, hook.InputGeneration, 0, fromClipboard: false, swallowed: string.Empty, nativeEdit: null, onUndoRefused: null));
            Assert.AreEqual("Before a\u000Fb|", box.ToString());
        }
        finally
        {
            Injector.Backend = original;
        }
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void LinesATerminalCantGetAsAPasteAreNotTyped(bool windowsTerminal, bool console)
    {
        // Typed, each line would run as it went in, past the warning Terminal shows for a paste with lines. Nothing is
        // erased, the space the hook swallowed goes back, and a notice says why.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=cd ~/project\nrm -rf build");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        Assert.AreEqual("Before !abc|", box.ToString(), "The hook swallowed the space.");

        var refused = new List<(IntPtr Window, bool AlwaysType)>();
        ExpansionWorker.ReplaceText insert = Into(
            box,
            (_, _, _, _) => PasteOutcome.RefusedBeforeErase,
            isWindowsTerminal: _ => windowsTerminal,
            isConsole: _ => console,
            refused: (window, alwaysType) => refused.Add((window, alwaysType)));
        Assert.IsFalse(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, new ExpansionWorker.Callbacks { Replace = insert, IsKeyDown = static _ => false }));

        Assert.AreEqual("Before !abc |", box.ToString());
        CollectionAssert.AreEqual(new[] { (new IntPtr(1), false) }, refused, "The notice says the clipboard couldn't be used.");

        // One line still falls back to typing there.
        box = new FakeTextBox("Before ", hook);
        insert = Into(box, (_, _, _, _) => PasteOutcome.RefusedBeforeErase, isWindowsTerminal: _ => windowsTerminal, isConsole: _ => console);
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Clipboard;
            Assert.IsTrue(insert(0, "git status", IntPtr.Zero, 0, box.Guard, hook.InputGeneration, 0, fromClipboard: false, swallowed: string.Empty, nativeEdit: null, onUndoRefused: null));
        }
        finally
        {
            Injector.Backend = original;
        }

        Assert.AreEqual("Before git status|", box.ToString());
    }

    [TestMethod]
    [DataRow(false, true, "!abc", "Before !abc|")]
    [DataRow(true, false, "!abc ", "Before !abc |")]
    [DataRow(true, true, "!abc ", "Before !abc |")]
    public void ARefusedSnippetLeavesTheTriggerAsTypedInEveryMode(bool wordMode, bool keepSpace, string typed, string expected)
    {
        // Nothing goes in, so the key the hook swallowed goes back: the trigger's last character without word mode, and
        // the space after it too when the space doesn't stay after a snippet. Only the space kept after one went back.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=cd ~/project\nrm -rf build");
        using var hook = new KeyboardHook(store);
        bool required = WordBoundary.Required;
        bool keep = WordBoundary.KeepTerminator;
        InjectionBackend backend = Injector.Backend;
        try
        {
            WordBoundary.Required = wordMode;
            WordBoundary.KeepTerminator = keepSpace;
            Injector.Backend = InjectionBackend.Auto;
            var box = new FakeTextBox("Before ", hook);
            TypeInto(hook, box, typed);
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

            var refused = new List<(IntPtr Window, bool AlwaysType)>();
            ExpansionWorker.ReplaceText insert = Into(
                box,
                (_, _, _, _) => PasteOutcome.RefusedBeforeErase,
                isWindowsTerminal: _ => true,
                refused: (window, alwaysType) => refused.Add((window, alwaysType)));
            Assert.IsFalse(ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, new ExpansionWorker.Callbacks { Replace = insert, IsKeyDown = static _ => false }));
            Assert.AreEqual(expected, box.ToString());
            Assert.AreEqual(1, refused.Count, "The notice says why.");
        }
        finally
        {
            WordBoundary.Required = required;
            WordBoundary.KeepTerminator = keep;
            Injector.Backend = backend;
        }
    }

    [TestMethod]
    [DataRow("type", "Hi,\n{{clipboard:email}}", "Before !abc |", true)]
    [DataRow("type", "cd ~/project\nls", "Before cd ~/project\nls |", false)]
    [DataRow("auto", "Hi,\n{{clipboard:email}}", "Before Hi,\nyou@example.com |", false)]
    [DataRow("auto", "cd ~/project\nls", "Before cd ~/project\nls |", false)]
    public void AlwaysTypeKeepsLinesWithCopiedTextOutOfATerminal(string insertion, string replacement, string expected, bool refusal)
    {
        // Typed, each line runs as it goes in, and a copy can hide a command. With Always type, lines that hold copied text
        // aren't typed into a terminal: nothing is erased, the space the hook swallowed goes back, and a notice says why.
        // Lines the user wrote type as the setting says, and Automatic pastes both, so the terminal's paste filter applies.
        foreach ((bool windowsTerminal, bool console) in new[] { (true, false), (false, true) })
        {
            using ScratchDirectory scratch = ScratchDirectory.Create();
            using SnippetStore store = LoadStore(scratch, "!abc=" + replacement);
            using var hook = new KeyboardHook(store);
            var box = new FakeTextBox("Before ", hook);
            TypeInto(hook, box, "!abc ");
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

            InjectionBackend original = Injector.Backend;
            bool usedClipboard = false;
            var refused = new List<(IntPtr Window, bool AlwaysType)>();
            try
            {
                Injector.Backend = InjectionPolicy.ParseBackend(insertion, InjectionBackend.Auto);
                ExpansionWorker.ReplaceText insert = Into(
                    box,
                    (text, window, send, keepAlive) =>
                    {
                        usedClipboard = true;
                        return box.Paste(text, window, send, keepAlive);
                    },
                    isWindowsTerminal: _ => windowsTerminal,
                    isConsole: _ => console,
                    refused: (window, alwaysType) => refused.Add((window, alwaysType)));
                Assert.AreEqual(!refusal, ExpansionWorker.TryExpand(hook, work with { TargetWindow = IntPtr.Zero }, new ExpansionWorker.Callbacks { Replace = insert, IsKeyDown = static _ => false, ReadClipboard = static () => "Write to you@example.com" }));
            }
            finally
            {
                Injector.Backend = original;
            }

            string where = windowsTerminal ? "Windows Terminal" : "the console";
            Assert.AreEqual(expected, box.ToString(), where);
            Assert.AreEqual(insertion == "auto", usedClipboard, where);
            CollectionAssert.AreEqual(refusal ? new[] { (new IntPtr(1), true) } : Array.Empty<(IntPtr, bool)>(), refused, where);
        }
    }

    [TestMethod]
    public void OnlyAModifierPressedBeforeTheInsertionStartsLetsItGoAhead()
    {
        // Shift or Ctrl on their own, even remapped and so not matched, move no caret; any other key may.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);
        Assert.IsTrue(Type(hook, "!abc "));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));

        bool GoesAhead()
        {
            Native.KBDLLHOOKSTRUCT marker = FakeTextBox.Marker(hook.Guard.Begin(work.InputGeneration, new IntPtr(1)));
            Assert.IsTrue(hook.Guard.Swallows(marker));
            bool committed = hook.Guard.AwaitStart();
            Assert.IsTrue(hook.Guard.Swallows(marker));
            hook.Guard.AwaitEnd(markerSent: true, []);
            return committed;
        }

        Assert.IsFalse(hook.ProcessKey(Native.VK_LSHIFT, 0, ctrl: false, alt: false, shift: false, win: false));
        hook.UnmatchedKey(Native.VK_RCONTROL);
        Assert.IsTrue(GoesAhead());

        Assert.IsFalse(hook.ProcessKey(Native.VK_LEFT, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsFalse(GoesAhead());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AKeyOrClickReachingTheTargetWhileAPromptIsOpenCancelsTheQueuedExpansion(bool click)
    {
        // The prompt suspends the hook, which then let every key and click pass unseen: a key typed into the
        // target before the prompt took focus, or a click there while it was open, moved the caret, and after
        // OK the Backspaces deleted other text.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=Dear {{prompt:Name}}");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);

        TypeInto(hook, box, "!abc ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        bool InputUnchanged() => hook.InputGeneration == work.InputGeneration;

        hook.SuspendFor(new IntPtr(10));

        // Answering the prompt changes nothing: typing and clicking in it or in another app (to copy the answer
        // from a browser, say), a modifier pressed in the target, and focus going to the prompt and back.
        hook.KeyWhileSuspended(Native.VK_PACKET, reachesTarget: false);
        hook.KeyWhileSuspended(Native.VK_RETURN, reachesTarget: false);
        hook.ClickWhileSuspended(reachesTarget: false);
        hook.KeyWhileSuspended(Native.VK_LCONTROL, reachesTarget: true);
        hook.ForegroundChanged(IntPtr.Zero, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, 0, 0, 0, 0);
        Assert.IsTrue(InputUnchanged());

        if (click)
        {
            hook.ClickWhileSuspended(reachesTarget: true);
        }
        else
        {
            hook.KeyWhileSuspended(Native.VK_LEFT, reachesTarget: true);
        }

        box.Caret--;
        Assert.IsFalse(InputUnchanged());

        hook.Suspended = false;
        Assert.IsFalse(ReplaceIn(box, Injector.CountDeletableUnits(work.TypedPrefix), "Dear team ", generation: work.InputGeneration));
        Assert.AreEqual("Before !ab|c", box.ToString(), "Nothing erased or inserted.");
    }

    [TestMethod]
    public void WhileAPromptIsOpenOnlyInputReachingTheTargetCounts()
    {
        // Every key and click outside the engine counted, so copying the answer from a browser, or picking it
        // from Win+V or the emoji panel, dropped the expansion.
        var target = new IntPtr(10);
        var prompt = new IntPtr(11);
        var browser = new IntPtr(12);
        bool IsOurs(IntPtr window) => window == prompt;

        Assert.IsTrue(KeyboardHook.ReachesTarget(target, target, IsOurs));
        Assert.IsFalse(KeyboardHook.ReachesTarget(browser, target, IsOurs));
        Assert.IsFalse(KeyboardHook.ReachesTarget(prompt, target, IsOurs));
        Assert.IsFalse(KeyboardHook.ReachesTarget(IntPtr.Zero, target, IsOurs));

        // With the target unknown, any window but ours might be it.
        Assert.IsTrue(KeyboardHook.ReachesTarget(browser, IntPtr.Zero, IsOurs));
        Assert.IsTrue(KeyboardHook.ReachesTarget(IntPtr.Zero, IntPtr.Zero, IsOurs), "No window counts as another app's.");
        Assert.IsFalse(KeyboardHook.ReachesTarget(prompt, IntPtr.Zero, IsOurs));
    }

    [TestMethod]
    [DataRow("{{prompt:First name}}", true, true, "!hello ")]
    [DataRow("{{prompt?:First name}}", true, true, "!hello ")]
    [DataRow("{{prompt:First name}}", true, false, "!hello ")]
    [DataRow("{{prompt?:First name}}", false, true, "!hello")]
    public void CancellingAQuestionCancelsTheWholeSnippet(string question, bool wordMode, bool keepTerminator, string typed)
    {
        // Esc, Cancel or the close button left that spot blank and asked the next question, so "Hi , thanks for reaching
        // out!" went in. Now nothing more is asked, nothing is erased or inserted, and the keystroke the hook swallowed,
        // the space or the trigger's last character, goes back. A key typed right after lands after it.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!hello=Hi " + question + ", thanks for reaching out! {{prompt:Team}}");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        ExpansionWorker.ReplaceText insert = Into(box);
        var asked = new List<string>();
        var calls = new List<string>();

        bool originalWordMode = WordBoundary.Required;
        bool originalKeep = WordBoundary.KeepTerminator;
        try
        {
            WordBoundary.Required = wordMode;
            WordBoundary.KeepTerminator = keepTerminator;
            TypeInto(hook, box, typed);
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
            Assert.AreEqual("Before " + typed[..^1] + "|", box.ToString(), "The hook swallowed the last keystroke.");

            Assert.IsFalse(ExpansionWorker.TryExpand(
                hook,
                work with { TargetWindow = IntPtr.Zero },
                new ExpansionWorker.Callbacks
                {
                    Replace = (backspaces, text, target, left, guard, generation, givenBack, fromClipboard, swallowed, nativeEdit, onUndoRefused) =>
                    {
                        calls.Add($"{backspaces} \"{text}\" {nativeEdit?.RecordUndo is null} {givenBack}");

                        // Typed right after Esc: held, so it lands after the keystroke given back.
                        box.UserTypes("x");
                        return insert(backspaces, text, target, left, guard, generation, givenBack, fromClipboard, swallowed, nativeEdit, onUndoRefused);
                    },
                    IsKeyDown = static _ => false,
                    Ask = (request, _, _) =>
                    {
                        asked.Add(request.Label);
                        return null;
                    },
                }));
        }
        finally
        {
            WordBoundary.Required = originalWordMode;
            WordBoundary.KeepTerminator = originalKeep;
        }

        Assert.AreEqual("First name", string.Join(" | ", asked), "Nothing more is asked.");
        Assert.AreEqual($"0 \"{typed[^1]}\" True 1", calls.Single(), "Nothing is erased, the swallowed keystroke goes back, and there's no undo.");
        Assert.AreEqual("Before " + typed + "x|", box.ToString(), "What was typed reads as typed, then the key typed after.");
    }

    [TestMethod]
    public void CancellingWhileAModifierIsStillDownGivesNothingBack()
    {
        // Alt still held a second after Alt+F4 closed the question: the keystroke given back would go out with Alt let go
        // and pressed again around it, so letting go of Alt would then open the app's menu. It's dropped instead.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!hello=Hi {{prompt:First name}}, thanks for reaching out!");
        using var hook = new KeyboardHook(store);
        var box = new FakeTextBox("Before ", hook);
        TypeInto(hook, box, "!hello ");
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        int calls = 0;

        Assert.IsFalse(ExpansionWorker.TryExpand(
            hook,
            work with { TargetWindow = IntPtr.Zero },
            new ExpansionWorker.Callbacks
            {
                Replace = (_, _, _, _, _, _, _, _, _, _, _) => ++calls > 0,
                IsKeyDown = static vk => vk == Native.VK_MENU,
                Ask = static (_, _, _) => null,
            }));

        Assert.AreEqual(0, calls, "Nothing goes back while Alt is down.");
        Assert.AreEqual("Before !hello|", box.ToString());
    }

    [TestMethod]
    public void SeveralMatchesAskAndThePickIsNeverKeptForUndo()
    {
        var offered = new List<string>();
        Action? hold = null;
        List<string> calls = ExpandWithChoices(
            "!track=Track it: {{clipboard:link}}",
            "!track ",
            "Docs https://example.com/docs and https://example.com/faq.",
            ask: (_, _, _) => throw new AssertFailedException("Nothing is asked."),
            choose: (choice, _, accepted) =>
            {
                offered.AddRange(choice.Options);
                hold = accepted;
                return choice.Options[1];
            },
            out bool expanded);

        Assert.IsTrue(expanded);
        Assert.AreEqual("https://example.com/docs|https://example.com/faq", string.Join("|", offered));
        Assert.IsNotNull(hold, "The only window is the last, so keys typed once it's answered are held for after the snippet.");
        Assert.AreEqual("6 \"Track it: https://example.com/faq \" undo:False back:1", calls.Single());
    }

    [TestMethod]
    public void CancellingAChoiceCancelsTheWholeSnippet()
    {
        List<string> calls = ExpandWithChoices(
            "!track=Track it: {{clipboard:link}}",
            "!track ",
            "https://example.com/a https://example.com/b",
            ask: (_, _, _) => throw new AssertFailedException("Nothing is asked."),
            choose: (_, _, _) => null,
            out bool expanded);

        Assert.IsFalse(expanded);
        Assert.AreEqual("0 \" \" undo:False back:1", calls.Single(), "Nothing is erased or inserted, and the space the hook swallowed goes back.");
    }

    [TestMethod]
    public void AnEmptySpotIsToldOnlyOnceTheSnippetIsAllIn()
    {
        // No email address and no phone number in the copy: both spots stay empty, the rest goes in, and then one notice
        // says why, after the insertion and its guard are done.
        List<string> calls = ExpandWithChoices(
            "!mail=Mail {{clipboard:email}}, call {{clipboard:phone}}, track {{clipboard:link}}",
            "!mail ",
            "Order 1042 shipped: https://example.com/track/1042",
            ask: (_, _, _) => throw new AssertFailedException("Nothing is asked."),
            choose: (_, _, _) => throw new AssertFailedException("Nothing is chosen."),
            out bool expanded);

        Assert.IsTrue(expanded);
        Assert.AreEqual(
            "5 \"Mail , call , track https://example.com/track/1042 \" undo:False back:1 | notice Email:NotFound,Phone:NotFound",
            string.Join(" | ", calls));

        // From clipboard history, which is off.
        calls = ExpandWithChoices("!mail=Mail {{clipboard:pick:email}}", "!mail ", "you@example.com", (_, _, _) => null, (_, _, _) => null, out expanded, () => ClipboardHistory.TurnedOff);
        Assert.IsTrue(expanded);
        Assert.AreEqual("notice Email:HistoryOff", calls[^1]);
    }

    [TestMethod]
    public void NothingIsToldWhenTheSnippetDidNotGoInOrNothingWasLeftEmpty()
    {
        List<string> calls = ExpandWithChoices("!mail=Mail {{clipboard:email}}", "!mail ", "Order 1042", (_, _, _) => null, (_, _, _) => null, out bool expanded, inserts: false);
        Assert.IsFalse(expanded);
        Assert.AreEqual(1, calls.Count, "The insertion didn't go through, so there's no snippet to tell about.");

        calls = ExpandWithChoices("!mail=Mail {{clipboard:email}} {{clipboard:link}}", "!mail ", "https://example.com/a https://example.com/b", (_, _, _) => null, (_, _, _) => null, out expanded);
        Assert.IsFalse(expanded, "Cancelled at the choice.");
        Assert.AreEqual("0 \" \" undo:False back:1", calls.Single(), "Only the keystroke the hook swallowed goes back.");

        calls = ExpandWithChoices("!mail=Mail {{clipboard:email}}", "!mail ", "Write to you@example.com", (_, _, _) => null, (_, _, _) => null, out expanded);
        Assert.IsTrue(expanded);
        Assert.AreEqual("5 \"Mail you@example.com \" undo:False back:1", calls.Single());
    }

    [TestMethod]
    public void TheUsersKeysAndClicksFadeANoticeButTheEnginesOwnInputDoesNot()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=Expanded");
        int input = 0;
        using var hook = new KeyboardHook(store) { UserInput = () => input++ };

        Assert.IsFalse(hook.OnKeyEvent(FakeTextBox.UserKey('a', up: false), Native.WM_KEYDOWN));
        Assert.AreEqual(1, input);
        Assert.IsFalse(hook.OnKeyEvent(FakeTextBox.UserKey('a', up: true), 0x0101), "WM_KEYUP");
        Assert.AreEqual(1, input, "A key coming up isn't another key.");
        Assert.IsFalse(hook.OnKeyEvent(FakeTextBox.UserVk(Native.VK_SHIFT, up: false) with { DwExtraInfo = KeyboardHook.InjectionSignature }, Native.WM_KEYDOWN));
        Assert.AreEqual(1, input, "The engine's own keys aren't the user's.");
    }

    [TestMethod]
    public void AClickOnTheNoticeOnlyTakesItDown()
    {
        // A click on the notice doesn't move the caret, but it was taken for one that can: what was typed was dropped, with
        // Ctrl+Z, and an insertion under way stopped.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=Expanded");
        int input = 0;
        var onNotice = new Native.POINT { X = 40, Y = 40 };
        using var hook = new KeyboardHook(store) { UserInput = () => input++, IsOnNotice = point => point.X == onNotice.X && point.Y == onNotice.Y };

        Assert.IsFalse(Type(hook, "!ab"));
        long generation = hook.InputGeneration;
        hook.OnButtonDown(onNotice);
        Assert.AreEqual(1, input, "The notice still starts to fade.");
        Assert.AreEqual(generation, hook.InputGeneration, "Nothing under way stops.");
        Assert.IsTrue(Type(hook, "c "), "What was typed still counts.");

        Assert.IsFalse(Type(hook, "!ab"));
        hook.OnButtonDown(new Native.POINT { X = 400, Y = 400 });
        Assert.IsFalse(Type(hook, "c "), "A click anywhere else can move the caret.");
    }

    [TestMethod]
    public unsafe void AClickIsReadFromTheHookDataWithoutAllocating()
    {
        // Every click on the machine goes through the mouse hook, which used to box each point it read.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=Expanded");
        var points = new List<(int X, int Y)>();
        bool record = true;
        using var hook = new KeyboardHook(store)
        {
            UserInput = static () => { },
            IsOnNotice = point =>
            {
                if (record)
                {
                    points.Add((point.X, point.Y));
                }

                return false;
            },
        };

        // MSLLHOOKSTRUCT: the point, then mouseData, flags, time and dwExtraInfo.
        long* data = stackalloc long[4];
        *(Native.POINT*)data = new Native.POINT { X = -1200, Y = 345 };
        data[1] = 0x0000_0001_0000_0000;

        Assert.IsFalse(Type(hook, "!ab"));
        hook.OnMouseEvent(0x0200 /* WM_MOUSEMOVE */, (IntPtr)data);
        Assert.AreEqual(0, points.Count, "Moving the mouse does not change text.");
        Assert.IsTrue(Type(hook, "c "), "What was typed still counts.");

        Assert.IsFalse(Type(hook, "!ab"));
        long generation = hook.InputGeneration;
        hook.OnMouseEvent(Native.WM_MOUSEWHEEL, (IntPtr)data);
        Assert.AreEqual(0, points.Count, "The wheel does not use the click-on-notice exception.");
        Assert.IsTrue(hook.InputGeneration > generation);
        Assert.IsFalse(Type(hook, "c "), "A wheel can replace text in an editable ComboBox.");

        Assert.IsFalse(Type(hook, "!ab"));
        hook.OnMouseEvent(Native.WM_LBUTTONDOWN, (IntPtr)data);
        CollectionAssert.AreEqual(new List<(int X, int Y)> { (-1200, 345) }, points);
        Assert.IsFalse(Type(hook, "c "), "A click can move the caret.");

        record = false;
        hook.OnMouseEvent(Native.WM_RBUTTONDOWN, (IntPtr)data);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            hook.OnMouseEvent(Native.WM_LBUTTONDOWN, (IntPtr)data);
        }

        Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [TestMethod]
    [DataRow("https://example.com/a https://example.com/b", "question:False choice:True")]
    [DataRow("https://example.com/a", "question:False")]
    public void AfterAQuestionOnlyTheLastWindowHoldsKeys(string copied, string windows)
    {
        // The question doesn't hold keys, since a choice may follow it and must get them. A choice that isn't needed,
        // with one link, leaves the engine to hold once the snippet is worked out.
        var shown = new List<string>();
        List<string> calls = ExpandWithChoices(
            "!ask={{prompt:Name}}: {{clipboard:link}}",
            "!ask ",
            copied,
            ask: (_, _, accepted) =>
            {
                shown.Add($"question:{accepted is not null}");
                return "Sam";
            },
            choose: (choice, _, accepted) =>
            {
                shown.Add($"choice:{accepted is not null}");
                return choice.Options[0];
            },
            out bool expanded);

        Assert.IsTrue(expanded);
        Assert.AreEqual(windows, string.Join(" ", shown));
        Assert.AreEqual("4 \"Sam: https://example.com/a \" undo:False back:1", calls.Single());
    }

    /// <summary>
    /// Types <paramref name="typed"/> to fire <paramref name="snippet"/>, waiting for a space, and expands it with
    /// <paramref name="copied"/> on the clipboard. Returns each insertion: what it erased and typed, whether it's kept for
    /// undo, and how many keystrokes it gave back, then any notice of spots left empty, which comes after.
    /// </summary>
    private static List<string> ExpandWithChoices(
        string snippet,
        string typed,
        string copied,
        Func<PromptRequest, IntPtr, Action?, string?> ask,
        Func<ClipboardChoice, IntPtr, Action?, string?> choose,
        out bool expanded,
        Func<ClipboardHistory>? history = null,
        bool inserts = true)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, snippet);
        using var hook = new KeyboardHook(store);
        var calls = new List<string>();
        bool originalWordMode = WordBoundary.Required;
        bool originalKeep = WordBoundary.KeepTerminator;
        try
        {
            WordBoundary.Required = true;
            WordBoundary.KeepTerminator = true;
            Assert.IsTrue(Type(hook, typed));
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
            using var box = new FakeTextBox(string.Empty, hook);
            NativeEdit nativeEdit = box.CreateNativeEdit();
            expanded = ExpansionWorker.TryExpand(
                hook,
                work with { TargetWindow = IntPtr.Zero },
                new ExpansionWorker.Callbacks
                {
                    NativeEditorFor = _ => nativeEdit,
                    Replace = (backspaces, text, _, _, _, _, givenBack, _, _, edit, _) =>
                    {
                        calls.Add($"{backspaces} \"{text}\" undo:{edit?.RecordUndo is not null} back:{givenBack}");
                        return inserts;
                    },
                    IsKeyDown = static _ => false,
                    Ask = ask,
                    Choose = choose,
                    ReadClipboard = () => copied,
                    ReadHistory = history ?? (() => ClipboardHistory.TurnedOff),
                    Notify = (_, gaps) => calls.Add("notice " + string.Join(",", gaps.Select(gap => $"{gap.Part}:{gap.Reason}"))),
                });
        }
        finally
        {
            WordBoundary.Required = originalWordMode;
            WordBoundary.KeepTerminator = originalKeep;
        }

        return calls;
    }

    [TestMethod]
    public void ARemapThatIsNotMatchedStillCountsAsInput()
    {
        // With remaps not counting as typing, they were dropped like the engine's own input: "!si", Caps Lock
        // remapped to Home, then "g" still completed "!sig", and its Backspaces erased text at the line start.
        const uint home = 0x24;
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!sig=Best regards");
        using var hook = new KeyboardHook(store);

        bool original = HostInputTags.AcceptRemappedInput;
        try
        {
            HostInputTags.AcceptRemappedInput = false;
            Assert.AreEqual(HostInputKind.Unmatched, HostInputTags.Classify(new IntPtr(0x11), KeyboardHook.InjectionSignature));

            Assert.IsFalse(Type(hook, "!si"));
            long before = hook.InputGeneration;
            hook.UnmatchedKey(home);
            Assert.AreNotEqual(before, hook.InputGeneration);
            _ = Type(hook, "g ");
            Assert.AreEqual(0, hook.Pending.Count, "\"!si\" is no longer in front of the caret.");

            // A remapped modifier moves no caret.
            Assert.IsFalse(Type(hook, "!si"));
            before = hook.InputGeneration;
            hook.UnmatchedKey(Native.VK_RSHIFT);
            Assert.AreEqual(before, hook.InputGeneration);
            _ = Type(hook, "g ");
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion expansion));
            Assert.AreEqual("!sig", expansion.Trigger);
        }
        finally
        {
            HostInputTags.AcceptRemappedInput = original;
        }
    }

    [TestMethod]
    public void TheCaretIsCheckedAgainRightBeforeTheFirstBackspace()
    {
        // Borrowing the clipboard and the pause before backspacing both leave time for a key press. The hook has the
        // last word when the insertion starts; asked first, the same question saves sending anything.
        long generation = 0;
        using var guard = new InsertionGuard(() => generation, _ => true);
        InjectionBackend originalBackend = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            int sends = 0;
            Assert.IsFalse(Injector.ReplaceCore(
                3,
                "replacement",
                IntPtr.Zero,
                0,
                guard,
                0,
                FakeTextBox.HeadlessPlatform with
                {
                    Dispatch = inputs =>
                    {
                        sends++;
                        return (uint)inputs.Length;
                    },
                    Sleep = _ => generation++,
                }));
            Assert.AreEqual(1, generation, "A key pressed during the pause before backspacing.");
            Assert.AreEqual(0, sends);
        }
        finally
        {
            Injector.Backend = originalBackend;
        }
    }

    [TestMethod]
    [DataRow(Native.VK_LCONTROL, true, false, false, false, false)]
    [DataRow(Native.VK_LMENU, false, true, false, false, false)]
    [DataRow(Native.VK_RMENU, true, true, false, false, false)]
    [DataRow(Native.VK_LWIN, false, false, false, true, false)]
    [DataRow(Native.VK_LSHIFT, false, false, true, false, true)]
    [DataRow(0, false, false, false, false, true)]
    public void OnlyAPlainOrShiftedBackspaceIsTakenAsDeletingOneCharacter(int modifier, bool ctrl, bool alt, bool shift, bool win, bool stillExpands)
    {
        // Ctrl+Backspace deletes the whole word. The hook dropped one character, so "!abc",
        // Ctrl+Backspace and "c " still expanded a trigger no longer behind the caret.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);

        Assert.IsFalse(Type(hook, "!abc"));
        if (modifier != 0)
        {
            Assert.IsFalse(hook.ProcessKey((uint)modifier, 0, ctrl: false, alt: false, shift: false, win: false));
        }

        Assert.IsFalse(hook.ProcessKey(Native.VK_BACK, 0, ctrl, alt, shift, win));
        Assert.AreEqual(stillExpands, Type(hook, "c "));
        Assert.AreEqual(stillExpands ? 1 : 0, hook.Pending.Count);
    }

    [TestMethod]
    [DataRow(true, "!ABC ", "!ABC")]
    [DataRow(false, "!ABC", "!AB")]
    public void UndoPutsBackTheCapitalizationThatWasTyped(bool wordMode, string typed, string erased)
    {
        // With matching that ignores case, Ctrl+Z after "!ABC " typed the saved "!abc " instead.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED", caseSensitive: false);
        using var hook = new KeyboardHook(store);

        bool original = WordBoundary.Required;
        try
        {
            WordBoundary.Required = wordMode;
            Assert.IsTrue(Type(hook, typed));
        }
        finally
        {
            WordBoundary.Required = original;
        }

        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
        Assert.AreEqual("!abc", work.Trigger, "Matched against the saved trigger.");
        Assert.AreEqual(erased, work.TypedPrefix);
        Assert.AreEqual(typed, work.TypedText);

        // The worker keeps what was typed for undo, and Ctrl+Z types it back.
        Assert.IsTrue(hook.RecordExpansion(work.TypedText ?? work.Trigger, "EXPANDED", IntPtr.Zero, work.InputGeneration, VerifiedUndo("EXPANDED")));
        Assert.IsFalse(hook.ProcessKey(Native.VK_LCONTROL, 0, ctrl: false, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.ProcessKey(Native.VK_Z, 0, ctrl: true, alt: false, shift: false, win: false));
        Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion undo));
        Assert.AreEqual(typed, undo.Trigger);
    }

    [TestMethod]
    public void SwallowedUndoForwardsCtrlZOnVerificationFailureAndModifierTimeout()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using SnippetStore store = LoadStore(scratch, "!abc=EXPANDED");
        using var hook = new KeyboardHook(store);
        using var box = new FakeTextBox("MODIFIED", hook);
        NativeEdit nativeEdit = box.CreateNativeEdit();
        var undo = new PendingExpansion(
            "!abc ",
            string.Empty,
            "EXPANDED ",
            IntPtr.Zero,
            IsUndo: true,
            InputGeneration: hook.InputGeneration,
            VerifiedUndo: VerifiedUndo("EXPANDED "));

        // Verification failure before editing (document hash mismatch) forwards Ctrl+Z to the app.
        int forwarded = 0;
        Assert.IsFalse(ExpansionWorker.TryExpand(
            hook,
            undo,
            new ExpansionWorker.Callbacks
            {
                NativeEditorFor = _ => nativeEdit,
                Replace = box.CreateReplace(),
                IsKeyDown = static _ => false,
                ForwardUndo = () => forwarded++,
            }));
        Assert.AreEqual(1, forwarded);

        // Modifier-release timeout forwards Ctrl+Z instead of silently dropping it.
        Assert.IsFalse(ExpansionWorker.TryExpand(
            hook,
            undo,
            new ExpansionWorker.Callbacks
            {
                NativeEditorFor = _ => nativeEdit,
                Replace = (_, _, _, _, _, _, _, _, _, _, _) => true,
                IsKeyDown = static vk => vk == Native.VK_CONTROL,
                ForwardUndo = () => forwarded++,
            }));
        Assert.AreEqual(2, forwarded);

        // New user input since Ctrl+Z prevents forwarding a delayed Ctrl+Z.
        hook.Click();
        Assert.IsFalse(ExpansionWorker.TryExpand(
            hook,
            undo,
            new ExpansionWorker.Callbacks
            {
                NativeEditorFor = _ => nativeEdit,
                Replace = box.CreateReplace(),
                IsKeyDown = static _ => false,
                ForwardUndo = () => forwarded++,
            }));
        Assert.AreEqual(2, forwarded);
    }

    [TestMethod]
    public void ForwardUndoChordMatchesCurrentModifierStateAndGuardsTarget()
    {
        var batches = new List<Native.INPUT[]>();
        uint Capture(Native.INPUT[] inputs)
        {
            batches.Add([.. inputs]);
            return (uint)inputs.Length;
        }

        // Modifiers already released (verification failure): send full Ctrl+Z chord tagged with InjectionSignature.
        Assert.IsTrue(Injector.ForwardUndoChord(
            new IntPtr(10),
            IntPtr.Zero,
            isKeyDown: static _ => false,
            canDrive: static _ => true,
            getForegroundWindow: static () => new IntPtr(10),
            focusUnchanged: static () => true,
            dispatch: Capture));
        Assert.AreEqual("Ctrl-down Z Ctrl-up", FakeTextBox.Describe(batches.Single()));
        Assert.IsTrue(batches[0].All(input => input.U.Ki.DwExtraInfo == KeyboardHook.InjectionSignature));

        // Only Ctrl still held (modifier-release timeout): send Z alone so Ctrl remains physically held.
        batches.Clear();
        Assert.IsTrue(Injector.ForwardUndoChord(
            new IntPtr(10),
            IntPtr.Zero,
            isKeyDown: static vk => vk == Native.VK_CONTROL,
            canDrive: static _ => true,
            getForegroundWindow: static () => new IntPtr(10),
            focusUnchanged: static () => true,
            dispatch: Capture));
        Assert.AreEqual("Z", FakeTextBox.Describe(batches.Single()));

        // Never forward when Shift, Alt, or Win is held, or when another window is in front.
        batches.Clear();
        Assert.IsFalse(Injector.ForwardUndoChord(
            new IntPtr(10),
            IntPtr.Zero,
            isKeyDown: static vk => vk is Native.VK_CONTROL or Native.VK_SHIFT,
            canDrive: static _ => true,
            getForegroundWindow: static () => new IntPtr(10),
            focusUnchanged: static () => true,
            dispatch: Capture));
        Assert.IsFalse(Injector.ForwardUndoChord(
            new IntPtr(10),
            IntPtr.Zero,
            isKeyDown: static _ => false,
            canDrive: static _ => true,
            getForegroundWindow: static () => new IntPtr(11),
            focusUnchanged: static () => true,
            dispatch: Capture));
        Assert.AreEqual(0, batches.Count);
    }

    [TestMethod]
    public void SessionEndMessageRequestsImmediateQuitOnlyWhenSessionIsEnding()
    {
        const uint wmEndSession = 0x0016;
        Assert.IsTrue(Program.ShouldQuitOnSessionEnd(wmEndSession, new IntPtr(1)));
        Assert.IsFalse(Program.ShouldQuitOnSessionEnd(wmEndSession, IntPtr.Zero));
        Assert.IsFalse(Program.ShouldQuitOnSessionEnd(Native.WM_DESTROY, new IntPtr(1)));
    }

    /// <summary>Types text the way the touch keyboard does, so the layout doesn't matter.</summary>
    /// <returns>Whether the last character fired a trigger.</returns>
    private static bool Type(KeyboardHook hook, string text)
    {
        bool fired = false;
        foreach (char ch in text)
        {
            fired = hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false);
        }

        return fired;
    }

    /// <summary>Types through the hook into <paramref name="box"/>, which never sees the keystrokes the hook swallows.</summary>
    private static void TypeInto(KeyboardHook hook, FakeTextBox box, string text)
    {
        foreach (char ch in text)
        {
            if (!hook.ProcessKey(Native.VK_PACKET, ch, ctrl: false, alt: false, shift: false, win: false))
            {
                box.Insert(ch.ToString());
            }
        }
    }

    private static SnippetStore LoadStore(ScratchDirectory scratch, string snippet, bool caseSensitive = true)
    {
        string path = Path.Combine(scratch.Path, "snippets.json");
        File.WriteAllText(path, SnippetJson.Of(snippet));
        var store = new SnippetStore(path, caseSensitive: caseSensitive);
        Assert.AreEqual(1, store.Load().Count);
        return store;
    }

    private static NativeEdit.Undo VerifiedUndo(string text) => new(0, text.Length, text, NativeEdit.Hash(text));

    /// <summary>Runs the injector's typing path against <paramref name="box"/> instead of the real input queue.</summary>
    private static bool ReplaceIn(FakeTextBox box, int eraseCount, string text, int cursorLeft = 0, long generation = 0)
    {
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            return Injector.ReplaceCore(eraseCount, text, IntPtr.Zero, cursorLeft, box.Guard, generation, box.CreatePlatform());
        }
        finally
        {
            Injector.Backend = original;
        }
    }

    /// <summary>
    /// Runs <see cref="ExpansionWorker.TryExpand"/>'s insertions through the injector into <paramref name="box"/>, pasting with
    /// <paramref name="paste"/> or the box's own Ctrl+V, in a Windows Terminal window when <paramref name="isWindowsTerminal"/>
    /// says so, or a console window when <paramref name="isConsole"/> does, telling <paramref name="refused"/> about a
    /// snippet a terminal didn't get, and whether that was under Always type.
    /// </summary>
    private static ExpansionWorker.ReplaceText Into(FakeTextBox box, Func<string, IntPtr, Func<(bool Whole, bool SentAny, bool PasteQueued)>, Action, PasteOutcome>? paste = null, Func<IntPtr, bool>? isWindowsTerminal = null, Func<IntPtr, bool>? isConsole = null, Action<IntPtr, bool>? refused = null)
        => box.CreateReplace(box.CreatePlatform() with
        {
            TryPaste = paste ?? box.Paste,
            IsWindowsTerminal = isWindowsTerminal ?? (_ => false),
            IsConsole = isConsole ?? (_ => false),
            RefusedInTerminal = refused ?? ((_, _) => Assert.Fail("No terminal refused anything.")),
        });
}
