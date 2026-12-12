// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;
using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class ColorPickerProperties
    {
        private readonly Dictionary<string, KeyValuePair<bool, string>> _visibleColorFormats = new();

        [CmdConfigureIgnore]
        public HotkeySettings DefaultActivationShortcut => new HotkeySettings(true, false, false, true, 0x43);

        public ColorPickerProperties()
        {
            ActivationShortcut = DefaultActivationShortcut;
            ChangeCursor = false;
            ColorHistoryLimit = 20;
            VisibleColorFormats.Add("HEX", new KeyValuePair<bool, string>(true, ColorFormatHelper.GetDefaultFormat("HEX")));
            VisibleColorFormats.Add("RGB", new KeyValuePair<bool, string>(true, ColorFormatHelper.GetDefaultFormat("RGB")));
            VisibleColorFormats.Add("HSL", new KeyValuePair<bool, string>(true, ColorFormatHelper.GetDefaultFormat("HSL")));
            VisibleColorFormats.Add("HSV", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("HSV")));
            VisibleColorFormats.Add("CMYK", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("CMYK")));
            VisibleColorFormats.Add("HSB", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("HSB")));
            VisibleColorFormats.Add("HSI", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("HSI")));
            VisibleColorFormats.Add("HWB", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("HWB")));
            VisibleColorFormats.Add("NCol", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("NCol")));
            VisibleColorFormats.Add("CIEXYZ", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("CIEXYZ")));
            VisibleColorFormats.Add("CIELAB", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("CIELAB")));
            VisibleColorFormats.Add("Oklab", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("Oklab")));
            VisibleColorFormats.Add("Oklch", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("Oklch")));
            VisibleColorFormats.Add("VEC4", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("VEC4")));
            VisibleColorFormats.Add("Decimal", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("Decimal")));
            VisibleColorFormats.Add("HEX Int", new KeyValuePair<bool, string>(false, ColorFormatHelper.GetDefaultFormat("HEX Int")));
            ShowColorName = false;
            SampleSize = 1;
            ActivationAction = ColorPickerActivationAction.OpenColorPicker;
            PrimaryClickAction = ColorPickerClickAction.PickColorThenEditor;
            MiddleClickAction = ColorPickerClickAction.PickColorAndClose;
            SecondaryClickAction = ColorPickerClickAction.Close;
            CopiedColorRepresentation = "HEX";
        }

        public HotkeySettings ActivationShortcut { get; set; }

        [JsonPropertyName("changecursor")]
        [JsonConverter(typeof(BoolPropertyJsonConverter))]
        [CmdConfigureIgnoreAttribute]
        public bool ChangeCursor { get; set; }

        [JsonPropertyName("copiedcolorrepresentation")]
        public string CopiedColorRepresentation { get; set; }

        [JsonPropertyName("activationaction")]
        public ColorPickerActivationAction ActivationAction { get; set; }

        [JsonPropertyName("primaryclickaction")]
        public ColorPickerClickAction PrimaryClickAction { get; set; }

        [JsonPropertyName("middleclickaction")]
        public ColorPickerClickAction MiddleClickAction { get; set; }

        [JsonPropertyName("secondaryclickaction")]
        public ColorPickerClickAction SecondaryClickAction { get; set; }

        // Property ColorHistory is not used, the color history is saved separately in the colorHistory.json file
        [JsonPropertyName("colorhistory")]
        [CmdConfigureIgnoreAttribute]
        public List<string> ColorHistory { get; init; }

        [JsonPropertyName("colorhistorylimit")]
        [CmdConfigureIgnoreAttribute]
        public int ColorHistoryLimit { get; set; }

        [JsonPropertyName("visiblecolorformats")]
        [CmdConfigureIgnoreAttribute]
        public Dictionary<string, KeyValuePair<bool, string>> VisibleColorFormats
        {
            get => _visibleColorFormats;
            init => _visibleColorFormats = value ?? new();
        }

        [JsonPropertyName("showcolorname")]
        [JsonConverter(typeof(BoolPropertyJsonConverter))]
        public bool ShowColorName { get; set; }

        // Width and height, in pixels, of the square area whose average color is picked. 1 picks the single pixel under the cursor.
        [JsonPropertyName("samplesize")]
        public int SampleSize { get; set; }

        // The sample sizes offered in Settings, in the order they are listed. Odd so the area is centered on the cursor.
        public static readonly ImmutableArray<int> SupportedSampleSizes = ImmutableArray.Create(1, 3, 5, 7, 9, 25);

        /// <summary>
        /// Returns the largest supported sample size that is not larger than <paramref name="sampleSize"/>,
        /// so a value that isn't offered in Settings (e.g. from a hand-edited settings file) still works.
        /// </summary>
        public static int NormalizeSampleSize(int sampleSize)
        {
            var normalizedSampleSize = SupportedSampleSizes[0];
            foreach (var supportedSampleSize in SupportedSampleSizes)
            {
                if (supportedSampleSize <= sampleSize)
                {
                    normalizedSampleSize = supportedSampleSize;
                }
            }

            return normalizedSampleSize;
        }

        public override string ToString()
            => JsonSerializer.Serialize(this, SettingsSerializationContext.Default.ColorPickerProperties);
    }
}
