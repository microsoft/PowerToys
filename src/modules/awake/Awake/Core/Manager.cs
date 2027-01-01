// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Powrprof;
using Awake.Properties;
using Awake.Telemetry;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.Win32;

using static Awake.Core.Native.Constants;

namespace Awake.Core
{
    /// <summary>
    /// Keeps the computer awake the way the settings say, and stops when it is time.
    /// </summary>
    internal static class Manager
    {
        internal const uint TimerId = 1;

        // The tooltip counts the seconds only while somebody looks at it, or until the warning before an end action is shown.
        private const double IdleRefreshMilliseconds = 60_000;

        // The processes of chosen apps that do not count, because users have chosen something else while they ran.
        private static readonly HashSet<int> SkippedApps = [];

        private static bool _isUsingPowerToysConfig;
        private static bool _isTrackingSession;
        private static bool _isScreenLocked;

        // On the clock of Stopwatch: nobody can set it, and it goes on while the computer sleeps.
        private static long _timedEnd;

        // The time there was at the beginning.
        private static TimeSpan? _total;

        // What the last notification said will happen.
        private static AwakeEndAction _announcedAction;

        /// <summary>
        /// Gets the settings in effect. Awake keeps them in the settings file of PowerToys only when it was started that way.
        /// </summary>
        internal static AwakeProperties Settings { get; private set; } = new();

        /// <summary>
        /// Gets the app that Awake keeps the computer awake for, or null.
        /// </summary>
        internal static RunningApp? App { get; private set; }

        internal static bool IsOn => Settings.Mode != AwakeMode.PASSIVE;

        internal static bool IsPaused { get; private set; }

        internal static bool IsWorking => IsOn && !IsPaused;

        /// <summary>
        /// Gets a value indicating whether the computer can overheat in a bag while Awake is on. It is on battery power
        /// there, so all is well if it may sleep then.
        /// </summary>
        internal static bool CanOverheat => Settings.KeepAwakeWithLidClosed && !Settings.AllowSleepOnBattery && Lid.CanIgnore;

        /// <summary>
        /// Gets or sets the process Awake exits with, or 0.
        /// </summary>
        internal static int BoundProcessId { get; set; }

        /// <summary>
        /// Gets a value indicating whether PowerToys started Awake. It then ends Awake as well.
        /// </summary>
        internal static bool IsOwnedByPowerToys => _isUsingPowerToysConfig && BoundProcessId != 0;

        internal static bool IsBoundByUser => BoundProcessId != 0 && !_isUsingPowerToysConfig;

        /// <summary>
        /// Gets what turns Awake on when users do not say for how long.
        /// </summary>
        internal static TrayCommands StartCommand => GroupPolicy.IsIndefiniteModeAllowed ? TrayCommands.TC_MODE_INDEFINITE : TrayCommands.TC_TIME;

