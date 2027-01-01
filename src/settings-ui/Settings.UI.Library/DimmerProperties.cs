// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class DimmerProperties
    {
        public const int DefaultStrength = 50;

        // Win+Shift+D
        [JsonIgnore]
        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(true, false, false, true, 0x44);

        private HotkeySettings _activationShortcut;

        public DimmerProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
            DoNotActivateOnGameMode = new BoolProperty(true);
            Strength = new IntProperty(DefaultStrength);
            TaskbarDimming = new IntProperty(0); // Always
            ExtraTaskbarDimming = new IntProperty(0);
            AlwaysDimDesktop = new BoolProperty(true);
            ExtraDesktopDimming = new IntProperty(0);
        }

        [JsonPropertyName("activation_shortcut")]
        public HotkeySettings ActivationShortcut
        {
            get => _activationShortcut ?? DefaultActivationShortcut;
            set => _activationShortcut = value ?? DefaultActivationShortcut;
        }

        [JsonPropertyName("doNotActivateOnGameMode")]
        public BoolProperty DoNotActivateOnGameMode { get; set; }

        [JsonPropertyName("strength")]
        public IntProperty Strength { get; set; }

        // 0: always, 1: when inactive, 2: never
        [JsonPropertyName("taskbarDimming")]
        public IntProperty TaskbarDimming { get; set; }

        [JsonPropertyName("extraTaskbarDimming")]
        public IntProperty ExtraTaskbarDimming { get; set; }

        [JsonPropertyName("alwaysDimDesktop")]
        public BoolProperty AlwaysDimDesktop { get; set; }

        [JsonPropertyName("extraDesktopDimming")]
        public IntProperty ExtraDesktopDimming { get; set; }
    }
}
