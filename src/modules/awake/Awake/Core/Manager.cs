// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Settings;
using Awake.Properties;
using Awake.Telemetry;

namespace Awake.Core
{
    /// <summary>
    /// Keeps the computer awake: holds the mode Awake is in, asks Windows for what that mode
    /// needs, and ends timed and expirable keep-awakes when they are due.
    /// </summary>
    /// <remarks>
    /// Everything here runs on the main thread, the thread that owns the message window. The
    /// timers are timers of that window, so while Awake waits for one, none of its threads runs.
    /// </remarks>
    internal static class Manager
    {
        // How often the remaining time in the tooltip is brought up to date while nobody is
        // looking at it. While somebody is, it changes every second.
        private const uint IdleTooltipRefreshMilliseconds = 10_000;

        // The tooltip is kept current for this long after the pointer was last over the icon or
        // the tooltip closed, so that a pointer that wanders off and back does not see old text.
        private const long HoverLingerMilliseconds = 3_000;

        // Should the notice that the tooltip closed never arrive, stop treating it as open.
        private const long TooltipOpenLimitMilliseconds = 5 * 60 * 1000;

        // A timer is never set for longer than this. When it fires early the remaining time is
        // looked at again, which also covers everything that can make a clock jump.
        private const long LongestTimerMilliseconds = 60 * 60 * 1000;

        // A wait longer than this ends a little early and may be batched with other wake-ups of
        // the system; what is left is then waited out precisely.
        private const long PreciseTimerMilliseconds = 60_000;

        private static bool _modeApplied;
        private static bool _isDisplayOn;
        private static bool _isScreenLocked;
        private static bool _allowDisplayOffWhileLocked = true;
        private static uint _processId;
        private static DateTimeOffset _expireAt;

        // When a timed keep-awake ends, on the clock of Environment.TickCount64. That clock keeps
        // counting while the computer sleeps and is not affected by the time being set.
        private static long _timedDeadline;

        // Whether the tooltip of a timed keep-awake has started to show the remaining time.
        private static bool _countdownShown;

        private static bool _sessionTracked;
        private static bool _tooltipOpen;
        private static long _tooltipWatchedUntil;
        private static bool _exiting;

        internal static bool IsUsingPowerToysConfig { get; set; }

        internal static AwakeMode CurrentOperatingMode { get; private set; }

        /// <summary>
        /// Gets a value indicating whether a timed keep-awake is under way.
        /// </summary>
        internal static bool IsTimedKeepAwakeRunning => _modeApplied && CurrentOperatingMode == AwakeMode.TIMED && GetTimedRemainingMilliseconds() > 0;

        /// <summary>
        /// Gets a value indicating whether it makes a difference to what Awake asks of Windows
        /// that the session is locked. Only then does Awake need to know.
        /// </summary>
        private static bool NeedsSessionState => _modeApplied && CurrentOperatingMode != AwakeMode.PASSIVE && _isDisplayOn && _allowDisplayOffWhileLocked;

        internal static void SetAllowDisplayOffWhileLocked(bool value)
        {
            _allowDisplayOffWhileLocked = value;
        }

        internal static void SetIndefiniteKeepAwake(bool keepDisplayOn = false, uint processId = 0, [CallerMemberName] string callerName = "")
        {
            TelemetryWriter.Write(TelemetryEventKind.IndefiniteKeepAwake);

            Logger.LogInfo("Indefinite keep-awake starting, invoked by " + callerName + "...");

            StopTimers();

            _isDisplayOn = keepDisplayOn;
            _processId = processId;
            CurrentOperatingMode = AwakeMode.INDEFINITE;
            _modeApplied = true;

            ApplyAwakeState();
            SetModeShellIcon();
        }

