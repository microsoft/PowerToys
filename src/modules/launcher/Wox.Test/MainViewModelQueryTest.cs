// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerLauncher.ViewModel;
using Wox.Plugin;

namespace Wox.Test
{
    [TestClass]
    public class MainViewModelQueryTest
    {
        private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);
        private static readonly int[] QueryIndexes = { 0, 1 };

        [TestMethod]
        public void EquivalentReconstructedQueryMatchesCurrentQuery()
        {
            // Async plugins are allowed to reconstruct their Query, so correlation must use query content rather than object identity.
            var currentQuery = new Query("search text", ">") { QueryGeneration = 42 };
            var reconstructedQuery = new Query("search text", ">") { QueryGeneration = currentQuery.QueryGeneration };

            Assert.IsTrue(MainViewModel.IsCurrentQuery(currentQuery, reconstructedQuery));
        }

        [TestMethod]
        public void RepeatedQueryTextFromOlderGenerationDoesNotMatch()
        {
            // Repeating query text must not let a late asynchronous event from the earlier query overwrite current results.
            var currentQuery = new Query("search text", ">") { QueryGeneration = 42 };
            var staleQuery = new Query("search text", ">") { QueryGeneration = 40 };

            Assert.IsFalse(MainViewModel.IsCurrentQuery(currentQuery, staleQuery));
        }

        [TestMethod]
        public void LegacyGenerationZeroQueryMatchesRawQueryOnly()
        {
            // Legacy binary plugins may reconstruct a query without preserving its parsed fields.
            var currentQuery = new Query(">search text", ">") { QueryGeneration = 42 };
            var legacyQuery = new Query(">SEARCH TEXT");

            Assert.IsTrue(MainViewModel.IsCurrentQuery(currentQuery, legacyQuery));
        }

        [TestMethod]
        public void LegacyGenerationZeroQueryWithDifferentRawQueryDoesNotMatch()
        {
            var currentQuery = new Query(">search text", ">") { QueryGeneration = 42 };
            var legacyQuery = new Query(">different text");

            Assert.IsFalse(MainViewModel.IsCurrentQuery(currentQuery, legacyQuery));
        }

        [TestMethod]
        public async Task DelayedQueriesWaitForEveryNonDelayedQuery()
        {
            var releaseFirstQuery = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseSecondQuery = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstQueryCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var completedPhaseCount = 0;
            var delayedQueryCount = 0;

            var queryTask = MainViewModel.RunQueryPhasesAsync(
                QueryIndexes,
                async queryIndex =>
                {
                    await (queryIndex == 0 ? releaseFirstQuery.Task : releaseSecondQuery.Task);
                    if (queryIndex == 0)
                    {
                        firstQueryCompleted.SetResult(true);
                    }

                    return queryIndex;
                },
                initialResults =>
                {
                    Assert.AreEqual(2, initialResults.Count);
                    Interlocked.Increment(ref completedPhaseCount);
                    return true;
                },
                _ =>
                {
                    Interlocked.Increment(ref delayedQueryCount);
                    return Task.CompletedTask;
                });

            releaseFirstQuery.SetResult(true);
            await firstQueryCompleted.Task.WaitAsync(WaitTimeout);
            await Task.Delay(100);

            Assert.AreEqual(0, Volatile.Read(ref completedPhaseCount));
            Assert.AreEqual(0, Volatile.Read(ref delayedQueryCount));

            releaseSecondQuery.SetResult(true);
            await queryTask.WaitAsync(WaitTimeout);

            Assert.AreEqual(1, Volatile.Read(ref completedPhaseCount));
            Assert.AreEqual(2, Volatile.Read(ref delayedQueryCount));
        }

        [TestMethod]
        public void BusyPluginDoesNotBlockAnotherPlugin()
        {
            // A non-returning plugin must consume only its own slot so unrelated plugins remain searchable.
            var gate = new PluginQueryExecutionGate();
            var firstPlugin = new PluginPair(new PluginMetadata { ID = "first" });
            var secondPlugin = new PluginPair(new PluginMetadata { ID = "second" });

            Assert.IsTrue(gate.TryEnter(firstPlugin, out var firstLease));
            using (firstLease)
            {
                Assert.IsFalse(gate.TryEnter(firstPlugin, out _));
                Assert.IsTrue(gate.TryEnter(secondPlugin, out var secondLease));
                secondLease.Dispose();
            }

            Assert.IsTrue(gate.TryEnter(firstPlugin, out var resumedLease));
            resumedLease.Dispose();
        }

