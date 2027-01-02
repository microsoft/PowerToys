// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.UI.Palettes;

namespace Microsoft.CmdPal.Ext.WindowsPalettes;

internal sealed partial class WupListItemAdapter : ListItem, IDisposable
{
    private readonly object _refreshLock = new();
    private readonly object _commandsLock = new();
    private readonly IPaletteItemSourceExtension _source;
    private readonly string _sourceDisplayName;
    private readonly WupAnalyticsSession? _analytics;
    private readonly string? _commandId;
    private PaletteItemView _item;
    private PaletteQuery? _query;
    private PaletteIconData? _paletteIcon;
    private WupDetailsAdapter? _details;
    private WupCommandShape _commandShape;
    private IContextItem[] _moreCommands = [];
    private CancellationTokenSource? _commandsCancellation;
    private bool _disposed;

    internal WupListItemAdapter(
        PaletteItemView item,
        IPaletteItemSourceExtension source,
        PaletteQuery? query,
        string sourceDisplayName,
        WupAnalyticsSession? analytics,
        string? commandId = null)
    {
        _item = item;
        _source = source;
        _query = query;
        _sourceDisplayName = sourceDisplayName;
        _analytics = analytics;
        _commandId = commandId;
        Identity = (item.ExtensionId, item.Id);
        Refresh(replaceItem: true);
        _item.PropertyChanged += Item_PropertyChanged;
    }

    public void Dispose()
    {
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            lock (_commandsLock)
            {
                _disposed = true;
            }

            ResetCommands(_item, null);
            _item.PropertyChanged -= Item_PropertyChanged;
            _details?.Dispose();
            _details = null;
            (Command as IDisposable)?.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    public override IContextItem[] MoreCommands
    {
        get
        {
            PaletteItemView item;
            PaletteQuery? query;
            CancellationToken cancellationToken;
            lock (_commandsLock)
            {
                if (_disposed || _commandsCancellation is not null)
                {
                    return _moreCommands;
                }

                _commandsCancellation = new();
                cancellationToken = _commandsCancellation.Token;
                item = _item;
                query = _query;
            }

            _ = LoadMoreCommandsAsync(item, query, cancellationToken);
            return Volatile.Read(ref _moreCommands);
        }

        set
        {
            lock (_commandsLock)
            {
                if (ReferenceEquals(_moreCommands, value))
                {
                    return;
                }

                _moreCommands = value;
            }

            OnPropertyChanged();
        }
    }

    internal (string ExtensionId, string ItemId) Identity { get; }

    internal double? Score { get; private set; }

    internal string? DeduplicationKey { get; private set; }

    internal void UpdateResult(PaletteItemView item, PaletteQuery? query)
    {
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            var replaceItem = !Equals(_item, item);
            var replaceQuery = !Equals(_query, query);
            var commandsInvalidated = false;
            if (replaceItem || replaceQuery)
            {
                if (replaceItem)
                {
                    _item.PropertyChanged -= Item_PropertyChanged;
                }

                commandsInvalidated = ResetCommands(item, query);
                if (replaceItem)
                {
                    _item.PropertyChanged += Item_PropertyChanged;
                }
            }

            Refresh(replaceItem, replaceQuery);
            if (commandsInvalidated)
            {
                OnPropertyChanged(nameof(MoreCommands));
            }
        }
    }

    private bool ResetCommands(PaletteItemView item, PaletteQuery? query)
    {
        CancellationTokenSource? cancellation;
        IContextItem[] commands;
        lock (_commandsLock)
        {
            _item = item;
            _query = query;
            cancellation = _commandsCancellation;
            _commandsCancellation = null;
            commands = _moreCommands;
            _moreCommands = [];
        }

        cancellation?.Cancel();
        cancellation?.Dispose();
        DisposeCommands(commands);
        return cancellation is not null || commands.Length > 0;
    }

    private static void DisposeCommands(IContextItem[] commands)
    {
        foreach (var contextItem in commands)
        {
            ((contextItem as CommandContextItem)?.Command as IDisposable)?.Dispose();
        }
    }

