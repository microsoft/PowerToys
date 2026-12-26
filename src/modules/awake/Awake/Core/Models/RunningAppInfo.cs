// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.UI.Xaml.Media;

namespace Awake.Core.Models
{
    /// <summary>
    /// A running application with a visible window, surfaced in the flyout's "While app runs"
    /// picker. <see cref="IconBytes"/> is captured off the UI thread during enumeration; the
    /// XAML <see cref="Icon"/> is built from it on the UI thread before binding.
    /// </summary>
    public sealed class RunningAppInfo
    {
        public int ProcessId { get; init; }

        /// <summary>
        /// Gets the process name (executable name without extension). Used to detect a reused PID
        /// before binding to an app the user picked earlier.
        /// </summary>
        public string ProcessName { get; init; } = string.Empty;

        /// <summary>
        /// Gets the process start time, when it can be read. Together with <see cref="ProcessId"/> it
        /// identifies this process instance, even if the OS later reuses the PID for the same program.
        /// </summary>
        public DateTime? StartTime { get; init; }

        public string DisplayName { get; init; } = string.Empty;

        public string WindowTitle { get; init; } = string.Empty;

        public byte[]? IconBytes { get; init; }

        public ImageSource? Icon { get; set; }

        // ListView uses ToString() for the item's UI Automation name.
        public override string ToString() => DisplayName;
    }
}
