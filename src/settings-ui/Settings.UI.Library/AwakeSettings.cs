// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class AwakeSettings : BasePTModuleSettings, ISettingsConfig, IHotkeyConfig, ICloneable
    {
        public const string ModuleName = "Awake";

        public AwakeSettings()
        {
            Name = ModuleName;
            Version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            Properties = new AwakeProperties();
        }

        [JsonPropertyName("properties")]
        public AwakeProperties Properties { get; set; }

        public object Clone()
        {
            return new AwakeSettings()
            {
                Name = Name,
                Version = Version,
                Properties = new AwakeProperties()
                {
                    ActivationShortcut = new HotkeySettings(
                        Properties.ActivationShortcut.Win,
                        Properties.ActivationShortcut.Ctrl,
                        Properties.ActivationShortcut.Alt,
                        Properties.ActivationShortcut.Shift,
                        Properties.ActivationShortcut.Code),
                    CustomTrayTimes = Properties.CustomTrayTimes.ToDictionary(entry => entry.Key, entry => entry.Value),
                    Mode = Properties.Mode,
                    KeepDisplayOn = Properties.KeepDisplayOn,
                    AllowDisplayOffWhileLocked = Properties.AllowDisplayOffWhileLocked,
                    IntervalMinutes = Properties.IntervalMinutes,
                    IntervalHours = Properties.IntervalHours,

                    // Fix old buggy default value that might be saved in Settings. Some components don't deal well with negative time zones and minimum time offsets.
                    ExpirationDateTime = Properties.ExpirationDateTime.Year < 2 ? DateTimeOffset.Now : Properties.ExpirationDateTime,
                },
            };
        }

        public string GetModuleName()
        {
            return Name;
        }

        public ModuleType GetModuleType() => ModuleType.Awake;

        public HotkeyAccessor[] GetAllHotkeyAccessors()
        {
            return
            [
                new HotkeyAccessor(
                    () => Properties.ActivationShortcut,
                    value => Properties.ActivationShortcut = value ?? Properties.DefaultActivationShortcut,
                    "Activation_Shortcut"),
            ];
        }

        public bool UpgradeSettingsConfiguration()
        {
            return false;
        }
    }
}
