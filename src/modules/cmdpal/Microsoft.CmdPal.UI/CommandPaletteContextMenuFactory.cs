// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.CmdPal.Ext.Apps;
using Microsoft.CmdPal.Ext.Apps.Programs;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Commands;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI;

internal sealed partial class CommandPaletteContextMenuFactory : IContextMenuFactory
{
    private readonly ISettingsService _settingsService;
    private readonly TopLevelCommandManager _topLevelCommandManager;
    private readonly ICmdPalProtocolActivation _protocolActivation;
    private readonly IAppStateService _appStateService;
    private readonly IMonitorService? _monitorService;
    private SettingsModel _lastSettings;
    private int _version;

    public int Version => Volatile.Read(ref _version);

    public CommandPaletteContextMenuFactory(
        ISettingsService settingsService,
        TopLevelCommandManager topLevelCommandManager,
        ICmdPalProtocolActivation protocolActivation,
        IAppStateService appStateService,
        IMonitorService? monitorService = null)
    {
        _settingsService = settingsService;
        _topLevelCommandManager = topLevelCommandManager;
        _protocolActivation = protocolActivation;
        _appStateService = appStateService;
        _monitorService = monitorService;
        _lastSettings = settingsService.Settings;
        settingsService.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(ISettingsService sender, SettingsModel settings)
    {
        var previous = Interlocked.Exchange(ref _lastSettings, settings);
        if (previous.EnableDock2Go != settings.EnableDock2Go ||
            previous.UseTrayPinsForDock2Go != settings.UseTrayPinsForDock2Go ||
            previous.Dock2GoPins != settings.Dock2GoPins ||
            settings.HasTrayMenuChanges(previous))
        {
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>
    /// Constructs the view models for the MoreCommands of a
    /// CommandItemViewModel. In our case, we can use our settings to add a
    /// contextually-relevant pin/unpin command to this item.
    ///
    /// This is called on all CommandItemViewModels. There are however some
    /// weird edge cases we need to handle, concerning
    /// </summary>
    public List<IContextItemViewModel> UnsafeBuildAndInitMoreCommands(
        IContextItem[] items,
        CommandItemViewModel commandItem)
    {
        var results = DefaultContextMenuFactory.Instance.UnsafeBuildAndInitMoreCommands(items, commandItem);

        var dock2GoPin = (commandItem as DockItemViewModel)?.Dock2GoPin;
        if (dock2GoPin is { } bandPin)
        {
            List<IContextItem> bandCommands = [new Separator(), new CommandContextItem(new EditDock2GoCommand(bandPin))];
            if (items?.Any(item => item is PinToContextItem { Command: PinToCommand command } && command.UnpinsFromDock2Go(bandPin)) != true)
            {
                // Use the band's saved identity because the item can be a child command.
                bandCommands.Add(new CommandContextItem(CreateDock2GoPinCommand(bandPin, shouldPin: false, _settingsService.Settings.UseTrayPinsForDock2Go)));
            }

            results.AddRange(DefaultContextMenuFactory.Instance.UnsafeBuildAndInitMoreCommands([.. bandCommands], commandItem));
        }

        IPageContext? page = null;
        var succeeded = commandItem.PageContext.TryGetTarget(out page);
        if (!succeeded || page is null)
        {
            return results;
        }

        // If this item is already on the tray menu, then we want to add a
        // context menu entry to _unpin_ it specifically from the tray menu.
        if (page is TrayPaletteItemPageContext trayContext)
        {
            // Use the saved identity, including generated top-level IDs and packaged-app aliases.
            var pin = trayContext.Pin;
            List<IContextItem> trayCommands = [
                new Separator(),
                new PinToContextItem(
                    new PinToCommand(pin.CommandId, pin.ProviderId, false, PinLocation.Tray, _settingsService, _topLevelCommandManager),
                    commandItem),
            ];
            results.AddRange(DefaultContextMenuFactory.Instance.UnsafeBuildAndInitMoreCommands(trayCommands.ToArray(), commandItem));

            // we don't need any other commands if we're already on the tray menu
            return results;
        }

        var isTopLevelItem = page is TopLevelItemPageContext;
        if (isTopLevelItem)
        {
            // Bail early. We'll handle it below.
            return results;
        }

        List<IContextItem> moreCommands = [];
        var itemId = commandItem.Command.Id;
        var providerContext = page.ProviderContext;
        var model = commandItem.Model.Unsafe;
        var sourceModel = model is RecentCommandListItem recentItem ? recentItem.Source.Safe : model;

        // AppListItems can be surfaced on the main page even though they still
        // belong to the All Apps provider.
        // MainListPage only returns our in-proc wrappers/items.
        if (providerContext.ProviderId != AllAppsCommandProvider.WellKnownId &&
            page is ListViewModel { IsMainPage: true } &&
            sourceModel is AppListItem)
        {
            providerContext = _topLevelCommandManager.LookupProvider(AllAppsCommandProvider.WellKnownId)?.GetProviderContext() ?? providerContext;
        }

        var supportsPinning = providerContext.SupportsPinning;

        // TopLevelViewModel.BuildContextMenu() already includes the correct pin commands using the
        // item's own provider context. Adding them again here would produce duplicate entries,
        // including when a recent-section marker wraps the TopLevelViewModel.
        var pinCommandsAlreadyAdded = sourceModel is TopLevelViewModel;

        if (!pinCommandsAlreadyAdded &&
            supportsPinning &&
            !string.IsNullOrEmpty(itemId))
        {
            // Add pin/unpin commands for pinning items to the top-level or to
            // the dock.
            var providerId = providerContext.ProviderId;
            if (_topLevelCommandManager.LookupProvider(providerId) is CommandProviderWrapper)
            {
                var alreadyPinnedToTopLevel = _settingsService.Settings.IsCommandPinned(providerId, itemId);

                // Don't add pin/unpin commands for items displayed as
                // TopLevelViewModels that aren't already pinned.
                //
                // We can't look up if this command item is in the top level
                // items in the manager, because we are being called _before_ we
                // get added to the manager's list of commands.
                if (!isTopLevelItem || alreadyPinnedToTopLevel)
                {
                    var pinToTopLevelCommand = new PinToCommand(
                        commandId: itemId,
                        providerId: providerId,
                        pin: !alreadyPinnedToTopLevel,
                        PinLocation.TopLevel,
                        _settingsService,
                        _topLevelCommandManager);

                    var contextItem = new PinToContextItem(pinToTopLevelCommand, commandItem);
                    moreCommands.Add(contextItem);
                }

                TryAddPinToDockCommand(itemId, providerId, moreCommands, commandItem);
                if (dock2GoPin is null)
                {
                    TryAddPinToDock2GoCommand(itemId, providerId, moreCommands, commandItem);
                }

                AddPinToTrayCommand(itemId, providerId, moreCommands, commandItem);
            }
        }

        if (model is RecentCommandListItem recentCommandItem)
        {
            if (moreCommands.Count > 0)
            {
                moreCommands.Add(new Separator());
            }

            moreCommands.Add(new CommandContextItem(new RemoveFromRecentCommand(recentCommandItem.CommandId, _appStateService))
            {
                IsCritical = true,
            });
        }

        if (moreCommands.Count > 0)
        {
            GroupPinCommands(moreCommands);
            moreCommands.Insert(0, new Separator());
            var moreResults = DefaultContextMenuFactory.Instance.UnsafeBuildAndInitMoreCommands(moreCommands.ToArray(), commandItem);
            results.AddRange(moreResults);
        }

        return results;
    }

    /// <summary>
    /// Called to create the context menu on TopLevelViewModels.
    ///
    /// These are handled differently from everyone else. With
    /// TopLevelViewModels, the ID isn't on the Command, it is on the
    /// TopLevelViewModel itself. Basically, we can't figure out how to add
    /// pin/unpin commands directly attached to the ICommandItems that we get
    /// from the API.
    ///
    /// Instead, this method is used to extend the set of IContextItems that are
    /// added to the TopLevelViewModel itself. This lets us pin/unpin the
    /// generated ID of the TopLevelViewModel, even if the command didn't have
    /// one.
    /// </summary>
    public void AddMoreCommandsToTopLevel(
        TopLevelViewModel topLevelItem,
        ICommandProviderContext providerContext,
        List<IContextItem?> contextItems)
    {
        var itemId = topLevelItem.Id;
        List<IContextItem> moreCommands = [];
        var commandItem = topLevelItem.ItemViewModel;

        // Add pin/unpin commands for pinning items to the top-level or to
        // the dock.
        var providerId = providerContext.ProviderId;
        if (_settingsService.Settings.EnableExternalCommandLinks)
        {
            TryAddCommandLink(topLevelItem, itemId, providerId, moreCommands);
        }

        if (_topLevelCommandManager.LookupProvider(providerId) is CommandProviderWrapper)
        {
            TryAddMovePinnedCommands(itemId, providerId, commandItem, moreCommands);
            TryAddUnpinFromHomeCommand(itemId, providerId, commandItem, moreCommands);
            TryAddPinToHomeCommand(itemId, providerId, commandItem, moreCommands);

            TryAddPinToDockCommand(itemId, providerId, moreCommands, commandItem);
            TryAddPinToDock2GoCommand(itemId, providerId, moreCommands, commandItem);
            AddPinToTrayCommand(itemId, providerId, moreCommands, commandItem);
        }

        if (moreCommands.Count > 0)
        {
            GroupPinCommands(moreCommands);
            moreCommands.Insert(0, new Separator());

            // var moreResults = DefaultContextMenuFactory.Instance.UnsafeBuildAndInitMoreCommands(moreCommands.ToArray(), commandItem);
            contextItems.AddRange(moreCommands);
        }
    }

    private void TryAddCommandLink(
        TopLevelViewModel topLevelItem,
        string itemId,
        string providerId,
        List<IContextItem> moreCommands)
    {
        if (topLevelItem.IsFallback ||
            topLevelItem.IsDockBand ||
            string.IsNullOrWhiteSpace(itemId) ||
            string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        Uri uri;
        try
        {
            uri = _protocolActivation.CreateUri(new CmdPalProtocolRoute.ExecuteCommand(providerId, itemId));
        }
        catch (ArgumentException)
        {
            return;
        }

        var copyCommand = new CopyTextCommand(uri.AbsoluteUri)
        {
            Name = RS_.GetString("CommandLink_CopyCommand_Name"),
            Icon = new IconInfo("\uE71B"),
            Result = CommandResult.ShowToast(RS_.GetString("CommandLink_Toast_Copied")),
        };

        moreCommands.Add(new CommandContextItem(copyCommand));
    }

    private void TryAddPinToHomeCommand(
        string itemId,
        string providerId,
        CommandItemViewModel commandItem,
        List<IContextItem> moreCommands)
    {
        if (_settingsService.Settings.IsCommandPinned(providerId, itemId))
        {
            return;
        }

        var pinToTopLevelCommand = new PinToCommand(
            commandId: itemId,
            providerId: providerId,
            pin: true,
            PinLocation.TopLevel,
            _settingsService,
            _topLevelCommandManager);

        var contextItem = new PinToContextItem(pinToTopLevelCommand, commandItem);
        moreCommands.Add(contextItem);
    }

    private void TryAddUnpinFromHomeCommand(
        string itemId,
        string providerId,
        CommandItemViewModel commandItem,
        List<IContextItem> moreCommands)
    {
        var isPinnedSubCommand = _settingsService.Settings.IsCommandPinned(providerId, itemId);
        if (isPinnedSubCommand)
        {
            var pinToTopLevelCommand = new PinToCommand(
                commandId: itemId,
                providerId: providerId,
                pin: !isPinnedSubCommand,
                PinLocation.TopLevel,
                _settingsService,
                _topLevelCommandManager);

            var contextItem = new PinToContextItem(pinToTopLevelCommand, commandItem);
            moreCommands.Add(contextItem);
        }
    }

    private void TryAddMovePinnedCommands(
        string itemId,
        string providerId,
        CommandItemViewModel commandItem,
        List<IContextItem> moreCommands)
    {
        if (!_settingsService.Settings.IsCommandPinned(providerId, itemId))
        {
            return;
        }

        var moveToTopCommand = new MovePinnedCommand(providerId, itemId, MovePinnedDirection.ToTop, _settingsService, _topLevelCommandManager);
        moreCommands.Add(new MovePinnedContextItem(moveToTopCommand, commandItem));

        var moveUpCommand = new MovePinnedCommand(providerId, itemId, MovePinnedDirection.Up, _settingsService, _topLevelCommandManager);
        moreCommands.Add(new MovePinnedContextItem(moveUpCommand, commandItem));

        var moveDownCommand = new MovePinnedCommand(providerId, itemId, MovePinnedDirection.Down, _settingsService, _topLevelCommandManager);
        moreCommands.Add(new MovePinnedContextItem(moveDownCommand, commandItem));
    }

    private void TryAddPinToDockCommand(
        string itemId,
        string providerId,
        List<IContextItem> moreCommands,
        CommandItemViewModel commandItem)
    {
        var settings = _settingsService.Settings;
        if (!settings.EnableDock)
        {
            return;
        }

        var dockCommandId = commandItem.DockCommandId ?? itemId;
        var dockSettings = settings.DockSettings;
        var alreadyPinned = dockSettings.StartBands
            .Concat(dockSettings.CenterBands)
            .Concat(dockSettings.EndBands)
            .Any(band => MatchesBand(band, dockCommandId, providerId));
        var pinToTopLevelCommand = new PinToCommand(
            commandId: dockCommandId,
            providerId: providerId,
            pin: !alreadyPinned,
            PinLocation.Dock,
            _settingsService,
            _topLevelCommandManager,
            commandItemViewModel: commandItem,
            monitorService: _monitorService);

        var contextItem = new PinToContextItem(pinToTopLevelCommand, commandItem);
        moreCommands.Add(contextItem);
    }

    internal static bool MatchesBand(DockBandSettings bandSettings, string commandId, string providerId)
    {
        return bandSettings.CommandId == commandId &&
               bandSettings.ProviderId == providerId;
    }

    private void TryAddPinToDock2GoCommand(string itemId, string providerId, List<IContextItem> items, CommandItemViewModel commandItem)
    {
        var settings = _settingsService.Settings;
        if (!settings.EnableDock2Go)
        {
            return;
        }

        var pin = new PinnedCommandSettings(providerId, commandItem.DockCommandId ?? itemId);
        if (settings.UseTrayPinsForDock2Go &&
            settings.TrayIconClickAction == TrayIconClickAction.OpenQuickActions &&
            pin.CommandId == itemId)
        {
            return;
        }

        var isPinned = settings.IsDock2GoPinned(pin);
        items.Add(new PinToContextItem(CreateDock2GoPinCommand(pin, shouldPin: !isPinned, settings.UseTrayPinsForDock2Go), commandItem));
    }

    private PinToCommand CreateDock2GoPinCommand(PinnedCommandSettings pin, bool shouldPin, bool useTrayPins)
    {
        return new(pin.CommandId, pin.ProviderId, shouldPin, PinLocation.Dock2Go, _settingsService, _topLevelCommandManager, useTrayPins: useTrayPins);
    }

    private void AddPinToTrayCommand(string itemId, string providerId, List<IContextItem> items, CommandItemViewModel commandItem)
    {
        // Don't show the pin to tray icon if the tray menu isn't available.
        var settings = _settingsService.Settings;
        if (settings.TrayIconClickAction == TrayIconClickAction.OpenCommandPalette)
        {
            return;
        }

        var pin = new PinnedCommandSettings(providerId, itemId);
        if (settings.UseTrayPinsForDock2Go && commandItem is DockItemViewModel dockItem && dockItem.Dock2GoPin == pin)
        {
            return;
        }

        var pinned = settings.TrayPalette.Commands.Contains(pin);
        items.Add(new PinToContextItem(
            new PinToCommand(itemId, providerId, !pinned, PinLocation.Tray, _settingsService, _topLevelCommandManager),
            commandItem));
    }

    /// <summary>
    /// Groups pin commands into a single menu item, with all "Pin to..."
    /// commands grouped together underneath it. Unpin commands are left in the
    /// main menu.
    /// </summary>
    private static void GroupPinCommands(List<IContextItem> items)
    {
        var pins = items.OfType<PinToContextItem>().Where(item => item.IsPin).ToArray();
        if (pins.Length == 0)
        {
            return;
        }

        items.RemoveAll(item => item is PinToContextItem { IsPin: true });
        items.Add(new CommandContextItem(new NoOpCommand())
        {
            Title = RS_.GetString("PinTo_Menu"),
            Icon = Icons.PinIcon,
            MoreCommands = pins,
        });
    }

    internal enum PinLocation
    {
        TopLevel,
        Dock,
        Dock2Go,
        Tray,
    }

    private sealed partial class PinToContextItem : CommandContextItem
    {
        private readonly PinToCommand _command;
        private readonly CommandItemViewModel _commandItem;

        public bool IsPin => _command.IsPin;

        public PinToContextItem(PinToCommand command, CommandItemViewModel commandItem)
            : base(command)
        {
            _command = command;
            _commandItem = commandItem;
            command.PinStateChanged += this.OnPinStateChanged;
        }

        private void OnPinStateChanged(object? sender, EventArgs e)
        {
            _commandItem.RefreshContextMenu();
        }

        ~PinToContextItem()
        {
            _command.PinStateChanged -= this.OnPinStateChanged;
        }
    }

    private sealed partial class MovePinnedContextItem : CommandContextItem
    {
        private readonly MovePinnedCommand _command;
        private readonly CommandItemViewModel _commandItem;

        public MovePinnedContextItem(MovePinnedCommand command, CommandItemViewModel commandItem)
            : base(command)
        {
            _command = command;
            _commandItem = commandItem;
            command.MoveStateChanged += this.OnMoveStateChanged;
        }

        private void OnMoveStateChanged(object? sender, EventArgs e)
        {
            _commandItem.RefreshContextMenu();
        }

        ~MovePinnedContextItem()
        {
            _command.MoveStateChanged -= this.OnMoveStateChanged;
        }
    }

    private sealed partial class RemoveFromRecentCommand : InvokableCommand
    {
        private readonly string _commandId;
        private readonly IAppStateService _appStateService;

        public override IconInfo Icon => Icons.DeleteIcon;

        public override string Name => RS_.GetString("recent_commands_remove_name");

        public RemoveFromRecentCommand(string commandId, IAppStateService appStateService)
        {
            _commandId = commandId;
            _appStateService = appStateService;
        }

        public override CommandResult Invoke()
        {
            var current = _appStateService.State.RecentCommands;
            if (ReferenceEquals(current, current.WithoutHistoryItem(_commandId)))
            {
                return CommandResult.KeepOpen();
            }

            _appStateService.UpdateState(state => state with
            {
                RecentCommands = state.RecentCommands.WithoutHistoryItem(_commandId),
            });
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class EditDock2GoCommand(PinnedCommandSettings band) : InvokableCommand
    {
        public override IconInfo Icon => Icons.EditIcon;

        public override string Name => RS_.GetString("Dock2Go_EditBand");

        public override CommandResult Invoke()
        {
            WeakReferenceMessenger.Default.Send(new EditDock2GoMessage(band));
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class PinToCommand : InvokableCommand
    {
        private readonly string _commandId;
        private readonly string _providerId;
        private readonly ISettingsService _settingsService;
        private readonly TopLevelCommandManager _topLevelCommandManager;
        private readonly IMonitorService? _monitorService;
        private readonly bool _pin;
        private readonly bool _useTrayPins;
        private readonly PinLocation _pinLocation;
        private readonly CommandItemViewModel? _commandItemViewModel;

        public bool IsPin => _pin;

        public bool UnpinsFromDock2Go(PinnedCommandSettings pin)
        {
            return !_pin && _pinLocation == PinLocation.Dock2Go && _providerId == pin.ProviderId && _commandId == pin.CommandId;
        }

        public override IconInfo Icon => _pin ? Icons.PinIcon : Icons.UnpinIcon;

        public override string Name => _pin
            ? RS_.GetString(_pinLocation switch
            {
                PinLocation.Dock => "PinTo_Dock",
                PinLocation.Dock2Go => "PinTo_Dock2Go",
                PinLocation.Tray => "PinTo_Tray",
                _ => "PinTo_Home",
            })
            : RS_.GetString(_pinLocation switch
            {
                PinLocation.Dock => "dock_unpin_command_name",
                PinLocation.Dock2Go => "Dock2Go_Unpin",
                PinLocation.Tray => "TrayPalette_Unpin",
                _ => "top_level_unpin_command_name",
            });

        internal event EventHandler? PinStateChanged;

        public PinToCommand(
            string commandId,
            string providerId,
            bool pin,
            PinLocation pinLocation,
            ISettingsService settingsService,
            TopLevelCommandManager topLevelCommandManager,
            CommandItemViewModel? commandItemViewModel = null,
            IMonitorService? monitorService = null,
            bool useTrayPins = false)
        {
            _commandId = commandId;
            _providerId = providerId;
            _pinLocation = pinLocation;
            _settingsService = settingsService;
            _topLevelCommandManager = topLevelCommandManager;
            _pin = pin;
            _useTrayPins = useTrayPins;
            _commandItemViewModel = commandItemViewModel;
            _monitorService = monitorService;
        }

        public override CommandResult Invoke()
        {
            Logger.LogDebug($"PinTo{_pinLocation}Command.Invoke({_pin}): {_providerId}/{_commandId}");
            if (_pinLocation == PinLocation.Dock2Go)
            {
                _settingsService.UpdateSettings(settings => settings.EnableDock2Go && settings.UseTrayPinsForDock2Go == _useTrayPins
                    ? settings.WithDock2GoPin(new(_providerId, _commandId), _pin)
                    : settings);
            }
            else if (_pin)
            {
                switch (_pinLocation)
                {
                    case PinLocation.TopLevel:
                        PinToTopLevel();
                        break;

                    case PinLocation.Dock:
                        PinToDock();
                        break;
                    case PinLocation.Tray:
                        _settingsService.UpdateSettings(s => s with { TrayPalette = s.TrayPalette.Pin(new(_providerId, _commandId)) });
                        break;
                }
            }
            else
            {
                switch (_pinLocation)
                {
                    case PinLocation.TopLevel:
                        UnpinFromTopLevel();
                        break;

                    case PinLocation.Dock:
                        UnpinFromDock();
                        break;
                    case PinLocation.Tray:
                        _settingsService.UpdateSettings(s => s.WithoutTrayPin(new(_providerId, _commandId)));
                        break;
                }
            }

            PinStateChanged?.Invoke(this, EventArgs.Empty);

            return CommandResult.KeepOpen();
        }

        private void PinToTopLevel()
        {
            PinCommandItemMessage message = new(_providerId, _commandId);
            WeakReferenceMessenger.Default.Send(message);
        }

        private void UnpinFromTopLevel()
        {
            UnpinCommandItemMessage message = new(_providerId, _commandId);
            WeakReferenceMessenger.Default.Send(message);
        }

        private void PinToDock()
        {
            var (title, subtitle, icon) = GetDockPreview();
            var dockSettings = _settingsService.Settings.DockSettings;
            var dockSide = dockSettings.Side;
            var monitors = GetDockEnabledMonitors(_monitorService, dockSettings);
            ShowPinToDockDialogMessage message = new(_providerId, _commandId, title, subtitle, icon, dockSide, monitors);
            WeakReferenceMessenger.Default.Send(message);
        }

        private (string Title, string Subtitle, IconInfoViewModel? Icon) GetDockPreview()
        {
            var dockCommandItem = _topLevelCommandManager.LookupDockBand(_commandId)?.ItemViewModel;
            if (dockCommandItem is not null)
            {
                try
                {
                    var items = DockBandViewModel.GetItemsForDisplay(dockCommandItem);
                    if (items is [var item])
                    {
                        IconInfoViewModel? icon = null;
                        var itemIcon = item.Icon;
                        if (itemIcon is not null)
                        {
                            icon = new IconInfoViewModel(itemIcon);
                            icon.InitializeProperties();
                        }

                        return (item.Title, item.Subtitle, icon);
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to load dock preview for {_providerId}/{_commandId}: {ex.Message}");
                }
            }

            var previewItem = dockCommandItem ?? _commandItemViewModel;
            return (
                previewItem?.Title ?? string.Empty,
                previewItem?.Subtitle ?? string.Empty,
                previewItem?.Icon);
        }

        // Only list monitors where the dock is currently enabled, so users can't
        // pin a command to a display that has no dock visible.
        private static IReadOnlyList<MonitorInfo>? GetDockEnabledMonitors(IMonitorService? monitorService, DockSettings dockSettings)
        {
            var monitors = monitorService?.GetMonitors();
            if (monitors is null)
            {
                return null;
            }

            var configs = dockSettings.MonitorConfigs;

            // When there are no per-monitor configs (legacy / first-run), the dock
            // is only shown on the primary monitor.
            if (configs.Count == 0)
            {
                return monitors.Where(m => m.IsPrimary).ToList();
            }

            return monitors
                .Where(m => configs.Any(c =>
                    string.Equals(c.MonitorDeviceId, m.StableId, System.StringComparison.OrdinalIgnoreCase) &&
                    c.Enabled))
                .ToList();
        }

        private void UnpinFromDock()
        {
            PinToDockMessage message = new(_providerId, _commandId, false);
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    private sealed partial class MovePinnedCommand : InvokableCommand
    {
        private readonly string _providerId;
        private readonly string _commandId;
        private readonly MovePinnedDirection _moveDirection;
        private readonly ISettingsService _settingsService;
        private readonly TopLevelCommandManager _topLevelCommandManager;

        public override IconInfo Icon => _moveDirection switch
        {
            MovePinnedDirection.ToTop => Icons.MoveToTopIcon,
            MovePinnedDirection.Up => Icons.MoveUpIcon,
            _ => Icons.MoveDownIcon,
        };

        public override string Name => _moveDirection switch
        {
            MovePinnedDirection.ToTop => RS_.GetString("top_level_move_to_top_command_name"),
            MovePinnedDirection.Up => RS_.GetString("top_level_move_up_command_name"),
            _ => RS_.GetString("top_level_move_down_command_name"),
        };

        internal event EventHandler? MoveStateChanged;

        public MovePinnedCommand(
            string providerId,
            string commandId,
            MovePinnedDirection moveDirection,
            ISettingsService settingsService,
            TopLevelCommandManager topLevelCommandManager)
        {
            _providerId = providerId;
            _commandId = commandId;
            _moveDirection = moveDirection;
            _settingsService = settingsService;
            _topLevelCommandManager = topLevelCommandManager;
        }

        public override CommandResult Invoke()
        {
            var moved = false;
            _settingsService.UpdateSettings(
                s =>
                {
                    var updated = _moveDirection switch
                    {
                        MovePinnedDirection.ToTop => s.TryMovePinnedCommandToTop(_providerId, _commandId),
                        MovePinnedDirection.Up => s.TryMovePinnedCommand(_providerId, _commandId, true, IsLoaded),
                        _ => s.TryMovePinnedCommand(_providerId, _commandId, false, IsLoaded),
                    };

                    moved = !ReferenceEquals(updated, s);
                    return updated;
                },
                hotReload: false);

            if (moved)
            {
                WeakReferenceMessenger.Default.Send<UpdateFallbackItemsMessage>();
                MoveStateChanged?.Invoke(this, EventArgs.Empty);
            }

            return CommandResult.KeepOpen();

            // Pass a visibility check so moves skip stale pinned entries
            // (removed/disabled/failed extensions) that aren't shown on home.
            bool IsLoaded(PinnedCommandSettings pin)
            {
                return _topLevelCommandManager.LookupCommand(pin.CommandId) is TopLevelViewModel cmd &&
                       cmd.CommandProviderId == pin.ProviderId;
            }
        }
    }

    private enum MovePinnedDirection
    {
        ToTop,
        Up,
        Down,
    }
}
