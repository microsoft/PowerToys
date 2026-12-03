// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class DebouncedFileWatcherTests
{
    private static readonly string[] SingleWatchedFile = ["snippets.json"];
    private static readonly string[] MultipleWatchedFiles = ["settings.json", "snippets.json"];

    [TestMethod]
    public void HealthyWatcherHasZeroIdleTimerWakeups()
    {
        var time = new ManualTimeProvider();
        var backend = new FakeWatcherBackend();
        int changedCount = 0;

        using var watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            SingleWatchedFile,
            () => Interlocked.Increment(ref changedCount),
            debounceMs: 250,
            slowRecoveryMs: 30_000,
            onError: null,
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ => backend);

        watcher.Start();

        Assert.IsTrue(watcher.IsWatching);
        Assert.IsTrue(backend.Started);
        Assert.IsFalse(watcher.IsTimerArmed, "Healthy watcher with no pending events must keep timer stopped.");
        Assert.AreEqual(0, time.ActiveTimerCount);

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.AreEqual(0, changedCount);
    }

    [TestMethod]
    public void BurstOfEventsCoalescesIntoSingleCallbackAndIgnoresUnrelatedFiles()
    {
        var time = new ManualTimeProvider();
        var backend = new FakeWatcherBackend();
        int changedCount = 0;

        using var watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            MultipleWatchedFiles,
            () => Interlocked.Increment(ref changedCount),
            debounceMs: 250,
            slowRecoveryMs: 30_000,
            onError: null,
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ => backend);

        watcher.Start();

        // Unrelated file events must not arm the timer or trigger callbacks.
        backend.RaiseFileChanged("other.tmp", null);
        backend.RaiseFileChanged("readme.txt", "old.txt");
        Assert.IsFalse(watcher.IsTimerArmed);

        // Rapid burst across watched files and rename target should coalesce into one callback.
        backend.RaiseFileChanged("SNIPPETS.JSON", null);
        time.Advance(TimeSpan.FromMilliseconds(100));
        backend.RaiseFileChanged("settings.json", null);
        time.Advance(TimeSpan.FromMilliseconds(100));
        backend.RaiseFileChanged("temp.tmp", "snippets.json");
        time.Advance(TimeSpan.FromMilliseconds(200));

        Assert.AreEqual(0, changedCount, "Debounce window was reset on each event in the burst.");
        Assert.IsTrue(watcher.IsTimerArmed);

        time.Advance(TimeSpan.FromMilliseconds(50));

        Assert.AreEqual(1, changedCount);
        Assert.IsFalse(watcher.IsTimerArmed, "Timer must return to stopped state after firing.");
    }

    [TestMethod]
    public void MissingDirectoryRecoversWhenFolderArrivesAndInvokesCallback()
    {
        var time = new ManualTimeProvider();
        bool folderExists = false;
        int factoryCalls = 0;
        int changedCount = 0;

        using var watcher = new DebouncedFileWatcher(
            @"C:\fake\missing",
            SingleWatchedFile,
            () => Interlocked.Increment(ref changedCount),
            debounceMs: 250,
            slowRecoveryMs: 30_000,
            onError: null,
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => folderExists,
            watcherFactory: _ =>
            {
                factoryCalls++;
                return new FakeWatcherBackend();
            });

        watcher.Start();

        Assert.IsFalse(watcher.IsWatching);
        Assert.IsTrue(watcher.IsTimerArmed);
        Assert.AreEqual(0, factoryCalls);
        Assert.AreEqual(0, changedCount);

        // First slow recovery tick while directory is still missing stays in recovery.
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.IsFalse(watcher.IsWatching);
        Assert.IsTrue(watcher.IsTimerArmed);
        Assert.AreEqual(0, factoryCalls);
        Assert.AreEqual(0, changedCount);

        // Directory arrives; next slow recovery tick attaches watcher, invokes onChanged, and stops timer.
        folderExists = true;
        time.Advance(TimeSpan.FromSeconds(30));

        Assert.IsTrue(watcher.IsWatching);
        Assert.AreEqual(1, factoryCalls);
        Assert.AreEqual(1, changedCount);
        Assert.IsFalse(watcher.IsTimerArmed, "Timer must stop once recovery succeeds.");
    }

    [TestMethod]
    public void WatcherErrorEntersSlowRecoveryAndReattaches()
    {
        var time = new ManualTimeProvider();
        var backends = new List<FakeWatcherBackend>();
        var errors = new List<Exception>();
        int changedCount = 0;

        using var watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            SingleWatchedFile,
            () => Interlocked.Increment(ref changedCount),
            debounceMs: 250,
            slowRecoveryMs: 10_000,
            onError: ex => errors.Add(ex),
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ =>
            {
                var b = new FakeWatcherBackend();
                backends.Add(b);
                return b;
            });

        watcher.Start();
        Assert.IsTrue(watcher.IsWatching);
        Assert.AreEqual(1, backends.Count);

        backends[0].RaiseError(new InternalBufferOverflowException("Buffer overflow"));

        Assert.IsFalse(watcher.IsWatching);
        Assert.IsTrue(backends[0].Disposed);
        Assert.AreEqual(1, errors.Count);
        Assert.IsTrue(watcher.IsTimerArmed);

        time.Advance(TimeSpan.FromSeconds(10));

        Assert.IsTrue(watcher.IsWatching);
        Assert.AreEqual(2, backends.Count);
        Assert.IsTrue(backends[1].Started);
        Assert.AreEqual(1, changedCount);
        Assert.IsFalse(watcher.IsTimerArmed);
    }

    [TestMethod]
    public void RequestRetrySchedulesAnotherDebouncedCallbackIncludingFromInsideCallback()
    {
        var time = new ManualTimeProvider();
        var backend = new FakeWatcherBackend();
        int changedCount = 0;
        DebouncedFileWatcher? watcher = null;

        watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            SingleWatchedFile,
            () =>
            {
                int count = Interlocked.Increment(ref changedCount);
                if (count == 1)
                {
                    watcher!.RequestRetry();
                }
            },
            debounceMs: 200,
            slowRecoveryMs: 30_000,
            onError: null,
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ => backend);

        using (watcher)
        {
            watcher.Start();

            watcher.RequestRetry();
            Assert.IsTrue(watcher.IsTimerArmed);

            time.Advance(TimeSpan.FromMilliseconds(200));
            Assert.AreEqual(1, changedCount);
            Assert.IsTrue(watcher.IsTimerArmed, "Retry requested inside onChanged must arm the next debounce tick.");

            time.Advance(TimeSpan.FromMilliseconds(200));
            Assert.AreEqual(2, changedCount);
            Assert.IsFalse(watcher.IsTimerArmed, "Timer must stop once retries finish.");
        }
    }

    [TestMethod]
    public void ExceptionThrownByOnChangedIsCaughtAndReportedToOnError()
    {
        var time = new ManualTimeProvider();
        var backend = new FakeWatcherBackend();
        var errors = new List<Exception>();

        using var watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            SingleWatchedFile,
            () => throw new InvalidOperationException("Simulated reload error"),
            debounceMs: 100,
            slowRecoveryMs: 30_000,
            onError: ex => errors.Add(ex),
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ => backend);

        watcher.Start();
        backend.RaiseFileChanged("snippets.json", null);
        time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.AreEqual(1, errors.Count);
        Assert.IsInstanceOfType<InvalidOperationException>(errors[0]);
        Assert.IsFalse(watcher.IsTimerArmed);
    }

    [TestMethod]
    public void DisposeStopsWatcherCancelsPendingTimerAndIsIdempotent()
    {
        var time = new ManualTimeProvider();
        var backend = new FakeWatcherBackend();
        int changedCount = 0;

        var watcher = new DebouncedFileWatcher(
            @"C:\fake\dir",
            SingleWatchedFile,
            () => Interlocked.Increment(ref changedCount),
            debounceMs: 250,
            slowRecoveryMs: 30_000,
            onError: null,
            startSlowRecoveryWhenMissing: true,
            timeProvider: time,
            directoryExists: _ => true,
            watcherFactory: _ => backend);

        watcher.Start();
        backend.RaiseFileChanged("snippets.json", null);
        Assert.IsTrue(watcher.IsTimerArmed);

        watcher.Dispose();
        watcher.Dispose();

        Assert.IsFalse(watcher.IsWatching);
        Assert.IsFalse(watcher.IsTimerArmed);
        Assert.IsTrue(backend.Disposed);

        // Events and retries after dispose must be safely ignored.
        backend.RaiseFileChanged("snippets.json", null);
        watcher.RequestRetry();
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.AreEqual(0, changedCount);

        _ = Assert.ThrowsException<ObjectDisposedException>(() => watcher.Start());
    }

    [TestMethod]
    public void RealFileSystemMissingFolderArrivalAndFileWriteTriggerCallback()
    {
        string root = Path.Combine(Path.GetTempPath(), "PowerToys.InputEngine.Tests", Guid.NewGuid().ToString("N"));
        string watchedDir = Path.Combine(root, "nested");
        string watchedFile = Path.Combine(watchedDir, "snippets.json");

        try
        {
            using var recoveredSignal = new ManualResetEventSlim();
            using var writtenSignal = new ManualResetEventSlim();
            int invocations = 0;

            using var watcher = new DebouncedFileWatcher(
                watchedDir,
                SingleWatchedFile,
                () =>
                {
                    int n = Interlocked.Increment(ref invocations);
                    if (n == 1)
                    {
                        recoveredSignal.Set();
                    }
                    else
                    {
                        writtenSignal.Set();
                    }
                },
                debounceMs: 50,
                slowRecoveryMs: 100);

            watcher.Start();
            Assert.IsFalse(watcher.IsWatching);

            Directory.CreateDirectory(watchedDir);
            Assert.IsTrue(recoveredSignal.Wait(TimeSpan.FromSeconds(10)), "Watcher should recover when folder is created.");
            Assert.IsTrue(watcher.IsWatching);

            File.WriteAllText(watchedFile, "{\"snippets\":[]}");
            Assert.IsTrue(writtenSignal.Wait(TimeSpan.FromSeconds(10)), "Watcher should fire callback when watched file is written.");
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FakeWatcherBackend : DebouncedFileWatcher.IWatcherBackend
    {
        public event Action<string?, string?>? FileChanged;

        public event Action<Exception>? ErrorOccurred;

        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public void Start()
        {
            Started = true;
        }

        public void RaiseFileChanged(string? name, string? oldName)
        {
            FileChanged?.Invoke(name, oldName);
        }

        public void RaiseError(Exception error)
        {
            ErrorOccurred?.Invoke(error);
        }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];
        private long _nowMs;

        public int ActiveTimerCount => _timers.Count(t => t.IsActive);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            _ = timer.Change(dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            long targetMs = _nowMs + (long)delta.TotalMilliseconds;
            while (true)
            {
                ManualTimer? next = null;
                foreach (ManualTimer timer in _timers)
                {
                    if (timer.DueAtMs is long due && due <= targetMs && (next is null || due < next.DueAtMs!.Value))
                    {
                        next = timer;
                    }
                }

                if (next is null)
                {
                    break;
                }

                _nowMs = next.DueAtMs!.Value;
                next.Fire();
            }

            _nowMs = targetMs;
        }

        private sealed class ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state) : ITimer
        {
            private bool _disposed;

            public long? DueAtMs { get; private set; }

            public bool IsActive => !_disposed && DueAtMs.HasValue;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _ = period;
                if (_disposed)
                {
                    return false;
                }

                DueAtMs = dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : provider._nowMs + Math.Max(0L, (long)dueTime.TotalMilliseconds);
                return true;
            }

            public void Fire()
            {
                if (_disposed)
                {
                    return;
                }

                DueAtMs = null;
                callback(state);
            }

            public void Dispose()
            {
                _disposed = true;
                DueAtMs = null;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
