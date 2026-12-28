// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class ImageResizerAiSizeProperty
    {
        [JsonPropertyName("value")]
        public ImageResizerAiSize Value { get; set; }

        public ImageResizerAiSizeProperty()
        {
            Value = new ImageResizerAiSize();
        }

        public ImageResizerAiSizeProperty(ImageResizerAiSize value)
        {
            Value = value;
        }
    }
}
