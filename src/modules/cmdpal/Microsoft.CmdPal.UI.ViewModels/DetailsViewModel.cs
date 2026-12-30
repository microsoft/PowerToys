// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class DetailsViewModel : ExtensionObjectViewModel
{
    private readonly ExtensionObject<IDetails> _detailsModel;
    private readonly Lock _contentLock = new();
    private ExtensionPropertySubscription _modelSubscription;
    private INotifyPropChanged? _observableDetails;
    private long _contentVersion;
    private long _publishedContentVersion;
    private IReadOnlyList<ContentViewModel>? _publishingContent;
    private long _metadataVersion;
    private long _publishedMetadataVersion;

    // Remember - "observable" properties from the model (via PropChanged)
    // cannot be marked [ObservableProperty]
    public IconInfoViewModel HeroImage { get; private set; } = new(null);

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public ContentSize? Size { get; private set; } = ContentSize.Small;

    // Metadata is an array of IDetailsElement,
    //   where IDetailsElement = {IDetailsTags, IDetailsLink, IDetailsSeparator, IDetailsCommands}
    public List<DetailsElementViewModel> Metadata { get; private set; } = [];

    public ObservableCollection<ContentViewModel> Content { get; } = [];

    public DetailsViewModel(IDetails details, WeakReference<IPageContext> context)
        : base(context)
    {
        _detailsModel = new(details);
    }

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        if (_modelSubscription.IsClosed)
        {
            return;
        }

        try
        {
            FetchProperty(args.PropertyName);
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    private void FetchProperty(string propertyName)
    {
        var model = _detailsModel.Unsafe;
        if (model is null)
        {
            return;
        }

        switch (propertyName)
        {
            case nameof(IDetails.Title):
                Title = model.Title ?? string.Empty;
                UpdateProperty(nameof(Title));
                break;
            case nameof(IDetails.Body):
                Body = model.Body ?? string.Empty;
                UpdateProperty(nameof(Body));
                break;
            case nameof(IDetails.HeroImage):
                HeroImage = new(model.HeroImage);
                HeroImage.InitializeProperties();
                UpdateProperty(nameof(HeroImage));
                break;
            case nameof(IDetails.Metadata):
                RebuildMetadata(model, notify: true);
                break;

            // here be dragons: IDetails2 exposes a method GetContent() to build
            // the content object. But the property change comes in under the name
            // "Content". So yes, this intentionally uses the toolkit's property name
            case nameof(Details.Content):
                RebuildContent(model);
                break;
        }
    }

    private void RebuildMetadata(IDetails model, bool notify)
    {
        var version = Interlocked.Increment(ref _metadataVersion);
        var newMetadata = new List<DetailsElementViewModel>();
        var toRelease = newMetadata;
        try
        {
            foreach (var element in model.Metadata ?? [])
            {
                DetailsElementViewModel? vm = element.Data switch
                {
                    IDetailsSeparator => new DetailsSeparatorViewModel(element, this.PageContext),
                    IDetailsLink => new DetailsLinkViewModel(element, this.PageContext),
                    IDetailsCommands => new DetailsCommandsViewModel(element, this.PageContext),
                    IDetailsTags => new DetailsTagsViewModel(element, this.PageContext),
                    _ => null,
                };
                if (vm is not null)
                {
                    ShareFallbackContext(vm);
                    newMetadata.Add(vm);
                    vm.InitializeProperties();
                }
            }

            lock (_contentLock)
            {
                if (_modelSubscription.IsClosed || version < _publishedMetadataVersion)
                {
                    return;
                }

                _publishedMetadataVersion = version;
                toRelease = Metadata;
                Metadata = newMetadata;
            }

            if (notify)
            {
                UpdateProperty(nameof(Metadata));
            }
        }
        finally
        {
            CleanupChildren(toRelease);
        }
    }

    public override void InitializeProperties()
    {
        var model = _detailsModel.Unsafe;
        if (model is null || _modelSubscription.IsClosed)
        {
            return;
        }

        if (model is INotifyPropChanged observable)
        {
            // Avoid querying the extension for this optional interface again during cleanup.
            _observableDetails = observable;
            _modelSubscription.TrySubscribe(observable, Model_PropChanged);
            if (_modelSubscription.IsClosed)
            {
                return;
            }
        }

        Title = model.Title ?? string.Empty;
        Body = model.Body ?? string.Empty;
        HeroImage = new(model.HeroImage);
        HeroImage.InitializeProperties();

        UpdateProperty(nameof(Title));
        UpdateProperty(nameof(Body));
        UpdateProperty(nameof(HeroImage));

        if (model is IExtendedAttributesProvider provider)
        {
            if (provider.GetProperties()?.TryGetValue("Size", out var rawValue) == true)
            {
                if (rawValue is int sizeAsInt)
                {
                    Size = (ContentSize)sizeAsInt;
                }
            }
        }

        Size ??= ContentSize.Small;

        UpdateProperty(nameof(Size));

        RebuildMetadata(model, notify: false);
        RebuildContent(model);
    }

    private void RebuildContent(IDetails model)
    {
        if (model is not IDetails2 details2)
        {
            return;
        }

        long version;
        lock (_contentLock)
        {
            if (_modelSubscription.IsClosed)
            {
                return;
            }

            version = ++_contentVersion;
        }

        List<ContentViewModel> content = [];
        var queued = false;
        try
        {
            foreach (var item in details2.GetContent())
            {
                var viewModel = CommandPaletteContentPageViewModel.CreateViewModel(item, PageContext);
                if (viewModel is not null)
                {
                    ShareFallbackContext(viewModel);
                    content.Add(viewModel);
                    viewModel.InitializeProperties();
                }
            }

            queued = TryDoOnUiThread(() => PublishContent(content, version));
        }
        finally
        {
            if (!queued)
            {
                CleanupChildren(content);
            }
        }
    }

    private void PublishContent(List<ContentViewModel> content, long version)
    {
        List<ContentViewModel> removed;
        lock (_contentLock)
        {
            // A failed refresh must not invalidate content already queued for the UI.
            if (_modelSubscription.IsClosed || version < _publishedContentVersion)
            {
                removed = content;
            }
            else
            {
                _publishedContentVersion = version;

                // CollectionChanged can trigger cleanup before the last item is inserted.
                _publishingContent = content;
                try
                {
                    ListHelpers.InPlaceUpdateList(Content, content, out removed);
                }
                finally
                {
                    _publishingContent = null;
                }

                if (!_modelSubscription.IsClosed)
                {
                    UpdateProperty(nameof(Content));
                }
            }
        }

        if (removed.Count != 0)
        {
            _ = Task.Run(() => CleanupChildren(removed));
        }
    }

    private static void CleanupChildren(IEnumerable<ExtensionObjectViewModel> children)
    {
        foreach (var child in children)
        {
            child.SafeCleanup();
        }
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();

        IReadOnlyList<ContentViewModel> content;
        bool wasSubscribed;
        lock (_contentLock)
        {
            if (_modelSubscription.IsClosed)
            {
                return;
            }

            wasSubscribed = _modelSubscription.Close();
            content = _publishingContent ?? Content;
        }

        // The details pane can still be bound to these collections during worker cleanup.
        CleanupChildren(content);
        CleanupChildren(Metadata);
        if (wasSubscribed && _observableDetails is { } observable)
        {
            ExtensionPropertySubscription.Detach(observable, Model_PropChanged);
        }
    }

    internal static DetailsViewModel? CreateInitialized(IDetails? details, ExtensionObjectViewModel owner)
    {
        if (details is null)
        {
            return null;
        }

        var candidate = new DetailsViewModel(details, owner.PageContext);
        candidate.InheritFallbackContext(owner.FallbackContext);
        try
        {
            candidate.InitializeProperties();
            return candidate;
        }
        catch
        {
            candidate.SafeCleanup();
            throw;
        }
    }
}
