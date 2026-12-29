// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed partial class ListViewModelNavigationTests
{
    private const string InitialGlyph = "\uE8D4";
    private const string SearchGlyph = "\uE8A5";

    private sealed partial class TestHost : AppExtensionHost
    {
        public override string? GetExtensionDisplayName() => "Navigation test host";
    }

    private sealed partial class SearchPage : DynamicListPage
    {
        private IListItem[] _items = [CreateItem("Initial", InitialGlyph)];
        private int _getItemsCount;

        internal int GetItemsCount => Volatile.Read(ref _getItemsCount);

        internal Action<int>? OnGetItems { get; set; }

        public override IListItem[] GetItems()
        {
            var count = Interlocked.Increment(ref _getItemsCount);
            var items = Volatile.Read(ref _items);
            OnGetItems?.Invoke(count);
            return items;
        }

        public override void UpdateSearchText(string oldSearch, string newSearch) =>
            ReplaceItems([CreateItem(newSearch, SearchGlyph)]);

        internal void ReplaceItems(IListItem[] items, bool notify = true, int? totalItems = null)
        {
            Volatile.Write(ref _items, items);
            if (notify)
            {
                RaiseItemsChanged(totalItems ?? items.Length);
            }
        }

        internal void Refresh() => RaiseItemsChanged();
    }

    private sealed partial class StaticPage(IListItem[] items) : ListPage, INotifyItemsChanged
    {
        private int _getItemsCount;
        private int _addCount;
        private int _removeCount;

        internal int GetItemsCount => Volatile.Read(ref _getItemsCount);

        internal int AddCount => Volatile.Read(ref _addCount);

        internal int RemoveCount => Volatile.Read(ref _removeCount);

        internal Action<int>? OnGetItems { get; set; }

        internal Action<int>? OnSubscribed { get; set; }

        event TypedEventHandler<object, IItemsChangedEventArgs> INotifyItemsChanged.ItemsChanged
        {
            add
            {
                ItemsChanged += value;
                var count = Interlocked.Increment(ref _addCount);
                OnSubscribed?.Invoke(count);
            }

            remove
            {
                ItemsChanged -= value;
                Interlocked.Increment(ref _removeCount);
            }
        }

        public override IListItem[] GetItems()
        {
            var count = Interlocked.Increment(ref _getItemsCount);
            OnGetItems?.Invoke(count);
            return items;
        }

        internal void ReplaceItems(IListItem[] replacement)
        {
            items = replacement;
            RaiseItemsChanged(items.Length);
        }
    }

    private sealed partial class TrackingItem(string title, ManualResetEventSlim? started = null, ManualResetEventSlim? release = null)
        : ListItem(new NoOpCommand { Name = title })
    {
        private int _initializationCount;

        internal int InitializationCount => Volatile.Read(ref _initializationCount);

        public override ITag[] Tags
        {
            get
            {
                Interlocked.Increment(ref _initializationCount);
                started?.Set();
                if (release is not null && !release.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("The blocked item was not released.");
                }

                return [];
            }

            set
            {
            }
        }
    }

    private sealed class QueuedTaskScheduler : TaskScheduler
    {
        private readonly ConcurrentQueue<Task> _tasks = new();

        protected override IEnumerable<Task> GetScheduledTasks() => _tasks.ToArray();

        protected override void QueueTask(Task task) => _tasks.Enqueue(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

        internal void Drain()
        {
            while (_tasks.TryDequeue(out var task))
            {
                TryExecuteTask(task);
                task.GetAwaiter().GetResult();
            }
        }

        internal void DrainUntil(Func<bool> condition)
        {
            var elapsed = Stopwatch.StartNew();
            while (!condition())
            {
                Drain();
                Assert.IsTrue(elapsed.Elapsed < TimeSpan.FromSeconds(3), "UI publication did not finish.");
                Thread.Sleep(5);
            }
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [Timeout(15000)]
    public async Task ReturningToRetainedPagePublishesSearchResultsAndIcons(bool isRootPage)
    {
        var page = new SearchPage();
        var viewModel = CreateViewModel(page);
        viewModel.IsRootPage = isRootPage;
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;

        try
        {
            await ObserveItemsAsync(viewModel, "Initial", viewModel.InitializeProperties);
            Assert.AreEqual(InitialGlyph, viewModel.FilteredItems[0].Icon.Light.Icon);

            foreach (var query in new[] { "Word", "Excel", "PowerPoint" })
            {
                await ObserveItemsAsync(viewModel, query, () =>
                {
                    // Exercise the same shell setter as Frame forward/back navigation:
                    // the navigation parameter retains and restores this exact VM.
                    shell.CurrentPage = shell.NullPage;
                    shell.CurrentPage = viewModel;
                    viewModel.SearchTextBox = query;
                });

                Assert.AreSame(viewModel, shell.CurrentPage);
                Assert.AreEqual(SearchGlyph, viewModel.FilteredItems[0].Icon.Light.Icon);
            }
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public async Task ReturningAfterFailedFirstFetchCompletesInitialization(bool isDynamic)
    {
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
        ListPage page;
        Func<int> fetchCount;
        Action<IListItem[]> replaceItems;
        if (isDynamic)
        {
            var search = new SearchPage { OnGetItems = FailFirstFetch };
            search.ReplaceItems([CreateItem("Recovered")], notify: false);
            page = search;
            fetchCount = () => search.GetItemsCount;
            replaceItems = items => search.ReplaceItems(items);
        }
        else
        {
            var list = new StaticPage([CreateItem("Recovered")]) { OnGetItems = FailFirstFetch };
            page = list;
            fetchCount = () => list.GetItemsCount;
            replaceItems = list.ReplaceItems;
        }

        var viewModel = CreateViewModel(page, ui.Scheduler);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            await ui.StartNew(() => Assert.Contains("First fetch failed", viewModel.ErrorMessage));
            Assert.IsFalse(viewModel.IsInitialized);
            Assert.IsTrue(viewModel.IsLoading);
            Assert.IsFalse(viewModel.ModelIsLoading);

            shell.CurrentPage = shell.NullPage;
            await ObserveItemsAsync(viewModel, "Recovered", () => shell.CurrentPage = viewModel);
            Assert.AreSame(viewModel, shell.CurrentPage);
            Assert.AreEqual(2, fetchCount());
            await ui.StartNew(() =>
            {
                Assert.IsTrue(viewModel.IsInitialized);
                Assert.IsFalse(viewModel.IsLoading);
                Assert.AreEqual(string.Empty, viewModel.ErrorMessage);
            });

            await ObserveItemsAsync(viewModel, "Updated", () => replaceItems([CreateItem("Updated")]));
            Assert.AreEqual(3, fetchCount());
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task EmptyRetryAfterRepeatedFailuresRespectsModelLoadingAndOtherErrors()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage { IsLoading = true };
        page.ReplaceItems([], notify: false);
        page.OnGetItems = count =>
        {
            if (count <= 2)
            {
                throw new InvalidOperationException($"Fetch {count} failed");
            }
        };
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.Contains("Fetch 1 failed", viewModel.ErrorMessage);
            var filters = viewModel.Filters;
            viewModel.ShowException(new InvalidOperationException("Unrelated error"));
            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.IsFalse(viewModel.IsInitialized);
            Assert.Contains("Fetch 2 failed", viewModel.ErrorMessage);

            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.IsTrue(viewModel.IsInitialized);
            Assert.IsTrue(viewModel.IsLoading);
            Assert.AreSame(filters, viewModel.Filters);
            Assert.Contains("Unrelated error", viewModel.ErrorMessage);
            Assert.DoesNotContain("Fetch 1 failed", viewModel.ErrorMessage);
            Assert.DoesNotContain("Fetch 2 failed", viewModel.ErrorMessage);

            page.IsLoading = false;
            scheduler.Drain();
            Assert.IsTrue(viewModel.ShowEmptyContent);
            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            page.ReplaceItems([CreateItem("Updated")]);
            scheduler.Drain();
            Assert.AreEqual(4, page.GetItemsCount);
            Assert.AreEqual("Updated", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task CancelledFirstFetchWaitsForCurrentPublicationToInitialize()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        page.OnGetItems = count =>
        {
            if (count == 1)
            {
                throw new OperationCanceledException();
            }
        };
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.IsFalse(viewModel.IsInitialized);
            Assert.AreEqual(string.Empty, viewModel.ErrorMessage);

            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            viewModel.SuspendForNavigation();
            scheduler.Drain();
            Assert.IsFalse(viewModel.IsInitialized);
            Assert.IsEmpty(viewModel.FilteredItems);

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.IsTrue(viewModel.IsInitialized);
            Assert.AreEqual("Initial", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(2, page.GetItemsCount, "The committed snapshot should be reused.");
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow("GetItems")]
    [DataRow("ItemsChanged")]
    [DataRow("Publication")]
    [Timeout(15000)]
    public async Task DiscardDuringRetryCannotCompleteInitialization(string discardAt)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void BlockRetry()
        {
            entered.SetResult();
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
        }

        var scheduler = new QueuedTaskScheduler();
        var page = new StaticPage([CreateItem("Recovered")]);
        page.OnGetItems = count =>
        {
            FailFirstFetch(count);
            if (discardAt == "GetItems")
            {
                BlockRetry();
            }
        };
        page.OnSubscribed = discardAt == "ItemsChanged" ? _ => BlockRetry() : null;

        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.AreEqual(0, page.AddCount);
            viewModel.SuspendForNavigation();
            var retry = viewModel.ResumeAfterNavigation();
            await (discardAt == "Publication" ? retry : entered.Task).WaitAsync(TimeSpan.FromSeconds(3));
            var cleanup = viewModel.CleanupAsync();
            if (discardAt != "Publication")
            {
                Assert.IsFalse(cleanup.IsCompleted);
            }

            release.Set();
            await Task.WhenAll(retry, cleanup);
            scheduler.Drain();
            Assert.IsFalse(viewModel.IsInitialized);
            Assert.IsEmpty(viewModel.FilteredItems);
            Assert.AreEqual(2, page.GetItemsCount);
            Assert.AreEqual(discardAt == "GetItems" ? 0 : 1, page.AddCount);
            Assert.AreEqual(page.AddCount, page.RemoveCount);
        }
        finally
        {
            release.Set();
            await viewModel.CleanupAsync();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public async Task ReturningDuringSubscriptionRetriesOnlyAFailedRegistration(bool failRegistration)
    {
        using var release = new ManualResetEventSlim();
        var subscribing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refetched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new StaticPage([]);
        page.OnGetItems = count =>
        {
            FailFirstFetch(count);
            if (count == 3)
            {
                refetched.SetResult();
            }
        };
        page.OnSubscribed = attempt =>
        {
            if (attempt == 1)
            {
                subscribing.SetResult();
                Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                if (failRegistration)
                {
                    throw new InvalidOperationException("Obsolete subscription failed");
                }
            }
        };
        var scheduler = new QueuedTaskScheduler();
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            scheduler.Drain();
            viewModel.SuspendForNavigation();
            var oldVisit = viewModel.ResumeAfterNavigation();
            await subscribing.Task.WaitAsync(TimeSpan.FromSeconds(3));
            viewModel.SuspendForNavigation();
            var currentVisit = viewModel.ResumeAfterNavigation();
            await refetched.Task.WaitAsync(TimeSpan.FromSeconds(3));
            release.Set();
            await Task.WhenAll(oldVisit, currentVisit);
            scheduler.Drain();

            Assert.IsTrue(viewModel.IsInitialized);
            Assert.AreEqual(string.Empty, viewModel.ErrorMessage);
            Assert.AreEqual(failRegistration ? 2 : 1, page.AddCount);
            page.ReplaceItems([CreateItem("Updated")]);
            scheduler.Drain();
            Assert.AreEqual(4, page.GetItemsCount);
            Assert.AreEqual("Updated", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            release.Set();
            await viewModel.CleanupAsync();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task NotificationDuringRegistrationOnlyRefreshesAfterSuccess()
    {
        var page = new StaticPage([CreateItem("Initial")]);
        page.OnSubscribed = attempt =>
        {
            page.ReplaceItems([CreateItem(attempt == 1 ? "Recovered" : "Updated")]);
            if (attempt == 1)
            {
                throw new InvalidOperationException("Registration failed");
            }
        };
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
        var viewModel = CreateViewModel(page, ui.Scheduler);

        try
        {
            Assert.IsFalse(await viewModel.InitializeAsync());
            await ui.StartNew(() =>
            {
                Assert.IsFalse(viewModel.IsInitialized);
                Assert.IsEmpty(viewModel.FilteredItems);
                Assert.Contains("Registration failed", viewModel.ErrorMessage);
            });
            Assert.AreEqual(1, page.GetItemsCount);
            Assert.AreEqual(1, page.RemoveCount);

            viewModel.SuspendForNavigation();
            await ObserveItemsAsync(viewModel, "Updated", () => _ = viewModel.ResumeAfterNavigation());
            Assert.IsTrue(viewModel.IsInitialized);
            Assert.AreEqual(string.Empty, viewModel.ErrorMessage);
            Assert.AreEqual(2, page.AddCount);
            Assert.AreEqual(3, page.GetItemsCount);
        }
        finally
        {
            await viewModel.CleanupAsync();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task CleanupInsideRegistrationRemovesTheLateHandler()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new Mock<IListPage>();
        page.Setup(p => p.GetItems()).Returns([]);
        var viewModel = CreateViewModel(page.Object, scheduler);
        var subscribed = false;
        page.SetupAdd(p => p.ItemsChanged += It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
            .Callback(() =>
            {
                viewModel.SafeCleanup();
                subscribed = true;
            });
        page.SetupRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
            .Callback(() => subscribed = false);

        Assert.IsFalse(await viewModel.InitializeAsync());
        scheduler.Drain();
        Assert.IsFalse(subscribed);
        Assert.IsFalse(viewModel.IsInitialized);
        page.VerifyRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task FailedRefreshKeepsTheInitializedPageSubscribed()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        page.OnGetItems = count =>
        {
            if (count == 2)
            {
                throw new InvalidOperationException("Refresh failed");
            }
        };
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            await PageNavigationService.InitializePageAsync(viewModel, CancellationToken.None);
            scheduler.Drain();
            page.Refresh();
            scheduler.Drain();
            Assert.IsTrue(viewModel.IsInitialized);
            Assert.IsFalse(viewModel.IsLoading);
            Assert.Contains("Refresh failed", viewModel.ErrorMessage);
            Assert.AreEqual("Initial", viewModel.FilteredItems.Single().Title);

            page.ReplaceItems([CreateItem("Updated")]);
            scheduler.Drain();
            Assert.AreEqual(3, page.GetItemsCount);
            Assert.AreEqual("Updated", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task ReturningToStaticPageRestartsPendingRealizedIconsWithoutItemsChanged()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var items = Enumerable.Range(0, 48).Select(index => (IListItem)CreateItem($"Item {index}")).ToArray();
        items[20] = new TrackingItem("Item 20", started, release) { Icon = new IconInfo(SearchGlyph) };
        var last = new TrackingItem("Item 47") { Icon = new IconInfo(SearchGlyph) };
        items[47] = last;
        var page = new StaticPage(items);
        var viewModel = CreateViewModel(page);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;
        ListItemRealizationRegistration registration = default;
        Task? oldWorker = null;

        try
        {
            await ObserveItemsAsync(viewModel, vm => vm.FilteredItems.Count == 48, viewModel.InitializeProperties);
            await WaitForPublishedAsync(viewModel);
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
            oldWorker = GetPrivateField<ListItemInitializationCoordinator>(viewModel, "_itemInitializationCoordinator").Completion;
            var pending = viewModel.FilteredItems.Single(item => ReferenceEquals(item.Model.Unsafe, last));
            Assert.AreEqual(0, last.InitializationCount);
            Assert.IsFalse(pending.Icon.HasIcon(light: true));

            shell.CurrentPage = shell.NullPage;
            release.Set();
            await oldWorker.WaitAsync(TimeSpan.FromSeconds(2));

            // The page has no ItemsChanged event to restart work for us. A new
            // visual tree can publish realization before the shell restores its VM.
            registration = pending.BeginRealization();
            Assert.IsTrue(registration.IsValid);
            shell.CurrentPage = viewModel;
            Assert.IsTrue(await pending.WaitForInitializationAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)));

            Assert.AreEqual(1, last.InitializationCount);
            Assert.AreEqual(SearchGlyph, pending.Icon.Light.Icon);
            Assert.IsTrue(viewModel.FilteredItems.Contains(pending));
            Assert.AreEqual(1, page.GetItemsCount, "Restarting retained rows must not refetch an unchanged page.");
        }
        finally
        {
            release.Set();
            registration.Release();
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            if (oldWorker is not null)
            {
                await oldWorker.WaitAsync(TimeSpan.FromSeconds(2));
            }

            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task FetchFromPreviousVisitCannotOverwriteResultsAfterReturn()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;
        Task? oldFetch = null;

        try
        {
            await ObserveItemsAsync(viewModel, "Initial", viewModel.InitializeProperties);
            page.OnGetItems = count =>
            {
                if (count == 2)
                {
                    started.Set();
                    Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                }
            };

            oldFetch = Task.Run(() => page.ReplaceItems([CreateItem("Obsolete")]));
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
            shell.CurrentPage = shell.NullPage;
            page.ReplaceItems([CreateItem("Current")]);
            Assert.AreEqual(2, page.GetItemsCount, "A hidden page must not restart fetching on ItemsChanged.");

            await ObserveItemsAsync(viewModel, "Current", () => shell.CurrentPage = viewModel);
            release.Set();
            await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(SearchGlyph, viewModel.FilteredItems.Single().Icon.Light.Icon);
            Assert.AreEqual(3, page.GetItemsCount);
        }
        finally
        {
            release.Set();
            if (oldFetch is not null)
            {
                await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
            }

            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public void QueuedPublicationFromPreviousVisitStaysInvalidAfterResume()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;
        var publications = 0;
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => publications++;

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 1);
            scheduler.Drain();
            viewModel.ItemsUpdated += OnItemsUpdated;
            page.ReplaceItems([CreateItem("Obsolete")]);
            shell.CurrentPage = shell.NullPage;
            page.ReplaceItems([CreateItem("Current")]);

            // Hold off the resumed background fetch before it can increment the
            // generation itself. Run queued UI work reentrantly on this test thread
            // to prove suspension invalidated the old callback, not just the next fetch.
            using (GetPrivateField<Lock>(viewModel, "_listLock").EnterScope())
            using (GetPrivateField<Lock>(viewModel, "_fetchStateLock").EnterScope())
            {
                shell.CurrentPage = viewModel;
                scheduler.Drain();
                Assert.AreEqual(0, publications, "Resumption must not make a previous visit's callback current again.");
            }

            scheduler.DrainUntil(() => publications == 1);
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public void TerminalCleanupCannotBeReversedByBackNavigation(bool useSafeCleanup)
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 1);
            shell.CurrentPage = shell.NullPage;
            if (useSafeCleanup)
            {
                viewModel.SafeCleanup();
            }
            else
            {
                viewModel.Dispose();
            }

            shell.CurrentPage = viewModel;
            page.ReplaceItems([CreateItem("Must not load")]);
            scheduler.Drain();
            Assert.AreEqual(1, page.GetItemsCount);
            Assert.AreEqual(useSafeCleanup ? 0 : 1, viewModel.FilteredItems.Count);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task NavigationHandoffDoesNotWaitForWorkerOwnedLocks()
    {
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page);
        using var shell = CreateShell();
        shell.CurrentPage = viewModel;
        Task? lockHolder = null;
        Task? navigation = null;

        try
        {
            await ObserveItemsAsync(viewModel, "Initial", viewModel.InitializeProperties);
            lockHolder = Task.Run(() =>
            {
                using (GetPrivateField<Lock>(viewModel, "_initializationCoordinatorLock").EnterScope())
                using (GetPrivateField<Lock>(viewModel, "_listLock").EnterScope())
                using (GetPrivateField<Lock>(viewModel, "_fetchStateLock").EnterScope())
                {
                    held.Set();
                    Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                }
            });

            Assert.IsTrue(held.Wait(TimeSpan.FromSeconds(2)));
            navigation = Task.Run(() =>
            {
                shell.CurrentPage = shell.NullPage;
                shell.CurrentPage = viewModel;
            });
            await navigation.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.IsFalse(lockHolder.IsCompleted, "Navigation must finish while the worker still owns the locks.");
        }
        finally
        {
            release.Set();
            if (lockHolder is not null)
            {
                await lockHolder.WaitAsync(TimeSpan.FromSeconds(2));
            }

            if (navigation is not null)
            {
                await navigation.WaitAsync(TimeSpan.FromSeconds(2));
            }

            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.Dispose();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task ReturningToUnchangedPageDoesNotFetchOrRepublish()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        var publications = 0;
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => publications++;

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            var retained = viewModel.FilteredItems.Single();
            viewModel.ItemsUpdated += OnItemsUpdated;

            for (var visit = 0; visit < 3; visit++)
            {
                viewModel.SuspendForNavigation();
                await viewModel.ResumeAfterNavigation();
                scheduler.Drain();
            }

            Assert.AreEqual(1, page.GetItemsCount);
            Assert.AreEqual(0, publications);
            Assert.AreSame(retained, viewModel.FilteredItems.Single());
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task DirectInitialFetchDeferredBySuspensionIsRecovered()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            viewModel.SuspendForNavigation();
            viewModel.InitializeProperties(); // Calls FetchItems directly, not RequestFetch.
            Assert.AreEqual(0, page.GetItemsCount);
            Assert.AreEqual(ListPageFetchPhase.Fetching, GetWorkState(viewModel).Phase);

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(1, page.GetItemsCount);
            Assert.AreEqual("Initial", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public async Task SupersededFetchDoesNotCreateRecoveryWhenItUnwinds(bool finishWhileSuspended)
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        Task? oldFetch = null;

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            page.OnGetItems = count =>
            {
                if (count == 2)
                {
                    started.Set();
                    Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                }
            };

            oldFetch = Task.Run(() => page.ReplaceItems([CreateItem("Obsolete")]));
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
            page.ReplaceItems([CreateItem("Current")]);
            scheduler.Drain();
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);

            if (finishWhileSuspended)
            {
                viewModel.SuspendForNavigation();
            }

            release.Set();
            await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
            if (!finishWhileSuspended)
            {
                viewModel.SuspendForNavigation();
            }

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(3, page.GetItemsCount, "A superseded fetch must not resurrect a satisfied request.");
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            release.Set();
            if (oldFetch is not null)
            {
                await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
            }

            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public async Task InterruptedFetchRecoveryTracksOnlyTheCurrentFetch(bool finishOldFetchFirst)
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        page.ReplaceItems([], notify: false);
        var viewModel = CreateViewModel(page, scheduler);
        Task? oldFetch = null;
        bool? showEmptyDuringRecovery = null;

        try
        {
            Assert.IsTrue(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.IsTrue(viewModel.ShowEmptyContent);
            page.OnGetItems = count =>
            {
                if (count == 2)
                {
                    started.Set();
                    Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                }
                else if (count == 3)
                {
                    if (finishOldFetchFirst)
                    {
                        release.Set();
                        oldFetch!.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                    }

                    showEmptyDuringRecovery = viewModel.ShowEmptyContent;
                }
            };

            oldFetch = Task.Run(page.Refresh);
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(2)));
            viewModel.SuspendForNavigation();

            // No ItemsChanged while suspended, and the cancelled call has not
            // unwound: recovery must already know that the snapshot is unfinished.
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(finishOldFetchFirst, oldFetch.IsCompleted);
            Assert.AreEqual(false, showEmptyDuringRecovery, "The current recovery fetch is still running.");
            Assert.AreEqual(0, viewModel.FilteredItems.Count);
            Assert.IsTrue(viewModel.ShowEmptyContent);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
            Assert.AreEqual(3, page.GetItemsCount);

            release.Set();
            await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(3, page.GetItemsCount, "The late unwind must not create another recovery fetch.");
            Assert.IsTrue(viewModel.ShowEmptyContent);
        }
        finally
        {
            release.Set();
            if (oldFetch is not null)
            {
                await oldFetch.WaitAsync(TimeSpan.FromSeconds(2));
            }

            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task CommittedSnapshotIsRepublishedWithoutGetItemsAndPreservesSelectionIntent()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        viewModel.IsRootPage = true;
        var publications = new List<ItemsUpdatedEventArgs>();
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => publications.Add(args);

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            viewModel.ItemsUpdated += OnItemsUpdated;
            page.ReplaceItems([CreateItem("Current")]);
            Assert.AreEqual(ListPageFetchPhase.Committed, GetWorkState(viewModel).Phase);
            Assert.AreEqual("Initial", viewModel.FilteredItems.Single().Title);

            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();

            Assert.AreEqual(2, page.GetItemsCount);
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(1, publications.Count);
            Assert.IsTrue(publications[0].ForceFirstItem);
            Assert.IsTrue(publications[0].EnsureSelectionVisible);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);

            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(1, publications.Count, "A recovered publication must not be repeated on the next Back.");
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task SuspendedFetchRequestsSubsumeACommittedSnapshot()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            page.ReplaceItems([CreateItem("Committed but superseded")]);
            viewModel.SuspendForNavigation();
            page.ReplaceItems([CreateItem("First suspended change")]);
            page.ReplaceItems([CreateItem("Latest suspended change")]);
            Assert.AreEqual(2, page.GetItemsCount);

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(3, page.GetItemsCount, "Suspended requests should reconcile in one fetch.");
            Assert.AreEqual("Latest suspended change", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task CancelledProviderFetchRemainsRecoverable()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        page.ReplaceItems([], notify: false);
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsTrue(await viewModel.InitializeAsync());
            scheduler.Drain();
            page.OnGetItems = count =>
            {
                if (count == 2)
                {
                    throw new OperationCanceledException();
                }
            };
            page.ReplaceItems([CreateItem("Current")]);
            Assert.AreEqual(ListPageFetchPhase.Fetching, GetWorkState(viewModel).Phase);
            Assert.IsTrue(viewModel.ShowEmptyContent, "The failed fetch has finished even though recovery is still required.");

            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(3, page.GetItemsCount);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow("Fetching")]
    [DataRow("Committed")]
    [DataRow("Published")]
    [Timeout(15000)]
    public async Task RepeatedNavigationBeforeRecoveryRunsPreservesTheRequiredPhase(string phaseName)
    {
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var phase = Enum.Parse<ListPageFetchPhase>(phaseName);
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        Task? lockHolder = null;
        Task? firstResume = null;
        Task? secondResume = null;

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            if (phase == ListPageFetchPhase.Committed)
            {
                page.ReplaceItems([CreateItem("Current")]);
            }

            viewModel.SuspendForNavigation();
            if (phase == ListPageFetchPhase.Fetching)
            {
                page.ReplaceItems([CreateItem("Current")]);
            }

            lockHolder = Task.Run(() =>
            {
                using (GetPrivateField<Lock>(viewModel, "_initializationCoordinatorLock").EnterScope())
                using (GetPrivateField<Lock>(viewModel, "_fetchStateLock").EnterScope())
                {
                    held.Set();
                    Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
                }
            });
            Assert.IsTrue(held.Wait(TimeSpan.FromSeconds(2)));

            firstResume = viewModel.ResumeAfterNavigation();
            viewModel.SuspendForNavigation();
            secondResume = viewModel.ResumeAfterNavigation();
            Assert.AreEqual(phase, GetWorkState(viewModel).Phase, "Queueing recovery must not consume it.");
            release.Set();
            await Task.WhenAll(lockHolder, firstResume, secondResume).WaitAsync(TimeSpan.FromSeconds(3));
            scheduler.Drain();

            Assert.AreEqual(phase == ListPageFetchPhase.Published ? 1 : 2, page.GetItemsCount);
            Assert.AreEqual(phase == ListPageFetchPhase.Published ? "Initial" : "Current", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
        }
        finally
        {
            release.Set();
            foreach (var task in new[] { lockHolder, firstResume, secondResume })
            {
                if (task is not null)
                {
                    await task.WaitAsync(TimeSpan.FromSeconds(3));
                }
            }

            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task ItemsChangedRacingResumeIsNotLost()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            for (var visit = 1; visit <= 30; visit++)
            {
                using var begin = new ManualResetEventSlim();
                var title = $"Visit {visit}";
                viewModel.SuspendForNavigation();
                page.ReplaceItems([CreateItem(title)], notify: false);
                var request = Task.Run(() =>
                {
                    Assert.IsTrue(begin.Wait(TimeSpan.FromSeconds(2)));
                    page.Refresh();
                });
                var resume = Task.Run(async () =>
                {
                    Assert.IsTrue(begin.Wait(TimeSpan.FromSeconds(2)));
                    await viewModel.ResumeAfterNavigation();
                });
                begin.Set();
                await Task.WhenAll(request, resume).WaitAsync(TimeSpan.FromSeconds(3));
                scheduler.Drain();
                Assert.AreEqual(title, viewModel.FilteredItems.Single().Title);
                Assert.AreEqual(visit + 1, page.GetItemsCount);
            }
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public void FilteringCanRunQueuedPublicationWhileAnotherFetchWaitsForTheList()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new StaticPage([CreateItem("Alpha"), CreateItem("Beta")]);
        var viewModel = CreateViewModel(page, scheduler);
        Thread? worker = null;
        Exception? workerFailure = null;
        var reentered = false;

        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (reentered)
            {
                return;
            }

            reentered = true;
            worker = new Thread(() =>
            {
                try
                {
                    page.ReplaceItems([CreateItem("Alpha current")]);
                }
                catch (Exception ex)
                {
                    workerFailure = ex;
                }
            }) { IsBackground = true };
            worker.Start();

            var waitingForList = SpinWait.SpinUntil(
                () => page.GetItemsCount == 3 &&
                    (worker!.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(3));
            Assert.IsTrue(waitingForList, "The fetch did not reach the held list lock.");

            // Check before pumping so a regression fails without deadlocking the test.
            var fetchLock = GetPrivateField<Lock>(viewModel, "_fetchStateLock");
            Assert.IsTrue(fetchLock.TryEnter(TimeSpan.FromSeconds(1)), "A fetch waiting for the list must not hold the fetch-state lock.");
            fetchLock.Exit();
            Assert.AreEqual(3, page.GetItemsCount, "Fetching must reach the provider while the UI owns the list lock.");
            scheduler.Drain();
        }

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 2);
            scheduler.Drain();

            // Leave a publication queued before filtering pumps the UI scheduler.
            page.ReplaceItems([CreateItem("Alpha"), CreateItem("Beta")]);
            viewModel.FilteredItems.CollectionChanged += OnCollectionChanged;
            viewModel.SearchTextBox = "Alpha";

            Assert.IsTrue(reentered);
            Assert.IsTrue(worker!.Join(TimeSpan.FromSeconds(3)), "The fetch did not finish after filtering released the list.");
            Assert.IsNull(workerFailure);
            scheduler.Drain();
            Assert.AreEqual("Alpha current", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
        }
        finally
        {
            viewModel.FilteredItems.CollectionChanged -= OnCollectionChanged;
            if (worker is not null)
            {
                Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(3)));
            }

            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public void DeferredPublicationWaitsForTheFetchStateLock()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new StaticPage([CreateItem("Alpha"), CreateItem("Beta")]);
        var viewModel = CreateViewModel(page, scheduler);
        using var held = new ManualResetEventSlim();
        using var published = new ManualResetEventSlim();
        Task? lockHolder = null;
        var publishedWhileLocked = false;
        var reentered = false;

        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => published.Set();
        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (reentered)
            {
                return;
            }

            reentered = true;
            page.ReplaceItems([CreateItem("Alpha current")]);
            scheduler.Drain();
            Assert.AreEqual(ListPageFetchPhase.Committed, GetWorkState(viewModel).Phase);
            Assert.IsFalse(published.IsSet);

            lockHolder = Task.Run(() =>
            {
                using (GetPrivateField<Lock>(viewModel, "_fetchStateLock").EnterScope())
                {
                    held.Set();
                    publishedWhileLocked = published.Wait(TimeSpan.FromSeconds(1));
                }
            });
            Assert.IsTrue(held.Wait(TimeSpan.FromSeconds(3)));
        }

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 2);
            scheduler.Drain();
            viewModel.ItemsUpdated += OnItemsUpdated;
            viewModel.FilteredItems.CollectionChanged += OnCollectionChanged;
            viewModel.SearchTextBox = "Alpha";

            Assert.IsTrue(reentered);
            Assert.IsTrue(lockHolder!.Wait(TimeSpan.FromSeconds(3)));
            Assert.IsFalse(publishedWhileLocked, "Deferred publication must serialize reset consumption with background fetches.");
            Assert.IsTrue(published.IsSet);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.FilteredItems.CollectionChanged -= OnCollectionChanged;
            if (lockHolder is not null)
            {
                Assert.IsTrue(lockHolder.Wait(TimeSpan.FromSeconds(3)));
            }

            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public void DynamicParameterPickerRetainsResetAfterLaterSelection()
    {
        var scheduler = new QueuedTaskScheduler();
        var alpha = CreateItem("Alpha");
        var beta = CreateItem("Beta");
        var gamma = CreateItem("Gamma");
        var picker = new SearchPage { HasMoreItems = true };
        picker.ReplaceItems([alpha, beta, gamma], notify: false);
        var page = new Mock<IParametersPage>();
        page.SetupGet(model => model.Command).Returns(CreateItem("Run it"));
        page.SetupGet(model => model.Parameters).Returns([new CommandParameterRun { Command = picker }]);
        var parameters = new ParametersPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);

        try
        {
            parameters.InitializeProperties();
            var parameter = (CommandParameterRunViewModel)parameters.Items.Single();
            Assert.IsNotNull(parameter.ListViewModel);
            var viewModel = parameter.ListViewModel;
            Assert.IsTrue(viewModel.IsRootPage, "Pickers must retain their existing full-fetch reset behavior.");
            Assert.IsFalse(viewModel.IsMainPage, "Pickers must not retain Home's late-result latch.");
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 3);
            scheduler.Drain();
            var selected = viewModel.FilteredItems[2];
            viewModel.UpdateSelectedItemCommand.Execute(selected);
            ItemsUpdatedEventArgs? publication = null;
            viewModel.ItemsUpdated += (_, args) => publication = args;

            picker.ReplaceItems([beta, alpha, gamma]);
            scheduler.DrainUntil(() => publication is not null);

            Assert.AreSame(selected, viewModel.FilteredItems[2], "The previously selected item must remain in the results for this check.");
            Assert.IsTrue(publication!.ForceFirstItem, "A picker full refresh must reset even when a later selected item remains in the results.");
        }
        finally
        {
            parameters.Dispose();
            scheduler.Drain();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public void ForcedSelectionAcknowledgementSkipsUnchangedEffectsAndUpdatesChangedSelection(bool isRootPage)
    {
        var scheduler = new QueuedTaskScheduler();
        var alpha = CreateItem("Alpha");
        alpha.TextToSuggest = "Alpha suggestion";
        var beta = CreateItem("Beta");
        var page = new StaticPage([alpha, beta]);
        var viewModel = CreateViewModel(page, scheduler);
        viewModel.IsRootPage = isRootPage;
        var commandBars = 0;
        var details = 0;
        var suggestions = 0;

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 2);
            scheduler.Drain();
            var first = viewModel.FilteredItems[0];
            var later = viewModel.FilteredItems[1];
            viewModel.CommandBarContextChanged += OnCommandBarContextChanged;
            viewModel.DetailsChanged += OnDetailsChanged;
            viewModel.SearchSuggestionChanged += OnSearchSuggestionChanged;
            viewModel.UpdateSelectedItemCommand.Execute(first);
            scheduler.DrainUntil(() => Volatile.Read(ref suggestions) > 0);
            var selectedWork = GetPrivateField<CancellationTokenSource>(viewModel, "_selectedItemCts");

            foreach (var query in new[] { "a", "al", "alp" })
            {
                if (isRootPage)
                {
                    page.ReplaceItems([alpha, beta]);
                }
                else
                {
                    viewModel.SearchTextBox = query;
                }

                scheduler.Drain();
                Assert.IsTrue(GetPrivateField<bool>(viewModel, "_awaitingFirstSelection"));
                var beforeCommandBars = Volatile.Read(ref commandBars);
                var beforeDetails = Volatile.Read(ref details);
                var beforeSuggestions = Volatile.Read(ref suggestions);
                viewModel.AcknowledgeSelection(first);
                Assert.IsFalse(GetPrivateField<bool>(viewModel, "_awaitingFirstSelection"));
                Assert.AreSame(selectedWork, GetPrivateField<CancellationTokenSource>(viewModel, "_selectedItemCts"));
                Assert.AreEqual(beforeCommandBars, Volatile.Read(ref commandBars));
                Assert.AreEqual(beforeDetails, Volatile.Read(ref details));
                Assert.AreEqual(beforeSuggestions, Volatile.Read(ref suggestions));
            }

            // Direct selection handlers can leave the view's last-pushed item stale.
            viewModel.UpdateSelectedItemCommand.Execute(later);
            var beforeChangedAcknowledgement = Volatile.Read(ref commandBars);
            viewModel.AcknowledgeSelection(first);
            Assert.AreSame(first, GetPrivateField<ListItemViewModel>(viewModel, "_lastSelectedItem"));
            Assert.AreEqual(beforeChangedAcknowledgement + 1, Volatile.Read(ref commandBars));
        }
        finally
        {
            viewModel.CommandBarContextChanged -= OnCommandBarContextChanged;
            viewModel.DetailsChanged -= OnDetailsChanged;
            viewModel.SearchSuggestionChanged -= OnSearchSuggestionChanged;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }

        void OnCommandBarContextChanged(object? sender, PageCommandBarContextChangedEventArgs e) => Interlocked.Increment(ref commandBars);

        void OnDetailsChanged(object? sender, PageDetailsChangedEventArgs e) => Interlocked.Increment(ref details);

        void OnSearchSuggestionChanged(object? sender, PageSearchSuggestionChangedEventArgs e) => Interlocked.Increment(ref suggestions);
    }

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(false, false, true)]
    [DataRow(false, true, false)]
    [DataRow(false, true, true)]
    [DataRow(true, false, false)]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    [DataRow(true, true, true)]
    [Timeout(15000)]
    public void LaterSelectionInvalidatesPendingSubpageReset(bool isRootPage, bool blockFetch, bool supersedeFetch)
    {
        var scheduler = new QueuedTaskScheduler();
        var alpha = CreateItem("Alpha");
        var beta = CreateItem("Beta");
        var gamma = CreateItem("Gamma");
        var page = new SearchPage();
        page.ReplaceItems([alpha, beta, gamma], notify: false);
        var viewModel = CreateViewModel(page, scheduler);
        viewModel.IsRootPage = isRootPage;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task? fetch = null;
        var completed = false;
        var updates = new List<ItemsUpdatedEventArgs>();
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => updates.Add(args);

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 3);
            scheduler.Drain();
            var first = viewModel.FilteredItems[0];
            var later = viewModel.FilteredItems[1];
            viewModel.UpdateSelectedItemCommand.Execute(first);
            viewModel.ItemsUpdated += OnItemsUpdated;

            if (blockFetch)
            {
                page.OnGetItems = count =>
                {
                    if (count == 2)
                    {
                        started.Set();
                        Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(3)), "The pending refresh was not released.");
                    }
                };
                fetch = Task.Run(() => page.ReplaceItems([gamma, alpha, beta]));
                Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(3)));
            }
            else
            {
                page.ReplaceItems([gamma, alpha, beta]);
            }

            viewModel.UpdateSelectedItemCommand.Execute(later);
            release.Set();
            if (fetch is not null)
            {
                Assert.IsTrue(fetch.Wait(TimeSpan.FromSeconds(3)));
            }

            if (supersedeFetch)
            {
                page.ReplaceItems([alpha, gamma, beta]);
            }

            scheduler.Drain();
            Assert.AreEqual(1, updates.Count);
            Assert.AreEqual(isRootPage, updates[0].ForceFirstItem, "A subpage must honor newer navigation; root pages retain their reset behavior.");
            Assert.AreSame(later, viewModel.FilteredItems[2]);
            completed = true;
        }
        finally
        {
            release.Set();
            try
            {
                fetch?.GetAwaiter().GetResult();
            }
            catch when (!completed)
            {
                // Keep the original test failure when releasing a faulted fetch.
            }

            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(true, false, true)]
    [DataRow(false, false, false)]
    [DataRow(false, true, true)]
    [Timeout(15000)]
    public void ReturningToFirstRowCancelsOnlyTheRefreshAlreadyInFlight(bool navigateBeforeFetch, bool supersedeFetch, bool expectedReset)
    {
        var scheduler = new QueuedTaskScheduler();
        var alpha = CreateItem("Alpha");
        var beta = CreateItem("Beta");
        var gamma = CreateItem("Gamma");
        var page = new SearchPage();
        page.ReplaceItems([alpha, beta, gamma], notify: false);
        var viewModel = CreateViewModel(page, scheduler);
        viewModel.IsRootPage = false;
        var updates = new List<ItemsUpdatedEventArgs>();
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => updates.Add(args);

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 3);
            scheduler.Drain();
            var first = viewModel.FilteredItems[0];
            var second = viewModel.FilteredItems[1];
            viewModel.UpdateSelectedItemCommand.Execute(first);
            viewModel.ItemsUpdated += OnItemsUpdated;

            if (!navigateBeforeFetch)
            {
                page.ReplaceItems([beta, gamma, alpha]);
            }

            viewModel.UpdateSelectedItemCommand.Execute(second);
            viewModel.UpdateSelectedItemCommand.Execute(first);

            if (navigateBeforeFetch || supersedeFetch)
            {
                page.ReplaceItems([gamma, beta, alpha]);
            }

            scheduler.Drain();
            Assert.AreEqual(1, updates.Count);
            Assert.AreEqual(expectedReset, updates[0].ForceFirstItem, "Explicit navigation cancels an existing reset even when it ends on the old first row; a later fetch can request a new reset.");
            Assert.AreSame(first, viewModel.FilteredItems[2]);
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public void DeferredFirstSelectionSurvivesLaterFetches(bool incrementalUpdate)
    {
        var scheduler = new QueuedTaskScheduler();
        var section = new Separator("Apps");
        var alpha = CreateItem("Alpha");
        var beta = CreateItem("Beta");
        var gamma = CreateItem("Gamma");
        var page = new SearchPage();
        page.ReplaceItems([section, alpha, beta, gamma], notify: false);
        var viewModel = CreateViewModel(page, scheduler);
        viewModel.IsRootPage = false;
        var updates = new List<ItemsUpdatedEventArgs>();
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => updates.Add(args);

        try
        {
            viewModel.InitializeProperties();
            scheduler.DrainUntil(() => viewModel.FilteredItems.Count == 4);
            scheduler.Drain();
            viewModel.UpdateSelectedItemCommand.Execute(viewModel.FilteredItems[1]);
            viewModel.ItemsUpdated += OnItemsUpdated;

            page.ReplaceItems([section, beta, alpha, gamma]);
            scheduler.Drain();
            Assert.IsTrue(updates[^1].ForceFirstItem);

            // The view has not delivered its deferred selection change yet.
            if (incrementalUpdate)
            {
                page.ReplaceItems([section, gamma, beta, alpha], totalItems: ListViewModel.IncrementalRefresh);
                scheduler.Drain();
                Assert.IsFalse(updates[^1].ForceFirstItem);
            }

            page.ReplaceItems([section, gamma, beta, alpha]);
            scheduler.Drain();
            Assert.IsTrue(updates[^1].ForceFirstItem, "A newer fetch must retain first-row intent until the view reports selection.");

            viewModel.UpdateSelectedItemCommand.Execute(viewModel.FilteredItems[1]);
            viewModel.UpdateSelectedItemCommand.Execute(viewModel.FilteredItems[2]);
            page.ReplaceItems([section, gamma, alpha, beta]);
            scheduler.Drain();
            Assert.IsFalse(updates[^1].ForceFirstItem, "An explicit later-row selection must end the pending first-row intent.");
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public void ReentrantPublicationDoesNotAdvanceThePhaseBeforeItsMutationRuns()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);
        var reentered = false;
        var publications = 0;
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => publications++;
        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (reentered)
            {
                return;
            }

            reentered = true;
            page.ReplaceItems([CreateItem("Inner")]);
            scheduler.Drain(); // Models WinUI pumping a queued callback during mutation.
            Assert.AreEqual(ListPageFetchPhase.Committed, GetWorkState(viewModel).Phase);
            Assert.AreEqual(0, publications, "A deferred mutation must not report successful publication.");
        }

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            viewModel.ItemsUpdated += OnItemsUpdated;
            viewModel.FilteredItems.CollectionChanged += OnCollectionChanged;
            page.ReplaceItems([CreateItem("Outer")]);
            scheduler.Drain();

            Assert.IsTrue(reentered);
            Assert.AreEqual("Inner", viewModel.FilteredItems.Single().Title);
            Assert.AreEqual(1, publications);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.FilteredItems.CollectionChanged -= OnCollectionChanged;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task FilterReplacingDeferredPublicationCompletesTheCurrentFetch()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new StaticPage([CreateItem("Alpha"), CreateItem("Beta")]);
        var viewModel = CreateViewModel(page, scheduler);
        var reentered = false;
        var publications = 0;
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args) => publications++;
        void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (reentered)
            {
                return;
            }

            reentered = true;
            page.ReplaceItems([CreateItem("Current")]);
            scheduler.Drain();
            Assert.AreEqual(ListPageFetchPhase.Committed, GetWorkState(viewModel).Phase);
            Assert.AreEqual(0, publications, "The replacement has not reached the collection yet.");
            viewModel.SearchTextBox = "Current";
        }

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            viewModel.ItemsUpdated += OnItemsUpdated;
            viewModel.FilteredItems.CollectionChanged += OnCollectionChanged;
            typeof(ListViewModel).GetField("_isLoadingMore", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(viewModel, new InterlockedBoolean(true));

            viewModel.SearchTextBox = "Alpha";
            scheduler.Drain();

            Assert.IsTrue(reentered);
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
            Assert.IsFalse(GetPrivateField<InterlockedBoolean>(viewModel, "_isLoadingMore").Value);
            Assert.AreEqual(ListPageFetchPhase.Published, GetWorkState(viewModel).Phase);

            var beforeBack = publications;
            viewModel.SuspendForNavigation();
            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(beforeBack, publications, "Back must not repeat an already completed publication.");
        }
        finally
        {
            viewModel.FilteredItems.CollectionChanged -= OnCollectionChanged;
            viewModel.ItemsUpdated -= OnItemsUpdated;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [Timeout(15000)]
    public async Task DuplicateSuspendedRequestsReuseTheirPendingRecord()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new SearchPage();
        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            viewModel.SuspendForNavigation();
            page.ReplaceItems([CreateItem("Current")]);
            var pending = GetWorkState(viewModel);
            for (var request = 0; request < 30; request++)
            {
                page.Refresh();
                Assert.AreSame(pending, GetWorkState(viewModel));
            }

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.AreEqual(2, page.GetItemsCount);
            Assert.AreEqual("Current", viewModel.FilteredItems.Single().Title);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(15000)]
    public async Task SuspendedSelectionIsReplayedOnlyAfterResume(bool clearSelection)
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new StaticPage([CreateItem("Alpha"), CreateItem("Beta")]);
        var viewModel = CreateViewModel(page, scheduler);
        var contexts = new List<ICommandBarContext?>();

        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            viewModel.UpdateSelectedItemCommand.Execute(viewModel.FilteredItems[0]);
            scheduler.Drain();
            viewModel.SuspendForNavigation();
            viewModel.CommandBarContextChanged += OnCommandBarContextChanged;

            var requested = clearSelection ? null : viewModel.FilteredItems[1];
            viewModel.UpdateSelectedItemCommand.Execute(requested);
            Assert.AreEqual(0, contexts.Count, "A suspended page must not update the active page's command bar.");

            await viewModel.ResumeAfterNavigation();
            scheduler.Drain();
            Assert.IsTrue(contexts.Count > 0, "The requested selection must be replayed on resume.");
            Assert.AreSame(requested, contexts[^1]);
        }
        finally
        {
            viewModel.CommandBarContextChanged -= OnCommandBarContextChanged;
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }

        void OnCommandBarContextChanged(object? sender, PageCommandBarContextChangedEventArgs e) => contexts.Add(e.Context);
    }

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, true)]
    [DataRow(false, true, true)]
    public async Task ContentAvailabilityReflectsItemsAndEmptyState(
        bool hasItems,
        bool hasEmptyContent,
        bool expectedHasContent)
    {
        var scheduler = new QueuedTaskScheduler();
        IListItem[] items = hasItems ? [CreateItem("Item")] : [];
        var page = new StaticPage(items);
        if (hasEmptyContent)
        {
            page.EmptyContent = new CommandItem(title: "No items");
        }

        var viewModel = CreateViewModel(page, scheduler);

        try
        {
            Assert.IsTrue(viewModel.HasContent, "A page that has not finished initializing has a loading body to show.");
            Assert.IsTrue(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.AreEqual(expectedHasContent, viewModel.HasContent);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task EmptyPageRetainsItsActionWhenSelectionIsClearedOrRestored(bool resume)
    {
        const string actionName = "Run action";
        var scheduler = new QueuedTaskScheduler();
        var action = new AnonymousCommand(() => CommandResult.KeepOpen()) { Name = actionName };
        var page = new StaticPage([]) { EmptyContent = new CommandItem(action) };
        var viewModel = CreateViewModel(page, scheduler);
        ICommandBarContext? context = null;
        viewModel.CommandBarContextChanged += (_, args) => context = args.Context;

        try
        {
            Assert.IsTrue(await viewModel.InitializeAsync());
            scheduler.Drain();
            Assert.IsTrue(viewModel.ShowEmptyContent);
            Assert.AreSame(viewModel.EmptyContent, context);

            if (resume)
            {
                viewModel.SuspendForNavigation();
                await viewModel.ResumeAfterNavigation();
            }
            else
            {
                viewModel.UpdateSelectedItemCommand.Execute(null);
            }

            scheduler.Drain();
            Assert.AreSame(viewModel.EmptyContent, context);
            Assert.IsNotNull(context);
            Assert.AreSame(action, context.PrimaryCommand!.Command.Model.Unsafe);
            Assert.AreEqual(actionName, context.PrimaryCommand.Name);
            Assert.IsTrue(context.PrimaryCommand.ShouldBeVisible);
        }
        finally
        {
            viewModel.Dispose();
            scheduler.Drain();
            viewModel.SafeCleanup();
        }
    }

    private static void FailFirstFetch(int count)
    {
        if (count == 1)
        {
            throw new InvalidOperationException("First fetch failed");
        }
    }

    private static ListPageWorkState GetWorkState(ListViewModel viewModel) =>
        GetPrivateField<ListPageWorkState>(viewModel, "_workState");

    private static async Task WaitForPublishedAsync(ListViewModel viewModel)
    {
        var elapsed = Stopwatch.StartNew();
        while (GetWorkState(viewModel).Phase != ListPageFetchPhase.Published)
        {
            Assert.IsTrue(elapsed.Elapsed < TimeSpan.FromSeconds(3), "The fetch did not finish publishing.");
            await Task.Delay(1);
        }
    }

    private static ListItem CreateItem(string title, string glyph = SearchGlyph) =>
        new(new NoOpCommand { Name = title }) { Icon = new IconInfo(glyph) };

    private static ListViewModel CreateViewModel(IListPage page, TaskScheduler? scheduler = null) =>
        new(page, scheduler ?? TaskScheduler.Default, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);

    private static ShellViewModel CreateShell()
    {
        var hostService = new Mock<IAppHostService>();
        hostService.Setup(service => service.GetDefaultHost()).Returns(new TestHost());
        return new(TaskScheduler.Default, Mock.Of<IRootPageService>(), Mock.Of<IPageViewModelFactoryService>(), hostService.Object);
    }

    private static T GetPrivateField<T>(ListViewModel viewModel, string name) =>
        (T)(typeof(ListViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(viewModel)
            ?? throw new AssertFailedException($"Missing field {name}."));

    private static Task ObserveItemsAsync(ListViewModel viewModel, string expectedTitle, Action action) =>
        ObserveItemsAsync(viewModel, vm => vm.FilteredItems.Count == 1 && vm.FilteredItems[0].Title == expectedTitle, action);

    private static async Task ObserveItemsAsync(ListViewModel viewModel, Func<ListViewModel, bool> predicate, Action action)
    {
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args)
        {
            if (predicate(sender))
            {
                published.TrySetResult();
            }
        }

        viewModel.ItemsUpdated += OnItemsUpdated;
        try
        {
            action();
            await published.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            viewModel.ItemsUpdated -= OnItemsUpdated;
        }
    }
}