        /// <summary>
        /// Gets what users can choose at the moment, in groups.
        /// </summary>
        internal static Choice[][] Choices
        {
            get
            {
                bool isTimed = Settings.Mode == AwakeMode.TIMED;
                uint minutes = (Settings.IntervalHours * 60) + Settings.IntervalMinutes;
                IEnumerable<Choice> intervals = TrayTimes.Select((time, index) => new Choice(TrayCommands.TC_TIME + (uint)index, time.Key, isTimed && ToMinutes(time.Value) == minutes));

                // The next full hours. One that is only minutes away is of no use.
                bool isExpirable = Settings.Mode == AwakeMode.EXPIRABLE;
                DateTime now = DateTime.Now.AddMinutes(5);
                IEnumerable<DateTime> hours = Enumerable.Range(now.Hour + 1, 12).Select(hour => now.Date.AddHours(hour));
                IEnumerable<Choice> ends = hours.Select(end => new Choice(TrayCommands.TC_UNTIL + (uint)end.Hour, $"{end:t}", isExpirable && end == Settings.ExpirationDateTime.LocalDateTime));

                Choice[] modes =
                [
                    new(TrayCommands.TC_MODE_TIMED, Resources.AWAKE_KEEP_ON_INTERVAL, isTimed, Choices: [.. intervals]),
                    new(TrayCommands.TC_MODE_EXPIRABLE, Resources.AWAKE_KEEP_UNTIL_EXPIRATION, isExpirable, Choices: [.. ends]),
                    new(TrayCommands.TC_MODE_INDEFINITE, Resources.AWAKE_KEEP_INDEFINITELY, Settings.Mode == AwakeMode.INDEFINITE, GroupPolicy.IsIndefiniteModeAllowed),
                    new(TrayCommands.TC_MODE_PASSIVE, Resources.AWAKE_OFF, !IsOn),
                ];

                List<Choice> options =
                [
                    new(TrayCommands.TC_DISPLAY_SETTING, Resources.AWAKE_KEEP_SCREEN_ON, KeepsScreenOn, IsOn && GroupPolicy.IsKeepScreenOnAllowed),
                    new(TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED, Resources.AWAKE_ALLOW_DISPLAY_OFF_LOCKED, Settings.AllowDisplayOffWhileLocked, IsOn && KeepsScreenOn),
                ];

                List<Choice> commands = [new(TrayCommands.TC_TURN_SCREEN_OFF, Resources.AWAKE_TURN_SCREEN_OFF, IsEnabled: IsWorking)];

                if (_isUsingPowerToysConfig)
                {
                    IEnumerable<Choice> actions = EndActions.Select((text, action) => new Choice(TrayCommands.TC_END_ACTION + 1 + (uint)action, text, (int)Settings.EndAction == action));
                    options.Insert(0, new(TrayCommands.TC_END_ACTION, Resources.AWAKE_WHEN_DONE, Choices: [.. actions]));

                    if (HasBattery())
                    {
                        options.Add(new(TrayCommands.TC_ALLOW_SLEEP_ON_BATTERY, Resources.AWAKE_ALLOW_SLEEP_ON_BATTERY, Settings.AllowSleepOnBattery));
                    }

                    if (Lid.CanIgnore)
                    {
                        options.Add(new(TrayCommands.TC_KEEP_AWAKE_LID_CLOSED, Resources.AWAKE_KEEP_AWAKE_LID_CLOSED, Settings.KeepAwakeWithLidClosed));
                    }

                    options.Add(new(TrayCommands.TC_OFF_AT_RESTART, Resources.AWAKE_OFF_AT_RESTART, Settings.TurnOffAtRestart));
                    commands.Add(new(TrayCommands.TC_SETTINGS, Resources.AWAKE_SETTINGS));
                }

                if (!IsOwnedByPowerToys)
                {
                    commands.Add(new(TrayCommands.TC_EXIT, Resources.AWAKE_EXIT));
                }

                return [modes, [.. options], [.. commands]];
            }
        }

        /// <summary>
        /// Gets how things stand, such as the time that is left.
        /// </summary>
        internal static string State
        {
            get
            {
                string state = Settings.Mode switch
                {
                    AwakeMode.INDEFINITE => Resources.AWAKE_TRAY_TEXT_INDEFINITE,
                    AwakeMode.TIMED => AddEndAction($"{FormatTime(Remaining!.Value)} {Resources.AWAKE_TRAY_REMAINING}"),
                    AwakeMode.EXPIRABLE => AddEndAction(FormatEnd(Settings.ExpirationDateTime)),
                    AwakeMode.APP => AddEndAction(Format(Resources.AWAKE_WHILE_APP_RUNS, App!.Name)),
                    _ when NextStart is DateTimeOffset start => $"{Resources.AWAKE_SCREEN_OFF} ({FormatEnd(start)})",
                    _ => Resources.AWAKE_SCREEN_OFF,
                };

                return IsPaused ? $"{state} ({Resources.AWAKE_SLEEP_ALLOWED_ON_BATTERY})" : state;
            }
        }

