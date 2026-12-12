// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;

namespace ManagedCommon.Settings
{
    public static class SettingsDeepLink
    {
        public enum SettingsWindow
        {
            Dashboard = 0,
            Overview,
            AlwaysOnTop,
            Awake,
            ColorPicker,
            CmdNotFound,
            LightSwitch,
            FancyZones,
            FileLocksmith,
            ImageResizer,
            KBM,
            MouseUtils,
            MouseWithoutBorders,
            Peek,
            PowerAccent,
            PowerLauncher,
            PowerRename,
            FileExplorer,
            ShortcutGuide,
            Hosts,
            MeasureTool,
            PowerOCR,
            Workspaces,
            RegistryPreview,
            CropAndLock,
            EnvironmentVariables,
            AdvancedPaste,
            NewPlus,
            CmdPal,
            ZoomIt,
            PowerDisplay,
        }

        internal static string SettingsWindowNameToString(SettingsWindow value)
        {
            return value switch
            {
                SettingsWindow.Dashboard => "Dashboard",
                SettingsWindow.Overview => "Overview",
                SettingsWindow.AlwaysOnTop => "AlwaysOnTop",
                SettingsWindow.Awake => "Awake",
                SettingsWindow.ColorPicker => "ColorPicker",
                SettingsWindow.CmdNotFound => "CmdNotFound",
                SettingsWindow.LightSwitch => "LightSwitch",
                SettingsWindow.FancyZones => "FancyZones",
                SettingsWindow.FileLocksmith => "FileLocksmith",
                SettingsWindow.ImageResizer => "ImageResizer",
                SettingsWindow.KBM => "KBM",
                SettingsWindow.MouseUtils => "MouseUtils",
                SettingsWindow.MouseWithoutBorders => "MouseWithoutBorders",
                SettingsWindow.Peek => "Peek",
                SettingsWindow.PowerAccent => "PowerAccent",
                SettingsWindow.PowerLauncher => "PowerLauncher",
                SettingsWindow.PowerRename => "PowerRename",
                SettingsWindow.FileExplorer => "FileExplorer",
                SettingsWindow.ShortcutGuide => "ShortcutGuide",
                SettingsWindow.Hosts => "Hosts",
                SettingsWindow.MeasureTool => "MeasureTool",
                SettingsWindow.PowerOCR => "PowerOcr",
                SettingsWindow.Workspaces => "Workspaces",
                SettingsWindow.RegistryPreview => "RegistryPreview",
                SettingsWindow.CropAndLock => "CropAndLock",
                SettingsWindow.EnvironmentVariables => "EnvironmentVariables",
                SettingsWindow.AdvancedPaste => "AdvancedPaste",
                SettingsWindow.NewPlus => "NewPlus",
                SettingsWindow.CmdPal => "CmdPal",
                SettingsWindow.ZoomIt => "ZoomIt",
                SettingsWindow.PowerDisplay => "PowerDisplay",
                _ => string.Empty,
            };
        }

        internal static bool TryCreateProcessStartInfo(
            SettingsWindow window,
            string installPath,
            Func<string, bool> fileExists,
            out ProcessStartInfo startInfo)
        {
            ArgumentNullException.ThrowIfNull(fileExists);

            startInfo = null;

            if (string.IsNullOrWhiteSpace(installPath))
            {
                Logger.LogError("Failed to resolve the PowerToys installation path.");
                return false;
            }

            var exePath = Path.Combine(installPath, "PowerToys.exe");
            if (!fileExists(exePath))
            {
                Logger.LogError($"Failed to find PowerToys.exe at '{exePath}'.");
                return false;
            }

            startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--open-settings=" + SettingsWindowNameToString(window),
                UseShellExecute = false,
            };

            return true;
        }

        public static void OpenSettings(SettingsWindow window)
        {
            try
            {
                if (!TryCreateProcessStartInfo(window, PowerToysPathResolver.GetPowerToysInstallPath(), File.Exists, out var startInfo))
                {
                    return;
                }

                using var process = Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to open settings.", ex);
            }
        }
    }
}
