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
    public void CursorPlacementAndUndoUseTheTextActuallyTyped(string replacement, string expected, bool terminal, int expectedCursorLeft)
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
            work = work with { TargetWindow = IntPtr.Zero, FocusedWindow = IntPtr.Zero };
            NativeEdit nativeEdit = box.CreateNativeEdit();
            var callbacks = new ExpansionWorker.Callbacks
            {
                Replace = box.CreateReplace(box.CreatePlatform() with { IsWindowsTerminal = _ => terminal }),
                IsKeyDown = static _ => false,
                NativeEditorFor = _ => nativeEdit,
            };

            Assert.IsTrue(ExpansionWorker.Expand(hook, work, () => ExpansionWorker.TryExpand(hook, work, callbacks)));
            Assert.AreEqual("PREFIX " + expected, box.Text);
            Assert.AreEqual(box.Text.Length - expectedCursorLeft, box.Caret);
            Assert.IsTrue(hook.ProcessKey((uint)'Z', 0, ctrl: true, alt: false, shift: false, win: false));
            Assert.IsTrue(hook.Pending.TryTake(out PendingExpansion undo));
            Assert.AreEqual(NativeEdit.WithEditLineBreaks(expected), undo.Replacement);
            if (expectedCursorLeft == 0)
            {
                Assert.IsTrue(ExpansionWorker.Expand(hook, undo, () => ExpansionWorker.TryExpand(hook, undo, callbacks)));
                Assert.AreEqual("PREFIX !x ", box.Text);
            }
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
                box.Guard,
                box.Hook.InputGeneration,
                box.CreatePlatform() with
                {
                    TryPaste = (text, target, send, keepAlive) =>
                    {
                        published = text;
                        return box.Paste(text, target, send, keepAlive);
                    },
                }));

            Assert.AreEqual("ab\rcd", published);
            Assert.AreEqual("PREFIX ab|\rcd", box.ToString());
        }
        finally
        {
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
                box.Guard,
                box.Hook.InputGeneration,
                box.CreatePlatform() with
                {
                    TryPaste = (text, target, send, keepAlive) => box.Paste(text, target, () => observed = send(), keepAlive),
                    Dispatch = Dispatch,
                });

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
