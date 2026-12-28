// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Awake.Core;
using Awake.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

/// <summary>
/// Holds Awake's reading of the group policies against the rules every PowerToys utility goes
/// by, getConfiguredValue and getUtilityEnabledValue in src/common/utils/gpo.h, with a registry
/// that is made up.
/// </summary>
[TestClass]
public class GroupPolicyTests
{
    private const int ErrorSuccess = 0;
    private const int ErrorFileNotFound = 2;
    private const int ErrorAccessDenied = 5;
    private const int ErrorMoreData = 234;

    [TestMethod]
    public void Names_AreTheOnesOfThePolicyDefinitions()
    {
        // POLICIES_PATH, POLICY_CONFIGURE_ENABLED_AWAKE and
        // POLICY_CONFIGURE_ENABLED_GLOBAL_ALL_UTILITIES in gpo.h.
        Assert.AreEqual(@"SOFTWARE\Policies\PowerToys", GroupPolicy.PoliciesPath);
        Assert.AreEqual("ConfigureEnabledUtilityAwake", GroupPolicy.AwakeEnabledValueName);
        Assert.AreEqual("ConfigureGlobalUtilityEnabledState", GroupPolicy.AllUtilitiesEnabledValueName);
    }

    [TestMethod]
    public void PolicyValue_MatchesTheNativeEnumeration()
    {
        // gpo_rule_configured_t in gpo.h.
        Assert.AreEqual(-3, (int)PolicyValue.WrongValue);
        Assert.AreEqual(-2, (int)PolicyValue.Unavailable);
        Assert.AreEqual(-1, (int)PolicyValue.NotConfigured);
        Assert.AreEqual(0, (int)PolicyValue.Disabled);
        Assert.AreEqual(1, (int)PolicyValue.Enabled);
    }

    [TestMethod]
    public void GetConfiguredValue_WithoutPolicyKeys_IsNotConfigured()
    {
        FakeRegistry registry = new();

        Assert.AreEqual(PolicyValue.NotConfigured, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_WhenTheUserKeyCannotBeOpened_IsUnavailable()
    {
        FakeRegistry registry = new() { UserOpenError = ErrorAccessDenied };

        Assert.AreEqual(PolicyValue.Unavailable, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_ReadsTheMachinePolicy()
    {
        FakeRegistry registry = new();

        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 0);
        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 1);
        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 2);
        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_MachinePolicyTakesPrecedenceOverTheUserPolicy()
    {
        FakeRegistry registry = new();
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 1);
        registry.SetUser(GroupPolicy.AwakeEnabledValueName, 0);

        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        // Even a machine value that means nothing.
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 7);

        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_WithoutMachineValue_ReadsTheUserPolicy()
    {
        // No machine key at all.
        FakeRegistry registry = new();
        registry.SetUser(GroupPolicy.AwakeEnabledValueName, 0);

        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        // A machine key that holds other policies.
        registry.SetMachine("SomeOtherPolicy", 1);

        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        registry.SetUser(GroupPolicy.AwakeEnabledValueName, 1);

        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_WhenTheUserKeyLacksTheValue_IsNotConfigured()
    {
        FakeRegistry registry = new();
        registry.SetMachine("SomeOtherPolicy", 1);
        registry.SetUser("SomeOtherPolicy", 0);

        Assert.AreEqual(PolicyValue.NotConfigured, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_WhenTheValueIsNotANumber_IsAWrongValue()
    {
        FakeRegistry registry = new();

        // The text "1": two bytes for the character, two for the end of the text.
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, [0x31, 0x00, 0x00, 0x00]);
        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        // A single byte: the rest of the number keeps what it was set to before the read.
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, [0x00]);
        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, [0x01]);
        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetConfiguredValue_WhenTheMachineValueDoesNotFit_ReadsTheUserPolicy()
    {
        FakeRegistry registry = new();

        // Too long to be a number: the read fails, which counts as no machine value.
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, [0x64, 0x00, 0x69, 0x00, 0x73, 0x00, 0x00, 0x00]);
        Assert.AreEqual(PolicyValue.NotConfigured, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));

        registry.SetUser(GroupPolicy.AwakeEnabledValueName, 0);
        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetConfiguredValue(registry.Read, GroupPolicy.AwakeEnabledValueName));
    }

    [TestMethod]
    public void GetAwakeEnabledValue_ThePolicyOfAwakeDecidesWhenItIsSet()
    {
        FakeRegistry registry = new();
        registry.SetMachine(GroupPolicy.AllUtilitiesEnabledValueName, 0);
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 1);

        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        registry.SetMachine(GroupPolicy.AllUtilitiesEnabledValueName, 1);
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 0);

        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));
    }

    [TestMethod]
    public void GetAwakeEnabledValue_ThePolicyForAllUtilitiesDecidesOtherwise()
    {
        FakeRegistry registry = new();

        Assert.AreEqual(PolicyValue.NotConfigured, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        registry.SetUser(GroupPolicy.AllUtilitiesEnabledValueName, 0);
        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        registry.SetMachine(GroupPolicy.AllUtilitiesEnabledValueName, 1);
        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        // A policy of Awake that means nothing does not count as one.
        registry.SetMachine(GroupPolicy.AwakeEnabledValueName, 2);
        Assert.AreEqual(PolicyValue.Enabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        registry.SetMachine(GroupPolicy.AllUtilitiesEnabledValueName, 0);
        Assert.AreEqual(PolicyValue.Disabled, GroupPolicy.GetAwakeEnabledValue(registry.Read));

        registry.SetMachine(GroupPolicy.AllUtilitiesEnabledValueName, 2);
        Assert.AreEqual(PolicyValue.WrongValue, GroupPolicy.GetAwakeEnabledValue(registry.Read));
    }

    /// <summary>
    /// The PowerToys policy keys of a machine and a user, answering the way RegOpenKeyExW and
    /// RegQueryValueExW answer a caller that has room for a 32-bit number.
    /// </summary>
    private sealed class FakeRegistry
    {
        private readonly Dictionary<string, byte[]> _machine = [];
        private readonly Dictionary<string, byte[]> _user = [];

        /// <summary>
        /// Gets the error opening the user key fails with, when it holds no values.
        /// </summary>
        public int UserOpenError { get; init; } = ErrorFileNotFound;

        public void SetMachine(string name, uint value) => _machine[name] = BitConverter.GetBytes(value);

        public void SetMachine(string name, byte[] data) => _machine[name] = data;

        public void SetUser(string name, uint value) => _user[name] = BitConverter.GetBytes(value);

        public int Read(bool machine, string valueName, ref uint value, out bool keyFound)
        {
            Dictionary<string, byte[]> key = machine ? _machine : _user;

            // A key exists once it holds a value.
            keyFound = key.Count != 0;
            if (!keyFound)
            {
                return machine ? ErrorFileNotFound : UserOpenError;
            }

            if (!key.TryGetValue(valueName, out byte[]? data))
            {
                return ErrorFileNotFound;
            }

            if (data.Length > sizeof(uint))
            {
                return ErrorMoreData;
            }

            // The bytes that are there replace the first bytes of the number.
            byte[] bytes = BitConverter.GetBytes(value);
            data.CopyTo(bytes, 0);
            value = BitConverter.ToUInt32(bytes, 0);

            return ErrorSuccess;
        }
    }
}
