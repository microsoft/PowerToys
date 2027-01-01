// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinRT;
using LifecycleMethods = ABI.Microsoft.CommandPalette.Extensions.IPresentationLifecycleMethods;

namespace Microsoft.CommandPalette.Extensions.Toolkit.UnitTests;

[TestClass]
public sealed class PresentationTrackerTests
{
    private sealed partial class Provider : CommandProvider
    {
        public override ICommandItem[] TopLevelCommands()
        {
            return [];
        }
    }

    private sealed partial class TestContext : IPresentationContext
    {
        public IDictionary<string, object> GetProperties()
        {
            return new Dictionary<string, object>();
        }
    }

    private sealed partial class LifecyclePage : ListPage, IPresentationLifecycle
    {
        public IPresentationContext? Context { get; private set; }

        public Guid Started { get; private set; }

        public Guid Stopped { get; private set; }

        public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
        {
            Context = context;
            Started = presentationId;
        }

        public void OnPresentationEnded(Guid presentationId)
        {
            Stopped = presentationId;
        }
    }

    [TestMethod]
    public void LifecycleMarshalsFromAnExistingPageInterface()
    {
        using var plain = MarshalInterface<IPage>.CreateMarshaler(new ListPage());
        var iid = typeof(IPresentationLifecycle).GUID;
        Assert.AreEqual(unchecked((int)0x80004002), plain.TryAs(iid, out _));

        var page = new LifecyclePage();
        using var projected = MarshalInterface<IPage>.CreateMarshaler(page);
        using var lifecycle = projected.As(iid);
        var visit = Guid.NewGuid();
        LifecycleMethods.OnPresentationStarted(lifecycle, visit, null);
        Assert.IsNull(page.Context);
        LifecycleMethods.OnPresentationEnded(lifecycle, visit);
        Assert.AreEqual(visit, page.Started);
        Assert.AreEqual(visit, page.Stopped);
    }

    [TestMethod]
    public void LifecycleMarshalsContextSeparatelyFromThePresentationId()
    {
        var page = new LifecyclePage();
        using var projected = MarshalInterface<IPage>.CreateMarshaler(page);
        using var lifecycle = projected.As(typeof(IPresentationLifecycle).GUID);
        var context = new TestContext();
        var id = Guid.NewGuid();

        LifecycleMethods.OnPresentationStarted(lifecycle, id, context);
        Assert.AreEqual(id, page.Started);
        Assert.AreSame(context, page.Context);
        LifecycleMethods.OnPresentationEnded(lifecycle, id);
        Assert.AreEqual(id, page.Stopped);
    }

    [TestMethod]
    public void ClosingDuringStartStopsWorkBeforeReturning()
    {
        var visit = Guid.NewGuid();
        var stopped = false;
        PresentationTracker? tracker = null;
        tracker = new(() => tracker!.End(visit), () => stopped = true);
        tracker.Start(visit);
        Assert.IsTrue(stopped);
    }

    [TestMethod]
    public void LifecycleIsOptInAndHasAnIndependentMarshallingStub()
    {
        Assert.IsFalse(new ListPage() is IPresentationLifecycle);
        var stub = new Provider().GetApiExtensionStubs().OfType<IPresentationLifecycle>().Single();
        Assert.IsFalse(stub is IPage);
    }

    [TestMethod]
    public void OnlyFirstAndLastPresentationsTransitionSharedWork()
    {
        var starts = 0;
        var stops = 0;
        var tracker = new PresentationTracker(() => starts++, () => stops++);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        tracker.End(a);
        tracker.Start(a);
        tracker.Start(a);
        tracker.Start(b);
        tracker.End(a);
        tracker.End(a);
        Assert.AreEqual(1, starts);
        Assert.AreEqual(0, stops);

        tracker.End(b);
        tracker.End(b);
        Assert.AreEqual(1, stops);
    }

    [TestMethod]
    public void FailedTransitionsAreRetriedWithoutLosingOwners()
    {
        var starts = 0;
        var stops = 0;
        var tracker = new PresentationTracker(
            () =>
            {
                if (++starts == 1)
                {
                    throw new InvalidOperationException();
                }
            },
            () =>
            {
                if (++stops == 1)
                {
                    throw new InvalidOperationException();
                }
            });

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.ThrowsExactly<InvalidOperationException>(() => tracker.Start(a));
        tracker.Start(b);
        tracker.End(a);
        Assert.AreEqual(2, starts);
        Assert.AreEqual(0, stops);
        Assert.ThrowsExactly<InvalidOperationException>(() => tracker.End(b));
        tracker.End(b);
        Assert.AreEqual(2, stops);
    }
}
