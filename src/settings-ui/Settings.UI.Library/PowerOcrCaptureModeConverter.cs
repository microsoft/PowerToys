// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    // Reads DefaultCaptureMode leniently: anything other than the numbers 0, 1 or 2 becomes Normal,
    // so one bad value in settings.json or DSC input does not make the whole settings file fail to load.
    public sealed class PowerOcrCaptureModeConverter : JsonConverter<PowerOcrCaptureMode>
    {
        public override bool HandleNull => true;

        public override PowerOcrCaptureMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number
                && reader.TryGetInt32(out int value)
                && Enum.IsDefined((PowerOcrCaptureMode)value))
            {
                return (PowerOcrCaptureMode)value;
            }

            // Moves past a whole object or array; does nothing for a single value.
            reader.Skip();
            return PowerOcrCaptureMode.Normal;
        }

        public override void Write(Utf8JsonWriter writer, PowerOcrCaptureMode value, JsonSerializerOptions options)
            => writer.WriteNumberValue((int)value);
    }
}
