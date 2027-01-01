// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Properties;
using Awake.Telemetry;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.Win32;

namespace Awake.Core
{
    /// <summary>
    /// Keeps the computer awake the way the settings say, and stops when it is time.
    /// </summary>
    internal static class Manager
    {
        internal const uint TimerId = 1;

        // A timer cannot wait for longer than some weeks.
        private const double MaximumWaitMilliseconds = 60_000;

        private static bool _isUsingPowerToysConfig;
        private static bool _isTrackingSession;
        private static bool _isScreenLocked;

        // On the clock of Stopwatch: nobody can set it, and it goes on while the computer sleeps.
        private static long _timedEnd;

        /// <summary>
        /// Gets the settings in effect. Awake keeps them in the settings file of PowerToys only when it was started that way.
        /// </summary>
        internal static AwakeProperties Settings { get; private set; } = new();

        /// <summary>
        /// Gets or sets the process Awake exits with, or 0.
        /// </summary>
        internal static int BoundProcessId { get; set; }

        /// <summary>
        /// Gets a value indicating whether PowerToys started Awake. It then ends Awake as well.
        /// </summary>
        internal static bool IsOwnedByPowerToys => _isUsingPowerToysConfig && BoundProcessId != 0;

        /// <summary>
        /// Gets the intervals the tray menu offers, in seconds by name.
        /// </summary>
        internal static Dictionary<string, uint> TrayTimes => Settings.CustomTrayTimes.Count > 0 ? Settings.CustomTrayTimes : GetDefaultTrayOptions();

        private static string ScreenStateString => Settings.KeepDisplayOn ? Resources.AWAKE_SCREEN_ON : Resources.AWAKE_SCREEN_OFF;

        private static bool IsBoundByUser => BoundProcessId != 0 && !_isUsingPowerToysConfig;

        private static TimeSpan? Remaining => Settings.Mode switch
        {
            AwakeMode.TIMED => Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), _timedEnd),
            AwakeMode.EXPIRABLE => Settings.ExpirationDateTime - DateTimeOffset.Now,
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

        /// <summary>
        /// Does what the settings file says, now and whenever it changes.
        /// </summary>
        internal static void UsePowerToysConfig()
        {
            _isUsingPowerToysConfig = true;
            SettingsFile.Watch(() => ReadSettings());
            Settings = SettingsFile.Read() ?? Settings;
            ProcessSettings();
        }

        internal static void SetIndefiniteKeepAwake()
        {
            SetMode(AwakeMode.INDEFINITE);
            PowerToysTelemetry.Log.WriteEvent(new AwakeIndefinitelyKeepAwakeEvent());
        }

        internal static void SetTimedKeepAwake(uint seconds)
        {
            _timedEnd = Stopwatch.GetTimestamp() + (seconds * Stopwatch.Frequency);
            SetMode(AwakeMode.TIMED);
            PowerToysTelemetry.Log.WriteEvent(new AwakeTimedKeepAwakeEvent());
        }

        internal static void SetExpirableKeepAwake(DateTimeOffset expireAt)
        {
            Settings.ExpirationDateTime = expireAt;
            SetMode(AwakeMode.EXPIRABLE);
            PowerToysTelemetry.Log.WriteEvent(new AwakeExpirableKeepAwakeEvent());
        }

        internal static void OnTrayCommand(TrayCommands command)
        {
            // Another program may have changed the settings just before.
            ReadSettings();

            switch (command)
            {
                case TrayCommands.TC_EXIT:
                    MessageLoop.Stop("chosen in the menu");
                    return;

                case TrayCommands.TC_DISPLAY_SETTING:
                    Settings.KeepDisplayOn = !Settings.KeepDisplayOn;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED:
                    Settings.AllowDisplayOffWhileLocked = !Settings.AllowDisplayOffWhileLocked;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_MODE_INDEFINITE:
                    SetIndefiniteKeepAwake();
                    break;

                case TrayCommands.TC_MODE_PASSIVE:
                    SetPassiveKeepAwake();
                    break;

                default:
                    uint seconds = TrayTimes.Values.ElementAt((int)(command - TrayCommands.TC_TIME));

                    // The settings have no seconds, so a started minute counts as a whole one.
                    (Settings.IntervalHours, Settings.IntervalMinutes) = Math.DivRem((uint)Math.Ceiling(seconds / 60.0), 60);
                    SetTimedKeepAwake(seconds);
                    break;
            }

            SaveSettings();
        }

        internal static void OnScreenLocked(bool isLocked)
        {
            _isScreenLocked = isLocked;
            ReapplyAwakeState();
        }

        /// <summary>
        /// Asks Windows for what the settings say. Windows drops the request when somebody puts the
        /// computer to sleep, and may do so on battery power.
        /// </summary>
        internal static void ReapplyAwakeState()
        {
            if (Settings.Mode != AwakeMode.PASSIVE && !PowerRequest.Set($"{Constants.FullAppName}: {GetReason()}", IsDisplayRequired(Settings.KeepDisplayOn, Settings.AllowDisplayOffWhileLocked, _isScreenLocked)))
            {
                Logger.LogError($"Windows refused to keep the computer awake. Error code: {Marshal.GetLastPInvokeError()}");
                Settings.Mode = AwakeMode.PASSIVE;
            }

            if (Settings.Mode == AwakeMode.PASSIVE)
            {
                PowerRequest.Clear();
            }

            Tick();

            // Whether the screen is locked matters only while Awake keeps it on.
            if (Settings.KeepDisplayOn && !_isTrackingSession)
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
                OnTimeIsUp();
                return;
            }

