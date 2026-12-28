// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using Awake.Core;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Settings;
using Awake.Properties;
using Awake.Telemetry;

namespace Awake
{
    /// <summary>
    /// The entry point of Awake, and what holds the pieces together while it runs.
    /// </summary>
    /// <remarks>
    /// <para>Awake does one thing: it tells Windows to stay awake, in the way it was asked to, and
    /// shows that in the notification area. Starting up is arranged around getting there. The
    /// work is done in this order: understand the command line, make sure Awake may run, find out
    /// what to do, do it, show it. Only then comes everything that is useful but that nobody waits
    /// for: writing the log, describing the system in it, telemetry, the console window of the
    /// standalone mode, housekeeping.</para>
    /// <para>From there on Awake is a single thread in a message loop. It runs when something
    /// happens and not otherwise.</para>
    /// </remarks>
    internal static unsafe class Program
    {
        // How long the handler of a console event gives Awake to exit before it lets Windows
        // deal with the event.
        private const uint ConsoleExitTimeoutMilliseconds = 10_000;

        // As the shared PowerToys logger does it: the folders of at most this many old versions
        // are removed each time Awake starts, with a pause after each.
        private const int MaximumOldLogDirectories = 3;
        private const uint LogCleanupPauseMilliseconds = 500;

        private const int LastDeferredStep = 3;

        // How long an Awake that starts waits for one that is there already to leave.
        private const uint InstanceHandoverMilliseconds = 250;

        private static LaunchOptions _options;

        private static nint _instanceMutex;
        private static bool _instanceMutexOwned;
        private static nint _exitEvent;

        // The process Awake exits with, when it is bound to one.
        private static nint _boundProcess;
        private static uint _boundProcessId;
        private static string? _boundBy;

        private static bool _consoleRequested;
        private static bool _launching;
        private static bool _diagnosticsLogged;
        private static int _deferredStep;

        private static string[]? _oldLogDirectories;
        private static int _oldLogDirectoryIndex;

        /// <summary>
        /// Gets a value indicating whether Awake is bound to another process, as it is when
        /// PowerToys starts it. The tray menu then has no entry to exit Awake.
        /// </summary>
        internal static bool StartedFromPowerToys { get; private set; }

        /// <summary>
        /// Gets a value indicating whether Awake is done with everything it does when it starts,
        /// including the work it puts off until it is up.
        /// </summary>
        internal static bool IsStartupComplete { get; private set; }

        private static int Main(string[] args)
        {
            StartupTimeline.Mark(StartupPhase.Main);

            AppDomain.CurrentDomain.UnhandledException += AwakeUnhandledExceptionCatcher;

            _ = Bridge.AttachConsole(Core.Native.Constants.ATTACH_PARENT_PROCESS);

            Logger.LogInfo("Parsing parameters...");

            if (!FastArgumentParser.TryParse(args, out _options))
            {
                if (!ParseWithCommandLineLibrary(args, out int exitCode))
                {
                    // Help was shown or errors were reported.
                    FinishBeforeExit();
                    return exitCode;
                }
            }

            StartupTimeline.Mark(StartupPhase.Arguments);

            if (!AcquireInstanceMutex())
            {
                // Awake is already running - there is no need for us to process
                // anything further
                TelemetryWriter.Write(TelemetryEventKind.CliCommandFailed);
                Exit(Core.Constants.AppName + " is already running! Exiting the application.", 1);
                return 1;
            }

            if (GroupPolicy.IsAwakeDisabled())
            {
                TelemetryWriter.Write(TelemetryEventKind.CliCommandFailed);
                Exit("PowerToys.Awake tried to start with a group policy setting that disables the tool. Please contact your system administrator.", 1);
                return 1;
            }

            // This is the Awake that runs. It listens for the request to exit before it does
            // anything else, so that the time in which a request goes unheard is as short as
            // starting a process allows.
            ListenForExitRequest();

            StartupTimeline.Mark(StartupPhase.Checks);

            _launching = true;

            LoadLanguage();
            PrepareLaunch();

            StartupTimeline.Mark(StartupPhase.Configuration);

            if (!TrayHelper.CreateWindow())
            {
                Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), 1);
                return 1;
            }

