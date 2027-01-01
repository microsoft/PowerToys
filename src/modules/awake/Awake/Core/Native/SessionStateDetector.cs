// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Native;

internal static unsafe class SessionStateDetector
{
    private const int WtsCurrentSession = -1;
    private const int WtsSessionInfoEx = 25;

    // The answer starts with Level, Reserved, SessionId, SessionState and SessionFlags.
    private const int SessionFlags = 4;
    private const int WtsSessionStateLock = 0;

    public static bool IsWorkstationLocked()
    {
        if (!Bridge.WTSQuerySessionInformationW(0, WtsCurrentSession, WtsSessionInfoEx, out int* info, out _))
        {
            // The session state is unknown. Do not assume the session is locked.
            return false;
        }

        bool isLocked = info[SessionFlags] == WtsSessionStateLock;
        Bridge.WTSFreeMemory(info);
        return isLocked;
    }
}
