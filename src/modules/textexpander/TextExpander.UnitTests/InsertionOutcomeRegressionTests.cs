// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class InsertionOutcomeRegressionTests
{
    [TestMethod]
    [DataRow("ab\u000Fcd", "abcd ", true, 0)]
    [DataRow("a\nb", "a\nb ", false, 0)]
    [DataRow("a\r\nb", "a\nb ", false, 0)]
    [DataRow("a\rb", "ab ", false, 0)]
    [DataRow("a$|$\nb", "a\nb ", false, 3)]
    [DataRow("a$|$\r\nb", "a\nb ", false, 3)]
    [DataRow("a$|$\rb", "ab ", false, 2)]
    [DataRow("a\r$|$b", "ab ", false, 2)]
    [DataRow("a$|$\r\r\nb", "a\nb ", false, 3)]
    [DataRow("a$|$\r", "a ", false, 1)]
    public void CursorPlacementUsesTheTextActuallyTyped(string replacement, string expected, bool terminal, int expectedCursorLeft)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "snippets.json");

        // A hand-edited file preserves CR, unlike an editor save, which normalizes line breaks.
        File.WriteAllText(path, SnippetJson.Of("!x=" + replacement));
        using var store = new SnippetStore(path);
        Assert.AreEqual(1, store.Load().Count);
        using var hook = new KeyboardHook(store)
        {
            CaptureForeground = static () => KeyboardHook.ForegroundCapture.Authorized,
            InPasswordBox = static () => false,
            UserInput = static () => { },
        };
        using var box = new FakeTextBox("PREFIX ", hook);
        bool required = WordBoundary.Required;
        InjectionBackend backend = Injector.Backend;
        try
        {
            WordBoundary.Required = true;
            Injector.Backend = InjectionBackend.Typing;
            box.UserTypes("!x ");
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion work));
            work = work with { TargetWindow = IntPtr.Zero };
            Program.ReplaceText replace = (erase, text, target, left, guard, generation, givenBack, fromClipboard, swallowed) => Injector.ReplaceCore(
                erase,
                text,
                target,
                left,
                _ => true,
                guard,
                generation,
                () => new IntPtr(1),
                box.Paste,
                box.Dispatch,
                getAsyncKeyState: _ => 0,
                sleep: _ => { },
                givenBack: givenBack,
                isWindowsTerminal: _ => terminal,
                fromClipboard: fromClipboard,
                isConsole: _ => false,
                swallowed: swallowed);

            Assert.IsTrue(Program.Expand(hook, work, () => Program.TryExpand(hook, work, replace)));
            Assert.AreEqual("PREFIX " + expected, box.Text);
            Assert.AreEqual(box.Text.Length - expectedCursorLeft, box.Caret);
        }
        finally
        {
            WordBoundary.Required = required;
            Injector.Backend = backend;
        }
    }

    [TestMethod]
    public void PastingKeepsCarriageReturnsAndTheOriginalCursorOffset()
    {
        using var box = new FakeTextBox("PREFIX ");
        InjectionBackend backend = Injector.Backend;
        string? published = null;
        try
        {
            Injector.Backend = InjectionBackend.Clipboard;
            Assert.IsTrue(Injector.ReplaceCore(
                0,
                "ab\rcd",
                IntPtr.Zero,
                3,
                _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                (text, target, send, keepAlive) =>
                {
                    published = text;
                    return box.Paste(text, target, send, keepAlive);
                },
                box.Dispatch,
                getAsyncKeyState: _ => 0,
                sleep: _ => { },
                isOpenByTarget: box.TookPaste,
                isWindowsTerminal: _ => false,
                isConsole: _ => false));

            Assert.AreEqual("ab\rcd", published);
            Assert.AreEqual("PREFIX ab\rcd", box.Text);
            Assert.AreEqual(box.Text.Length - 3, box.Caret, "Caret moves back by the original 3 units on clipboard paste.");
        }
        finally
        {
            Injector.Backend = backend;
        }
    }

    [TestMethod]
    public void PreDeliveryTargetLossCountsAsAbandonedNotTypingAbandoned()
    {
        using var box = new FakeTextBox("PREFIX !x");
        InjectionBackend backend = Injector.Backend;
        InjectionDiagnostics.Reset();
        try
        {
            Injector.Backend = InjectionBackend.Typing;
            Assert.IsFalse(Injector.ReplaceCore(
                2,
                "ab",
                new IntPtr(10),
                0,
                static _ => false,
                box.Guard,
                box.Hook.InputGeneration,
                static () => new IntPtr(10),
                dispatch: box.Dispatch,
                getAsyncKeyState: static _ => 0,
                sleep: static _ => { }));

            Assert.AreEqual(1, InjectionDiagnostics.Abandoned);
            Assert.AreEqual(0, InjectionDiagnostics.TypingAbandoned);
            Assert.AreEqual(PasteOutcome.TargetLost, InjectionDiagnostics.LastOutcome);
        }
        finally
        {
            InjectionDiagnostics.Reset();
            Injector.Backend = backend;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PasteDispatchIsSeparateFromEraseAndModifierInput(bool acceptPaste)
    {
        using var box = new FakeTextBox("PREFIX !x");
        InjectionBackend backend = Injector.Backend;
        try
        {
            Injector.Backend = InjectionBackend.Clipboard;
            (bool Whole, bool SentAny, bool PasteQueued) observed = default;
            uint Dispatch(Native.INPUT[] inputs)
            {
                if (!acceptPaste && inputs.Any(input => input.U.Ki.WVk == Native.VK_CONTROL && (input.U.Ki.DwFlags & Native.KEYEVENTF_KEYUP) == 0))
                {
                    box.Hook.Click();
                }

                return box.Dispatch(inputs);
            }

            bool completed = Injector.ReplaceCore(
                2,
                "SNIPPET",
                IntPtr.Zero,
                0,
                _ => true,
                box.Guard,
                box.Hook.InputGeneration,
                () => new IntPtr(1),
                (text, target, send, keepAlive) => box.Paste(text, target, () => observed = send(), keepAlive),
                Dispatch,
                getAsyncKeyState: _ => 0,
                sleep: _ => { },
                isOpenByTarget: box.TookPaste,
                isWindowsTerminal: _ => false,
                isConsole: _ => false);

            Assert.AreEqual(acceptPaste, completed);
            Assert.IsTrue(observed.SentAny, "Erasing the trigger is input even when no paste was queued.");
            Assert.AreEqual(acceptPaste, observed.PasteQueued);
        }
        finally
        {
            Injector.Backend = backend;
        }
    }
}
