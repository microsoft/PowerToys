// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Common.UI
{
    /// <summary>
    /// Compatibility forwarding shim for opening PowerToys Settings pages.
    /// New code should use <see cref="ManagedCommon.Settings.SettingsDeepLink"/> directly.
    /// </summary>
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

        /// <summary>
        /// Opens the specified PowerToys Settings window.
        /// New code should use <see cref="ManagedCommon.Settings.SettingsDeepLink"/> directly.
        /// </summary>
        /// <param name="window">The settings window to open.</param>
        public static void OpenSettings(SettingsWindow window)
        {
            global::ManagedCommon.Settings.SettingsDeepLink.OpenSettings(
                (global::ManagedCommon.Settings.SettingsDeepLink.SettingsWindow)(int)window);
        }
    }
}
