// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

/// <summary>The {{prompt:Label}} window's behavior that doesn't need a window.</summary>
[TestClass]
public sealed class PromptTests
{
    private static readonly string[] AskedInOrder = ["Name", "Team", "Name"];
    private static readonly string[] AcceptedThenClosed = ["accepted", "closed"];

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
    public void ShutdownPreventsOpeningAPromptOrAcceptingAChoice()
    {
        using var shutdown = new CancellationTokenSource();
        shutdown.Cancel();
        var request = new PromptRequest("Name", Required: true);
        var choice = new ClipboardChoice(ClipboardPart.All, FromHistory: true, ["one", "two"], IsLast: true);
        int accepted = 0;

        Assert.ThrowsException<OperationCanceledException>(() => PromptHost.Ask(request, IntPtr.Zero, () => accepted++, shutdown.Token));
        Assert.ThrowsException<OperationCanceledException>(() => PromptHost.Choose(choice, IntPtr.Zero, () => accepted++, shutdown.Token));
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
    public void TryShowOnDispatcherFailsClosedWhenEnqueueFailsOrOpenThrows()
    {
        int accepted = 0;
        bool queued = PromptHost.TryShowOnDispatcher(
            static _ => false,
            static (_, _) => throw new AssertFailedException("Open must not run when enqueue fails."),
            () => accepted++,
            out string? enqueueAnswer,
            CancellationToken.None);

        Assert.IsFalse(queued);
        Assert.IsNull(enqueueAnswer);
        Assert.AreEqual(0, accepted);

        bool opened = PromptHost.TryShowOnDispatcher(
            static action =>
            {
                action();
                return true;
            },
            static (_, _) => throw new InvalidOperationException("Simulated XAML failure."),
            () => accepted++,
            out string? openAnswer,
            CancellationToken.None);

        Assert.IsFalse(opened);
        Assert.IsNull(openAnswer);
        Assert.AreEqual(0, accepted);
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

        Assert.ThrowsException<OperationCanceledException>(() => ExpansionWorker.TryExpand(
            hook,
            work,
            new ExpansionWorker.Callbacks
            {
                Replace = (_, _, _, _, _, _, _, _, _, _, _) =>
                {
                    insertions++;
                    return true;
                },
                IsKeyDown = static _ => false,
                Ask = (_, _, _) =>
                {
                    questions++;
                    shutdown.Cancel();
                    return answer;
                },
                ReadClipboard = () =>
                {
                    clipboardReads++;
                    return "copy";
                },
            },
            shutdown.Token));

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

        Assert.ThrowsException<OperationCanceledException>(() => ExpansionWorker.TryExpand(
            hook,
            work,
            new ExpansionWorker.Callbacks
            {
                Replace = (_, _, _, _, _, _, _, _, _, _, _) =>
                {
                    insertions++;
                    return true;
                },
                IsKeyDown = static _ => false,
                Choose = (_, _, _) =>
                {
                    choices++;
                    shutdown.Cancel();
                    return null;
                },
                ReadClipboard = static () => "a@example.com b@example.com",
            },
            shutdown.Token));

        Assert.AreEqual(1, choices);
        Assert.AreEqual(0, insertions);
        Assert.IsFalse(hook.Suspended);
    }

    [TestMethod]
    [DoNotParallelize]
    public void ClipboardHistoryIsReadAheadOnlyForASnippetThatPicksFromItAndWaitedForAtMostAWhile()
    {
        Assert.IsTrue(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("{{clipboard:pick}}")));
        Assert.IsTrue(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("Hi {{prompt:Name}}, see {{clipboard:pick:link}}")));
        Assert.IsFalse(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("{{clipboard:link}}")), "That takes from what's on the clipboard now.");
        Assert.IsFalse(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("{{clipboard:link:pick}}")), "Not a variable: it stays as typed.");
        Assert.IsFalse(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("{{Clipboard:pick}}")), "Typed as written.");
        Assert.IsFalse(SnippetTemplate.PicksFromClipboardHistory(SnippetTemplate.Parse("{{date:'{{clipboard:pick}}'}}")), "Part of a date format.");

        var read = new ClipboardHistory(ClipboardHistoryState.Read, ["you@example.com"]);
        Assert.AreSame(read, ClipboardHistoryReader.WaitForResult(Task.FromResult(read)));
        Assert.AreSame(ClipboardHistory.TurnedOff, ClipboardHistoryReader.WaitForResult(Task.FromResult(ClipboardHistory.TurnedOff)));
        var never = new TaskCompletionSource<ClipboardHistory>();
        Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.WaitForResult(never.Task, TimeSpan.FromMilliseconds(50)).State, "Not read in time.");
        Task<ClipboardHistory> failed = ClipboardHistoryReader.StartRead(static () => true, static () => Task.FromException<ClipboardHistory>(new InvalidOperationException()));
        Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.WaitForResult(failed, TimeSpan.FromSeconds(5)).State);
    }

    [TestMethod]
    [DoNotParallelize]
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
            Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.WaitForResult(ClipboardHistoryReader.StartRead(static () => true, Hung), TimeSpan.FromMilliseconds(50)).State);
            Assert.AreEqual(ClipboardHistoryState.Unreadable, ClipboardHistoryReader.WaitForResult(ClipboardHistoryReader.StartRead(static () => true, Hung), TimeSpan.FromMilliseconds(50)).State);
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(ClipboardHistoryReader.StartRead(static () => false, Hung), TimeSpan.FromMilliseconds(50)));
            Assert.AreEqual(1, Volatile.Read(ref started));
        }
        finally
        {
            hung.SetResult(new ClipboardHistory(ClipboardHistoryState.Read, ["older copy"]));
        }

        // Once it ends, the next read starts afresh rather than taking what it read.
        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["you@example.com"]);
        ClipboardHistory? read = null;
        Assert.IsTrue(SpinWait.SpinUntil(() => (read = ClipboardHistoryReader.WaitForResult(ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(fresh)), TimeSpan.FromSeconds(5))).State == ClipboardHistoryState.Read, TimeSpan.FromSeconds(10)));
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
        string text = Variables.ExpandWithPromptRequests(
            "To {{prompt:Name}} from {{prompt:Team}}, re {{prompt:Name}}",
            request =>
            {
                asked.Add(request.Label);
                return request.Label == "Team" ? "Docs" : "Ada";
            }).Text;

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
}
