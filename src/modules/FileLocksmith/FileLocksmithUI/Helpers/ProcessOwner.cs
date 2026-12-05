// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Security.Principal;

namespace PowerToys.FileLocksmithUI.Helpers
{
    internal static class ProcessOwner
    {
        // NT SERVICE virtual accounts. The trailing dash keeps out other SIDs that start with the same digits, such as S-1-5-800.
        private const string NtServicePrefix = "S-1-5-80-";

        // The token user SID of this process. Elevating the same account keeps it; elevating as another admin changes it. Null if it can't be read.
        public static string CurrentUserSid { get; } = ReadCurrentUserSid();

        // SYSTEM, LOCAL SERVICE and NETWORK SERVICE, plus NT SERVICE virtual accounts.
        // Window manager, font driver, IIS app pool and Hyper-V VM accounts get the regular confirmation.
        public static bool IsSystemSid(string sid)
        {
            if (sid is null)
            {
                return false;
            }

            return sid.Equals("S-1-5-18", StringComparison.OrdinalIgnoreCase)
                || sid.Equals("S-1-5-19", StringComparison.OrdinalIgnoreCase)
                || sid.Equals("S-1-5-20", StringComparison.OrdinalIgnoreCase)
                || sid.StartsWith(NtServicePrefix, StringComparison.OrdinalIgnoreCase);
        }

        // Only CurrentUser can skip the confirmation, so a missing SID never gives CurrentUser.
        public static ProcessOwnerKind Classify(string ownerSid, string currentUserSid)
        {
            if (string.IsNullOrWhiteSpace(ownerSid))
            {
                return ProcessOwnerKind.Unknown;
            }

            if (IsSystemSid(ownerSid))
            {
                return ProcessOwnerKind.System;
            }

            if (string.IsNullOrWhiteSpace(currentUserSid))
            {
                return ProcessOwnerKind.Unknown;
            }

            return ownerSid.Equals(currentUserSid, StringComparison.OrdinalIgnoreCase) ? ProcessOwnerKind.CurrentUser : ProcessOwnerKind.OtherUser;
        }

        // Never throws: an exception here would break every use of this class. A null SID makes End task always ask.
        private static string ReadCurrentUserSid()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.User?.Value;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    internal enum ProcessOwnerKind
    {
        CurrentUser,
        OtherUser,
        System,
        Unknown,
    }
}