        internal static void SetExpirableKeepAwake(DateTimeOffset expireAt, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            LogExpirableKeepAwakeRequest(expireAt, keepDisplayOn, callerName);

            StopTimers();

            Logger.LogInfo("Expirable keep-awake starting...");

            if (expireAt.UtcTicks <= DateTime.UtcNow.Ticks)
            {
                // Whatever kept the computer awake until now no longer does, and nothing takes
                // its place.
                PowerRequest.Set(PowerRequestTypes.None, string.Empty);

                Logger.LogError("The specified target date and time is not in the future. Current time: " + DateTimeOffset.Now.ToString(CultureInfo.CurrentCulture) + ", Target time: " + expireAt.ToString(CultureInfo.CurrentCulture));
                return;
            }

            Logger.LogInfo("Starting expirable log for " + expireAt.ToString(CultureInfo.CurrentCulture));

            _isDisplayOn = keepDisplayOn;
            _expireAt = expireAt;
            CurrentOperatingMode = AwakeMode.EXPIRABLE;
            _modeApplied = true;

            ApplyAwakeState();
            SetModeShellIcon();
            ScheduleExpiry();
        }

        internal static void SetTimedKeepAwake(uint seconds, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            LogTimedKeepAwakeRequest(seconds, keepDisplayOn, callerName);

            StopTimers();

            Logger.LogInfo("Timed keep-awake starting...");

            _isDisplayOn = keepDisplayOn;
            _timedDeadline = Environment.TickCount64 + (seconds * 1000L);
            _countdownShown = false;
            CurrentOperatingMode = AwakeMode.TIMED;
            _modeApplied = true;

            ApplyAwakeState();
            SetModeShellIcon();
            ScheduleExpiry();

            // For the first second the tooltip says that a timed keep-awake is on; from then on it
            // shows the time that remains.
            TrayHelper.SetTimer(TimerId.Tooltip, 1000, Native.Constants.TIMERV_DEFAULT_COALESCING);
        }

        /// <summary>
        /// Resets the computer to standard power settings.
        /// </summary>
        internal static void SetPassiveKeepAwake([CallerMemberName] string callerName = "")
        {
            LogPassiveKeepAwakeRequest(callerName);

            StopTimers();

            Logger.LogInfo("Passive keep-awake starting...");

            CurrentOperatingMode = AwakeMode.PASSIVE;
            _modeApplied = true;

            ApplyAwakeState();
            SetModeShellIcon();
        }

        /// <summary>
        /// Records that a timed keep-awake was asked for. Part of <see cref="SetTimedKeepAwake"/>;
        /// on its own for a request that first has to be written to the settings file.
        /// </summary>
        internal static void LogTimedKeepAwakeRequest(uint seconds, bool keepDisplayOn, string callerName)
        {
            Logger.LogInfo("Timed keep-awake invoked by " + callerName + ". Expected runtime: " + seconds + " seconds with display on setting set to " + keepDisplayOn + ".");
            TelemetryWriter.Write(TelemetryEventKind.TimedKeepAwake);
        }

        /// <summary>
        /// Records that the passive mode was asked for. Part of <see cref="SetPassiveKeepAwake"/>;
        /// on its own for a request that first has to be written to the settings file.
        /// </summary>
        internal static void LogPassiveKeepAwakeRequest(string callerName)
        {
            Logger.LogInfo("Operating in passive mode (computer's standard power plan). Invoked by " + callerName + ". No custom keep awake settings enabled.");
            TelemetryWriter.Write(TelemetryEventKind.NoKeepAwake);
        }

        /// <summary>
        /// Changes whether the display is kept on without otherwise touching the keep-awake that
        /// is under way: a timed keep-awake keeps counting down.
        /// </summary>
        internal static void UpdateDisplaySettings(bool keepDisplayOn, bool allowDisplayOffWhileLocked)
        {
            _isDisplayOn = keepDisplayOn;
            _allowDisplayOffWhileLocked = allowDisplayOffWhileLocked;

            ApplyAwakeState();
            SetModeShellIcon();
        }

        /// <summary>
        /// Re-applies the current awake state after a power event.
        /// Called when WM_POWERBROADCAST indicates system wake or power source change: Windows
        /// ends power requests when the user puts the computer to sleep, and on battery power
        /// after a while.
        /// </summary>
        internal static void ReapplyAwakeState()
        {
            if (!_modeApplied || CurrentOperatingMode == AwakeMode.PASSIVE)
            {
                // No need to reapply in passive mode
                return;
            }

            Logger.LogInfo("Power event received. Reapplying awake state for mode: " + GetModeName(CurrentOperatingMode));
            ApplyAwakeState();

            // The computer may have slept through the end of the keep-awake.
            RescheduleTimers();
        }

