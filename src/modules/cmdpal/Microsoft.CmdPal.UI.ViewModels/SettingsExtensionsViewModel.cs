// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.ViewModels;

/// <summary>
/// Tracks installed providers and filters them for the Extensions page.
/// </summary>
public sealed partial class SettingsExtensionsViewModel : ObservableObject, IDisposable
{
    private static readonly CompositeFormat LabelNumberExtensionFound
        = CompositeFormat.Parse(Properties.Resources.builtin_settings_extension_n_extensions_found!);

    private static readonly CompositeFormat LabelNumberExtensionInstalled
        = CompositeFormat.Parse(Properties.Resources.builtin_settings_extension_n_extensions_installed!);

    private readonly TopLevelCommandManager _commandManager;
    private readonly ISettingsService _settingsService;
    private readonly TaskScheduler _uiScheduler;
    private OrderedDictionary<CommandProviderWrapper, ProviderSettingsViewModel> _providers = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;

    public ObservableCollection<ProviderSettingsViewModel> FilteredProviders { get; } = [];

    public string SearchText
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ApplyFilter();
            }
        }
    } = string.Empty;

    public bool HasResults => FilteredProviders.Count > 0;

    public bool ShowNoResultsPanel => !HasResults;

    public string ItemCounterText
    {
        get
        {
            var hasQuery = !string.IsNullOrWhiteSpace(SearchText);
            var count = hasQuery ? FilteredProviders.Count : _providers.Count;
            var format = hasQuery ? LabelNumberExtensionFound : LabelNumberExtensionInstalled;
            return string.Format(CultureInfo.CurrentCulture, format, count);
        }
    }

    public bool ShowManualReloadOverlay
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public IRelayCommand ReloadExtensionsCommand { get; }

    public SettingsExtensionsViewModel(TopLevelCommandManager commandManager, ISettingsService settingsService, TaskScheduler uiScheduler)
    {
        _commandManager = commandManager;
        _settingsService = settingsService;
        _uiScheduler = uiScheduler;
        ReloadExtensionsCommand = new RelayCommand(ReloadExtensions);

        _commandManager.PropertyChanged += CommandManager_PropertyChanged;
        RefreshCommandProviders();

        WeakReferenceMessenger.Default.Register<ReloadFinishedMessage>(this, (_, _) =>
        {
            if (!_disposed)
            {
                QueueUpdate(() => ShowManualReloadOverlay = false);
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _commandManager.PropertyChanged -= CommandManager_PropertyChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        foreach (var item in _providers.Values)
        {
            item.Dispose();
        }

        _providers.Clear();
        GC.SuppressFinalize(this);
    }

    private void CommandManager_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        // A full reload publishes several batches. Wait for IsLoading to clear before showing them.
        if (!_commandManager.IsLoading && e.PropertyName is nameof(TopLevelCommandManager.CommandProviders) or nameof(TopLevelCommandManager.IsLoading))
        {
            QueueUpdate(() =>
            {
                // Another reload can start while this update waits for the UI thread.
                if (!_commandManager.IsLoading)
                {
                    RefreshCommandProviders();
                }
            });
        }
    }

    private void QueueUpdate(Action update)
    {
        if (_disposed)
        {
            return;
        }

        _ = Task.Factory.StartNew(
            () =>
            {
                if (!_disposed)
                {
                    update();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.None,
            _uiScheduler);
    }

    private void RefreshCommandProviders()
    {
        if (_disposed)
        {
            return;
        }

        // Distinct providers can share a settings ID. Each wrapper owns its own row.
        var updated = new OrderedDictionary<CommandProviderWrapper, ProviderSettingsViewModel>(ReferenceEqualityComparer.Instance);
        var settings = _settingsService.Settings;
        foreach (var provider in _commandManager.CommandProviders)
        {
            if (string.IsNullOrWhiteSpace(provider.ProviderId) || updated.ContainsKey(provider))
            {
                continue;
            }

            if (!_providers.TryGetValue(provider, out var item) || !item.HasCurrentProviderMetadata())
            {
                var (_, providerSettings) = settings.GetProviderSettings(provider);
                item = new ProviderSettingsViewModel(provider, providerSettings, _settingsService);
            }
            else
            {
                item.RefreshCommandCounts();
            }

            updated.Add(provider, item);
        }

        foreach (var (provider, item) in _providers)
        {
            if (!updated.TryGetValue(provider, out var current) || !ReferenceEquals(current, item))
            {
                item.Dispose();
            }
        }

        _providers = updated;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_disposed)
        {
            return;
        }

        var query = SearchText;
        var filtered = ListHelpers.FilterList(_providers.Values, query, Matches);
        ListHelpers.InPlaceUpdateList(FilteredProviders, filtered);
        OnPropertyChanged(nameof(ItemCounterText));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowNoResultsPanel));
    }

    private static bool Matches(ProviderSettingsViewModel item, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ExtensionName.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void ReloadExtensions()
    {
        ShowManualReloadOverlay = true;
        WeakReferenceMessenger.Default.Send<ReloadExtensionsMessage>();
    }
}
