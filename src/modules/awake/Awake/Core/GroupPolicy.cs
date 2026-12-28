// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Models;
using Awake.Core.Native;

namespace Awake.Core
{
    /// <summary>
    /// Reads the group policy that can disable Awake.
    /// </summary>
    /// <remarks>
    /// This follows getUtilityEnabledValue in src/common/utils/gpo.h, which every PowerToys
    /// utility goes by: the policy of the utility decides when it is set to enabled or disabled,
    /// otherwise the policy for all utilities does, and for each of them the machine setting takes
    /// precedence over the user's. Reading the two registry values directly spares Awake from
    /// loading the policy library and the Windows Runtime projection in front of it on every
    /// start. Unit tests cover the rules with a registry that is made up.
    /// </remarks>
    internal static unsafe class GroupPolicy
    {
        internal const string PoliciesPath = @"SOFTWARE\Policies\PowerToys";
        internal const string AwakeEnabledValueName = "ConfigureEnabledUtilityAwake";
        internal const string AllUtilitiesEnabledValueName = "ConfigureGlobalUtilityEnabledState";

        /// <summary>
        /// Reads a policy value from the machine (true) or user (false) policies. Returns the
        /// Win32 error code; <c>keyFound</c> tells whether the PowerToys policy key exists there.
        /// </summary>
        internal delegate int PolicyValueReader(bool machine, string valueName, ref uint value, out bool keyFound);

        /// <summary>
        /// Returns whether a policy turns Awake off.
        /// </summary>
        internal static bool IsAwakeDisabled()
        {
            return GetAwakeEnabledValue(ReadRegistryValue) == PolicyValue.Disabled;
        }

        internal static PolicyValue GetAwakeEnabledValue(PolicyValueReader reader)
        {
            PolicyValue individual = GetConfiguredValue(reader, AwakeEnabledValueName);

            return individual is PolicyValue.Disabled or PolicyValue.Enabled
                ? individual
                : GetConfiguredValue(reader, AllUtilitiesEnabledValueName);
        }

        internal static PolicyValue GetConfiguredValue(PolicyValueReader reader, string valueName)
        {
            // Whatever is stored is taken as a number, as gpo.h does; a value that is not a number
            // leaves (part of) this marker in place and counts as a wrong value.
            uint value = 0xFFFFFFFE;

            if (reader(machine: true, valueName, ref value, out bool machineKeyFound) != Native.Constants.ERROR_SUCCESS || !machineKeyFound)
            {
                // Nothing usable in the machine policies: the user policies decide.
                int result = reader(machine: false, valueName, ref value, out bool userKeyFound);

                if (!userKeyFound)
                {
                    return result == Native.Constants.ERROR_FILE_NOT_FOUND ? PolicyValue.NotConfigured : PolicyValue.Unavailable;
                }

                if (result != Native.Constants.ERROR_SUCCESS)
                {
                    return PolicyValue.NotConfigured;
                }
            }

            return value switch
            {
                0 => PolicyValue.Disabled,
                1 => PolicyValue.Enabled,
                _ => PolicyValue.WrongValue,
            };
        }

        private static int ReadRegistryValue(bool machine, string valueName, ref uint value, out bool keyFound)
        {
            nint key;
            int result;

            fixed (char* path = PoliciesPath)
            {
                result = Bridge.RegOpenKeyExW(machine ? Native.Constants.HKEY_LOCAL_MACHINE : Native.Constants.HKEY_CURRENT_USER, path, 0, Native.Constants.KEY_READ, &key);
            }

            if (result != Native.Constants.ERROR_SUCCESS)
            {
                keyFound = false;
                return result;
            }

            keyFound = true;

            fixed (char* name = valueName)
            {
                fixed (uint* data = &value)
                {
                    uint size = sizeof(uint);
                    result = Bridge.RegQueryValueExW(key, name, null, null, (byte*)data, &size);
                }
            }

            _ = Bridge.RegCloseKey(key);
            return result;
        }
    }
}