            if (remaining is TimeSpan time)
            {
                double wait = Settings.Mode == AwakeMode.TIMED ? time.Milliseconds : Math.Min(time.TotalMilliseconds, MaximumWaitMilliseconds);
                Bridge.SetTimer(MessageLoop.Window, TimerId, (uint)wait + 1, 0);
            }
            else
            {
                Bridge.KillTimer(MessageLoop.Window, TimerId);
            }

            SetModeShellIcon();
        }

        /// <summary>
        /// Lets the computer sleep again, before Awake exits.
        /// </summary>
        internal static void Stop()
        {
            PowerRequest.Clear();
            TrayHelper.RemoveShellIcon();
            PowerToysTelemetry.Log.WriteEvent(new AwakeNoKeepAwakeEvent());

            if (_isTrackingSession)
            {
                Bridge.WTSUnRegisterSessionNotification(MessageLoop.Window);
            }
        }

        internal static bool IsDisplayRequired(bool keepDisplayOn, bool allowDisplayOffWhileLocked, bool isScreenLocked) =>
            keepDisplayOn && !(isScreenLocked && allowDisplayOffWhileLocked);

        private static void SetPassiveKeepAwake()
        {
            SetMode(AwakeMode.PASSIVE);
            PowerToysTelemetry.Log.WriteEvent(new AwakeNoKeepAwakeEvent());
        }

        private static void SetMode(AwakeMode mode)
        {
            Settings.Mode = mode;
            ReapplyAwakeState();
            Logger.LogInfo($"Mode: {Settings.Mode}, ends in: {Remaining?.ToString() ?? "-"}, screen kept on: {Settings.KeepDisplayOn}");
        }

        private static void ProcessSettings()
        {
            switch (Settings.Mode)
            {
                case AwakeMode.INDEFINITE:
                    SetIndefiniteKeepAwake();
                    break;

                case AwakeMode.TIMED:
                    SetTimedKeepAwake((Settings.IntervalHours * 3600) + (Settings.IntervalMinutes * 60));
                    break;

                case AwakeMode.EXPIRABLE when Settings.ExpirationDateTime <= DateTimeOffset.Now:
                    // Never leave users in a state where the expirable keep-awake is in the past.
                    SetExpirableKeepAwake(DateTimeOffset.Now.AddMinutes(5));
                    SaveSettings();
                    break;

                case AwakeMode.EXPIRABLE:
                    SetExpirableKeepAwake(Settings.ExpirationDateTime);
                    break;

                default:
                    SetPassiveKeepAwake();
                    break;
            }
        }

        // Returns whether somebody changed the settings. Awake then already does what they say.
        private static bool ReadSettings()
        {
            if (!_isUsingPowerToysConfig || SettingsFile.Read() is not AwakeProperties settings)
            {
                return false;
            }

            Logger.LogInfo("Detected a settings file change. Updating configuration...");
            bool isSameTime = (settings.Mode, settings.IntervalHours, settings.IntervalMinutes) == (Settings.Mode, Settings.IntervalHours, Settings.IntervalMinutes);
            bool isSameScreen = (settings.KeepDisplayOn, settings.AllowDisplayOffWhileLocked) == (Settings.KeepDisplayOn, Settings.AllowDisplayOffWhileLocked);
            Settings = settings;

            if (isSameTime && !isSameScreen)
            {
                // The time that is left goes on.
                ReapplyAwakeState();
            }
            else
            {
                ProcessSettings();
            }

            return true;
        }

        private static void SaveSettings()
        {
            if (_isUsingPowerToysConfig)
            {
                SettingsFile.Write(Settings);
            }
        }

        private static void OnTimeIsUp()
        {
            if (!_isUsingPowerToysConfig)
            {
                MessageLoop.Stop("the time is up");
            }
            else if (!ReadSettings())
            {
                Logger.LogInfo("The time is up.");
                SetPassiveKeepAwake();
                SaveSettings();
            }
        }

        internal static void SetModeShellIcon()
        {
            string iconText;
            Icon icon;

            switch (Settings.Mode)
            {
                case AwakeMode.INDEFINITE:
                    string pidLine = IsBoundByUser ? $"\nPID: {BoundProcessId}" : string.Empty;
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_TEXT_INDEFINITE}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}{pidLine}";
                    icon = TrayHelper.IndefiniteIcon;
                    break;

                case AwakeMode.EXPIRABLE:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_UNTIL} {Settings.ExpirationDateTime:M}, {Settings.ExpirationDateTime:t}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}";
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

        private static string GetReason() => Settings.Mode switch
        {
            AwakeMode.TIMED => Resources.AWAKE_KEEP_ON_INTERVAL,
            AwakeMode.EXPIRABLE => Resources.AWAKE_KEEP_UNTIL_EXPIRATION,
            _ => Resources.AWAKE_KEEP_INDEFINITELY + (IsBoundByUser ? $" (PID: {BoundProcessId})" : null),
        };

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
    }
}
