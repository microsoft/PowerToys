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
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Awake.Core;
using Awake.Core.Native;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Properties;
using Awake.Telemetry;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;

namespace Awake
{
    internal sealed class Program
    {
        internal const uint SettingsTimerId = 3;

        // PowerToys can end one Awake and start the next right after.
        private const int InstanceHandoverMilliseconds = 250;

        private static readonly JsonSerializerOptions _serializerOptions = new() { IncludeFields = true };
        private static readonly ETWTrace _etwTrace = new();

        private static SettingsUtils? _settingsUtils;
        private static EventWaitHandle? _exitEventHandle;

        private static bool _startedFromPowerToys;

        private static SystemPowerCapabilities _powerCapabilities;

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

            using Mutex? instance = AcquireInstance();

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

            AppDomain.CurrentDomain.UnhandledException += AwakeUnhandledExceptionCatcher;

            if (instance == null)
            {
                // Awake is already running - there is no need for us to process
                // anything further
                return Fail(Core.Constants.AppName + " is already running! Exiting the application.");
            }
            else
            {
                if (PowerToys.GPOWrapper.GPOWrapper.GetConfiguredAwakeEnabledValue() == PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
                {
                    return Fail("PowerToys.Awake tried to start with a group policy setting that disables the tool. Please contact your system administrator.");
                }
                else
                {
                    Logger.LogInfo($"Launching {Core.Constants.AppName}...");
                    Logger.LogInfo(FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion);
                    Logger.LogInfo($"Build: {Core.Constants.BuildId}");
                    Logger.LogInfo($"OS: {Environment.OSVersion}");
                    Logger.LogInfo($"OS Build: {Manager.GetOperatingSystemBuild()}");

                    // To make it easier to diagnose future issues, let's get the
                    // system power capabilities and aggregate them in the log.
                    Bridge.GetPwrCapabilities(out _powerCapabilities);
                    Logger.LogInfo(JsonSerializer.Serialize(_powerCapabilities, _serializerOptions));

                    MessageLoop.CreateWindow();
                    TrayHelper.SetShellIcon(Core.Constants.FullAppName, TrayHelper.DefaultAwakeIcon);
                    int result = parseResult.Invoke();

                    if (result == 0)
                    {
                        LogCLITelemetry(successful: true);
                        MessageLoop.Run();
                    }

                    Manager.Stop();
                    _etwTrace.Dispose();
                    return result;
                }
            }
        }

        // Returns null when Awake is running already.
        private static Mutex? AcquireInstance()
        {
            Mutex? instance = null;

            try
            {
                instance = new Mutex(false, Core.Constants.AppName);
                return instance.WaitOne(InstanceHandoverMilliseconds) ? instance : null;
            }
            catch (AbandonedMutexException)
            {
                // The previous Awake was ended before it could give it back.
                return instance;
            }
            catch (UnauthorizedAccessException)
            {
                // The other Awake runs as administrator.
                return null;
            }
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

        [UnmanagedCallersOnly]
        private static int ExitHandler(ControlType ctrlType)
        {
            Logger.LogInfo($"Exited through handler with control type: {ctrlType}");

            // Windows ends Awake when this returns, so it leaves that to the main thread.
            Bridge.PostMessageW(MessageLoop.Window, Core.Native.Constants.WM_CLOSE, 0, 0);
            Thread.Sleep(Timeout.Infinite);
            return 1;
        }

        private static int Fail(string reason)
        {
            Logger.LogError(reason);
            LogCLITelemetry(successful: false);
            return 1;
        }

        // Makes Awake exit with the process.
        private static bool TryBindTo(int processId)
        {
            nint process = Bridge.OpenProcess(Core.Native.Constants.SYNCHRONIZE, false, processId);
            if (process == 0 || Bridge.WaitForSingleObject(process, 0) != Core.Native.Constants.WAIT_TIMEOUT)
            {
                return false;
            }

            ReportBinding("waiting for Event");
            MessageLoop.WaitFor(process, () =>
            {
                ReportBinding("Event Notified");
                MessageLoop.Stop("the bound process has ended");
            });

            return true;

            void ReportBinding(string state) => PowerToysTelemetry.Log.WriteEvent(new DebugEvent
            {
                Message = $"[{typeof(Program).Assembly.GetName()}][{nameof(TryBindTo)}]WaitForPowerToysRunner {state} powerToysPID={processId}",
            });
        }

        private static int GetParentProcessId()
        {
            _ = Bridge.NtQueryInformationProcess(-1, 0, out ProcessBasicInformation information, Unsafe.SizeOf<ProcessBasicInformation>(), out _);
            return (int)information.InheritedFromUniqueProcessId;
        }

        private static int HandleCommandLineArguments(bool usePtConfig, bool displayOn, uint timeLimit, int pid, string expireAt, bool useParentPid)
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

            _exitEventHandle = new EventWaitHandle(false, EventResetMode.ManualReset, PowerToys.Interop.Constants.AwakeExitEvent());
            MessageLoop.WaitFor(_exitEventHandle.SafeWaitHandle.DangerousGetHandle(), () => MessageLoop.Stop("the exit event was set"));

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
                        if (!TryBindTo(pid))
                        {
                            return Fail(Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE);
                        }

                        Logger.LogInfo($"Bound to target process while also using PowerToys settings: {pid}");
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError($"There was a problem with the configuration file. Make sure it exists. {ex.Message}");
                }
            }
            else if (pid != 0 || useParentPid)
            {
                return HandleProcessScopedKeepAwake(pid, useParentPid, displayOn);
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

            return 0;
        }

