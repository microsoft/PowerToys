// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Models;

namespace Awake.Core;

internal static class AwakeStateCalculator
{
    /// <summary>
    /// Returns what Awake asks of Windows while it keeps the computer awake: always the system,
    /// and the display when the user wants it kept on, unless the session is locked and the
    /// display may turn off then.
    /// </summary>
    internal static PowerRequestTypes ComputeAwakeState(bool keepDisplayOn, bool isScreenLocked, bool allowDisplayOffWhileLocked = true)
    {
        return keepDisplayOn && !(isScreenLocked && allowDisplayOffWhileLocked)
            ? PowerRequestTypes.SystemRequired | PowerRequestTypes.DisplayRequired
            : PowerRequestTypes.SystemRequired;
    }
}
