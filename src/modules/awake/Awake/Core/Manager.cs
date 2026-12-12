// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reactive.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Properties;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.Win32;

namespace Awake.Core
{
    public delegate bool ConsoleEventHandler(ControlType ctrlType);

    /// <summary>
    /// Helper class that allows talking to Win32 APIs without having to rely on PInvoke in other parts
    /// of the codebase.
    /// </summary>
    public class Manager : IDisposable
    {
        private bool _disposed;

        internal static bool IsUsingPowerToysConfig { get; set; }

        internal static SettingsUtils? ModuleSettings { get; set; }

        internal static AwakeMode CurrentOperatingMode { get; private set; }

        internal static bool IsDisplayOn { get; private set; }

        private static bool IsScreenLocked { get; set; }

        internal static bool AllowDisplayOffWhileLocked { get; private set; } = true;

        private static uint TimeRemaining { get; set; }

        /// <summary>
        /// Gets the length, in seconds, of the running timed session. Lets a settings reload tell a
        /// display-only change apart from a new duration, so it doesn't restart the countdown.
        /// </summary>
        internal static uint TimedSessionSeconds { get; private set; }

        /// <summary>
        /// Gets a value indicating whether a timed or expirable countdown is currently running.
        /// </summary>
        internal static bool HasActiveTimer => Volatile.Read(ref _timerSubscription) is not null;

        private static string ScreenStateString => IsDisplayOn ? Resources.AWAKE_SCREEN_ON : Resources.AWAKE_SCREEN_OFF;

