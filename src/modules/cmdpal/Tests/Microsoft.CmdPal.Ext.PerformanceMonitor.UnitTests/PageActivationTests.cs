// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CoreWidgetProvider.Widgets.Enums;
using Microsoft.CommandPalette.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor.UnitTests;

[TestClass]
public partial class PageActivationTests
{
    private static readonly int[] _expectedItemCounts = [1, 2, 3];

    private sealed partial class TrackingWidgetPage : WidgetPage
    {
        public int ActivationCount { get; private set; }

        public bool ShowingDetails { get; private set; }

        public int Sample { get; set; }

        public int ChartLoads { get; private set; }

        public Action LoadingChart { get; set; }

        public int DeactivationCount { get; private set; }

        public TrackingWidgetPage()
        {
            Template[WidgetPageState.Content] = "{}";
        }

        public void ShutDown()
        {
            StopActivations();
        }

        protected override void RequestDetails(bool active)
        {
            ShowingDetails = active;
        }

        public void TriggerItemsChanged(int totalItems)
        {
            RaiseItemsChanged(totalItems);
        }

        public void SelectSample(int sample)
        {
            SelectDevice(() => Sample = sample);
        }

        protected override void LoadContentData()
        {
            ContentData["sample"] = Sample;
        }

        protected override void LoadChartData(JsonObject data)
        {
            LoadingChart?.Invoke();
            ChartLoads++;
            data["chart"] = Sample;
        }

        protected override string GetTemplatePath(WidgetPageState page) => string.Empty;

        protected override void OnActivated() => ActivationCount++;

        protected override void OnDeactivated() => DeactivationCount++;
    }

    private sealed partial class ThrowingTrackingWidgetPage : WidgetPage
    {
        public int ActivationAttempts { get; private set; }

        public int DeactivationAttempts { get; private set; }

        public int RemainingActivationFailures { get; set; }

        public int RemainingDeactivationFailures { get; set; }

        protected override void LoadContentData()
        {
        }

        protected override string GetTemplatePath(WidgetPageState page) => string.Empty;

        protected override void OnActivated()
        {
            ActivationAttempts++;
            if (RemainingActivationFailures > 0)
            {
                RemainingActivationFailures--;
                throw new InvalidOperationException("Activation failed.");
            }
        }

        protected override void OnDeactivated()
        {
            DeactivationAttempts++;
            if (RemainingDeactivationFailures > 0)
            {
                RemainingDeactivationFailures--;
                throw new InvalidOperationException("Deactivation failed.");
            }
        }
    }

    [TestMethod]
    [DataRow(unchecked((int)0x800706BA), 1)]
    [DataRow(unchecked((int)0x80010108), 1)]
    [DataRow(unchecked((int)0x80004005), 2)]
    public void ItemsChanged_SubscriberFailuresDoNotAffectActivation(int hresult, int expectedFailures)
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var id = Guid.NewGuid();
        lifecycle.OnPresentationStarted(id, null);
        var failures = 0;
        List<int> notifications = [];
        TypedEventHandler<object, IItemsChangedEventArgs> broken = (_, _) =>
        {
            failures++;
            Marshal.ThrowExceptionForHR(hresult);
        };
        TypedEventHandler<object, IItemsChangedEventArgs> healthy = (_, args) => notifications.Add(args.TotalItems);
        page.ItemsChanged += broken;
        page.ItemsChanged += healthy;

        page.TriggerItemsChanged(1);
        page.TriggerItemsChanged(2);
        page.ItemsChanged -= broken;
        page.TriggerItemsChanged(3);

        Assert.AreEqual(expectedFailures, failures);
        CollectionAssert.AreEqual(_expectedItemCounts, notifications);
        page.ItemsChanged -= healthy;
        Assert.AreEqual(1, page.ActivationCount);
        Assert.AreEqual(0, page.DeactivationCount);

