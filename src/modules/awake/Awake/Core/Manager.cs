// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Awake.Core.Native;
using Awake.Properties;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.Win32;

namespace Awake.Core
{
    /// <summary>
    /// Helper class that allows talking to Win32 APIs without having to rely on PInvoke in other parts
    /// of the codebase.
    /// </summary>
    internal static class Manager
    {
        internal const uint TimerId = 1;

        // A timer cannot wait for longer than some weeks.
        private const double MaximumWaitMilliseconds = 60_000;

        // On the clock of Stopwatch: nobody can set it, and it goes on while the computer sleeps.
        private static long _timedEnd;

        private static bool _isTrackingSession;

        internal static bool IsUsingPowerToysConfig { get; set; }

        internal static SettingsUtils? ModuleSettings { get; set; } = SettingsUtils.Default;

        internal static AwakeMode CurrentOperatingMode { get; private set; }

        private static bool IsDisplayOn { get; set; }

        private static bool IsScreenLocked { get; set; }

        private static bool AllowDisplayOffWhileLocked { get; set; } = true;

        private static string ScreenStateString => IsDisplayOn ? Resources.AWAKE_SCREEN_ON : Resources.AWAKE_SCREEN_OFF;

        private static int ProcessId { get; set; }

        private static DateTimeOffset ExpireAt { get; set; }

