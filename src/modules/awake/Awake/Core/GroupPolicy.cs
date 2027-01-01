// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.Win32;

namespace Awake.Core;

/// <summary>
/// The group policies that can turn Awake off, read by the rules of src/common/utils/gpo.h.
/// </summary>
internal static class GroupPolicy
{
    private const string PoliciesPath = @"SOFTWARE\Policies\PowerToys";

    /// <summary>
    /// Returns whether Awake may not run. Its own policy decides, and without one the policy for all utilities does.
    /// </summary>
    internal static bool IsAwakeDisabled(string machineKey = @"HKEY_LOCAL_MACHINE\" + PoliciesPath, string userKey = @"HKEY_CURRENT_USER\" + PoliciesPath)
    {
        return (GetState("ConfigureEnabledUtilityAwake") ?? GetState("ConfigureGlobalUtilityEnabledState")) == 0;

        // A policy for the computer takes precedence over one for the user.
        int? GetState(string policy) =>
            (Registry.GetValue(machineKey, policy, null) ?? Registry.GetValue(userKey, policy, null)) is int state and (0 or 1) ? state : null;
    }
}
