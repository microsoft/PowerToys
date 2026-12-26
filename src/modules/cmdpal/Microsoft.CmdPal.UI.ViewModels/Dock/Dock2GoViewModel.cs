// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.ViewModels.Dock;

public sealed partial class Dock2GoViewModel : IDisposable
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(10);

    private readonly TopLevelCommandManager _commands;
    private readonly ISettingsService _settingsService;
    private readonly IContextMenuFactory _contextMenuFactory;
    private readonly TaskScheduler _uiScheduler;
    private readonly Dictionary<PinnedCommandSettings, (CommandProviderWrapper Provider, int Version, Task<CommandResolution?> Load, bool WhileLoading)> _loads = [];
    private readonly Dictionary<DockBandViewModel, bool> _presentedBands = [];
    private readonly Dictionary<DockBandViewModel, CommandResolution> _retiredResolutions = [];
    private ImmutableList<DockBandSettings> _pins = [];
    private Dock2GoEditSession? _editSession;
    private Dictionary<PinnedCommandSettings, (TopLevelViewModel Source, DockBandViewModel Band)> _bands = [];
    private int _availableBandsRefreshQueued;
    private bool _useTrayPins;
    private bool _disposed;

    public ObservableCollection<DockBandViewModel> Bands { get; } = [];

    public bool IsEditing => _editSession is not null;

    public bool IsEditingTrayPins => _editSession?.UseTrayPins == true;

    public ImmutableList<DockBandSettings> DisplayedPins => _editSession?.Pins ?? _pins;

    public int PendingPinCount { get; private set; }

    public Dock2GoViewModel(
        TopLevelCommandManager commands,
        ISettingsService settingsService,
        IContextMenuFactory contextMenuFactory,
        TaskScheduler uiScheduler)
    {
        _commands = commands;
        _settingsService = settingsService;
        _contextMenuFactory = contextMenuFactory;
        _uiScheduler = uiScheduler;
        _commands.DockBands.CollectionChanged += AvailableBands_CollectionChanged;
        _commands.TopLevelCommands.CollectionChanged += AvailableBands_CollectionChanged;
        _commands.ProviderCommandsLoaded += ProviderCommandsLoaded;
        _commands.PropertyChanged += CommandManager_PropertyChanged;
    }

    public void UpdatePins(SettingsModel settings)
    {
        _pins = settings.GetActiveDock2GoPins();
        _useTrayPins = settings.UseTrayPinsForDock2Go;
        RefreshBands();
        foreach (var band in Bands)
        {
            band.RefreshStaleContextMenus();
        }
    }

    public void RetainBand(DockBandViewModel band)
    {
        _presentedBands.Add(band, false);
    }

    public void ReleaseBand(DockBandViewModel band)
    {
        if (_presentedBands.Remove(band, out var retired) && retired)
        {
            ReleaseResolution(band);
            _ = Task.Run(band.SafeCleanup);
        }
    }

    public void MoveBand(DockBandViewModel source, DockBandViewModel target, bool after)
    {
        if (source.Dock2GoPin is { } sourcePin && target.Dock2GoPin is { } targetPin)
        {
            if (_editSession is { } edit)
            {
                if (edit.MoveBand(sourcePin, targetPin, after))
                {
                    RefreshBands();
                }
            }
            else
            {
                _settingsService.UpdateSettings(settings => settings.UseTrayPinsForDock2Go == _useTrayPins
                    ? settings.WithDock2GoBandMoved(sourcePin, targetPin, after)
                    : settings);
            }
        }
    }

    public void BeginEditing()
    {
        if (_editSession is null)
        {
            var settings = _settingsService.Settings;
            _editSession = new(settings.GetActiveDock2GoPins(), settings.UseTrayPinsForDock2Go);
            RefreshBands();
        }
    }

    public void EndEditing(bool save)
    {
        if (_editSession is not { } edit)
        {
            return;
        }

        if (save && !ReferenceEquals(edit.Original, edit.Pins))
        {
            _settingsService.UpdateSettings(settings => settings.WithDock2GoBandEdits(edit.Original, edit.Pins, edit.UseTrayPins));
        }

        _editSession = null;
        UpdatePins(_settingsService.Settings);
    }

    public void SetDraftPin(PinnedCommandSettings band, bool pin)
    {
        if (_editSession?.SetPin(band, pin) == true)
        {
            RefreshBands();
        }
    }

    public void SetDraftLabels(PinnedCommandSettings band, bool? showTitles = null, bool? showSubtitles = null)
    {
        if (_editSession?.SetLabels(band, showTitles, showSubtitles) == true)
        {
            RefreshBands();
        }
    }

    private void ProviderCommandsLoaded(object? sender, CommandProviderWrapper provider)
    {
        if (DisplayedPins.Exists(pin => pin.ProviderId == provider.ProviderId))
        {
            QueueAvailableBandsRefresh();
        }
    }

    private void CommandManager_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TopLevelCommandManager.IsLoading) && !_commands.IsLoading)
        {
            QueueAvailableBandsRefresh();
        }
    }

    private void AvailableBands_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QueueAvailableBandsRefresh();
    }

    private void QueueAvailableBandsRefresh()
    {
        if (Interlocked.Exchange(ref _availableBandsRefreshQueued, 1) != 0)
        {
            return;
        }

        _ = Task.Factory.StartNew(
            () =>
            {
                Interlocked.Exchange(ref _availableBandsRefreshQueued, 0);
                RefreshBands();
            },
            CancellationToken.None,
            TaskCreationOptions.None,
            _uiScheduler);
    }

    private void RefreshBands()
    {
        if (_disposed)
        {
            return;
        }

        Dictionary<PinnedCommandSettings, (TopLevelViewModel Source, DockBandViewModel Band)> next = [];
        List<DockBandViewModel> orderedBands = [];
        List<DockBandViewModel> added = [];
        var unused = _loads.Keys.ToHashSet();
        var useTrayPins = _editSession?.UseTrayPins ?? _useTrayPins;
        PendingPinCount = 0;
        foreach (var settings in DisplayedPins.DistinctBy(SettingsModel.GetBandKey))
        {
            var pin = new PinnedCommandSettings(settings.ProviderId, settings.CommandId);
            if (!_commands.IsProviderEnabled(pin.ProviderId))
            {
                continue;
            }

            // A desktop pin can put a nested command into the band catalog without changing its presentation here.
            var source = _commands.LookupDockBand(pin.ProviderId, pin.CommandId) ?? _commands.LookupCommand(pin.ProviderId, pin.CommandId);
            var nested = source is null || source.IsNestedDockPin;
            if (source is null && _commands.LookupProvider(pin.ProviderId) is { IsActive: true } provider)
            {
                unused.Remove(pin);
                source = LookupNestedCommand(pin, provider, useTrayPins);
            }

            if (source is null)
            {
                continue;
            }

            var showRootOnly = nested ? useTrayPins : !source.IsDockBand;
            if (!_bands.TryGetValue(pin, out var entry) || !ReferenceEquals(entry.Source, source) || entry.Band.ShowRootItemOnly != showRootOnly)
            {
                var item = source.ItemViewModel;
                entry = (source, new DockBandViewModel(item, item.PageContext, settings, _settingsService, _contextMenuFactory, pin, showRootItemOnly: showRootOnly));
                added.Add(entry.Band);
            }

            entry.Band.IsDock2GoEditing = IsEditing;
            entry.Band.ShowTitles = settings.ResolveShowTitles(defaultValue: true);
            entry.Band.ShowSubtitles = settings.ResolveShowSubtitles(defaultValue: true);
            next.Add(pin, entry);
            orderedBands.Add(entry.Band);
        }

        foreach (var pin in unused)
        {
            RetireLoad(pin, _loads[pin].Load);
            _loads.Remove(pin);
        }

        _bands = next;
        ListHelpers.InPlaceUpdateList(Bands, orderedBands, out var removed);
        List<DockBandViewModel> cleanup = [];
        foreach (var band in removed)
        {
            // Cleanup clears the items. Wait for the tile to leave the visual tree.
            if (_presentedBands.ContainsKey(band))
            {
                _presentedBands[band] = true;
            }
            else
            {
                ReleaseResolution(band);
                cleanup.Add(band);
            }
        }

        UpdateBandLifetimes(cleanup, added);
    }

    private TopLevelViewModel? LookupNestedCommand(PinnedCommandSettings pin, CommandProviderWrapper provider, bool useTrayPins)
    {
        var version = provider.CommandsVersion;
        if (_loads.TryGetValue(pin, out var entry))
        {
            // A lookup started during discovery can finish after IsLoading changed.
            var retry = entry.WhileLoading && !_commands.IsLoading && entry.Load.IsCompletedSuccessfully && entry.Load.Result is null;
            if (entry.Provider != provider || entry.Version != version || retry)
            {
                RetireLoad(pin, entry.Load);
                _loads.Remove(pin);
            }
        }

        if (!_loads.TryGetValue(pin, out entry))
        {
            var whileLoading = _commands.IsLoading;
            var load = LoadCommandAsync(pin);
            _loads[pin] = (provider, version, load, whileLoading);
            _ = load.ContinueWith(_ => RefreshBands(), CancellationToken.None, TaskContinuationOptions.None, _uiScheduler);
        }
        else if (entry.Load.IsCompleted)
        {
            return entry.Load.IsCompletedSuccessfully ? entry.Load.Result?.Command : null;
        }

        // Keep the existing tile until this provider has resolved its replacement.
        if (_bands.TryGetValue(pin, out var previous) && _retiredResolutions.ContainsKey(previous.Band) &&
            ReferenceEquals(previous.Source.ProviderContext, provider) && previous.Band.ShowRootItemOnly == useTrayPins)
        {
            return previous.Source;
        }

        PendingPinCount++;
        return null;
    }

    private void RetireLoad(PinnedCommandSettings pin, Task<CommandResolution?> load)
    {
        if (load.IsCompletedSuccessfully && load.Result is { } resolution &&
            _bands.TryGetValue(pin, out var current) && ReferenceEquals(current.Source, resolution.Command))
        {
            _retiredResolutions.Add(current.Band, resolution);
            return;
        }

        // A superseded lookup can finish after the pin is gone.
        _ = load.ContinueWith(
            static task => task.Result?.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    private void ReleaseResolution(DockBandViewModel band)
    {
        if (_retiredResolutions.Remove(band, out var resolution))
        {
            resolution.Dispose();
        }
    }

    private async Task<CommandResolution?> LoadCommandAsync(PinnedCommandSettings pin)
    {
        using var timeout = new CancellationTokenSource(CommandTimeout);
        try
        {
            return await _commands.ResolveCommandAsync(pin.ProviderId, pin.CommandId, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Logger.LogWarning($"Timed out loading Dock 2 Go pin '{pin.ProviderId}/{pin.CommandId}'.");
            return null;
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to load Dock 2 Go pin '{pin.ProviderId}/{pin.CommandId}'.", ex);
            return null;
        }
    }

    private static void UpdateBandLifetimes(
        IReadOnlyList<DockBandViewModel> removed,
        IReadOnlyList<DockBandViewModel> added)
    {
        if (removed.Count == 0 && added.Count == 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            foreach (var band in removed)
            {
                band.SafeCleanup();
            }

            foreach (var band in added)
            {
                band.InitializeDock2GoItems();
            }
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _commands.DockBands.CollectionChanged -= AvailableBands_CollectionChanged;
        _commands.TopLevelCommands.CollectionChanged -= AvailableBands_CollectionChanged;
        _commands.ProviderCommandsLoaded -= ProviderCommandsLoaded;
        _commands.PropertyChanged -= CommandManager_PropertyChanged;
        var bands = Bands.Concat(_presentedBands.Where(entry => entry.Value).Select(entry => entry.Key)).ToArray();
        Bands.Clear();
        _bands.Clear();
        _presentedBands.Clear();
        foreach (var (pin, entry) in _loads)
        {
            RetireLoad(pin, entry.Load);
        }

        foreach (var resolution in _retiredResolutions.Values)
        {
            resolution.Dispose();
        }

        _retiredResolutions.Clear();
        _loads.Clear();
        UpdateBandLifetimes(bands, []);
    }
}
