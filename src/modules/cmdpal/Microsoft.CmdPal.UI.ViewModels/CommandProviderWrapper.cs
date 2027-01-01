// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using ManagedCommon;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed class CommandProviderWrapper : ICommandProviderContext
{
    public bool IsExtension => Extension is not null;

    private readonly bool isValid;

    private readonly ExtensionObject<ICommandProvider> _commandProvider;

    private readonly TaskScheduler _taskScheduler;

    private readonly ICommandProviderCache? _commandProviderCache;

    private readonly Lock _commandLoadLock = new();

    // Serialize accepted writes to the cache and settings without blocking load invalidation
    private readonly Lock _publicationLock = new();

    private long _commandLoadGeneration;
    private long _publishedGeneration;

    public TopLevelViewModel[] TopLevelItems { get; private set; } = [];

    public TopLevelViewModel[] FallbackItems { get; private set; } = [];

    public TopLevelViewModel[] DockBandItems { get; private set; } = [];

    public string DisplayName { get; private set; } = string.Empty;

    public IExtensionWrapper? Extension { get; }

    public CommandPaletteHost ExtensionHost { get; private set; }

    public event TypedEventHandler<CommandProviderWrapper, IItemsChangedEventArgs>? CommandsChanged;

    public string Id { get; private set; } = string.Empty;

    public IconInfoViewModel Icon { get; private set; } = new(null);

    public CommandSettingsViewModel? Settings { get; private set; }

    public bool IsActive { get; private set; }

    public string ProviderId => string.IsNullOrEmpty(Extension?.ExtensionUniqueId) ? Id : Extension.ExtensionUniqueId;

    public bool SupportsPinning { get; private set; }

    public TopLevelItemPageContext TopLevelPageContext { get; }

    public CommandProviderWrapper(ICommandProvider provider, TaskScheduler mainThread)
    {
        // This ctor is only used for in-proc builtin commands. So the Unsafe!
        // calls are pretty dang safe actually.
        _commandProvider = new(provider);
        _taskScheduler = mainThread;
        TopLevelPageContext = new(this, _taskScheduler);

        // Hook the extension back into us
        ExtensionHost = new CommandPaletteHost(provider);
        _commandProvider.Unsafe!.InitializeWithHost(ExtensionHost);

        _commandProvider.Unsafe!.ItemsChanged += CommandProvider_ItemsChanged;

        isValid = true;
        Id = provider.Id;
        DisplayName = provider.DisplayName;
        Icon = new(provider.Icon);
        Icon.InitializeProperties();

        // Note: explicitly not InitializeProperties()ing the settings here. If
        // we do that, then we'd regress GH #38321
        Settings = new(provider.Settings, this, _taskScheduler);

        Logger.LogDebug($"Initialized command provider {ProviderId}");
    }

    public CommandProviderWrapper(IExtensionWrapper extension, TaskScheduler mainThread, ICommandProviderCache commandProviderCache)
    {
        _taskScheduler = mainThread;
        _commandProviderCache = commandProviderCache;
        TopLevelPageContext = new(this, _taskScheduler);

        Extension = extension;
        ExtensionHost = new CommandPaletteHost(extension);
        if (!Extension.IsRunning())
        {
            throw new ArgumentException("You forgot to start the extension. This is a CmdPal error - we need to make sure to call StartExtensionAsync");
        }

        var extensionImpl = extension.GetExtensionObject();
        var providerObject = extensionImpl?.GetProvider(ProviderType.Commands);
        if (providerObject is not ICommandProvider provider)
        {
            throw new ArgumentException("extension didn't actually implement ICommandProvider");
        }

        _commandProvider = new(provider);

        try
        {
            var model = _commandProvider.Unsafe!;

            // Hook the extension back into us
            model.InitializeWithHost(ExtensionHost);
            model.ItemsChanged += CommandProvider_ItemsChanged;

            isValid = true;

            Logger.LogDebug($"Initialized extension command provider {Extension.PackageFamilyName}:{Extension.ExtensionUniqueId}");
        }
        catch (Exception e)
        {
            Logger.LogError("Failed to initialize CommandProvider for extension.");
            Logger.LogError($"Extension was {Extension!.PackageFamilyName}");
            Logger.LogError(e.ToString());
        }

        isValid = true;
    }

    private ProviderSettings GetProviderSettings(SettingsModel settings)
    {
        if (!settings.ProviderSettings.TryGetValue(ProviderId, out var ps))
        {
            ps = new ProviderSettings();
        }

        return ps.WithConnection(this);
    }

    /// <summary>
    /// Loads commands and returns the view models accepted from this invocation.
    /// </summary>
    /// <param name="serviceProvider">The services used to initialize and publish the commands.</param>
    /// <returns>The created view models, or an empty list if a newer load superseded this one.</returns>
    public async Task<IReadOnlyList<TopLevelViewModel>> LoadTopLevelCommands(IServiceProvider serviceProvider)
    {
        var commands = await TryLoadTopLevelCommandsAsync(serviceProvider).ConfigureAwait(false);
        return commands?.CreatedCommands ?? [];
    }

    internal async Task<PreparedCommands?> TryLoadTopLevelCommandsAsync(IServiceProvider serviceProvider)
    {
        var prepared = await PrepareTopLevelCommandsAsync(serviceProvider).ConfigureAwait(false);
        if (TryPublishTopLevelCommands(prepared, serviceProvider))
        {
            return prepared;
        }

        prepared.Cleanup();
        return null;
    }

    // A newer refresh or enable can finish firs, stage metadata with the items until publication
    internal async Task<PreparedCommands> PrepareTopLevelCommandsAsync(IServiceProvider serviceProvider)
    {
        PreparedCommands prepared;
        lock (_commandLoadLock)
        {
            prepared = new PreparedCommands(++_commandLoadGeneration);
        }

        if (!isValid)
        {
            return prepared;
        }

        var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        prepared.IsActive = GetProviderSettings(settingsService.Settings).IsEnabled;
        if (!prepared.IsActive)
        {
            return prepared;
        }

        ICommandItem[]? commands = null;
        IFallbackCommandItem[]? fallbacks = null;
        ICommandItem[] dockBands = []; // do not initialize me to null

        try
        {
            var model = _commandProvider.Unsafe!;

            commands = await Task.Run(() =>
            {
                // CsWinRT records the projected shape when it first sees an object.
                // Load the stubs on the provider worker before retrieving any commands.
                if (model is ICommandProvider2 two)
                {
                    UnsafePreCacheApiAdditions(two);
                }

                return model.TopLevelCommands();
            }).ConfigureAwait(false);

            // On a BG thread here
            fallbacks = model.FallbackCommands();

            if (model is ICommandProvider3 supportsDockBands)
            {
                var bands = supportsDockBands.GetDockBands();
                if (bands is not null)
                {
                    Logger.LogDebug($"Found {bands.Length} bands on {DisplayName} ({ProviderId}) ");
                    dockBands = bands;
                }
            }

            ICommandItem[] pinnedCommands = [];
            ICommandProvider4? four = null;
            if (model is ICommandProvider4 definitelyFour)
            {
                four = definitelyFour; // stash this away so we don't need to QI again

                // Load pinned commands from saved settings
                pinnedCommands = LoadPinnedCommands(four, settingsService.Settings);
            }

            var icon = new IconInfoViewModel(model.Icon);
            icon.InitializeProperties();

            // Keep settings initialization lazy to avoid regressing #38321
            prepared.Metadata = new(model.Id, model.DisplayName, icon, new(model.Settings, this, _taskScheduler), four is not null);

            // We do need to explicitly initialize commands though
            var objects = new TopLevelObjects(commands, fallbacks, pinnedCommands, dockBands);
            InitializeCommands(objects, serviceProvider, four, prepared);
            prepared.IsInitialized = true;

            Logger.LogDebug($"Loaded commands from {prepared.Metadata.DisplayName} ({ProviderId})");
        }
        catch (Exception e)
        {
            Logger.LogError($"Failed to load commands from provider {Extension?.PackageFamilyName ?? ProviderId}", e);
        }

        return prepared;
    }

    internal void InvalidatePendingCommands()
    {
        lock (_commandLoadLock)
        {
            _commandLoadGeneration++;
            _publishedGeneration = 0;
        }
    }

    // A newer load can still be preparing while the manager publishes the last accepted batch.
    internal bool IsPublishedLoad(PreparedCommands prepared)
    {
        lock (_commandLoadLock)
        {
            return prepared.Generation == _publishedGeneration;
        }
    }

    internal bool IsCurrentLoad(PreparedCommands prepared)
    {
        lock (_commandLoadLock)
        {
            return prepared.Generation == _commandLoadGeneration;
        }
    }

    internal bool TryPublishTopLevelCommands(PreparedCommands prepared, IServiceProvider serviceProvider)
    {
        lock (_publicationLock)
        {
            return PublishTopLevelCommands(prepared, serviceProvider);
        }
    }

    private bool PublishTopLevelCommands(PreparedCommands prepared, IServiceProvider serviceProvider)
    {
        var metadata = prepared.Metadata;
        var displayName = metadata?.DisplayName ?? GetCachedDisplayName();
        lock (_commandLoadLock)
        {
            if (prepared.Generation != _commandLoadGeneration)
            {
                return false;
            }

            IsActive = prepared.IsActive;
            DisplayName = displayName;
            if (metadata is not null)
            {
                Id = metadata.Id;
                Icon = metadata.Icon;
                Settings = metadata.Settings;
                SupportsPinning = metadata.SupportsPinning;
            }

            // An enumeration failure can connect the provider without replacing its last command set
            if (prepared.TopLevelItems is not null)
            {
                _publishedGeneration = prepared.Generation;
                TopLevelItems = prepared.TopLevelItems;
            }

            if (prepared.FallbackItems is not null)
            {
                FallbackItems = prepared.FallbackItems;
            }

            if (prepared.DockBandItems is not null)
            {
                DockBandItems = prepared.DockBandItems;
            }
        }

        if (metadata is not null && _commandProviderCache is not null && Extension?.ExtensionUniqueId is { } extensionId)
        {
            try
            {
                _commandProviderCache.Memorize(extensionId, new CommandProviderCacheItem(metadata.DisplayName));
            }
            catch (Exception e)
            {
                Logger.LogError($"Failed to cache the display name for provider '{ProviderId}'.", e);
            }
        }

        if (isValid)
        {
            try
            {
                // A failed load still connects the provider, but its wrapper may retain old fallbacks
                var fallbacks = prepared.IsInitialized ? prepared.FallbackItems : null;
                var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
                settingsService.UpdateSettings(s => s.GetProviderSettings(this, fallbacks ?? []).Model, hotReload: false);
            }
            catch (Exception e)
            {
                Logger.LogError($"Failed to persist settings for provider '{ProviderId}'.", e);
            }
        }

        return true;
    }

    private string GetCachedDisplayName()
    {
        var displayName = _commandProviderCache?.Recall(ProviderId)?.DisplayName ?? DisplayName;
        return string.IsNullOrWhiteSpace(displayName)
            ? Extension?.PackageDisplayName ?? Extension?.PackageFamilyName ?? ProviderId
            : displayName;
    }

    private void InitializeCommands(
        TopLevelObjects objects,
        IServiceProvider serviceProvider,
        ICommandProvider4? four,
        PreparedCommands prepared)
    {
        var settings = serviceProvider.GetRequiredService<ISettingsService>().Settings;
        var contextMenuFactory = serviceProvider.GetService<IContextMenuFactory>()!;
        var providerSettings = GetProviderSettings(settings);
        var ourContext = GetProviderContext();
        var make = (ICommandItem? i, TopLevelType t) =>
        {
            var command = CreateTopLevelViewModel(i, t, serviceProvider, providerSettings, contextMenuFactory, ourContext);
            prepared.CreatedCommands.Add(command);
            return command;
        };

        var topLevelList = new List<TopLevelViewModel>();

        if (objects.Commands is not null)
        {
            topLevelList.AddRange(objects.Commands.Select(c => make(c, TopLevelType.Normal)));
        }

        if (objects.PinnedCommands is not null)
        {
            foreach (var pinnedCommand in objects.PinnedCommands)
            {
                var pinnedItem = make(pinnedCommand, TopLevelType.Normal);
                var alreadyExists = false;
                foreach (var existingItem in topLevelList)
                {
                    if (existingItem.Id == pinnedItem.Id)
                    {
                        alreadyExists = true;
                        break;
                    }
                }

                if (!alreadyExists)
                {
                    topLevelList.Add(pinnedItem);
                }
            }
        }

        prepared.TopLevelItems = topLevelList.ToArray();

        if (objects.Fallbacks is not null)
        {
            prepared.FallbackItems = objects.Fallbacks
                .Select(c => make(c, TopLevelType.Fallback))
                .ToArray();
        }

        List<TopLevelViewModel> bands = new();
        if (objects.DockBands is not null)
        {
            // Start by adding TopLevelViewModels for all the dock bands which
            // are explicitly provided by the provider through the GetDockBands
            // API.
            foreach (var b in objects.DockBands)
            {
                var bandVm = make(b, TopLevelType.DockBand);
                bands.Add(bandVm);
            }
        }

        var dockSettings = settings.DockSettings;
        var allPinnedCommands = dockSettings.AllPinnedCommands;
        var pinnedBandsForThisProvider = allPinnedCommands.Where(c => c.ProviderId == ProviderId);

        // Track which command IDs we've already added to avoid duplicates
        // from settings that were pinned multiple times.
        HashSet<string> seenCommandIds = new(bands.Select(b => b.Id));

        foreach (var (providerId, commandId) in pinnedBandsForThisProvider)
        {
            if (!seenCommandIds.Add(commandId))
            {
                Logger.LogWarning($"Skipping duplicate pinned dock band command {commandId} for provider {providerId}");
                continue;
            }

            Logger.LogDebug($"Looking for pinned dock band command {commandId} for provider {providerId}");

            // First, try to lookup the command as one of this provider's
            // top-level commands. If it's there, then we can skip a lot of
            // work and just clone it as a band.
            if (topLevelList.FirstOrDefault(c => c.Id == commandId) is TopLevelViewModel topLevelCommand)
            {
                Logger.LogDebug($"Found pinned dock band command {commandId} for provider {providerId} as a top-level command");
                var bandModel = topLevelCommand.ToPinnedDockBandItem();
                var bandVm = make(bandModel, TopLevelType.DockBand);
                bands.Add(bandVm);
                continue;
            }

            // If we didn't find it as a top-level command, then we need to
            // try to get it directly from the provider and hope it supports
            // being a dock band. This is the fallback for providers that
            // don't explicitly support dock bands through GetDockBands, but
            // do support pinning commands (ICommandProvider4)
            if (four is not null)
            {
                try
                {
                    var commandItem = four.GetCommandItem(commandId);
                    if (commandItem is not null)
                    {
                        Logger.LogDebug($"Found pinned dock band command {commandId} for provider {providerId} through ICommandProvider4 API");
                        var bandVm = make(commandItem, TopLevelType.DockBand);
                        bands.Add(bandVm);
                    }
                    else
                    {
                        Logger.LogWarning($"Couldn't find pinned dock band command {commandId} for provider {providerId} through ICommandProvider4 API. This command won't be shown as a dock band.");
                    }
                }
                catch (Exception e)
                {
                    Logger.LogError($"Failed to load pinned dock band command {commandId} for provider {providerId}: {e.Message}");
                }
            }
            else
            {
                Logger.LogWarning($"Couldn't find pinned dock band command {commandId} for provider {providerId} as a top-level command, and provider doesn't support ICommandProvider4 API to get it directly. This command won't be shown as a dock band.");
            }
        }

        prepared.DockBandItems = bands.ToArray();
    }

    internal TopLevelViewModel? ResolveCommandItem(string commandId, IServiceProvider serviceProvider)
    {
        if (!isValid || !IsActive || _commandProvider.Unsafe is not ICommandProvider4 provider)
        {
            return null;
        }

        var item = provider.GetCommandItem(commandId);
        if (item is null)
        {
            return null;
        }

        var settings = serviceProvider.GetRequiredService<ISettingsService>().Settings;
        var contextMenuFactory = serviceProvider.GetService<IContextMenuFactory>();
        var resolved = CreateTopLevelViewModel(
            item,
            TopLevelType.Normal,
            serviceProvider,
            GetProviderSettings(settings),
            contextMenuFactory,
            GetProviderContext());

        if (string.Equals(resolved.Id, commandId, StringComparison.Ordinal))
        {
            return resolved;
        }

        Logger.LogWarning($"Provider {ProviderId} returned command {resolved.Id} when resolving {commandId}.");
        resolved.Cleanup();
        return null;
    }

    private TopLevelViewModel CreateTopLevelViewModel(
        ICommandItem? item,
        TopLevelType type,
        IServiceProvider serviceProvider,
        ProviderSettings providerSettings,
        IContextMenuFactory? contextMenuFactory,
        ICommandProviderContext providerContext)
    {
        CommandItemViewModel commandItemViewModel = new(new(item), new(TopLevelPageContext), contextMenuFactory);
        TopLevelViewModel? topLevelViewModel = null;
        try
        {
            topLevelViewModel = type == TopLevelType.Fallback && item is IFallbackCommandItem fallback
                ? new TopLevelFallbackViewModel(commandItemViewModel, ExtensionHost, providerContext, providerSettings, serviceProvider, fallback, contextMenuFactory)
                : new TopLevelViewModel(commandItemViewModel, type, ExtensionHost, providerContext, providerSettings, serviceProvider, contextMenuFactory);
            topLevelViewModel.InitializeProperties();
            return topLevelViewModel;
        }
        catch
        {
            topLevelViewModel?.Cleanup();
            if (topLevelViewModel is null)
            {
                commandItemViewModel.SafeCleanup();
            }

            throw;
        }
    }

    private ICommandItem[] LoadPinnedCommands(ICommandProvider4 model, SettingsModel settings)
    {
        var pinnedItems = new List<ICommandItem>();

        foreach (var pinnedId in settings.GetPinnedCommandIds(ProviderId))
        {
            try
            {
                var commandItem = model.GetCommandItem(pinnedId);
                if (commandItem is not null)
                {
                    pinnedItems.Add(commandItem);
                }
            }
            catch (Exception e)
            {
                Logger.LogError($"Failed to load pinned command {pinnedId}: {e.Message}");
            }
        }

        return pinnedItems.ToArray();
    }

    private void UnsafePreCacheApiAdditions(ICommandProvider2 provider)
    {
        var apiExtensions = provider.GetApiExtensionStubs();
        var supportedInterfaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in apiExtensions)
        {
            // Try every interface against every stub, and do not stop at the first
            // match. One stub can answer to more than one of these interfaces, so a
            // chain of "else" would skip the later casts. Each cast teaches the WinRT
            // type cache about one interface. An interface that no cast asks for stays
            // unknown, and the host then reads it as "not supported" for every object
            // that comes from this extension.
            AddIfSupported(a is IExtendedAttributesProvider, nameof(IExtendedAttributesProvider));
            AddIfSupported(a is IDetails2, nameof(IDetails2));
            AddIfSupported(a is IFallbackCommandItem2, nameof(IFallbackCommandItem2));
            AddIfSupported(a is IFallbackCommandItem3, nameof(IFallbackCommandItem3));
            AddIfSupported(a is IFallbackQueryHandler, nameof(IFallbackQueryHandler));
            AddIfSupported(a is IFallbackCommandResult, nameof(IFallbackCommandResult));
            AddIfSupported(a is ICommandItem[], "ICommandItem[]");
        }

        Logger.LogDebug($"{ProviderId}: Pre-cached {supportedInterfaces.Count} API extension interface(s) from {apiExtensions.Length} stub(s).");

        void AddIfSupported(bool supported, string interfaceName)
        {
            if (supported)
            {
                supportedInterfaces.Add(interfaceName);
            }
        }
    }

    public void PinCommand(string commandId, IServiceProvider serviceProvider)
    {
        var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        if (settingsService.Settings.IsCommandPinned(ProviderId, commandId))
        {
            return;
        }

        settingsService.UpdateSettings(
            s => s.TryPinCommand(ProviderId, commandId),
            hotReload: false);

        // Raise CommandsChanged so the TopLevelCommandManager reloads our commands
        this.CommandsChanged?.Invoke(this, new ItemsChangedEventArgs(-1));
    }

    public void UnpinCommand(string commandId, IServiceProvider serviceProvider)
    {
        var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        if (!settingsService.Settings.IsCommandPinned(ProviderId, commandId))
        {
            return;
        }

        settingsService.UpdateSettings(
            s => s.TryUnpinCommand(ProviderId, commandId),
            hotReload: false);

        // Raise CommandsChanged so the TopLevelCommandManager reloads our commands
        this.CommandsChanged?.Invoke(this, new ItemsChangedEventArgs(-1));
    }

    public void PinDockBand(string commandId, IServiceProvider serviceProvider, bool withReload, Dock.DockPinSide side = Dock.DockPinSide.Start, bool? showTitles = null, bool? showSubtitles = null, string? monitorDeviceId = null)
    {
        Logger.LogDebug($"CommandProviderWrapper.PinDockBand(commandId): provider='{ProviderId}', commandId='{commandId}', withReload={withReload}, side={side}, monitor='{monitorDeviceId ?? "<global>"}'");
        var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        var settings = settingsService.Settings;
        var dockSettings = settings.DockSettings;

        // Prevent duplicate pins — check the target destination's bands.
        // When pinning to a specific monitor, check that monitor's resolved bands
        // (which include forked-from-global bands). Otherwise, check global bands.
        DockMonitorConfig? targetConfig = null;
        if (monitorDeviceId is not null)
        {
            foreach (var cfg in dockSettings.MonitorConfigs)
            {
                if (string.Equals(cfg.MonitorDeviceId, monitorDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    targetConfig = cfg;
                    break;
                }
            }
        }

        var resolvedStart = targetConfig?.ResolveStartBands(dockSettings.StartBands) ?? dockSettings.StartBands;
        var resolvedCenter = targetConfig?.ResolveCenterBands(dockSettings.CenterBands) ?? dockSettings.CenterBands;
        var resolvedEnd = targetConfig?.ResolveEndBands(dockSettings.EndBands) ?? dockSettings.EndBands;

        var alreadyPinned = resolvedStart.Any(b => b.CommandId == commandId && b.ProviderId == this.ProviderId) ||
                            resolvedCenter.Any(b => b.CommandId == commandId && b.ProviderId == this.ProviderId) ||
                            resolvedEnd.Any(b => b.CommandId == commandId && b.ProviderId == this.ProviderId);

        if (alreadyPinned)
        {
            Logger.LogDebug($"Dock band '{commandId}' from provider '{this.ProviderId}' is already pinned; skipping.");
            return;
        }

        var bandSettings = new DockBandSettings
        {
            CommandId = commandId,
            ProviderId = this.ProviderId,
            ShowTitles = showTitles,
            ShowSubtitles = showSubtitles,
        };

        if (monitorDeviceId is not null)
        {
            PinDockBandToMonitor(settingsService, bandSettings, side, monitorDeviceId);
        }
        else
        {
            PinDockBandGlobal(settingsService, bandSettings, side);
        }

        // Raise CommandsChanged so the TopLevelCommandManager reloads our commands
        if (withReload)
        {
            this.CommandsChanged?.Invoke(this, new ItemsChangedEventArgs(-1));
        }
    }

    private static void PinDockBandGlobal(ISettingsService settingsService, DockBandSettings bandSettings, Dock.DockPinSide side)
    {
        settingsService.UpdateSettings(
            s =>
            {
                var dockSettings = s.DockSettings;
                return s with
                {
                    DockSettings = side switch
                    {
                        Dock.DockPinSide.Center => dockSettings with { CenterBands = dockSettings.CenterBands.Add(bandSettings) },
                        Dock.DockPinSide.End => dockSettings with { EndBands = dockSettings.EndBands.Add(bandSettings) },
                        _ => dockSettings with { StartBands = dockSettings.StartBands.Add(bandSettings) },
                    },
                };
            },
            hotReload: false);
    }

    private static void PinDockBandToMonitor(ISettingsService settingsService, DockBandSettings bandSettings, Dock.DockPinSide side, string monitorDeviceId)
    {
        settingsService.UpdateSettings(
            s =>
            {
                var dockSettings = s.DockSettings;
                var configs = dockSettings.MonitorConfigs ?? System.Collections.Immutable.ImmutableList<DockMonitorConfig>.Empty;

                // Find or create the monitor config
                DockMonitorConfig? target = null;
                var targetIndex = -1;
                for (var i = 0; i < configs.Count; i++)
                {
                    if (string.Equals(configs[i].MonitorDeviceId, monitorDeviceId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        target = configs[i];
                        targetIndex = i;
                        break;
                    }
                }

                if (target is null)
                {
                    // Monitor not yet in config; create and fork from global
                    target = new DockMonitorConfig { MonitorDeviceId = monitorDeviceId, Enabled = true };
                    target = target.ForkFromGlobal(dockSettings);
                    configs = configs.Add(target);
                    targetIndex = configs.Count - 1;
                }
                else if (!target.IsCustomized)
                {
                    // Fork from global on first per-monitor customization
                    target = target.ForkFromGlobal(dockSettings);
                }

                // Add band to the appropriate section
                target = side switch
                {
                    Dock.DockPinSide.Center => target with { CenterBands = (target.CenterBands ?? System.Collections.Immutable.ImmutableList<DockBandSettings>.Empty).Add(bandSettings) },
                    Dock.DockPinSide.End => target with { EndBands = (target.EndBands ?? System.Collections.Immutable.ImmutableList<DockBandSettings>.Empty).Add(bandSettings) },
                    _ => target with { StartBands = (target.StartBands ?? System.Collections.Immutable.ImmutableList<DockBandSettings>.Empty).Add(bandSettings) },
                };

                configs = configs.SetItem(targetIndex, target);

                return s with
                {
                    DockSettings = dockSettings with { MonitorConfigs = configs },
                };
            },
            hotReload: false);
    }

    public void UnpinDockBand(string commandId, IServiceProvider serviceProvider, bool withReload)
    {
        var settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        settingsService.UpdateSettings(
            s =>
            {
                var dockSettings = s.DockSettings;
                return s with
                {
                    DockSettings = dockSettings with
                    {
                        StartBands = dockSettings.StartBands.RemoveAll(b => b.CommandId == commandId && b.ProviderId == ProviderId),
                        CenterBands = dockSettings.CenterBands.RemoveAll(b => b.CommandId == commandId && b.ProviderId == ProviderId),
                        EndBands = dockSettings.EndBands.RemoveAll(b => b.CommandId == commandId && b.ProviderId == ProviderId),
                    },
                };
            },
            hotReload: false);

        // Raise CommandsChanged so the TopLevelCommandManager reloads our commands
        if (withReload)
        {
            this.CommandsChanged?.Invoke(this, new ItemsChangedEventArgs(-1));
        }
    }

    public ICommandProviderContext GetProviderContext() => this;

    private void CommandProvider_ItemsChanged(object sender, IItemsChangedEventArgs args)
    {
        // We don't want to handle this ourselves - we want the
        // TopLevelCommandManager to know about this, so they can remove
        // our old commands from their own list.
        //
        // In handling this, a call will be made to `LoadTopLevelCommands` to
        // retrieve the new items.
        this.CommandsChanged?.Invoke(this, args);
    }

    internal void PinDockBand(TopLevelViewModel bandVm)
    {
        Logger.LogDebug($"CommandProviderWrapper.PinDockBand: {ProviderId} - {bandVm.Id}");

        var bands = this.DockBandItems.ToList();
        bands.Add(bandVm);
        this.DockBandItems = bands.ToArray();
        this.CommandsChanged?.Invoke(this, new ItemsChangedEventArgs());
    }

    /// <summary>
    /// Holds a command load's view models until they are published or cleaned up.
    /// </summary>
    internal sealed class PreparedCommands
    {
        /// <summary>
        /// Gets the load generation used to reject superseded results.
        /// </summary>
        public long Generation { get; }

        /// <summary>
        /// Gets or sets a value indicating whether this load found the provider enabled.
        /// </summary>
        public bool IsActive { get; set; }

        /// <summary>
        /// Gets or sets the provider details retrieved by this load.
        /// </summary>
        public ProviderMetadata? Metadata { get; set; }

        /// <summary>
        /// Gets all view models created by this load, including any partially initialized results.
        /// </summary>
        public List<TopLevelViewModel> CreatedCommands { get; } = [];

        /// <summary>
        /// Gets or sets the top-level commands prepared for publication.
        /// </summary>
        public TopLevelViewModel[]? TopLevelItems { get; set; }

        /// <summary>
        /// Gets or sets the fallback commands prepared for publication.
        /// </summary>
        public TopLevelViewModel[]? FallbackItems { get; set; }

        /// <summary>
        /// Gets or sets the dock bands prepared for publication.
        /// </summary>
        public TopLevelViewModel[]? DockBandItems { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether command initialization completed successfully.
        /// </summary>
        public bool IsInitialized { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="PreparedCommands"/> class.
        /// </summary>
        /// <param name="generation">The load generation used to reject superseded results.</param>
        public PreparedCommands(long generation)
        {
            Generation = generation;
        }

        /// <summary>
        /// Releases the extension subscriptions of all view models created by this load.
        /// </summary>
        public void Cleanup()
        {
            foreach (var command in CreatedCommands)
            {
                command.Cleanup();
            }
        }
    }

    private record TopLevelObjects(
        ICommandItem[]? Commands,
        IFallbackCommandItem[]? Fallbacks,
        ICommandItem[]? PinnedCommands,
        ICommandItem[]? DockBands);

    internal sealed record ProviderMetadata(
        string Id,
        string DisplayName,
        IconInfoViewModel Icon,
        CommandSettingsViewModel Settings,
        bool SupportsPinning);
}
