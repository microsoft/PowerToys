// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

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