        [TestMethod]
        public async Task BusyPluginQueuesItsLatestQuery()
        {
            // A normally slow plugin must run the latest query after its previous invocation completes instead of silently dropping it.
            var gate = new PluginQueryExecutionGate();
            var plugin = new PluginPair(new PluginMetadata { ID = "plugin" });

            Assert.IsTrue(gate.TryEnter(plugin, out var firstLease));
            var pendingLease = gate.EnterAsync(plugin, CancellationToken.None);
            Assert.IsFalse(pendingLease.IsCompleted);

            firstLease.Dispose();

            using var resumedLease = await pendingLease;
        }

        [TestMethod]
        public async Task DelayedPluginExecutionDoesNotBlockNonDelayedExecution()
        {
            // A slow delayed query (e.g., Windows Search) must not block fast non-delayed
            // queries on the same plugin.
            var gate = new PluginQueryExecutionGate();
            var plugin = new PluginPair(new PluginMetadata { ID = "indexer" });

            Assert.IsTrue(gate.TryEnter(plugin, delayedExecution: true, out var delayedLease));
            using (delayedLease)
            {
                Assert.IsTrue(gate.TryEnter(plugin, delayedExecution: false, out var nonDelayedLease));
                nonDelayedLease.Dispose();

                using var awaitedNonDelayedLease = await gate.EnterAsync(plugin, delayedExecution: false, CancellationToken.None).WaitAsync(WaitTimeout);
            }
        }

        [TestMethod]
        public async Task SamePhaseBusyPluginStillSerializes()
        {
            var gate = new PluginQueryExecutionGate();
            var plugin = new PluginPair(new PluginMetadata { ID = "indexer" });

            Assert.IsTrue(gate.TryEnter(plugin, delayedExecution: true, out var firstDelayedLease));
            var pendingDelayedLease = gate.EnterAsync(plugin, delayedExecution: true, CancellationToken.None);
            Assert.IsFalse(pendingDelayedLease.IsCompleted);

            firstDelayedLease.Dispose();

            using var resumedDelayedLease = await pendingDelayedLease.WaitAsync(WaitTimeout);
        }

        [TestMethod]
        public async Task StuckDelayedQueryDoesNotBlockSubsequentQueryPhasesForOtherPlugins()
        {
            var gate = new PluginQueryExecutionGate();
            var indexerPlugin = new PluginPair(new PluginMetadata { ID = "indexer" });
            var calculatorPlugin = new PluginPair(new PluginMetadata { ID = "calculator" });
            var systemPlugin = new PluginPair(new PluginMetadata { ID = "system" });
            var delayedStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var releaseStuckDelayedQuery = new ManualResetEventSlim();
            using var query1Cts = new CancellationTokenSource();

            // Simulate Query 1 stuck in an uncancelable Phase 2 plugin call (such as
            // OleDbCommand.ExecuteReader).
            var stuckDelayedTask = Task.Run(
                () => MainViewModel.ExecutePluginQueryAsync(
                    gate,
                    indexerPlugin,
                    delayedExecution: true,
                    queryConcurrencyGate: null,
                    () =>
                    {
                        delayedStarted.SetResult(true);
                        releaseStuckDelayedQuery.Wait(WaitTimeout);
                        return new List<Result>();
                    },
                    query1Cts.Token),
                CancellationToken.None);

            try
            {
                await delayedStarted.Task.WaitAsync(WaitTimeout);
                await query1Cts.CancelAsync();

                var nonDelayedCompleted = new TaskCompletionSource<IReadOnlyList<List<Result>>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var systemDelayedResult = new TaskCompletionSource<List<Result>>(TaskCreationOptions.RunContinuationsAsynchronously);
                var indexerQuery2DelayedStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var plugins = new[] { indexerPlugin, calculatorPlugin, systemPlugin };

                var query2Task = MainViewModel.RunQueryPhasesAsync(
                    plugins,
                    plugin => MainViewModel.ExecutePluginQueryAsync(
                        gate,
                        plugin,
                        delayedExecution: false,
                        queryConcurrencyGate: null,
                        () => ReferenceEquals(plugin, calculatorPlugin)
                            ? new List<Result> { new Result { Title = "485.68" } }
                            : new List<Result>(),
                        CancellationToken.None),
                    initialResults =>
                    {
                        nonDelayedCompleted.SetResult(initialResults);
                        return true;
                    },
                    async plugin =>
                    {
                        var results = await MainViewModel.ExecutePluginQueryAsync(
                            gate,
                            plugin,
                            delayedExecution: true,
                            queryConcurrencyGate: null,
                            () =>
                            {
                                if (ReferenceEquals(plugin, indexerPlugin))
                                {
                                    indexerQuery2DelayedStarted.SetResult(true);
                                    return new List<Result>();
                                }

                                if (ReferenceEquals(plugin, systemPlugin))
                                {
                                    return new List<Result> { new Result { Title = "192.168.1.10" } };
                                }

                                return new List<Result>();
                            },
                            CancellationToken.None).ConfigureAwait(false);

                        if (ReferenceEquals(plugin, systemPlugin))
                        {
                            systemDelayedResult.SetResult(results);
                        }
                    });

                // Query 2's Phase 1 results and unrelated plugins' Phase 2 results must complete
                // while Query 1's Indexer Phase 2 is still blocked, while Indexer's own Phase 2
                // remains serialized.
                var phase1Results = await nonDelayedCompleted.Task.WaitAsync(WaitTimeout);
                Assert.AreEqual(3, phase1Results.Count);
                Assert.AreEqual("485.68", phase1Results[1][0].Title);

                var systemResults = await systemDelayedResult.Task.WaitAsync(WaitTimeout);
                Assert.AreEqual(1, systemResults.Count);
                Assert.AreEqual("192.168.1.10", systemResults[0].Title);
                Assert.IsFalse(indexerQuery2DelayedStarted.Task.IsCompleted);

                releaseStuckDelayedQuery.Set();
                await stuckDelayedTask.WaitAsync(WaitTimeout);
                await query2Task.WaitAsync(WaitTimeout);
                Assert.IsTrue(await indexerQuery2DelayedStarted.Task.WaitAsync(WaitTimeout));
            }
            finally
            {
                releaseStuckDelayedQuery.Set();
                await stuckDelayedTask.WaitAsync(WaitTimeout);
            }
        }

