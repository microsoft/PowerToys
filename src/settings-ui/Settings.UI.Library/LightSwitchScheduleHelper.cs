// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Globalization;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public static class LightSwitchScheduleHelper
    {
        public const string FixedHoursMode = "FixedHours";
        public const string SunsetToSunriseMode = "SunsetToSunrise";

        /// <summary>
        /// Sentinel stored in <see cref="LightSwitchProperties.FixedLightTime"/> or
        /// <see cref="LightSwitchProperties.FixedDarkTime"/> when leaving or entering a solar-cached
        /// schedule without a user-chosen manual time, so a later switch to Fixed Hours neither
        /// adopts the solar cache nor mistakes a generated fallback for a user edit.
        /// </summary>
        public const int UnsetFixedTime = -1;

        public static bool IsValidScheduleMinutes(int minutes) =>
            minutes is >= 0 and < 1440;

        public static bool TryParseValidCoordinates(string? latitudeText, string? longitudeText, out double latitude, out double longitude)
        {
            latitude = 0;
            longitude = 0;

            if (!double.TryParse(latitudeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLatitude) ||
                !double.TryParse(longitudeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLongitude))
            {
                return false;
            }

            if (!double.IsFinite(parsedLatitude) || !double.IsFinite(parsedLongitude) ||
                (parsedLatitude == 0 && parsedLongitude == 0) ||
                parsedLatitude < -90 || parsedLatitude > 90 ||
                parsedLongitude < -180 || parsedLongitude > 180)
            {
                return false;
            }

            latitude = parsedLatitude;
            longitude = parsedLongitude;
            return true;
        }

        public static bool HasSolarCache(string? mode, string? latitudeText, string? longitudeText) =>
            mode == SunsetToSunriseMode && TryParseValidCoordinates(latitudeText, longitudeText, out _, out _);

        public static (int LightMinutes, int DarkMinutes) ResolveFixedTimes(
            string? previousMode,
            string? latitudeText,
            string? longitudeText,
            int currentLight,
            int currentDark,
            int? storedFixedLight,
            int? storedFixedDark)
        {
            bool hasValidFixedLight = storedFixedLight.HasValue && IsValidScheduleMinutes(storedFixedLight.Value);
            bool hasValidFixedDark = storedFixedDark.HasValue && IsValidScheduleMinutes(storedFixedDark.Value);
            if (hasValidFixedLight && hasValidFixedDark)
            {
                return (storedFixedLight!.Value, storedFixedDark!.Value);
            }

            // Legacy files without fixedLightTime/fixedDarkTime can adopt lightTime/darkTime
            // when no solar cache was generated (including SunsetToSunrise with no valid location)
            // and the pair isn't an identical polar-cache value that would never schedule dark mode.
            bool allowLegacyFallback = !HasSolarCache(previousMode, latitudeText, longitudeText) &&
                !(IsValidScheduleMinutes(currentLight) && IsValidScheduleMinutes(currentDark) && currentLight == currentDark);

            int resolvedLight;
            bool lightUsedDefault = false;
            if (hasValidFixedLight)
            {
                resolvedLight = storedFixedLight!.Value;
            }
            else if (!storedFixedLight.HasValue && allowLegacyFallback && IsValidScheduleMinutes(currentLight))
            {
                resolvedLight = currentLight;
            }
            else
            {
                resolvedLight = LightSwitchProperties.DefaultLightTime;
                lightUsedDefault = true;
            }

            int resolvedDark;
            bool darkUsedDefault = false;
            if (hasValidFixedDark)
            {
                resolvedDark = storedFixedDark!.Value;
            }
            else if (!storedFixedDark.HasValue && allowLegacyFallback && IsValidScheduleMinutes(currentDark))
            {
                resolvedDark = currentDark;
            }
            else
            {
                resolvedDark = LightSwitchProperties.DefaultDarkTime;
                darkUsedDefault = true;
            }

            if (lightUsedDefault && resolvedLight == resolvedDark)
            {
                resolvedLight = LightSwitchProperties.DefaultDarkTime;
            }
            else if (darkUsedDefault && resolvedLight == resolvedDark)
            {
                resolvedDark = LightSwitchProperties.DefaultLightTime;
            }

            return (resolvedLight, resolvedDark);
        }

        public static void CaptureCurrentFixedTimes(LightSwitchProperties properties)
        {
            ArgumentNullException.ThrowIfNull(properties);

            if (IsValidScheduleMinutes(properties.LightTime.Value))
            {
                SetFixedLightTime(properties, properties.LightTime.Value);
            }

            if (IsValidScheduleMinutes(properties.DarkTime.Value))
            {
                SetFixedDarkTime(properties, properties.DarkTime.Value);
            }
        }

        public static void SetFixedTimes(LightSwitchProperties properties, int lightMinutes, int darkMinutes)
        {
            ArgumentNullException.ThrowIfNull(properties);

            SetFixedLightTime(properties, lightMinutes);
            SetFixedDarkTime(properties, darkMinutes);
        }

        public static void ApplyScheduleModeTransition(LightSwitchProperties properties, string? previousMode, string? nextMode)
        {
            ArgumentNullException.ThrowIfNull(properties);

            if (string.IsNullOrEmpty(nextMode) || previousMode == nextMode)
            {
                return;
            }

            if (nextMode == FixedHoursMode)
            {
                var (fixedLight, fixedDark) = ResolveFixedTimes(
                    previousMode,
                    properties.Latitude?.Value,
                    properties.Longitude?.Value,
                    properties.LightTime.Value,
                    properties.DarkTime.Value,
                    properties.FixedLightTime?.Value,
                    properties.FixedDarkTime?.Value);
                properties.LightTime.Value = fixedLight;
                properties.DarkTime.Value = fixedDark;
                SetFixedTimes(properties, fixedLight, fixedDark);
                return;
            }

            if (previousMode == FixedHoursMode)
            {
                CaptureCurrentFixedTimes(properties);
                if (nextMode == SunsetToSunriseMode)
                {
                    MarkMissingFixedTimesUnset(properties);
                }

                return;
            }

            if (previousMode == SunsetToSunriseMode)
            {
                // Only mark missing manual times unset when a valid location could have
                // populated lightTime/darkTime with a solar cache; otherwise leave legacy
                // manual hours untouched for a future switch back to FixedHours.
                if (HasSolarCache(previousMode, properties.Latitude?.Value, properties.Longitude?.Value))
                {
                    MarkMissingFixedTimesUnset(properties);
                }

                return;
            }

            if (nextMode == SunsetToSunriseMode)
            {
                // Preserve valid legacy manual hours before solar mode overwrites lightTime/darkTime,
                // marking any missing/invalid boundary as unset rather than inventing a saved edit.
                bool allowLegacyCapture = !(IsValidScheduleMinutes(properties.LightTime.Value) &&
                    IsValidScheduleMinutes(properties.DarkTime.Value) &&
                    properties.LightTime.Value == properties.DarkTime.Value);

                if (properties.FixedLightTime is null)
                {
                    int preservedLight = allowLegacyCapture && IsValidScheduleMinutes(properties.LightTime.Value)
                        ? properties.LightTime.Value
                        : UnsetFixedTime;
                    SetFixedLightTime(properties, preservedLight);
                }
                else if (!IsValidScheduleMinutes(properties.FixedLightTime.Value))
                {
                    properties.FixedLightTime.Value = UnsetFixedTime;
                }

                if (properties.FixedDarkTime is null)
                {
                    int preservedDark = allowLegacyCapture && IsValidScheduleMinutes(properties.DarkTime.Value)
                        ? properties.DarkTime.Value
                        : UnsetFixedTime;
                    SetFixedDarkTime(properties, preservedDark);
                }
                else if (!IsValidScheduleMinutes(properties.FixedDarkTime.Value))
                {
                    properties.FixedDarkTime.Value = UnsetFixedTime;
                }
            }
        }

        public static void ValidateCommandLineSetting(string propertyName, object? propertyValue)
        {
            if (propertyName is nameof(LightSwitchProperties.FixedLightTime) or nameof(LightSwitchProperties.FixedDarkTime))
            {
                if (propertyValue is not IntProperty intProperty || !IsValidScheduleMinutes(intProperty.Value))
                {
                    throw new ArgumentOutOfRangeException(
                        propertyName,
                        propertyValue is IntProperty invalidInt ? invalidInt.Value : propertyValue,
                        $"Property '{propertyName}' must be between 0 and 1439 minutes.");
                }
            }
        }

        public static void ApplyCommandLineSetting(LightSwitchProperties properties, string propertyName, string? previousMode)
        {
            ArgumentNullException.ThrowIfNull(properties);

            switch (propertyName)
            {
                case nameof(LightSwitchProperties.LightTime):
                    SyncManualTimeFromActive(properties, isLight: true);
                    break;
                case nameof(LightSwitchProperties.DarkTime):
                    SyncManualTimeFromActive(properties, isLight: false);
                    break;
                case nameof(LightSwitchProperties.FixedLightTime):
                    SyncActiveTimeFromManual(properties, isLight: true);
                    break;
                case nameof(LightSwitchProperties.FixedDarkTime):
                    SyncActiveTimeFromManual(properties, isLight: false);
                    break;
                case nameof(LightSwitchProperties.ScheduleMode):
                    ApplyScheduleModeTransition(properties, previousMode, properties.ScheduleMode?.Value);
                    break;
            }
        }

        private static void SyncManualTimeFromActive(LightSwitchProperties properties, bool isLight)
        {
            string? currentMode = properties.ScheduleMode?.Value;
            if (currentMode == SunsetToSunriseMode)
            {
                // In solar mode, lightTime/darkTime carry the solar cache. A legacy DSC
                // read/reapply of active solar times must not overwrite saved manual hours.
                return;
            }

            if (isLight)
            {
                int minutes = properties.LightTime.Value;
                if (IsValidScheduleMinutes(minutes))
                {
                    SetFixedLightTime(properties, minutes);
                    if (currentMode == FixedHoursMode &&
                        properties.FixedDarkTime is null &&
                        IsValidScheduleMinutes(properties.DarkTime.Value))
                    {
                        SetFixedDarkTime(properties, properties.DarkTime.Value);
                    }
                }
                else
                {
                    properties.FixedLightTime = null;
                }
            }
            else
            {
                int minutes = properties.DarkTime.Value;
                if (IsValidScheduleMinutes(minutes))
                {
                    SetFixedDarkTime(properties, minutes);
                    if (currentMode == FixedHoursMode &&
                        properties.FixedLightTime is null &&
                        IsValidScheduleMinutes(properties.LightTime.Value))
                    {
                        SetFixedLightTime(properties, properties.LightTime.Value);
                    }
                }
                else
                {
                    properties.FixedDarkTime = null;
                }
            }
        }

        private static void SyncActiveTimeFromManual(LightSwitchProperties properties, bool isLight)
        {
            // Only FixedHours uses lightTime/darkTime as its active manual schedule.
            // Touching them in FollowNightLight/Off/SunsetToSunrise would invalidate
            // effective settings (clearing Night Light overrides) or disturb cached solar times.
            if (properties.ScheduleMode?.Value != FixedHoursMode)
            {
                return;
            }

            if (isLight)
            {
                if (properties.FixedLightTime is not null && IsValidScheduleMinutes(properties.FixedLightTime.Value))
                {
                    properties.LightTime.Value = properties.FixedLightTime.Value;
                }
            }
            else
            {
                if (properties.FixedDarkTime is not null && IsValidScheduleMinutes(properties.FixedDarkTime.Value))
                {
                    properties.DarkTime.Value = properties.FixedDarkTime.Value;
                }
            }
        }

        private static void MarkMissingFixedTimesUnset(LightSwitchProperties properties)
        {
            if (properties.FixedLightTime is null || !IsValidScheduleMinutes(properties.FixedLightTime.Value))
            {
                SetFixedLightTime(properties, UnsetFixedTime);
            }

            if (properties.FixedDarkTime is null || !IsValidScheduleMinutes(properties.FixedDarkTime.Value))
            {
                SetFixedDarkTime(properties, UnsetFixedTime);
            }
        }

        private static void SetFixedLightTime(LightSwitchProperties properties, int minutes)
        {
            if (properties.FixedLightTime is null)
            {
                properties.FixedLightTime = new IntProperty(minutes);
            }
            else
            {
                properties.FixedLightTime.Value = minutes;
            }
        }

        private static void SetFixedDarkTime(LightSwitchProperties properties, int minutes)
        {
            if (properties.FixedDarkTime is null)
            {
                properties.FixedDarkTime = new IntProperty(minutes);
            }
            else
            {
                properties.FixedDarkTime.Value = minutes;
            }
        }
    }
}
