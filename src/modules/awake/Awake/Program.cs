// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Awake.Core;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Properties;
using Awake.Telemetry;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;

namespace Awake
{
    internal sealed class Program
    {
        private static readonly JsonSerializerOptions _serializerOptions = new() { IncludeFields = true };
        private static readonly ETWTrace _etwTrace = new();

        private static FileSystemWatcher? _watcher;
        private static SettingsUtils? _settingsUtils;
        private static EventWaitHandle? _exitEventHandle;
        private static RegisteredWaitHandle? _registeredWaitHandle;

        private static bool _startedFromPowerToys;

        public static Mutex? LockMutex { get; set; }

        private static ConsoleEventHandler? _handler;
        private static SystemPowerCapabilities _powerCapabilities;

        [STAThread]
        private static int Main(string[] args)
        {
            Logger.InitializeLogger(Path.Combine("\\", Core.Constants.AppName, "Logs"));

            var rootCommand = BuildRootCommand();

            Bridge.AttachConsole(Core.Native.Constants.ATTACH_PARENT_PROCESS);

            var parseResult = rootCommand.Parse(args);

            if (parseResult.Tokens.Any(t => t.Value.ToLowerInvariant() is "--help" or "-h" or "-?"))
            {
                // Print help and exit.
                return parseResult.Invoke();
            }

            if (parseResult.Errors.Count > 0)
            {
                // Shows errors and returns non-zero.
                LogCLITelemetry(successful: false);
                return parseResult.Invoke();
            }

            if (parseResult.Action != rootCommand.Action)
            {
                return parseResult.Invoke();
            }

            _settingsUtils = SettingsUtils.Default;

            LockMutex = new Mutex(true, Core.Constants.AppName, out bool instantiated);

            try
            {
                string appLanguage = LanguageHelper.LoadLanguage();
                if (!string.IsNullOrEmpty(appLanguage))
                {
                    Thread.CurrentThread.CurrentUICulture = new CultureInfo(appLanguage);
                }
            }
            catch (CultureNotFoundException ex)
            {
                Logger.LogError("CultureNotFoundException: " + ex.Message);
            }

            // Note: dispose (rather than ReleaseMutex) here because ProcessExit runs on a
            // different thread than the one that acquired the mutex, and ReleaseMutex requires
            // the owning thread. Disposing closes the handle and the OS releases ownership on exit.
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    LockMutex?.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.LogError("Failed to dispose the single-instance mutex on exit: " + ex.Message);
                }
            };
            AppDomain.CurrentDomain.UnhandledException += AwakeUnhandledExceptionCatcher;

            if (!instantiated)
            {
                // Awake is already running - there is no need for us to process
                // anything further
                LogCLITelemetry(successful: false);
                Exit(Core.Constants.AppName + " is already running! Exiting the application.", 1);
                return 1;
            }

            if (PowerToys.GPOWrapper.GPOWrapper.GetConfiguredAwakeEnabledValue() == PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                LogCLITelemetry(successful: false);
                Exit("PowerToys.Awake tried to start with a group policy setting that disables the tool. Please contact your system administrator.", 1);
                return 1;
            }

            Logger.LogInfo($"Launching {Core.Constants.AppName}...");
            Logger.LogInfo(FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion);
            Logger.LogInfo($"Build: {Core.Constants.BuildId}");
            Logger.LogInfo($"OS: {Environment.OSVersion}");
            Logger.LogInfo($"OS Build: {Manager.GetOperatingSystemBuild()}");

            TaskScheduler.UnobservedTaskException += (sender, args) =>
            {
                Trace.WriteLine($"Task scheduler error: {args.Exception.Message}"); // somebody forgot to check!
                args.SetObserved();
            };

            // To make it easier to diagnose future issues, let's get the
            // system power capabilities and aggregate them in the log.
            Bridge.GetPwrCapabilities(out _powerCapabilities);
            Logger.LogInfo(JsonSerializer.Serialize(_powerCapabilities, _serializerOptions));

