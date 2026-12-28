// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Native.Gdi32;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

/// <summary>
/// Awake hands its structures to Windows as they are, without marshalling. These tests hold
/// their sizes, and the places of the members Windows reads and writes, against the Windows
/// headers on the 64-bit processors PowerToys is built for.
/// </summary>
[TestClass]
public unsafe class NativeLayoutTests
{
    [TestMethod]
    public void Structures_HaveTheSizeOfTheirWindowsCounterparts()
    {
        Assert.AreEqual(8, sizeof(nint), "The sizes below are those of a 64-bit process.");

        // WinUser.h
        Assert.AreEqual(48, sizeof(Msg), "MSG");
        Assert.AreEqual(80, sizeof(WndClassEx), "WNDCLASSEXW");
        Assert.AreEqual(80, sizeof(MenuItemInfo), "MENUITEMINFOW");
        Assert.AreEqual(40, sizeof(MenuInfo), "MENUINFO");
        Assert.AreEqual(20, sizeof(TrackPopupMenuParameters), "TPMPARAMS");
        Assert.AreEqual(504, sizeof(NonClientMetrics), "NONCLIENTMETRICSW");

        // wingdi.h
        Assert.AreEqual(92, sizeof(LogFont), "LOGFONTW");

        // windef.h
        Assert.AreEqual(16, sizeof(Rect), "RECT");
        Assert.AreEqual(8, sizeof(Point), "POINT");

        // shellapi.h
        Assert.AreEqual(976, sizeof(NotifyIconData), "NOTIFYICONDATAW");
        Assert.AreEqual(40, sizeof(NotifyIconIdentifier), "NOTIFYICONIDENTIFIER");

        // minwinbase.h, winnt.h, winternl.h
        Assert.AreEqual(32, sizeof(ReasonContext), "REASON_CONTEXT");
        Assert.AreEqual(76, sizeof(SystemPowerCapabilities), "SYSTEM_POWER_CAPABILITIES");
        Assert.AreEqual(8, sizeof(BatteryReportingScale), "BATTERY_REPORTING_SCALE");
        Assert.AreEqual(48, sizeof(ProcessBasicInformation), "PROCESS_BASIC_INFORMATION");
    }

    [TestMethod]
    public void NotifyIconData_PlacesItsMembersWhereTheShellLooksForThem()
    {
        NotifyIconData data = default;

        Assert.AreEqual(8, Offset(&data, &data.HWnd));
        Assert.AreEqual(16, Offset(&data, &data.UId));
        Assert.AreEqual(20, Offset(&data, &data.UFlags));
        Assert.AreEqual(24, Offset(&data, &data.UCallbackMessage));
        Assert.AreEqual(32, Offset(&data, &data.HIcon));
        Assert.AreEqual(40, Offset(&data, data.SzTip));
        Assert.AreEqual(296, Offset(&data, &data.DwState));
        Assert.AreEqual(300, Offset(&data, &data.DwStateMask));
        Assert.AreEqual(304, Offset(&data, data.SzInfo));
        Assert.AreEqual(816, Offset(&data, &data.UVersion));
        Assert.AreEqual(820, Offset(&data, data.SzInfoTitle));
        Assert.AreEqual(948, Offset(&data, &data.DwInfoFlags));
        Assert.AreEqual(952, Offset(&data, &data.GuidItem));
        Assert.AreEqual(968, Offset(&data, &data.HBalloonIcon));
    }

    [TestMethod]
    public void NotifyIconIdentifier_PlacesItsMembersWhereTheShellLooksForThem()
    {
        NotifyIconIdentifier identifier = default;

        Assert.AreEqual(8, Offset(&identifier, &identifier.HWnd));
        Assert.AreEqual(16, Offset(&identifier, &identifier.UId));
        Assert.AreEqual(20, Offset(&identifier, &identifier.GuidItem));
    }

    [TestMethod]
    public void ReasonContext_PlacesTheReasonTextAtTheStartOfTheUnion()
    {
        ReasonContext context = default;

        Assert.AreEqual(0, Offset(&context, &context.Version));
        Assert.AreEqual(4, Offset(&context, &context.Flags));
        Assert.AreEqual(8, Offset(&context, &context.SimpleReasonString));
    }

    [TestMethod]
    public void NonClientMetrics_PlacesTheFontOfTheMenusWhereWindowsWritesIt()
    {
        NonClientMetrics metrics = default;

        Assert.AreEqual(24, Offset(&metrics, &metrics.LfCaptionFont));
        Assert.AreEqual(124, Offset(&metrics, &metrics.LfSmCaptionFont));
        Assert.AreEqual(216, Offset(&metrics, &metrics.IMenuWidth));
        Assert.AreEqual(224, Offset(&metrics, &metrics.LfMenuFont));
        Assert.AreEqual(500, Offset(&metrics, &metrics.IPaddedBorderWidth));

        Assert.AreEqual(28, Offset(&metrics.LfMenuFont, metrics.LfMenuFont.LfFaceName));
    }

    [TestMethod]
    public void MenuItemInfo_PlacesItsMembersWhereTheMenuLooksForThem()
    {
        MenuItemInfo item = default;

        Assert.AreEqual(4, Offset(&item, &item.FMask));
        Assert.AreEqual(8, Offset(&item, &item.FType));
        Assert.AreEqual(12, Offset(&item, &item.FState));
        Assert.AreEqual(16, Offset(&item, &item.WID));
        Assert.AreEqual(24, Offset(&item, &item.HSubMenu));
        Assert.AreEqual(56, Offset(&item, &item.DwTypeData));
        Assert.AreEqual(64, Offset(&item, &item.Cch));
        Assert.AreEqual(72, Offset(&item, &item.HbmpItem));
    }

    [TestMethod]
    public void WndClassEx_PlacesItsMembersWhereTheWindowManagerLooksForThem()
    {
        WndClassEx windowClass = default;

        Assert.AreEqual(8, Offset(&windowClass, &windowClass.LpfnWndProc));
        Assert.AreEqual(24, Offset(&windowClass, &windowClass.HInstance));
        Assert.AreEqual(64, Offset(&windowClass, &windowClass.LpszClassName));
    }

    [TestMethod]
    public void SystemPowerCapabilities_PlacesItsMembersWhereThePowerManagerWritesThem()
    {
        SystemPowerCapabilities capabilities = default;

        Assert.AreEqual(23, Offset(&capabilities, &capabilities.AoAcConnectivitySupported));
        Assert.AreEqual(30, Offset(&capabilities, &capabilities.SystemBatteriesPresent));
        Assert.AreEqual(32, Offset(&capabilities, &capabilities.BatteryScale0));
        Assert.AreEqual(56, Offset(&capabilities, &capabilities.AcOnLineWake));
        Assert.AreEqual(72, Offset(&capabilities, &capabilities.DefaultLowLatencyWake));
    }

    [TestMethod]
    public void ProcessBasicInformation_PlacesTheParentProcessLast()
    {
        ProcessBasicInformation information = default;

        Assert.AreEqual(40, Offset(&information, &information.InheritedFromUniqueProcessId));
    }

    private static int Offset(void* structure, void* member)
    {
        return (int)((byte*)member - (byte*)structure);
    }
}