    private async Task LoadMoreCommandsAsync(PaletteItemView itemView, PaletteQuery? resultQuery, CancellationToken cancellationToken)
    {
        var query = new PaletteQuery
        {
            Arguments = [],
            Mode = PaletteQueryMode.Commands,
        };

        try
        {
            WupDiagnostics.Write($"Item commands query started for '{Identity.ExtensionId}:{Identity.ItemId}'.");
            PaletteItemView[] items;
            try
            {
                var itemResults = await itemView.ExecuteQueryAsync(query).AsCancellableTask(cancellationToken);
                items = itemResults.Items ?? [];
                WupDiagnostics.Write($"Item commands query returned {items.Length} item(s) for '{Identity.ExtensionId}:{Identity.ItemId}'.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                items = [];
                WupDiagnostics.Write($"Item commands query failed for '{Identity.ExtensionId}:{Identity.ItemId}': 0x{ex.HResult:X8}; using source-scoped fallback.");
            }

            if (items.Length == 0)
            {
                query.Scopes = [itemView];
                WupDiagnostics.Write($"Source-scoped commands fallback started for '{Identity.ExtensionId}:{Identity.ItemId}'.");
                var sourceResults = await _source.ExecuteQueryAsync(query).AsCancellableTask(cancellationToken);
                items = sourceResults.Items ?? [];
                WupDiagnostics.Write($"Source-scoped commands fallback returned {items.Length} item(s) for '{Identity.ExtensionId}:{Identity.ItemId}'.");
            }

            var commands = new IContextItem[items.Length];
            for (var index = 0; index < items.Length; index++)
            {
                var item = items[index];
                commands[index] = new CommandContextItem(
                    WupCommandFactory.Create(item, _source, resultQuery, _sourceDisplayName, _analytics))
                {
                    Title = item.Title ?? string.Empty,
                    Subtitle = WupTextAdapter.CreateSubtitle(item.Subtitle),
                    Icon = WupIconAdapter.Create(item.Icon),
                };
            }

            bool published;
            lock (_commandsLock)
            {
                published = !_disposed && _commandsCancellation?.Token == cancellationToken;
                if (published)
                {
                    _moreCommands = commands;
                }
            }

            if (published)
            {
                OnPropertyChanged(nameof(MoreCommands));
            }
            else
            {
                DisposeCommands(commands);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            WupDiagnostics.Write($"Commands failed for '{Identity.ExtensionId}:{Identity.ItemId}': 0x{ex.HResult:X8}.");
        }
    }

    private void Item_PropertyChanged(PaletteItemView sender, PalettePropertyChangedEventArgs args)
    {
        lock (_refreshLock)
        {
            if (!_disposed && Equals(_item, sender))
            {
                Refresh();
            }
        }
    }

    private void Refresh(bool replaceItem = false, bool replaceQuery = false)
    {
        var title = _item.Title ?? string.Empty;
        Title = title;
        Subtitle = WupTextAdapter.CreateSubtitle(_item.Subtitle);
        var icon = _item.Icon;
        IconInfo? updatedIcon = null;
        if (Icon is null || !WupIconAdapter.AreEquivalent(_paletteIcon, icon))
        {
            updatedIcon = WupIconAdapter.Create(icon);
            Icon = updatedIcon;
        }

        _paletteIcon = icon;
        // The robots thought adding the source as a tag was a good idea, but it is not. Too noisy.
        // Tags = WupTextAdapter.CreateTags(_item.Tags, _sourceDisplayName);
        Tags = WupTextAdapter.CreateStatusTags(_item.Status);
        RefreshRankingProperties();

        var hasContent = _item.IsContentAvailable;
        if (hasContent != (_details is not null) || (replaceItem && hasContent))
        {
            var oldDetails = _details;
            _details = hasContent ? new WupDetailsAdapter(_item) : null;
            Details = _details;
            oldDetails?.Dispose();
        }

        var shape = WupCommandFactory.GetShape(_item);
        if (replaceItem || Command is null || shape != _commandShape ||
            (replaceQuery && shape is WupCommandShape.SystemQuery or WupCommandShape.UnsupportedSystemInvoker))
        {
            var oldCommand = Command;
            _commandShape = shape;
            Command = WupCommandFactory.Create(_item, _source, _query, _sourceDisplayName, _analytics, _commandId);
            (oldCommand as IDisposable)?.Dispose();
        }
        else if (Command is WupInvokerCommand invoker)
        {
            if (replaceQuery)
            {
                invoker.UpdateQuery(_query);
            }

            invoker.Name = title;
            if (updatedIcon is not null)
            {
                invoker.Icon = updatedIcon;
            }
        }
    }

    private void RefreshRankingProperties()
    {
        Score = null;
        DeduplicationKey = null;
        try
        {
            var properties = _item.Properties;
            if (properties is null)
            {
                return;
            }

            if (properties.TryGetValue(KnownPaletteProperties.Score, out var score) && score is double value && double.IsFinite(value))
            {
                Score = value;
            }

            if (properties.TryGetValue(KnownPaletteProperties.KindSpecificId, out var id) && id is string kindSpecificId && kindSpecificId.Length > 0)
            {
                DeduplicationKey = $"{_item.Kinds?.GetPrimaryKind()}\u001F{kindSpecificId}";
            }
        }
        catch (Exception ex)
        {
            WupDiagnostics.Write($"Failed to read properties for '{_item.ExtensionId}:{_item.Id}': 0x{ex.HResult:X8} {ex.Message}");
        }
    }
}
