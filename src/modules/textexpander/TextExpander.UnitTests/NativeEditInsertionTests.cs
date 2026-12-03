// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.InputEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class NativeEditInsertionTests
{
    private static readonly (int Start, int End)[] ExpectedCollapseSelections = [(7, 9), (9, 9)];

    [TestMethod]
    public void FullDispatchDoesNotMakeClippedInsertionUndoable()
    {
        using var target = new EditTarget("ABCDE!x");
        target.Send(0x00C5, 8); // EM_SETLIMITTEXT
        NativeEdit.Undo? recorded = null;

        Assert.IsTrue(target.Replace("!x", "1234 ", recordUndo: undo => recorded = undo));
        Assert.AreEqual("ABCDE123", target.Read().Text);
        Assert.IsNull(recorded, "Accepting every dispatched event does not mean every character fit in the control.");
    }

    [TestMethod]
    public void RightToLeftCaretAndUndoUseTheLogicalOffsets()
    {
        using var target = new EditTarget("Prefix !x", rightToLeft: true);
        NativeEdit.Undo? recorded = null;

        Assert.IsTrue(target.Replace("!x", "אבגד", caretSuffix: "גד", recordUndo: undo => recorded = undo));
        Assert.AreEqual(new NativeEdit.Snapshot("Prefix אבגד", 9, 9), target.Read());
        Assert.IsNotNull(recorded);

        Assert.IsTrue(target.Replace(string.Empty, "!x", undo: recorded));
        Assert.AreEqual("Prefix !x", target.Read().Text);
    }

    [TestMethod]
    public void ACombiningTriggerIsErasedAsAnExactRange()
    {
        using var target = new EditTarget("Prefix !e\u0301");

        Assert.IsTrue(target.Replace("!e\u0301", "expanded"));
        Assert.AreEqual("Prefix expanded", target.Read().Text);
    }

    [TestMethod]
    public void AnUndoWithChangedSurroundingTextDoesNotEraseAnything()
    {
        using var target = new EditTarget("Prefix !x");
        NativeEdit.Undo? recorded = null;
        Assert.IsTrue(target.Replace("!x", "text", recordUndo: undo => recorded = undo));
        Assert.IsNotNull(recorded);

        using var changed = new EditTarget("CHANGE text");
        Assert.IsFalse(changed.Replace(string.Empty, "!x", undo: recorded));
        Assert.AreEqual("CHANGE text", changed.Read().Text);
    }

    [TestMethod]
    public void AFocusChangeWithNoNewKeyCancelsTheOperation()
    {
        using var target = new EditTarget("Prefix !x");
        int focusChecks = 0;
        bool TargetStillFocused() => ++focusChecks <= 3;

        Assert.IsFalse(target.Replace("!x", "expanded", focusUnchanged: TargetStillFocused));
        Assert.AreEqual(4, focusChecks);
        Assert.AreEqual("Prefix !x", target.Read().Text);
    }

    [TestMethod]
    public void ClassicEditOver256KFallsBackToBackspaceWhileVerifiedUndoStillRefuses()
    {
        // NativeEdit.Read() returns null for >256K classic Edit documents, ES_UPPERCASE/ES_LOWERCASE, or timeouts.
        // Normal expansion must fall back to Backspace instead of silently refusing; verified undo must still refuse.
        var unreadableClassicEdit = new NativeEdit(
            read: static () => null,
            select: static (_, _) => true,
            eraseSelection: static () => true,
            singleLineOnly: false);

        using var box = new FakeTextBox("Prefix !x");
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            Assert.IsTrue(Injector.ReplaceCore(
                2,
                "expanded",
                IntPtr.Zero,
                0,
                static _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                dispatch: box.Dispatch,
                getAsyncKeyState: static _ => 0,
                sleep: static _ => { },
                isWindowsTerminal: static _ => false,
                isConsole: static _ => false,
                nativeEdit: new(unreadableClassicEdit, "!x", string.Empty, Undo: null, RecordUndo: null)));
            Assert.AreEqual("Prefix expanded|", box.ToString());

            // Verified undo cannot verify the document and must refuse without erasing, signaling refusal for Ctrl+Z forwarding.
            bool undoRefused = false;
            var undo = new NativeEdit.Undo(7, 15, "expanded", NativeEdit.Hash("Prefix expanded"));
            Assert.IsFalse(Injector.ReplaceCore(
                8,
                "!x",
                IntPtr.Zero,
                0,
                static _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                dispatch: box.Dispatch,
                getAsyncKeyState: static _ => 0,
                sleep: static _ => { },
                isWindowsTerminal: static _ => false,
                isConsole: static _ => false,
                nativeEdit: new(unreadableClassicEdit, string.Empty, string.Empty, Undo: undo, RecordUndo: null),
                onUndoRefused: () => undoRefused = true));
            Assert.IsTrue(undoRefused);
            Assert.AreEqual("Prefix expanded|", box.ToString());
        }
        finally
        {
            Injector.Backend = original;
        }
    }

    [TestMethod]
    public void UppercaseClassicEditReturnsNullFromNativeReadAndIsNotPassword()
    {
        const int esUppercase = 0x0008;
        using var target = new EditTarget("PREFIX !X", extraStyle: esUppercase);

        Assert.IsFalse(target.Editor.IsPassword);
        Assert.IsNull(target.Editor.Read(), "ES_UPPERCASE controls transform case and should fall back to Backspace.");
    }

    [TestMethod]
    public void SynchronousNativeEditEraseSkipsPrePasteDelay()
    {
        using var target = new EditTarget("Prefix !x");
        var sleeps = new List<int>();

        bool pasted = target.Paste("!x", "expanded snippet", sleeps.Add, slowTarget: true);

        Assert.IsTrue(pasted);
        Assert.AreEqual("Prefix expanded snippet", target.Read().Text);
        Assert.IsFalse(
            sleeps.Contains(TargetTimingProfile.Windows11Notepad.PrePasteDelayMs),
            $"Synchronous EM_REPLACESEL should not sleep PrePasteDelayMs ({TargetTimingProfile.Windows11Notepad.PrePasteDelayMs} ms).");
    }

    [TestMethod]
    public void UndoVerificationMismatchNotifiesRefusalWithoutErasing()
    {
        using var target = new EditTarget("Prefix !x");
        NativeEdit.Undo? recorded = null;
        Assert.IsTrue(target.Replace("!x", "text", recordUndo: undo => recorded = undo));
        Assert.IsNotNull(recorded);

        bool refused = false;
        using var changed = new EditTarget("CHANGE text");
        Assert.IsFalse(changed.Replace(string.Empty, "!x", undo: recorded, onUndoRefused: () => refused = true));
        Assert.IsTrue(refused, "Verification mismatch before editing must notify the caller to forward Ctrl+Z.");
        Assert.AreEqual("CHANGE text", changed.Read().Text);
    }

    [TestMethod]
    public void SelectNativeRangeRetriesTransientPrefixMismatchBeforeRefusing()
    {
        // Synchronous WM_GETTEXT/EM_GETSEL can run before the last prefix character finishes draining into the control.
        string text = "Prefix !";
        int selStart = text.Length;
        int selEnd = text.Length;
        int readCalls = 0;
        var sleeps = new List<int>();
        var editor = new NativeEdit(
            read: () =>
            {
                if (++readCalls == 2 && text == "Prefix !")
                {
                    text = "Prefix !x";
                    selStart = text.Length;
                    selEnd = text.Length;
                }

                return new NativeEdit.Snapshot(text, selStart, selEnd);
            },
            select: (start, end) =>
            {
                selStart = start;
                selEnd = end;
                return true;
            },
            eraseSelection: () =>
            {
                text = text.Remove(selStart, selEnd - selStart);
                selEnd = selStart;
                return true;
            },
            singleLineOnly: false);

        using var box = new FakeTextBox(string.Empty);
        box.AfterKey = key =>
        {
            if (key.VkCode == Native.VK_PACKET && (key.Flags & Native.LLKHF_UP) == 0)
            {
                text = text.Insert(selStart, ((char)key.ScanCode).ToString());
                selStart++;
                selEnd = selStart;
            }
        };

        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            Assert.IsTrue(Injector.ReplaceCore(
                2,
                "expanded",
                IntPtr.Zero,
                0,
                static _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                dispatch: box.Dispatch,
                getAsyncKeyState: static _ => 0,
                sleep: sleeps.Add,
                isWindowsTerminal: static _ => false,
                isConsole: static _ => false,
                nativeEdit: new NativeEdit.Operation(editor, "!x", string.Empty, Undo: null, RecordUndo: null)));

            Assert.AreEqual("Prefix expanded", text);
            Assert.IsTrue(sleeps.Contains(15), "SelectNativeRange retries with a 15 ms pause before refusing.");
        }
        finally
        {
            Injector.Backend = original;
        }
    }

    [TestMethod]
    public void SelectNativeRangeCollapsesSelectionWhenVerificationAfterSelectFails()
    {
        // If text changes between Select and the post-select readback, EM_SETSEL must collapse back to the caret
        // and the swallowed key must NOT be typed over the uncertain selection.
        var selections = new List<(int Start, int End)>();
        int reads = 0;
        var editor = new NativeEdit(
            read: () => ++reads == 1
                ? new NativeEdit.Snapshot("Prefix !x", 9, 9)
                : new NativeEdit.Snapshot("Prefix !y", 7, 9),
            select: (start, end) =>
            {
                selections.Add((start, end));
                return true;
            },
            eraseSelection: static () => throw new AssertFailedException("Erase must not run when selection verification fails."),
            singleLineOnly: false);

        using var box = new FakeTextBox("Prefix !x");
        InjectionBackend original = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            Assert.IsFalse(Injector.ReplaceCore(
                2,
                "expanded",
                IntPtr.Zero,
                0,
                static _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                dispatch: box.Dispatch,
                getAsyncKeyState: static _ => 0,
                sleep: static _ => { },
                isWindowsTerminal: static _ => false,
                isConsole: static _ => false,
                swallowed: " ",
                nativeEdit: new NativeEdit.Operation(editor, "!x", string.Empty, Undo: null, RecordUndo: null)));

            CollectionAssert.AreEqual(ExpectedCollapseSelections, selections, "Failed post-select verification collapses selection back to the caret.");
            Assert.AreEqual("Prefix !x|", box.ToString(), "Swallowed space must not be typed after a failed selection verification.");
        }
        finally
        {
            Injector.Backend = original;
        }
    }

    [TestMethod]
    public void ClassicEditMultilineStyleControlsSingleLineOnlyFlag()
    {
        const int esMultiline = 0x0004;
        using var singleLine = new EditTarget("Prefix !x");
        Assert.IsTrue(singleLine.Editor.SingleLineOnly, "A single-line classic Edit lacks ES_MULTILINE.");

        using var multiline = new EditTarget("Prefix !x", extraStyle: esMultiline);
        Assert.IsFalse(multiline.Editor.SingleLineOnly, "A multiline classic Edit with ES_MULTILINE supports multiline ranges.");
    }

    [TestMethod]
    public void VerifiedCursorSnippetUndoRestoresOriginalTriggerFromMiddleOfExpansion()
    {
        using var target = new EditTarget("PREFIX !abc");
        NativeEdit.Undo? recorded = null;

        Assert.IsTrue(target.Replace("!abc", "AbXYZ ", caretSuffix: "XYZ ", recordUndo: undo => recorded = undo));
        Assert.AreEqual(new NativeEdit.Snapshot("PREFIX AbXYZ ", 9, 9), target.Read(), "Caret sits at $|$ inside the expansion.");
        Assert.IsNotNull(recorded);

        Assert.IsTrue(target.Replace(string.Empty, "!abc ", undo: recorded));
        Assert.AreEqual("PREFIX !abc ", target.Read().Text);
    }

    /// <summary>A hidden native Edit with test-only input delivery. No global input or clipboard operations.</summary>
    private sealed class EditTarget : IDisposable
    {
        private readonly IntPtr _window;
        private readonly NativeEdit _edit;
        private readonly InsertionGuard _guard;

        public EditTarget(string text, bool rightToLeft = false, int extraStyle = 0)
        {
            const int wsPopup = unchecked((int)0x80000000);
            const int wsExRtlReading = 0x00002000;
            _window = Native.CreateWindowExW(
                rightToLeft ? wsExRtlReading : 0,
                "Edit",
                text,
                wsPopup | Native.ES_AUTOHSCROLL | extraStyle,
                0,
                0,
                200,
                30,
                IntPtr.Zero,
                IntPtr.Zero,
                Native.GetModuleHandleW(null),
                IntPtr.Zero);
            Assert.AreNotEqual(IntPtr.Zero, _window);
            _edit = NativeEdit.ForWindow(_window)!;
            Assert.IsNotNull(_edit);
            Assert.IsTrue(_edit.Select(text.Length, text.Length));
            _guard = new(static () => 0, static _ => true) { Resend = Dispatch };
        }

        public NativeEdit Editor => _edit;

        public NativeEdit.Snapshot Read() => _edit.Read()!.Value;

        public bool Replace(string typedPrefix, string text, string caretSuffix = "", NativeEdit.Undo? undo = null, Action<NativeEdit.Undo>? recordUndo = null, Func<bool>? focusUnchanged = null, Action? onUndoRefused = null)
        {
            InjectionBackend backend = Injector.Backend;
            try
            {
                Injector.Backend = InjectionBackend.Typing;
                return Injector.ReplaceCore(
                    Injector.CountDeletableUnits(undo?.Text ?? typedPrefix),
                    text,
                    _window,
                    Injector.CountDeletableUnits(caretSuffix),
                    static _ => true,
                    _guard,
                    0,
                    () => _window,
                    dispatch: Dispatch,
                    getAsyncKeyState: static _ => 0,
                    sleep: static _ => { },
                    isWindowsTerminal: static _ => false,
                    isConsole: static _ => false,
                    nativeEdit: new(_edit, typedPrefix, caretSuffix, undo, recordUndo),
                    focusUnchanged: focusUnchanged,
                    onUndoRefused: onUndoRefused);
            }
            finally
            {
                Injector.Backend = backend;
            }
        }

        public bool Paste(string typedPrefix, string text, Action<int> sleep, bool slowTarget = false)
        {
            InjectionBackend backend = Injector.Backend;
            string clipboard = string.Empty;
            bool tookPaste = false;
            try
            {
                Injector.Backend = InjectionBackend.Clipboard;
                return Injector.ReplaceCore(
                    Injector.CountDeletableUnits(typedPrefix),
                    text,
                    _window,
                    0,
                    static _ => true,
                    _guard,
                    0,
                    () => _window,
                    tryPaste: (value, _, send, _) =>
                    {
                        clipboard = value;
                        var (whole, sentAny, _) = send();
                        return !sentAny ? PasteOutcome.TargetLost : whole ? PasteOutcome.Pasted : PasteOutcome.FailedAfterErase;
                    },
                    dispatch: inputs =>
                    {
                        const uint wmChar = 0x0102;
                        foreach (Native.INPUT input in inputs)
                        {
                            Native.KBDLLHOOKSTRUCT key = FakeTextBox.ToHookEvent(input);
                            if (_guard.Swallows(key) || (key.Flags & Native.LLKHF_UP) != 0)
                            {
                                continue;
                            }

                            if (key.VkCode == Native.VK_V)
                            {
                                tookPaste = true;
                                foreach (char ch in clipboard)
                                {
                                    Send(wmChar, ch);
                                }
                            }
                        }

                        return (uint)inputs.Length;
                    },
                    getAsyncKeyState: static _ => 0,
                    sleep: sleep,
                    isOpenByTarget: () => tookPaste,
                    isWindowsTerminal: static _ => false,
                    isConsole: static _ => false,
                    nativeEdit: new(_edit, typedPrefix, string.Empty, Undo: null, RecordUndo: null),
                    isSlowTarget: _ => slowTarget);
            }
            finally
            {
                Injector.Backend = backend;
            }
        }

        public void Send(uint message, int value)
        {
            Assert.AreNotEqual(
                IntPtr.Zero,
                Native.SendMessageTimeoutW(_window, message, new IntPtr(value), IntPtr.Zero, Native.SMTO_BLOCK, 50, out _));
        }

        public void Dispose()
        {
            _guard.Dispose();
            _ = Native.DestroyWindow(_window);
        }

        private uint Dispatch(Native.INPUT[] inputs)
        {
            const uint wmChar = 0x0102;
            foreach (Native.INPUT input in inputs)
            {
                Native.KBDLLHOOKSTRUCT key = FakeTextBox.ToHookEvent(input);
                if (_guard.Swallows(key) || (key.Flags & Native.LLKHF_UP) != 0)
                {
                    continue;
                }

                Assert.AreEqual((uint)Native.VK_PACKET, key.VkCode, "The native range does not use physical Backspace or cursor keys.");
                Send(wmChar, (int)key.ScanCode);
            }

            return (uint)inputs.Length;
        }
    }
}
