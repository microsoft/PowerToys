// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    /// <summary>
    /// How long a menu took to appear after a click, counted from both ends of the click.
    /// </summary>
    internal readonly struct MenuTimes
    {
        internal MenuTimes(double fromPress, double fromRelease)
        {
            FromPress = fromPress;
            FromRelease = fromRelease;
        }

        /// <summary>Gets the milliseconds from the press of the button.</summary>
        internal double FromPress { get; }

        /// <summary>Gets the milliseconds from the release of the button; negative when the menu
        /// was there before the button was let go.</summary>
        internal double FromRelease { get; }
    }
}
