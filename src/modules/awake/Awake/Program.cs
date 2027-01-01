// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Globalization;
using System.IO;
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

        private static int Main(string[] args)
        {
            try
            {
                using ETWTrace? trace = DataDiagnosticsSettings.GetEnabledValue() ? new() : null;

                LoadLanguage();
                Logger.LogInfo($"Launching {Core.Constants.AppName} with these arguments: {string.Join(' ', args)}");

                RootCommand command = CommandLine.BuildRootCommand(Run);
                ParseResult result = command.Parse(args);

                if (result.Action != command.Action)
                {
                    // Help, the version, or what is wrong with the arguments.
                    AttachToTerminal();
                }

                if (result.Action is ParseErrorAction)
                {
                    Logger.LogError(string.Join(' ', result.Errors));
                }

                int exitCode = result.Invoke(new() { EnableDefaultExceptionHandler = false });

                if (exitCode != 0)
                {
                    ReportCommand(isSuccessful: false);
                }

                return exitCode;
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
            using Mutex? instance = AcquireInstance();
            if (instance == null)
            {
                return Fail(Core.Constants.AppName + " is already running! Exiting the application.");
            }

            if (GroupPolicy.IsAwakeDisabled())
            {
                return Fail("PowerToys.Awake tried to start with a group policy setting that disables the tool. Please contact your system administrator.");
            }

            using EventWaitHandle exitEvent = new(false, EventResetMode.ManualReset, Core.Constants.ExitEventName);
            MessageLoop.WaitFor(exitEvent.SafeWaitHandle.DangerousGetHandle(), () => MessageLoop.Stop("the exit event was set"));

            int processId = options.GetValue(CommandLine.Pid);
            bool useParentPid = processId == 0 && options.GetValue(CommandLine.UseParentPid);

            if (processId == Environment.ProcessId)
            {
                return Fail(Resources.AWAKE_EXIT_BIND_TO_SELF_FAILURE_MESSAGE);
            }

            if (useParentPid)
            {
                processId = GetParentProcessId();
            }

            if ((processId != 0 || useParentPid) && !TryBindTo(processId))
            {
                return Fail(useParentPid ? Resources.AWAKE_EXIT_PARENT_BINDING_FAILURE_MESSAGE : Resources.AWAKE_EXIT_PROCESS_BINDING_FAILURE_MESSAGE);
            }

            try
            {
                MessageLoop.CreateWindow();
                KeepAwake(options, processId);
                ShowInConsole(openWindow: processId == 0 && !options.GetValue(CommandLine.NoConsole));
                ReportCommand(isSuccessful: true);
                LogSystemInformation();
                Logger.DeleteOldLogs();

                MessageLoop.Run();
                return 0;
            }
            finally
            {
                Manager.Stop();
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

        // The settings file goes before all arguments, and an end before a duration.
        private static void KeepAwake(ParseResult options, int processId)
        {
            Manager.BoundProcessId = processId;
            Manager.Settings.KeepDisplayOn = options.GetValue(CommandLine.DisplayOn);

            if (options.GetValue(CommandLine.UsePtConfig))
            {
                Manager.UsePowerToysConfig();
            }
            else if (options.GetValue(CommandLine.ExpireAt) is DateTimeOffset end)
            {
                Manager.SetExpirableKeepAwake(end);
            }
            else if ((options.GetValue(CommandLine.Duration) ?? options.GetValue(CommandLine.TimeLimit)) is uint seconds and > 0)
            {
                Manager.SetTimedKeepAwake(seconds);
            }
            else
            {
                Manager.SetIndefiniteKeepAwake();
            }
        }

        private static void ShowInConsole(bool openWindow)
        {
            if (openWindow)
            {
                ConsoleView.Open();
            }
            else if (!Manager.IsOwnedByPowerToys)
            {
                AttachToTerminal();
                Console.WriteLine(TrayIcon.Text);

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

        private static int Fail(string reason)
        {
            Logger.LogError(reason);

            AttachToTerminal();
            Console.Error.WriteLine(reason);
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

        private static int GetParentProcessId()
        {
            _ = Bridge.NtQueryInformationProcess(-1, 0, out ProcessBasicInformation information, Unsafe.SizeOf<ProcessBasicInformation>(), out _);
            return (int)information.InheritedFromUniqueProcessId;
        }

        private static void ReportCommand(bool isSuccessful) =>
            PowerToysTelemetry.Log.WriteEvent(new AwakeCLICommandEvent { CommandName = "awake", Successful = isSuccessful });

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
