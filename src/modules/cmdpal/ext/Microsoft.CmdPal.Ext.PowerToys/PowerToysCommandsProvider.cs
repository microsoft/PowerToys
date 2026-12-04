// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using PowerToysExtension.Helpers;
using PowerToysExtension.Properties;

namespace PowerToysExtension;

public sealed partial class PowerToysCommandsProvider : CommandProvider
{
    public PowerToysCommandsProvider()
    {
        DisplayName = Resources.PowerToys_DisplayName;
        Icon = PowerToysResourcesHelper.ProviderIcon();
    }

    public override ICommandItem[] TopLevelCommands() =>
    [
        new CommandItem(new Pages.PowerToysListPage())
        {
            Title = Resources.PowerToys_DisplayName,
            Subtitle = Resources.PowerToys_Subtitle,
        }
    ];

    public override IFallbackCommandItem[] FallbackCommands() =>
    [
        new PowerToysFallbackResultSource(ModuleCommandCatalog.GetAllItems()),
    ];
}
