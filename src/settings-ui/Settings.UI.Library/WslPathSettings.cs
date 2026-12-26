// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class WslPathSettings : BasePTModuleSettings, ISettingsConfig
    {
        // Must match wsl_path::module_key in src/modules/WslPath/WslPathResources.h.
        public const string ModuleName = "WslPath";
        public const string ModuleVersion = "1.0";

        [JsonPropertyName("properties")]
        public WslPathProperties Properties { get; set; }

        public WslPathSettings()
        {
            Name = ModuleName;
            Version = ModuleVersion;
            Properties = new WslPathProperties();
        }

        public string GetModuleName() => Name;

        public bool UpgradeSettingsConfiguration() => false;
    }
}
