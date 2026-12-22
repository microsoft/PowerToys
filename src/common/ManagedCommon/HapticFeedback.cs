// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.Versioning;
using System.Threading;

using Windows.Devices.Haptics;
using Windows.Foundation.Metadata;

namespace ManagedCommon
{
    /// <summary>
    /// Waveforms that PowerToys modules can play on a haptic input device.
    /// </summary>
    public enum HapticWaveform
    {
        /// <summary>An element snapped to a guide or alignment point.</summary>
        Align,

        /// <summary>A drag reached a boundary or a limit.</summary>
        Collide,

        /// <summary>A click-like confirmation.</summary>
        Click,

        /// <summary>The pointer moved over a new target.</summary>
        Hover,

        /// <summary>An operation completed successfully.</summary>
        Success,

        /// <summary>An operation failed.</summary>
        Error,
    }

    /// <summary>
    /// Plays haptic feedback on the input device (for example a haptic mouse, touchpad or pen)
    /// that most recently delivered input to the calling thread.
    /// </summary>
    /// <remarks>
    /// Call these methods on the thread that received the pointer input. All methods are no-ops
    /// when the OS or the device does not support haptics, and they never throw.
    /// </remarks>
    public static class HapticFeedback
    {
        private const string InputHapticsManagerTypeName = "Windows.Devices.Haptics.InputHapticsManager";

        private static readonly Lazy<bool> ApiAvailableValue = new(QueryApiAvailable, LazyThreadSafetyMode.PublicationOnly);

        private static int _loggedFailure;

        /// <summary>
        /// Gets a value indicating whether the OS provides the haptic input feedback API.
        /// </summary>
        /// <remarks>
        /// This does not check for a connected haptic device, because devices can be connected
        /// or removed while the app runs. <see cref="TryPlay"/> checks that on every call.
        /// </remarks>
        [SupportedOSPlatformGuard("windows10.0.26100.0")]
        public static bool IsSupported => ApiAvailableValue.Value;

        /// <summary>
        /// Plays a waveform on the input device that most recently delivered input to the calling thread.
        /// </summary>
        /// <returns>True when the device accepted the waveform; otherwise false.</returns>
        public static bool TryPlay(HapticWaveform waveform)
        {
            if (!IsSupported)
            {
                return false;
            }

            try
            {
                if (!InputHapticsManager.IsSupported())
                {
                    return false;
                }

                return InputHapticsManager.GetForCurrentThread()?.TrySendHapticWaveform(ToKnownWaveform(waveform), 0) ?? false;
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                return false;
            }
        }

        /// <summary>
        /// Stops any haptic feedback that is still playing on the calling thread's input device.
        /// </summary>
        public static void TryStop()
        {
            if (!IsSupported)
            {
                return;
            }

            try
            {
                InputHapticsManager.GetForCurrentThread()?.TryStopFeedback();
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
            }
        }

        [SupportedOSPlatform("windows10.0.26100.0")]
        private static ushort ToKnownWaveform(HapticWaveform waveform) => waveform switch
        {
            HapticWaveform.Align => KnownSimpleHapticsControllerWaveforms.Align,
            HapticWaveform.Collide => KnownSimpleHapticsControllerWaveforms.Collide,
            HapticWaveform.Click => KnownSimpleHapticsControllerWaveforms.Click,
            HapticWaveform.Hover => KnownSimpleHapticsControllerWaveforms.Hover,
            HapticWaveform.Success => KnownSimpleHapticsControllerWaveforms.Success,
            HapticWaveform.Error => KnownSimpleHapticsControllerWaveforms.Error,
            _ => throw new ArgumentOutOfRangeException(nameof(waveform)),
        };

        private static bool QueryApiAvailable()
        {
            try
            {
                return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100)
                    && ApiInformation.IsTypePresent(InputHapticsManagerTypeName);
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                return false;
            }
        }

        private static void LogFailureOnce(Exception ex)
        {
            if (Interlocked.Exchange(ref _loggedFailure, 1) == 0)
            {
                Logger.LogWarning($"Haptic feedback is unavailable: {ex.Message}");
            }
        }
    }
}
