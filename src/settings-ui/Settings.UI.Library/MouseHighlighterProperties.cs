// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class MouseHighlighterProperties
    {
        public const string DefaultLeftButtonClickColor = "#a6BFFF00";
        public const string DefaultRightButtonClickColor = "#a600BFFF";
        public const string DefaultKeystrokeTextColor = "#FFFFFFFF";
        public const string DefaultKeystrokeBackgroundColor = "#CC000000";
        public const string DefaultKeystrokeStrokeColor = "#FFFFFFFF";

        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(true, false, false, true, 0x48);

        [JsonPropertyName("activation_shortcut")]
        public HotkeySettings ActivationShortcut { get; set; }

        [JsonPropertyName("left_button_click_color")]
        public StringProperty LeftButtonClickColor { get; set; }

        [JsonPropertyName("right_button_click_color")]
        public StringProperty RightButtonClickColor { get; set; }

        [JsonPropertyName("highlight_opacity")]
        [CmdConfigureIgnore]
        public IntProperty HighlightOpacity { get; set; }

        [JsonPropertyName("always_color")]
        public StringProperty AlwaysColor { get; set; }

        [JsonPropertyName("highlight_radius")]
        public IntProperty HighlightRadius { get; set; }

        [JsonPropertyName("highlight_fade_delay_ms")]
        public IntProperty HighlightFadeDelayMs { get; set; }

        [JsonPropertyName("highlight_fade_duration_ms")]
        public IntProperty HighlightFadeDurationMs { get; set; }

        [JsonPropertyName("auto_activate")]
        public BoolProperty AutoActivate { get; set; }

        [JsonPropertyName("spotlight_mode")]
        public BoolProperty SpotlightMode { get; set; }

        [JsonPropertyName("ripple_mode")]
        public BoolProperty RippleMode { get; set; }

        [JsonPropertyName("ripple_size")]
        public IntProperty RippleSize { get; set; }

        [JsonPropertyName("ripple_intensity")]
        public DoubleProperty RippleIntensity { get; set; }

        [JsonPropertyName("ripple_duration_ms")]
        public IntProperty RippleDurationMs { get; set; }

        [JsonPropertyName("ripple_show_drag_trail")]
        public BoolProperty RippleShowDragTrail { get; set; }

        [JsonPropertyName("ripple_show_release_pulse")]
        public BoolProperty RippleShowReleasePulse { get; set; }

        [JsonPropertyName("show_mouse")]
        public BoolProperty ShowMouse { get; set; }

        [JsonPropertyName("show_keystrokes")]
        public BoolProperty ShowKeystrokes { get; set; }

        // Empty by default, so that they can't take a shortcut away from another app.
        [JsonPropertyName("keystroke_switch_monitor_hotkey")]
        public HotkeySettings KeystrokeSwitchMonitorHotkey { get; set; }

        [JsonPropertyName("keystroke_switch_display_mode_hotkey")]
        public HotkeySettings KeystrokeSwitchDisplayModeHotkey { get; set; }

        // 0 = Recent keys, 1 = Typed characters, 2 = Shortcuts, 3 = Text stream
        [JsonPropertyName("keystroke_display_mode")]
        public IntProperty KeystrokeDisplayMode { get; set; }

        // 0 = Top left, 1 = Top center, 2 = Top right, 3 = Bottom left, 4 = Bottom center, 5 = Bottom right
        [JsonPropertyName("keystroke_position")]
        public IntProperty KeystrokePosition { get; set; }

        [JsonPropertyName("keystroke_timeout_ms")]
        public IntProperty KeystrokeTimeoutMs { get; set; }

        [JsonPropertyName("keystroke_text_size")]
        public IntProperty KeystrokeTextSize { get; set; }

        [JsonPropertyName("keystroke_text_color")]
        public StringProperty KeystrokeTextColor { get; set; }

        [JsonPropertyName("keystroke_background_color")]
        public StringProperty KeystrokeBackgroundColor { get; set; }

        [JsonPropertyName("keystroke_stroke_color")]
        public StringProperty KeystrokeStrokeColor { get; set; }

        [JsonPropertyName("keystroke_stroke_thickness")]
        public IntProperty KeystrokeStrokeThickness { get; set; }

        public MouseHighlighterProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
            LeftButtonClickColor = new StringProperty(DefaultLeftButtonClickColor);
            RightButtonClickColor = new StringProperty(DefaultRightButtonClickColor);
            AlwaysColor = new StringProperty("#00FF0000");
            HighlightOpacity = new IntProperty(166); // for migration from <=1.1 to 1.2
            HighlightRadius = new IntProperty(30);
            HighlightFadeDelayMs = new IntProperty(400);
            HighlightFadeDurationMs = new IntProperty(400);
            AutoActivate = new BoolProperty(false);
            SpotlightMode = new BoolProperty(false);
            RippleMode = new BoolProperty(true);
            RippleSize = new IntProperty(60);
            RippleIntensity = new DoubleProperty(0.7);
            RippleDurationMs = new IntProperty(480);
            RippleShowDragTrail = new BoolProperty(true);
            RippleShowReleasePulse = new BoolProperty(true);

            ShowMouse = new BoolProperty(true);

            // Off by default because the keys on screen can reveal what someone types.
            ShowKeystrokes = new BoolProperty(false);

            KeystrokeSwitchMonitorHotkey = new HotkeySettings();
            KeystrokeSwitchDisplayModeHotkey = new HotkeySettings();
            KeystrokeDisplayMode = new IntProperty(0);
            KeystrokePosition = new IntProperty(4);
            KeystrokeTimeoutMs = new IntProperty(3000);
            KeystrokeTextSize = new IntProperty(24);
            KeystrokeTextColor = new StringProperty(DefaultKeystrokeTextColor);
            KeystrokeBackgroundColor = new StringProperty(DefaultKeystrokeBackgroundColor);
            KeystrokeStrokeColor = new StringProperty(DefaultKeystrokeStrokeColor);
            KeystrokeStrokeThickness = new IntProperty(0);
        }
    }
}
