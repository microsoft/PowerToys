// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core
{
    /// <summary>
    /// The points in Awake's startup that <see cref="StartupTimeline"/> keeps the time of.
    /// </summary>
    internal enum StartupPhase
    {
        /// <summary>Awake's own code starts running.</summary>
        Main,

        /// <summary>The command line is understood.</summary>
        Arguments,

        /// <summary>Awake knows it is the only instance and that no policy disables it.</summary>
        Checks,

        /// <summary>The language and, when used, the PowerToys settings are read.</summary>
        Configuration,

        /// <summary>The message window exists.</summary>
        Window,

        /// <summary>The system is being kept awake as asked.</summary>
        KeepAwake,

        /// <summary>The tray icon is showing.</summary>
        TrayIcon,

        /// <summary>Awake reacts to the runner, the process it is bound to and settings changes.</summary>
        Ready,

        /// <summary>The number of phases.</summary>
        Count,
    }
}
