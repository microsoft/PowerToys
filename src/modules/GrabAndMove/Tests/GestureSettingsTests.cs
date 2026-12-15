// Standalone test against the Release Settings library. No settings are written to disk.
using System;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;

internal static class GestureSettingsTests
{
    private static void Main(string[] args)
    {
        string nativeMatrix = args.Length == 1 ? args[0] : null;
        if (nativeMatrix != null && nativeMatrix.Length != 32)
        {
            throw new InvalidOperationException("The native matrix must contain 32 results.");
        }

        for (int legacy = 0; legacy < 32; ++legacy)
        {
            bool pad = (legacy & 1) != 0;
            bool screen = (legacy & 2) != 0;
            bool padDrag = (legacy & 4) != 0;
            bool screenResize = (legacy & 8) != 0;
            bool screenPinch = (legacy & 16) != 0;
            string json = JsonSerializer.Serialize(new
            {
                touchpadMove = new { value = pad },
                touchMove = new { value = screen },
                touchpadPinch = new { value = padDrag },
                touchPinch = new { value = screenResize },
                touchResizeWithPinch = new { value = screenPinch },
                oneFingerMove = new { value = true },
                twoFingerResize = new { value = true },
                twoFingerDrag = new { value = true },
                pinchResize = new { value = true },
            });
            var profile = JsonSerializer.Deserialize<GrabAndMoveProperties>(json);
            if (profile.OneFingerMove.Value != (pad || screen) ||
                profile.TwoFingerResize.Value != ((pad && padDrag) || (screen && screenResize)) ||
                profile.SeparatePinch.Value != (!(pad && padDrag) && screen && screenResize && screenPinch))
            {
                throw new InvalidOperationException("Migration failed");
            }

            int managedResult = (profile.OneFingerMove.Value ? 1 : 0) |
                                (profile.TwoFingerResize.Value ? 2 : 0) |
                                (profile.SeparatePinch.Value ? 4 : 0);
            if (nativeMatrix != null && nativeMatrix[legacy] != '0' + managedResult)
            {
                throw new InvalidOperationException($"Native and managed migration differ for input mask {legacy}.");
            }

            for (int state = 0; state < 8; ++state)
            {
                profile.OneFingerMove.Value = (state & 1) != 0;
                profile.TwoFingerResize.Value = (state & 2) != 0;
                profile.SeparatePinch.Value = (state & 4) != 0;
                var copy = JsonSerializer.Deserialize<GrabAndMoveProperties>(JsonSerializer.Serialize(profile));
                var module = new GrabAndMoveSettings { Properties = copy };
                var message = new SndModuleSettings<SndGrabAndMoveSettings>(new SndGrabAndMoveSettings(module));
                using var payload = JsonDocument.Parse(message.ToJsonString());
                var props = payload.RootElement.GetProperty("powertoys").GetProperty("GrabAndMove").GetProperty("properties");
                bool Read(string key) => props.GetProperty(key).GetProperty("value").GetBoolean();
                if (Read("separateMove") != profile.OneFingerMove.Value ||
                    Read("separateResize") != profile.TwoFingerResize.Value ||
                    Read("separatePinch") != profile.SeparatePinch.Value ||
                    !Read("oneFingerMove") || !Read("twoFingerResize") || !Read("twoFingerDrag") || !Read("pinchResize"))
                {
                    throw new InvalidOperationException(message.ToJsonString());
                }
            }
        }

        Console.WriteLine("PASS 32 migrations and 256 settings round trips with IPC and previous profile checks");
        if (nativeMatrix != null)
        {
            Console.WriteLine("PASS native and managed migration parity");
        }
    }
}
