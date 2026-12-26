// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Principal;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;
using MouseWithoutBorders.Core;

namespace MouseWithoutBorders.UnitTests.Core;

[TestClass]
public sealed class LaunchIdentityTests
{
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
    public void NullAndCurrentUserSidsAreNotTreatedAsLocalSystem()
    {
        using var identity = WindowsIdentity.GetCurrent();

        Assert.IsFalse(Launch.IsLocalSystemSid(null!));
        Assert.IsFalse(Launch.IsLocalSystemSid(identity.User!));
    }

    [TestMethod]
    [DataRow(@"AUTORITE NT\Système")]
    [DataRow(@"AUTORIDADE NT\SISTEMA")]
    [DataRow(@"NT AUTHORITY\SISTEMA")]
    [DataRow(@"NT AUTHORITY\SYSTEM")]
    [DataRow("")]
    public void LocalSystemLaunchesHelperAsInteractiveSessionUserRegardlessOfLocaleAccountName(string localizedAccountName)
    {
        var previousUser = Program.User;
        try
        {
            Program.User = localizedAccountName;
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
        finally
        {
            Program.User = previousUser;
        }
    }

    [TestMethod]
    [DataRow(@"CONTOSO\SystemAdmin")]
    [DataRow(@"PC\Florent")]
    public void NonSystemUserLaunchesHelperDirectlyEvenWhenAccountNameContainsSystem(string userName)
    {
        var previousUser = Program.User;
        try
        {
            Program.User = userName;
            var userSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var directCount = 0;
            var interactiveCount = 0;

            var pid = Launch.CreateProcessInInputDesktopSession(
                userSid,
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
        finally
        {
            Program.User = previousUser;
        }
    }

    [TestMethod]
    [DataRow(@"AUTORITE NT\Système")]
    [DataRow(@"AUTORIDADE NT\SISTEMA")]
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
                return @"PC\Florent";
            });

        Assert.AreEqual(@"PC\Florent", resolved);
        Assert.AreEqual(1, lookupCount);
    }

    [TestMethod]
    public void ResolveUserNameUsesFallbackForNonSystemUserEvenWhenNameContainsSystem()
    {
        var userSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var lookupCount = 0;

        var resolved = Helper.ResolveUserName(
            userSid,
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
