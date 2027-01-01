// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Ext.WindowWalker.Pages;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.Ext.WindowWalker;

public partial class WindowWalkerCommandsProvider : CommandProvider
{
    private readonly CommandItem _windowWalkerPageItem;
    private readonly WindowWalkerListPage _page = new();
    private readonly WindowWalkerListPage _dockPage = new();
    private readonly WrappedDockItem _dockItem;

    internal static readonly VirtualDesktopHelper VirtualDesktopHelperInstance = new();

    public WindowWalkerCommandsProvider()
    {
        Id = "WindowWalker";
        DisplayName = Resources.windowwalker_name;
        Icon = Icons.WindowWalkerIcon;
        Settings = SettingsManager.Instance.Settings;

        _windowWalkerPageItem = new CommandItem(_page)
        {
            Title = Resources.window_walker_top_level_command_title,
            MoreCommands = [
                new CommandContextItem(Settings.SettingsPage),
            ],
        };

        // A retained palette and its dock flyout have separate search boxes.
        _dockItem = new WrappedDockItem(
            [new ListItem(_dockPage) { Title = _windowWalkerPageItem.Title, MoreCommands = _windowWalkerPageItem.MoreCommands }],
            _page.Id,
            _windowWalkerPageItem.Title)
        {
            Icon = Icon,
        };
    }

    public override ICommandItem[] GetDockBands() => [_dockItem];

    public override ICommandItem[] TopLevelCommands() => [_windowWalkerPageItem];

    public override void Dispose()
    {
        _dockPage.Dispose();
        _page.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}
