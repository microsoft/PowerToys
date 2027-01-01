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
        private List<string> _apps = [];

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

        [JsonPropertyName("keepAwakeWithLidClosed")]
        public bool KeepAwakeWithLidClosed { get; set; }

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

        [JsonPropertyName("useSchedule")]
        public bool UseSchedule { get; set; }

        /// <summary>
        /// Gets or sets when the schedule turns Awake on, in minutes after midnight.
        /// </summary>
        [JsonPropertyName("scheduleStart")]
        public uint ScheduleStart { get; set; } = 9 * 60;

        /// <summary>
        /// Gets or sets when the schedule turns Awake off, in minutes after midnight. That is on the next day unless it is later than the start.
        /// </summary>
        [JsonPropertyName("scheduleEnd")]
        public uint ScheduleEnd { get; set; } = 17 * 60;

        /// <summary>
        /// Gets or sets the days on which the schedule turns Awake on.
        /// </summary>
        [JsonPropertyName("scheduleDays")]
        [CmdConfigureIgnore] // The older DSC module takes only one value of an enumeration.
        public AwakeDays ScheduleDays { get; set; } = AwakeDays.MONDAY | AwakeDays.TUESDAY | AwakeDays.WEDNESDAY | AwakeDays.THURSDAY | AwakeDays.FRIDAY;

        /// <summary>
        /// Gets or sets the end of the scheduled time in which users have chosen something else.
        /// </summary>
        [JsonPropertyName("scheduleSkippedUntil")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        [CmdConfigureIgnore]
        public DateTimeOffset? ScheduleSkippedUntil { get; set; }

        /// <summary>
        /// Gets or sets the apps that turn Awake on while they run, by the names of their files.
        /// </summary>
        [JsonPropertyName("apps")]
        [CmdConfigureIgnore]
        public List<string> Apps
        {
            get => _apps;
            set => _apps = value ?? [];
        }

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
