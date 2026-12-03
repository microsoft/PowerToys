// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;

using Microsoft.PowerToys.InputEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

/// <summary>The {{prompt:Label}} window's behavior that doesn't need a window.</summary>
[TestClass]
public sealed class PromptTests
{
    private static readonly string[] AskedInOrder = ["Name", "Team", "Name"];
    private static readonly string[] AcceptedThenClosed = ["accepted", "closed"];

    [TestMethod]
    public void OkReturnsWhatWasTypedAndCancelReturnsNull()
    {
        Assert.AreEqual("Ada", PromptText.Result(accepted: true, "Ada"));
        Assert.AreEqual(@"C:\temp", PromptText.Result(accepted: true, @"C:\temp"), "Returned as typed; Variables inserts it literally.");
        Assert.AreEqual(string.Empty, PromptText.Result(accepted: true, string.Empty), "OK with nothing typed inserts nothing.");
        Assert.AreEqual(string.Empty, PromptText.Result(accepted: true, null));
        Assert.IsNull(PromptText.Result(accepted: false, "typed, then cancelled"), "Cancel, Esc and the close button return null.");
    }

    [TestMethod]
    public void TheBoxIsEmptiedOnceTheAnswerIsReadEvenIfReadingFails()
    {
        string box = "private answer";
        Assert.AreEqual("private answer", PromptText.Take(() => box, () => box = string.Empty));
        Assert.AreEqual(string.Empty, box);

        box = "private answer";
        Assert.ThrowsException<InvalidOperationException>(() => PromptText.Take(() => throw new InvalidOperationException(), () => box = string.Empty));
        Assert.AreEqual(string.Empty, box, "Cleared even when reading failed.");

        Assert.AreEqual(string.Empty, PromptText.Take(() => null, () => { }));
    }

    [TestMethod]
    public void TheQuestionLabelsTheBox()
    {
        Assert.AreEqual("First name", PromptText.Label("First name"));
        Assert.AreEqual("what type", PromptText.Label("  what type "));
        Assert.AreEqual("Your answer", PromptText.Label(string.Empty), "{{prompt:}} has no label of its own.");
        Assert.AreEqual("Your answer", PromptText.Label(null));
        Assert.AreEqual("PowerToys Text Expander", PromptText.Title, "The prompt pops up over other apps, so it names PowerToys.");
    }

    [TestMethod]
    public void AChoiceAsksForItsPartAndShowsEachOptionOnOneLine()
    {
        Assert.AreEqual("Pick the link to insert", ClipboardChoiceText.Heading(new ClipboardChoice(ClipboardPart.Link, FromHistory: false, AskedInOrder, IsLast: true)));
        Assert.AreEqual("Pick the phone number to insert", ClipboardChoiceText.Heading(new ClipboardChoice(ClipboardPart.Phone, FromHistory: false, AskedInOrder, IsLast: true)));
        Assert.AreEqual("Pick a copy to insert", ClipboardChoiceText.Heading(new ClipboardChoice(ClipboardPart.All, FromHistory: true, AskedInOrder, IsLast: true)));
        Assert.AreEqual("Pick the email address to insert", ClipboardChoiceText.Heading(new ClipboardChoice(ClipboardPart.Email, FromHistory: true, AskedInOrder, IsLast: true)), "Matches across recent copies are asked for as matches.");

        Assert.AreEqual("Best regards, Your name", ClipboardChoiceText.OneLine("  Best regards,\r\n\tYour name\n"));
        Assert.AreEqual(string.Empty, ClipboardChoiceText.OneLine(null));
        string shown = ClipboardChoiceText.OneLine(new string('x', 500));
        Assert.AreEqual(ClipboardChoiceText.MaxShown + 1, shown.Length);
        Assert.IsTrue(shown.EndsWith('\u2026'), "More is in its tooltip and name.");
        Assert.AreEqual("full\ntext", new ClipboardChoiceOption("full\ntext").Text, "What's inserted is the whole text.");

        // Surrogate pairs spanning MaxShown must not be split into an unpaired high surrogate before the ellipsis.
        string withTrailingEmoji = new string('a', ClipboardChoiceText.MaxShown - 1) + "\U0001F600z";
        string oneLineEmoji = ClipboardChoiceText.OneLine(withTrailingEmoji);
        Assert.AreEqual(ClipboardChoiceText.MaxShown, oneLineEmoji.Length);
        Assert.IsTrue(oneLineEmoji.EndsWith('\u2026'));
        Assert.IsFalse(char.IsHighSurrogate(oneLineEmoji[^2]), "OneLine must drop an unpaired high surrogate before appending the ellipsis.");
    }

