// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Native;

namespace Awake.Core;

internal static class SessionStateController
{
    internal static bool InitializeLockState(Func<bool> getCurrentState)
    {
        return getCurrentState();
    }

    /// <summary>
    /// Returns whether the session is locked after a session change.
    /// </summary>
    /// <param name="reason">The status code of WM_WTSSESSION_CHANGE.</param>
    /// <param name="currentState">Whether the session was locked before the change.</param>
    internal static bool ApplySessionSwitch(int reason, bool currentState)
    {
        return reason switch
        {
            Native.Constants.WTS_SESSION_LOCK => true,
            Native.Constants.WTS_SESSION_UNLOCK => false,
            _ => currentState,
        };
    }
}
