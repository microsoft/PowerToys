// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Awake.ModuleServices;
using Common.UI;
using Microsoft.CommandPalette.Extensions.Toolkit;
using PowerToysExtension.Commands;
using PowerToysExtension.Helpers;
using PowerToysExtension.Pages;
using PowerToysExtension.Properties;

namespace PowerToysExtension.Modules;

internal sealed class AwakeModuleCommandProvider : ModuleCommandProvider
{
    private static readonly CompositeFormat TitleFormat = CompositeFormat.Parse(Resources.Awake_KeepInterval_Title_Format);
    private static readonly CompositeFormat SubtitleFormat = CompositeFormat.Parse(Resources.Awake_KeepInterval_Subtitle_Format);
    private static readonly CompositeFormat ToastFormat = CompositeFormat.Parse(Resources.Awake_SetInterval_Toast_Format);

    public override IEnumerable<ListItem> BuildCommands()
    {
        var items = new List<ListItem>();
        var module = SettingsDeepLink.SettingsWindow.Awake;
        var title = module.ModuleDisplayName();
        var icon = PowerToysResourcesHelper.IconFromSettingsIcon("Awake.png");
        var moduleIcon = module.ModuleIcon();

        items.Add(new ListItem(new OpenInSettingsCommand(module, title) { Id = "com.microsoft.powertoys.awake.openSettings" })
        {
            Title = title,
            Subtitle = Resources.Awake_Settings_Subtitle,
            Icon = moduleIcon,
        });

        if (!ModuleEnablementService.IsModuleEnabled(module))
        {
            return items;
        }

        // Direct commands surfaced in the PowerToys list page.
        ListItem? statusItem = null;
        Action refreshStatus = () =>
        {
            if (statusItem is not null)
            {
                statusItem.Subtitle = AwakeStatusService.GetStatusSubtitle();
            }
        };

        var refreshCommand = new RefreshAwakeStatusCommand(refreshStatus) { Id = "com.microsoft.powertoys.awake.status" };

        statusItem = new ListItem(new CommandItem(refreshCommand))
        {
            Title = Resources.Awake_Status_Title,
            Subtitle = AwakeStatusService.GetStatusSubtitle(),
            Icon = icon,
        };
        items.Add(statusItem);

        if (GpoEnablementService.GetConfiguredValue("AllowAwakeIndefiniteMode") != GpoRuleConfiguredValue.Disabled)
        {
            items.Add(new ListItem(new StartAwakeCommand(Resources.Awake_KeepIndefinite_Title, () => AwakeService.Instance.SetIndefiniteAsync(), Resources.Awake_SetIndefinite_Toast, refreshStatus) { Id = "com.microsoft.powertoys.awake.keepIndefinite" })
            {
                Title = Resources.Awake_KeepIndefinite_Title,
                Subtitle = Resources.Awake_KeepIndefinite_Subtitle,
                Icon = icon,
            });
        }

        var intervals = AwakeService.Instance.GetCustomIntervals();
        if (intervals.Count == 0)
        {
            AddInterval(30, Resources.Awake_Keep30Min_Title, Resources.Awake_Keep30Min_Subtitle, Resources.Awake_Set30Min_Toast);
            AddInterval(60, Resources.Awake_Keep1Hour_Title, Resources.Awake_Keep1Hour_Subtitle, Resources.Awake_Set1Hour_Toast);
            AddInterval(120, Resources.Awake_Keep2Hours_Title, Resources.Awake_Keep2Hours_Subtitle, Resources.Awake_Set2Hours_Toast);
        }

        foreach (var (name, minutes) in intervals)
        {
            AddInterval(minutes, Format(TitleFormat, name), Format(SubtitleFormat, name), Format(ToastFormat, name));
        }

        items.Add(new ListItem(new StopAwakeCommand(refreshStatus) { Id = "com.microsoft.powertoys.awake.turnOff" })
        {
            Title = Resources.Awake_TurnOff_Title,
            Subtitle = Resources.Awake_TurnOff_Subtitle,
            Icon = icon,
        });

        return items;

        void AddInterval(int minutes, string title, string subtitle, string toast)
        {
            var duration = minutes % 60 != 0 ? $"{minutes}Min" : minutes == 60 ? "1Hour" : $"{minutes / 60}Hours";
            items.Add(new ListItem(new StartAwakeCommand(title, () => AwakeService.Instance.SetTimedAsync(minutes), toast, refreshStatus) { Id = $"com.microsoft.powertoys.awake.keep{duration}" })
            {
                Title = title,
                Subtitle = subtitle,
                Icon = icon,
            });
        }

        static string Format(CompositeFormat format, string name) => string.Format(CultureInfo.CurrentCulture, format, name);
    }
}
