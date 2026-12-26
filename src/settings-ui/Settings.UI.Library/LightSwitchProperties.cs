// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class LightSwitchProperties
    {
        public const bool DefaultChangeSystem = true;
        public const bool DefaultChangeApps = true;
        public const int DefaultLightTime = 480;
        public const int DefaultDarkTime = 1200;
        public const int DefaultSunriseOffset = 0;
        public const int DefaultSunsetOffset = 0;
        public const string DefaultLatitude = "0.0";
        public const string DefaultLongitude = "0.0";
        public const string DefaultScheduleMode = "Off";
        public const bool DefaultEnableDarkModeProfile = false;
        public const bool DefaultEnableLightModeProfile = false;
        public const string DefaultDarkModeProfile = "";
        public const string DefaultLightModeProfile = "";
        public const int DefaultDarkModeProfileId = 0;
        public const int DefaultLightModeProfileId = 0;
        public static readonly HotkeySettings DefaultToggleThemeHotkey = new HotkeySettings(true, true, false, true, 0x44); // Ctrl+Win+Shift+D

        public LightSwitchProperties()
        {
            ChangeSystem = new BoolProperty(DefaultChangeSystem);
            ChangeApps = new BoolProperty(DefaultChangeApps);
            LightTime = new IntProperty(DefaultLightTime);
            DarkTime = new IntProperty(DefaultDarkTime);
            Latitude = new StringProperty(DefaultLatitude);
            Longitude = new StringProperty(DefaultLongitude);
            SunriseOffset = new IntProperty(DefaultSunriseOffset);
            SunsetOffset = new IntProperty(DefaultSunsetOffset);
            ScheduleMode = new StringProperty(DefaultScheduleMode);
            ToggleThemeHotkey = new KeyboardKeysProperty(DefaultToggleThemeHotkey);
            EnableDarkModeProfile = new BoolProperty(DefaultEnableDarkModeProfile);
            EnableLightModeProfile = new BoolProperty(DefaultEnableLightModeProfile);
            DarkModeProfile = new StringProperty(DefaultDarkModeProfile);
            LightModeProfile = new StringProperty(DefaultLightModeProfile);
            DarkModeProfileId = new IntProperty(DefaultDarkModeProfileId);
            LightModeProfileId = new IntProperty(DefaultLightModeProfileId);
        }

        [JsonPropertyName("changeSystem")]
        public BoolProperty ChangeSystem { get; set; }

        [JsonPropertyName("changeApps")]
        public BoolProperty ChangeApps { get; set; }

        [JsonPropertyName("lightTime")]
        public IntProperty LightTime { get; set; }

        [JsonPropertyName("darkTime")]
        public IntProperty DarkTime { get; set; }

        [JsonPropertyName("fixedLightTime")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IntProperty FixedLightTime { get; set; }

        [JsonPropertyName("fixedDarkTime")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IntProperty FixedDarkTime { get; set; }

        [JsonPropertyName("sunrise_offset")]
        public IntProperty SunriseOffset { get; set; }

        [JsonPropertyName("sunset_offset")]
        public IntProperty SunsetOffset { get; set; }

        [JsonPropertyName("latitude")]
        public StringProperty Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public StringProperty Longitude { get; set; }

        [JsonPropertyName("scheduleMode")]
        public StringProperty ScheduleMode { get; set; }

        [JsonPropertyName("toggle-theme-hotkey")]
        public KeyboardKeysProperty ToggleThemeHotkey { get; set; }

        [JsonPropertyName("enableDarkModeProfile")]
        public BoolProperty EnableDarkModeProfile { get; set; }

        [JsonPropertyName("enableLightModeProfile")]
        public BoolProperty EnableLightModeProfile { get; set; }

        /// <summary>
        /// Legacy profile name retained only to migrate settings written before profile IDs.
        /// New code must persist <see cref="DarkModeProfileId"/> instead.
        /// </summary>
        [JsonPropertyName("darkModeProfile")]
        public StringProperty DarkModeProfile { get; set; }

        /// <summary>
        /// Legacy profile name retained only to migrate settings written before profile IDs.
        /// New code must persist <see cref="LightModeProfileId"/> instead.
        /// </summary>
        [JsonPropertyName("lightModeProfile")]
        public StringProperty LightModeProfile { get; set; }

        [JsonPropertyName("darkModeProfileId")]
        public IntProperty DarkModeProfileId { get; set; }

        [JsonPropertyName("lightModeProfileId")]
        public IntProperty LightModeProfileId { get; set; }
    }
}
