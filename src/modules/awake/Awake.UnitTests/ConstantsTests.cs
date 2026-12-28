// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;

using Awake.Core;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using AwakeConstants = Awake.Core.Constants;
using AwakeMode = Awake.Core.Models.AwakeMode;
using SettingsAwakeMode = Microsoft.PowerToys.Settings.UI.Library.AwakeMode;
using SharedConstants = PowerToys.Interop.Constants;

namespace Awake.UnitTests;

/// <summary>
/// Awake keeps its own copy of a few values that the rest of PowerToys gets from shared
/// libraries, so that it does not have to load those libraries to start. These tests fail when
/// a copy and its original drift apart.
/// </summary>
[TestClass]
public class ConstantsTests
{
    [TestMethod]
    public void ExitEventName_IsTheEventTheRunnerSignals()
    {
        Assert.AreEqual(AwakeConstants.ExitEventName, SharedConstants.AwakeExitEvent());
    }

    [TestMethod]
    public void AppDataDirectory_IsThePowerToysDataFolder()
    {
        Assert.AreEqual(SharedConstants.AppDataPath(), AwakeConstants.GetAppDataDirectory());
    }

    [TestMethod]
    public void SettingsFile_IsTheOneTheSettingsLibraryReadsAndWrites()
    {
        string expected = SettingsUtils.Default.GetSettingsFilePath(AwakeSettings.ModuleName);
        string actual = Path.Combine(AwakeConstants.GetAppDataDirectory(), AwakeConstants.AppName, AwakeConstants.SettingsFileName);

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void LanguageFile_IsTheOneTheLanguageHelperReads()
    {
        string expected = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + ManagedCommon.LanguageHelper.SettingsFilePath + ManagedCommon.LanguageHelper.SettingsFile;
        string actual = Path.Combine(AwakeConstants.GetAppDataDirectory(), AwakeConstants.LanguageFileName);

        Assert.AreEqual(Path.GetFullPath(expected), Path.GetFullPath(actual));
    }

    [TestMethod]
    public void Version_IsTheFileVersionOfAwake()
    {
        string? fileVersion = typeof(AwakeConstants).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;

        Assert.AreEqual(fileVersion, AwakeConstants.GetVersion());
    }

    [TestMethod]
    public void Version_IsTheVersionTheSettingsLibraryWrites()
    {
        Assert.AreEqual(new AwakeSettings().Version, AwakeConstants.GetVersion());
    }

    [TestMethod]
    public void AwakeMode_MatchesTheSettingsLibrary()
    {
        SettingsAwakeMode[] expected = Enum.GetValues<SettingsAwakeMode>();
        AwakeMode[] actual = Enum.GetValues<AwakeMode>();

        Assert.HasCount(expected.Length, actual);

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.AreEqual((int)expected[i], (int)actual[i]);
            Assert.AreEqual(expected[i].ToString(), actual[i].ToString());
        }
    }

    [TestMethod]
    public void GetModeName_IsTheNameOfTheMode()
    {
        foreach (SettingsAwakeMode mode in Enum.GetValues<SettingsAwakeMode>())
        {
            Assert.AreEqual(mode.ToString(), Manager.GetModeName((AwakeMode)(int)mode));
        }

        Assert.AreEqual(((SettingsAwakeMode)17).ToString(), Manager.GetModeName((AwakeMode)17));
        Assert.AreEqual((-1).ToString(CultureInfo.InvariantCulture), Manager.GetModeName((AwakeMode)(-1)));
    }
}
