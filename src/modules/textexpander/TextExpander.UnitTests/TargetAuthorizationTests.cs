// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class TargetAuthorizationTests
{
    [TestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    public void AnOlderResultCannotReplaceTheLatestRequest(bool sameWindow, bool latestAllowed)
    {
        // Pause the old worker after its pending/foreground checks, in its final PID check. The new request finishes
        // before it resumes: checking a generation before this point cannot make the final publication atomic.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "snippets.json");
        File.WriteAllText(path, SnippetJson.Of("btw=By the way"));
        using var store = new SnippetStore(path);
        Assert.AreEqual(1, store.Load().Count);
        using var oldReady = new ManualResetEventSlim();
        using var resumeOld = new ManualResetEventSlim();
        IntPtr oldWindow = new(10);
        IntPtr currentWindow = sameWindow ? oldWindow : new IntPtr(11);
        int requests = 0;
        KeyboardHook? hook = null;
        hook = new KeyboardHook(store)
        {
            RequestAuthorization = window =>
            {
                requests++;
                hook!.RefreshTargetAuthorization(window, asynchronous: false, _ => 20, (_, _) => latestAllowed, () => currentWindow);
            },
            CaptureForeground = () => hook!.CaptureForWindow(currentWindow, 20),
            InPasswordBox = static () => false,
            UserInput = static () => { },
        };

        using (hook)
        {
            int lookups = 0;
            Task old = Task.Run(() => hook.RefreshTargetAuthorization(
                oldWindow,
                asynchronous: false,
                _ =>
                {
                    if (++lookups == 2)
                    {
                        oldReady.Set();
                        Assert.IsTrue(resumeOld.Wait(10_000));
                    }

                    return 20;
                },
                (_, _) => true,
                () => oldWindow));

            try
            {
                Assert.IsTrue(oldReady.Wait(10_000));
                Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(currentWindow, 20));
                if (sameWindow)
                {
                    Assert.AreEqual(0, requests, "A key in the window already being checked must not spawn a duplicate request.");
                    hook.RefreshTargetAuthorization(currentWindow, asynchronous: false, _ => 20, (_, _) => latestAllowed, () => currentWindow);
                }
                else
                {
                    Assert.AreEqual(1, requests);
                }

                KeyboardHook.ForegroundCapture expected = latestAllowed ? KeyboardHook.ForegroundCapture.Authorized : KeyboardHook.ForegroundCapture.Refused;
                Assert.AreEqual(expected, hook.CaptureForWindow(currentWindow, 20));
                resumeOld.Set();
                Assert.IsTrue(old.Wait(10_000));
                Assert.AreEqual(expected, hook.CaptureForWindow(currentWindow, 20));
                Assert.AreEqual(expected, hook.CaptureForWindow(currentWindow, 20));
                Assert.AreEqual(sameWindow ? 0 : 1, requests, "A completed check, including a refusal, is not requested again on each key.");

                bool wordMode = WordBoundary.Required;
                try
                {
                    WordBoundary.Required = true;
                    bool matched = false;
                    foreach (char ch in "btw ")
                    {
                        matched = hook.OnKeyEvent(FakeTextBox.UserKey(ch, up: false), Native.WM_KEYDOWN);
                    }

                    Assert.AreEqual(latestAllowed, matched, "Capture and matching use the latest completed authorization.");
                    Assert.AreEqual(latestAllowed ? 1 : 0, hook.Pending.Count);
                }
                finally
                {
                    WordBoundary.Required = wordMode;
                }
            }
            finally
            {
                resumeOld.Set();
                Assert.IsTrue(old.Wait(10_000));
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnOlderResultCannotFinishANewerPendingRequest(bool latestAllowed)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var oldReady = new ManualResetEventSlim();
        using var resumeOld = new ManualResetEventSlim();
        using var latestReady = new ManualResetEventSlim();
        using var finishLatest = new ManualResetEventSlim();
        IntPtr window = new(10);
        int requests = 0;
        Task? latest = null;
        using var hook = new KeyboardHook(store)
        {
            RequestAuthorization = _ => Interlocked.Increment(ref requests),
        };

        int lookups = 0;
        Task old = Task.Run(() => hook.RefreshTargetAuthorization(
            window,
            asynchronous: false,
            _ =>
            {
                if (++lookups == 2)
                {
                    oldReady.Set();
                    Assert.IsTrue(resumeOld.Wait(10_000));
                }

                return 20;
            },
            (_, _) => true,
            () => window));

        try
        {
            Assert.IsTrue(oldReady.Wait(10_000));
            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(window, 20));
            Assert.AreEqual(0, requests, "CaptureForWindow must not spawn a duplicate check for a window already in flight.");

            latest = Task.Run(() => hook.RefreshTargetAuthorization(
                window,
                asynchronous: false,
                _ => 20,
                (_, _) =>
                {
                    latestReady.Set();
                    Assert.IsTrue(finishLatest.Wait(10_000));
                    return latestAllowed;
                },
                () => window));

            Assert.IsTrue(latestReady.Wait(10_000));
            resumeOld.Set();
            Assert.IsTrue(old.Wait(10_000));
            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(window, 20), "Only the newer check may finish its pending request.");
            Assert.AreEqual(0, requests, "The pending request is not restarted after the older result returns.");

            finishLatest.Set();
            Assert.IsTrue(latest.Wait(10_000));
            KeyboardHook.ForegroundCapture expected = latestAllowed ? KeyboardHook.ForegroundCapture.Authorized : KeyboardHook.ForegroundCapture.Refused;
            Assert.AreEqual(expected, hook.CaptureForWindow(window, 20));
            Assert.AreEqual(0, requests);
        }
        finally
        {
            resumeOld.Set();
            finishLatest.Set();
            Assert.IsTrue(old.Wait(10_000));
            Assert.IsTrue(latest is null || latest.Wait(10_000));
        }
    }

    [TestMethod]
    public void FirstKeypressAfterForegroundChangedDoesNotSpawnDuplicateAuthorization()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var checkStarted = new ManualResetEventSlim();
        using var releaseCheck = new ManualResetEventSlim();
        IntPtr window = new(42);
        int duplicateRequests = 0;
        int authorizationChecks = 0;

        using var hook = new KeyboardHook(store)
        {
            GetForeground = () => window,
            ProcessIdFor = _ => 100,
            CanDriveWindow = (_, _) =>
            {
                Interlocked.Increment(ref authorizationChecks);
                checkStarted.Set();
                Assert.IsTrue(releaseCheck.Wait(10_000));
                return true;
            },
            RequestAuthorization = _ => Interlocked.Increment(ref duplicateRequests),
        };

        try
        {
            hook.ForegroundChanged(IntPtr.Zero, Native.EVENT_SYSTEM_FOREGROUND, window, 0, 0, 0, 0);
            Assert.IsTrue(checkStarted.Wait(10_000));

            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(window, 100));
            Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(window, 100));
            Assert.AreEqual(0, Volatile.Read(ref duplicateRequests), "First keypresses after ForegroundChanged must reuse the in-flight check.");

            releaseCheck.Set();
            Assert.IsTrue(
                SpinWait.SpinUntil(() => hook.CaptureForWindow(window, 100) == KeyboardHook.ForegroundCapture.Authorized, TimeSpan.FromSeconds(5)));
            Assert.AreEqual(1, Volatile.Read(ref authorizationChecks));
            Assert.AreEqual(0, Volatile.Read(ref duplicateRequests));
        }
        finally
        {
            releaseCheck.Set();
        }
    }

    [TestMethod]
    public void DuplicateForegroundChangedForAlreadyAuthorizedWindowPreservesAuthorizedState()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        IntPtr window = new(55);
        int authorizationChecks = 0;

        using var hook = new KeyboardHook(store)
        {
            GetForeground = () => window,
            ProcessIdFor = _ => 200,
            CanDriveWindow = (_, _) =>
            {
                Interlocked.Increment(ref authorizationChecks);
                return true;
            },
        };

        hook.RefreshTargetAuthorization(window, asynchronous: false);
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Authorized, hook.CaptureForWindow(window, 200));
        Assert.AreEqual(1, Volatile.Read(ref authorizationChecks));

        hook.ForegroundChanged(IntPtr.Zero, Native.EVENT_SYSTEM_FOREGROUND, window, 0, 0, 0, 0);
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Authorized, hook.CaptureForWindow(window, 200));
        Assert.AreEqual(1, Volatile.Read(ref authorizationChecks));
    }

    [TestMethod]
    public void ModifierKeyDuringWindowCaptureDoesNotAdvanceInputGeneration()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        using var hook = new KeyboardHook(store)
        {
            RequestAuthorization = static _ => { },
        };

        long before = hook.InputGeneration;
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(new IntPtr(11), 21, isModifier: true));
        Assert.AreEqual(before, hook.InputGeneration, "A modifier key must not increment InputGeneration via ClearUndo.");

        Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(new IntPtr(12), 22, isModifier: false));
        Assert.IsTrue(hook.InputGeneration > before, "A non-modifier key in a new window still advances InputGeneration.");
    }

    [TestMethod]
    public void RecycledWindowHandleWithNewProcessIdRequiresFreshAuthorization()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        IntPtr recycledHwnd = new(77);
        var requested = new List<IntPtr>();
        uint activePid = 100;

        using var hook = new KeyboardHook(store)
        {
            GetForeground = () => recycledHwnd,
            ProcessIdFor = _ => activePid,
            CanDriveWindow = (_, pid) => pid == 100,
            RequestAuthorization = hwnd => requested.Add(hwnd),
        };

        // Authorize (recycledHwnd, 100).
        hook.RefreshTargetAuthorization(recycledHwnd, asynchronous: false);
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Authorized, hook.CaptureForWindow(recycledHwnd, 100));
        Assert.AreEqual(0, requested.Count);

        // Same HWND recycled by PID 200: must not reuse PID 100's authorization and must request fresh authorization.
        activePid = 200;
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(recycledHwnd, 200));
        CollectionAssert.AreEqual(new[] { recycledHwnd }, requested);

        // Refreshing for PID 200 refuses it (CanDriveWindow returns false for 200) and stops requesting.
        hook.RefreshTargetAuthorization(recycledHwnd, asynchronous: false);
        Assert.AreEqual(KeyboardHook.ForegroundCapture.Refused, hook.CaptureForWindow(recycledHwnd, 200));
        Assert.AreEqual(1, requested.Count);
    }

    [TestMethod]
    public void ProcessIdChangeDuringAuthorizationClearsPendingRequestForFreshCheck()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        using var store = new SnippetStore(Path.Combine(scratch.Path, "snippets.json"));
        IntPtr hwnd = new(88);
        int pidLookups = 0;
        var requests = new List<IntPtr>();

        using var hook = new KeyboardHook(store)
        {
            GetForeground = () => hwnd,
            RequestAuthorization = window => requests.Add(window),
        };

        // First lookup sees PID 100, final verification sees recycled PID 200: must clear stale pending request.
        hook.RefreshTargetAuthorization(
            hwnd,
            asynchronous: false,
            processIdFor: _ => ++pidLookups == 1 ? 100u : 200u,
            canDriveWindow: static (_, _) => true,
            getForegroundWindow: () => hwnd);

        Assert.AreEqual(KeyboardHook.ForegroundCapture.Pending, hook.CaptureForWindow(hwnd, 200));
        CollectionAssert.AreEqual(new[] { hwnd }, requests, "Stale request for PID 100 was cleared so PID 200 requests fresh authorization.");
    }
}
