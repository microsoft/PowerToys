// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Awake.UnitTests;

[TestClass]
public class GroupPolicyTests
{
    private const string Root = @"Software\PowerToys.Awake.UnitTests";
    private const string AwakePolicy = "ConfigureEnabledUtilityAwake";
    private const string GlobalPolicy = "ConfigureGlobalUtilityEnabledState";

    [TestCleanup]
    public void RemoveKeys() => Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);

    [TestMethod]
    [DataRow(null, null, null, false)]
    [DataRow(0, null, null, true)]
    [DataRow(null, 0, null, true)]
    [DataRow(null, null, 0, true)]
    [DataRow(1, 0, 0, false)]
    [DataRow(null, 1, 0, false)]
    [DataRow(7, null, 0, true)]
    [DataRow("0", null, null, false)]
    public void Awake_IsDisabledByItsOwnPolicyOrTheOneForAllUtilities(object? machine, object? user, object? global, bool expected)
    {
        Set("Machine", AwakePolicy, machine);
        Set("User", AwakePolicy, user);
        Set("Machine", GlobalPolicy, global);

        Assert.AreEqual(expected, GroupPolicy.IsAwakeDisabled($@"HKEY_CURRENT_USER\{Root}\Machine", $@"HKEY_CURRENT_USER\{Root}\User"));
    }

    private static void Set(string key, string policy, object? value)
    {
        if (value != null)
        {
            Registry.SetValue($@"HKEY_CURRENT_USER\{Root}\{key}", policy, value);
        }
    }
}
