// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class SnippetStoreTests
{
    private static readonly string[] StarterTriggers = ["!ddate", "!ttime", "!ddt", "!isodate", "!mysig", "!myemail"];

    [TestMethod]
    public void ConfiguredPathIsTheFileOrTheHostDefault()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();

        // A configured path is the snippets file, whatever its name, used where it is: its folder isn't created.
        string chosen = Path.Combine(scratch.Path, "library", "work.json");
        Assert.AreEqual(new SnippetPathResolution(chosen, IsDefault: false), SnippetStore.ResolveConfiguredPathInfo(chosen, null));
        Assert.IsFalse(Directory.Exists(Path.Combine(scratch.Path, "library")));
        string notes = Write(scratch, "notes.txt");
        Assert.AreEqual(notes, SnippetStore.ResolveConfiguredPathInfo(notes, null).FilePath);

        // Without one, the file is in the host's folder, which is created.
        string host = Path.Combine(scratch.Path, "host");
        var hostDefault = new SnippetPathResolution(Path.Combine(host, "snippets.json"), IsDefault: true);
        Assert.AreEqual(hostDefault, SnippetStore.ResolveConfiguredPathInfo(null, host));
        Assert.AreEqual(hostDefault, SnippetStore.ResolveConfiguredPathInfo("relative.json", host));
        Assert.IsTrue(Directory.Exists(host));
    }

    [TestMethod]
    public void InitialLoadFailureIsExplicitAndRetriesTheDesiredLibrary()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!ready=eventually");

        using var reloaded = new ManualResetEventSlim(false);
        using var releaseRetry = new ManualResetEventSlim(false);
        int failures = 1;
        byte[] ReadBytes(string file)
        {
            if (Interlocked.Exchange(ref failures, 0) != 0)
            {
                throw new IOException("Injected initial read failure.");
            }

            // The retry waits for the failed state to be checked: on a busy machine it could otherwise replace it first.
            if (!releaseRetry.Wait(TimeSpan.FromSeconds(5)))
            {
                throw new IOException("The initial-load retry gate timed out.");
            }

            return File.ReadAllBytes(file);
        }

        using var store = NewStore(path, ReadBytes);
        store.Reloaded += _ => reloaded.Set();

        SnippetStore.TransitionResult result = store.Load();

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SnippetStore.TransitionStatus.Failed, result.Status);
        Assert.AreEqual(0, result.Count, "The previous empty count is data, not a success signal.");
        Assert.IsInstanceOfType<IOException>(result.Error);
        Assert.AreEqual(path, result.AttemptedPath);
        Assert.IsFalse(store.HasLoadedState);
        Assert.AreEqual(0, store.Current.Map.Count);
        releaseRetry.Set();

        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The desired initial library was not retried.");
        Assert.IsTrue(store.HasLoadedState);
        Assert.IsTrue(store.Current.Map.ContainsKey("!ready"));
    }

    [TestMethod]
    public void FailedRepointIsExplicitAndRetriesTheDesiredPath()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "first.json", "!first=old");
        string second = Write(scratch, "second.json", "!second=new");

        using var reloaded = new ManualResetEventSlim(false);
        using var releaseRetry = new ManualResetEventSlim(false);
        int obstructed = 1;
        byte[] ReadBytes(string path)
        {
            if (string.Equals(path, second, StringComparison.OrdinalIgnoreCase))
            {
                if (Interlocked.Exchange(ref obstructed, 0) != 0)
                {
                    throw new IOException("Injected repoint failure.");
                }

                // The retry waits for the failed repoint to be checked: on a busy machine it could otherwise replace it first.
                if (!releaseRetry.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new IOException("The repoint retry gate timed out.");
                }
            }

            return File.ReadAllBytes(path);
        }

        using var store = NewStore(first, ReadBytes);
        Assert.IsTrue(store.Load().Succeeded);
        store.Reloaded += _ => reloaded.Set();

        SnippetStore.TransitionResult result = store.Configure(second);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(second, result.AttemptedPath);
        Assert.AreEqual(first, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!first"));
        Assert.IsFalse(store.Current.Map.ContainsKey("!second"));
        releaseRetry.Set();

        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The failed repoint target was not retained for retry.");
        Assert.AreEqual(second, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!second"));
        Assert.IsFalse(store.Current.Map.ContainsKey("!first"));
    }

    [TestMethod]
    public void FailedCaseChangeIsExplicitAndRetriesTheDesiredComparison()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "Key=first", "key=second");

        using var retryStarted = new ManualResetEventSlim(false);
        using var releaseRetry = new ManualResetEventSlim(false);
        using var reloaded = new ManualResetEventSlim(false);
        int reads = 0;
        byte[] ReadBytes(string file)
        {
            int read = Interlocked.Increment(ref reads);
            if (read == 2)
            {
                throw new IOException("Injected case-change failure.");
            }

            if (read > 2)
            {
                retryStarted.Set();
                if (!releaseRetry.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new IOException("The case-change retry gate timed out.");
                }
            }

            return File.ReadAllBytes(file);
        }

        using var store = NewStore(path, ReadBytes);
        Assert.IsTrue(store.Load().Succeeded);
        store.Reloaded += _ => reloaded.Set();

        SnippetStore.TransitionResult result = store.Configure(path, caseSensitive: false);

        Assert.IsFalse(result.Succeeded);
        Assert.IsTrue(store.CaseSensitive);
        Assert.AreEqual(2, store.Current.Map.Count);
        Assert.IsTrue(retryStarted.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(2, store.Current.Map.Count, "The old case-sensitive state stays live until the retry commits.");

        releaseRetry.Set();
        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsFalse(store.CaseSensitive);
        Assert.AreEqual(1, store.Current.Map.Count);
        Assert.IsTrue(store.Current.Map.TryGetValue("KEY", out string? replacement));
        Assert.AreEqual("second", replacement);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void QueuedOldWatcherReloadCannotUndoANewerRepointOrCaseTransition(bool repoint)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "first.json", "Key=first", "key=second");
        string second = Write(scratch, "second.json", "!second=new");

        using var reloadStarted = new ManualResetEventSlim(false);
        using var releaseReload = new ManualResetEventSlim(false);
        int pauseFirstReload = 0;
        int gateTimedOut = 0;
        byte[] ReadBytes(string file)
        {
            if (string.Equals(file, first, StringComparison.OrdinalIgnoreCase)
                && Interlocked.Exchange(ref pauseFirstReload, 0) != 0)
            {
                reloadStarted.Set();
                if (!releaseReload.Wait(TimeSpan.FromSeconds(5)))
                {
                    Interlocked.Exchange(ref gateTimedOut, 1);
                }
            }

            return File.ReadAllBytes(file);
        }

        using var store = NewStore(first, ReadBytes);
        Assert.IsTrue(store.Load().Succeeded);

        Task<SnippetStore.TransitionResult>? transition = null;
        try
        {
            Volatile.Write(ref pauseFirstReload, 1);
            store.ScheduleReload();
            Assert.IsTrue(reloadStarted.Wait(TimeSpan.FromSeconds(5)));

            transition = Task.Run(() => repoint ? store.Configure(second) : store.Configure(first, caseSensitive: false));
            Thread.Sleep(50);
            releaseReload.Set();

            Assert.IsTrue(transition.Wait(TimeSpan.FromSeconds(5)));
            Assert.IsTrue(transition.Result.Succeeded);
            Assert.AreEqual(0, Volatile.Read(ref gateTimedOut), "The queued reload gate timed out.");
            Assert.AreEqual(repoint ? second : first, store.FilePath);
            Assert.AreEqual(repoint, store.CaseSensitive);
            if (repoint)
            {
                Assert.IsTrue(store.Current.Map.ContainsKey("!second"));
                Assert.IsFalse(store.Current.Map.ContainsKey("Key"));
            }
            else
            {
                Assert.AreEqual(1, store.Current.Map.Count);
                Assert.IsTrue(store.Current.Map.TryGetValue("KEY", out string? replacement));
                Assert.AreEqual("second", replacement);
            }
        }
        finally
        {
            releaseReload.Set();
            _ = transition?.Wait(TimeSpan.FromSeconds(5));
        }
    }

    [TestMethod]
    public void NewerWatcherEventDuringAnInflightReadAlwaysGetsASecondRead()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();

        for (int iteration = 0; iteration < 8; iteration++)
        {
            int run = iteration;
            string path = Write(scratch, $"sequence-{run}.json", "!initial=zero");
            string[] contents = ["!initial=zero"];
            using var firstReadStarted = new ManualResetEventSlim(false);
            using var releaseFirstRead = new ManualResetEventSlim(false);
            using var secondReadStarted = new ManualResetEventSlim(false);
            using var finalReloaded = new ManualResetEventSlim(false);
            int trackReloads = 0;
            int reloadReads = 0;

            byte[] ReadBytes(string file)
            {
                string[] captured = [.. Volatile.Read(ref contents)];
                if (Volatile.Read(ref trackReloads) != 0)
                {
                    int read = Interlocked.Increment(ref reloadReads);
                    if (read == 1)
                    {
                        firstReadStarted.Set();
                        if (!releaseFirstRead.Wait(TimeSpan.FromSeconds(5)))
                        {
                            throw new IOException("The first sequenced reload gate timed out.");
                        }
                    }
                    else if (read == 2)
                    {
                        secondReadStarted.Set();
                    }
                }

                return SnippetJson.Bytes(captured);
            }

            using var store = NewStore(path, ReadBytes);
            Assert.IsTrue(store.Load().Succeeded);
            Assert.IsTrue(store.StartWatching().Succeeded);
            store.Reloaded += _ =>
            {
                if (store.Current.Map.ContainsKey($"!second{run}"))
                {
                    finalReloaded.Set();
                }
            };

            Volatile.Write(ref trackReloads, 1);
            Volatile.Write(ref contents, [$"!first{run}=one"]);
            store.ScheduleReload();
            Assert.IsTrue(firstReadStarted.Wait(TimeSpan.FromSeconds(5)), $"Run {run}: the first reload did not start.");

            Volatile.Write(ref contents, [$"!second{run}=two"]);
            store.ScheduleReload();
            releaseFirstRead.Set();

            Assert.IsTrue(secondReadStarted.Wait(TimeSpan.FromSeconds(5)), $"Run {run}: the newer event was not reread.");
            Assert.IsTrue(finalReloaded.Wait(TimeSpan.FromSeconds(5)), $"Run {run}: the newer contents were not published.");
            Assert.AreEqual(2, Volatile.Read(ref reloadReads), $"Run {run}: requests should coalesce to exactly the two required reads.");
            Assert.IsTrue(store.Current.Map.ContainsKey($"!second{run}"));
            Assert.IsFalse(store.Current.Map.ContainsKey($"!first{run}"));
        }
    }

    [TestMethod]
    public void FailedRepointKeepsPriorSnapshotAndWatchesDesiredFileSoRepairActivatesImmediately()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "first.json", "!first=old");
        string second = Write(scratch, "second.json", "!second=new");

        using var slowRecoveryScheduled = new ManualResetEventSlim(false);
        using var desiredReloaded = new ManualResetEventSlim(false);
        int desiredReadable = 0;
        int desiredAttempts = 0;

        byte[] ReadBytes(string path)
        {
            if (string.Equals(path, second, StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref desiredAttempts);
                if (Volatile.Read(ref desiredReadable) == 0)
                {
                    throw new IOException("Injected unavailable desired library.");
                }
            }

            return File.ReadAllBytes(path);
        }

        using var store = NewStore(
            first,
            ReadBytes,
            log: SignalWhenLogged("Retrying in 30000 ms.", slowRecoveryScheduled),
            recoveryInterval: TimeSpan.FromSeconds(30));
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);
        store.Reloaded += _ =>
        {
            if (store.Current.Map.ContainsKey("!second"))
            {
                desiredReloaded.Set();
            }
        };

        Assert.IsFalse(store.Configure(second).Succeeded);
        Assert.IsTrue(store.IsWatching, "Single-track watches the desired folder while keeping the prior snapshot live.");
        Assert.AreEqual(first, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!first"));
        Assert.IsTrue(slowRecoveryScheduled.Wait(TimeSpan.FromSeconds(5)), "Fast retries did not degrade to slow recovery.");
        Assert.AreEqual(3, Volatile.Read(ref desiredAttempts));
        Assert.IsTrue(store.IsRecoveryArmed);

        // Repairing the desired file fires its watcher and activates it without waiting for the 30s recovery tick.
        Volatile.Write(ref desiredReadable, 1);
        File.WriteAllText(second, SnippetJson.Of("!second=new"));

        Assert.IsTrue(desiredReloaded.Wait(TimeSpan.FromSeconds(5)), "The desired watcher did not activate the repaired file.");
        Assert.AreEqual(second, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!second"));
        Assert.IsFalse(store.Current.Map.ContainsKey("!first"));
        Assert.IsTrue(SpinWait.SpinUntil(() => !store.IsRecoveryArmed, TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void WatcherEventRecoversFailedCaseSensitivityInASingleReadAfterFileBecomesReadable()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "Key=first", "key=second");

        string[] contents = ["Key=first", "key=second"];
        using var slowRecoveryScheduled = new ManualResetEventSlim(false);
        using var recovered = new ManualResetEventSlim(false);
        int failReads = 0;
        int recoveryReads = -100;

        byte[] ReadBytes(string file)
        {
            if (Volatile.Read(ref failReads) != 0)
            {
                throw new IOException("Injected unreadable snippet file.");
            }

            if (Volatile.Read(ref recoveryReads) >= 0)
            {
                Interlocked.Increment(ref recoveryReads);
            }

            return SnippetJson.Bytes(Volatile.Read(ref contents));
        }

        using var store = NewStore(
            path,
            ReadBytes,
            log: SignalWhenLogged("Retrying in 30000 ms.", slowRecoveryScheduled),
            recoveryInterval: TimeSpan.FromSeconds(30));
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);

        Volatile.Write(ref failReads, 1);
        Assert.IsFalse(store.Configure(path, caseSensitive: false).Succeeded);
        Assert.IsTrue(slowRecoveryScheduled.Wait(TimeSpan.FromSeconds(5)), "Fast retries did not degrade to slow recovery.");
        Assert.AreEqual(2, store.Current.Map.Count, "The prior case-sensitive snapshot stays live until recovery succeeds.");

        Volatile.Write(ref contents, ["Key=fallback", "key=desired"]);
        Volatile.Write(ref failReads, 0);
        Interlocked.Exchange(ref recoveryReads, 0);
        store.Reloaded += _ =>
        {
            if (store.Current.Map.Count == 1 && store.Current.Map.TryGetValue("KEY", out string? value) && value == "desired")
            {
                recovered.Set();
            }
        };
        store.ScheduleReload();

        Assert.IsTrue(recovered.Wait(TimeSpan.FromSeconds(5)), "The desired case-insensitive state was not committed.");
        Assert.IsFalse(store.CaseSensitive);
        Assert.AreEqual(1, store.Current.Map.Count);
        Assert.IsTrue(store.Current.Map.TryGetValue("KEY", out string? replacement));
        Assert.AreEqual("desired", replacement);
        Assert.AreEqual(1, Volatile.Read(ref recoveryReads), "Single-track reconciliation reads the file once directly under the desired comparison.");
    }

    [TestMethod]
    public void EditingOldFileAfterConfigureDoesNotReloadOldPath()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "first.json", "!first=old");
        string second = Write(scratch, "second.json", "!second=new");

        int firstReadsAfterCommit = 0;
        int trackFirstReads = 0;
        byte[] ReadBytes(string path)
        {
            if (Volatile.Read(ref trackFirstReads) != 0
                && string.Equals(path, first, StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref firstReadsAfterCommit);
            }

            return File.ReadAllBytes(path);
        }

        using var store = NewStore(first, ReadBytes);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);
        Assert.IsTrue(store.Configure(second).Succeeded);
        Assert.AreEqual(second, store.FilePath);

        Volatile.Write(ref trackFirstReads, 1);
        File.WriteAllText(first, SnippetJson.Of("!first=edited"));
        Thread.Sleep(200);

        Assert.AreEqual(0, Volatile.Read(ref firstReadsAfterCommit));
        Assert.AreEqual(second, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!second"));
        Assert.IsFalse(store.Current.Map.ContainsKey("!first"));
    }

    [TestMethod]
    public void AHealthyStoreHasNoRecoveryTicking()
    {
        // Recovery used to tick every 30 seconds for the life of the engine, even with the file loaded and watched.
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var store = NewStore(path, retryDelay: TimeSpan.FromSeconds(30), maxReloadAttempts: 1);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsFalse(store.IsRecoveryArmed, "Nothing ticks before watching starts.");
        Assert.IsTrue(store.StartWatching().Succeeded);
        Assert.IsTrue(store.IsWatching);
        Assert.IsFalse(store.IsRecoveryArmed, "Loaded and watched, nothing ticks.");

        using var reloaded = new ManualResetEventSlim(false);
        store.Reloaded += _ => reloaded.Set();
        File.WriteAllText(path, SnippetJson.Of("!new=after"));
        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The change wasn't loaded.");
        Assert.IsFalse(store.IsRecoveryArmed, "A reload leaves nothing ticking.");

        // Configuring to an unavailable folder leaves the store unwatched with recovery armed.
        string missing = Path.Combine(scratch.Path, "missing-folder", "snippets.json");
        Assert.IsFalse(store.Configure(missing).Succeeded);
        Assert.IsFalse(store.IsWatching);
        Assert.IsTrue(store.IsRecoveryArmed, "Unwatched, recovery ticks.");
    }

    [TestMethod]
    public void ChangeDuringInitialWatchReadTriggersFollowUpReload()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var reloaded = new ManualResetEventSlim(false);
        int useUpdatedContents = 0;
        int reads = 0;
        SnippetStore? store = null;

        byte[] ReadBytes(string file)
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                Volatile.Write(ref useUpdatedContents, 1);
                store!.ScheduleReload();
                return SnippetJson.Bytes("!old=before");
            }

            return SnippetJson.Bytes(Volatile.Read(ref useUpdatedContents) == 0 ? "!old=before" : "!new=after");
        }

        store = NewStore(path, ReadBytes);
        using (store)
        {
            store.Reloaded += _ =>
            {
                if (store.Current.Map.ContainsKey("!new"))
                {
                    reloaded.Set();
                }
            };

            Assert.IsTrue(store.StartWatching().Succeeded);
            Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The change during the initial watch read was dropped.");
            Assert.IsTrue(store.Current.Map.ContainsKey("!new"));
            Assert.IsFalse(store.Current.Map.ContainsKey("!old"));
        }
    }

    [TestMethod]
    public void ChangesDuringInitialWatchReadCoalesceIntoOneFollowUpReload()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var reloaded = new ManualResetEventSlim(false);
        int useUpdatedContents = 0;
        int reads = 0;
        SnippetStore? store = null;

        byte[] ReadBytes(string file)
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                Volatile.Write(ref useUpdatedContents, 1);
                store!.ScheduleReload();
                store.ScheduleReload();
                store.ScheduleReload();
                return SnippetJson.Bytes("!old=before");
            }

            return SnippetJson.Bytes(Volatile.Read(ref useUpdatedContents) == 0 ? "!old=before" : "!new=after");
        }

        store = NewStore(path, ReadBytes, debounceDelay: TimeSpan.FromMilliseconds(20));
        using (store)
        {
            store.Reloaded += _ => reloaded.Set();

            Assert.IsTrue(store.StartWatching().Succeeded);
            Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The coalesced follow-up reload did not run.");
            Thread.Sleep(100);
            Assert.AreEqual(2, Volatile.Read(ref reads));
            Assert.IsTrue(store.Current.Map.ContainsKey("!new"));
            Assert.IsFalse(store.Current.Map.ContainsKey("!old"));
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FailedRepointOrCaseSensitivityHandoffKeepsPriorStateAndWatchesDesiredTarget(bool repoint)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "first.json", "Key=first", "key=second");
        string second = Write(scratch, "second.json", "!second=new");

        // Single-track watches the desired folder before reading once; a read failure keeps the prior snapshot live.
        int failHandoff = 0;
        int transitionReads = 0;
        byte[] ReadBytes(string path)
        {
            if (Volatile.Read(ref failHandoff) != 0
                && string.Equals(path, repoint ? second : first, StringComparison.OrdinalIgnoreCase)
                && Interlocked.Increment(ref transitionReads) == 1)
            {
                throw new IOException("Injected handoff read failure.");
            }

            return File.ReadAllBytes(path);
        }

        using var store = NewStore(first, ReadBytes, retryDelay: TimeSpan.FromSeconds(30));
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);
        Assert.IsTrue(store.IsWatching);
        Volatile.Write(ref failHandoff, 1);

        SnippetStore.TransitionResult result = repoint ? store.Configure(second) : store.Configure(first, caseSensitive: false);

        Assert.AreEqual(SnippetStore.TransitionStatus.Failed, result.Status);
        Assert.IsInstanceOfType<IOException>(result.Error);
        Assert.IsTrue(store.HasLoadedState);
        Assert.AreEqual(first, store.FilePath);
        Assert.AreEqual(2, store.Current.Map.Count);
        Assert.IsFalse(store.Current.Map.TryGetValue("KEY", out _), "The old case-sensitive lookup must remain live.");
        Assert.IsFalse(store.Current.Map.ContainsKey("!second"));
        Assert.IsTrue(store.IsWatching, "The desired target remains watched so fixing it activates immediately.");
    }

    [TestMethod]
    public void WatcherRegistrationFailureIsExplicitAndKeepsLoadedState()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!ready=loaded");
        string missing = Path.Combine(scratch.Path, "missing-folder", "snippets.json");

        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var store = NewStore(path, retryDelay: TimeSpan.FromSeconds(30), log: logs.Enqueue);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);

        SnippetStore.TransitionResult result = store.Configure(missing);

        Assert.AreEqual(SnippetStore.TransitionStatus.Failed, result.Status);
        Assert.IsInstanceOfType<DirectoryNotFoundException>(result.Error);
        Assert.IsTrue(store.HasLoadedState);
        Assert.IsFalse(store.IsWatching);
        Assert.AreEqual(path, store.FilePath);
        Assert.IsTrue(store.Current.Map.ContainsKey("!ready"));
        Assert.IsTrue(logs.Any(message => message.Contains("missing-folder", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void FailedReloadKeepsTheLoadedSnippetsUntilRetrySucceeds()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var attempted = new ManualResetEventSlim(false);
        using var releaseFailure = new ManualResetEventSlim(false);
        using var reloaded = new ManualResetEventSlim(false);
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        int obstructed = 0;
        int reloadEvents = 0;
        int reloadedCount = -1;

        byte[] ReadBytes(string file)
        {
            if (Volatile.Read(ref obstructed) != 0)
            {
                attempted.Set();
                if (!releaseFailure.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new IOException("The deterministic reload gate timed out.");
                }

                throw new IOException("Injected reload read failure.");
            }

            return File.ReadAllBytes(file);
        }

        using var store = NewStore(path, ReadBytes, maxReloadAttempts: 4, log: logs.Enqueue);
        Assert.AreEqual(1, store.Load().Count);
        File.WriteAllText(path, SnippetJson.Of("!current=new"));
        Volatile.Write(ref obstructed, 1);
        store.Reloaded += count =>
        {
            reloadedCount = count;
            Interlocked.Increment(ref reloadEvents);
            reloaded.Set();
        };

        try
        {
            store.ScheduleReload();
            Assert.IsTrue(attempted.Wait(TimeSpan.FromSeconds(5)), "The first reload read did not start.");
            Assert.IsTrue(store.Current.Map.ContainsKey("!old"));
            Assert.IsFalse(store.Current.Map.ContainsKey("!current"));
            Assert.AreEqual(0, Volatile.Read(ref reloadEvents), "A failed reload must not look successful.");

            Interlocked.Exchange(ref obstructed, 0);
            releaseFailure.Set();

            Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The bounded retry did not reload after the obstruction cleared.");
            Assert.AreEqual(1, reloadedCount);
            Assert.AreEqual(1, Volatile.Read(ref reloadEvents));
            Assert.IsTrue(store.Current.Map.ContainsKey("!current"));
            Assert.IsFalse(store.Current.Map.ContainsKey("!old"));
            Assert.IsTrue(logs.Any(message => message.Contains("Retrying", StringComparison.Ordinal)));
        }
        finally
        {
            releaseFailure.Set();
        }
    }

    [TestMethod]
    public void PublishedWatcherRetriesAnUnreadChangeAfterItsFastAttemptsAndStopsAfterRecovery()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");
        using var slowRetryScheduled = new ManualResetEventSlim(false);
        using var recovered = new ManualResetEventSlim(false);
        int obstructed = 0;
        int useNewContents = 0;
        int reads = 0;

        byte[] ReadBytes(string file)
        {
            Interlocked.Increment(ref reads);
            if (Volatile.Read(ref obstructed) != 0)
            {
                throw new IOException("The writer still holds the changed file.");
            }

            return SnippetJson.Bytes(Volatile.Read(ref useNewContents) == 0 ? "!old=before" : "!new=after");
        }

        TimeSpan recoveryInterval = TimeSpan.FromMilliseconds(150);
        using var store = NewStore(
            path,
            ReadBytes,
            maxReloadAttempts: 4,
            log: SignalWhenLogged("Retrying in 150 ms.", slowRetryScheduled),
            recoveryInterval: recoveryInterval);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);
        int healthyReads = Volatile.Read(ref reads);
        Thread.Sleep(recoveryInterval * 2);
        Assert.AreEqual(healthyReads, Volatile.Read(ref reads), "A healthy watched file isn't polled.");

        store.Reloaded += _ => recovered.Set();
        Volatile.Write(ref useNewContents, 1);
        Volatile.Write(ref obstructed, 1);
        store.ScheduleReload();
        Assert.IsTrue(slowRetryScheduled.Wait(TimeSpan.FromSeconds(5)), "Exhausted fast attempts must keep the unread change pending.");
        Assert.IsTrue(store.Current.Map.ContainsKey("!old"), "Failed reads keep the previous complete snapshot.");

        // No file event, size change or write-time change accompanies releasing an exclusive writer.
        Volatile.Write(ref obstructed, 0);
        Assert.IsTrue(recovered.Wait(TimeSpan.FromSeconds(5)), "The same pending change wasn't read after the writer released it.");
        Assert.IsTrue(store.Current.Map.ContainsKey("!new"));
        Assert.IsFalse(store.Current.Map.ContainsKey("!old"));
        int recoveredReads = Volatile.Read(ref reads);
        Thread.Sleep(recoveryInterval * 2);
        Assert.AreEqual(recoveredReads, Volatile.Read(ref reads), "A successful read consumes the pending change and stops retrying.");
    }

    [TestMethod]
    public void WatcherReloadStopsAfterItsBoundedFailureCount()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var stopped = new ManualResetEventSlim(false);
        int failing = 0;
        int attempts = 0;
        int reloadEvents = 0;
        byte[] ReadBytes(string file)
        {
            if (Volatile.Read(ref failing) != 0)
            {
                Interlocked.Increment(ref attempts);
                throw new IOException("Injected persistent read failure.");
            }

            return File.ReadAllBytes(file);
        }

        using var store = NewStore(path, ReadBytes, log: SignalWhenLogged("Stopped retrying", stopped));
        Assert.AreEqual(1, store.Load().Count);
        Volatile.Write(ref failing, 1);
        store.Reloaded += _ => Interlocked.Increment(ref reloadEvents);

        store.ScheduleReload();

        Assert.IsTrue(stopped.Wait(TimeSpan.FromSeconds(5)), "The retry cycle did not reach its stop condition.");
        Assert.AreEqual(3, Volatile.Read(ref attempts));
        Thread.Sleep(100);
        Assert.AreEqual(3, Volatile.Read(ref attempts), "No unbounded retry may remain scheduled.");
        Assert.AreEqual(0, Volatile.Read(ref reloadEvents));
        Assert.IsTrue(store.Current.Map.ContainsKey("!old"));
    }

    [TestMethod]
    public void DisposeCancelsAPendingReloadRetry()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!old=before");

        using var attempted = new ManualResetEventSlim(false);
        using var releaseFailure = new ManualResetEventSlim(false);
        using var retried = new ManualResetEventSlim(false);
        using var cancelled = new ManualResetEventSlim(false);
        int failing = 0;
        int attempts = 0;
        int reloadEvents = 0;
        byte[] ReadBytes(string file)
        {
            if (Volatile.Read(ref failing) != 0)
            {
                int attempt = Interlocked.Increment(ref attempts);
                if (attempt > 1)
                {
                    retried.Set();
                }

                attempted.Set();
                if (!releaseFailure.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new IOException("The deterministic dispose gate timed out.");
                }

                throw new IOException("Injected reload read failure.");
            }

            return File.ReadAllBytes(file);
        }

        var store = NewStore(path, ReadBytes, maxReloadAttempts: 4, log: SignalWhenLogged("was disposed", cancelled));
        try
        {
            Assert.AreEqual(1, store.Load().Count);
            Volatile.Write(ref failing, 1);
            store.Reloaded += _ => Interlocked.Increment(ref reloadEvents);
            store.ScheduleReload();
            Assert.IsTrue(attempted.Wait(TimeSpan.FromSeconds(5)), "The failing reload did not start.");

            store.Dispose();
            releaseFailure.Set();

            Assert.IsTrue(cancelled.Wait(TimeSpan.FromSeconds(5)), "The in-flight failure did not observe disposal.");
            Assert.IsFalse(retried.IsSet, "Disposal must cancel every pending retry.");
            Assert.AreEqual(1, Volatile.Read(ref attempts));
            Assert.AreEqual(0, Volatile.Read(ref reloadEvents));
            Assert.IsTrue(store.Current.Map.ContainsKey("!old"));
        }
        finally
        {
            releaseFailure.Set();
            store.Dispose();
        }
    }

    [TestMethod]
    public void SettingsAndTheEngineAgreeOnTheSnippetFile()
    {
        Assert.AreEqual("snippets.json", SnippetPathResolution.DefaultFileName);
        Assert.AreEqual(SnippetPathResolution.DefaultFileName, Path.GetFileName(SnippetStore.ResolveDefaultPath()));
    }

    [TestMethod]
    public void ParsingAndRepointingKeepTheLiveStoreObject()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string first = Write(scratch, "a.json", "#one=first");
        string second = Write(scratch, "b.json", "#two=second", "#three=third");

        using var store = new SnippetStore(first);
        Assert.AreEqual(1, store.Load().Count);
        Assert.IsTrue(store.Current.Map.ContainsKey("#one"));
        SnippetStore.TransitionResult repoint = store.Configure(second);
        Assert.AreEqual(SnippetStore.TransitionStatus.Succeeded, repoint.Status);
        Assert.AreEqual(2, repoint.Count);
        Assert.IsTrue(store.Current.Map.ContainsKey("#two"));
        Assert.IsFalse(store.Current.Map.ContainsKey("#one"));
        SnippetStore.TransitionResult unchanged = store.Configure(second);
        Assert.AreEqual(SnippetStore.TransitionStatus.Unchanged, unchanged.Status);
    }

    [TestMethod]
    public void ConfigureUpdatesCaseSensitivityAndLoadPicksUpEdits()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "a.json", "#one=first");
        using var store = new SnippetStore(path);
        Assert.AreEqual(1, store.Load().Count);
        Assert.IsTrue(store.CaseSensitive);
        SnippetStore.Snapshot loaded = store.Current;

        Assert.IsTrue(store.Configure(path, caseSensitive: false).Succeeded);
        Assert.IsFalse(store.CaseSensitive);
        Assert.AreNotSame(loaded, store.Current, "Other matching rules get snippets of their own.");
        Assert.AreEqual("first", store.Current.Map["#ONE"]);
        Assert.AreEqual(SnippetStore.TransitionStatus.Unchanged, store.Configure(path, caseSensitive: false).Status);

        File.WriteAllText(path, SnippetJson.Of("#one=changed"));
        Assert.AreEqual(1, store.Load().Count);
        Assert.IsTrue(store.Current.Map.TryGetValue("#ONE", out string? replacement));
        Assert.AreEqual("changed", replacement);
    }

    [TestMethod]
    public void AWatcherReloadLetsTheSnippetsBeforeItGo()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "a.json", "#one=first");
        using var reloaded = new ManualResetEventSlim(false);
        using SnippetStore store = NewStore(path);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);
        WeakReference before = WeakCurrent(store);
        store.Reloaded += _ =>
        {
            if (store.Current.Map.ContainsKey("#two"))
            {
                reloaded.Set();
            }
        };

        File.WriteAllText(path, SnippetJson.Of("#two=second"));

        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)), "The watcher didn't reload the file.");
        Assert.IsTrue(
            SpinWait.SpinUntil(
                () =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    return !before.IsAlive;
                },
                TimeSpan.FromSeconds(5)),
            "The watcher keeps the snippets it started with.");
    }

    [TestMethod]
    public void ConfiguredPathFallsBackOnlyOnBlankAndInvalidValues()
    {
        string defaultPath = SnippetStore.ResolveDefaultPath();
        Assert.AreEqual(defaultPath, SnippetStore.ResolveConfiguredPathInfo(null, null).FilePath);
        Assert.AreEqual(defaultPath, SnippetStore.ResolveConfiguredPathInfo("   ", null).FilePath);
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string host = Path.Combine(scratch.Path, "host");
        string hostFile = Path.Combine(host, "snippets.json");
        Assert.AreEqual(hostFile, SnippetStore.ResolveConfiguredPathInfo(null, host).FilePath);
        Assert.AreEqual(defaultPath, SnippetStore.ResolveConfiguredPathInfo(null, "::\0 not a path").FilePath);

        // A value the shared selector rejects falls back to the host folder.
        Assert.AreEqual(hostFile, SnippetStore.ResolveConfiguredPathInfo(@"C:\" + new string('x', 40_000), host).FilePath);
        Assert.AreEqual(hostFile, SnippetStore.ResolveConfiguredPathInfo("relative.json", host).FilePath);

        // Any other path is the snippets file, even one that can't be there: it's reported, and nothing is created.
        string notAFolder = Path.Combine(Write(scratch, "file.json"), "inside.json");
        Assert.AreEqual(notAFolder, SnippetStore.ResolveConfiguredPathInfo(notAFolder, host).FilePath);
        string badName = Path.Combine(scratch.Path, "a<b", "snippets.json");
        Assert.AreEqual(badName, SnippetStore.ResolveConfiguredPathInfo(badName, host).FilePath);
        Assert.IsFalse(Directory.Exists(Path.Combine(scratch.Path, "a<b")));
    }

    [TestMethod]
    public void TheDefaultLocationGetsTheStarterInJson()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "default", SnippetPathResolution.DefaultFileName);
        using var store = new SnippetStore(path, isDefault: true);

        Assert.AreEqual(6, store.Load().Count);
        Assert.AreEqual(TextExpanderStarter.Content, File.ReadAllText(path));
        byte[] bytes = File.ReadAllBytes(path);
        Assert.AreNotEqual(0xEF, bytes[0], "No byte order mark.");
        StringAssert.StartsWith(TextExpanderStarter.Content, "{" + Environment.NewLine + "  \"version\": 1," + Environment.NewLine + "  \"snippets\": [");

        // Deleted while PowerToys runs, it isn't written again: the snippets already read stay until the file is back.
        File.Delete(path);
        Assert.IsFalse(store.Load().Succeeded);
        Assert.IsFalse(File.Exists(path));
        Assert.AreEqual(6, store.Current.Map.Count);

        // PowerToys starting again with no file writes it, the same.
        using var restarted = new SnippetStore(path, isDefault: true);
        Assert.AreEqual(6, restarted.Load().Count);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
    }

    [TestMethod]
    public void ASaveThatDeletesTheDefaultFileAndRenamesACopyIntoPlaceIsNotLostToTheStarter()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, SnippetPathResolution.DefaultFileName, "!mine=Mine");
        using var saved = new ManualResetEventSlim(false);
        using var store = new SnippetStore(path, isDefault: true);
        store.Reloaded += _ =>
        {
            if (store.Current.Map.ContainsKey("!saved"))
            {
                saved.Set();
            }
        };
        Assert.AreEqual(1, store.Load().Count);
        Assert.IsTrue(store.StartWatching().Succeeded);

        // An editor that saves by writing a copy, deleting the file and renaming the copy into place. A read while the
        // file is away, as the watcher's for the deletion, must not write the starter, which would make the rename fail.
        string copy = path + ".saving";
        File.WriteAllText(copy, SnippetJson.Of("!saved=Saved"));
        File.Delete(path);
        Assert.IsFalse(store.Load().Succeeded);
        Assert.IsFalse(File.Exists(path), "No starter is written while the file is away.");
        Assert.AreEqual("Mine", store.Current.Map["!mine"], "The snippets already read stay.");

        File.Move(copy, path, overwrite: false);

        Assert.IsTrue(saved.Wait(TimeSpan.FromSeconds(5)), "The watcher didn't load the saved file.");
        Assert.AreEqual("Saved", store.Current.Map["!saved"]);
        Assert.AreEqual(1, store.Current.Map.Count, "No starter snippets.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AFailedRepointDoesNotReinitializeThePublishedDefaultDuringASave(bool failWatcherRegistration)
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string current = Write(scratch, SnippetPathResolution.DefaultFileName, "!mine=Mine");
        string next = failWatcherRegistration
            ? Path.Combine(scratch.Path, "missing-folder", "next.json")
            : Write(scratch, "next.json", "!next=Next");
        if (!failWatcherRegistration)
        {
            File.WriteAllText(next, "{");
        }

        using var store = NewStore(current, isDefault: true, maxReloadAttempts: 4, recoveryInterval: TimeSpan.FromSeconds(30));
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.StartWatching().Succeeded);

        Assert.IsFalse(store.Configure(next).Succeeded);
        Assert.AreEqual(current, store.FilePath);
        Assert.AreEqual("Mine", store.Current.Map["!mine"], "A failed switch keeps the default library's snapshot live.");
        Assert.AreEqual(!failWatcherRegistration, store.IsWatching);

        // Returning to the default path while an external editor has temporarily deleted it must not recreate the starter.
        string saving = current + ".saving";
        File.WriteAllText(saving, SnippetJson.Of("!saved=Saved"));
        File.Delete(current);
        Assert.IsFalse(store.Configure(current, isDefault: true).Succeeded);
        Assert.IsFalse(File.Exists(current), "A failed switch must not put starters in the external save's destination.");
        Assert.AreEqual("Mine", store.Current.Map["!mine"]);

        File.Move(saving, current, overwrite: false);
        Assert.IsTrue(SpinWait.SpinUntil(() => store.Current.Map.ContainsKey("!saved"), TimeSpan.FromSeconds(5)));
        Assert.AreEqual(1, store.Current.Map.Count, "The saved library contains no starter snippets.");
    }

    [TestMethod]
    public void AChosenFileThatIsMissingIsNeverCreatedAndHasNoSnippets()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();

        // In a folder that's there, and in one that isn't, such as a OneDrive folder before OneDrive starts at sign-in.
        string inFolder = Path.Combine(scratch.Path, "work.json");
        string folderGone = Path.Combine(scratch.Path, "OneDrive", "Text Expander", "work.json");
        foreach (string path in new[] { inFolder, folderGone })
        {
            SnippetPathResolution resolution = SnippetStore.ResolveConfiguredPathInfo(path, null);
            Assert.IsFalse(resolution.IsDefault);
            using SnippetStore store = NewStore(resolution.FilePath, isDefault: resolution.IsDefault, log: logs.Enqueue);

            SnippetStore.TransitionResult first = store.Load();
            SnippetStore.TransitionResult second = store.Load();

            Assert.IsTrue(first.Succeeded, path);
            Assert.AreEqual(0, first.Count);
            Assert.IsTrue(second.Succeeded);
            Assert.IsTrue(store.HasLoadedState, "No snippets is the state, not a failure that keeps old snippets.");
            Assert.AreEqual(0, store.Current.Map.Count);
            Assert.AreEqual(path, store.FilePath);
            Assert.IsFalse(File.Exists(path), "No starter is written there.");
        }

        Assert.AreEqual(0, Directory.GetFiles(scratch.Path).Length);
        Assert.IsFalse(Directory.Exists(Path.Combine(scratch.Path, "OneDrive")), "No folder is created either.");
        Assert.AreEqual(2, logs.Count(message => message.Contains("has no snippets until", StringComparison.Ordinal)), "Logged once for each file.");
    }

    [TestMethod]
    public void AChosenFileThatDisappearsLeavesNoSnippetsAndComesBackWithTheFile()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "work.json", "!kept=Kept");
        using SnippetStore store = NewStore(path, maxReloadAttempts: 1);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.IsTrue(store.Current.Map.ContainsKey("!kept"));

        // Deleted on another PC, or moved: no snippets, rather than the old ones or a new starter.
        File.Delete(path);
        Assert.IsTrue(store.Load().Succeeded);
        Assert.AreEqual(0, store.Current.Map.Count);
        Assert.IsFalse(File.Exists(path));

        File.WriteAllText(path, SnippetJson.Of("!back=Back"));
        Assert.AreEqual(1, store.Load().Count);
        Assert.IsTrue(store.Current.Map.ContainsKey("!back"));
    }

    [TestMethod]
    public void TheWatcherLoadsAChosenFileThatArrivesLater()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "work.json");
        using var arrived = new ManualResetEventSlim(false);
        using SnippetStore store = NewStore(path);
        store.Reloaded += count =>
        {
            if (count == 1)
            {
                arrived.Set();
            }
        };

        Assert.AreEqual(0, store.Load().Count);
        Assert.IsTrue(store.StartWatching().Succeeded);
        Assert.IsTrue(store.IsWatching, "The folder is there, so the file is watched for.");

        File.WriteAllText(path, SnippetJson.Of("!arrived=Arrived"));

        Assert.IsTrue(arrived.Wait(TimeSpan.FromSeconds(5)), "The file wasn't loaded when it arrived.");
        Assert.IsTrue(store.Current.Map.ContainsKey("!arrived"));
    }

    [TestMethod]
    public void RecoveryQuietlyLoadsAFileWhoseFolderArrivesLater()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string folder = Path.Combine(scratch.Path, "OneDrive", "Text Expander");
        string path = Path.Combine(folder, "work.json");
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var recovered = new ManualResetEventSlim(false);
        int reads = 0;
        byte[] ReadBytes(string file)
        {
            Interlocked.Increment(ref reads);
            return File.ReadAllBytes(file);
        }

        using SnippetStore store = NewStore(path, ReadBytes, maxReloadAttempts: 1, log: logs.Enqueue, recoveryInterval: TimeSpan.FromMilliseconds(50));
        store.Reloaded += count =>
        {
            if (count == 1)
            {
                recovered.Set();
            }
        };

        Assert.AreEqual(0, store.Load().Count);
        Assert.IsFalse(store.StartWatching().Succeeded, "There's no folder to watch yet.");
        Assert.IsTrue(store.IsRecoveryArmed, "With nothing watched, recovery ticks.");
        int logged = logs.Count;
        Thread.Sleep(250);
        Assert.IsTrue(store.IsRecoveryArmed, "Recovery stays armed while the folder is absent.");
        Assert.AreEqual(logged, logs.Count, "Each try is quiet.");
        Assert.IsFalse(Directory.Exists(folder), "Recovery creates nothing.");

        Directory.CreateDirectory(folder);
        File.WriteAllText(path, SnippetJson.Of("!synced=Synced"));

        Assert.IsTrue(recovered.Wait(TimeSpan.FromSeconds(5)), "The file wasn't loaded once its folder arrived.");
        Assert.IsTrue(store.Current.Map.ContainsKey("!synced"));
        Assert.IsTrue(store.IsWatching);
        Assert.IsTrue(SpinWait.SpinUntil(() => !store.IsRecoveryArmed, TimeSpan.FromSeconds(5)), "Recovered, nothing ticks.");

        // Loaded and watched, recovery stops reading.
        Thread.Sleep(200);
        int readsWhenLoaded = Volatile.Read(ref reads);
        Thread.Sleep(300);
        Assert.AreEqual(readsWhenLoaded, Volatile.Read(ref reads));
    }

    [TestMethod]
    public void RecoveryLoadsAFirstFileThatWasNotJsonOnceItIs()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, "work.json");
        File.WriteAllText(path, "!old=text format");
        using var recovered = new ManualResetEventSlim(false);
        using SnippetStore store = NewStore(path, maxReloadAttempts: 1, recoveryInterval: TimeSpan.FromMilliseconds(50));
        store.Reloaded += _ => recovered.Set();

        SnippetStore.TransitionResult load = store.Load();
        Assert.IsFalse(load.Succeeded);
        Assert.IsInstanceOfType<SnippetFileFormatException>(load.Error);
        Assert.IsFalse(store.HasLoadedState);
        Assert.IsFalse(store.StartWatching().Succeeded);
        Assert.AreEqual("!old=text format", File.ReadAllText(path), "A file that isn't JSON is never written over.");

        File.WriteAllText(path, SnippetJson.Of("!fixed=Fixed"));

        Assert.IsTrue(recovered.Wait(TimeSpan.FromSeconds(5)), "The fixed file wasn't loaded.");
        Assert.IsTrue(store.Current.Map.ContainsKey("!fixed"));
        Assert.IsTrue(store.IsWatching);
    }

    [TestMethod]
    public void StarterCreationDoesNotOverwriteAConcurrentWinner()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();

        for (int iteration = 0; iteration < 16; iteration++)
        {
            string path = Path.Combine(scratch.Path, $"race-{iteration}.json");
            string externalText = SnippetJson.Of($"!external{iteration}=kept");
            byte[] externalBytes = new System.Text.UTF8Encoding(false).GetBytes(externalText);
            using var start = new ManualResetEventSlim(false);

            Task<bool> starter = Task.Run(() =>
            {
                start.Wait();
                return TextExpanderStarter.TryCreateFile(path);
            });
            Task<bool> external = Task.Run(() =>
            {
                start.Wait();
                try
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    stream.Write(externalBytes);
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            });

            start.Set();
            Task.WaitAll(starter, external);

            Assert.AreNotEqual(starter.Result, external.Result, "Exactly one create-if-absent writer wins.");
            if (starter.Result)
            {
                Assert.AreEqual(TextExpanderStarter.Content, File.ReadAllText(path));
            }
            else
            {
                CollectionAssert.AreEqual(externalBytes, File.ReadAllBytes(path));
            }
        }

        Assert.AreEqual(0, Directory.GetFiles(scratch.Path, "*.tmp-*").Length);
    }

    [TestMethod]
    public void StartWatchingReadsTheFileOnceAndWatchesChanges()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Write(scratch, "snippets.json", "!Hi=hello");
        int reads = 0;
        byte[] ReadBytes(string file)
        {
            Interlocked.Increment(ref reads);
            return File.ReadAllBytes(file);
        }

        using var reloaded = new ManualResetEventSlim(false);
        using var store = new SnippetStore(
            path,
            isDefault: false,
            caseSensitive: false,
            ReadBytes,
            debounceDelay: TimeSpan.Zero,
            retryDelay: TimeSpan.FromMilliseconds(10),
            maxReloadAttempts: 3);
        store.Reloaded += _ => reloaded.Set();

        SnippetStore.TransitionResult result = store.StartWatching();

        Assert.IsTrue(result.Succeeded);
        Assert.IsTrue(store.IsWatching);
        Assert.IsFalse(store.IsRecoveryArmed);
        Assert.AreEqual(1, Volatile.Read(ref reads), "Startup should read the snippets file once after enabling the watcher.");
        Assert.AreEqual("hello", store.Current.Map["!HI"]);

        // Applying the same case-sensitivity setting afterwards must be a no-op with zero extra reads.
        Assert.AreEqual(SnippetStore.TransitionStatus.Unchanged, store.Configure(path, caseSensitive: false).Status);
        Assert.AreEqual(1, Volatile.Read(ref reads));

        File.WriteAllText(path, SnippetJson.Of("!Hi=updated"));
        Assert.IsTrue(reloaded.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual("updated", store.Current.Map["!HI"]);
    }

    [TestMethod]
    public void StarterSnippetsUseBangTriggersAndNoRuntimeInput()
    {
        using ScratchDirectory scratch = ScratchDirectory.Create();
        string path = Path.Combine(scratch.Path, SnippetPathResolution.DefaultFileName);
        using var store = new SnippetStore(path, isDefault: true);
        Assert.AreEqual(6, store.Load().Count);

        Dictionary<string, string> starters = SnippetStore.Parse(File.ReadAllBytes(path));
        CollectionAssert.AreEquivalent(StarterTriggers, starters.Keys.ToArray());
        Assert.AreEqual("{{date}}", starters["!ddate"]);
        Assert.AreEqual("{{time}}", starters["!ttime"]);
        Assert.AreEqual("{{datetime}}", starters["!ddt"]);
        Assert.AreEqual("{{isodate}}", starters["!isodate"]);
        Assert.AreEqual("Best regards,\nYour name", starters["!mysig"]);
        Assert.AreEqual("you@example.com", starters["!myemail"]);

        foreach ((string trigger, string replacement) in starters)
        {
            Assert.IsTrue(SnippetFile.IsValidTrigger(trigger, out _), trigger);

            // An accidental trigger must never paste the clipboard or open a prompt.
            IReadOnlyList<SnippetToken> tokens = SnippetTemplate.Parse(replacement);
            Assert.IsFalse(tokens.Any(token => token.Kind is SnippetTokenKind.Clipboard or SnippetTokenKind.Prompt), trigger);

            // Without word mode a trigger that prefixes another would always fire first.
            Assert.IsFalse(starters.Keys.Any(other => other != trigger && other.StartsWith(trigger, StringComparison.Ordinal)), trigger);
        }

        // An existing library is never replaced by the starters.
        string mine = SnippetJson.Of("!mine=kept");
        File.WriteAllText(path, mine);
        Assert.AreEqual(1, store.Load().Count);
        Assert.AreEqual(mine, File.ReadAllText(path));
    }

    /// <summary>A store with fast retries and no debounce, so failure and race tests run quickly.</summary>
    private static SnippetStore NewStore(
        string path,
        Func<string, byte[]>? readAllBytes = null,
        bool isDefault = false,
        TimeSpan? retryDelay = null,
        int maxReloadAttempts = 3,
        Action<string>? log = null,
        TimeSpan? debounceDelay = null,
        TimeSpan? recoveryInterval = null)
        => new(
            path,
            isDefault,
            caseSensitive: true,
            readAllBytes ?? File.ReadAllBytes,
            debounceDelay ?? TimeSpan.Zero,
            retryDelay ?? TimeSpan.FromMilliseconds(10),
            maxReloadAttempts,
            log,
            recoveryInterval);

    /// <summary>Writes a snippets file with <paramref name="snippets"/>, each given as trigger=replacement.</summary>
    private static string Write(ScratchDirectory scratch, string name, params string[] snippets)
    {
        string path = Path.Combine(scratch.Path, name);
        File.WriteAllText(path, SnippetJson.Of(snippets));
        return path;
    }

    /// <summary>Not inlined, so no local of the test's own keeps the snippets alive.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference WeakCurrent(SnippetStore store) => new(store.Current);

    private static Action<string> SignalWhenLogged(string text, ManualResetEventSlim signal)
        => message =>
        {
            if (message.Contains(text, StringComparison.Ordinal))
            {
                signal.Set();
            }
        };
}
