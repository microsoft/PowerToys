// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public static class LightSwitchScheduleHelper
    {
        public const string FixedHoursMode = "FixedHours";
        public const string SunsetToSunriseMode = "SunsetToSunrise";

        public static bool IsValidScheduleMinutes(int minutes) =>
            minutes is >= 0 and < 1440;

        public static (int LightMinutes, int DarkMinutes) ResolveFixedTimes(
            string? previousMode,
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
            // unless they came from SunsetToSunrise (where those fields hold the solar cache)
            // or hold an identical polar-cache pair that would never schedule dark mode.
            bool allowLegacyFallback = previousMode != SunsetToSunriseMode &&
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
            }
            else if (previousMode == SunsetToSunriseMode || nextMode == SunsetToSunriseMode)
            {
                var (fixedLight, fixedDark) = ResolveFixedTimes(
                    previousMode,
                    properties.LightTime.Value,
                    properties.DarkTime.Value,
                    properties.FixedLightTime?.Value,
                    properties.FixedDarkTime?.Value);
                SetFixedTimes(properties, fixedLight, fixedDark);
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
            if (properties.ScheduleMode?.Value == SunsetToSunriseMode)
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
