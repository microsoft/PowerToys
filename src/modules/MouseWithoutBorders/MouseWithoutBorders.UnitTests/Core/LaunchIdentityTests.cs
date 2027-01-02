// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Security.Principal;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests.Core;

[TestClass]
public sealed class LaunchIdentityTests
{
    private static readonly SecurityIdentifier SyntheticUserSid = new("S-1-5-21-3623811015-3361044348-30300820-1013");

    [TestMethod]
    public void LocalSystemSidIsRecognizedRegardlessOfUserName()
    {
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        Assert.IsTrue(Launch.IsLocalSystemSid(systemSid));
    }

    [TestMethod]
    [DataRow(WellKnownSidType.BuiltinUsersSid)]
    [DataRow(WellKnownSidType.AuthenticatedUserSid)]
    [DataRow(WellKnownSidType.LocalServiceSid)]
    [DataRow(WellKnownSidType.NetworkServiceSid)]
    public void NonSystemWellKnownSidsAreNotTreatedAsLocalSystem(WellKnownSidType sidType)
    {
        var sid = new SecurityIdentifier(sidType, null);

        Assert.IsFalse(Launch.IsLocalSystemSid(sid));
    }

    [TestMethod]
    public void NullAndRegularUserSidsAreNotTreatedAsLocalSystem()
    {
        Assert.IsFalse(Launch.IsLocalSystemSid(null!));
        Assert.IsFalse(Launch.IsLocalSystemSid(SyntheticUserSid));
    }

    [TestMethod]
    public void CurrentProcessUserSidMatchesProcessPrimaryToken()
    {
        using var primaryToken = Program.OpenProcessTokenForMembership((uint)Environment.ProcessId);
        using var processIdentity = new WindowsIdentity(primaryToken.DangerousGetHandle());
        var processSid = Launch.GetCurrentProcessUserSid();

        Assert.IsNotNull(processSid);
        Assert.AreEqual(processIdentity.User, processSid);
        Assert.AreEqual(processIdentity.IsSystem, Launch.IsLocalSystemSid(processSid));
    }

    [TestMethod]
    public void LocalSystemLaunchesHelperAsInteractiveSessionUser()
    {
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var directCount = 0;
        var interactiveCount = 0;

        var pid = Launch.CreateProcessInInputDesktopSession(
            systemSid,
            () =>
            {
                directCount++;
                return 1001;
            },
            () =>
            {
                interactiveCount++;
                return 2002;
            });

        Assert.AreEqual(2002, pid);
        Assert.AreEqual(0, directCount);
        Assert.AreEqual(1, interactiveCount);
    }

    [TestMethod]
    public void NonSystemUserLaunchesHelperDirectly()
    {
        var directCount = 0;
        var interactiveCount = 0;

        var pid = Launch.CreateProcessInInputDesktopSession(
            SyntheticUserSid,
            () =>
            {
                directCount++;
                return 1001;
            },
            () =>
            {
                interactiveCount++;
                return 2002;
            });

        Assert.AreEqual(1001, pid);
        Assert.AreEqual(1, directCount);
        Assert.AreEqual(0, interactiveCount);
    }

    [TestMethod]
    [DataRow(@"AUTORITE NT\Système")]
    [DataRow(@"AUTORIDADE NT\SISTEMA")]
    [DataRow(@"NT AUTHORITY\SISTEMA")]
    public void ResolveUserNameUsesInteractiveUserLookupForLocalSystemRegardlessOfLocale(string localizedSystemName)
    {
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var lookupCount = 0;

        var resolved = Helper.ResolveUserName(
            systemSid,
            localizedSystemName,
            () =>
            {
                lookupCount++;
                return @"PC\Jérôme";
            });

        Assert.AreEqual(@"PC\Jérôme", resolved);
        Assert.AreEqual(1, lookupCount);
    }

    [TestMethod]
    public void ResolveUserNameReturnsEmptyWhenInteractiveLookupFails()
    {
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        var resolved = Helper.ResolveUserName(
            systemSid,
            @"AUTORITE NT\Système",
            () => string.Empty);

        Assert.AreEqual(string.Empty, resolved);
    }

    [TestMethod]
    public void ResolveUserNameUsesFallbackForNonSystemUserEvenWhenNameContainsSystem()
    {
        var lookupCount = 0;

        var resolved = Helper.ResolveUserName(
            SyntheticUserSid,
            @"CONTOSO\SystemAdmin",
            () =>
            {
                lookupCount++;
                return "unexpected";
            });

        Assert.AreEqual(@"CONTOSO\SystemAdmin", resolved);
        Assert.AreEqual(0, lookupCount);
    }
}
