// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Reflection;
using Awake.Core;
using Awake.Core.Models;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
[DoNotParallelize]
public class ManagerExpirableTests
{
    [TestMethod]
    public void SetExpirableKeepAwake_WhenExpireAtIsInThePast_ReturnsFalseAndDoesNotSetExpirableMode()
    {
        AwakeMode previousMode = Manager.CurrentOperatingMode;
        DateTimeOffset past = DateTimeOffset.Now.AddMinutes(-5);

        bool started = Manager.SetExpirableKeepAwake(past, keepDisplayOn: false);

        Assert.IsFalse(started);
        Assert.AreEqual(previousMode, Manager.CurrentOperatingMode);
    }

    [TestMethod]
    public void SetExpirableKeepAwake_WhenActiveSessionExistsAndExpireAtIsInThePast_PreservesActiveSessionAndTimer()
    {
        bool previousUsePtConfig = Manager.IsUsingPowerToysConfig;
        bool previousIsDisplayOn = GetIsDisplayOn();
        DateTimeOffset previousExpireAt = GetExpireAt();
        BlockingCollection<ExecutionState> stateQueue = GetStateQueue();

        try
        {
            Manager.IsUsingPowerToysConfig = false;

            DateTimeOffset future = DateTimeOffset.Now.AddHours(1);
            Assert.IsTrue(Manager.SetExpirableKeepAwake(future, keepDisplayOn: true));

            DrainStateQueue(stateQueue);

            IDisposable timerBefore = GetTimerSubscription();
            Assert.IsNotNull(timerBefore);

            bool started = Manager.SetExpirableKeepAwake(DateTimeOffset.Now.AddMinutes(-5), keepDisplayOn: false);

            Assert.IsFalse(started);
            Assert.AreEqual(AwakeMode.EXPIRABLE, Manager.CurrentOperatingMode);
            Assert.AreEqual(future, GetExpireAt());
            Assert.AreEqual(0, stateQueue.Count);
            Assert.AreSame(timerBefore, GetTimerSubscription());
        }
        finally
        {
            Manager.SetPassiveKeepAwake(updateSettings: false);
            SetIsDisplayOn(previousIsDisplayOn);
            SetExpireAt(previousExpireAt);
            Manager.IsUsingPowerToysConfig = previousUsePtConfig;
            DrainStateQueue(stateQueue);
        }
    }

    private static BlockingCollection<ExecutionState> GetStateQueue()
    {
        FieldInfo field = typeof(Manager).GetField("_stateQueue", BindingFlags.Static | BindingFlags.NonPublic);
        return (BlockingCollection<ExecutionState>)field.GetValue(null);
    }

    private static IDisposable GetTimerSubscription()
    {
        FieldInfo field = typeof(Manager).GetField("_timerSubscription", BindingFlags.Static | BindingFlags.NonPublic);
        return (IDisposable)field.GetValue(null);
    }

    private static bool GetIsDisplayOn()
    {
        PropertyInfo property = typeof(Manager).GetProperty("IsDisplayOn", BindingFlags.Static | BindingFlags.NonPublic);
        return (bool)property.GetValue(null);
    }

    private static void SetIsDisplayOn(bool value)
    {
        PropertyInfo property = typeof(Manager).GetProperty("IsDisplayOn", BindingFlags.Static | BindingFlags.NonPublic);
        property.SetValue(null, value);
    }

    private static DateTimeOffset GetExpireAt()
    {
        PropertyInfo property = typeof(Manager).GetProperty("ExpireAt", BindingFlags.Static | BindingFlags.NonPublic);
        return (DateTimeOffset)property.GetValue(null);
    }

    private static void SetExpireAt(DateTimeOffset value)
    {
        PropertyInfo property = typeof(Manager).GetProperty("ExpireAt", BindingFlags.Static | BindingFlags.NonPublic);
        property.SetValue(null, value);
    }

    private static void DrainStateQueue(BlockingCollection<ExecutionState> stateQueue)
    {
        while (stateQueue.TryTake(out _))
        {
        }
    }
}
