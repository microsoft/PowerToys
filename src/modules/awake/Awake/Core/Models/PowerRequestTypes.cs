// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Awake.Core.Models
{
    /// <summary>
    /// What Awake asks of Windows while it keeps the computer awake.
    /// </summary>
    [Flags]
    internal enum PowerRequestTypes
    {
        /// <summary>Nothing: the computer follows its power plan.</summary>
        None = 0,

        /// <summary>The system does not go to sleep because nobody uses it.</summary>
        SystemRequired = 1,

        /// <summary>The display stays on although nobody uses the computer.</summary>
        DisplayRequired = 2,
    }
}
