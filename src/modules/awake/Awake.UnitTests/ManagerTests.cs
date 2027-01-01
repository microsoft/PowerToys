// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

using Awake.Core;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class ManagerTests
{
    [TestMethod]
    [DataRow(true, true, false, true)]
    [DataRow(true, true, true, false)]
    [DataRow(true, false, true, true)]
    [DataRow(false, true, false, false)]
    [DataRow(false, false, true, false)]
    public void Display_IsKeptOnUnlessItMayTurnOffWhileLocked(bool keepDisplayOn, bool allowDisplayOffWhileLocked, bool isScreenLocked, bool expected)
    {
        Assert.AreEqual(expected, Manager.IsDisplayRequired(keepDisplayOn, allowDisplayOffWhileLocked, isScreenLocked));
    }

    [TestMethod]
    [DataRow(AwakeMode.INDEFINITE, false, "indefinite")]
    [DataRow(AwakeMode.INDEFINITE, true, "indefinite-screen-on")]
    [DataRow(AwakeMode.TIMED, false, "timed")]
    [DataRow(AwakeMode.TIMED, true, "timed-screen-on")]
    [DataRow(AwakeMode.EXPIRABLE, false, "expirable")]
    [DataRow(AwakeMode.EXPIRABLE, true, "expirable-screen-on")]
    [DataRow(AwakeMode.APP, true, "indefinite-screen-on")]
    public void TrayIcon_ShowsTheModeAndWhetherTheScreenStaysOn(AwakeMode mode, bool keepsScreenOn, string expected)
    {
        Assert.AreEqual(expected, Manager.GetImage(mode, keepsScreenOn));
        Assert.IsTrue(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", $"{expected}.ico")));
    }

    [TestMethod]
    [DataRow(61, false)]
    [DataRow(60, true)]
    [DataRow(-9, true)]
    [DataRow(-11, false)]
    public void End_IsNearForAMinute(int seconds, bool expected)
    {
        Assert.AreEqual(expected, Manager.IsEndNear(TimeSpan.FromSeconds(seconds)));
    }

    [TestMethod]
    [DataRow(AwakeMode.EXPIRABLE, 0, false)]
    [DataRow(AwakeMode.EXPIRABLE, 1, true)]
    [DataRow(AwakeMode.INDEFINITE, 0, true)]
    [DataRow(AwakeMode.PASSIVE, 0, true)]
    [DataRow(AwakeMode.APP, 0, false)]
    public void Choice_IsNewUnlessItIsTheAppThatHasJustEnded(AwakeMode mode, int minutesLater, bool expected)
    {
        AwakeProperties previous = new() { Mode = AwakeMode.EXPIRABLE };
        AwakeProperties settings = new() { Mode = mode, ExpirationDateTime = previous.ExpirationDateTime.AddMinutes(minutesLater) };

        Assert.AreEqual(expected, Manager.IsNewChoice(settings, previous));
    }

    [TestMethod]
    [DataRow(0.9, "0:00")]
    [DataRow(59, "0:59")]
    [DataRow(599, "9:59")]
    [DataRow(3599, "59:59")]
    [DataRow(3600, "1:00:00")]
    [DataRow(93784, "26:03:04")]
    public void Time_IsShownInHoursMinutesAndSeconds(double seconds, string expected)
    {
        Assert.AreEqual(expected, Manager.FormatTime(TimeSpan.FromSeconds(seconds)));
    }
}
