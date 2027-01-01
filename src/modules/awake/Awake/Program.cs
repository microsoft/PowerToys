// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;

using Awake.Core;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Properties;
using Awake.Telemetry;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;
using Microsoft.Win32;

using static Awake.Core.Native.Constants;

namespace Awake
{
    internal static class Program
    {
        // PowerToys can end one Awake and start the next right after.
        private const int InstanceHandoverMilliseconds = 250;

        private const nint CurrentProcess = -1;

        // For telemetry.
        private static string _commandName = "awake";

        /// <summary>
        /// Gets the language of Windows. PowerToys may have another one.
        /// </summary>
        internal static CultureInfo WindowsLanguage { get; private set; } = CultureInfo.InvariantCulture;

        private static int Main(string[] args)
        {
            try
            {
                using ETWTrace? trace = DataDiagnosticsSettings.GetEnabledValue() ? new() : null;

                LoadLanguage();
                Logger.LogInfo($"Launching {Core.Constants.AppName} with these arguments: {string.Join(' ', args)}");

                Command command = CommandLine.BuildCommand(Run);
                ParseResult result = command.Parse(args);

                if (result.CommandResult.Command != command)
                {
                    _commandName = result.CommandResult.Command.Name;
                }

                if (result.Action != command.Action)
                {
                    // Help, the version, or what is wrong with the arguments.
                    AttachToTerminal();
                }

                if (result.Action is ParseErrorAction)
                {
                    Logger.LogError(string.Join(' ', result.Errors));
                    ReportCommand(isSuccessful: false);
                }

                return result.Invoke(new() { EnableDefaultExceptionHandler = false });
            }
            catch (Exception e)
            {
                Logger.LogError("Awake has to stop.", e);
                return 1;
            }
        }

        // The language chosen in the PowerToys settings. Without one, Awake speaks the language of Windows.
        private static void LoadLanguage()
        {
            WindowsLanguage = CultureInfo.CurrentUICulture;
            string file = Path.Combine(Core.Constants.PowerToysFolder, "language.json");

            if (!File.Exists(file))
            {
                return;
            }

            try
            {
                using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(file));

                if (settings.RootElement.GetProperty("language").GetString() is { Length: > 0 } language)
                {
                    CultureInfo.CurrentUICulture = new CultureInfo(language);
                }
            }
            catch (Exception e)
            {
                Logger.LogError($"Could not use the language in {file}.", e);
            }
        }