    [TestMethod]
    public void ALongCopyIsInsertedWholeButReadAndShownInPart()
    {
        var option = new ClipboardChoiceOption(new string('y', 50_000), 3);
        Assert.AreEqual(50_000, option.Text.Length, "What's inserted is the whole copy.");
        Assert.AreEqual("3", option.Number);
        Assert.AreEqual(ClipboardChoiceText.MaxSpoken + 1, option.Spoken.Length, "Screen readers hear its start, then that more follows.");
        Assert.AreEqual(ClipboardChoiceText.MaxTip + 1, option.Tip.Length);
        Assert.AreEqual("Short", new ClipboardChoiceOption("Short").Spoken, "A match is read whole.");
        Assert.AreEqual("abcd\u2026", ClipboardChoiceText.Capped("abcd\U0001F600", 5), "Not between the halves of a character.");
    }

    [TestMethod]
    public void FewerThanTwoOptionsNeedNoWindow()
    {
        // Core asks only with two or more, but the dialog stands on its own: one goes in and none inserts nothing, and keys
        // typed from then on still wait for the snippet.
        int accepted = 0;
        Assert.AreEqual(string.Empty, ClipboardChoiceDialog.Show(new ClipboardChoice(ClipboardPart.All, FromHistory: true, [], IsLast: true), IntPtr.Zero, () => accepted++));
        Assert.AreEqual("Call back on Friday", ClipboardChoiceDialog.Show(new ClipboardChoice(ClipboardPart.All, FromHistory: true, ["Call back on Friday"], IsLast: true), IntPtr.Zero, () => accepted++));
        Assert.AreEqual(2, accepted);
    }

    [TestMethod]
    public void ChoiceAndPromptDialogsFailClosedWithNoticeWhenUiHostIsUnavailable()
    {
        var unavailableHost = new UnavailableUiHost();
        var notifier = new RecordingNotifier();
        IntPtr target = new(0x55);
        int accepted = 0;

        var choice = new ClipboardChoice(ClipboardPart.Link, FromHistory: false, ["https://example.com/a", "https://example.com/b"], IsLast: true);
        Assert.IsFalse(ClipboardChoiceDialog.TryShow(choice, target, () => accepted++, out string? chosen, unavailableHost, notifier, CancellationToken.None));
        Assert.IsNull(chosen, "Choice dialog must fail closed and never silently accept Options[0].");
        Assert.AreEqual(0, accepted);
        Assert.AreEqual(1, notifier.Notices.Count);
        Assert.AreEqual((target, "Couldn't open the choice window", "Text Expander couldn't open the choice window, so the trigger was left as you typed it."), notifier.Notices[0]);

        var request = new PromptRequest("Name", Required: true);
        Assert.IsFalse(PromptDialog.TryShow(request, target, () => accepted++, out string? answer, unavailableHost, notifier, CancellationToken.None));
        Assert.IsNull(answer);
        Assert.AreEqual(0, accepted);
        Assert.AreEqual(2, notifier.Notices.Count);
        Assert.AreEqual((target, "Couldn't open the prompt window", "Text Expander couldn't open the prompt window, so the trigger was left as you typed it."), notifier.Notices[1]);
    }

    [TestMethod]
    public void ShutdownPreventsOpeningAPromptOrAcceptingAChoice()
    {
        using var shutdown = new CancellationTokenSource();
        shutdown.Cancel();
        var request = new PromptRequest("Name", Required: true);
        var choice = new ClipboardChoice(ClipboardPart.All, FromHistory: true, ["one"], IsLast: true);
        int accepted = 0;

        Assert.ThrowsException<OperationCanceledException>(() => PromptDialog.Show(request, IntPtr.Zero, () => accepted++, cancellationToken: shutdown.Token));
        Assert.ThrowsException<OperationCanceledException>(() => ClipboardChoiceDialog.Show(choice, IntPtr.Zero, () => accepted++, cancellationToken: shutdown.Token));
        Assert.AreEqual(0, accepted);
    }

