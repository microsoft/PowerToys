// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Xml;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library;

/// <summary>
/// This user flow allows DSC resources to use PowerToys.Settings executable to get settings values by querying them from command line using the following syntax:
/// PowerToys.Settings.exe get <path to a json file containing a list of modules and their corresponding properties>
///
/// Example: PowerToys.Settings.exe get %TEMP%\properties.json
/// `properties.json` file contents:
/// {
///   "AlwaysOnTop": ["FrameEnabled", "FrameAccentColor"],
///   "FancyZones": ["FancyzonesShiftDrag", "FancyzonesShowOnAllMonitors"]
/// }
///
/// Upon PowerToys.Settings.exe completion, it'll update `properties.json` file to contain something like this:
/// {
///   "AlwaysOnTop": {
///     "FrameEnabled": true,
///     "FrameAccentColor": "#0099cc"
///   },
///   "FancyZones": {
///     "FancyzonesShiftDrag": true,
///     "FancyzonesShowOnAllMonitors": false
///   }
/// }
///
/// If a module's settings can't be read, only its Enabled state is returned for it and the other modules are still returned.
/// </summary>
public sealed class GetSettingCommandLineCommand
{
    private static JsonSerializerOptions _serializerOptions = new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Execute(Dictionary<string, List<string>> settingNamesForModules, SettingsUtils settingsUtils)
    {
        var modulesSettings = new Dictionary<string, Dictionary<string, object>>();

        var settingsAssembly = CommandLineUtils.GetSettingsAssembly();

        var enabledModules = SettingsRepository<GeneralSettings>.GetInstance(settingsUtils).SettingsConfig.Enabled;

        foreach (var (moduleName, settings) in settingNamesForModules)
        {
            var moduleSettings = new Dictionary<string, object>();
            if (moduleName != nameof(GeneralSettings))
            {
                moduleSettings.Add("Enabled", typeof(EnabledModules).GetProperty(moduleName).GetValue(enabledModules));
            }

            ISettingsConfig settingsConfig;
            try
            {
                settingsConfig = CommandLineUtils.GetSettingsConfigFor(moduleName, settingsUtils, settingsAssembly);
            }
            catch (Exception ex)
            {
                // One module whose settings can't be read must not stop get for the others.
                // Its values are left out; Enabled comes from the general settings.
                Logger.LogError($"Failed to read the {moduleName} settings; get leaves its values out", ex);
                modulesSettings.Add(moduleName, moduleSettings);
                continue;
            }

            foreach (var settingName in settings)
            {
                // DSC's additional settings are arrays, not scalar command-line values.
                if (settingsConfig is PowerLauncherSettings launcher && settingName == nameof(PowerLauncherSettings.Plugins))
                {
                    moduleSettings.Add(settingName, launcher.Plugins ?? Array.Empty<PowerLauncherPluginSettings>());
                    continue;
                }

                if (settingsConfig is ImageResizerSettings resizer && settingName == nameof(ImageResizerProperties.ImageresizerSizes))
                {
                    moduleSettings.Add(settingName, resizer.Properties?.ImageresizerSizes?.Value ?? new());
                    continue;
                }

                var value = CommandLineUtils.GetPropertyValue(settingName, settingsConfig);
                if (value != null)
                {
                    var cmdReprValue = ICmdLineRepresentable.ToCmdRepr(value.GetType(), value);
                    moduleSettings.Add(settingName, cmdReprValue);
                }
            }

            modulesSettings.Add(moduleName, moduleSettings);
        }

        return JsonSerializer.Serialize(modulesSettings, _serializerOptions);
    }
}
