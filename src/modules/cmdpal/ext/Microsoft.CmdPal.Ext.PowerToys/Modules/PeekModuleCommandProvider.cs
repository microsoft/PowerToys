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

internal sealed class PeekModuleCommandProvider : ModuleCommandProvider
{
    public override IEnumerable<ListItem> BuildCommands()
    {
        var title = SettingsWindow.Peek.ModuleDisplayName();
        var icon = SettingsWindow.Peek.ModuleIcon();

        yield return new ListItem(new OpenInSettingsCommand(SettingsWindow.Peek, title) { Id = "com.microsoft.powertoys.peek.openSettings" })
        {
            Title = title,
            Subtitle = Resources.Peek_Settings_Subtitle,
            Icon = icon,
        };
    }
}
