// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;

namespace ManagedCommon
{
    /// <summary>
    /// Handles a module app opened directly (for example from its Start entry) instead of by the runner.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static class ModuleDirectLaunch
    {
        internal const string ElevationAttemptedArgument = "--elevation-attempted";

        private const int ErrorCancelled = 1223;

        /// <summary>
        /// Opens PowerToys Settings when the module is off, and relaunches the app elevated when the module's
        /// "Launch as administrator" setting is on. Launches from the runner are left unchanged.
        /// </summary>
        /// <param name="args">The process arguments.</param>
        /// <param name="moduleKey">The module's key in PowerToys settings, for example "Hosts".</param>
        /// <param name="enabledByPolicy">Whether Group Policy forces the module on.</param>
        /// <param name="openSettings">Opens PowerToys Settings at the module's page.</param>
        /// <param name="isAlreadyRunning">Whether another instance of the app is open.</param>
        /// <returns>true if this process should exit.</returns>
        public static bool TryHandOff(string[] args, string moduleKey, bool enabledByPolicy, Action openSettings, Func<bool> isAlreadyRunning)
        {
            if (!IsDirectLaunch(args))
            {
                return false;
            }

            if (!enabledByPolicy && !IsModuleEnabled(ReadSettings(GetGeneralSettingsPath()), moduleKey))
            {
                Logger.LogInfo($"{moduleKey} is turned off in PowerToys. Opening Settings instead.");
                openSettings();
                return true;
            }

            // An open instance will be activated instead, so don't ask for admin first.
            if (IsElevated() || !LaunchAsAdministrator(ReadSettings(GetModuleSettingsPath(moduleKey))) || isAlreadyRunning())
            {
                return false;
            }

            return TryRelaunchAsAdministrator(args);
        }

        /// <summary>
        /// Requests foreground activation of the registered instance without redirecting activation payloads
        /// or requesting administrator rights in this process.
        /// </summary>
        /// <param name="processId">The process ID returned by the module's single-instance registration.</param>
        public static void ActivateExistingInstance(uint processId)
        {
            try
            {
                using var process = Process.GetProcessById(checked((int)processId));
                bool requested = TryActivateExistingWindow(
                    () =>
                    {
                        process.Refresh();
                        return process.MainWindowHandle;
                    },
                    NativeMethods.IsIconic,
                    handle => NativeMethods.ShowWindowAsync(handle, 9 /* SW_RESTORE */),
                    handle => NativeMethods.GetForegroundWindow() == handle || NativeMethods.SetForegroundWindow(handle) != IntPtr.Zero,
                    () => Thread.Sleep(100));

                if (!requested)
                {
                    Logger.LogWarning($"Couldn't activate the existing module instance (PID {processId}).");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                Logger.LogWarning($"Couldn't activate the existing module instance (PID {processId}): {ex.Message}");
            }
        }

        internal static bool TryActivateExistingWindow(
            Func<IntPtr> getWindow,
            Func<IntPtr, bool> isMinimized,
            Func<IntPtr, bool> restoreWindow,
            Func<IntPtr, bool> activateWindow,
            Action waitForWindow)
        {
            // Registration precedes WinUI window creation. Bound retries so a hung or exiting owner
            // cannot leave the second process waiting indefinitely.
            const int attempts = 50;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                var handle = getWindow();
                if (handle != IntPtr.Zero)
                {
                    if (isMinimized(handle) && !restoreWindow(handle))
                    {
                        return false;
                    }

                    return activateWindow(handle);
                }

                if (attempt < attempts - 1)
                {
                    waitForWindow();
                }
            }

            return false;
        }

        // The runner passes its process ID as the last argument.
        internal static bool IsDirectLaunch(string[] args) =>
            (args.Length == 0 || !int.TryParse(args[^1], out _)) && Array.IndexOf(args, ElevationAttemptedArgument) < 0;

        internal static string[] GetRelaunchArguments(string[] args) => [ElevationAttemptedArgument, .. args];

        // The runner keeps these modules off until the user turns them on, so a missing file or key means off.
        internal static bool IsModuleEnabled(string generalSettingsJson, string moduleKey) =>
            ReadBool(generalSettingsJson, "enabled", moduleKey) ?? false;

        internal static bool LaunchAsAdministrator(string moduleSettingsJson) =>
            ReadBool(moduleSettingsJson, "properties", "LaunchAdministrator", "value") ?? true;

        private static bool IsElevated()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        // The exe's embedded sparse manifest gives the elevated process the same package identity.
        private static bool TryRelaunchAsAdministrator(string[] args)
        {
            var startInfo = new ProcessStartInfo(Environment.ProcessPath)
            {
                UseShellExecute = true,
                Verb = "runas",
            };

            foreach (var argument in GetRelaunchArguments(args))
            {
                startInfo.ArgumentList.Add(argument);
            }

            try
            {
                using var process = Process.Start(startInfo);
                Logger.LogInfo("Relaunched as administrator.");
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
                Logger.LogInfo("Administrator rights were declined. Opening without them.");
                return false;
            }
            catch (Exception ex)
            {
                Logger.LogError("Couldn't relaunch as administrator. Opening without administrator rights.", ex);
                return false;
            }
        }

        private static string GetGeneralSettingsPath() =>
            Path.Combine(GetPowerToysSettingsFolder(), "settings.json");

        private static string GetModuleSettingsPath(string moduleKey) =>
            Path.Combine(GetPowerToysSettingsFolder(), moduleKey, "settings.json");

        private static string GetPowerToysSettingsFolder() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

        private static string ReadSettings(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogWarning($"Couldn't read {path}: {ex.Message}");
                return null;
            }
        }

        private static bool? ReadBool(string json, params string[] propertyPath)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(json);
                var element = document.RootElement;
                foreach (var name in propertyPath)
                {
                    if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                    {
                        return null;
                    }
                }

                return element.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