        lifecycle.OnPresentationEnded(id);
        Assert.AreEqual(1, page.DeactivationCount);
    }

    [TestMethod]
    public void WidgetSharesSamplingBetweenListAndIndependentViews()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        page.PushActivate();
        lifecycle.OnPresentationStarted(a, null);
        lifecycle.OnPresentationStarted(b, null);
        lifecycle.OnPresentationEnded(a);
        lifecycle.OnPresentationEnded(a);
        page.PopActivate();
        Assert.AreEqual(1, page.ActivationCount);
        Assert.AreEqual(0, page.DeactivationCount);

        lifecycle.OnPresentationEnded(b);
        Assert.AreEqual(1, page.DeactivationCount);
    }

    [TestMethod]
    public void ClosingTheLastDetailViewLeavesOverviewSamplingActive()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        page.PushActivate();
        Assert.IsFalse(page.ShowingDetails);
        lifecycle.OnPresentationStarted(a, null);
        lifecycle.OnPresentationStarted(b, null);
        lifecycle.OnPresentationEnded(a);
        Assert.IsTrue(page.ShowingDetails);
        lifecycle.OnPresentationEnded(b);
        Assert.IsFalse(page.ShowingDetails);
        Assert.AreEqual(0, page.DeactivationCount);

        page.PopActivate();
        Assert.AreEqual(1, page.DeactivationCount);
    }

    [TestMethod]
    public async Task ChartBuiltDuringHideIsNotPublishedAfterDeactivation()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        var visit = Guid.NewGuid();
        lifecycle.OnPresentationStarted(visit, null);
        page.Sample = 1;
        page.UpdateWidget();
        var displayed = form.DataJson;

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        page.LoadingChart = () =>
        {
            entered.SetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        };
        page.Sample = 2;
        var update = Task.Run(page.UpdateWidget);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            lifecycle.OnPresentationEnded(visit);
        }
        finally
        {
            release.Set();
            await update;
        }

        Assert.AreEqual(displayed, form.DataJson);
    }

    [TestMethod]
    public async Task SlowChartSubscriberDoesNotBlockHideOrAccumulateTicks()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        var visit = Guid.NewGuid();
        var next = Guid.NewGuid();
        page.PushActivate();
        lifecycle.OnPresentationStarted(visit, null);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var notifications = 0;
        void OnChanged(object sender, IPropChangedEventArgs args)
        {
            if (args.PropertyName == nameof(IFormContent.DataJson) && Interlocked.Increment(ref notifications) == 1)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(15));
            }
        }

        form.PropChanged += OnChanged;
        page.Sample = 1;
        var update = Task.Run(page.UpdateWidget);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Sample = 2;
            await Task.Run(() =>
            {
                for (var i = 0; i < 50; i++)
                {
                    page.UpdateWidget();
                }
            }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, notifications);
            Assert.AreEqual(1, page.ChartLoads);
            await Task.Run(() => lifecycle.OnPresentationEnded(visit)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(page.ShowingDetails);

            var labelUpdates = 0;
            page.Updated += (_, _) => Interlocked.Increment(ref labelUpdates);
            page.UpdateWidget();
            Assert.AreEqual(1, labelUpdates);
            Assert.AreEqual(2, page.GetDataSnapshot()["sample"]!.GetValue<int>());
            Assert.AreEqual(1, notifications);
            Assert.AreEqual(1, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());

            // Back can resume the same view model before the previous notification returns.
            await Task.Run(() => lifecycle.OnPresentationStarted(next, null)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, notifications);
        }
        finally
        {
            release.Set();
            await update.WaitAsync(TimeSpan.FromSeconds(5));
            form.PropChanged -= OnChanged;
        }

        Assert.AreEqual(2, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());
        Assert.AreEqual(2, notifications);
        page.Sample = 3;
        page.UpdateWidget();
        Assert.AreEqual(3, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());
        lifecycle.OnPresentationEnded(next);
        page.PopActivate();
    }

    [TestMethod]
    public async Task SlowInitialChartNotificationDoesNotBlockPresentationEnd()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        page.PushActivate();
        page.Sample = 1;
        page.UpdateWidget();

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        void OnChanged(object sender, IPropChangedEventArgs args)
        {
            if (args.PropertyName == nameof(IFormContent.DataJson))
            {
                entered.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(15));
                finished.TrySetResult();
            }
        }

        form.PropChanged += OnChanged;
        var visit = Guid.NewGuid();
        var start = Task.Run(() => lifecycle.OnPresentationStarted(visit, null));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await start.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Run(() => lifecycle.OnPresentationEnded(visit)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(page.ShowingDetails);
        }
        finally
        {
            release.Set();
            form.PropChanged -= OnChanged;
            await start.WaitAsync(TimeSpan.FromSeconds(5));
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.PopActivate();
        }
    }

    [TestMethod]
    public void DeviceSelectionDuringALabelUpdatePublishesMatchingTextAndHistory()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        var visit = Guid.NewGuid();
        lifecycle.OnPresentationStarted(visit, null);
        page.Sample = 1;
        page.Updated += OnUpdated;
        page.UpdateWidget();
        var data = JsonNode.Parse(form.DataJson)!;
        Assert.AreEqual(2, data["chart"]!.GetValue<int>());
        Assert.AreEqual(2, data["sample"]!.GetValue<int>());
        lifecycle.OnPresentationEnded(visit);

        void OnUpdated(object sender, EventArgs args)
        {
            page.Updated -= OnUpdated;
            page.SelectSample(2);
        }
    }

    [TestMethod]
    public async Task DeviceSelectionDuringChartNotificationPublishesWithoutAnotherTick()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        var visit = Guid.NewGuid();
        lifecycle.OnPresentationStarted(visit, null);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var notifications = 0;
        void OnChanged(object sender, IPropChangedEventArgs args)
        {
            if (args.PropertyName == nameof(IFormContent.DataJson) && Interlocked.Increment(ref notifications) == 1)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(15));
            }
        }

        form.PropChanged += OnChanged;
        page.Sample = 1;
        var update = Task.Run(page.UpdateWidget);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Run(() =>
            {
                page.SelectSample(2);
                page.SelectSample(3);
            }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, notifications);
            var snapshot = page.GetDataSnapshot();
            Assert.AreEqual(3, snapshot["sample"]!.GetValue<int>());
            Assert.AreEqual(3, snapshot["chart"]!.GetValue<int>());
        }
        finally
        {
            release.Set();
            await update.WaitAsync(TimeSpan.FromSeconds(5));
            form.PropChanged -= OnChanged;
            lifecycle.OnPresentationEnded(visit);
        }

        var displayed = JsonNode.Parse(form.DataJson)!;
        Assert.AreEqual(3, displayed["sample"]!.GetValue<int>());
        Assert.AreEqual(3, displayed["chart"]!.GetValue<int>());
        Assert.AreEqual(2, notifications);
    }

    [TestMethod]
    public void LabelOnlySamplingDoesNotBuildChartPayloads()
    {
        var page = new TrackingWidgetPage();
        page.PushActivate();
        for (var i = 1; i <= 5; i++)
        {
            page.Sample = i;
            page.UpdateWidget();
        }

        Assert.AreEqual(0, page.ChartLoads);
        Assert.AreEqual(5, page.GetDataSnapshot()["chart"]!.GetValue<int>());
        Assert.AreEqual(1, page.ChartLoads);
        page.PopActivate();
    }

    [TestMethod]
    public void HiddenChartStaysStillWhileTheOverviewContinuesSampling()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        var form = (IFormContent)page.GetContent()[0];
        page.PushActivate();
        var visit = Guid.NewGuid();
        lifecycle.OnPresentationStarted(visit, null);
        page.Sample = 1;
        page.UpdateWidget();
        Assert.AreEqual(1, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());

        lifecycle.OnPresentationEnded(visit);
        page.Sample = 2;
        page.UpdateWidget();
        Assert.AreEqual(2, page.GetDataSnapshot()["sample"]!.GetValue<int>());
        Assert.AreEqual(1, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());

        var next = Guid.NewGuid();
        lifecycle.OnPresentationStarted(next, null);
        Assert.AreEqual(2, JsonNode.Parse(form.DataJson)!["sample"]!.GetValue<int>());
        lifecycle.OnPresentationEnded(next);
        page.PopActivate();
    }

    [TestMethod]
    public void LateCallbacksCannotRestartDisposedWidgets()
    {
        var page = new TrackingWidgetPage();
        var lifecycle = (IPresentationLifecycle)page;
        page.PushActivate();
        lifecycle.OnPresentationStarted(Guid.NewGuid(), null);
        Assert.IsTrue(page.ShowingDetails);
        page.ShutDown();
        page.PopActivate();
        page.PushActivate();
        lifecycle.OnPresentationStarted(Guid.NewGuid(), null);

        Assert.IsFalse(page.ShowingDetails);
        Assert.AreEqual(1, page.ActivationCount);
        Assert.AreEqual(1, page.DeactivationCount);
    }

    [TestMethod]
    public void WidgetActivation_UsesZeroToOneAndOneToZeroTransitions()
    {
        var page = new TrackingWidgetPage();

        page.PopActivate();
        page.PushActivate();
        page.PushActivate();
        page.PopActivate();

        Assert.AreEqual(1, page.ActivationCount);
        Assert.AreEqual(0, page.DeactivationCount);

        page.PopActivate();
        page.PopActivate();

        Assert.AreEqual(1, page.ActivationCount);
        Assert.AreEqual(1, page.DeactivationCount);

        page.PushActivate();

        Assert.AreEqual(2, page.ActivationCount);
        Assert.AreEqual(1, page.DeactivationCount);
    }

    [TestMethod]
    public void ActivationFailure_IsContainedAndRetriedWithoutLosingOwners()
    {
        var page = new ThrowingTrackingWidgetPage { RemainingActivationFailures = 1 };

        page.PushActivate();
        Assert.AreEqual(1, page.ActivationAttempts);

        page.PushActivate();
        Assert.AreEqual(2, page.ActivationAttempts);

        page.PopActivate();
        Assert.AreEqual(0, page.DeactivationAttempts);

        page.PopActivate();
        Assert.AreEqual(1, page.DeactivationAttempts);
    }

    [TestMethod]
    public void DeactivationFailure_IsContainedAndRetriedAtZeroOwners()
    {
        var page = new ThrowingTrackingWidgetPage { RemainingDeactivationFailures = 1 };

        page.PushActivate();
        page.PopActivate();
        Assert.AreEqual(1, page.DeactivationAttempts);

        page.PopActivate();
        Assert.AreEqual(2, page.DeactivationAttempts);
    }
}