        private static int Run(ParseResult options)
        {
            if (options.CommandResult.Command == CommandLine.Status)
            {
                // Scripts look at the exit code.
                return ShowState() == 0 && RunningAwake.IsKeepingComputerAwake ? 0 : 1;
            }

            (TrayCommands mode, long value) = CommandLine.GetMode(options);
            bool isUsingConfig = options.GetValue(CommandLine.UsePtConfig);
            int processId = options.GetValue(CommandLine.Pid);
            bool useParentPid = processId == 0 && options.GetValue(CommandLine.UseParentPid);
            bool canChangeRunning = !isUsingConfig && processId == 0 && !useParentPid;

            if (mode == TrayCommands.TC_MODE_INDEFINITE && !isUsingConfig && !GroupPolicy.IsIndefiniteModeAllowed)
            {
                return Fail(Resources.AWAKE_END_REQUIRED);
            }

            if (canChangeRunning && RunningAwake.Exists)
            {
                return ChangeRunning();
            }

            if (mode == TrayCommands.TC_MODE_PASSIVE)
            {
                // There is nothing to turn off.
                return ShowState();
            }

            using Mutex? instance = AcquireInstance();
            if (instance == null)
            {
                // It may have started a moment ago.
                return canChangeRunning && RunningAwake.Exists ? ChangeRunning() : Fail(Core.Constants.AppName + " is already running! Exiting the application.");
            }

            if (GroupPolicy.IsAwakeDisabled())
            {
                return Fail("PowerToys.Awake tried to start with a group policy setting that disables the tool. Please contact your system administrator.");
            }

            using EventWaitHandle exitEvent = new(false, EventResetMode.ManualReset, Core.Constants.ExitEventName);
            MessageLoop.WaitFor(exitEvent.SafeWaitHandle.DangerousGetHandle(), () => MessageLoop.Stop("the exit event was set"));

            if (processId == Environment.ProcessId)
            {
                return Fail(Resources.AWAKE_EXIT_BIND_TO_SELF_FAILURE_MESSAGE);
            }

            if (useParentPid)
            {
                // The command on the PATH runs Awake for another process.
                processId = GetParentProcessId(GetCommand()?.Handle ?? CurrentProcess);
            }

            if ((processId != 0 || useParentPid) && !TryBindTo(processId))
            {
                return Fail(useParentPid ? Resources.AWAKE_EXIT_PARENT_BINDING_FAILURE_MESSAGE : Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE);
            }

            try
            {
                MessageLoop.CreateWindow();
                Manager.BoundProcessId = processId;

                if (isUsingConfig)
                {
                    // It goes before all other arguments.
                    Manager.UsePowerToysConfig();
                }
                else
                {
                    Manager.Settings.KeepDisplayOn = options.GetValue(CommandLine.DisplayOn) == true;
                    Manager.OnTrayCommand(mode, value);
                }

                ShowInConsole(withChoices: processId == 0 && !options.GetValue(CommandLine.NoConsole));
                ReportCommand(isSuccessful: true);
                LogSystemInformation();
                Logger.DeleteOldLogs();

                MessageLoop.Run();
                return 0;
            }
            finally
            {
                Manager.Stop();
                ConsoleView.Close();
            }

            int ChangeRunning()
            {
                RunningAwake.Change(mode, value, options.GetValue(CommandLine.DisplayOn));
                return ShowState();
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

        private static void ShowInConsole(bool withChoices)
        {
            if (Manager.IsOwnedByPowerToys)
            {
                return;
            }

            // The terminal waits for the command on the PATH, which waits for Awake.
            bool isTerminalWaiting = GetCommand() != null;

            if (withChoices && !isTerminalWaiting)
            {
                ConsoleView.Open(inTerminal: false);
                return;
            }

            AttachToTerminal();

            if (withChoices && !Console.IsOutputRedirected)
            {
                ConsoleView.Open(inTerminal: true);
                return;
            }

            Console.WriteLine(TrayIcon.Text);

            if (isTerminalWaiting)
            {
                ConsoleView.StopOnConsoleControl();
            }
            else
            {
                // Ctrl+C there is meant for something else.
                Bridge.FreeConsole();
            }
        }

        // The terminal does not wait for Awake, so its next prompt may be there already.
        private static void AttachToTerminal()
        {
            nint output = Bridge.GetStdHandle(STD_OUTPUT_HANDLE);
            nint error = Bridge.GetStdHandle(STD_ERROR_HANDLE);

            // Attaching does not replace an invalid handle.
            Bridge.SetStdHandle(STD_OUTPUT_HANDLE, 0);
            Bridge.SetStdHandle(STD_ERROR_HANDLE, 0);
            bool isAttached = Bridge.AttachConsole(ATTACH_PARENT_PROCESS);

            // The valid ones may lead to a file or to another program.
            if (output is not 0 and not INVALID_HANDLE_VALUE)
            {
                Bridge.SetStdHandle(STD_OUTPUT_HANDLE, output);
            }

            if (error is not 0 and not INVALID_HANDLE_VALUE)
            {
                Bridge.SetStdHandle(STD_ERROR_HANDLE, error);
            }

            if (isAttached && !Console.IsOutputRedirected && Console.CursorLeft > 0)
            {
                Console.WriteLine();
            }
        }

        private static int ShowState()
        {
            if (RunningAwake.GetState() is not string state)
            {
                return Fail("The Awake that is running did not answer.");
            }

            AttachToTerminal();
            Console.WriteLine(state);
            ReportCommand(isSuccessful: true);
            return 0;
        }

        private static int Fail(string reason)
        {
            Logger.LogError(reason);

            AttachToTerminal();
            Console.Error.WriteLine(reason);
            ReportCommand(isSuccessful: false);
            return 1;
        }

        // Makes Awake exit with the process.
        private static bool TryBindTo(int processId)
        {
            nint process = Bridge.OpenProcess(SYNCHRONIZE, false, processId);
            if (process == 0 || Bridge.WaitForSingleObject(process, 0) != WAIT_TIMEOUT)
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

        // The command on the PATH, if it started Awake.
        private static Process? GetCommand()
        {
            int parentId = GetParentProcessId(CurrentProcess);
            return Process.GetProcessesByName(CommandLine.Name).FirstOrDefault(command => command.Id == parentId);
        }

        private static int GetParentProcessId(nint process)
        {
            _ = Bridge.NtQueryInformationProcess(process, 0, out ProcessBasicInformation information, Unsafe.SizeOf<ProcessBasicInformation>(), out _);
            return (int)information.InheritedFromUniqueProcessId;
        }

        private static void ReportCommand(bool isSuccessful) =>
            PowerToysTelemetry.Log.WriteEvent(new AwakeCLICommandEvent { CommandName = _commandName, Successful = isSuccessful });

        // To make it easier to diagnose issues.
        private static void LogSystemInformation()
        {
            Logger.LogInfo($"Version: {Core.Constants.Version}, build: {Core.Constants.BuildId}");
            Logger.LogInfo($"OS: {Environment.OSVersion}, {GetBuildValue("ProductName")} {GetBuildValue("DisplayVersion")} {GetBuildValue("BuildLabEx")}");

            Bridge.GetPwrCapabilities(out SystemPowerCapabilities capabilities);
            Logger.LogInfo(JsonSerializer.Serialize(capabilities, AwakeJsonContext.Default.SystemPowerCapabilities));

            static object? GetBuildValue(string name) => Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", name, null);
        }
    }
}
