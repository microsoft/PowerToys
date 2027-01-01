// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using ManagedCommon.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests;

[TestClass]
public sealed class SettingsDeepLinkTests
{
    [TestMethod]
    [DataRow(SettingsDeepLink.SettingsWindow.Dashboard, "Dashboard")]
    [DataRow(SettingsDeepLink.SettingsWindow.Overview, "Overview")]
    [DataRow(SettingsDeepLink.SettingsWindow.AlwaysOnTop, "AlwaysOnTop")]
    [DataRow(SettingsDeepLink.SettingsWindow.Awake, "Awake")]
    [DataRow(SettingsDeepLink.SettingsWindow.ColorPicker, "ColorPicker")]
    [DataRow(SettingsDeepLink.SettingsWindow.CmdNotFound, "CmdNotFound")]
    [DataRow(SettingsDeepLink.SettingsWindow.LightSwitch, "LightSwitch")]
    [DataRow(SettingsDeepLink.SettingsWindow.FancyZones, "FancyZones")]
    [DataRow(SettingsDeepLink.SettingsWindow.FileLocksmith, "FileLocksmith")]
    [DataRow(SettingsDeepLink.SettingsWindow.ImageResizer, "ImageResizer")]
    [DataRow(SettingsDeepLink.SettingsWindow.KBM, "KBM")]
    [DataRow(SettingsDeepLink.SettingsWindow.MouseUtils, "MouseUtils")]
    [DataRow(SettingsDeepLink.SettingsWindow.MouseWithoutBorders, "MouseWithoutBorders")]
    [DataRow(SettingsDeepLink.SettingsWindow.Peek, "Peek")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerAccent, "PowerAccent")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerLauncher, "PowerLauncher")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerRename, "PowerRename")]
    [DataRow(SettingsDeepLink.SettingsWindow.FileExplorer, "FileExplorer")]
    [DataRow(SettingsDeepLink.SettingsWindow.ShortcutGuide, "ShortcutGuide")]
    [DataRow(SettingsDeepLink.SettingsWindow.Hosts, "Hosts")]
    [DataRow(SettingsDeepLink.SettingsWindow.MeasureTool, "MeasureTool")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerOCR, "PowerOcr")]
    [DataRow(SettingsDeepLink.SettingsWindow.Workspaces, "Workspaces")]
    [DataRow(SettingsDeepLink.SettingsWindow.RegistryPreview, "RegistryPreview")]
    [DataRow(SettingsDeepLink.SettingsWindow.CropAndLock, "CropAndLock")]
    [DataRow(SettingsDeepLink.SettingsWindow.EnvironmentVariables, "EnvironmentVariables")]
    [DataRow(SettingsDeepLink.SettingsWindow.AdvancedPaste, "AdvancedPaste")]
    [DataRow(SettingsDeepLink.SettingsWindow.NewPlus, "NewPlus")]
    [DataRow(SettingsDeepLink.SettingsWindow.CmdPal, "CmdPal")]
    [DataRow(SettingsDeepLink.SettingsWindow.ZoomIt, "ZoomIt")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerDisplay, "PowerDisplay")]
    public void SettingsWindowNameToStringReturnsExpectedCliName(SettingsDeepLink.SettingsWindow window, string expected)
    {
        Assert.AreEqual(expected, SettingsDeepLink.SettingsWindowNameToString(window));
    }

    [TestMethod]
    public void SettingsWindowNameToStringHandlesEveryDefinedEnumValue()
    {
        foreach (SettingsDeepLink.SettingsWindow window in Enum.GetValues<SettingsDeepLink.SettingsWindow>())
        {
            string name = SettingsDeepLink.SettingsWindowNameToString(window);
            Assert.IsFalse(string.IsNullOrEmpty(name), $"SettingsWindow.{window} must map to a non-empty CLI name.");
        }
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(999)]
    public void SettingsWindowNameToStringReturnsEmptyForUndefinedValue(int rawValue)
    {
        Assert.AreEqual(string.Empty, SettingsDeepLink.SettingsWindowNameToString((SettingsDeepLink.SettingsWindow)rawValue));
    }

    [TestMethod]
    public void SettingsWindowPreservesUnderlyingIntegerValues()
    {
        (SettingsDeepLink.SettingsWindow Window, int ExpectedValue)[] expected =
        [
            (SettingsDeepLink.SettingsWindow.Dashboard, 0),
            (SettingsDeepLink.SettingsWindow.Overview, 1),
            (SettingsDeepLink.SettingsWindow.AlwaysOnTop, 2),
            (SettingsDeepLink.SettingsWindow.Awake, 3),
            (SettingsDeepLink.SettingsWindow.ColorPicker, 4),
            (SettingsDeepLink.SettingsWindow.CmdNotFound, 5),
            (SettingsDeepLink.SettingsWindow.LightSwitch, 6),
            (SettingsDeepLink.SettingsWindow.FancyZones, 7),
            (SettingsDeepLink.SettingsWindow.FileLocksmith, 8),
            (SettingsDeepLink.SettingsWindow.ImageResizer, 9),
            (SettingsDeepLink.SettingsWindow.KBM, 10),
            (SettingsDeepLink.SettingsWindow.MouseUtils, 11),
            (SettingsDeepLink.SettingsWindow.MouseWithoutBorders, 12),
            (SettingsDeepLink.SettingsWindow.Peek, 13),
            (SettingsDeepLink.SettingsWindow.PowerAccent, 14),
            (SettingsDeepLink.SettingsWindow.PowerLauncher, 15),
            (SettingsDeepLink.SettingsWindow.PowerRename, 16),
            (SettingsDeepLink.SettingsWindow.FileExplorer, 17),
            (SettingsDeepLink.SettingsWindow.ShortcutGuide, 18),
            (SettingsDeepLink.SettingsWindow.Hosts, 19),
            (SettingsDeepLink.SettingsWindow.MeasureTool, 20),
            (SettingsDeepLink.SettingsWindow.PowerOCR, 21),
            (SettingsDeepLink.SettingsWindow.Workspaces, 22),
            (SettingsDeepLink.SettingsWindow.RegistryPreview, 23),
            (SettingsDeepLink.SettingsWindow.CropAndLock, 24),
            (SettingsDeepLink.SettingsWindow.EnvironmentVariables, 25),
            (SettingsDeepLink.SettingsWindow.AdvancedPaste, 26),
            (SettingsDeepLink.SettingsWindow.NewPlus, 27),
            (SettingsDeepLink.SettingsWindow.CmdPal, 28),
            (SettingsDeepLink.SettingsWindow.ZoomIt, 29),
            (SettingsDeepLink.SettingsWindow.PowerDisplay, 30),
        ];

        var values = Enum.GetValues<SettingsDeepLink.SettingsWindow>();
        Assert.HasCount(expected.Length, values);

        foreach (var (window, expectedValue) in expected)
        {
            Assert.AreEqual(expectedValue, (int)window, $"SettingsWindow.{window} must preserve integer value {expectedValue}.");
        }
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void TryCreateProcessStartInfoReturnsFalseWhenInstallPathMissing(string installPath)
    {
        bool fileExistsCalled = false;

        bool created = SettingsDeepLink.TryCreateProcessStartInfo(
            SettingsDeepLink.SettingsWindow.Dashboard,
            installPath,
            _ =>
            {
                fileExistsCalled = true;
                return true;
            },
            out var startInfo);

        Assert.IsFalse(created);
        Assert.IsNull(startInfo);
        Assert.IsFalse(fileExistsCalled);
    }

    [TestMethod]
    public void TryCreateProcessStartInfoReturnsFalseWhenExecutableMissing()
    {
        const string installPath = @"C:\Program Files\PowerToys";
        string checkedPath = null;

        bool created = SettingsDeepLink.TryCreateProcessStartInfo(
            SettingsDeepLink.SettingsWindow.PowerDisplay,
            installPath,
            path =>
            {
                checkedPath = path;
                return false;
            },
            out var startInfo);

        Assert.IsFalse(created);
        Assert.IsNull(startInfo);
        Assert.AreEqual(Path.Combine(installPath, "PowerToys.exe"), checkedPath);
    }

    [TestMethod]
    public void TryCreateProcessStartInfoThrowsWhenFileExistsIsNull()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            SettingsDeepLink.TryCreateProcessStartInfo(
                SettingsDeepLink.SettingsWindow.Dashboard,
                @"C:\Program Files\PowerToys",
                null,
                out _));
    }

    [TestMethod]
    [DataRow(SettingsDeepLink.SettingsWindow.Dashboard, "Dashboard")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerOCR, "PowerOcr")]
    [DataRow(SettingsDeepLink.SettingsWindow.PowerDisplay, "PowerDisplay")]
    public void TryCreateProcessStartInfoBuildsExpectedStartInfo(SettingsDeepLink.SettingsWindow window, string expectedWindowArg)
    {
        const string installPath = @"C:\Program Files\PowerToys";

        bool created = SettingsDeepLink.TryCreateProcessStartInfo(
            window,
            installPath,
            _ => true,
            out var startInfo);

        Assert.IsTrue(created);
        Assert.IsNotNull(startInfo);
        Assert.AreEqual(Path.Combine(installPath, "PowerToys.exe"), startInfo.FileName);
        Assert.AreEqual("--open-settings=" + expectedWindowArg, startInfo.Arguments);
        Assert.IsFalse(startInfo.UseShellExecute);
    }
}