    [TestMethod]
    public void PromptHostStartsOnlyOnceAcrossCancellationAndReuse()
    {
        int launches = 0;
        TaskCompletionSource<object?>? pending = null;
        using var started = new ManualResetEventSlim();
        var starter = new PromptHost.Starter<object>(
            tcs =>
            {
                Interlocked.Increment(ref launches);
                pending = tcs;
                started.Set();
            },
            TimeSpan.FromSeconds(5));

        using var cts = new CancellationTokenSource();
        Task<object?> firstCall = Task.Run(() => starter.EnsureStarted(cts.Token));
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
        cts.Cancel();

        try
        {
            _ = firstCall.GetAwaiter().GetResult();
            Assert.Fail("Expected cancellation while startup was still pending.");
        }
        catch (OperationCanceledException)
        {
        }

        Assert.AreEqual(1, Volatile.Read(ref launches));

        var dispatcher = new object();
        Assert.IsNotNull(pending);
        Assert.IsTrue(pending.TrySetResult(dispatcher));
        Assert.AreSame(dispatcher, starter.EnsureStarted(CancellationToken.None));
        Assert.AreEqual(1, Volatile.Read(ref launches));
    }

    [TestMethod]
    public void PromptHostStartsOnlyOnceAcrossTimeoutAndRecoversWhenReady()
    {
        int launches = 0;
        TaskCompletionSource<object?>? pending = null;
        var starter = new PromptHost.Starter<object>(
            tcs =>
            {
                Interlocked.Increment(ref launches);
                pending = tcs;
            },
            TimeSpan.FromMilliseconds(30));

        Assert.IsNull(starter.EnsureStarted(CancellationToken.None));
        Assert.IsNull(starter.EnsureStarted(CancellationToken.None), "A timed-out host must not launch a second thread.");
        Assert.AreEqual(1, Volatile.Read(ref launches));

        var dispatcher = new object();
        Assert.IsNotNull(pending);
        Assert.IsTrue(pending.TrySetResult(dispatcher));
        Assert.AreSame(dispatcher, starter.EnsureStarted(CancellationToken.None));
        Assert.AreEqual(1, Volatile.Read(ref launches));
    }

    [TestMethod]
    public void PromptHostStartsOnlyOnceWhenLaunchFails()
    {
        int launches = 0;
        var starter = new PromptHost.Starter<object>(
            _ =>
            {
                Interlocked.Increment(ref launches);
                throw new InvalidOperationException("Simulated launch failure.");
            },
            TimeSpan.FromSeconds(5));

        Assert.IsNull(starter.EnsureStarted(CancellationToken.None));
        Assert.IsNull(starter.EnsureStarted(CancellationToken.None));
        Assert.AreEqual(1, Volatile.Read(ref launches));
    }

    [TestMethod]
    public void CancellingAnOpenPromptDispatchesCloseOnItsThread()
    {
        using var queue = new BlockingCollection<Action>();
        using var opened = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        int closeCount = 0;
        int acceptedCount = 0;

        Task<bool> showTask = Task.Run(() => PromptHost.TryShowOnDispatcher(
            action =>
            {
                queue.Add(action);
                return true;
            },
            (_, onDone) =>
            {
                opened.Set();
                return () =>
                {
                    Interlocked.Increment(ref closeCount);
                    onDone(null);
                };
            },
            () => Interlocked.Increment(ref acceptedCount),
            out _,
            cts.Token));

        Assert.IsTrue(queue.TryTake(out Action? openAction, TimeSpan.FromSeconds(5)));
        openAction();
        Assert.IsTrue(opened.Wait(TimeSpan.FromSeconds(5)));

        cts.Cancel();
        Assert.IsTrue(queue.TryTake(out Action? cancelAction, TimeSpan.FromSeconds(5)));
        cancelAction();

        try
        {
            _ = showTask.GetAwaiter().GetResult();
            Assert.Fail("Expected cancellation when shutdown cancelled an open prompt.");
        }
        catch (OperationCanceledException)
        {
        }

        Assert.AreEqual(1, Volatile.Read(ref closeCount));
        Assert.AreEqual(0, Volatile.Read(ref acceptedCount));
    }

