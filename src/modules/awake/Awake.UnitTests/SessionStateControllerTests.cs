// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.Versioning;
using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[SupportedOSPlatform("windows")]
[TestClass]
public class SessionStateControllerTests
{
    // The status codes WM_WTSSESSION_CHANGE reports a locked and an unlocked session with
    // (WinUser.h).
    private const int WtsSessionLock = 0x7;
    private const int WtsSessionUnlock = 0x8;

    [TestMethod]
    public void InitializeLockState_UsesProvidedCurrentState()
    {
        bool locked = SessionStateController.InitializeLockState(() => true);
        Assert.IsTrue(locked);

        locked = SessionStateController.InitializeLockState(() => false);
        Assert.IsFalse(locked);
    }

    [TestMethod]
    public void ApplySessionSwitch_WhenSessionLockEventOccurs_UpdatesStateToLocked()
    {
        bool locked = SessionStateController.ApplySessionSwitch(WtsSessionLock, currentState: false);

        Assert.IsTrue(locked);
    }

    [TestMethod]
    public void ApplySessionSwitch_WhenSessionUnlockEventOccurs_UpdatesStateToUnlocked()
    {
        bool locked = SessionStateController.ApplySessionSwitch(WtsSessionUnlock, currentState: true);

        Assert.IsFalse(locked);
    }

    [TestMethod]
    public void ApplySessionSwitch_WhenOtherSessionEventOccurs_PreservesCurrentState()
    {
        // Every other code there is, from a console connect (1) to a session terminate (11), and one
        // there is not.
        foreach (int reason in new[] { 1, 2, 3, 4, 5, 6, 9, 10, 11, 999 })
        {
            Assert.IsTrue(SessionStateController.ApplySessionSwitch(reason, currentState: true));
            Assert.IsFalse(SessionStateController.ApplySessionSwitch(reason, currentState: false));
        }
    }
}