        private static TimeSpan? Remaining => CurrentOperatingMode switch
        {
            AwakeMode.TIMED => Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), _timedEnd),
            AwakeMode.EXPIRABLE => ExpireAt - DateTimeOffset.Now,
            _ => null,
        };

        private static readonly CompositeFormat AwakeMinute = CompositeFormat.Parse(Resources.AWAKE_MINUTE);
        private static readonly CompositeFormat AwakeMinutes = CompositeFormat.Parse(Resources.AWAKE_MINUTES);
        private static readonly CompositeFormat AwakeHour = CompositeFormat.Parse(Resources.AWAKE_HOUR);
        private static readonly CompositeFormat AwakeHours = CompositeFormat.Parse(Resources.AWAKE_HOURS);

        internal static void AllocateConsole()
        {
            Bridge.AllocConsole();

            nint outputFilePointer = Bridge.CreateFileW("CONOUT$", Native.Constants.GENERIC_READ | Native.Constants.GENERIC_WRITE, FileShare.Write, 0, FileMode.OpenOrCreate, 0, 0);

            Bridge.SetStdHandle(Native.Constants.STD_OUTPUT_HANDLE, outputFilePointer);

            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding) { AutoFlush = true });
        }

        internal static void SetAllowDisplayOffWhileLocked(bool value)
        {
            AllowDisplayOffWhileLocked = value;
        }

        internal static void OnScreenLocked(bool isLocked)
        {
            IsScreenLocked = isLocked;
            ReapplyAwakeState();
        }

        /// <summary>
        /// Asks Windows for what the current mode needs. Windows drops the request when somebody puts the
        /// computer to sleep, and may do so on battery power.
        /// </summary>
        internal static void ReapplyAwakeState()
        {
            if (CurrentOperatingMode != AwakeMode.PASSIVE && !PowerRequest.Set($"{Constants.FullAppName}: {GetReason()}", IsDisplayRequired(IsDisplayOn, AllowDisplayOffWhileLocked, IsScreenLocked)))
            {
                Logger.LogError($"Windows refused to keep the computer awake. Error code: {Marshal.GetLastPInvokeError()}");
                CurrentOperatingMode = AwakeMode.PASSIVE;
            }

            if (CurrentOperatingMode == AwakeMode.PASSIVE)
            {
                PowerRequest.Clear();
            }

            Tick();

            // Whether the screen is locked matters only while Awake keeps it on.
            if (IsDisplayOn && !_isTrackingSession)
            {
                _isTrackingSession = Bridge.WTSRegisterSessionNotification(MessageLoop.Window, 0);

                if (_isTrackingSession && SessionStateDetector.IsWorkstationLocked())
                {
                    OnScreenLocked(true);
                }
            }
        }

        /// <summary>
        /// Shows how things stand, and comes back when that changes or the time is up.
        /// </summary>
        internal static void Tick()
        {
            TimeSpan? remaining = Remaining;

            if (remaining <= TimeSpan.Zero)
            {
                HandleTimerCompletion();
                return;
            }

            if (remaining is TimeSpan time)
            {
                double wait = CurrentOperatingMode == AwakeMode.TIMED ? time.Milliseconds : Math.Min(time.TotalMilliseconds, MaximumWaitMilliseconds);
                Bridge.SetTimer(MessageLoop.Window, TimerId, (uint)wait + 1, 0);
            }
            else
            {
                Bridge.KillTimer(MessageLoop.Window, TimerId);
            }

            SetModeShellIcon();
        }

        internal static bool IsDisplayRequired(bool keepDisplayOn, bool allowDisplayOffWhileLocked, bool isScreenLocked) =>
            keepDisplayOn && !(isScreenLocked && allowDisplayOffWhileLocked);

        private static string GetReason() => CurrentOperatingMode switch
        {
            AwakeMode.TIMED => Resources.AWAKE_KEEP_ON_INTERVAL,
            AwakeMode.EXPIRABLE => Resources.AWAKE_KEEP_UNTIL_EXPIRATION,
            _ => Resources.AWAKE_KEEP_INDEFINITELY + (ProcessId == 0 ? null : $" (PID: {ProcessId})"),
        };

        internal static void SetModeShellIcon()
        {
            string iconText;
            Icon icon;

            switch (CurrentOperatingMode)
            {
                case AwakeMode.INDEFINITE:
                    string pidLine = ProcessId == 0
                        ? string.Empty
                        : $"\nPID: {ProcessId}";
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_TEXT_INDEFINITE}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}{pidLine}";
                    icon = TrayHelper.IndefiniteIcon;
                    break;

                case AwakeMode.EXPIRABLE:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_UNTIL} {ExpireAt:M}, {ExpireAt:t}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}";
                    icon = TrayHelper.ExpirableIcon;
                    break;

                case AwakeMode.TIMED:
                    iconText = $"{Constants.FullAppName}\n{Remaining!.Value.ToHumanReadableString()} {Resources.AWAKE_TRAY_REMAINING}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}";
                    icon = TrayHelper.TimedIcon;
                    break;

                default:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_SCREEN_OFF}";
                    icon = TrayHelper.DisabledIcon;
                    break;
            }

            TrayHelper.SetShellIcon(iconText, icon);
        }

        internal static void SetIndefiniteKeepAwake(bool keepDisplayOn = false, int processId = 0, [CallerMemberName] string callerName = "")
        {
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeIndefinitelyKeepAwakeEvent());

            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    bool settingsChanged = currentSettings.Properties.Mode != AwakeMode.INDEFINITE ||
                                          currentSettings.Properties.KeepDisplayOn != keepDisplayOn;

                    if (settingsChanged)
                    {
                        currentSettings.Properties.Mode = AwakeMode.INDEFINITE;
                        currentSettings.Properties.KeepDisplayOn = keepDisplayOn;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        // We return here because when the settings are saved, they will be automatically
                        // processed. That means that when they are processed, the indefinite keep-awake will kick-in properly
                        // and we avoid double execution.
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to handle indefinite keep awake command invoked by {callerName}: {ex.Message}");
                }
            }

            Logger.LogInfo($"Indefinite keep-awake starting, invoked by {callerName}...");

            IsDisplayOn = keepDisplayOn;
            CurrentOperatingMode = AwakeMode.INDEFINITE;
            ProcessId = processId;
            ReapplyAwakeState();
        }

        internal static void SetExpirableKeepAwake(DateTimeOffset expireAt, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Expirable keep-awake invoked by {callerName}. Expected expiration date/time: {expireAt} with display on setting set to {keepDisplayOn}.");
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeExpirableKeepAwakeEvent());

            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    bool settingsChanged = currentSettings.Properties.Mode != AwakeMode.EXPIRABLE ||
                                          currentSettings.Properties.ExpirationDateTime != expireAt ||
                                          currentSettings.Properties.KeepDisplayOn != keepDisplayOn;

                    if (settingsChanged)
                    {
                        currentSettings.Properties.Mode = AwakeMode.EXPIRABLE;
                        currentSettings.Properties.KeepDisplayOn = keepDisplayOn;
                        currentSettings.Properties.ExpirationDateTime = expireAt;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        // We return here because when the settings are saved, they will be automatically
                        // processed. That means that when they are processed, the expirable keep-awake will kick-in properly
                        // and we avoid double execution.
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to handle indefinite keep awake command: {ex.Message}");
                }
            }

            Logger.LogInfo($"Expirable keep-awake starting...");

            if (expireAt <= DateTimeOffset.Now)
            {
                Logger.LogError($"The specified target date and time is not in the future. Current time: {DateTimeOffset.Now}, Target time: {expireAt}");
                return;
            }

            Logger.LogInfo($"Starting expirable log for {expireAt}");

            IsDisplayOn = keepDisplayOn;
            CurrentOperatingMode = AwakeMode.EXPIRABLE;
            ExpireAt = expireAt;
            ReapplyAwakeState();
        }

        internal static void SetTimedKeepAwake(uint seconds, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Timed keep-awake invoked by {callerName}. Expected runtime: {seconds} seconds with display on setting set to {keepDisplayOn}.");
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeTimedKeepAwakeEvent());

            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    TimeSpan timeSpan = TimeSpan.FromSeconds(seconds);

                    uint totalHours = (uint)timeSpan.TotalHours;

                    // Round up partial minutes to prevent timer from expiring before intended duration
                    uint remainingMinutes = (uint)Math.Ceiling(timeSpan.TotalMinutes % 60);

                    bool settingsChanged = currentSettings.Properties.Mode != AwakeMode.TIMED ||
                                          currentSettings.Properties.IntervalHours != totalHours ||
                                          currentSettings.Properties.IntervalMinutes != remainingMinutes;

                    if (settingsChanged)
                    {
                        currentSettings.Properties.Mode = AwakeMode.TIMED;
                        currentSettings.Properties.IntervalHours = totalHours;
                        currentSettings.Properties.IntervalMinutes = remainingMinutes;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        // We return here because when the settings are saved, they will be automatically
                        // processed. That means that when they are processed, the timed keep-awake will kick-in properly
                        // and we avoid double execution.
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to handle timed keep awake command: {ex.Message}");
                }
            }

            Logger.LogInfo($"Timed keep-awake starting...");

            _timedEnd = Stopwatch.GetTimestamp() + (seconds * Stopwatch.Frequency);
            IsDisplayOn = keepDisplayOn;
            CurrentOperatingMode = AwakeMode.TIMED;
            ReapplyAwakeState();
        }

        /// <summary>
        /// Handles the common logic that should execute when a keep-awake timer completes. Resets
        /// the application state to Passive if configured; otherwise it exits.
        /// </summary>
        private static void HandleTimerCompletion()
        {
            Logger.LogInfo($"Completed keep-awake. Mode: {CurrentOperatingMode}");
            Bridge.KillTimer(MessageLoop.Window, TimerId);

            if (IsUsingPowerToysConfig)
            {
                // If running under PowerToys settings, just revert to the default Passive state.
                SetPassiveKeepAwake();
            }
            else
            {
                // If running as a standalone process, exit cleanly.
                MessageLoop.Stop("the time is up");
            }
        }

        /// <summary>
        /// Lets the computer sleep again, before Awake exits.
        /// </summary>
        internal static void Stop()
        {
            SetPassiveKeepAwake(updateSettings: false);
            TrayHelper.RemoveShellIcon();

            if (_isTrackingSession)
            {
                Bridge.WTSUnRegisterSessionNotification(MessageLoop.Window);
            }
        }

        /// <summary>
        /// Gets the operating system for logging purposes.
        /// </summary>
        /// <returns>Returns the string representing the current OS build.</returns>
        internal static string GetOperatingSystemBuild()
        {
            try
            {
                RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey(Constants.BuildRegistryLocation);

                if (registryKey != null)
                {
                    string versionString = $"{registryKey.GetValue("ProductName")} {registryKey.GetValue("DisplayVersion")} {registryKey.GetValue("BuildLabEx")}";
                    return versionString;
                }
                else
                {
                    Logger.LogError("Registry key acquisition for OS failed.");
                    return string.Empty;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"Could not get registry key for the build number. Error: {ex.Message}");
                return string.Empty;
            }
        }

        /// <summary>
        /// Generates the default system tray options in situations where no custom options are provided.
        /// </summary>
        /// <returns>Returns a dictionary of default Awake timed interval options.</returns>
        internal static Dictionary<string, uint> GetDefaultTrayOptions()
        {
            Dictionary<string, uint> optionsList = new()
            {
                { string.Format(CultureInfo.InvariantCulture, AwakeMinutes, 30), 1800 },
                { string.Format(CultureInfo.InvariantCulture, AwakeHour, 1), 3600 },
                { string.Format(CultureInfo.InvariantCulture, AwakeHours, 2), 7200 },
            };
            return optionsList;
        }

        /// <summary>
        /// Resets the computer to standard power settings.
        /// </summary>
        /// <param name="updateSettings">In certain cases, such as exits, we want to make sure that settings are not reset for the passive mode but rather retained based on previous execution. Default is to save settings, but otherwise it can be overridden.</param>
        internal static void SetPassiveKeepAwake(bool updateSettings = true, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Operating in passive mode (computer's standard power plan). Invoked by {callerName}. No custom keep awake settings enabled.");
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeNoKeepAwakeEvent());

            if (IsUsingPowerToysConfig && updateSettings)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();

                    if (currentSettings.Properties.Mode != AwakeMode.PASSIVE)
                    {
                        currentSettings.Properties.Mode = AwakeMode.PASSIVE;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        // We return here because when the settings are saved, they will be automatically
                        // processed. That means that when they are processed, the passive keep-awake will kick-in properly
                        // and we avoid double execution.
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to reset Awake mode: {ex.Message}");
                }
            }

            Logger.LogInfo("Passive keep-awake starting...");

            CurrentOperatingMode = AwakeMode.PASSIVE;
            ReapplyAwakeState();
        }

        /// <summary>
        /// Sets the display settings.
        /// </summary>
        internal static void SetDisplay([CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Setting display configuration from settings. Invoked by {callerName}.");
            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    currentSettings.Properties.KeepDisplayOn = !currentSettings.Properties.KeepDisplayOn;

                    // For TIMED mode: update state directly without restarting timer
                    if (CurrentOperatingMode == AwakeMode.TIMED)
                    {
                        IsDisplayOn = currentSettings.Properties.KeepDisplayOn;
                        ReapplyAwakeState();

                        // Save settings - ProcessSettings will skip reinitialization
                        // since we're already in TIMED mode
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        return;
                    }

                    ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to handle display setting command: {ex.Message}");
                }
            }
        }

        internal static void ToggleAllowDisplayOffWhileLocked([CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Toggling lock display policy. Invoked by {callerName}.");
            if (!IsUsingPowerToysConfig)
            {
                return;
            }

            try
            {
                AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                currentSettings.Properties.AllowDisplayOffWhileLocked = !currentSettings.Properties.AllowDisplayOffWhileLocked;
                ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to toggle lock display policy: {ex.Message}");
            }
        }
    }
}
