// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class DimmerSettings : BasePTModuleSettings, ISettingsConfig, IHotkeyConfig
    {
        public const string ModuleName = "Dimmer";

        public DimmerSettings()
        {
            Name = ModuleName;
            Properties = new DimmerProperties();
            Version = "1.0";
        }

        [JsonPropertyName("properties")]
        public DimmerProperties Properties { get; set; }

        public string GetModuleName() => Name;

        public ModuleType GetModuleType() => ModuleType.Dimmer;

        public HotkeyAccessor[] GetAllHotkeyAccessors()
        {
            return new HotkeyAccessor[]
            {
                new HotkeyAccessor(
                    () => Properties.ActivationShortcut,
                    value => Properties.ActivationShortcut = value ?? Properties.DefaultActivationShortcut,
                    "Dimmer_ActivationShortcut"),
            };
        }

        // This can be utilized in the future if the settings.json file is to be modified/deleted.
        public bool UpgradeSettingsConfiguration() => false;
    }
}
