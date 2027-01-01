// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public unsafe class NativeLayoutTests
{
    [TestMethod]
    public void Structures_HaveTheSizeTheyHaveInTheWindowsHeaders()
    {
        Assert.AreEqual(80, sizeof(WndClassEx), "WNDCLASSEXW");
        Assert.AreEqual(48, sizeof(Msg), "MSG");
        Assert.AreEqual(40, sizeof(MenuInfo), "MENUINFO");
        Assert.AreEqual(976, sizeof(NotifyIconData), "NOTIFYICONDATAW");
        Assert.AreEqual(32, sizeof(ReasonContext), "REASON_CONTEXT");
        Assert.AreEqual(12, sizeof(SystemPowerStatus), "SYSTEM_POWER_STATUS");
        Assert.AreEqual(48, sizeof(ProcessBasicInformation), "PROCESS_BASIC_INFORMATION");
        Assert.AreEqual(76, sizeof(SystemPowerCapabilities), "SYSTEM_POWER_CAPABILITIES");
    }
}