            StartupTimeline.Mark(StartupPhase.Window);

            HandleCommandLineArguments();

            StartupTimeline.Mark(StartupPhase.KeepAwake);

            TrayHelper.ShowShellIcon();

            StartupTimeline.Mark(StartupPhase.TrayIcon);

            StartWaiting();

            TelemetryWriter.Write(TelemetryEventKind.CliCommandSucceeded);

            StartupTimeline.Mark(StartupPhase.Ready);

            // Awake is up. The rest of what it does when it starts happens from the message loop.
            _ = TrayHelper.PostToSelf(TrayHelper.DeferredStartupMessage);

            TrayHelper.RunMessageLoop();

            // The window is gone, and not because Awake closed it.
            Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), Environment.ExitCode);
            return Environment.ExitCode;
        }

        /// <summary>
        /// Logs why Awake exits and exits.
        /// </summary>
        [DoesNotReturn]
        internal static void Exit(string message, int exitCode)
        {
            Logger.LogInfo(message);
            Manager.CompleteExit(exitCode);
        }

        /// <summary>
        /// Gets what Awake owes on record: the description of the launch when it has not been
        /// logged yet, pending telemetry, the log itself.
        /// </summary>
        internal static void FinishBeforeExit()
        {
            if (_launching && !_diagnosticsLogged)
            {
                LogDiagnostics();
            }

            TelemetryWriter.Start();
            TelemetryWriter.Dispose();

            Logger.Flush();
        }

        /// <summary>
        /// Lets the next Awake have the session. An Awake that exits does this before anything
        /// else, see <see cref="AcquireInstanceMutex"/>.
        /// </summary>
        internal static void ReleaseInstanceMutex()
        {
            if (_instanceMutexOwned)
            {
                _instanceMutexOwned = false;
                _ = Bridge.ReleaseMutex(_instanceMutex);
            }
        }

        /// <summary>
        /// Handles the messages Awake posts to its own window.
        /// </summary>
        internal static void OnApplicationMessage(uint message, nuint wParam)
        {
            switch (message)
            {
                case TrayHelper.ExitSignalMessage:
                    Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_SIGNAL_MESSAGE)), 0);
                    break;

                case TrayHelper.BoundProcessExitedMessage:
                    if (_boundProcess != 0 && Bridge.WaitForSingleObject(_boundProcess, 0) == Core.Native.Constants.WAIT_OBJECT_0)
                    {
                        TelemetryWriter.WriteProcessBinding(TelemetryEventKind.ProcessBindingNotified, _boundBy!, _boundProcessId);

                        Logger.LogInfo("Triggered PID-based exit handler for PID " + _boundProcessId + ".");
                        Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_BINDING_HOOK_MESSAGE)), 0);
                    }

                    break;

                case TrayHelper.SettingsChangedMessage:
                    SettingsController.OnDirectoryChanged();
                    break;

                case TrayHelper.DeferredStartupMessage:
                    RunDeferredStartupStep();
                    break;

                case TrayHelper.ConsoleControlMessage:
                    Logger.LogInfo("Exited through handler with control type: " + (ControlType)(int)wParam);
                    Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), Environment.ExitCode);
                    break;
            }
        }

        /// <summary>
        /// Removes the next log folder of an old version.
        /// </summary>
        internal static void OnLogCleanupTimer()
        {
            TrayHelper.KillTimer(TimerId.LogCleanup);
            DeleteNextOldLogDirectory();
        }

        // Kept out of line so that the command line library is not loaded unless it is used.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ParseWithCommandLineLibrary(string[] args, out int exitCode)
        {
            return CommandLineFallback.TryParse(args, out _options, out exitCode);
        }

        // Only one Awake runs in a session: the one that owns the mutex, from here until it
        // starts to exit.
        private static bool AcquireInstanceMutex()
        {
            fixed (char* name = Core.Constants.AppName)
            {
                Marshal.SetLastSystemError(0);
                _instanceMutex = Bridge.CreateMutexW(null, 1, name);
                int error = Marshal.GetLastSystemError();

                if (_instanceMutex == 0)
                {
                    return false;
                }

                if (error != Core.Native.Constants.ERROR_ALREADY_EXISTS)
                {
                    _instanceMutexOwned = true;
                    return true;
                }

                // There is an Awake already. It may be on its way out: PowerToys turns Awake off
                // and on again in one go, and the Awake it starts gets here in the time the one
                // it told to leave needs to be gone. An Awake that leaves lets go of the mutex
                // before it does anything else, so this wait is then over at once. An Awake that
                // stays keeps the mutex, and this one gives up after a moment.
                uint result = Bridge.WaitForSingleObject(_instanceMutex, InstanceHandoverMilliseconds);

                _instanceMutexOwned = result is Core.Native.Constants.WAIT_OBJECT_0 or Core.Native.Constants.WAIT_ABANDONED;
                return _instanceMutexOwned;
            }
        }

        // The language chosen in the PowerToys settings, when one was chosen there. Otherwise
        // Awake speaks the display language of Windows.
        private static void LoadLanguage()
        {
            string path = Path.Combine(Core.Constants.GetAppDataDirectory(), Core.Constants.LanguageFileName);

            byte[]? content = NativeFile.ReadAllBytes(path, out _);
            if (content == null)
            {
                return;
            }

            // A language file that cannot be understood is as good as none.
            if (!SettingsSerializer.TryReadLanguageTag(content, out string appLanguage) || appLanguage.Length == 0)
            {
                return;
            }

            try
            {
                Strings.SetLanguage(appLanguage);
            }
            catch (CultureNotFoundException ex)
            {
                Logger.LogError("CultureNotFoundException: " + ex.Message);
            }
        }

        // Finds out what Awake is to do, and whether it can. Nothing here shows or changes
        // anything yet.
        private static void PrepareLaunch()
        {
            if (_options.Pid == 0 && !_options.UseParentPid)
            {
                Logger.LogInfo("No PID specified. Allocating console...");

                // The console window is opened once Awake is up; what is logged from here on
                // is shown in it.
                _consoleRequested = true;
                Logger.BeginConsoleOutput();
            }
            else
            {
                Logger.LogInfo("Starting with PID binding.");
                StartedFromPowerToys = true;
            }

            Logger.LogInfo("The value for " + LaunchOptions.UsePtConfigName + " is: " + _options.UsePtConfig);
            Logger.LogInfo("The value for " + LaunchOptions.DisplayOnName + " is: " + _options.DisplayOn);
            Logger.LogInfo("The value for " + LaunchOptions.TimeLimitName + " is: " + _options.TimeLimit);
            Logger.LogInfo("The value for " + LaunchOptions.PidName + " is: " + _options.Pid);
            Logger.LogInfo("The value for " + LaunchOptions.ExpireAtName + " is: " + _options.ExpireAt);
            Logger.LogInfo("The value for " + LaunchOptions.UseParentPidName + " is: " + _options.UseParentPid);

            if (_options.UsePtConfig)
            {
                // Configuration file is used, therefore we disregard any other command-line parameter
                // and instead watch for changes in the file. This is used as a priority against all other arguments,
                // so if --use-pt-config is applied the rest of the arguments are irrelevant.
                Manager.IsUsingPowerToysConfig = true;

                if (_options.Pid != 0)
                {
                    if (!TryOpenProcess(_options.Pid))
                    {
                        Logger.LogError("PID " + _options.Pid + " does not exist or is not accessible. Exiting.");
                        Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE)), 1);
                    }

                    _boundBy = nameof(HandleCommandLineArguments);
                }

                SettingsController.Initialize();
            }
            else if (_options.Pid != 0 || _options.UseParentPid)
            {
                PrepareProcessScopedKeepAwake();
            }
        }

        // We prioritize a user-provided PID over the parent PID. If both are given on the
        // command line, the --pid value will be used.
        private static void PrepareProcessScopedKeepAwake()
        {
            if (_options.Pid != 0)
            {
                if ((uint)_options.Pid == Bridge.GetCurrentProcessId())
                {
                    Logger.LogError("Awake cannot bind to itself, as this would lead to an indefinite keep-awake state.");
                    Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_BIND_TO_SELF_FAILURE_MESSAGE)), 1);
                }

                if (!TryOpenProcess(_options.Pid))
                {
                    Logger.LogError("PID " + _options.Pid + " does not exist or is not accessible. Exiting.");
                    Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE)), 1);
                }
            }
            else if (!TryOpenProcess(GetParentProcessId()))
            {
                // The parent process could not be identified.
                Logger.LogError("Failed to identify a parent process for binding.");
                Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_PARENT_BINDING_FAILURE_MESSAGE)), 1);
            }

            _boundBy = nameof(HandleProcessScopedKeepAwake);
        }

        // Does what the command line asks for.
        private static void HandleCommandLineArguments()
        {
            if (_options.UsePtConfig)
            {
                SettingsController.ApplyInitialSettings();

                if (_boundProcessId != 0)
                {
                    Logger.LogInfo("Bound to target process while also using PowerToys settings: " + _boundProcessId);
                }
            }
            else if (_boundProcessId != 0)
            {
                HandleProcessScopedKeepAwake();
            }
            else if (!string.IsNullOrWhiteSpace(_options.ExpireAt))
            {
                // Date-based binding takes precedence over timed configuration, so we want to
                // check for that first.
                try
                {
                    DateTimeOffset expirationDateTime = DateTimeOffset.Parse(_options.ExpireAt, CultureInfo.CurrentCulture);
                    Logger.LogInfo("Operating in thread ID " + Environment.CurrentManagedThreadId + ".");
                    Manager.SetExpirableKeepAwake(expirationDateTime, _options.DisplayOn);
                }
                catch (Exception ex)
                {
                    Logger.LogError("Could not parse date string " + _options.ExpireAt + " into a DateTimeOffset object.");
                    Logger.LogError(ex.Message);
                }
            }
            else if (_options.TimeLimit == 0)
            {
                Manager.SetIndefiniteKeepAwake(_options.DisplayOn);
            }
            else
            {
                Manager.SetTimedKeepAwake(_options.TimeLimit, _options.DisplayOn);
            }
        }

        /// <summary>
        /// Start a process-scoped keep-awake session. The application will keep the system awake
        /// indefinitely until the target process terminates.
        /// </summary>
        private static void HandleProcessScopedKeepAwake()
        {
            // We have a valid non-zero PID to monitor.
            Logger.LogInfo("Bound to target process: " + _boundProcessId);

            // Sets the keep-awake plan and updates the tray icon.
            Manager.SetIndefiniteKeepAwake(_options.DisplayOn, _boundProcessId);
        }

        // From here on Awake hears the PowerToys runner ask it to exit. The request is acted on
        // from the message loop, once Awake is up.
        private static void ListenForExitRequest()
        {
            // The runner sets the event and resets it right away, and a signal that nobody
            // waits for is lost. So the wait is made ready first, and takes the event the
            // moment the event exists and others can find it by its name. Nothing is done
            // between the two calls: what lies between them, about a microsecond, is all the
            // time in which a request can still go unheard.
            nint wait = NativeWait.Create(TrayHelper.ExitSignalMessage);

            int error = 0;
            fixed (char* name = Core.Constants.ExitEventName)
            {
                _exitEvent = Bridge.CreateEventW(null, 1, 0, name);
                if (_exitEvent == 0)
                {
                    error = Marshal.GetLastSystemError();
                }
                else if (wait != 0)
                {
                    NativeWait.Rearm(wait, _exitEvent);
                }
            }

            if (_exitEvent == 0)
            {
                Logger.LogError("Could not create the exit event. Error code: " + error);
            }
            else if (wait == 0)
            {
                Logger.LogError("Could not wait for the exit event.");
            }
        }

        // From here on Awake hears from the process it is bound to and of changes to the
        // settings file.
        private static void StartWaiting()
        {
            if (_boundProcess != 0)
            {
                // Synchronize with the target process, and trigger Exit() when it finishes.
                TelemetryWriter.WriteProcessBinding(TelemetryEventKind.ProcessBindingWaiting, _boundBy!, _boundProcessId);

                if (NativeWait.Register(_boundProcess, TrayHelper.BoundProcessExitedMessage) == 0)
                {
                    Logger.LogError("Could not open process " + _boundProcessId + " for an exit notification.");
                }
            }

            if (_options.UsePtConfig)
            {
                SettingsController.StartWatching();
            }
        }

        // Opens the process Awake is to exit with. A process that cannot be opened, or that has
        // ended already, cannot be bound to.
        private static bool TryOpenProcess(long processId)
        {
            if (processId <= 0 || processId > uint.MaxValue)
            {
                return false;
            }

            nint handle = Bridge.OpenProcess(Core.Native.Constants.SYNCHRONIZE, 0, (uint)processId);
            if (handle == 0)
            {
                return false;
            }

            if (Bridge.WaitForSingleObject(handle, 0) == Core.Native.Constants.WAIT_OBJECT_0)
            {
                _ = Bridge.CloseHandle(handle);
                return false;
            }

            _boundProcess = handle;
            _boundProcessId = (uint)processId;
            return true;
        }

        private static long GetParentProcessId()
        {
            ProcessBasicInformation information = default;
            uint returnLength;

            int status = Bridge.NtQueryInformationProcess(Bridge.GetCurrentProcess(), 0, &information, (uint)sizeof(ProcessBasicInformation), &returnLength);

            return status != 0 ? 0 : information.InheritedFromUniqueProcessId;
        }

        // One step of what Awake does once it is up. Each step is a message of its own, so that
        // a click on the tray icon or a signal to exit does not have to wait for all of them.
        private static void RunDeferredStartupStep()
        {
            int step = _deferredStep++;

            try
            {
                switch (step)
                {
                    case 0:
                        // The log comes first: what Awake noted while it started is written, and
                        // from here on the log file keeps up with what Awake does.
                        Logger.Release();

                        if (_consoleRequested)
                        {
                            AllocateLocalConsole();
                        }

                        break;

                    case 1:
                        if (!_diagnosticsLogged)
                        {
                            LogDiagnostics();
                        }

                        break;

                    case 2:
                        TelemetryWriter.Start();
                        break;

                    case LastDeferredStep:
                        IsStartupComplete = true;

                        Manager.TrackSessionStateIfNeeded();

                        StartLogCleanup();

                        // Most of what Awake ever allocates it allocates while it starts, and
                        // little of that is needed afterwards. Awake allocates too little from
                        // here on for the garbage collector to run by itself, so it is asked to,
                        // this once, and to hand the memory back: half a megabyte and more, for
                        // as long as Awake runs.
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                        break;
                }
            }
            finally
            {
                // The steps do not build on each other. One that fails is reported, by the
                // window procedure, and the others are still done.
                if (step < LastDeferredStep)
                {
                    _ = TrayHelper.PostToSelf(TrayHelper.DeferredStartupMessage);
                }
            }
        }

        // To make it easier to diagnose future issues, describe the build and the system in
        // the log.
        private static void LogDiagnostics()
        {
            _diagnosticsLogged = true;

            // This goes to the log file only, as it always has.
            Logger.PauseConsoleOutput(true);

            Logger.LogInfo("Launching " + Core.Constants.AppName + "...");
            Logger.LogInfo(Core.Constants.GetVersion());
            Logger.LogInfo("Build: " + Core.Constants.BuildId);
            Logger.LogInfo("OS: " + Environment.OSVersion);
            Logger.LogInfo("OS Build: " + GetOperatingSystemBuild());
            Logger.LogInfo(DescribePowerCapabilities());
            Logger.LogInfo(StartupTimeline.Describe());

            Logger.PauseConsoleOutput(false);
        }

        /// <summary>
        /// Gets the operating system for logging purposes.
        /// </summary>
        /// <returns>Returns the string representing the current OS build.</returns>
        private static string GetOperatingSystemBuild()
        {
            return ReadBuildValue("ProductName") + " " + ReadBuildValue("DisplayVersion") + " " + ReadBuildValue("BuildLabEx");
        }

        private static string ReadBuildValue(string name)
        {
            const int Capacity = 256;
            char* buffer = stackalloc char[Capacity];
            uint size = Capacity * sizeof(char);

            fixed (char* key = Core.Constants.BuildRegistryLocation, value = name)
            {
                if (Bridge.RegGetValueW(Core.Native.Constants.HKEY_LOCAL_MACHINE, key, value, Core.Native.Constants.RRF_RT_REG_SZ, null, buffer, &size) != Core.Native.Constants.ERROR_SUCCESS)
                {
                    return string.Empty;
                }
            }

            // The size counts the terminating null character.
            int length = (int)(size / sizeof(char));
            while (length > 0 && buffer[length - 1] == '\0')
            {
                length--;
            }

            return new string(buffer, 0, length);
        }

        // The power capabilities of the system, as JSON.
        private static string DescribePowerCapabilities()
        {
            SystemPowerCapabilities capabilities = default;
            Bridge.GetPwrCapabilities(&capabilities);

            StringBuilder json = new(1024);

            AppendFlag(json, "PowerButtonPresent", capabilities.PowerButtonPresent);
            AppendFlag(json, "SleepButtonPresent", capabilities.SleepButtonPresent);
            AppendFlag(json, "LidPresent", capabilities.LidPresent);
            AppendFlag(json, "SystemS1", capabilities.SystemS1);
            AppendFlag(json, "SystemS2", capabilities.SystemS2);
            AppendFlag(json, "SystemS3", capabilities.SystemS3);
            AppendFlag(json, "SystemS4", capabilities.SystemS4);
            AppendFlag(json, "SystemS5", capabilities.SystemS5);
            AppendFlag(json, "HiberFilePresent", capabilities.HiberFilePresent);
            AppendFlag(json, "FullWake", capabilities.FullWake);
            AppendFlag(json, "VideoDimPresent", capabilities.VideoDimPresent);
            AppendFlag(json, "ApmPresent", capabilities.ApmPresent);
            AppendFlag(json, "UpsPresent", capabilities.UpsPresent);
            AppendFlag(json, "ThermalControl", capabilities.ThermalControl);
            AppendFlag(json, "ProcessorThrottle", capabilities.ProcessorThrottle);
            AppendNumber(json, "ProcessorMinThrottle", capabilities.ProcessorMinThrottle);
            AppendNumber(json, "ProcessorMaxThrottle", capabilities.ProcessorMaxThrottle);
            AppendFlag(json, "FastSystemS4", capabilities.FastSystemS4);
            AppendFlag(json, "Hiberboot", capabilities.Hiberboot);
            AppendFlag(json, "WakeAlarmPresent", capabilities.WakeAlarmPresent);
            AppendFlag(json, "AoAc", capabilities.AoAc);
            AppendFlag(json, "DiskSpinDown", capabilities.DiskSpinDown);
            AppendNumber(json, "HiberFileType", capabilities.HiberFileType);
            AppendFlag(json, "AoAcConnectivitySupported", capabilities.AoAcConnectivitySupported);
            AppendFlag(json, "SystemBatteriesPresent", capabilities.SystemBatteriesPresent);
            AppendFlag(json, "BatteriesAreShortTerm", capabilities.BatteriesAreShortTerm);

            AppendName(json, "BatteryScale").Append('[');
            AppendBatteryScale(json, capabilities.BatteryScale0).Append(',');
            AppendBatteryScale(json, capabilities.BatteryScale1).Append(',');
            AppendBatteryScale(json, capabilities.BatteryScale2).Append(']');

            AppendState(json, "AcOnLineWake", capabilities.AcOnLineWake);
            AppendState(json, "SoftLidWake", capabilities.SoftLidWake);
            AppendState(json, "RtcWake", capabilities.RtcWake);
            AppendState(json, "MinDeviceWakeState", capabilities.MinDeviceWakeState);
            AppendState(json, "DefaultLowLatencyWake", capabilities.DefaultLowLatencyWake);

            return json.Append('}').ToString();
        }

        private static StringBuilder AppendName(StringBuilder json, string name)
        {
            return json.Append(json.Length == 0 ? '{' : ',').Append('"').Append(name).Append("\":");
        }

        private static void AppendFlag(StringBuilder json, string name, byte value)
        {
            AppendName(json, name).Append(value != 0 ? "true" : "false");
        }

        private static void AppendNumber(StringBuilder json, string name, uint value)
        {
            AppendName(json, name).Append(value);
        }

        private static void AppendState(StringBuilder json, string name, SystemPowerState value)
        {
            AppendName(json, name).Append('"').Append(value.ToString()).Append('"');
        }

        private static StringBuilder AppendBatteryScale(StringBuilder json, BatteryReportingScale scale)
        {
            return json.Append("{\"Granularity\":").Append(scale.Granularity).Append(",\"Capacity\":").Append(scale.Capacity).Append('}');
        }

        // Opens the console window that Awake shows the log in when it is started on its own.
        private static void AllocateLocalConsole()
        {
            _ = Bridge.FreeConsole();
            _ = Bridge.AllocConsole();

            nint output;
            fixed (char* name = "CONOUT$")
            {
                output = Bridge.CreateFileW(
                    name,
                    Core.Native.Constants.GENERIC_READ | Core.Native.Constants.GENERIC_WRITE,
                    Core.Native.Constants.FILE_SHARE_WRITE,
                    null,
                    Core.Native.Constants.OPEN_ALWAYS,
                    0,
                    0);
            }

            _ = Bridge.SetConsoleCtrlHandler(&OnConsoleControl, 1);

            if (output != Core.Native.Constants.INVALID_HANDLE_VALUE)
            {
                _ = Bridge.SetStdHandle(Core.Native.Constants.STD_OUTPUT_HANDLE, output);
                Logger.AttachConsole(output);
            }
        }

        // Runs on a thread of the console when its window is closed, Ctrl+C is pressed in it or
        // the session ends. Exiting is the business of the main thread; this thread tells it and
        // stays out of the way. Windows ends the process when this returns, so it does not
        // return while Awake is at it.
        [UnmanagedCallersOnly]
        private static int OnConsoleControl(uint controlType)
        {
            // Without its window Awake has not got that far yet, or is on its way out already:
            // there is nobody to tell, and Windows deals with the event.
            if (TrayHelper.PostToSelf(TrayHelper.ConsoleControlMessage, controlType))
            {
                Bridge.Sleep(ConsoleExitTimeoutMilliseconds);
            }

            return 0;
        }

        private static void AwakeUnhandledExceptionCatcher(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception exception)
            {
                Logger.LogError(exception.ToString());
                Logger.LogError(exception.StackTrace);
            }
        }

        // Finds the log folders of older versions, oldest first.
        private static void StartLogCleanup()
        {
            try
            {
                string root = Logger.GetLogRootDirectory();
                if (!Directory.Exists(root))
                {
                    return;
                }

                string current = Logger.GetLogDirectory();
                string[] directories = Directory.GetDirectories(root);

                int count = 0;
                long[] created = new long[directories.Length];

                for (int i = 0; i < directories.Length; i++)
                {
                    string directory = directories[i];
                    if (string.Equals(directory, current, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Insert in order of creation.
                    long ticks = Directory.GetCreationTimeUtc(directory).Ticks;
                    int position = count++;
                    while (position > 0 && created[position - 1] > ticks)
                    {
                        created[position] = created[position - 1];
                        directories[position] = directories[position - 1];
                        position--;
                    }

                    created[position] = ticks;
                    directories[position] = directory;
                }

                if (count == 0)
                {
                    return;
                }

                Array.Resize(ref directories, Math.Min(count, MaximumOldLogDirectories));
                _oldLogDirectories = directories;
                _oldLogDirectoryIndex = 0;

                DeleteNextOldLogDirectory();
            }
            catch (Exception ex)
            {
                Logger.LogError("Error cleaning up old log folders" + Environment.NewLine + ex);
            }
        }

        private static void DeleteNextOldLogDirectory()
        {
            string[]? directories = _oldLogDirectories;
            if (directories == null || _oldLogDirectoryIndex >= directories.Length)
            {
                _oldLogDirectories = null;
                return;
            }

            string directory = directories[_oldLogDirectoryIndex++];

            try
            {
                Directory.Delete(directory, true);
                Logger.LogInfo("Deleted old log directory: " + directory);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to delete old log directory: " + directory + Environment.NewLine + ex);
            }

            if (_oldLogDirectoryIndex < directories.Length)
            {
                TrayHelper.SetTimer(TimerId.LogCleanup, LogCleanupPauseMilliseconds, LogCleanupPauseMilliseconds);
            }
            else
            {
                _oldLogDirectories = null;
            }
        }
    }
}
