// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// The icons Awake shows in the notification area.
    /// </summary>
    internal enum TrayIcon
    {
        /// <summary>Awake has not been told what to do yet.</summary>
        Default,

        /// <summary>The computer follows its power plan.</summary>
        Disabled,

        /// <summary>The computer is kept awake until told otherwise.</summary>
        Indefinite,

        /// <summary>The computer is kept awake for a time interval.</summary>
        Timed,

        /// <summary>The computer is kept awake until a date and time.</summary>
        Expirable,

        /// <summary>The number of icons.</summary>
        Count,
    }
}
