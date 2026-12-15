// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class GrabAndMoveProperties : IJsonOnDeserialized, IJsonOnDeserializing
    {
        public GrabAndMoveProperties()
        {
            ShouldAbsorbAlt = new BoolProperty(true);
            DoNotActivateOnGameMode = new BoolProperty(true);
            ShowGeometry = new BoolProperty(false);
            TouchpadMove = new BoolProperty(false);
            TouchpadPinch = new BoolProperty(true);
            TouchMove = new BoolProperty(false);
            TouchPinch = new BoolProperty(true);
            TouchResizeWithPinch = new BoolProperty(false);
            UseAltResize = new BoolProperty(true);
            ExcludedApps = new StringProperty();
            ExcludedAppsForModifier = new StringProperty();
            ModifierKey = new IntProperty(0); // 0 = Alt, 1 = Win
        }

        [JsonPropertyName("touchpadMove")]
        public BoolProperty TouchpadMove { get; set; }

        [JsonPropertyName("touchpadPinch")]
        public BoolProperty TouchpadPinch { get; set; }

        [JsonPropertyName("touchMove")]
        public BoolProperty TouchMove { get; set; }

        [JsonPropertyName("touchPinch")]
        public BoolProperty TouchPinch { get; set; }

        [JsonPropertyName("touchResizeWithPinch")]
        public BoolProperty TouchResizeWithPinch { get; set; }

        // Keep the original and zoned profiles intact when saving the shared module file.
        [JsonPropertyName("oneFingerMove")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousOneFingerMove { get; set; }

        [JsonPropertyName("twoFingerResize")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousTwoFingerResize { get; set; }

        [JsonPropertyName("twoFingerDrag")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousTwoFingerDrag { get; set; }

        [JsonPropertyName("pinchResize")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousPinchResize { get; set; }

        [JsonPropertyName("touchpadPinchEnabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousTouchpadPinchEnabled { get; set; }

        [JsonPropertyName("touchDragEnabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousTouchDragEnabled { get; set; }

        [JsonPropertyName("touchPinchEnabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public BoolProperty PreviousTouchPinchEnabled { get; set; }

        [JsonPropertyName("touchpadResizeMode")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IntProperty PreviousTouchpadResizeMode { get; set; }

        [JsonPropertyName("touchResizeMode")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IntProperty PreviousTouchResizeMode { get; set; }

        [JsonPropertyName("separateMove")]
        public BoolProperty OneFingerMove { get; set; } = new BoolProperty(false);

        [JsonPropertyName("separateResize")]
        public BoolProperty TwoFingerResize { get; set; } = new BoolProperty(false);

        [JsonPropertyName("separatePinch")]
        public BoolProperty SeparatePinch { get; set; } = new BoolProperty(false);

        [JsonPropertyName("modifierKey")]
        public IntProperty ModifierKey { get; set; }

        [JsonPropertyName("shouldAbsorbAlt")]
        public BoolProperty ShouldAbsorbAlt { get; set; }

        [JsonPropertyName("showGeometry")]
        public BoolProperty ShowGeometry { get; set; }

        [JsonPropertyName("useAltResize")]
        public BoolProperty UseAltResize { get; set; }

        [JsonPropertyName("doNotActivateOnGameMode")]
        public BoolProperty DoNotActivateOnGameMode { get; set; }

        [JsonPropertyName("excluded_apps")]
        public StringProperty ExcludedApps { get; set; }

        [JsonPropertyName("excluded_apps_for_modifier")]
        public StringProperty ExcludedAppsForModifier { get; set; }

        void IJsonOnDeserializing.OnDeserializing()
        {
            OneFingerMove = null;
            TwoFingerResize = null;
            SeparatePinch = null;
        }

        void IJsonOnDeserialized.OnDeserialized()
        {
            // Migrate Alex's master switches only when this profile is missing.
            bool padDrag = TouchpadMove.Value && TouchpadPinch.Value;
            bool screenResize = TouchMove.Value && TouchPinch.Value;
            OneFingerMove ??= new BoolProperty(TouchpadMove.Value || TouchMove.Value);
            TwoFingerResize ??= new BoolProperty(padDrag || screenResize);
            SeparatePinch ??= new BoolProperty(!padDrag && screenResize && TouchResizeWithPinch.Value);
        }
    }
}
