// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Nodes;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public class SettingsConfigHelperTests
{
    private static readonly string[] ExpectedModuleNames =
    [
        "AdvancedPaste",
        "AlwaysOnTop",
        "Awake",
        "CmdNotFound",
        "CmdPal",
        "ColorPicker",
        "CropAndLock",
        "CursorWrap",
        "EnvironmentVariables",
        "FancyZones",
        "File Explorer Preview",
        "File Locksmith",
        "FindMyMouse",
        "GrabAndMove",
        "Hosts",
        "Image Resizer",
        "Keyboard Manager",
        "LightSwitch",
        "Measure Tool",
        "MouseHighlighter",
        "MouseJump",
        "MousePointerCrosshairs",
        "MouseWithoutBorders",
        "NewPlus",
        "Peek",
        "PowerDisplay",
        "PowerRename",
        "PowerToys Run",
        "QuickAccent",
        "RegistryPreview",
        "SeamlessCursor",
        "Shortcut Guide",
        "TextExtractor",
        "Workspaces",
        "ZoomIt",
    ];

    [TestMethod]
    public void ConfigureGlobalModuleSettingsSeedsExactFreshProfileBaseline()
    {
        var root = new JsonObject();

        SettingsConfigHelper.ConfigureGlobalModuleSettings(root, "Image Resizer");

        var enabled = root["enabled"]!.AsObject();
        CollectionAssert.AreEquivalent(ExpectedModuleNames, enabled.Select(property => property.Key).ToArray());
        foreach (var moduleName in ExpectedModuleNames)
        {
            Assert.AreEqual(moduleName == "Image Resizer", enabled[moduleName]!.GetValue<bool>(), moduleName);
        }
    }

    [TestMethod]
    public void ConfigureGlobalModuleSettingsHandlesUnknownModuleKeys()
    {
        var root = new JsonObject
        {
            ["enabled"] = new JsonObject
            {
                ["ExistingFutureModule"] = true,
            },
        };

        SettingsConfigHelper.ConfigureGlobalModuleSettings(root, "RequestedFutureModule");

        var enabled = root["enabled"]!.AsObject();
        Assert.IsFalse(enabled["ExistingFutureModule"]!.GetValue<bool>());
        Assert.IsTrue(enabled["RequestedFutureModule"]!.GetValue<bool>());
    }

    [TestMethod]
    public void PreserveFileRestoresExistingBytes()
    {
        var root = CreateTemporaryDirectory();
        var path = Path.Combine(root, "module", "settings.json");
        var original = new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, original);

            using (SettingsConfigHelper.PreserveFile(path))
            {
                File.WriteAllText(path, "changed");
            }

            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void PreserveFileDeletesFileCreatedInsideScope()
    {
        var root = CreateTemporaryDirectory();
        var path = Path.Combine(root, "module", "settings.json");

        try
        {
            using (SettingsConfigHelper.PreserveFile(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "created by test");
            }

            Assert.IsFalse(File.Exists(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PreserveFileRestoresAbsenceWhenParentDirectoryIsMissing(bool createThenRemoveParent)
    {
        var root = CreateTemporaryDirectory();
        var parent = Path.Combine(root, "module");
        var path = Path.Combine(parent, "settings.json");

        try
        {
            using (SettingsConfigHelper.PreserveFile(path))
            {
                if (createThenRemoveParent)
                {
                    Directory.CreateDirectory(parent);
                    File.WriteAllText(path, "temporary");
                    Directory.Delete(parent, recursive: true);
                }
            }

            Assert.IsFalse(File.Exists(path));
            Assert.IsFalse(Directory.Exists(parent), "Restoring absence should not create the parent directory.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void PreserveFirstRunSettingsRestoresExistingFiles()
    {
        var root = CreateTemporaryDirectory();
        var settingsPath = Path.Combine(root, "settings.json");
        var oobePath = Path.Combine(root, "oobe_settings.json");
        var placementPath = Path.Combine(root, "settings-placement.json");
        var originalSettings = new byte[] { 1, 2, 3 };
        var originalOobe = new byte[] { 4, 5, 6 };
        var originalPlacement = new byte[] { 7, 8, 9 };

        try
        {
            File.WriteAllBytes(settingsPath, originalSettings);
            File.WriteAllBytes(oobePath, originalOobe);
            File.WriteAllBytes(placementPath, originalPlacement);

            using (SettingsConfigHelper.PreserveFirstRunSettings(root))
            {
                File.WriteAllText(settingsPath, "changed settings");
                File.WriteAllText(oobePath, "changed oobe");
                File.WriteAllText(placementPath, "changed placement");
            }

            CollectionAssert.AreEqual(originalSettings, File.ReadAllBytes(settingsPath));
            CollectionAssert.AreEqual(originalOobe, File.ReadAllBytes(oobePath));
            CollectionAssert.AreEqual(originalPlacement, File.ReadAllBytes(placementPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void PreserveFirstRunSettingsDeletesCreatedFiles()
    {
        var root = CreateTemporaryDirectory();
        var settingsPath = Path.Combine(root, "settings.json");
        var oobePath = Path.Combine(root, "oobe_settings.json");
        var placementPath = Path.Combine(root, "settings-placement.json");

        try
        {
            using (SettingsConfigHelper.PreserveFirstRunSettings(root))
            {
                File.WriteAllText(settingsPath, "created settings");
                File.WriteAllText(oobePath, "created oobe");
                File.WriteAllText(placementPath, "created placement");
            }

            Assert.IsFalse(File.Exists(settingsPath));
            Assert.IsFalse(File.Exists(oobePath));
            Assert.IsFalse(File.Exists(placementPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void PreserveFirstRunSettingsRestoresFirstSnapshotWhenSecondFails()
    {
        var root = CreateTemporaryDirectory();
        var settingsPath = Path.Combine(root, "settings.json");
        var oobePath = Path.Combine(root, "oobe_settings.json");
        var originalSettings = new byte[] { 1, 2, 3 };

        try
        {
            File.WriteAllBytes(settingsPath, originalSettings);
            File.WriteAllText(oobePath, "locked");

            using var lockedOobe = new FileStream(oobePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.ThrowsExactly<IOException>(() => SettingsConfigHelper.PreserveFirstRunSettings(root));
            CollectionAssert.AreEqual(originalSettings, File.ReadAllBytes(settingsPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void PreserveFirstRunSettingsRestoresEarlierSnapshotsWhenPlacementFails()
    {
        var root = CreateTemporaryDirectory();
        var settingsPath = Path.Combine(root, "settings.json");
        var oobePath = Path.Combine(root, "oobe_settings.json");
        var placementPath = Path.Combine(root, "settings-placement.json");
        var originalSettings = new byte[] { 1, 2, 3 };
        var originalOobe = new byte[] { 4, 5, 6 };

        try
        {
            File.WriteAllBytes(settingsPath, originalSettings);
            File.WriteAllBytes(oobePath, originalOobe);
            File.WriteAllText(placementPath, "locked");

            using var lockedPlacement = new FileStream(placementPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.ThrowsExactly<IOException>(() => SettingsConfigHelper.PreserveFirstRunSettings(root));
            CollectionAssert.AreEqual(originalSettings, File.ReadAllBytes(settingsPath));
            CollectionAssert.AreEqual(originalOobe, File.ReadAllBytes(oobePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "PowerToys-UITestAutomation-UnitTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