        /// <summary>
        /// Gets the time that is left, or null when Awake does not stop by itself.
        /// </summary>
        internal static TimeSpan? Remaining => Settings.Mode switch
        {
            AwakeMode.TIMED => Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), _timedEnd),
            AwakeMode.EXPIRABLE => Settings.ExpirationDateTime - DateTimeOffset.Now,
            _ => null,
        };

        /// <summary>
        /// Gets when the schedule turns Awake on, or null when it does not or Awake is on already.
        /// </summary>
        internal static DateTimeOffset? NextStart => IsOn ? null : Schedule.GetNext(Settings, DateTimeOffset.Now)?.Start;

        /// <summary>
        /// Gets how much of the time is left, from 1 to 0.
        /// </summary>
        internal static double? RemainingShare => Remaining / _total;

        /// <summary>
        /// Gets what the computer does at the end. That is nothing if the schedule goes on then.
        /// </summary>
        internal static AwakeEndAction EndAction => GetEndAction(Settings.Mode == AwakeMode.EXPIRABLE ? Settings.ExpirationDateTime : DateTimeOffset.Now + Remaining);

        private static bool KeepsScreenOn => Settings.KeepDisplayOn && GroupPolicy.IsKeepScreenOnAllowed;

        // In the order of AwakeEndAction.
        private static string[] EndActions =>
        [
            Resources.AWAKE_END_ACTION_NONE,
            Resources.AWAKE_END_ACTION_SIGN_OUT,
            Resources.AWAKE_END_ACTION_SLEEP,
            Resources.AWAKE_END_ACTION_SHUT_DOWN,
            Resources.AWAKE_END_ACTION_RESTART,
        ];

        // In seconds by name.
        private static Dictionary<string, uint> TrayTimes => Settings.CustomTrayTimes.Count > 0 ? Settings.CustomTrayTimes : GetDefaultTrayOptions();

        // What happens within a minute.
        private static AwakeEndAction DueAction => IsEndNear(Remaining) ? EndAction : AwakeEndAction.NONE;

        /// <summary>
        /// Does what the settings file says, now and whenever it changes.
        /// </summary>
        internal static void UsePowerToysConfig()
        {
            _isUsingPowerToysConfig = true;
            SettingsFile.Watch(() => ReadSettings());
            Settings = SettingsFile.Read() ?? Settings;

            if (IsFirstStartInSession() && Settings.TurnOffAtRestart)
            {
                SetPassiveKeepAwake();
                SaveSettings();
            }
            else
            {
                ProcessSettings();
            }
        }

        internal static string FormatEnd(DateTimeOffset end) => $"{Resources.AWAKE_TRAY_UNTIL} {end.LocalDateTime:M}, {end.LocalDateTime:t}";

        internal static void SetIndefiniteKeepAwake()
        {
            SetMode(AwakeMode.INDEFINITE);
            PowerToysTelemetry.Log.WriteEvent(new AwakeIndefinitelyKeepAwakeEvent());
        }

        /// <summary>
        /// Keeps the computer awake for an interval, which may have begun earlier.
        /// </summary>
        internal static void SetTimedKeepAwake(uint seconds, DateTimeOffset? start = null)
        {
            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset begin = start < now ? start.Value : now;
            TimeSpan remaining = begin.AddSeconds(seconds) - now;

            (Settings.IntervalHours, Settings.IntervalMinutes) = Math.DivRem(ToMinutes(seconds), 60);
            Settings.IntervalStartDateTime = begin;
            _timedEnd = Stopwatch.GetTimestamp() + (long)(remaining.TotalSeconds * Stopwatch.Frequency);
            SetMode(AwakeMode.TIMED);
            PowerToysTelemetry.Log.WriteEvent(new AwakeTimedKeepAwakeEvent());
        }

        internal static void SetExpirableKeepAwake(DateTimeOffset expireAt)
        {
            Settings.ExpirationDateTime = expireAt;
            SetMode(AwakeMode.EXPIRABLE);
            PowerToysTelemetry.Log.WriteEvent(new AwakeExpirableKeepAwakeEvent());
        }

        /// <summary>
        /// Keeps the computer awake until the app ends that was chosen in the flyout.
        /// </summary>
        internal static void ChooseApp(RunningApp app)
        {
            ReadSettings();
            SkipAutomatic();
            SetAppKeepAwake(app);
            SaveSettings();
        }

        internal static void Toggle() => OnTrayCommand(IsOn ? TrayCommands.TC_MODE_PASSIVE : StartCommand);

        /// <summary>
        /// Does what was chosen in the menu, or what the command line says. That has a value: the seconds, or the end in Unix time.
        /// </summary>
        internal static void OnTrayCommand(TrayCommands command, long value = 0)
        {
            // Another program may have changed the settings just before.
            ReadSettings();
            bool couldOverheat = CanOverheat;

            if (command is TrayCommands.TC_MODE_PASSIVE or TrayCommands.TC_MODE_INDEFINITE or TrayCommands.TC_MODE_EXPIRABLE or TrayCommands.TC_MODE_TIMED or >= TrayCommands.TC_TIME)
            {
                SkipAutomatic();
            }

            switch (command)
            {
                case TrayCommands.TC_EXIT:
                    MessageLoop.Stop("chosen in the menu");
                    return;

                case TrayCommands.TC_SETTINGS:
                    Process.Start(Path.Combine(AppContext.BaseDirectory, "PowerToys.exe"), "--open-settings=" + Constants.AppName);
                    return;

                case TrayCommands.TC_SHORTCUT:
                    TrayIcon.Select();
                    return;

                case TrayCommands.TC_TURN_SCREEN_OFF:
                    Screen.TurnOff();
                    return;

                case TrayCommands.TC_DISPLAY_SETTING:
                    Settings.KeepDisplayOn = !Settings.KeepDisplayOn;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_DISPLAY_ON or TrayCommands.TC_DISPLAY_OFF:
                    Settings.KeepDisplayOn = command == TrayCommands.TC_DISPLAY_ON;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED:
                    Settings.AllowDisplayOffWhileLocked = !Settings.AllowDisplayOffWhileLocked;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_ALLOW_SLEEP_ON_BATTERY:
                    Settings.AllowSleepOnBattery = !Settings.AllowSleepOnBattery;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_KEEP_AWAKE_LID_CLOSED:
                    Settings.KeepAwakeWithLidClosed = !Settings.KeepAwakeWithLidClosed;
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_OFF_AT_RESTART:
                    Settings.TurnOffAtRestart = !Settings.TurnOffAtRestart;
                    ReapplyAwakeState();
                    break;

                case > TrayCommands.TC_END_ACTION and < TrayCommands.TC_EXIT:
                    Settings.EndAction = (AwakeEndAction)(command - TrayCommands.TC_END_ACTION - 1);
                    ReapplyAwakeState();
                    break;

                case TrayCommands.TC_MODE_INDEFINITE:
                    SetIndefiniteKeepAwake();
                    break;

                case TrayCommands.TC_MODE_PASSIVE:
                    SetPassiveKeepAwake();
                    break;

                case TrayCommands.TC_MODE_TIMED:
                    SetTimedKeepAwake((uint)value);
                    break;

                case TrayCommands.TC_MODE_EXPIRABLE:
                    SetExpirableKeepAwake(DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime());
                    break;

                case >= TrayCommands.TC_UNTIL:
                    SetExpirableKeepAwake(GetNext(TimeSpan.FromHours(command - TrayCommands.TC_UNTIL), DateTimeOffset.Now));
                    break;

                default:
                    SetTimedKeepAwake(TrayTimes.Values.ElementAt((int)(command - TrayCommands.TC_TIME)));
                    break;
            }

            SaveSettings();

            if (CanOverheat != couldOverheat && _announcedAction == AwakeEndAction.NONE)
            {
                // The menu has no room for a warning.
                bool isNeeded = CanOverheat && !(Flyout.IsOpen && FlyoutPages.HasWarning);
                TrayIcon.ShowNotification(isNeeded ? Resources.AWAKE_LID_RISK : string.Empty, isNeeded ? Resources.AWAKE_LID_ADVICE : string.Empty, NIIF_WARNING);
            }
        }

        /// <summary>
        /// Cancels what a notification has announced. The one about the lid leads to the settings.
        /// </summary>
        internal static void OnNotificationSelected() =>
            OnTrayCommand(_announcedAction == AwakeEndAction.NONE ? TrayCommands.TC_SETTINGS : TrayCommands.TC_MODE_PASSIVE);

        internal static void OnScreenLocked(bool isLocked)
        {
            _isScreenLocked = isLocked;
            ReapplyAwakeState();
        }

        /// <summary>
        /// Follows the clock. The computer may also be in another time zone now.
        /// </summary>
        internal static void OnTimeChanged()
        {
            DateTimeOffset? end = Schedule.GetEnd(Settings, DateTimeOffset.Now);
            TimeZoneInfo.ClearCachedData();

            if (Settings.Mode == AwakeMode.EXPIRABLE && Settings.ExpirationDateTime == end && end != Schedule.GetEnd(Settings, DateTimeOffset.Now))
            {
                // The schedule goes by the new time zone.
                SetPassiveKeepAwake();
                SaveSettings();
            }
            else
            {
                Tick();
            }
        }

        /// <summary>
        /// Asks Windows for what the settings say. Windows drops the request when somebody puts the
        /// computer to sleep, and may do so on battery power.
        /// </summary>
        internal static void ReapplyAwakeState()
        {
            IsPaused = Settings.AllowSleepOnBattery && IsOn && IsOnBattery();

            if (IsWorking && !PowerRequest.Set($"{Constants.FullAppName}: {GetReason()}", IsDisplayRequired(KeepsScreenOn, Settings.AllowDisplayOffWhileLocked, _isScreenLocked)))
            {
                Logger.LogError($"Windows refused to keep the computer awake. Error code: {Marshal.GetLastPInvokeError()}");
                Settings.Mode = AwakeMode.PASSIVE;
                SetApp(null);
                SkipAutomatic();
            }

            if (!IsWorking)
            {
                PowerRequest.Clear();
            }

            // Windows acts on a closed lid as soon as the computer is unplugged.
            Lid.Ignore(IsWorking && Settings.KeepAwakeWithLidClosed, onBattery: !Settings.AllowSleepOnBattery);
            Tick();

            // Whether the screen is locked matters only while Awake keeps it on.
            if (KeepsScreenOn && !_isTrackingSession)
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

            // A chosen app that runs puts off what the computer does at the end, so there is nothing to announce yet.
            if ((!IsOn && TryTurnOnAutomatically()) || (DueAction != AwakeEndAction.NONE && _announcedAction == AwakeEndAction.NONE && TryWaitForChosenApp()))
            {
                return;
            }

            double? wait = null;

            if (remaining is TimeSpan time)
            {
                wait = time.TotalMilliseconds % (TrayIcon.IsTooltipOpen || ConsoleView.IsOpen || Flyout.IsOpen || DueAction != _announcedAction ? 1000 : IdleRefreshMilliseconds);
            }
            else if (Flyout.IsOpen)
            {
                // What it says about the time that is being chosen depends on the clock.
                wait = 1000;
            }
            else if (!IsOn)
            {
                // Nothing tells Awake when an app starts, so it looks for the chosen ones once a minute.
                wait = (NextStart - DateTimeOffset.Now)?.TotalMilliseconds;
                wait = Settings.Apps.Count > 0 && GroupPolicy.IsIndefiniteModeAllowed ? Math.Min(wait ?? double.MaxValue, IdleRefreshMilliseconds) : wait;
            }

            if (wait is double milliseconds)
            {
                Bridge.SetTimer(MessageLoop.Window, TimerId, (uint)milliseconds + 1, 0);
            }
            else
            {
                Bridge.KillTimer(MessageLoop.Window, TimerId);
            }

            ShowState();
        }

        /// <summary>
        /// Lets the computer sleep again, before Awake exits.
        /// </summary>
        internal static void Stop()
        {
            PowerRequest.Clear();
            Lid.Ignore(false);
            TrayIcon.Remove();
            PowerToysTelemetry.Log.WriteEvent(new AwakeNoKeepAwakeEvent());

            if (_isTrackingSession)
            {
                Bridge.WTSUnRegisterSessionNotification(MessageLoop.Window);
            }
        }

        internal static bool IsDisplayRequired(bool keepDisplayOn, bool allowDisplayOffWhileLocked, bool isScreenLocked) =>
            keepDisplayOn && !(isScreenLocked && allowDisplayOffWhileLocked);

        /// <summary>
        /// Gets when it is this time of the day, today or tomorrow.
        /// </summary>
        internal static DateTimeOffset GetNext(TimeSpan timeOfDay, DateTimeOffset now)
        {
            DateTime local = now.LocalDateTime, today = local.Date + timeOfDay;
            return new DateTimeOffset(today > local ? today : today.AddDays(1));
        }

        /// <summary>
        /// Gets what the computer does at this end. Users who choose it now skip the scheduled time that has begun.
        /// </summary>
        internal static AwakeEndAction GetEndAction(DateTimeOffset? end, DateTimeOffset? skipped = null) =>
            end != null && Schedule.GetEnd(Settings, end.Value) is DateTimeOffset scheduled && scheduled != skipped ? AwakeEndAction.NONE : Settings.EndAction;

        /// <summary>
        /// Gets whether users have chosen something else in the settings. They cannot choose the mode for an app there,
        /// but the file still has it in the minute after the app has ended.
        /// </summary>
        internal static bool IsNewChoice(AwakeProperties settings, AwakeProperties previous) =>
            (settings.Mode != previous.Mode && settings.Mode != AwakeMode.APP)
            || (settings.Mode == AwakeMode.EXPIRABLE && settings.ExpirationDateTime != previous.ExpirationDateTime)
            || (settings.Mode == AwakeMode.TIMED && (settings.IntervalHours, settings.IntervalMinutes) != (previous.IntervalHours, previous.IntervalMinutes));

        /// <summary>
        /// Gets whether the end comes within a minute or came just now, and not while the computer slept.
        /// </summary>
        internal static bool IsEndNear(TimeSpan? remaining) =>
            remaining <= TimeSpan.FromMinutes(1) && remaining > TimeSpan.FromSeconds(-10);

        internal static string FormatTime(TimeSpan time) =>
            time.TotalHours < 1 ? $"{time:m\\:ss}" : $"{(int)time.TotalHours}:{time:mm\\:ss}";

        internal static string Format(string text, object value) => string.Format(CultureInfo.InvariantCulture, text, value);

        internal static string AddEndAction(string end) => EndAction switch
        {
            AwakeEndAction.SIGN_OUT => $"{end}, {Resources.AWAKE_THEN_SIGN_OUT}",
            AwakeEndAction.SLEEP => $"{end}, {Resources.AWAKE_THEN_SLEEP}",
            AwakeEndAction.SHUT_DOWN => $"{end}, {Resources.AWAKE_THEN_SHUT_DOWN}",
            AwakeEndAction.RESTART => $"{end}, {Resources.AWAKE_THEN_RESTART}",
            _ => end,
        };

        /// <summary>
        /// Gets the picture for the tray icon while Awake is on. Its badge is gold if the screen stays on as well.
        /// </summary>
        internal static string GetImage(AwakeMode mode, bool keepsScreenOn)
        {
            string image = mode switch
            {
                AwakeMode.TIMED => "timed",
                AwakeMode.EXPIRABLE => "expirable",
                _ => "indefinite",
            };

            return keepsScreenOn ? $"{image}-screen-on" : image;
        }

        private static bool IsOnBattery() => Bridge.GetSystemPowerStatus(out SystemPowerStatus power) && power.AcLineStatus == AC_LINE_OFFLINE;

        private static bool HasBattery() => Bridge.GetSystemPowerStatus(out SystemPowerStatus power) && (power.BatteryFlag & BATTERY_FLAG_NO_BATTERY) == 0;

        // Only the first call in a session returns true: Windows deletes a volatile key when the user signs out.
        private static bool IsFirstStartInSession()
        {
            const string Session = "AwakeSession";
            using RegistryKey powerToys = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\PowerToys");
            using RegistryKey? session = powerToys.OpenSubKey(Session);

            if (session != null)
            {
                return false;
            }

            powerToys.CreateSubKey(Session, true, RegistryOptions.Volatile).Dispose();
            return true;
        }

        // The settings have no seconds, so a started minute counts as a whole one.
        private static uint ToMinutes(uint seconds) => (uint)Math.Ceiling(seconds / 60.0);

        private static void SetPassiveKeepAwake()
        {
            // Checked first, because the computer could fall asleep in between.
            if (TryTurnOnAutomatically())
            {
                return;
            }

            PowerToysTelemetry.Log.WriteEvent(new AwakeNoKeepAwakeEvent());
            SetMode(AwakeMode.PASSIVE);
        }

        private static void SetAppKeepAwake(RunningApp app)
        {
            SetMode(AwakeMode.APP, app);
            PowerToysTelemetry.Log.WriteEvent(new AwakeIndefinitelyKeepAwakeEvent());
        }

        private static void SetMode(AwakeMode mode, RunningApp? app = null)
        {
            SetApp(app);
            Settings.Mode = mode;
            Settings.IntervalStartDateTime = mode == AwakeMode.TIMED ? Settings.IntervalStartDateTime : null;
            _total = Remaining + (DateTimeOffset.Now - Settings.IntervalStartDateTime ?? TimeSpan.Zero);
            ReapplyAwakeState();
            Logger.LogInfo($"Mode: {Settings.Mode}, ends in: {Remaining?.ToString() ?? "-"}, screen kept on: {KeepsScreenOn}");
        }

        private static void OnAppEnded()
        {
            if (!_isUsingPowerToysConfig)
            {
                MessageLoop.Stop("the app has ended");
            }
            else if (!ReadSettings())
            {
                Logger.LogInfo("The app has ended.");

                if (Settings.EndAction == AwakeEndAction.NONE)
                {
                    SetPassiveKeepAwake();
                    SaveSettings();
                }
                else if (!TryTurnOnAutomatically())
                {
                    // Leaves a minute to cancel, as at any other end. The file does not say so, because Windows may
                    // have closed the app to restart, and then nothing is left to do.
                    Settings.ExpirationDateTime = DateTimeOffset.Now.AddMinutes(1);
                    SetMode(AwakeMode.EXPIRABLE);
                }
            }
        }

        private static void SetApp(RunningApp? app)
        {
            if (App != null)
            {
                MessageLoop.StopWaitingFor(App.Process);
                App.Dispose();
            }

            App = app;

            if (app != null)
            {
                MessageLoop.WaitFor(app.Process, OnAppEnded);
            }
        }

        // Does what the schedule says, or else keeps the computer awake for a chosen app. Returns false if there is no reason to.
        private static bool TryTurnOnAutomatically()
        {
            if (Schedule.GetEnd(Settings, DateTimeOffset.Now) is not DateTimeOffset end)
            {
                return TryWaitForChosenApp();
            }

            Logger.LogInfo("The schedule begins.");
            SetExpirableKeepAwake(end);
            SaveSettings();
            return true;
        }

        private static bool TryWaitForChosenApp()
        {
            int[][] apps = GroupPolicy.IsIndefiniteModeAllowed ? [.. Settings.Apps.Select(RunningApps.Find)] : [];

            // Windows gives their numbers to other processes later.
            SkippedApps.IntersectWith(apps.SelectMany(processes => processes));

            // An app may start more processes while it runs, as browsers do for each tab.
            foreach (int[] processes in apps.Where(SkippedApps.Overlaps))
            {
                SkippedApps.UnionWith(processes);
            }

            if (apps.SelectMany(processes => processes).Except(SkippedApps).Select(process => RunningApps.Open(process)).FirstOrDefault(app => app != null) is not RunningApp app)
            {
                return false;
            }

            Logger.LogInfo($"{app.FileName} runs.");
            SetAppKeepAwake(app);
            SaveSettings();
            return true;
        }

        // What users choose counts more, until the scheduled time that has begun is over and the chosen apps that run have ended.
        private static void SkipAutomatic()
        {
            Settings.ScheduleSkippedUntil = Schedule.GetEnd(Settings, DateTimeOffset.Now) ?? Settings.ScheduleSkippedUntil;
            SkippedApps.UnionWith(Settings.Apps.SelectMany(RunningApps.Find));
        }

        private static void ProcessSettings(AwakeProperties? previous = null)
        {
            (AwakeMode, DateTimeOffset?, DateTimeOffset?) saved = (Settings.Mode, Settings.IntervalStartDateTime, Settings.ScheduleSkippedUntil);

            if (previous != null)
            {
                // Only Awake changes this. What others write may be older.
                Settings.ScheduleSkippedUntil = previous.ScheduleSkippedUntil;

                DateTimeOffset now = DateTimeOffset.Now;

                if (Schedule.GetEnd(Settings, now, withSkipped: true) != Schedule.GetEnd(previous, now, withSkipped: true))
                {
                    // The new schedule decides, also about what the old one has begun.
                    Settings.ScheduleSkippedUntil = null;
                    Settings.Mode = Settings.Mode == AwakeMode.EXPIRABLE && Settings.ExpirationDateTime == Schedule.GetEnd(previous, now) ? AwakeMode.PASSIVE : Settings.Mode;
                }
                else if (IsNewChoice(Settings, previous))
                {
                    SkipAutomatic();
                }

                if (Settings.Mode == AwakeMode.APP && previous.Apps.Except(Settings.Apps).Contains(App?.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    Settings.Mode = AwakeMode.PASSIVE;
                }
            }

            switch (Settings.Mode)
            {
                case AwakeMode.INDEFINITE when GroupPolicy.IsIndefiniteModeAllowed:
                    SetIndefiniteKeepAwake();
                    break;

                case AwakeMode.TIMED:
                    SetTimedKeepAwake((Settings.IntervalHours * 3600) + (Settings.IntervalMinutes * 60), Settings.IntervalStartDateTime);
                    break;

                case AwakeMode.EXPIRABLE when previous?.Mode == AwakeMode.EXPIRABLE && Settings.ExpirationDateTime == previous.ExpirationDateTime:
                case AwakeMode.APP when App != null:
                    // Something else has changed.
                    ReapplyAwakeState();
                    break;

                case AwakeMode.EXPIRABLE:
                    SetExpirableKeepAwake(Settings.ExpirationDateTime);
                    break;

                default:
                    SetPassiveKeepAwake();
                    break;
            }

            // Not everybody who changes the file knows about the start, and nobody else knows the app.
            if ((Settings.Mode, Settings.IntervalStartDateTime, Settings.ScheduleSkippedUntil) != saved)
            {
                SaveSettings();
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
            AwakeProperties previous = Settings;
            Settings = settings;
            ProcessSettings(previous);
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
                AwakeEndAction action = IsEndNear(Remaining) ? _announcedAction : AwakeEndAction.NONE;
                Logger.LogInfo($"The time is up. Action: {action}");
                SetPassiveKeepAwake();
                SaveSettings();

                // A chosen app may still run.
                if (!IsOn)
                {
                    Run(action);
                }
            }
        }

        private static void Run(AwakeEndAction action)
        {
            switch (action)
            {
                case AwakeEndAction.SIGN_OUT:
                    Shutdown("/l");
                    break;

                case AwakeEndAction.SLEEP:
                    Bridge.GetPwrCapabilities(out SystemPowerCapabilities power);

                    if (power.AoAc)
                    {
                        // Computers with Modern Standby sleep when the screen is off.
                        Screen.TurnOff();
                    }
                    else if (!Bridge.SetSuspendState(false, false, false))
                    {
                        Logger.LogError($"Windows refused to sleep. Error code: {Marshal.GetLastPInvokeError()}");
                    }

                    break;

                case AwakeEndAction.SHUT_DOWN:
                    Shutdown("/s /hybrid /t 0");
                    break;

                case AwakeEndAction.RESTART:
                    Shutdown("/g /t 0");
                    break;
            }

            static void Shutdown(string arguments) =>
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true });
        }

        private static void ShowState()
        {
            string image = IsWorking ? GetImage(Settings.Mode, KeepsScreenOn) : "disabled";
            string tooltip = $"{Constants.FullAppName}\n{State}";

            if (IsWorking)
            {
                tooltip += $"\n{Resources.AWAKE_TRAY_DISPLAY}: {(KeepsScreenOn ? Resources.AWAKE_SCREEN_ON : Resources.AWAKE_SCREEN_OFF)}";
            }

            if (IsBoundByUser)
            {
                tooltip += $"\nPID: {BoundProcessId}";
            }

            // Only an icon that is there can show a notification.
            AwakeEndAction action = DueAction;
            TrayIcon.Update(Settings.ShowTrayIcon || action != AwakeEndAction.NONE, image, tooltip);

            if (action != _announcedAction)
            {
                bool isShown = TrayIcon.ShowNotification(State, action == AwakeEndAction.NONE ? string.Empty : Resources.AWAKE_SELECT_TO_CANCEL);
                _announcedAction = isShown ? action : AwakeEndAction.NONE;
            }

            if (ConsoleView.IsOpen)
            {
                ConsoleView.Draw();
            }

            if (Flyout.IsOpen)
            {
                Flyout.Refresh();
            }
        }

        private static string GetReason()
        {
            string reason = Settings.Mode switch
            {
                AwakeMode.TIMED => Resources.AWAKE_KEEP_ON_INTERVAL,
                AwakeMode.EXPIRABLE => Resources.AWAKE_KEEP_UNTIL_EXPIRATION,
                AwakeMode.APP => State,
                _ => Resources.AWAKE_KEEP_INDEFINITELY,
            };

            return IsBoundByUser ? $"{reason} (PID: {BoundProcessId})" : reason;
        }

        private static Dictionary<string, uint> GetDefaultTrayOptions()
        {
            return new()
            {
                [Format(Resources.AWAKE_MINUTES, 30)] = 1800,
                [Format(Resources.AWAKE_HOUR, 1)] = 3600,
                [Format(Resources.AWAKE_HOURS, 2)] = 7200,
            };
        }
    }
}