        [TestMethod]
        public async Task SupersededDelayedQueryWaiterCancelsWithoutInvokingPlugin()
        {
            var gate = new PluginQueryExecutionGate();
            var indexerPlugin = new PluginPair(new PluginMetadata { ID = "indexer" });
            var delayedStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var releaseStuckDelayedQuery = new ManualResetEventSlim();

            var stuckDelayedTask = Task.Run(
                () => MainViewModel.ExecutePluginQueryAsync(
                    gate,
                    indexerPlugin,
                    delayedExecution: true,
                    queryConcurrencyGate: null,
                    () =>
                    {
                        delayedStarted.SetResult(true);
                        releaseStuckDelayedQuery.Wait(WaitTimeout);
                        return new List<Result>();
                    },
                    CancellationToken.None),
                CancellationToken.None);

            try
            {
                await delayedStarted.Task.WaitAsync(WaitTimeout);

                using var query2Cts = new CancellationTokenSource();
                var query2Invoked = 0;
                var query3Invoked = 0;

                var query2Task = MainViewModel.ExecutePluginQueryAsync(
                    gate,
                    indexerPlugin,
                    delayedExecution: true,
                    queryConcurrencyGate: null,
                    () =>
                    {
                        Interlocked.Increment(ref query2Invoked);
                        return new List<Result>();
                    },
                    query2Cts.Token);

                var query3Task = MainViewModel.ExecutePluginQueryAsync(
                    gate,
                    indexerPlugin,
                    delayedExecution: true,
                    queryConcurrencyGate: null,
                    () =>
                    {
                        Interlocked.Increment(ref query3Invoked);
                        return new List<Result>();
                    },
                    CancellationToken.None);

                await query2Cts.CancelAsync();
                await Assert.ThrowsAsync<OperationCanceledException>(async () => await query2Task.WaitAsync(WaitTimeout));

                releaseStuckDelayedQuery.Set();
                await stuckDelayedTask.WaitAsync(WaitTimeout);
                await query3Task.WaitAsync(WaitTimeout);

                Assert.AreEqual(0, Volatile.Read(ref query2Invoked));
                Assert.AreEqual(1, Volatile.Read(ref query3Invoked));
            }
            finally
            {
                releaseStuckDelayedQuery.Set();
                await stuckDelayedTask.WaitAsync(WaitTimeout);
            }
        }

        [TestMethod]
        public async Task CanceledQueryConcurrencyGateWaitReleasesPluginGate()
        {
            var gate = new PluginQueryExecutionGate();
            var plugin = new PluginPair(new PluginMetadata { ID = "calculator" });
            using var queryConcurrencyGate = new SemaphoreSlim(0, 1);
            using var cts = new CancellationTokenSource();
            var pluginInvoked = 0;

            var pendingTask = MainViewModel.ExecutePluginQueryAsync(
                gate,
                plugin,
                delayedExecution: false,
                queryConcurrencyGate,
                () =>
                {
                    Interlocked.Increment(ref pluginInvoked);
                    return new List<Result>();
                },
                cts.Token);

            // The plugin gate is held while waiting on the per-query concurrency gate.
            Assert.IsFalse(gate.TryEnter(plugin, delayedExecution: false, out _));

            await cts.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await pendingTask.WaitAsync(WaitTimeout));

            Assert.AreEqual(0, Volatile.Read(ref pluginInvoked));
            Assert.IsTrue(gate.TryEnter(plugin, delayedExecution: false, out var lease));
            lease.Dispose();
        }
    }
}