    [TestMethod]
    public void CancellingDuringPromptOpenClosesWindowImmediately()
    {
        using var queue = new BlockingCollection<Action>();
        using var cts = new CancellationTokenSource();
        int closeCount = 0;

        Task<bool> showTask = Task.Run(() => PromptHost.TryShowOnDispatcher(
            action =>
            {
                queue.Add(action);
                return true;
            },
            (_, onDone) =>
            {
                cts.Cancel();
                return () =>
                {
                    Interlocked.Increment(ref closeCount);
                    onDone(null);
                };
            },
            accepted: null,
            out _,
            cts.Token));

        Assert.IsTrue(queue.TryTake(out Action? openAction, TimeSpan.FromSeconds(5)));
        openAction();

        try
        {
            _ = showTask.GetAwaiter().GetResult();
            Assert.Fail("Expected cancellation when shutdown raced with opening the prompt.");
        }
        catch (OperationCanceledException)
        {
        }

        while (queue.TryTake(out Action? extra))
        {
            extra();
        }

        Assert.AreEqual(1, Volatile.Read(ref closeCount));
    }

    [TestMethod]
    public void AcceptedCallbackRunsIndependentlyBeforeCloseCompletesAndWakesWorker()
    {
        var events = new List<string>();
        bool opened = PromptHost.TryShowOnDispatcher(
            action =>
            {
                action();
                return true;
            },
            (onAccepted, onDone) =>
            {
                onAccepted();
                events.Add("closed");
                onDone("Ada");
                return null;
            },
            () => events.Add("accepted"),
            out string? answer,
            CancellationToken.None);

        Assert.IsTrue(opened);
        Assert.AreEqual("Ada", answer);
        CollectionAssert.AreEqual(AcceptedThenClosed, events);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("Ada")]
    public void ShutdownDuringAPromptSkipsFurtherQuestionsClipboardReadsAndInsertion(string? answer)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);
        using var shutdown = new CancellationTokenSource();
        var work = new PendingExpansion("!ask", "!ask", "{{prompt:Name}}{{prompt:Team}}{{clipboard}}", IntPtr.Zero, SwallowedText: " ");
        int questions = 0;
        int clipboardReads = 0;
        int insertions = 0;

        Assert.ThrowsException<OperationCanceledException>(() => Program.TryExpand(
            hook,
            work,
            (_, _, _, _, _, _, _, _, _) =>
            {
                insertions++;
                return true;
            },
            isKeyDown: _ => false,
            ask: (_, _, _) =>
            {
                questions++;
                shutdown.Cancel();
                return answer;
            },
            readClipboard: () =>
            {
                clipboardReads++;
                return "copy";
            },
            cancellationToken: shutdown.Token));

        Assert.AreEqual(1, questions);
        Assert.AreEqual(0, clipboardReads);
        Assert.AreEqual(0, insertions, "Shutdown must not insert the snippet or give back the swallowed key as a normal cancellation would.");
        Assert.IsFalse(hook.Suspended);
    }

    [TestMethod]
    public void ShutdownDuringAClipboardChoiceSkipsInsertion()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store);
        using var shutdown = new CancellationTokenSource();
        var work = new PendingExpansion("!pick", "!pick", "{{clipboard:email}}", IntPtr.Zero, SwallowedText: " ");
        int choices = 0;
        int insertions = 0;

        Assert.ThrowsException<OperationCanceledException>(() => Program.TryExpand(
            hook,
            work,
            (_, _, _, _, _, _, _, _, _) =>
            {
                insertions++;
                return true;
            },
            isKeyDown: _ => false,
            choose: (_, _, _) =>
            {
                choices++;
                shutdown.Cancel();
                return null;
            },
            readClipboard: () => "a@example.com b@example.com",
            cancellationToken: shutdown.Token));

        Assert.AreEqual(1, choices);
        Assert.AreEqual(0, insertions);
        Assert.IsFalse(hook.Suspended);
    }

    [TestMethod]
    public void ClipboardHistoryIsReadAheadOnlyForASnippetThatPicksFromItAndWaitedForAtMostAWhile()
    {
        Assert.IsTrue(Variables.PicksFromHistory("{{clipboard:pick}}"));
        Assert.IsTrue(Variables.PicksFromHistory("Hi {{prompt:Name}}, see {{clipboard:pick:link}}"));
        Assert.IsFalse(Variables.PicksFromHistory("{{clipboard:link}}"), "That takes from what's on the clipboard now.");
        Assert.IsFalse(Variables.PicksFromHistory("{{clipboard:link:pick}}"), "Not a variable: it stays as typed.");
        Assert.IsFalse(Variables.PicksFromHistory("{{Clipboard:pick}}"), "Typed as written.");
        Assert.IsFalse(Variables.PicksFromHistory("{{date:'{{clipboard:pick}}'}}"), "Part of a date format.");

        var read = new ClipboardHistory(ClipboardHistoryState.Read, ["you@example.com"]);
        Assert.AreSame(read, ClipboardChoiceDialog.Await(Task.FromResult(read)));
        Assert.AreSame(ClipboardHistory.TurnedOff, ClipboardChoiceDialog.Await(Task.FromResult(ClipboardHistory.TurnedOff)));
        var never = new TaskCompletionSource<ClipboardHistory>();
        Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardChoiceDialog.Await(never.Task, TimeSpan.FromMilliseconds(50)).State, "Not read in time.");
        Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardChoiceDialog.Await(Task.FromException<ClipboardHistory>(new InvalidOperationException())).State);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsException<OperationCanceledException>(() => ClipboardChoiceDialog.Await(never.Task, cancellationToken: cts.Token));
    }

    [TestMethod]
    public void AHistoryReadThatTimedOutIsNotStartedAgainBesideIt()
    {
        // Each snippet that picks from history would otherwise start another read next to one hung in the clipboard service.
        var hung = new TaskCompletionSource<ClipboardHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Task<ClipboardHistory> Hung()
        {
            Interlocked.Increment(ref started);
            return hung.Task;
        }

        try
        {
            Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.Read(static () => true, Hung, TimeSpan.FromMilliseconds(50)).State);
            Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.Read(static () => true, Hung, TimeSpan.FromMilliseconds(50)).State);
            Assert.AreSame(ClipboardHistory.TurnedOff, ClipboardHistoryReader.Read(static () => false, Hung, TimeSpan.FromMilliseconds(50)));
            Assert.AreEqual(1, Volatile.Read(ref started));
        }
        finally
        {
            hung.SetResult(new ClipboardHistory(ClipboardHistoryState.Read, ["older copy"]));
        }

        // Once it ends, the next read starts afresh rather than taking what it read.
        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["you@example.com"]);
        ClipboardHistory? read = null;
        Assert.IsTrue(SpinWait.SpinUntil(() => (read = ClipboardHistoryReader.Read(static () => true, () => Task.FromResult(fresh), TimeSpan.FromSeconds(5))).State == ClipboardHistoryState.Read, TimeSpan.FromSeconds(10)));
        Assert.AreSame(fresh, read);
        Assert.AreEqual(1, Volatile.Read(ref started));
    }

    [TestMethod]
    public void RequiredPromptsRejectBlankAnswersAndOptionalPromptsAllowThem()
    {
        var required = new PromptRequest("Name", Required: true);
        var optional = new PromptRequest("Note", Required: false);

        Assert.IsFalse(PromptText.HasRequiredAnswer(required, string.Empty));
        Assert.IsFalse(PromptText.HasRequiredAnswer(required, "   "));
        Assert.IsTrue(PromptText.HasRequiredAnswer(required, "Ada"));
        Assert.IsTrue(PromptText.HasRequiredAnswer(optional, string.Empty));
        Assert.AreEqual("Enter an answer to continue.", PromptText.RequiredError);
    }

    [TestMethod]
    public void PromptsAreAskedOneAtATimeInOrder()
    {
        var asked = new List<string>();
        string text = Variables.Expand(
            "To {{prompt:Name}} from {{prompt:Team}}, re {{prompt:Name}}",
            label =>
            {
                asked.Add(label);
                return PromptText.Result(accepted: true, label == "Team" ? "Docs" : "Ada");
            });

        CollectionAssert.AreEqual(AskedInOrder, asked);
        Assert.AreEqual("To Ada from Docs, re Ada", text);
    }

    [TestMethod]
    public void TheWindowIsExactlyAsTallAsItsContentAtEveryScale()
    {
        // Measured at 125%: a one-line question lays out at 209.6 DIPs, title bar row included, and
        // the frame (a 1-pixel border plus Windows' invisible resize border) adds 9 pixels of height.
        // Only the content is scaled; the frame is pixels already.
        Assert.AreEqual(271, PromptWindowSize.WindowPixels(windowPixels: 269, clientPixels: 260, contentDips: 209.6, scale: 1.25));

        // At 100% and 150% the frame differs, and layout rounds to whole pixels at each scale.
        Assert.AreEqual(218, PromptWindowSize.WindowPixels(windowPixels: 260, clientPixels: 252, contentDips: 210, scale: 1.0));
        Assert.AreEqual(325, PromptWindowSize.WindowPixels(windowPixels: 380, clientPixels: 369, contentDips: 314 / 1.5, scale: 1.5));

        // A question that wraps onto a second line: measured at 228 DIPs.
        Assert.AreEqual(294, PromptWindowSize.WindowPixels(windowPixels: 269, clientPixels: 260, contentDips: 228, scale: 1.25));

        // Width: 420 DIPs of content, and 18 pixels of frame.
        Assert.AreEqual(543, PromptWindowSize.WindowPixels(windowPixels: 543, clientPixels: 525, contentDips: 420, scale: 1.25));
    }

    [TestMethod]
    public void TheSystemCaptionIsNotAddedBelowTheButtons()
    {
        // How the window opened before, at 125%: AppWindow.ResizeClient left room for a system caption
        // that isn't drawn, so 262 pixels of content got a 300-pixel client area, with the extra 38
        // below the buttons. Measuring the frame instead of assuming it takes that back off.
        Assert.AreEqual(271, PromptWindowSize.WindowPixels(windowPixels: 309, clientPixels: 300, contentDips: 209.6, scale: 1.25));

        // Already the right size: nothing changes, so the window doesn't move once it's loaded.
        Assert.AreEqual(271, PromptWindowSize.WindowPixels(windowPixels: 271, clientPixels: 262, contentDips: 209.6, scale: 1.25));
    }

    [TestMethod]
    public void ContentIsRoundedUpToWholePixelsAndCappedAtTheScreen()
    {
        Assert.AreEqual(525, PromptWindowSize.ContentPixels(420, 1.25));
        Assert.AreEqual(262, PromptWindowSize.ContentPixels(209.6, 1.25));
        Assert.AreEqual(262, PromptWindowSize.ContentPixels(209.60000000001, 1.25), "Floating-point noise doesn't add a pixel.");
        Assert.AreEqual(263, PromptWindowSize.ContentPixels(209.9, 1.25), "A part pixel is rounded up so nothing is cut off.");

        // A very long question never makes the window taller than the screen's work area.
        Assert.AreEqual(1140, PromptWindowSize.WindowPixels(windowPixels: 269, clientPixels: 260, contentDips: 2000, scale: 1.25, maxWindowPixels: 1140));
    }

    [TestMethod]
    public void TheChoiceWindowGrowsWithTheTextSize()
    {
        // At 200% text, its 420 DIPs cut a long link short (F5). Its screen still caps it, as above.
        Assert.AreEqual(420, PromptWindowSize.ForTextScale(420, 1.0));
        Assert.AreEqual(840, PromptWindowSize.ForTextScale(420, 2.0));
        Assert.AreEqual(945, PromptWindowSize.ForTextScale(420, 2.25));
        Assert.AreEqual(420, PromptWindowSize.ForTextScale(420, 0.5), "Never narrower.");
        Assert.AreEqual(420, PromptWindowSize.ForTextScale(420, double.NaN));
    }

    private sealed class UnavailableUiHost : IExpansionUiHost
    {
        public bool TryPrompt(IntPtr targetWindow, string question, bool required, Action? accepted, out string? answer, CancellationToken cancellationToken = default)
        {
            answer = null;
            return false;
        }

        public bool TryChoose(IntPtr targetWindow, string heading, IReadOnlyList<string> options, Action? accepted, out string? selected, CancellationToken cancellationToken = default)
        {
            selected = null;
            return false;
        }

        public void Shutdown(TimeSpan timeout)
        {
        }
    }

    private sealed class RecordingNotifier : IUserNotifier
    {
        public List<(IntPtr Target, string Heading, string Message)> Notices { get; } = [];

        public void Show(IntPtr targetWindow, string heading, string message) => Notices.Add((targetWindow, heading, message));

        public void NotifyUserInput()
        {
        }

        public bool IsNoticeWindow(IntPtr window) => false;

        public void Shutdown(TimeSpan timeout)
        {
        }
    }
}
