// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class ImageResizerAiSize
    {
        public ImageResizerAiSize()
        {
            Scale = 2;
            Fit = ResizeFit.Fit;
            Unit = ResizeUnit.Pixel;
        }

        public ImageResizerAiSize(int scale)
            : this()
        {
            Scale = scale;
        }

        [JsonPropertyName("scale")]
        public int Scale { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("Id")]
        public int Id { get; set; }

        [JsonPropertyName("fit")]
        public ResizeFit Fit { get; set; }

        [JsonPropertyName("width")]
        public double Width { get; set; }

        [JsonPropertyName("height")]
        public double Height { get; set; }

        [JsonPropertyName("unit")]
        public ResizeUnit Unit { get; set; }
    }
}
