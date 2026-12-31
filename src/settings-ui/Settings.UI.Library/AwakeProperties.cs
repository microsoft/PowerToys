// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public partial class AwakeProperties
    {
        private readonly Dictionary<string, uint> _customTrayTimes = [];

        public AwakeProperties()
        {
            KeepDisplayOn = false;
            AllowDisplayOffWhileLocked = true;
            Mode = AwakeMode.PASSIVE;
            IntervalHours = 0;
            IntervalMinutes = 1;
            ExpirationDateTime = DateTimeOffset.Now;
            ShowTrayIcon = true;
        }

        [JsonPropertyName("keepDisplayOn")]
        public bool KeepDisplayOn { get; set; }

        [JsonPropertyName("allowDisplayOffWhileLocked")]
        public bool AllowDisplayOffWhileLocked { get; set; }

        [JsonPropertyName("mode")]
        public AwakeMode Mode { get; set; }

        [JsonPropertyName("endAction")]
        public AwakeEndAction EndAction { get; set; }

        [JsonPropertyName("allowSleepOnBattery")]
        public bool AllowSleepOnBattery { get; set; }

        [JsonPropertyName("turnOffAtRestart")]
        public bool TurnOffAtRestart { get; set; }

        [JsonPropertyName("intervalHours")]
        public uint IntervalHours { get; set; }

        [JsonPropertyName("intervalMinutes")]
        public uint IntervalMinutes { get; set; }

        /// <summary>
        /// Gets or sets when the interval began, so that it goes on when Awake is started again.
        /// </summary>
        [JsonPropertyName("intervalStartDateTime")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        [CmdConfigureIgnore]
        public DateTimeOffset? IntervalStartDateTime { get; set; }

        [JsonPropertyName("expirationDateTime")]
        public DateTimeOffset ExpirationDateTime { get; set; }

        [JsonPropertyName("showTrayIcon")]
        public bool ShowTrayIcon { get; set; }

        [JsonPropertyName("toggleOnLeftClick")]
        public bool ToggleOnLeftClick { get; set; }

        [JsonPropertyName("customTrayTimes")]
        [CmdConfigureIgnore]
        public Dictionary<string, uint> CustomTrayTimes
        {
            get => _customTrayTimes;
            init => _customTrayTimes = value ?? [];
        }
    }
}
