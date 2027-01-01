// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

using Awake.Core.Native;
using Awake.Core.Native.Powrprof;
using Microsoft.Win32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// What Windows does when the lid of the computer is closed. Only the power plan says that, so Awake changes the plan
/// and puts back what was there.
/// </summary>
internal static unsafe class Lid
{
    private const uint DoNothing = 0;

    // The plan, and what it said for a computer that is plugged in and for one on battery power, or 0 for what
    // Awake has not changed. The registry keeps it, so that the next start can put it back after a crash.
    private const string OriginalActions = "AwakeLidActions";

    // A policy says what closing the lid does, for one kind of power or for both.
    private static readonly bool IsManaged =
        Bridge.PowerSettingAccessCheck(ACCESS_AC_POWER_SETTING_INDEX, GUID_LIDCLOSE_ACTION) != 0 ||
        Bridge.PowerSettingAccessCheck(ACCESS_DC_POWER_SETTING_INDEX, GUID_LIDCLOSE_ACTION) != 0;

    private static nint _planNotification;

    /// <summary>
    /// Gets a value indicating whether there is a lid, and Awake may change what closing it does.
    /// </summary>
    internal static bool CanIgnore { get; } = !IsManaged && Bridge.GetPwrCapabilities(out SystemPowerCapabilities power) && power.LidPresent;

    /// <summary>
    /// Makes closing the lid do nothing, on battery power only if that is wanted too, or else what it did before.
    /// </summary>
    internal static void Ignore(bool isIgnored, bool onBattery = false)
    {
        using RegistryKey powerToys = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\PowerToys");
        string[]? original = (string[]?)powerToys.GetValue(OriginalActions);
        isIgnored &= !IsManaged;

        if (original == null && !isIgnored)
        {
            return;
        }

        if (isIgnored && _planNotification == 0)
        {
            // Somebody may choose another plan while Awake is on.
            _planNotification = Bridge.RegisterPowerSettingNotification(MessageLoop.Window, GUID_ACTIVE_POWERSCHEME, DEVICE_NOTIFY_WINDOW_HANDLE);
        }

        try
        {
            Guid plan = GetActivePlan();
            (uint pluggedIn, uint battery) = Read(plan);

            if (isIgnored && original?[0] == $"{plan}" && pluggedIn == DoNothing && (onBattery ? battery == DoNothing : original[2] == $"{DoNothing}"))
            {
                return;
            }

            if (original != null)
            {
                PutBack(new(original[0]), original[1], original[2]);

                if (!IsManaged)
                {
                    powerToys.DeleteValue(OriginalActions);
                }
            }

            if (isIgnored)
            {
                (pluggedIn, battery) = Read(plan);
                powerToys.SetValue(OriginalActions, new[] { $"{plan}", $"{pluggedIn}", $"{(onBattery ? battery : DoNothing)}" });
                Write(plan, DoNothing, onBattery ? DoNothing : battery);
            }

            // Windows reads a plan only when it is chosen.
            Check(Bridge.PowerSetActiveScheme(0, plan));
        }
        catch (Win32Exception e)
        {
            Logger.LogError("Could not change what closing the lid does.", e);
        }
    }

    private static void PutBack(Guid plan, string originalPluggedIn, string originalOnBattery)
    {
        try
        {
            (uint pluggedIn, uint onBattery) = Read(plan);
            Write(plan, Choose(pluggedIn, originalPluggedIn), Choose(onBattery, originalOnBattery));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ERROR_FILE_NOT_FOUND || IsManaged)
        {
            // Somebody has deleted the plan, or the policy is in the way, which may be gone at the next start.
        }

        // Somebody may have chosen something else since.
        static uint Choose(uint current, string original) => current == DoNothing ? uint.Parse(original, CultureInfo.InvariantCulture) : current;
    }

    private static Guid GetActivePlan()
    {
        Check(Bridge.PowerGetActiveScheme(0, out nint active));
        Guid plan = *(Guid*)active;
        Marshal.FreeHGlobal(active);
        return plan;
    }

    private static (uint PluggedIn, uint OnBattery) Read(Guid plan)
    {
        Check(Bridge.PowerReadACValueIndex(0, plan, GUID_SYSTEM_BUTTON_SUBGROUP, GUID_LIDCLOSE_ACTION, out uint pluggedIn));
        Check(Bridge.PowerReadDCValueIndex(0, plan, GUID_SYSTEM_BUTTON_SUBGROUP, GUID_LIDCLOSE_ACTION, out uint onBattery));
        return (pluggedIn, onBattery);
    }

    private static void Write(Guid plan, uint pluggedIn, uint onBattery)
    {
        // Both, because a policy may be in the way of only one.
        uint error = Bridge.PowerWriteACValueIndex(0, plan, GUID_SYSTEM_BUTTON_SUBGROUP, GUID_LIDCLOSE_ACTION, pluggedIn);
        Check(Bridge.PowerWriteDCValueIndex(0, plan, GUID_SYSTEM_BUTTON_SUBGROUP, GUID_LIDCLOSE_ACTION, onBattery));
        Check(error);
    }

    private static void Check(uint error)
    {
        if (error != 0)
        {
            throw new Win32Exception((int)error);
        }
    }
}