        internal static int ProcessId { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the current keep-awake session is bound to a process
        /// the user picked from the flyout (the "While app runs" mode). When true the session ends
        /// automatically once <see cref="ProcessId"/> exits, reverting Awake to passive.
        /// </summary>
        internal static bool IsProcessBound { get; private set; }

        /// <summary>
        /// Gets the friendly name of the process the current session is bound to (for display in
        /// the flyout/tray). Empty when not process-bound.
        /// </summary>
        internal static string BoundProcessName { get; private set; } = string.Empty;

        // DateTimeOffset is 16 bytes and not read atomically; the flyout reads it every second from
        // the UI thread while sessions start on other threads.
        internal static DateTimeOffset ExpireAt
        {
            get
            {
                lock (StateLock)
                {
                    return _expireAt;
                }
            }

            private set
            {
                lock (StateLock)
                {
                    _expireAt = value;
                }
            }
        }

        /// <summary>
        /// Raised whenever the operating mode, screen options, or expiration target changes so the
        /// WinUI flyout can refresh its state. Not raised for countdown ticks; the flyout reads
        /// <see cref="ExpireAt"/> on its own timer while visible. Raised on the thread that
        /// initiated the change; subscribers must marshal to the UI dispatcher themselves.
        /// </summary>
        internal static event EventHandler? ModeChanged;

        private static readonly CompositeFormat AwakeMinute = CompositeFormat.Parse(Resources.AWAKE_MINUTE);
        private static readonly CompositeFormat AwakeMinutes = CompositeFormat.Parse(Resources.AWAKE_MINUTES);
        private static readonly CompositeFormat AwakeHour = CompositeFormat.Parse(Resources.AWAKE_HOUR);
        private static readonly CompositeFormat AwakeHours = CompositeFormat.Parse(Resources.AWAKE_HOURS);
        private static readonly BlockingCollection<ExecutionState> _stateQueue;

        // Serializes shared awake-state mutations and _stateQueue writes so that OnSessionSwitch
        // (raised on the SystemEvents thread) and the timer callbacks cannot interleave with the
        // Set* / CancelExistingThread compute-and-enqueue sequences. Reentrant (Monitor), so a
        // caller that already holds it may call into another guarded method.
        private static readonly Lock StateLock = new();

        private static CancellationTokenSource _monitorTokenSource;
        private static IDisposable? _timerSubscription;

        // Incremented (under StateLock) whenever a session is replaced or ended. Timer and
        // process-exit callbacks capture it when their session starts and only act if it is still
        // current, so a late callback from an old session can't end a newer one.
        private static long _sessionGeneration;

        // The PowerToys settings that were in effect when the current app binding started. The
        // binding itself is session-only (a PID can't be persisted); settings reloads that leave
        // these unchanged (e.g. only the screen options changed) keep it.
        private static AwakeSettingsSnapshot? _bindingSettings;

        // The app the current session is bound to, opened for exit notifications (released when the
        // binding ends so no handle or wait outlives it).
        private static Process? _boundProcess;

        private static DateTimeOffset _expireAt;

        static Manager()
        {
            _monitorTokenSource = new CancellationTokenSource();
            _stateQueue = [];
            ModuleSettings = SettingsUtils.Default;
            lock (StateLock)
            {
                SystemEvents.SessionSwitch += OnSessionSwitch;
                IsScreenLocked = SessionStateController.InitializeLockState(SessionStateDetector.IsWorkstationLocked);
            }
        }

        internal static void StartMonitor()
        {
            Thread monitorThread = new(() =>
            {
                Thread.CurrentThread.IsBackground = false;
                try
                {
                    while (!_monitorTokenSource.Token.IsCancellationRequested)
                    {
                        ExecutionState state = _stateQueue.Take(_monitorTokenSource.Token);

                        Logger.LogInfo($"Setting state to {state}");

                        if (!SetAwakeState(state))
                        {
                            Logger.LogError($"Failed to set execution state to {state}. Reverting to passive mode.");
                            lock (StateLock)
                            {
                                CurrentOperatingMode = AwakeMode.PASSIVE;
                            }

                            SetModeShellIcon();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    Logger.LogInfo("Monitor thread received cancellation signal. Exiting gracefully.");
                }
            });
            monitorThread.Start();
        }

        internal static void StopMonitor()
        {
            _monitorTokenSource.Cancel();
            _monitorTokenSource.Dispose();
        }

        internal static void SetConsoleControlHandler(ConsoleEventHandler handler, bool addHandler)
        {
            Bridge.SetConsoleCtrlHandler(handler, addHandler);
        }

        internal static void AllocateConsole()
        {
            Bridge.AllocConsole();

            nint outputFilePointer = Bridge.CreateFile("CONOUT$", Native.Constants.GENERIC_READ | Native.Constants.GENERIC_WRITE, FileShare.Write, IntPtr.Zero, FileMode.OpenOrCreate, 0, IntPtr.Zero);

            Bridge.SetStdHandle(Native.Constants.STD_OUTPUT_HANDLE, outputFilePointer);

            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding) { AutoFlush = true });
        }

        /// <summary>
        /// Sets the computer awake state using the native Win32 SetThreadExecutionState API. This
        /// function is just a nice-to-have wrapper that helps avoid tracking the success or failure of
        /// the call.
        /// </summary>
        /// <param name="state">Single or multiple EXECUTION_STATE entries.</param>
        /// <returns>true if successful, false if failed</returns>
        private static bool SetAwakeState(ExecutionState state)
        {
            try
            {
                ExecutionState stateResult = Bridge.SetThreadExecutionState(state);
                return stateResult != 0;
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to set awake state to {state}: {ex.Message}");
                return false;
            }
        }

        private static ExecutionState ComputeAwakeState(bool keepDisplayOn)
        {
            return AwakeStateCalculator.ComputeAwakeState(keepDisplayOn, IsScreenLocked, AllowDisplayOffWhileLocked);
        }

        internal static void SetAllowDisplayOffWhileLocked(bool value)
        {
            lock (StateLock)
            {
                AllowDisplayOffWhileLocked = value;
            }
        }

        /// <summary>
        /// Re-applies the current awake state after a power event.
        /// Called when WM_POWERBROADCAST indicates system wake or power source change.
        /// </summary>
        internal static void ReapplyAwakeState()
        {
            lock (StateLock)
            {
                if (CurrentOperatingMode == AwakeMode.PASSIVE)
                {
                    // No need to reapply in passive mode
                    return;
                }

                Logger.LogInfo($"Power event received. Reapplying awake state for mode: {CurrentOperatingMode}");
                _stateQueue.Add(ComputeAwakeState(IsDisplayOn));
            }
        }

        internal static void CancelExistingThread()
        {
            Logger.LogInfo("Canceling existing timer and resetting state...");

            Process? boundProcess;
            IDisposable? timer;

            // Reset the thread state. Kept under _stateLock so the ES_CONTINUOUS reset cannot
            // interleave between a concurrent OnSessionSwitch / Set* compute-and-enqueue.
            lock (StateLock)
            {
                _stateQueue.Add(ExecutionState.ES_CONTINUOUS);

                // Any timer or process-exit callback of the session being replaced is now stale.
                _sessionGeneration++;

                // Clear any process binding. Callers that establish a new binding (the CLI --pid path
                // and SetProcessBoundKeepAwake) re-set ProcessId afterwards, so this only clears stale
                // bindings when switching to a non-process mode.
                ProcessId = 0;
                IsProcessBound = false;
                BoundProcessName = string.Empty;
                _bindingSettings = null;
                boundProcess = _boundProcess;
                _boundProcess = null;

                // Taken together with the generation change, so a countdown published for the new
                // session (see PublishTimer) can't be picked up and disposed here.
                timer = Interlocked.Exchange(ref _timerSubscription, null);
            }

            // Disposed outside the lock: a timer callback may be waiting for it. Neither Dispose
            // blocks on a callback that is already running.
            boundProcess?.Dispose();
            timer?.Dispose();

            Logger.LogInfo("Timer subscription disposed.");
        }

        internal static void SetModeShellIcon(bool forceAdd = false)
        {
            string iconText = string.Empty;
            Icon? icon = null;

            switch (CurrentOperatingMode)
            {
                case AwakeMode.INDEFINITE:
                    string pidLine = ProcessId == 0
                        ? string.Empty
                        : (IsProcessBound && BoundProcessName.Length > 0
                            ? $"\n{BoundProcessName} (PID: {ProcessId})"
                            : $"\nPID: {ProcessId}");
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_TEXT_INDEFINITE}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}{pidLine}";
                    icon = TrayIconService.IndefiniteIcon;
                    break;

                case AwakeMode.PASSIVE:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_SCREEN_OFF}";
                    icon = TrayIconService.DisabledIcon;
                    break;

