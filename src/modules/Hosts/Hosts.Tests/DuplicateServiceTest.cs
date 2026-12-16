// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

using HostsUILib.Helpers;
using HostsUILib.Models;
using HostsUILib.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Hosts.Tests
{
    [TestClass]
    public class DuplicateServiceTest
    {
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Initialize_ClearsSkippedLoopbackDuplicates_AndCanMarkThemAgain(bool reuseNonLoopbackEntries)
        {
            var settings = new Mock<IUserSettings>();
            settings.SetupGet(s => s.LoopbackDuplicates).Returns(true);
            using var posted = new BlockingCollection<Action>();
            using var service = new DuplicateService(settings.Object, action => posted.Add(action));
            var address = reuseNonLoopbackEntries ? "10.0.0.1" : "127.0.0.1";
            var entries = new List<Entry>
            {
                new Entry(0, $"{address} a.example"),
                new Entry(1, $"{address} b.example"),
            };

            service.Initialize(entries);
            ApplyPostedChanges(posted, entries.Count);
            Assert.IsTrue(entries[0].Duplicate);
            Assert.IsTrue(entries[1].Duplicate);

            settings.SetupGet(s => s.LoopbackDuplicates).Returns(false);
            if (reuseNonLoopbackEntries)
            {
                entries[0].UpdateFrom(new Entry(0, "127.0.0.1 a.example"));
                entries[1].UpdateFrom(new Entry(1, "127.0.0.1 b.example"));
            }

            service.Initialize(entries);
            ApplyPostedChanges(posted, entries.Count);
            Assert.IsFalse(entries[0].Duplicate);
            Assert.IsFalse(entries[1].Duplicate);

            settings.SetupGet(s => s.LoopbackDuplicates).Returns(true);
            service.Initialize(entries);
            ApplyPostedChanges(posted, entries.Count);
            Assert.IsTrue(entries[0].Duplicate);
            Assert.IsTrue(entries[1].Duplicate);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void PendingCheck_UsesSnapshot_WhenReloadOrEditsChangeEntries(bool reload)
        {
            var settings = new Mock<IUserSettings>();
            settings.SetupGet(s => s.LoopbackDuplicates).Returns(true);
            using var paused = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();
            using var posted = new BlockingCollection<Action>();
            var postCount = 0;
            using var service = new DuplicateService(settings.Object, action =>
            {
                if (Interlocked.Increment(ref postCount) == 1)
                {
                    paused.Set();
                    resume.Wait();
                }

                posted.Add(action);
            });
            var first = new Entry(0, "10.0.0.1 a.example");
            var removed = new Entry(1, "10.0.0.1 b.example");
            var entries = new ObservableCollection<Entry> { first, removed };
            service.Initialize(entries);
            try
            {
                Assert.IsTrue(paused.Wait(TimeSpan.FromSeconds(5)), "The duplicate pass did not reach the pause point.");
                first.UpdateFrom(new Entry(0, "10.0.0.9 renamed.example"));
                entries.RemoveAt(1);
                var added = new Entry(1, "10.0.0.2 c.example");
                var otherAdded = new Entry(2, "10.0.0.2 d.example");
                entries.Add(added);
                entries.Add(otherAdded);
                if (reload)
                {
                    service.Initialize(entries);
                }
                else
                {
                    service.CheckDuplicates(first.Address, first.SplittedHosts);
                    service.CheckDuplicates(added.Address, added.SplittedHosts);
                }

                resume.Set();
                ApplyPostedChanges(posted, 5);

                Assert.IsFalse(first.Duplicate, "The changed entry must be evaluated using its new values.");
                Assert.IsTrue(removed.Duplicate, "The interrupted pass must retain its original membership and values.");
                Assert.IsTrue(added.Duplicate);
                Assert.IsTrue(otherAdded.Duplicate);
            }
            finally
            {
                resume.Set();
            }
        }

        [TestMethod]
        public void Dispose_StopsPendingChecks_WithoutDrainingQueue()
        {
            var settings = new Mock<IUserSettings>();
            settings.SetupGet(s => s.LoopbackDuplicates).Returns(true);
            using var paused = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();
            var postCount = 0;
            using var service = new DuplicateService(settings.Object, action =>
            {
                Interlocked.Increment(ref postCount);
                paused.Set();
                resume.Wait();
            });
            var entries = new List<Entry>();
            for (var i = 0; i < 100; i++)
            {
                entries.Add(new Entry(i, $"10.0.0.{(i / 2) + 1} host{i}.example"));
            }

            service.Initialize(entries);
            Thread disposeThread = null;
            try
            {
                Assert.IsTrue(paused.Wait(TimeSpan.FromSeconds(5)), "The duplicate pass did not reach the pause point.");
                disposeThread = new Thread(service.Dispose) { IsBackground = true };
                disposeThread.Start();
                Assert.IsTrue(
                    SpinWait.SpinUntil(() => (disposeThread.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)),
                    "Dispose did not reach the worker join.");
                resume.Set();
                Assert.IsTrue(disposeThread.Join(TimeSpan.FromSeconds(5)), "Dispose must finish after the current check is released.");
                Assert.AreEqual(1, postCount, "Disposal must not process the rest of the current pass or queued checks.");
            }
            finally
            {
                resume.Set();
                disposeThread?.Join();
            }
        }

        private static void ApplyPostedChanges(BlockingCollection<Action> posted, int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.IsTrue(posted.TryTake(out var action, TimeSpan.FromSeconds(5)), "Duplicate processing did not post the expected state change.");
                action();
            }
        }
    }
}
