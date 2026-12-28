// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Native;

internal static unsafe class SessionStateDetector
{
    private const int WtsCurrentSession = -1;
    private const int WtsSessionInfoEx = 25;

    // WTSINFOEX starts with the level and the WTSINFOEX_LEVEL1_W data; the session flags are
    // the fifth 32-bit value in it: Level, Reserved, SessionId, SessionState, SessionFlags.
    private const int SessionFlagsIndex = 4;
    private const int SessionFlagsEnd = (SessionFlagsIndex + 1) * sizeof(int);

    // WTS_SESSIONSTATE_LOCK. The session flags say whether the session is locked.
    private const int WtsSessionStateLock = 0;

    public static bool IsWorkstationLocked()
    {
        int* buffer;
        uint bytesReturned;

        if (Bridge.WTSQuerySessionInformationW(0, WtsCurrentSession, WtsSessionInfoEx, (void**)&buffer, &bytesReturned) == 0)
        {
            // The session state is unknown. Do not assume the session is locked.
            return false;
        }

        try
        {
            return bytesReturned >= SessionFlagsEnd && buffer[SessionFlagsIndex] == WtsSessionStateLock;
        }
        finally
        {
            Bridge.WTSFreeMemory(buffer);
        }
    }
}
