// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Dispatching;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class ContentTreeViewModel(ITreeContent tree, WeakReference<IPageContext> context)
    : ContentViewModel(context)
{
    private readonly Lock _childrenLock = new();
    private long _childrenVersion;
    private long _publishedChildrenVersion;
    private IReadOnlyList<ContentViewModel>? _publishingChildren;
    private ExtensionPropertySubscription _modelSubscription;
    private long _rootVersion;
    private long _publishedRootVersion;
    private bool _itemsSubscribed;

    public ExtensionObject<ITreeContent> Model { get; } = new(tree);

    // Remember - "observable" properties from the model (via PropChanged)
    // cannot be marked [ObservableProperty]
    public ContentViewModel? RootContent { get; protected set; }

    public ObservableCollection<ContentViewModel> Children { get; } = [];

    public bool HasChildren => Children.Count > 0;

    // This is the content that's actually bound in XAML. We needed a
    // collection, even if the collection is just a single item.
    public ObservableCollection<ContentViewModel> Root => RootContent is { } root ? [root] : [];

    public override void InitializeProperties()
    {
        var model = Model.Unsafe;
        if (model is null)
        {
            return;
        }

        try
        {
            if (!_modelSubscription.TrySubscribe(model, Model_PropChanged))
            {
                return;
            }

            RefreshRoot(model);
            if (!_modelSubscription.IsClosed)
            {
                FetchContent();
                SubscribeToChildren(model);
            }
        }
        catch
        {
            SafeCleanup();
            throw;
        }
    }

    public ContentViewModel? ViewModelFromContent(IContent content, WeakReference<IPageContext> context)
    {
        var viewModel = ContentViewModelFactory.Create(content, context);
        return viewModel is null ? null : ShareFallbackContext(viewModel);
    }

    private void SubscribeToChildren(ITreeContent model)
    {
        if (_modelSubscription.IsClosed)
        {
            return;
        }

        try
        {
            model.ItemsChanged += Model_ItemsChanged;
        }
        finally
        {
            // An in-flight add owns removal if cleanup has already run.
            bool detach;
            lock (_childrenLock)
            {
                detach = _modelSubscription.IsClosed;
                _itemsSubscribed = !detach;
            }

            if (detach)
            {
                DetachItemsChanged(model);
            }
        }
    }

    private void DetachItemsChanged(ITreeContent model)
    {
        if (CleanupThreadPool.ShouldQueue)
        {
            _ = CleanupThreadPool.Queue(() => model.ItemsChanged -= Model_ItemsChanged, "Detach tree items handler");
            return;
        }

        model.ItemsChanged -= Model_ItemsChanged;
    }

    // TODO: Does this need to hop to a _different_ thread, so that we don't block the extension while we're fetching?
    private void Model_ItemsChanged(object sender, IItemsChangedEventArgs args) => FetchContent();

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        if (_modelSubscription.IsClosed)
        {
            return;
        }

        if (SynchronizationContext.Current is DispatcherQueueSynchronizationContext)
        {
            _ = Task.Run(() => FetchChangedProperty(args));
            return;
        }

        FetchChangedProperty(args);
    }

    private void FetchChangedProperty(IPropChangedEventArgs args)
    {
        try
        {
            var propName = args.PropertyName;
            FetchProperty(propName);
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    protected void FetchProperty(string propertyName)
    {
        var model = Model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        if (propertyName == nameof(RootContent))
        {
            RefreshRoot(model);
            return;
        }

        UpdateProperty(propertyName);
    }

    private void RefreshRoot(ITreeContent model)
    {
        long version;
        lock (_childrenLock)
        {
            if (_modelSubscription.IsClosed)
            {
                return;
            }

            version = ++_rootVersion;
        }

        var root = model.RootContent;
        var candidate = root is null ? null : ViewModelFromContent(root, PageContext);
        var toRelease = candidate;
        try
        {
            candidate?.InitializeProperties();
            lock (_childrenLock)
            {
                // A failed replacement must not invalidate a usable root.
                if (_modelSubscription.IsClosed || version < _publishedRootVersion)
                {
                    return;
                }

                _publishedRootVersion = version;
                toRelease = RootContent;
                RootContent = candidate;
                UpdateProperty(nameof(RootContent), nameof(Root));
            }
        }
        finally
        {
            toRelease?.SafeCleanup();
        }
    }

    //// Run on background thread, from InitializeAsync or Model_ItemsChanged
    private void FetchContent()
    {
        if (_modelSubscription.IsClosed)
        {
            return;
        }

        var version = Interlocked.Increment(ref _childrenVersion);
        List<ContentViewModel> newContent = [];
        var queued = false;
        try
        {
            var newItems = Model.Unsafe!.GetChildren();

            foreach (var item in newItems)
            {
                var viewModel = ViewModelFromContent(item, PageContext);
                if (viewModel is not null)
                {
                    newContent.Add(viewModel);
                    viewModel.InitializeProperties();
                }
            }

            queued = TryDoOnUiThread(() => PublishChildren(newContent, version));
        }
        catch (Exception ex)
        {
            ShowException(ex);
            throw;
        }
        finally
        {
            if (!queued)
            {
                CleanupChildren(newContent);
            }
        }
    }

    private void PublishChildren(List<ContentViewModel> newContent, long version)
    {
        List<ContentViewModel> removed;
        lock (_childrenLock)
        {
            if (_modelSubscription.IsClosed || version < _publishedChildrenVersion)
            {
                removed = newContent;
            }
            else
            {
                _publishedChildrenVersion = version;

                // CollectionChanged can trigger cleanup before the last item is inserted.
                _publishingChildren = newContent;
                try
                {
                    ListHelpers.InPlaceUpdateList(Children, newContent, out removed);
                }
                finally
                {
                    _publishingChildren = null;
                }

                if (!_modelSubscription.IsClosed)
                {
                    UpdateProperty(nameof(HasChildren));
                }
            }
        }

        if (removed.Count != 0)
        {
            _ = Task.Run(() => CleanupChildren(removed));
        }
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();
        IReadOnlyList<ContentViewModel> children;
        bool subscribed;
        lock (_childrenLock)
        {
            if (_modelSubscription.IsClosed)
            {
                return;
            }

            subscribed = _modelSubscription.Close();
            children = _publishingChildren ?? Children;
        }

        // The outgoing repeater can still be bound to Children on the UI thread.
        RootContent?.SafeCleanup();
        CleanupChildren(children);
        var model = Model.Unsafe;
        if (model is not null)
        {
            try
            {
                if (subscribed)
                {
                    ExtensionPropertySubscription.Detach(model, Model_PropChanged);
                }
            }
            finally
            {
                if (_itemsSubscribed)
                {
                    DetachItemsChanged(model);
                }
            }
        }
    }

    private static void CleanupChildren(IEnumerable<ContentViewModel> children)
    {
        foreach (var child in children)
        {
            child.SafeCleanup();
        }
    }
}
