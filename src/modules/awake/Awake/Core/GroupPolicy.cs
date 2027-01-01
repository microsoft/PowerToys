// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.Win32;

namespace Awake.Core;

/// <summary>
/// The group policies for Awake, read by the rules of src/common/utils/gpo.h.
/// </summary>
internal static class GroupPolicy
{
    private const string MachineKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\PowerToys";
    private const string UserKey = @"HKEY_CURRENT_USER\SOFTWARE\Policies\PowerToys";

    /// <summary>
    /// Gets a value indicating whether Awake may go on until somebody stops it or an app ends.
    /// </summary>
    internal static bool IsIndefiniteModeAllowed { get; } = GetState("AllowAwakeIndefiniteMode") != 0;

    internal static bool IsKeepScreenOnAllowed { get; } = GetState("AllowAwakeKeepScreenOn") != 0;

    /// <summary>
    /// Returns whether Awake may not run. Its own policy decides, and without one the policy for all utilities does.
    /// </summary>
    internal static bool IsAwakeDisabled(string machineKey = MachineKey, string userKey = UserKey) =>
        (GetState("ConfigureEnabledUtilityAwake", machineKey, userKey) ?? GetState("ConfigureGlobalUtilityEnabledState", machineKey, userKey)) == 0;

    // A policy for the computer takes precedence over one for the user.
    private static int? GetState(string policy, string machineKey = MachineKey, string userKey = UserKey) =>
        (Registry.GetValue(machineKey, policy, null) ?? Registry.GetValue(userKey, policy, null)) is int state and (0 or 1) ? state : null;
}