        /// <summary>
        /// The clock was set. A keep-awake that lasts until a date and time has to look at it again.
        /// </summary>
        internal static void OnTimeChanged()
        {
            if (_modeApplied && CurrentOperatingMode == AwakeMode.EXPIRABLE)
            {
                ScheduleExpiry();
            }
        }

        /// <summary>
        /// The session was locked or unlocked, or changed in another way (WM_WTSSESSION_CHANGE).
        /// </summary>
        internal static void OnSessionChange(int reason)
        {
            _isScreenLocked = SessionStateController.ApplySessionSwitch(reason, _isScreenLocked);
            ReapplyAwakeState();
        }

        /// <summary>
        /// Starts following whether the session is locked, once that makes a difference. Awake
        /// then finds out how things stand and is told about every change.
        /// </summary>
        internal static void TrackSessionStateIfNeeded()
        {
            if (_sessionTracked || !NeedsSessionState || !TrayHelper.TrackSession())
            {
                return;
            }

            _sessionTracked = true;

            // Asked after the notifications are on, so that no change can slip through between
            // the two.
            _isScreenLocked = SessionStateController.InitializeLockState(SessionStateDetector.IsWorkstationLocked);
            if (_isScreenLocked)
            {
                ApplyAwakeState();
            }
        }

        internal static void OnTimer(TimerId timer)
        {
            if (timer == TimerId.Expiry)
            {
                OnExpiryTimer();
            }
            else
            {
                OnTooltipTimer();
            }
        }

        /// <summary>
        /// The pointer moved over the tray icon.
        /// </summary>
        internal static void OnTrayHover()
        {
            WatchTooltip(HoverLingerMilliseconds);
        }

        /// <summary>
        /// The tooltip of the tray icon opened or closed.
        /// </summary>
        internal static void OnTooltipVisibilityChanged(bool open)
        {
            _tooltipOpen = open;
            WatchTooltip(open ? TooltipOpenLimitMilliseconds : HoverLingerMilliseconds);
        }

        internal static void SetModeShellIcon(bool forceAdd = false)
        {
            if (_exiting)
            {
                // The icon is about to be removed.
                return;
            }

            TrayIcon icon = TrayIcon.Default;
            string text = Constants.FullAppName;

            if (_modeApplied)
            {
                switch (CurrentOperatingMode)
                {
                    case AwakeMode.INDEFINITE:
                        text = TrayText.Indefinite(Strings.Get(nameof(Resources.AWAKE_TRAY_TEXT_INDEFINITE)), Strings.Get(nameof(Resources.AWAKE_TRAY_DISPLAY)), GetScreenStateString(), _processId);
                        icon = TrayIcon.Indefinite;
                        break;

                    case AwakeMode.PASSIVE:
                        text = TrayText.Passive(Strings.Get(nameof(Resources.AWAKE_SCREEN_OFF)));
                        icon = TrayIcon.Disabled;
                        break;

                    case AwakeMode.EXPIRABLE:
                        text = TrayText.Expirable(Strings.Get(nameof(Resources.AWAKE_TRAY_UNTIL)), _expireAt, CultureInfo.CurrentCulture, Strings.Get(nameof(Resources.AWAKE_TRAY_DISPLAY)), GetScreenStateString());
                        icon = TrayIcon.Expirable;
                        break;

                    case AwakeMode.TIMED:
                        text = _countdownShown
                            ? TrayText.TimedRemaining(GetTimedRemainingMilliseconds() / 1000, Strings.Get(nameof(Resources.AWAKE_TRAY_REMAINING)), Strings.Get(nameof(Resources.AWAKE_TRAY_DISPLAY)), GetScreenStateString())
                            : TrayText.Timed(Strings.Get(nameof(Resources.AWAKE_TRAY_TEXT_TIMED)), Strings.Get(nameof(Resources.AWAKE_TRAY_DISPLAY)), GetScreenStateString());
                        icon = TrayIcon.Timed;
                        break;
                }
            }

            TrayHelper.SetShellIcon(text, icon, forceAdd);
        }