                case AwakeMode.EXPIRABLE:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_UNTIL} {ExpireAt:M}, {ExpireAt:t}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}";
                    icon = TrayIconService.ExpirableIcon;
                    break;

                case AwakeMode.TIMED:
                    iconText = $"{Constants.FullAppName}\n{Resources.AWAKE_TRAY_TEXT_TIMED}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}";
                    icon = TrayIconService.TimedIcon;
                    break;
            }

            if (icon is not null)
            {
                AwakeApp.Current?.UpdateTrayIcon(icon, iconText);
            }

            try
            {
                ModeChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Awake ModeChanged subscriber threw: {ex.Message}");
            }
        }

        internal static void SetIndefiniteKeepAwake(bool keepDisplayOn = false, int processId = 0, [CallerMemberName] string callerName = "")
        {
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeIndefinitelyKeepAwakeEvent());

            CancelExistingThread();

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

            lock (StateLock)
            {
                _stateQueue.Add(ComputeAwakeState(keepDisplayOn));

                IsDisplayOn = keepDisplayOn;
                CurrentOperatingMode = AwakeMode.INDEFINITE;
                ProcessId = processId;
            }

            SetModeShellIcon();
        }

        /// <summary>
        /// Keeps the system awake indefinitely while the process identified by <paramref name="processId"/>
        /// is running, automatically reverting to passive once it exits. This is the in-flyout
        /// counterpart of the CLI <c>--pid</c> path, but the exit callback reverts to passive instead of
        /// terminating Awake (the process must stay alive to host the tray icon and flyout). A PID is
        /// not stable across restarts, so the binding is session-only and is not written to settings.
        /// </summary>
        /// <param name="processId">The process to keep the PC awake for.</param>
        /// <param name="processName">The expected process name (guards against PID reuse).</param>
        /// <param name="startTime">The expected start time, when known (guards against PID reuse by the same program).</param>
        /// <param name="displayName">The app name shown in the flyout and tooltip.</param>
        /// <param name="keepDisplayOn">Whether to keep the display on.</param>
        /// <param name="callerName">The caller, for logging.</param>
        /// <returns>
        /// False when the process isn't that app anymore or can't be watched (e.g. it already exited or
        /// runs elevated); the session that was running is then left unchanged.
        /// </returns>
        internal static bool SetProcessBoundKeepAwake(int processId, string processName, DateTime? startTime, string displayName, bool keepDisplayOn = false, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Process-bound keep-awake starting for PID {processId} ({displayName}), invoked by {callerName}...");

            // Validate and open the process for exit notifications before touching the running session.
            Process? process = OpenForExitWatch(processId, processName, startTime);
            if (process is null)
            {
                Logger.LogWarning($"Cannot watch PID {processId}; keeping the current session.");
                return false;
            }

            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeIndefinitelyKeepAwakeEvent());

            AwakeSettingsSnapshot? bindingSettings = null;
            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    bindingSettings = AwakeSettingsSnapshot.From(currentSettings.Properties);
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to read settings for process-bound keep-awake: {ex.Message}");
                }
            }

            CancelExistingThread();

            long generation;
            lock (StateLock)
            {
                _stateQueue.Add(ComputeAwakeState(keepDisplayOn));

                IsDisplayOn = keepDisplayOn;
                CurrentOperatingMode = AwakeMode.INDEFINITE;
                ProcessId = processId;
                IsProcessBound = true;
                BoundProcessName = displayName ?? string.Empty;
                _bindingSettings = bindingSettings;
                _boundProcess = process;
                generation = _sessionGeneration;
            }

            process.Exited += (_, _) => OnBoundProcessExited(processId, generation);

            // The app may have exited before the handler was attached; handling it twice is harmless.
            if (process.HasExited)
            {
                OnBoundProcessExited(processId, generation);
            }

            SetModeShellIcon();
            return true;
        }

        private static void OnBoundProcessExited(int processId, long generation)
        {
            // Held across the check and the transition, so a session started concurrently is never
            // ended by the exit of the app the previous session was bound to.
            lock (StateLock)
            {
                if (generation != _sessionGeneration)
                {
                    return;
                }

                Logger.LogInfo($"Bound process {processId} exited; reverting Awake to passive.");
                SetPassiveKeepAwake();
            }
        }

        private static Process? OpenForExitWatch(int processId, string processName, DateTime? startTime)
        {
            Process? process = null;
            try
            {
                process = Process.GetProcessById(processId);

                // Opens the process for SYNCHRONIZE and registers a wait (no thread is blocked). Throws
                // when Awake isn't allowed to watch it, e.g. an elevated app.
                process.EnableRaisingEvents = true;

                // Checked on the same handle that is watched, so a reused PID can't slip in between.
                bool sameApp = !process.HasExited
                    && (string.IsNullOrEmpty(processName) || string.Equals(process.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
                    && (startTime is null || process.StartTime == startTime);

                if (sameApp)
                {
                    return process;
                }
            }
            catch (Exception ex)
            {
                Logger.LogInfo($"PID {processId} can't be watched: {ex.Message}");
            }

            process?.Dispose();
            return null;
        }

        /// <summary>
        /// Returns true when an app binding is running and <paramref name="properties"/> describe the
        /// same session settings as when it started, i.e. a reload must keep the binding.
        /// </summary>
        internal static bool IsProcessBindingUnchangedBy(AwakeProperties properties)
        {
            lock (StateLock)
            {
                return IsProcessBound && _bindingSettings is { } baseline && baseline == AwakeSettingsSnapshot.From(properties);
            }
        }

        internal static void SetExpirableKeepAwake(DateTimeOffset expireAt, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Expirable keep-awake invoked by {callerName}. Expected expiration date/time: {expireAt} with display on setting set to {keepDisplayOn}.");
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeExpirableKeepAwakeEvent());

            CancelExistingThread();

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

            long expirableGeneration;
            lock (StateLock)
            {
                _stateQueue.Add(ComputeAwakeState(keepDisplayOn));

                IsDisplayOn = keepDisplayOn;
                CurrentOperatingMode = AwakeMode.EXPIRABLE;
                ExpireAt = expireAt;
                expirableGeneration = _sessionGeneration;
            }

            SetModeShellIcon();

            // Use a 1s interval that completes once the expiry time passes, rather than a single
            // Observable.Timer(remainingTime): a one-shot timer overflows for spans beyond ~49.7
            // days (System.Threading.Timer dueTime is capped at uint.MaxValue ms). The tray keeps
            // its "Until <date>" tooltip; the flyout reads ExpireAt on its own timer.
            var targetExpiryTime = expireAt;

            IDisposable subscription = Observable.Interval(TimeSpan.FromSeconds(1))
                .Select(_ => targetExpiryTime - DateTimeOffset.Now)
                .TakeWhile(remaining => remaining.TotalSeconds > 0)
                .Subscribe(
                    remainingTimeSpan => TimeRemaining = (uint)remainingTimeSpan.TotalSeconds,
                    () => HandleTimerCompletion("expirable", expirableGeneration));

            PublishTimer(subscription, expirableGeneration);
        }

        internal static void SetTimedKeepAwake(uint seconds, bool keepDisplayOn = true, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Timed keep-awake invoked by {callerName}. Expected runtime: {seconds} seconds with display on setting set to {keepDisplayOn}.");
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.AwakeTimedKeepAwakeEvent());

            CancelExistingThread();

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

            long timedGeneration;
            lock (StateLock)
            {
                _stateQueue.Add(ComputeAwakeState(keepDisplayOn));

                IsDisplayOn = keepDisplayOn;
                CurrentOperatingMode = AwakeMode.TIMED;
                TimedSessionSeconds = seconds;
                TimeRemaining = seconds;
                ExpireAt = DateTimeOffset.Now.AddSeconds(seconds);
                timedGeneration = _sessionGeneration;
            }

            SetModeShellIcon();

            var targetExpiryTime = ExpireAt;

            IDisposable subscription = Observable.Interval(TimeSpan.FromSeconds(1))
                .Select(_ => targetExpiryTime - DateTimeOffset.Now)
                .TakeWhile(remaining => remaining.TotalSeconds > 0)
                .Subscribe(
                    remainingTimeSpan =>
                    {
                        TimeRemaining = (uint)remainingTimeSpan.TotalSeconds;

                        AwakeApp.Current?.UpdateTrayIcon(
                            TrayIconService.TimedIcon,
                            $"{Constants.FullAppName}\n{remainingTimeSpan.ToHumanReadableString()} {Resources.AWAKE_TRAY_REMAINING}\n{Resources.AWAKE_TRAY_DISPLAY}: {ScreenStateString}");
                    },
                    () => HandleTimerCompletion("timed", timedGeneration));

            PublishTimer(subscription, timedGeneration);
        }

        /// <summary>
        /// Makes <paramref name="subscription"/> the running countdown, unless its session was already
        /// replaced while it was being set up (then it is disposed instead of leaking).
        /// </summary>
        private static void PublishTimer(IDisposable subscription, long generation)
        {
            IDisposable? previous = null;
            bool stale;

            // Decided under the lock that CancelExistingThread uses to advance the generation, so a
            // late publish from an old session can never replace (and dispose) a newer session's timer.
            lock (StateLock)
            {
                stale = generation != _sessionGeneration;
                if (!stale)
                {
                    previous = Interlocked.Exchange(ref _timerSubscription, subscription);
                }
            }

            previous?.Dispose();
            if (stale)
            {
                subscription.Dispose();
            }
        }

        /// <summary>
        /// Handles the common logic that should execute when a keep-awake timer completes. Resets
        /// the application state to Passive if configured; otherwise it exits.
        /// </summary>
        private static void HandleTimerCompletion(string timerType, long generation)
        {
            // Held across the check and the transition, so a session started concurrently (e.g. from
            // the flyout) is never ended by the completion of the session it replaced.
            lock (StateLock)
            {
                if (generation != _sessionGeneration)
                {
                    Logger.LogInfo($"Ignoring completion of a replaced {timerType} keep-awake.");
                    return;
                }

                Logger.LogInfo($"Completed {timerType} keep-awake.");
                CancelExistingThread();

                if (IsUsingPowerToysConfig)
                {
                    // If running under PowerToys settings, just revert to the default Passive state.
                    SetPassiveKeepAwake();
                }
                else
                {
                    // If running as a standalone process, exit cleanly.
                    Logger.LogInfo($"Exiting after {timerType} keep-awake.");
                    CompleteExit(Environment.ExitCode);
                }
            }
        }

        /// <summary>
        /// Performs a clean exit from Awake.
        /// </summary>
        /// <param name="exitCode">Exit code to exit with.</param>
        internal static void CompleteExit(int exitCode)
        {
            SetPassiveKeepAwake(updateSettings: false);

            // Stop the monitor thread gracefully
            StopMonitor();

            // Dispose the timer subscription
            Interlocked.Exchange(ref _timerSubscription, null)?.Dispose();

            // Shut down the WinUI app: this removes the tray icon and closes the hidden flyout
            // window so the message pump can exit cleanly.
            try
            {
                AwakeApp.Current?.Shutdown();
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to shut down AwakeApp cleanly: {ex.Message}");
            }

            Environment.Exit(exitCode);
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

            CancelExistingThread();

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

            lock (StateLock)
            {
                CurrentOperatingMode = AwakeMode.PASSIVE;
                _stateQueue.Add(ExecutionState.ES_CONTINUOUS);
            }

            SetModeShellIcon();
        }

        /// <summary>
        /// Sets whether the display should stay on. Under PowerToys settings the value is persisted
        /// and applied when the settings reload; otherwise it applies to the running session directly.
        /// Neither path restarts a running countdown or drops an app binding.
        /// </summary>
        internal static void SetDisplay(bool keepDisplayOn, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Setting keep display on to {keepDisplayOn}. Invoked by {callerName}.");
            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    if (currentSettings.Properties.KeepDisplayOn != keepDisplayOn)
                    {
                        currentSettings.Properties.KeepDisplayOn = keepDisplayOn;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);

                        // The settings watcher applies the change (see Program.ProcessSettings).
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to handle display setting command: {ex.Message}");
                }
            }

            ApplyDisplaySetting(keepDisplayOn);
        }

        /// <summary>
        /// Updates the display requirement of the current session in place, without restarting its
        /// timer or process binding.
        /// </summary>
        internal static void ApplyDisplaySetting(bool keepDisplayOn)
        {
            lock (StateLock)
            {
                IsDisplayOn = keepDisplayOn;

                if (CurrentOperatingMode != AwakeMode.PASSIVE)
                {
                    _stateQueue.Add(ComputeAwakeState(keepDisplayOn));
                }
            }

            SetModeShellIcon();
        }

        /// <summary>
        /// Sets whether the display may turn off while the session is locked (only relevant while
        /// <see cref="IsDisplayOn"/> is set). Persisted under PowerToys settings; applied directly otherwise.
        /// </summary>
        internal static void SetAllowDisplayOffWhileLockedPreference(bool allow, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo($"Setting lock display policy to {allow}. Invoked by {callerName}.");
            if (IsUsingPowerToysConfig)
            {
                try
                {
                    AwakeSettings currentSettings = ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                    if (currentSettings.Properties.AllowDisplayOffWhileLocked != allow)
                    {
                        currentSettings.Properties.AllowDisplayOffWhileLocked = allow;
                        ModuleSettings!.SaveSettings(JsonSerializer.Serialize(currentSettings), Constants.AppName);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"Failed to set lock display policy: {ex.Message}");
                }
            }

            SetAllowDisplayOffWhileLocked(allow);
            ReapplyAwakeState();
            SetModeShellIcon();
        }

        private static void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            lock (StateLock)
            {
                IsScreenLocked = SessionStateController.ApplySessionSwitch(e.Reason, IsScreenLocked);
                ReapplyAwakeState();
            }
        }

        public static Process? GetParentProcess()
        {
            return GetParentProcess(Process.GetCurrentProcess().Handle);
        }

        private static Process? GetParentProcess(IntPtr handle)
        {
            ProcessBasicInformation pbi = default;
            int status = Bridge.NtQueryInformationProcess(handle, 0, ref pbi, Marshal.SizeOf<ProcessBasicInformation>(), out _);

            return status != 0 ? null : Process.GetProcessById(pbi.InheritedFromUniqueProcessId.ToInt32());
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            if (disposing)
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
            }

            _disposed = true;
        }

        ~Manager()
        {
            Dispose(false);
        }
    }
}
