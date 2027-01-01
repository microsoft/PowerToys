// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using Microsoft.CmdPal.UI.ViewModels.Commands;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class ListItemViewModel : CommandItemViewModel
{
    private const int MaxVisibleTags = 3;
    private readonly IDisposable? _fallbackSnapshotLease;
    private long _detailsVersion;
    private long _publishedDetailsVersion;

    private Stretch _layoutImageStretch = Stretch.UniformToFill;

    public new ExtensionObject<IListItem> Model { get; }

    public List<TagViewModel>? Tags { get; set; }

    // Remember - "observable" properties from the model (via PropChanged)
    // cannot be marked [ObservableProperty]
    public bool HasTags => (Tags?.Count ?? 0) > 0;

    public List<TagViewModel>? VisibleTags { get; private set; }

    private TagViewModel? _overflowTag;

    public string TextToSuggest { get; private set; } = string.Empty;

    public string Section { get; private set; } = string.Empty;

    public ListItemType Type { get; private set; }

    public bool IsInteractive => Type == ListItemType.Item;

    public DetailsViewModel? Details { get; private set; }

    [MemberNotNullWhen(true, nameof(Details))]
    public bool HasDetails => Details is not null;

    public string AccessibleName { get; private set; } = string.Empty;

    public bool ShowTitle { get; private set; }

    public bool ShowSubtitle { get; private set; }

    public bool LayoutShowsTitle
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                UpdateProperty(nameof(LayoutShowsTitle));
                UpdateShowsTitle();
            }
        }
    }

    public bool LayoutShowsSubtitle
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                UpdateProperty(nameof(LayoutShowsSubtitle));
                UpdateShowsSubtitle();
            }
        }
    }

    public Stretch LayoutImageStretch
    {
        get => _layoutImageStretch;
        set
        {
            if (_layoutImageStretch != value)
            {
                _layoutImageStretch = value;
                UpdateProperty(nameof(LayoutImageStretch));
            }
        }
    }

    public ListItemViewModel(IListItem model, WeakReference<IPageContext> context, IContextMenuFactory contextMenuFactory)
        : this(model, context, contextMenuFactory, null)
    {
    }

    internal ListItemViewModel(
        IListItem model,
        WeakReference<IPageContext> context,
        IContextMenuFactory contextMenuFactory,
        FallbackQueryContext? fallbackContext)
        : base(
            new(model),
            context,
            contextMenuFactory,
            ResolveFallbackContext(model, fallbackContext))
    {
        Model = new ExtensionObject<IListItem>(model);
        _fallbackSnapshotLease = FallbackContext?.AcquireSnapshotLease();
        (model as FallbackResultListItem)?.ReleaseMaterializationLease();
    }

    private static FallbackQueryContext? ResolveFallbackContext(
        IListItem model,
        FallbackQueryContext? fallbackContext)
    {
        return model is FallbackResultListItem fallbackResult
            ? fallbackResult.QueryContext
            : fallbackContext?.WithInvocationContext(model);
    }

    public override void InitializeProperties()
    {
        if (IsInitialized || IsCleanedUp)
        {
            return;
        }

        // This sets IsInitialized = true
        base.InitializeProperties();

        var li = Model.Unsafe;
        if (li is null || IsCleanedUp)
        {
            return; // throw?
        }

        UpdateTags(li.Tags);
        Section = li.Section ?? string.Empty;
        Type = EvaluateType();
        UpdateProperty(nameof(Section), nameof(Type), nameof(IsInteractive));

        UpdateAccessibleName();
    }

    private ListItemType EvaluateType()
    {
        return Command.IsSet
            ? ListItemType.Item
            : string.IsNullOrEmpty(Section) ? ListItemType.Separator : ListItemType.SectionHeader;
    }

    public override void SlowInitializeProperties()
    {
        base.SlowInitializeProperties();
        var model = Model.Unsafe;
        if (model is null || IsCleanedUp)
        {
            return;
        }

        RefreshDetails(model);
        if (IsCleanedUp)
        {
            return;
        }

        TextToSuggest = model.TextToSuggest;
        UpdateProperty(nameof(TextToSuggest));
    }

    protected override void FetchProperty(string propertyName)
    {
        // The base method would notify listeners before we accept the new details.
        if (propertyName != nameof(Details))
        {
            base.FetchProperty(propertyName);
        }

        var model = this.Model.Unsafe;
        if (model is null || IsCleanedUp)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(model.Tags):
                UpdateTags(model.Tags);
                break;
            case nameof(model.TextToSuggest):
                TextToSuggest = model.TextToSuggest ?? string.Empty;
                UpdateProperty(nameof(TextToSuggest));
                break;
            case nameof(model.Section):
                Section = model.Section ?? string.Empty;
                Type = EvaluateType();
                UpdateProperty(nameof(Section), nameof(Type), nameof(IsInteractive));
                break;
            case nameof(model.Command):
                Type = EvaluateType();
                UpdateProperty(nameof(Type), nameof(IsInteractive));
                break;
            case nameof(Details):
                RefreshDetails(model);
                break;
            case nameof(model.MoreCommands):
                AddShowDetailsCommand();
                break;
            case nameof(model.Title):
                UpdateProperty(nameof(Title));
                UpdateShowsTitle();
                UpdateAccessibleName();
                break;
            case nameof(model.Subtitle):
                UpdateProperty(nameof(Subtitle));
                UpdateShowsSubtitle();
                UpdateAccessibleName();
                break;
            default:
                UpdateProperty(propertyName);
                break;
        }
    }

    // TODO: Do we want filters to match descriptions and other properties? Tags, etc... Yes?
    // TODO: Do we want to save off the score here so we can sort by it in our ListViewModel?
    public override string ToString() => $"{Name} ListItemViewModel";

    public override bool Equals(object? obj) => obj is ListItemViewModel vm && vm.Model.Equals(this.Model);

    public override int GetHashCode() => Model.GetHashCode();

    private void RefreshDetails(IListItem model)
    {
        var version = Interlocked.Increment(ref _detailsVersion);
        var details = model.Details;
        if (IsCleanedUp)
        {
            return;
        }

        var replacement = DetailsViewModel.CreateInitialized(details, this);
        var toRelease = replacement;
        CommandContextItemViewModel? oldCommand = null;
        bool menuChanged;
        try
        {
            lock (ContextItemsLock)
            {
                if (IsCleanedUp || version < _publishedDetailsVersion)
                {
                    return;
                }

                _publishedDetailsVersion = version;
                toRelease = Details;
                Details = replacement;

                // The host command holds the previous details even after the extension clears them.
                if (toRelease is not null)
                {
                    oldCommand = UnsafeContextItems.OfType<CommandContextItemViewModel>()
                        .FirstOrDefault(item => item.Command.Model.Unsafe is ShowDetailsCommand);
                    if (oldCommand is not null)
                    {
                        UnsafeContextItems.Remove(oldCommand);
                    }
                }

                menuChanged = TryAddShowDetailsCommandUnsafe() || oldCommand is not null;
                if (menuChanged)
                {
                    RefreshContextMenuSnapshotUnsafe(contextItemsChanged: true);
                }
            }

            if (replacement is not null || toRelease is not null)
            {
                UpdateProperty(nameof(Details), nameof(HasDetails));
            }

            if (menuChanged)
            {
                NotifyContextMenuChanged();
            }
        }
        finally
        {
            oldCommand?.SafeCleanup();
            toRelease?.SafeCleanup();
        }
    }

    private void AddShowDetailsCommand()
    {
        lock (ContextItemsLock)
        {
            if (!TryAddShowDetailsCommandUnsafe())
            {
                return;
            }

            RefreshContextMenuSnapshotUnsafe(contextItemsChanged: true);
        }

        NotifyContextMenuChanged();
    }

    private bool TryAddShowDetailsCommandUnsafe()
    {
        if (IsCleanedUp || !HasDetails ||
            !PageContext.TryGetTarget(out var pageContext) ||
            pageContext is not ListViewModel listViewModel ||
            listViewModel.ShowDetails ||
            UnsafeContextItems.OfType<CommandContextItemViewModel>().Any(item => item.Command.Id == ShowDetailsCommand.ShowDetailsCommandId))
        {
            return false;
        }

        var command = new ShowDetailsCommand(Details, listViewModel.SetDetails);
        var contextItem = new CommandContextItem(command) { Icon = command.Icon };
        var viewModel = new CommandContextItemViewModel(contextItem, PageContext);
        viewModel.SlowInitializeProperties();
        UnsafeContextItems.Add(viewModel);
        return true;
    }

    private void UpdateTags(ITag[]? newTagsFromModel)
    {
        var newTags = newTagsFromModel?.Select(t =>
        {
            var vm = new TagViewModel(t, PageContext);
            vm.InitializeProperties();
            return vm;
        })
            .ToList() ?? [];

        DoOnUiThread(
            () =>
            {
                // Tags being an ObservableCollection instead of a List lead to
                // many COM exception issues.
                Tags = [.. newTags];
                UpdateVisibleTags();

                // We're already in UI thread, so just raise the events
                OnPropertyChanged(nameof(Tags));
                OnPropertyChanged(nameof(HasTags));
                OnPropertyChanged(nameof(VisibleTags));
            });
    }

    private void UpdateVisibleTags()
    {
        var allTags = Tags;
        if (allTags is null || allTags.Count == 0)
        {
            VisibleTags = null;
        }
        else if (allTags.Count <= MaxVisibleTags)
        {
            VisibleTags = [.. allTags];
        }
        else
        {
            _overflowTag?.SafeCleanup();
            var visible = allTags.Take(MaxVisibleTags).ToList();
            var overflowCount = allTags.Count - MaxVisibleTags;
            var hiddenTagNames = allTags.Skip(MaxVisibleTags).Select(t => t.Text);
            var overflowTag = new TagViewModel(
                new Tag($"+{overflowCount}")
                {
                    ToolTip = string.Join("\n", hiddenTagNames),
                },
                PageContext);
            overflowTag.InitializeProperties();
            _overflowTag = overflowTag;
            visible.Add(overflowTag);
            VisibleTags = visible;
        }
    }

    private void UpdateShowsTitle()
    {
        var oldShowTitle = ShowTitle;
        ShowTitle = LayoutShowsTitle;
        if (oldShowTitle != ShowTitle)
        {
            UpdateProperty(nameof(ShowTitle));
        }
    }

    private void UpdateShowsSubtitle()
    {
        var oldShowSubtitle = ShowSubtitle;
        ShowSubtitle = LayoutShowsSubtitle && !string.IsNullOrWhiteSpace(Subtitle);
        if (oldShowSubtitle != ShowSubtitle)
        {
            UpdateProperty(nameof(ShowSubtitle));
        }
    }

    protected override void UnsafeCleanup()
    {
        CleanupInitializationState();

        try
        {
            base.UnsafeCleanup();
        }
        finally
        {
            // A failed row unsubscribe must not strand its children or snapshot.
            Tags?.ForEach(t => t.SafeCleanup());
            _overflowTag?.SafeCleanup();
            Details?.SafeCleanup();
            _fallbackSnapshotLease?.Dispose();
        }
    }

    protected void UpdateAccessibleName()
    {
        AccessibleName = Title + ", " + Subtitle;
        UpdateProperty(nameof(AccessibleName));
    }
}
