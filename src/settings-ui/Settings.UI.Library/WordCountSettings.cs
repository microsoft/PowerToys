// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class WordCountSettings : BasePTModuleSettings, ISettingsConfig, IHotkeyConfig
    {
        public const string ModuleName = "WordCount";

        [JsonPropertyName("properties")]
        public WordCountProperties Properties { get; set; }

        public WordCountSettings()
        {
            Name = ModuleName;
            Version = "1.0";
            Properties = new WordCountProperties();
        }

        public string GetModuleName() => Name;

        public ModuleType GetModuleType() => ModuleType.WordCount;

        public HotkeyAccessor[] GetAllHotkeyAccessors()
        {
            return
            [
                new HotkeyAccessor(
                    () => Properties.ActivationShortcut,
                    value => Properties.ActivationShortcut = value,
                    "WordCount_ActivationShortcut"),
            ];
        }

        public bool UpgradeSettingsConfiguration() => false;
    }
}