            // Hand control to the WinUI runtime. The callback runs on the dispatcher thread;
            // we create the AwakeApp there (which creates the tray icon) and then invoke the
            // existing System.CommandLine handler from the UI thread. The handler only runs after
            // the app exists, so resolve the PID binding (which decides whether the flyout may
            // offer Exit) from the parse result up front.
            _startedFromPowerToys = parseResult.GetValue<int>("--pid") != 0 || parseResult.GetValue<bool>("--use-parent-pid");

            WinRT.ComWrappersSupport.InitializeComWrappers();

            Microsoft.UI.Xaml.Application.Start((_) =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);

                var app = new AwakeApp(_startedFromPowerToys);

                // Defer the handler invocation until after AwakeApp.OnLaunched has run.
                DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
                {
                    try
                    {
                        int handlerResult = parseResult.Invoke();
                        LogCLITelemetry(successful: handlerResult == 0);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"Unhandled exception while invoking command handler: {ex}");
                        LogCLITelemetry(successful: false);
                    }
                });
            });

            return Environment.ExitCode;
        }

        private static RootCommand BuildRootCommand()
        {
            Logger.LogInfo("Parsing parameters...");

            Option<bool> configOption = new("--use-pt-config", "-c")
            {
                Description = Resources.AWAKE_CMD_HELP_CONFIG_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            Option<bool> displayOption = new("--display-on", "-d")
            {
                Description = Resources.AWAKE_CMD_HELP_DISPLAY_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            Option<uint> timeOption = new("--time-limit", "-t")
            {
                Description = Resources.AWAKE_CMD_HELP_TIME_OPTION,
                DefaultValueFactory = _ => 0,
                Arity = ArgumentArity.ExactlyOne,
                Required = false,
            };

            Option<int> pidOption = new("--pid", "-p")
            {
                Description = Resources.AWAKE_CMD_HELP_PID_OPTION,
                DefaultValueFactory = _ => 0,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            Option<string> expireAtOption = new("--expire-at", "-e")
            {
                Description = Resources.AWAKE_CMD_HELP_EXPIRE_AT_OPTION,
                DefaultValueFactory = _ => string.Empty,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            Option<bool> parentPidOption = new("--use-parent-pid", "-u")
            {
                Description = Resources.AWAKE_CMD_PARENT_PID_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            timeOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !uint.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"Interval in --time-limit could not be parsed correctly. Check that the value is valid and doesn't exceed 4,294,967,295. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            pidOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !int.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"PID value in --pid could not be parsed correctly. Check that the value is valid and falls within the boundaries of Windows PID process limits. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            expireAtOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !DateTimeOffset.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"Date and time value in --expire-at could not be parsed correctly. Check that the value is valid date and time. Refer to https://aka.ms/powertoys/awake for format examples. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            RootCommand? rootCommand =
            [
                configOption,
                displayOption,
                timeOption,
                pidOption,
                expireAtOption,
                parentPidOption,
            ];

            rootCommand.Description = Core.Constants.AppName;
            rootCommand.SetAction(parseResult => HandleCommandLineArguments(
                parseResult.GetValue(configOption),
                parseResult.GetValue(displayOption),
                parseResult.GetValue(timeOption),
                parseResult.GetValue(pidOption),
                parseResult.GetValue(expireAtOption) ?? string.Empty,
                parseResult.GetValue(parentPidOption)));

            return rootCommand;
        }

        private static void LogCLITelemetry(bool successful)
        {
            try
            {
                PowerToysTelemetry.Log.WriteEvent(new AwakeCLICommandEvent
                {
                    CommandName = "awake",
                    Successful = successful,
                });
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to log CLI telemetry: {ex.Message}");
            }
        }

        private static void AwakeUnhandledExceptionCatcher(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception exception)
            {
                Logger.LogError(exception.ToString());
                Logger.LogError(exception.StackTrace);
            }
        }

        private static bool ExitHandler(ControlType ctrlType)
        {
            Logger.LogInfo($"Exited through handler with control type: {ctrlType}");
            Exit(Resources.AWAKE_EXIT_MESSAGE, Environment.ExitCode);
            return false;
        }

        private static void Exit(string message, int exitCode)
        {
            _etwTrace?.Dispose();
            DisposeFileSystemWatcher();
            _registeredWaitHandle?.Unregister(null);
            _exitEventHandle?.Dispose();
            Logger.LogInfo(message);
            Manager.CompleteExit(exitCode);
        }

        private static void DisposeFileSystemWatcher()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        private static bool ProcessExists(int processId)
        {
            if (processId <= 0)
            {
                return false;
            }

            try
            {
                // Throws if the Process ID is not found.
                using var p = Process.GetProcessById(processId);
                return !p.HasExited;
            }
            catch (ArgumentException)
            {
                // Process with the specified ID is not running
                return false;
            }
            catch (InvalidOperationException ex)
            {
                // Process has exited or cannot be accessed
                Logger.LogInfo($"Process {processId} cannot be accessed: {ex.Message}");
                return false;
            }
        }

        private static void HandleCommandLineArguments(bool usePtConfig, bool displayOn, uint timeLimit, int pid, string expireAt, bool useParentPid)
        {
            if (pid == 0 && !useParentPid)
            {
                Logger.LogInfo("No PID specified. Allocating console...");
                Bridge.FreeConsole();
                AllocateLocalConsole();
            }
            else
            {
                Logger.LogInfo("Starting with PID binding.");
                _startedFromPowerToys = true;
            }

            Logger.LogInfo($"The value for --use-pt-config is: {usePtConfig}");
            Logger.LogInfo($"The value for --display-on is: {displayOn}");
            Logger.LogInfo($"The value for --time-limit is: {timeLimit}");
            Logger.LogInfo($"The value for --pid is: {pid}");
            Logger.LogInfo($"The value for --expire-at is: {expireAt}");
            Logger.LogInfo($"The value for --use-parent-pid is: {useParentPid}");

            // Start the monitor thread that will be used to track the current state.
            Manager.StartMonitor();

            _exitEventHandle = new EventWaitHandle(false, EventResetMode.ManualReset, PowerToys.Interop.Constants.AwakeExitEvent());
            _registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                _exitEventHandle,
                (state, timedOut) => Exit(Resources.AWAKE_EXIT_SIGNAL_MESSAGE, 0),
                null,
                Timeout.Infinite,
                executeOnlyOnce: true);

            if (usePtConfig)
            {
                // Configuration file is used, therefore we disregard any other command-line parameter
                // and instead watch for changes in the file. This is used as a priority against all other arguments,
                // so if --use-pt-config is applied the rest of the arguments are irrelevant.
                Manager.IsUsingPowerToysConfig = true;

                try
                {
                    string? settingsPath = _settingsUtils!.GetSettingsFilePath(Core.Constants.AppName);

                    Logger.LogInfo($"Reading configuration file: {settingsPath}");

                    if (!File.Exists(settingsPath))
                    {
                        Logger.LogError("The settings file does not exist. Scaffolding default configuration...");

                        AwakeSettings scaffoldSettings = new();
                        _settingsUtils.SaveSettings(JsonSerializer.Serialize(scaffoldSettings), Core.Constants.AppName);
                    }

                    ScaffoldConfiguration(settingsPath);

                    if (pid != 0)
                    {
                        if (!ProcessExists(pid))
                        {
                            Logger.LogError($"PID {pid} does not exist or is not accessible. Exiting.");
                            Exit(Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE, 1);
                        }

                        Logger.LogInfo($"Bound to target process while also using PowerToys settings: {pid}");

                        RunnerHelper.WaitForPowerToysRunner(pid, () =>
                        {
                            Logger.LogInfo($"Triggered PID-based exit handler for PID {pid}.");
                            Exit(Resources.AWAKE_EXIT_BINDING_HOOK_MESSAGE, 0);
                        });
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"There was a problem with the configuration file. Make sure it exists. {ex.Message}");
                }
            }
            else if (pid != 0 || useParentPid)
            {
                HandleProcessScopedKeepAwake(pid, useParentPid, displayOn);
            }
            else
            {
                // Date-based binding takes precedence over timed configuration, so we want to
                // check for that first.
                if (!string.IsNullOrWhiteSpace(expireAt))
                {
                    try
                    {
                        DateTimeOffset expirationDateTime = DateTimeOffset.Parse(expireAt, CultureInfo.CurrentCulture);
                        Logger.LogInfo($"Operating in thread ID {Environment.CurrentManagedThreadId}.");
                        Manager.SetExpirableKeepAwake(expirationDateTime, displayOn);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"Could not parse date string {expireAt} into a DateTimeOffset object.");
                        Logger.LogError(ex.Message);
                    }
                }
                else
                {
                    AwakeMode mode = timeLimit <= 0 ? AwakeMode.INDEFINITE : AwakeMode.TIMED;

                    if (mode == AwakeMode.INDEFINITE)
                    {
                        Manager.SetIndefiniteKeepAwake(displayOn);
                    }
                    else
                    {
                        Manager.SetTimedKeepAwake(timeLimit, displayOn);
                    }
                }
            }
        }

        /// <summary>
        /// Start a process-scoped keep-awake session. The application will keep the system awake
        /// indefinitely until the target process terminates.
        /// </summary>
        /// <param name="pid">The explicit process ID to monitor.</param>
        /// <param name="useParentPid">A flag indicating whether the application should monitor its
        /// parent process.</param>
        /// <param name="displayOn">Whether to keep the display on during the session.</param>
        private static void HandleProcessScopedKeepAwake(int pid, bool useParentPid, bool displayOn)
        {
            int targetPid = 0;

            // We prioritize a user-provided PID over the parent PID. If both are given on the
            // command line, the --pid value will be used.
            if (pid != 0)
            {
                if (pid == Environment.ProcessId)
                {
                    Logger.LogError("Awake cannot bind to itself, as this would lead to an indefinite keep-awake state.");
                    Exit(Resources.AWAKE_EXIT_BIND_TO_SELF_FAILURE_MESSAGE, 1);
                }

                if (!ProcessExists(pid))
                {
                    Logger.LogError($"PID {pid} does not exist or is not accessible. Exiting.");
                    Exit(Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE, 1);
                }

                targetPid = pid;
            }
            else if (useParentPid)
            {
                targetPid = Manager.GetParentProcess()?.Id ?? 0;

                if (targetPid == 0)
                {
                    // The parent process could not be identified.
                    Logger.LogError("Failed to identify a parent process for binding.");
                    Exit(Resources.AWAKE_EXIT_PARENT_BINDING_FAILURE_MESSAGE, 1);
                }
            }

            // We have a valid non-zero PID to monitor.
            Logger.LogInfo($"Bound to target process: {targetPid}");

            // Sets the keep-awake plan and updates the tray icon.
            Manager.SetIndefiniteKeepAwake(displayOn, targetPid);

            // Synchronize with the target process, and trigger Exit() when it finishes.
            RunnerHelper.WaitForPowerToysRunner(targetPid, () =>
            {
                Logger.LogInfo($"Triggered PID-based exit handler for PID {targetPid}.");
                Exit(Resources.AWAKE_EXIT_BINDING_HOOK_MESSAGE, 0);
            });
        }

        private static void AllocateLocalConsole()
        {
            Manager.AllocateConsole();

            _handler = new ConsoleEventHandler(ExitHandler);
            Manager.SetConsoleControlHandler(_handler, true);

            Trace.Listeners.Add(new ConsoleTraceListener());
        }

        private static void ScaffoldConfiguration(string settingsPath)
        {
            try
            {
                SetupFileSystemWatcher(settingsPath);
                InitializeSettings();
                ProcessSettings();
            }
            catch (Exception ex)
            {
                Logger.LogError($"An error occurred scaffolding the configuration. Error details: {ex.Message}");
            }
        }

        private static void SetupFileSystemWatcher(string settingsPath)
        {
            string directory = Path.GetDirectoryName(settingsPath)!;
            string fileName = Path.GetFileName(settingsPath);

            _watcher = new FileSystemWatcher
            {
                Path = directory,
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                Filter = fileName,
            };

            Observable.Merge(
                Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                    h => _watcher.Changed += h,
                    h => _watcher.Changed -= h),
                Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                    h => _watcher.Created += h,
                    h => _watcher.Created -= h))
            .Throttle(TimeSpan.FromMilliseconds(25))
            .SubscribeOn(TaskPoolScheduler.Default)
            .Select(e => e.EventArgs)
            .Subscribe(HandleAwakeConfigChange);
        }

        private static void InitializeSettings()
        {
            // The flyout reads CustomTrayTimes directly from settings on open, so there's
            // nothing for us to push at startup beyond logging that the settings exist.
            _ = Manager.ModuleSettings?.GetSettings<AwakeSettings>(Core.Constants.AppName) ?? new AwakeSettings();
        }

        private static void HandleAwakeConfigChange(FileSystemEventArgs fileEvent)
        {
            try
            {
                Logger.LogInfo("Detected a settings file change. Updating configuration...");
                ProcessSettings();
            }
            catch (Exception e)
            {
                Logger.LogError($"Could not handle Awake configuration change. Error: {e.Message}");
            }
        }

        private static void ProcessSettings()
        {
            try
            {
                AwakeSettings settings = _settingsUtils!.GetSettings<AwakeSettings>(Core.Constants.AppName)
                    ?? throw new InvalidOperationException("Settings are null.");

                Logger.LogInfo($"Identified custom time shortcuts for the tray: {settings.Properties.CustomTrayTimes.Count}");

                AwakeApp.Current?.SetActivationShortcut(settings.Properties.ActivationShortcut);

                Manager.SetAllowDisplayOffWhileLocked(settings.Properties.AllowDisplayOffWhileLocked);

                // A settings write that only changes the screen options (from the flyout or from
                // Settings) must not restart the running countdown or drop an app binding, so keep the
                // current session and just update its display requirement when the mode is unchanged.
                if (IsSameSessionAsRunning(settings.Properties))
                {
                    Manager.ApplyDisplaySetting(settings.Properties.KeepDisplayOn);
                    return;
                }

                switch (settings.Properties.Mode)
                {
                    case AwakeMode.PASSIVE:
                        Manager.SetPassiveKeepAwake();
                        break;

                    case AwakeMode.INDEFINITE:
                        Manager.SetIndefiniteKeepAwake(settings.Properties.KeepDisplayOn);
                        break;

                    case AwakeMode.TIMED:
                        uint computedTime = (settings.Properties.IntervalHours * 3600) + (settings.Properties.IntervalMinutes * 60);
                        Manager.SetTimedKeepAwake(computedTime, settings.Properties.KeepDisplayOn);
                        break;

                    case AwakeMode.EXPIRABLE:
                        // When we are loading from the settings file, let's make sure that we never
                        // get users in a state where the expirable keep-awake is in the past.
                        if (settings.Properties.ExpirationDateTime <= DateTimeOffset.Now)
                        {
                            settings.Properties.ExpirationDateTime = DateTimeOffset.Now.AddMinutes(5);
                            _settingsUtils.SaveSettings(JsonSerializer.Serialize(settings), Core.Constants.AppName);

                            // Return here - the FileSystemWatcher will re-trigger ProcessSettings
                            // with the corrected expiration time, which will then call SetExpirableKeepAwake.
                            // This matches the pattern used by mode setters (e.g., SetExpirableKeepAwake line 292).
                            return;
                        }

                        Manager.SetExpirableKeepAwake(settings.Properties.ExpirationDateTime, settings.Properties.KeepDisplayOn);
                        break;

                    default:
                        Logger.LogError("Unknown mode of operation. Check config file.");
                        break;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"There was a problem reading the configuration file. Error: {ex.GetType()} {ex.Message}");
            }
        }

        private static bool IsSameSessionAsRunning(AwakeProperties properties)
        {
            // An app binding is session-only and not written to settings; keep it unless the
            // session settings changed since it started (e.g. a new mode was picked in Settings).
            if (Manager.IsProcessBound)
            {
                return Manager.IsProcessBindingUnchangedBy(properties);
            }

            if (properties.Mode != Manager.CurrentOperatingMode)
            {
                return false;
            }

            return properties.Mode switch
            {
                AwakeMode.INDEFINITE => true,
                AwakeMode.TIMED => Manager.HasActiveTimer
                    && Manager.TimedSessionSeconds == (properties.IntervalHours * 3600) + (properties.IntervalMinutes * 60),
                AwakeMode.EXPIRABLE => Manager.HasActiveTimer && Manager.ExpireAt == properties.ExpirationDateTime,
                _ => false,
            };
        }
    }
}
