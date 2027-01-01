// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The moments, in milliseconds after launch, at which a starting instance became usable.
    /// </summary>
    internal struct StartupTimes
    {
        /// <summary>The tray window exists.</summary>
        public double WindowMs;

        /// <summary>The shell has registered the notification-area icon.</summary>
        public double TrayMs;

        /// <summary>The kernel reports the requested execution state.</summary>
        public double AwakeMs;

        /// <summary>The exit event exists. Not a number when the event was there before the launch.</summary>
        public double ExitEventMs;

        public nint Window;

        public bool Succeeded;

        public string? Failure;
    }
}
