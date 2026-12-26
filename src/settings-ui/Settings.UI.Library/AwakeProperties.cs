// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class AwakeProperties
    {
        private readonly Dictionary<string, uint> _customTrayTimes = [];

        private HotkeySettings _activationShortcut;

        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(true, true, false, true, 0x41); // Win+Ctrl+Shift+A

        public AwakeProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
            KeepDisplayOn = false;
            AllowDisplayOffWhileLocked = true;
            Mode = AwakeMode.PASSIVE;
            IntervalHours = 0;
            IntervalMinutes = 1;
            ExpirationDateTime = DateTimeOffset.Now;
        }

        /// <summary>
        /// Gets or sets the shortcut that opens the Awake flyout. Awake registers it itself (not
        /// through the runner) so the flyout can take focus when the shortcut is pressed.
        /// </summary>
        [JsonPropertyName("activationShortcut")]
        public HotkeySettings ActivationShortcut
        {
            get => _activationShortcut ?? DefaultActivationShortcut;
            set => _activationShortcut = value ?? DefaultActivationShortcut;
        }

        [JsonPropertyName("keepDisplayOn")]
        public bool KeepDisplayOn { get; set; }

        [JsonPropertyName("allowDisplayOffWhileLocked")]
        public bool AllowDisplayOffWhileLocked { get; set; }

        [JsonPropertyName("mode")]
        public AwakeMode Mode { get; set; }

        [JsonPropertyName("intervalHours")]
        public uint IntervalHours { get; set; }

        [JsonPropertyName("intervalMinutes")]
        public uint IntervalMinutes { get; set; }

        [JsonPropertyName("expirationDateTime")]
        public DateTimeOffset ExpirationDateTime { get; set; }

        [JsonPropertyName("customTrayTimes")]
        [CmdConfigureIgnore]
        public Dictionary<string, uint> CustomTrayTimes
        {
            get => _customTrayTimes;
            init => _customTrayTimes = value ?? [];
        }
    }
}
