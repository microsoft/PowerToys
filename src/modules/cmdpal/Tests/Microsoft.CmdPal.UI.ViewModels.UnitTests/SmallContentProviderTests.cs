// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public partial class SmallContentProviderTests
{
    [TestMethod]
    public void SmallContent_PassesExactItemAndAdvisorySizeWithoutIdLookup()
    {
        var provider = new TestSmallContentProvider();
        var item = new ListItem(new NoOpCommand()) { SmallContentProvider = provider };
        var context = new TestPageContext();
        var model = CreateModel(item, context);
        var size = new Size(336, 100);
        try
        {
            Assert.AreSame(provider.Content, model.UnsafeGetSmallContent(size));
            Assert.AreSame(item, provider.LastItem);
            Assert.AreEqual(size, provider.LastSize);
            Assert.AreEqual(1, provider.ContentRequests);
        }
        finally
        {
            model.SafeCleanup();
        }
    }

    [TestMethod]
    [DataRow("plain")]
    [DataRow("missing")]
    [DataRow("null")]
    [DataRow("invalid")]
    public void SmallContent_MissingOrInvalidPropertyUsesButtonFallback(string kind)
    {
        CommandItem item = kind == "plain" ? new CommandItem(new NoOpCommand()) : new ListItem(new NoOpCommand());
        if (kind is "null" or "invalid")
        {
            item.GetProperties()[WellKnownExtensionAttributes.SmallContentProvider] = kind == "null" ? null! : "not a provider";
        }

        var context = new TestPageContext();
        var model = CreateModel(item, context);
        try
        {
            Assert.IsNull(model.UnsafeGetSmallContent(new Size(336, 100)));
        }
        finally
        {
            model.SafeCleanup();
        }
    }

    [TestMethod]
    public void SmallContent_IsItemSpecificAndReadsUpdatedProperty()
    {
        var firstProvider = new TestSmallContentProvider();
        var secondProvider = new TestSmallContentProvider();
        var firstItem = new ListItem(new NoOpCommand { Id = "same" }) { SmallContentProvider = firstProvider };
        var secondItem = new ListItem(new NoOpCommand { Id = "same" }) { SmallContentProvider = secondProvider };
        var context = new TestPageContext();
        var first = CreateModel(firstItem, context);
        var second = CreateModel(secondItem, context);
        var size = new Size(336, 100);
        try
        {
            Assert.AreSame(firstProvider.Content, first.UnsafeGetSmallContent(size));
            Assert.AreSame(secondProvider.Content, second.UnsafeGetSmallContent(size));
            Assert.AreSame(firstItem, firstProvider.LastItem);
            Assert.AreSame(secondItem, secondProvider.LastItem);

            firstItem.SmallContentProvider = secondProvider;
            Assert.AreSame(secondProvider.Content, first.UnsafeGetSmallContent(size));
            Assert.AreSame(firstItem, secondProvider.LastItem);

            firstItem.SmallContentProvider = null;
            Assert.IsNull(first.UnsafeGetSmallContent(size));
            Assert.IsFalse(firstItem.GetProperties().ContainsKey(WellKnownExtensionAttributes.SmallContentProvider));
            firstItem.SmallContentProvider = firstProvider;
            first.SafeCleanup();
            Assert.IsNull(first.UnsafeGetSmallContent(size));
            Assert.AreEqual(1, firstProvider.ContentRequests);
        }
        finally
        {
            first.SafeCleanup();
            second.SafeCleanup();
        }
    }

    [TestMethod]
    public void SmallContent_NullAndFailuresAreNotConvertedToSuccessfulContent()
    {
        var provider = new TestSmallContentProvider { Content = null };
        var item = new ListItem(new NoOpCommand()) { SmallContentProvider = provider };
        var context = new TestPageContext();
        var model = CreateModel(item, context);
        try
        {
            Assert.IsNull(model.UnsafeGetSmallContent(new Size(336, 100)));
            provider.ThrowOnRequest = true;
            Assert.ThrowsExactly<InvalidOperationException>(() => model.UnsafeGetSmallContent(new Size(336, 100)));
        }
        finally
        {
            model.SafeCleanup();
        }
    }

    private static CommandItemViewModel CreateModel(ICommandItem item, TestPageContext context)
    {
        var model = new CommandItemViewModel(new ExtensionObject<ICommandItem>(item), new(context), null);
        model.InitializeProperties();
        return model;
    }

    private sealed class TestPageContext : IPageContext
    {
        public TaskScheduler Scheduler => TaskScheduler.Default;

        public ICommandProviderContext ProviderContext => CommandProviderContext.Empty;

        public void ShowException(Exception ex, string? extensionHint = null) =>
            throw new AssertFailedException($"Unexpected exception: {ex}");
    }

    private sealed partial class TestSmallContentProvider : ISmallContentProvider
    {
        public IContent? Content { get; set; } = new FormContent();

        public int ContentRequests { get; private set; }

        public ICommandItem? LastItem { get; private set; }

        public Size LastSize { get; private set; }

        public bool ThrowOnRequest { get; set; }

        public IContent? GetSmallContent(ICommandItem item, Size availableSize)
        {
            ContentRequests++;
            LastItem = item;
            LastSize = availableSize;
            return ThrowOnRequest ? throw new InvalidOperationException("Provider failure") : Content;
        }
    }
}
