// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerAccent.Core.Tools;

namespace PowerAccent.Core.UnitTests;

[TestClass]
public sealed class CharactersUsageInfoTests
{
    private const string Accent = "ú";
    private const string OtherAccent = "ù";
    private static readonly string[] ExpectedMappingOrder = [Accent, OtherAccent];
    private static readonly string[] ExpectedRecencyOrder = [OtherAccent, Accent];
    private DirectoryInfo _directory = null!;

    private string UsagePath => Path.Combine(_directory.FullName, "UsageInfo.json");

    [TestInitialize]
    public void CreateUsageDirectory() => _directory = Directory.CreateTempSubdirectory();

    [TestCleanup]
    public void DeleteUsageDirectory() => _directory?.Delete(recursive: true);

    [TestMethod]
    public void CheckpointPersistsUsageWithoutAnExitSave()
    {
        var clock = new ManualTimeProvider();
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock);
        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(4));
        usage.IncrementUsageFrequency(Accent);
        Assert.IsFalse(File.Exists(UsagePath));

        // Later input does not push the first checkpoint back.
        clock.Advance(TimeSpan.FromSeconds(1));
        using var reopened = OpenHistory();
        Assert.AreEqual(2u, reopened.GetUsageFrequency(Accent));
        Assert.AreEqual(clock.GetUtcNow().AddSeconds(-1).ToUnixTimeSeconds(), reopened.GetLastUsageTimestamp(Accent));

        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(5));
        using var nextCheckpoint = OpenHistory();
        Assert.AreEqual(3u, nextCheckpoint.GetUsageFrequency(Accent));
    }

    [TestMethod]
    public void ClearCancelsPendingCheckpointAndDeletesSavedUsageWhileSortingIsDisabled()
    {
        var clock = new ManualTimeProvider();
        bool sortingEnabled = true;
        using var usage = new CharactersUsageInfo(UsagePath, () => sortingEnabled, clock);
        usage.IncrementUsageFrequency(Accent);
        usage.Save();
        usage.IncrementUsageFrequency(Accent);
        Assert.IsTrue(File.Exists(UsagePath));

        sortingEnabled = false;
        usage.Clear();
        clock.Advance(TimeSpan.Zero);
        Assert.IsFalse(File.Exists(UsagePath));

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.AreEqual(0u, usage.GetUsageFrequency(Accent));
        Assert.AreEqual(0L, usage.GetLastUsageTimestamp(Accent));
        Assert.IsFalse(File.Exists(UsagePath));
    }

    [TestMethod]
    public void FailedReplacementPreservesPreviousCheckpointAndRetriesWhenLoggingFails()
    {
        var clock = new ManualTimeProvider();
        int logAttempts = 0;
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock, (_, _) =>
        {
            logAttempts++;
            throw new IOException("Log write failed.");
        });
        usage.IncrementUsageFrequency(Accent);
        usage.Save();
        usage.IncrementUsageFrequency(Accent);

        // Allow direct writes, but deny the delete access needed to replace the file on Windows.
        using (new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, logAttempts);
            using var reopened = OpenHistory();
            Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
            Assert.HasCount(0, _directory.GetFiles("*.tmp"));
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        using var retried = OpenHistory();
        Assert.AreEqual(2u, retried.GetUsageFrequency(Accent));
    }

    [TestMethod]
    public void PersistentWriteFailureBacksOffUpToCapAndResetsOnInputOrResume()
    {
        var clock = new ManualTimeProvider();
        int logAttempts = 0;
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock, (_, _) => logAttempts++);
        usage.IncrementUsageFrequency(Accent);
        usage.Save();
        usage.IncrementUsageFrequency(Accent);

        using (new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            // Initial checkpoint fails and schedules retries with doubling delays up to the 30-minute cap.
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, logAttempts);

            TimeSpan[] expectedDelays =
            [
                TimeSpan.FromSeconds(30),
                TimeSpan.FromMinutes(1),
                TimeSpan.FromMinutes(2),
                TimeSpan.FromMinutes(4),
                TimeSpan.FromMinutes(8),
                TimeSpan.FromMinutes(16),
                TimeSpan.FromMinutes(30),
                TimeSpan.FromMinutes(30),
            ];

            foreach (var delay in expectedDelays)
            {
                int attemptsBeforeRetry = logAttempts;
                clock.Advance(delay - TimeSpan.FromSeconds(1));
                Assert.AreEqual(attemptsBeforeRetry, logAttempts);

                clock.Advance(TimeSpan.FromSeconds(1));
                Assert.AreEqual(attemptsBeforeRetry + 1, logAttempts);
            }

            // New input pulls the backed-off retry back to the normal checkpoint and resets the backoff.
            usage.IncrementUsageFrequency(Accent);
            clock.Advance(TimeSpan.FromSeconds(4));
            Assert.AreEqual(9, logAttempts);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(10, logAttempts);

            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.AreEqual(10, logAttempts);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(11, logAttempts);

            clock.Advance(TimeSpan.FromSeconds(59));
            Assert.AreEqual(11, logAttempts);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(12, logAttempts);

            // ResumeCheckpoint also pulls the backed-off retry forward and resets the backoff.
            usage.ResumeCheckpoint();
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.AreEqual(13, logAttempts);
        }

        clock.Advance(TimeSpan.FromSeconds(29));
        using (var beforeRetry = OpenHistory())
        {
            Assert.AreEqual(1u, beforeRetry.GetUsageFrequency(Accent));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using var recovered = OpenHistory();
        Assert.AreEqual(3u, recovered.GetUsageFrequency(Accent));
        Assert.AreEqual(13, logAttempts);
    }

    [TestMethod]
    public void MissingParentDirectoryIsTreatedAsMissingHistory()
    {
        var missingDirectory = Path.Combine(_directory.FullName, "Missing");
        var missingPath = Path.Combine(missingDirectory, "UsageInfo.json");
        var clock = new ManualTimeProvider();
        int logAttempts = 0;
        using var usage = new CharactersUsageInfo(missingPath, static () => true, clock, (_, _) => logAttempts++);

        // No pending history read should be scheduled or logged when the directory does not exist yet.
        usage.ResumeCheckpoint();
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.AreEqual(0, logAttempts);

        // Once the directory exists, subsequent usage saves without retrying a history read first.
        Directory.CreateDirectory(missingDirectory);
        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.AreEqual(0, logAttempts);

        using var reopened = new CharactersUsageInfo(missingPath, static () => true, new ManualTimeProvider());
        Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
    }

    [TestMethod]
    public void FailedDeletionRetriesWhileSortingIsDisabled()
    {
        WritePreviousHistory();
        var clock = new ManualTimeProvider();
        using var usage = new CharactersUsageInfo(UsagePath, static () => false, clock);

        using (new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            usage.Clear();
            clock.Advance(TimeSpan.Zero);
            Assert.IsTrue(File.Exists(UsagePath));
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.IsFalse(File.Exists(UsagePath));
    }

    [TestMethod]
    public void ReenablingSortingResumesPendingCheckpointWithoutNewInput()
    {
        var clock = new ManualTimeProvider();
        bool sortingEnabled = true;
        using var usage = new CharactersUsageInfo(UsagePath, () => sortingEnabled, clock);
        usage.IncrementUsageFrequency(Accent);
        sortingEnabled = false;

        clock.Advance(TimeSpan.FromSeconds(5));
        usage.Save();
        Assert.IsFalse(File.Exists(UsagePath));

        sortingEnabled = true;
        usage.ResumeCheckpoint();
        clock.Advance(TimeSpan.FromSeconds(5));
        using var reopened = OpenHistory();
        Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
    }

    [TestMethod]
    public void CheckpointMergesTemporarilyUnreadableHistoryOnlyOnce()
    {
        WritePreviousHistory();
        var originalContents = File.ReadAllText(UsagePath);
        var clock = new ManualTimeProvider();
        clock.Advance(TimeSpan.FromSeconds(10));
        using var exclusive = new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.None);
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock);
        usage.IncrementUsageFrequency(Accent);
        var lastSelection = clock.GetUtcNow().ToUnixTimeSeconds();
        clock.Advance(TimeSpan.FromSeconds(30));
        exclusive.Dispose();

        // The retry can now read and merge the old history, but cannot yet replace it.
        using (new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            Assert.AreEqual(originalContents, File.ReadAllText(UsagePath));
            Assert.AreEqual(3u, usage.GetUsageFrequency(Accent));
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        using var recovered = OpenHistory();
        Assert.AreEqual(3u, recovered.GetUsageFrequency(Accent));
        Assert.AreEqual(1u, recovered.GetUsageFrequency(OtherAccent));
        Assert.AreEqual(lastSelection, recovered.GetLastUsageTimestamp(Accent));

        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(5));
        using var nextCheckpoint = OpenHistory();
        Assert.AreEqual(4u, nextCheckpoint.GetUsageFrequency(Accent));
        Assert.AreEqual(1u, nextCheckpoint.GetUsageFrequency(OtherAccent));
    }

    [TestMethod]
    public void CheckpointRecoversUnreadableHistoryWithoutNewInput()
    {
        WritePreviousHistory();
        var clock = new ManualTimeProvider();
        using var exclusive = new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.None);
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock);
        usage.ResumeCheckpoint();
        Assert.AreEqual(0u, usage.GetUsageFrequency(Accent));
        exclusive.Dispose();

        clock.Advance(TimeSpan.FromSeconds(5));
        CollectionAssert.AreEqual(new[] { Accent, OtherAccent }, usage.SortByUsage([OtherAccent, Accent]));
    }

    [TestMethod]
    public void ClearDiscardsUnreadableHistoryEvenWhenNoCharactersWereSelected()
    {
        WritePreviousHistory();
        var clock = new ManualTimeProvider();
        bool sortingEnabled = false;
        using var exclusive = new FileStream(UsagePath, FileMode.Open, FileAccess.Read, FileShare.None);
        using var usage = new CharactersUsageInfo(UsagePath, () => sortingEnabled, clock);
        usage.Clear();
        exclusive.Dispose();
        clock.Advance(TimeSpan.Zero);
        Assert.IsFalse(File.Exists(UsagePath));

        sortingEnabled = true;
        usage.ResumeCheckpoint();
        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(5));
        using var reopened = OpenHistory();
        Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
        Assert.AreEqual(0u, reopened.GetUsageFrequency(OtherAccent));
    }

    [TestMethod]
    public void CheckpointCanReplaceInvalidJson()
    {
        File.WriteAllText(UsagePath, "{");
        var clock = new ManualTimeProvider();
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock);
        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(5));
        using var reopened = OpenHistory();
        Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
    }

    [TestMethod]
    public void SortByUsageUsesRecencyThenMappingOrderForEqualCounts()
    {
        var clock = new ManualTimeProvider();
        using var usage = new CharactersUsageInfo(UsagePath, static () => true, clock);
        usage.IncrementUsageFrequency(Accent);
        usage.IncrementUsageFrequency(OtherAccent);
        CollectionAssert.AreEqual(ExpectedMappingOrder, usage.SortByUsage(ExpectedMappingOrder));

        clock.Advance(TimeSpan.FromSeconds(1));
        usage.IncrementUsageFrequency(Accent);
        clock.Advance(TimeSpan.FromSeconds(1));
        usage.IncrementUsageFrequency(OtherAccent);
        CollectionAssert.AreEqual(ExpectedRecencyOrder, usage.SortByUsage(ExpectedMappingOrder));
    }

    private CharactersUsageInfo OpenHistory() => new(UsagePath, static () => true, new ManualTimeProvider());

    private void WritePreviousHistory()
    {
        using var usage = OpenHistory();
        usage.IncrementUsageFrequency(Accent);
        usage.IncrementUsageFrequency(Accent);
        usage.IncrementUsageFrequency(OtherAccent);
        usage.Save();
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch.AddDays(1);
        private Action? _fireIfDue;

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            _fireIfDue = timer.FireIfDue;
            return timer;
        }

        public void Advance(TimeSpan duration)
        {
            _now += duration;
            _fireIfDue?.Invoke();
        }

        private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
        {
            private DateTimeOffset? _deadline;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _deadline = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNow() + dueTime;
                return true;
            }

            public void FireIfDue()
            {
                if (_deadline is DateTimeOffset deadline && clock.GetUtcNow() >= deadline)
                {
                    _deadline = null;
                    callback(state);
                }
            }

            public void Dispose() => _deadline = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
