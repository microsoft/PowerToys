// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Empties the standby list so that the next launch reads its files from disk (a cold start).
    /// </summary>
    internal static unsafe class StandbyList
    {
        internal static void Purge()
        {
            EnablePrivilege("SeProfileSingleProcessPrivilege");
            int command = Native.MemoryPurgeStandbyList;
            int status = Native.NtSetSystemInformation(Native.SystemMemoryListInformation, &command, sizeof(int));
            if (status != 0)
            {
                throw new InvalidOperationException("Could not empty the standby list (NTSTATUS 0x" + status.ToString("X8", CultureInfo.InvariantCulture) + "). Cold-start runs need an elevated prompt.");
            }
        }

        private static void EnablePrivilege(string name)
        {
            nint token;
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TokenAdjustPrivileges | Native.TokenQuery, &token))
            {
                return;
            }

            Native.TOKEN_PRIVILEGES privileges = default;
            privileges.PrivilegeCount = 1;
            privileges.Privilege.Attributes = Native.SePrivilegeEnabled;
            long luid;
            if (Native.LookupPrivilegeValueW(null, name, &luid))
            {
                privileges.Privilege.Luid = luid;
                _ = Native.AdjustTokenPrivileges(token, false, &privileges, 0, 0, 0);
            }

            _ = Native.CloseHandle(token);
        }
    }
}