        /// <summary>
        /// Start a process-scoped keep-awake session. The application will keep the system awake
        /// indefinitely until the target process terminates.
        /// </summary>
        /// <param name="pid">The explicit process ID to monitor.</param>
        /// <param name="useParentPid">A flag indicating whether the application should monitor its
        /// parent process.</param>
        /// <param name="displayOn">Whether to keep the display on during the session.</param>
        private static int HandleProcessScopedKeepAwake(int pid, bool useParentPid, bool displayOn)
        {
            // We prioritize a user-provided PID over the parent PID. If both are given on the
            // command line, the --pid value will be used.
            int targetPid = pid != 0 ? pid : GetParentProcessId();

            if (targetPid == Environment.ProcessId)
            {
                return Fail(Resources.AWAKE_EXIT_BIND_TO_SELF_FAILURE_MESSAGE);
            }

            if (!TryBindTo(targetPid))
            {
                return Fail(pid != 0 ? Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE : Resources.AWAKE_EXIT_PARENT_BINDING_FAILURE_MESSAGE);
            }

            Logger.LogInfo($"Bound to target process: {targetPid}");

            // Sets the keep-awake plan and updates the tray icon.
            Manager.SetIndefiniteKeepAwake(displayOn, targetPid);
            return 0;
        }

        private static unsafe void AllocateLocalConsole()
        {
            Manager.AllocateConsole();
            Bridge.SetConsoleCtrlHandler(&ExitHandler, true);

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
            nint change = Bridge.FindFirstChangeNotificationW(
                Path.GetDirectoryName(settingsPath)!,
                false,
                Core.Native.Constants.FILE_NOTIFY_CHANGE_FILE_NAME | Core.Native.Constants.FILE_NOTIFY_CHANGE_LAST_WRITE);

            if (change == Core.Native.Constants.INVALID_HANDLE_VALUE)
            {
                Logger.LogError($"Changes to {settingsPath} will go unnoticed.");
                return;
            }

            MessageLoop.WaitFor(change, () =>
            {
                Bridge.FindNextChangeNotification(change);

                // Windows reports a single save several times. This waits for the last one.
                Bridge.SetTimer(MessageLoop.Window, SettingsTimerId, 25, 0);
            });
        }

        private static void InitializeSettings()
        {
            AwakeSettings settings = Manager.ModuleSettings?.GetSettings<AwakeSettings>(Core.Constants.AppName) ?? new AwakeSettings();
            TrayHelper.SetTray(settings, _startedFromPowerToys);
        }

        internal static void HandleAwakeConfigChange()
        {
            Bridge.KillTimer(MessageLoop.Window, SettingsTimerId);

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

                Manager.SetAllowDisplayOffWhileLocked(settings.Properties.AllowDisplayOffWhileLocked);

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

                            // Return here - the change to the file will re-trigger ProcessSettings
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

                TrayHelper.SetTray(settings, _startedFromPowerToys);
            }
            catch (Exception ex)
            {
                Logger.LogError($"There was a problem reading the configuration file. Error: {ex.GetType()} {ex.Message}");
            }
        }
    }
}
