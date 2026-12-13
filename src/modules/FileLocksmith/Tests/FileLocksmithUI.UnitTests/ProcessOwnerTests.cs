// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Principal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.FileLocksmithUI.Helpers;

namespace FileLocksmithUI.UnitTests;

[TestClass]
public sealed class ProcessOwnerTests
{
    private const string CurrentUser = "S-1-5-21-111-222-333-1001";

    // Entra ID (Azure AD) user SIDs start with S-1-12-1-, not S-1-5-.
    private const string EntraUser = "S-1-12-1-1111111111-2222222222-3333333333-4111111111";

    // Two accounts can have the same short name, for example a local account and a domain or Entra ID account
    // both named "Admin". Their SIDs differ, often only in the domain part, so they must not match.
    [TestMethod]
    [DataRow("S-1-5-21-444-555-666-1001", CurrentUser)]
    [DataRow("S-1-5-21-111-222-334-1001", CurrentUser)]
    [DataRow("S-1-5-21-111-222-333-1002", CurrentUser)]
    [DataRow("S-1-5-21-444-555-666-500", "S-1-5-21-111-222-333-500")]
    [DataRow(CurrentUser, EntraUser)]
    public void Classify_SameAccountNameDifferentSid_IsOtherUser(string ownerSid, string currentUserSid)
    {
        Assert.AreEqual(ProcessOwnerKind.OtherUser, ProcessOwner.Classify(ownerSid, currentUserSid));
    }

    // A SID that only extends, shortens or pads the current one is a different account.
    [TestMethod]
    [DataRow("S-1-5-21-111-222-333-10010")]
    [DataRow("S-1-5-21-111-222-333-100")]
    [DataRow("S-1-5-21-111-222-333-1001 ")]
    [DataRow(" S-1-5-21-111-222-333-1001")]
    public void Classify_NearMatchOfCurrentUserSid_IsOtherUser(string ownerSid)
    {
        Assert.AreEqual(ProcessOwnerKind.OtherUser, ProcessOwner.Classify(ownerSid, CurrentUser));
    }

    [TestMethod]
    [DataRow(CurrentUser, CurrentUser)]
    [DataRow("s-1-5-21-111-222-333-1001", CurrentUser)]
    [DataRow(EntraUser, EntraUser)]
    public void Classify_SameSid_IsCurrentUser(string ownerSid, string currentUserSid)
    {
        Assert.AreEqual(ProcessOwnerKind.CurrentUser, ProcessOwner.Classify(ownerSid, currentUserSid));
    }

    [TestMethod]
    [DataRow(null, CurrentUser)]
    [DataRow("", CurrentUser)]
    [DataRow(" ", CurrentUser)]
    [DataRow(null, null)]
    public void Classify_MissingOwnerSid_IsUnknown(string ownerSid, string currentUserSid)
    {
        Assert.AreEqual(ProcessOwnerKind.Unknown, ProcessOwner.Classify(ownerSid, currentUserSid));
    }

    [TestMethod]
    [DataRow(CurrentUser, null)]
    [DataRow(CurrentUser, "")]
    [DataRow(CurrentUser, " ")]
    public void Classify_MissingCurrentUserSid_IsUnknown(string ownerSid, string currentUserSid)
    {
        Assert.AreEqual(ProcessOwnerKind.Unknown, ProcessOwner.Classify(ownerSid, currentUserSid));
    }

    [TestMethod]
    [DataRow("S-1-5-18", CurrentUser)]
    [DataRow("S-1-5-18", null)]
    [DataRow("S-1-5-18", "S-1-5-18")]
    [DataRow("s-1-5-18", CurrentUser)]
    [DataRow("S-1-5-19", CurrentUser)]
    [DataRow("S-1-5-19", null)]
    [DataRow("S-1-5-19", "S-1-5-19")]
    [DataRow("S-1-5-20", CurrentUser)]
    [DataRow("S-1-5-20", null)]
    [DataRow("S-1-5-20", "S-1-5-20")]
    [DataRow("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", CurrentUser)]
    [DataRow("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", null)]
    [DataRow("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464")]
    public void Classify_ServiceAccounts_IsSystem(string ownerSid, string currentUserSid)
    {
        Assert.AreEqual(ProcessOwnerKind.System, ProcessOwner.Classify(ownerSid, currentUserSid));
    }

    // Window manager, font driver, IIS app pool and Hyper-V VM accounts, then SIDs that only resemble the system SIDs.
    [TestMethod]
    [DataRow("S-1-5-90-0-1")]
    [DataRow("S-1-5-96-0-0")]
    [DataRow("S-1-5-82-3006700770-424185619-1745488364-794895919-4004696415")]
    [DataRow("S-1-5-83-1-1234567890-1234567890-1234567890-1234567890")]
    [DataRow("S-1-5-180")]
    [DataRow("S-1-5-21-1-2-3-18")]
    [DataRow("S-1-5-800")]
    [DataRow("S-1-5-8")]
    [DataRow("S-1-5-80")]
    public void Classify_OtherBuiltInAccounts_IsOtherUser(string ownerSid)
    {
        Assert.AreEqual(ProcessOwnerKind.OtherUser, ProcessOwner.Classify(ownerSid, CurrentUser));
    }

    [TestMethod]
    [DataRow("S-1-5-18", true)]
    [DataRow("S-1-5-19", true)]
    [DataRow("S-1-5-20", true)]
    [DataRow("s-1-5-20", true)]
    [DataRow("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", true)]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow(CurrentUser, false)]
    [DataRow("S-1-5-90-0-1", false)]
    [DataRow("S-1-5-180", false)]
    [DataRow("S-1-5-800", false)]
    [DataRow("S-1-5-80", false)]
    public void IsSystemSid_ReturnsExpected(string sid, bool expected)
    {
        Assert.AreEqual(expected, ProcessOwner.IsSystemSid(sid));
    }

    [TestMethod]
    public void CurrentUserSid_IsProcessTokenUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();

        Assert.IsNotNull(ProcessOwner.CurrentUserSid);
        Assert.IsTrue(ProcessOwner.CurrentUserSid.StartsWith("S-1-", StringComparison.Ordinal));
        Assert.AreEqual(identity.User.Value, ProcessOwner.CurrentUserSid);
    }
}
