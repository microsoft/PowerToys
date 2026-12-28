// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public sealed partial class PageInteractionCoordinatorTests
{
    private sealed partial class SdkPage : ListPage, IPresentationLifecycle
    {
        internal IPresentationContext? Context { get; private set; }

        internal Guid Visit { get; private set; }

        public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
        {
            Context = context;
            Visit = presentationId;
        }

        public void OnPresentationEnded(Guid presentationId)
        {
            if (presentationId == Visit)
            {
                Visit = Guid.Empty;
            }
        }
    }

    [TestMethod]
    public async Task SdkLifecycleIsOptionalOnExistingListPages()
    {
        Assert.IsNull(PagePresentation.TryCreate(new ListPage()));
        var page = new SdkPage();
        var view = PagePresentation.TryCreate(page)!;
        await view.SetPresented(true);
        Assert.AreNotEqual(Guid.Empty, page.Visit);
        Assert.IsNull(page.Context);
        await view.SetPresented(false);
        Assert.AreEqual(Guid.Empty, page.Visit);
    }

    private sealed partial class TrackingPage : ListPage, IBuiltInPresentationLifecycle
    {
        private readonly Channel<(bool Active, Guid Id)> _changes = Channel.CreateUnbounded<(bool, Guid)>();

        internal Action? Starting { get; set; }

        internal Action? Ending { get; set; }

        internal bool HasChanges => _changes.Reader.TryPeek(out _);

        internal async Task<Guid> ExpectAsync(bool active)
        {
            var change = await _changes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(active, change.Active);
            Assert.AreNotEqual(Guid.Empty, change.Id);
            return change.Id;
        }

        public void OnPresentationStarted(Guid presentationId)
        {
            _changes.Writer.TryWrite((true, presentationId));
            Starting?.Invoke();
        }

        public void OnPresentationEnded(Guid presentationId)
        {
            _changes.Writer.TryWrite((false, presentationId));
            Ending?.Invoke();
        }
    }

    [TestMethod]
    public async Task PresentationRequiresInitializationAndVisibility()
    {
        var model = new TrackingPage();
        var page = new PageViewModel(model, TaskScheduler.Default, new TestAppExtensionHost(), CommandProviderContext.Empty);
        using var host = new PageInteractionCoordinator(new TestCommandBar());
        host.AttachPage(page);
        host.SetHostVisible(true);
        Assert.IsFalse(model.HasChanges);
        Assert.IsTrue(await page.InitializeAsync());
        var first = await model.ExpectAsync(true);

        host.AttachPage(page);
        host.SetHostVisible(true);
        host.SetHostVisible(false);
        Assert.AreEqual(first, await model.ExpectAsync(false));

        host.SetHostVisible(true);
        var second = await model.ExpectAsync(true);
        Assert.AreNotEqual(first, second);
        host.AttachPage(null);
        Assert.AreEqual(second, await model.ExpectAsync(false));

        host.AttachPage(page);
        var third = await model.ExpectAsync(true);
        await page.CleanupAsync();
        Assert.AreEqual(third, await model.ExpectAsync(false));
        host.SetHostVisible(false);
        host.SetHostVisible(true);
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public async Task SlowPresentationStartCoalescesSupersededVisitsAndBalancesCallbacks()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new TrackingPage { Starting = () => release.Task.Wait(TimeSpan.FromSeconds(5)) };
        var view = PagePresentation.TryCreate(model)!;
        var worker = view.SetPresented(true);
        var first = await model.ExpectAsync(true);
        try
        {
            for (var i = 0; i < 10; i++)
            {
                Assert.AreSame(worker, view.SetPresented(false));
                Assert.AreSame(worker, view.SetPresented(true));
            }

            Assert.IsFalse(model.HasChanges);
        }
        finally
        {
            release.TrySetResult();
        }

        await worker.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        var last = await model.ExpectAsync(true);
        Assert.AreNotEqual(first, last);
        await view.SetPresented(false);
        Assert.AreEqual(last, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public async Task IndependentViewsAndThrowingCallbacksDoNotLosePresentationEnd()
    {
        Assert.IsNull(PagePresentation.TryCreate(new ListPage()));
        var model = new TrackingPage
        {
            Starting = () => throw new InvalidOperationException(),
            Ending = () => Marshal.ThrowExceptionForHR(unchecked((int)0x80010108)),
        };
        var first = PagePresentation.TryCreate(model)!;
        var second = PagePresentation.TryCreate(model)!;
        await first.SetPresented(true);
        var a = await model.ExpectAsync(true);
        model.Starting = null;
        await second.SetPresented(true);
        var b = await model.ExpectAsync(true);
        Assert.AreNotEqual(a, b);
        await second.SetPresented(false);
        await first.SetPresented(false);
        Assert.AreEqual(b, await model.ExpectAsync(false));
        Assert.AreEqual(a, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    [DataRow(unchecked((int)0x80010109))]
    [DataRow(unchecked((int)0x8001010A))]
    [DataRow(unchecked((int)0x800706BB))]
    public async Task BusyCallbacksRetryWithTheSamePresentationId(int hresult)
    {
        var model = new TrackingPage();
        var view = PagePresentation.TryCreate(model)!;
        model.Starting = () =>
        {
            model.Starting = null;
            Marshal.ThrowExceptionForHR(hresult);
        };
        model.Ending = () =>
        {
            model.Ending = null;
            _ = view.SetPresented(true);
            Marshal.ThrowExceptionForHR(hresult);
        };

        await view.SetPresented(true).WaitAsync(TimeSpan.FromSeconds(5));
        var first = await model.ExpectAsync(true);
        Assert.AreEqual(first, await model.ExpectAsync(true));
        Assert.IsFalse(model.HasChanges);

        await view.SetPresented(false).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        var second = await model.ExpectAsync(true);
        Assert.AreNotEqual(first, second);
        await view.SetPresented(false);
        Assert.AreEqual(second, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public async Task SupersededStartIsEndedWithoutRetryingIt()
    {
        var model = new TrackingPage();
        var view = PagePresentation.TryCreate(model)!;
        model.Starting = () =>
        {
            model.Starting = null;
            _ = view.SetPresented(false);
            _ = view.SetPresented(true);
            Marshal.ThrowExceptionForHR(unchecked((int)0x8001010A));
        };

        await view.SetPresented(true).WaitAsync(TimeSpan.FromSeconds(5));
        var first = await model.ExpectAsync(true);
        Assert.AreEqual(first, await model.ExpectAsync(false));
        var second = await model.ExpectAsync(true);
        Assert.AreNotEqual(first, second);
        await view.SetPresented(false);
        Assert.AreEqual(second, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);
    }

    [TestMethod]
    public async Task PersistentBusyFailuresExhaustRetriesAndAllowLaterPresentations()
    {
        var model = new TrackingPage
        {
            Starting = () => Marshal.ThrowExceptionForHR(unchecked((int)0x8001010A)),
            Ending = () => Marshal.ThrowExceptionForHR(unchecked((int)0x8001010A)),
        };
        var view = PagePresentation.TryCreate(model)!;

        await view.SetPresented(true).WaitAsync(TimeSpan.FromSeconds(5));
        var first = await model.ExpectAsync(true);
        Assert.AreEqual(first, await model.ExpectAsync(true));
        Assert.AreEqual(first, await model.ExpectAsync(true));
        Assert.IsFalse(model.HasChanges);

        await view.SetPresented(false).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        Assert.AreEqual(first, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);

        model.Starting = null;
        model.Ending = null;
        await view.SetPresented(true);
        var second = await model.ExpectAsync(true);
        Assert.AreNotEqual(first, second);
        await view.SetPresented(false);
        Assert.AreEqual(second, await model.ExpectAsync(false));
        Assert.IsFalse(model.HasChanges);
    }
}