        /// <summary>
        /// Performs a clean exit from Awake.
        /// </summary>
        /// <param name="exitCode">Exit code to exit with.</param>
        [DoesNotReturn]
        internal static void CompleteExit(int exitCode)
        {
            if (!_exiting)
            {
                _exiting = true;

                // Whatever goes wrong on the way out, Awake still exits.
                try
                {
                    // First of all: an Awake that is started while this one leaves finds the
                    // session free.
                    Program.ReleaseInstanceMutex();

                    SetPassiveKeepAwake();
                    TrayHelper.Close();
                    Program.FinishBeforeExit();
                }
                catch (Exception e)
                {
                    Logger.LogError("Error while exiting: " + e);
                }
            }

            Environment.Exit(exitCode);
        }

        internal static string GetModeName(AwakeMode mode)
        {
            return mode switch
            {
                AwakeMode.PASSIVE => "PASSIVE",
                AwakeMode.INDEFINITE => "INDEFINITE",
                AwakeMode.TIMED => "TIMED",
                AwakeMode.EXPIRABLE => "EXPIRABLE",
                _ => ((int)mode).ToString(CultureInfo.InvariantCulture),
            };
        }

        private static void LogExpirableKeepAwakeRequest(DateTimeOffset expireAt, bool keepDisplayOn, string callerName)
        {
            Logger.LogInfo("Expirable keep-awake invoked by " + callerName + ". Expected expiration date/time: " + expireAt.ToString(CultureInfo.CurrentCulture) + " with display on setting set to " + keepDisplayOn + ".");
            TelemetryWriter.Write(TelemetryEventKind.ExpirableKeepAwake);
        }

        private static string GetScreenStateString()
        {
            return Strings.Get(_isDisplayOn ? nameof(Resources.AWAKE_SCREEN_ON) : nameof(Resources.AWAKE_SCREEN_OFF));
        }

        // Asks Windows for what the current mode needs, and for nothing in the passive mode.
        private static void ApplyAwakeState()
        {
            bool passive = !_modeApplied || CurrentOperatingMode == AwakeMode.PASSIVE;

            PowerRequestTypes types = passive
                ? PowerRequestTypes.None
                : AwakeStateCalculator.ComputeAwakeState(_isDisplayOn, _isScreenLocked, _allowDisplayOffWhileLocked);

            if (!PowerRequest.Set(types, passive ? string.Empty : GetPowerRequestReason()))
            {
                Logger.LogError("Failed to set the power request to " + PowerRequest.Describe(types) + ". Reverting to passive mode.");

                StopTimers();
                CurrentOperatingMode = AwakeMode.PASSIVE;
                PowerRequest.Set(PowerRequestTypes.None, string.Empty);

                if (!IsUsingPowerToysConfig && !_exiting)
                {
                    // Started on its own, Awake is there to keep the computer awake in the one
                    // way it was asked to. It cannot, and says so by how it exits: it would
                    // otherwise sit in the notification area for good, doing nothing. With the
                    // settings of PowerToys it stays, shows that it is off, and can be asked again.
                    Program.Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), 1);
                }

                SetModeShellIcon();
                return;
            }

