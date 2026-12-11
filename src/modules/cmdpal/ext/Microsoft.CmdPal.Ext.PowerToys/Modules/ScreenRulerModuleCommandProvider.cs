// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using Microsoft.CommandPalette.Extensions.Toolkit;
using PowerToysExtension.Commands;
using PowerToysExtension.Helpers;
using PowerToysExtension.Properties;
using static ManagedCommon.SettingsDeepLink;

namespace PowerToysExtension.Modules;

internal sealed class ScreenRulerModuleCommandProvider : ModuleCommandProvider
{
    public override IEnumerable<ListItem> BuildCommands()
    {
        var module = SettingsWindow.MeasureTool;
        var title = module.ModuleDisplayName();
        var icon = module.ModuleIcon();

        if (ModuleEnablementService.IsModuleEnabled(module))
        {
            yield return new ListItem(new ToggleScreenRulerCommand() { Id = "com.microsoft.powertoys.screenRuler.toggle" })
            {
                Title = Resources.ScreenRuler_Toggle_Title,
                Subtitle = Resources.ScreenRuler_Toggle_Subtitle,
                Icon = icon,
            };
        }

        yield return new ListItem(new OpenInSettingsCommand(module, title) { Id = "com.microsoft.powertoys.screenRuler.openSettings" })
        {
            Title = title,
            Subtitle = Resources.ScreenRuler_Settings_Subtitle,
            Icon = icon,
        };
    }
}
