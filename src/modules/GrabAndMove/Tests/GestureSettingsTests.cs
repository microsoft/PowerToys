// Standalone test against the Release Settings library. No settings are written to disk.
using System;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;

internal static class GestureSettingsTests
{
    private static void Main()
    {
        var typeInfo = SettingsSerializationContext.Default.GrabAndMoveProperties;
        var profile = JsonSerializer.Deserialize("""{"modifierKey":{"value":1}}""", typeInfo);
        if (profile.OneFingerMove.Value || profile.TwoFingerResize.Value ||
            profile.SeparatePinch.Value || profile.ModifierKey.Value != 1)
        {
            throw new InvalidOperationException("Settings without gesture choices must preserve the modifier and default to gestures off.");
        }

        for (int state = 0; state < 8; ++state)
        {
            profile.OneFingerMove.Value = (state & 1) != 0;
            profile.TwoFingerResize.Value = (state & 2) != 0;
            profile.SeparatePinch.Value = (state & 4) != 0;
            var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(profile, typeInfo), typeInfo);
            var module = new GrabAndMoveSettings { Properties = copy };
            var message = new SndModuleSettings<SndGrabAndMoveSettings>(new SndGrabAndMoveSettings(module));
            using var payload = JsonDocument.Parse(message.ToJsonString());
            var props = payload.RootElement.GetProperty("powertoys").GetProperty("GrabAndMove").GetProperty("properties");
            bool Read(string key) => props.GetProperty(key).GetProperty("value").GetBoolean();
            if (Read("separateMove") != profile.OneFingerMove.Value ||
                Read("separateResize") != profile.TwoFingerResize.Value ||
                Read("separatePinch") != profile.SeparatePinch.Value ||
                props.GetProperty("modifierKey").GetProperty("value").GetInt32() != 1)
            {
                throw new InvalidOperationException(message.ToJsonString());
            }
        }

        Console.WriteLine("PASS gesture defaults and all eight settings round trips with IPC");
    }
}