            if (Program.IsStartupComplete)
            {
                TrackSessionStateIfNeeded();
            }
        }

        // Why Awake keeps the computer awake, for whoever looks at the power requests of the
        // system: the name of the mode as the tray menu has it.
        private static string GetPowerRequestReason()
        {
            string mode = CurrentOperatingMode switch
            {
                AwakeMode.TIMED => nameof(Resources.AWAKE_KEEP_ON_INTERVAL),
                AwakeMode.EXPIRABLE => nameof(Resources.AWAKE_KEEP_UNTIL_EXPIRATION),
                _ => nameof(Resources.AWAKE_KEEP_INDEFINITELY),
            };

            string reason = Constants.FullAppName + ": " + Strings.Get(mode);

            // As in the tooltip: the process an indefinite keep-awake lasts for.
            return CurrentOperatingMode == AwakeMode.INDEFINITE && _processId != 0
                ? reason + " (PID: " + _processId + ")"
                : reason;
        }

        private static void StopTimers()
        {
            TrayHelper.KillTimer(TimerId.Expiry);
            TrayHelper.KillTimer(TimerId.Tooltip);
        }

        private static void RescheduleTimers()
        {
            if (CurrentOperatingMode is AwakeMode.TIMED or AwakeMode.EXPIRABLE)
            {
                ScheduleExpiry();
            }

            if (CurrentOperatingMode == AwakeMode.TIMED && _countdownShown)
            {
                RefreshCountdown();
            }
        }

        private static long GetTimedRemainingMilliseconds()
        {
            return _timedDeadline - Environment.TickCount64;
        }

        private static long GetRemainingMilliseconds()
        {
            return CurrentOperatingMode == AwakeMode.TIMED
                ? GetTimedRemainingMilliseconds()
                : (_expireAt.UtcTicks - DateTime.UtcNow.Ticks) / TimeSpan.TicksPerMillisecond;
        }

        private static void ScheduleExpiry()
        {
            long remaining = GetRemainingMilliseconds();

            if (remaining <= 0)
            {
                // Due already. It still ends from the timer, which keeps whoever asked for this
                // out of the middle of it.
                TrayHelper.SetTimer(TimerId.Expiry, 1, Native.Constants.TIMERV_DEFAULT_COALESCING);
            }
            else if (remaining > PreciseTimerMilliseconds)
            {
                long wait = Math.Min(remaining - (PreciseTimerMilliseconds / 2), LongestTimerMilliseconds);
                TrayHelper.SetTimer(TimerId.Expiry, (uint)wait, (uint)(PreciseTimerMilliseconds / 4));
            }
            else
            {
                TrayHelper.SetTimer(TimerId.Expiry, (uint)remaining + 1, Native.Constants.TIMERV_DEFAULT_COALESCING);
            }
        }

        private static void OnExpiryTimer()
        {
            if (!_modeApplied || CurrentOperatingMode is not (AwakeMode.TIMED or AwakeMode.EXPIRABLE))
            {
                TrayHelper.KillTimer(TimerId.Expiry);
                return;
            }

            if (GetRemainingMilliseconds() > 0)
            {
                ScheduleExpiry();
                return;
            }

            HandleTimerCompletion(CurrentOperatingMode == AwakeMode.TIMED ? "timed" : "expirable");
        }

        /// <summary>
        /// Handles the common logic that should execute when a keep-awake timer completes. Resets
        /// the application state to Passive if configured; otherwise it exits.
        /// </summary>
        private static void HandleTimerCompletion(string timerType)
        {
            Logger.LogInfo("Completed " + timerType + " keep-awake.");
            StopTimers();

            if (IsUsingPowerToysConfig)
            {
                // If running under PowerToys settings, just revert to the default Passive state.
                SettingsController.SetPassive();
            }
            else
            {
                // If running as a standalone process, exit cleanly.
                Logger.LogInfo("Exiting after " + timerType + " keep-awake.");
                CompleteExit(Environment.ExitCode);
            }
        }

        private static void WatchTooltip(long milliseconds)
        {
            bool wasWatched = IsTooltipWatched();
            long until = Environment.TickCount64 + milliseconds;

            if (until > _tooltipWatchedUntil || !_tooltipOpen)
            {
                _tooltipWatchedUntil = until;
            }

            if (!wasWatched && _countdownShown && IsTimedKeepAwakeRunning)
            {
                // Somebody started looking: show the time that remains right now, and keep it
                // current from here on.
                RefreshCountdown();
            }
        }

        private static bool IsTooltipWatched()
        {
            return Environment.TickCount64 < _tooltipWatchedUntil;
        }

        private static void OnTooltipTimer()
        {
            if (!_modeApplied || CurrentOperatingMode != AwakeMode.TIMED)
            {
                TrayHelper.KillTimer(TimerId.Tooltip);
                return;
            }

            _countdownShown = true;
            RefreshCountdown();
        }

        // Shows the remaining time and sets the timer for the next time the text has to change.
        private static void RefreshCountdown()
        {
            long remaining = GetTimedRemainingMilliseconds();
            if (remaining <= 0)
            {
                // The keep-awake is over; the expiry timer is about to end it.
                TrayHelper.KillTimer(TimerId.Tooltip);
                return;
            }

            SetModeShellIcon();

            if (IsTooltipWatched())
            {
                // The moment the number of seconds changes.
                TrayHelper.SetTimer(TimerId.Tooltip, (uint)(remaining % 1000) + 1, Native.Constants.TIMERV_DEFAULT_COALESCING);
            }
            else
            {
                _tooltipOpen = false;
                TrayHelper.SetTimer(TimerId.Tooltip, IdleTooltipRefreshMilliseconds, IdleTooltipRefreshMilliseconds / 4);
            }
        }
    }
}
