// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerAccent.Core.Tools;

namespace PowerAccent.Core.UnitTests;

[TestClass]
public sealed class CharactersUsageInfoTests
{
    private const string Accent = "ú";
    private const string UsageFileName = "UsageInfo.json";

    [TestMethod]
    public void CheckpointPersistsUsageWithoutAnExitSave()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, UsageFileName);
            var clock = new ManualTimeProvider();
            using var usage = new CharactersUsageInfo(path, static () => true, clock);
            usage.IncrementUsageFrequency(Accent);
            clock.Advance(TimeSpan.FromSeconds(4));
            usage.IncrementUsageFrequency(Accent);
            Assert.IsFalse(File.Exists(path));

            // Later input does not push the first checkpoint back.
            clock.Advance(TimeSpan.FromSeconds(1));
            using var reopened = new CharactersUsageInfo(path, static () => true, TimeProvider.System);
            Assert.AreEqual(2u, reopened.GetUsageFrequency(Accent));
            Assert.AreEqual(clock.GetUtcNow().AddSeconds(-1).ToUnixTimeSeconds(), reopened.GetLastUsageTimestamp(Accent));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ClearCancelsPendingCheckpointAndDeletesSavedUsage()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, UsageFileName);
            var clock = new ManualTimeProvider();
            using var usage = new CharactersUsageInfo(path, static () => true, clock);
            usage.IncrementUsageFrequency(Accent);
            usage.Save();
            usage.IncrementUsageFrequency(Accent);
            Assert.IsTrue(File.Exists(path));

            usage.Clear();
            clock.Advance(TimeSpan.Zero);
            clock.Advance(TimeSpan.FromSeconds(10));

            Assert.IsTrue(usage.Empty());
            Assert.AreEqual(0L, usage.GetLastUsageTimestamp(Accent));
            Assert.IsFalse(File.Exists(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void FailedReplacementPreservesPreviousCheckpointAndCanRetry()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, UsageFileName);
            var clock = new ManualTimeProvider();
            using var usage = new CharactersUsageInfo(path, static () => true, clock);
            usage.IncrementUsageFrequency(Accent);
            usage.Save();
            usage.IncrementUsageFrequency(Accent);

            // On Windows, denying delete access prevents the destination file from being replaced.
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                clock.Advance(TimeSpan.FromSeconds(5));
                using var reopened = new CharactersUsageInfo(path, static () => true, TimeProvider.System);
                Assert.AreEqual(1u, reopened.GetUsageFrequency(Accent));
                Assert.AreEqual(0, directory.GetFiles("*.tmp").Length);
            }

            clock.Advance(TimeSpan.FromSeconds(30));
            using var retried = new CharactersUsageInfo(path, static () => true, TimeProvider.System);
            Assert.AreEqual(2u, retried.GetUsageFrequency(Accent));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void CheckpointDoesNotSaveWhileSortingIsDisabled()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, UsageFileName);
            var clock = new ManualTimeProvider();
            bool sortingEnabled = true;
            using var usage = new CharactersUsageInfo(path, () => sortingEnabled, clock);
            usage.IncrementUsageFrequency(Accent);
            sortingEnabled = false;

            clock.Advance(TimeSpan.FromSeconds(5));
            usage.Save();

            Assert.IsFalse(File.Exists(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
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
