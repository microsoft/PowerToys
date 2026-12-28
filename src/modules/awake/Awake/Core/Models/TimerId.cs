// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// The timers of the message window.
    /// </summary>
    internal enum TimerId : uint
    {
        /// <summary>The end of a timed or expirable keep-awake.</summary>
        Expiry = 1,

        /// <summary>The next update of the remaining time in the tray tooltip.</summary>
        Tooltip = 2,

        /// <summary>Another attempt to read a settings file that is being written.</summary>
        SettingsRetry = 3,

        /// <summary>Another attempt to save the settings file.</summary>
        SettingsSave = 4,

        /// <summary>Another attempt to watch the settings folder.</summary>
        SettingsWatch = 5,

        /// <summary>Another attempt to show the tray icon.</summary>
        TrayIcon = 6,

        /// <summary>Removing the log folders of old versions.</summary>
        LogCleanup = 7,
    }
}
