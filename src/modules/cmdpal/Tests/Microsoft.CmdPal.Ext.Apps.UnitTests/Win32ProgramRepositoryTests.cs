// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CmdPal.Ext.Apps.Programs;
using Microsoft.CmdPal.Ext.Apps.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.Apps.UnitTests;

[TestClass]
public class Win32ProgramRepositoryTests
{
    private static Win32Program CreateShortcutProgram(string name, string lnkPath, string targetPath, string description = "Test description")
    {
        return new Win32Program
        {
            Name = name,
            ExecutableName = Path.GetFileName(lnkPath),
            LnkFilePath = lnkPath,
            UniqueIdentifier = lnkPath,
            FullPath = targetPath,
            ParentDirectory = Path.GetDirectoryName(lnkPath) ?? string.Empty,
            Description = description,
            AppType = Win32Program.ApplicationType.ShortcutApplication,
            Valid = true,
            Enabled = true,
        };
    }

    [TestMethod]
    public void HandleAppChanged_ReplacesExistingShortcutWhenTargetChangesWithoutDuplicate()
    {
        var lnkPath = @"C:\Users\Test\Desktop\Readest.lnk";
        var oldApp = CreateShortcutProgram("Readest", lnkPath, @"C:\Users\Test\AppData\Local\Programs\Readest\readest.exe");
        var newApp = CreateShortcutProgram("Readest", lnkPath, @"C:\Program Files\Readest\readest.exe", "Updated description");

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            Array.Empty<string>(),
            path => string.Equals(path, lnkPath, StringComparison.OrdinalIgnoreCase) ? newApp : null,
            _ => true,
            (_, _) => Array.Empty<string>());

        repository.SetList([oldApp]);

        repository.HandleAppChanged(lnkPath);

        var items = repository.Items;
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(@"C:\Program Files\Readest\readest.exe", items[0].FullPath);
        Assert.AreEqual("Updated description", items[0].Description);
        Assert.IsTrue(repository.ShouldReload());
    }

    [TestMethod]
    public void HandleAppChanged_RemovesBrokenShortcutWhenTargetDisappears()
    {
        var lnkPath = @"C:\Users\Test\Desktop\Readest.lnk";
        var oldApp = CreateShortcutProgram("Readest", lnkPath, @"C:\Users\Test\AppData\Local\Programs\Readest\readest.exe");

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            Array.Empty<string>(),
            _ => null,
            _ => false,
            (_, _) => Array.Empty<string>());

        repository.SetList([oldApp]);

        repository.HandleAppChanged(lnkPath);

        Assert.AreEqual(0, repository.Items.Count);
        Assert.IsTrue(repository.ShouldReload());
    }

    [TestMethod]
    public void HandleAppChanged_RestoresSurvivingShortcutWhenModifiedShortcutBreaks()
    {
        var startMenuRoot = @"C:\ProgramData\Microsoft\Windows\Start Menu";
        var desktopRoot = @"C:\Users\Test\Desktop";
        var desktopLnk = Path.Combine(desktopRoot, "Readest.lnk");
        var startMenuLnk = Path.Combine(startMenuRoot, "Programs", "Readest.lnk");

        var oldDesktopApp = CreateShortcutProgram("Readest", desktopLnk, @"C:\Users\Test\AppData\Local\Programs\Readest\readest.exe");
        var startMenuApp = CreateShortcutProgram("Readest", startMenuLnk, @"C:\Program Files\Readest\readest.exe");

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            [startMenuRoot, desktopRoot],
            path => string.Equals(path, startMenuLnk, StringComparison.OrdinalIgnoreCase) ? startMenuApp : null,
            path => string.Equals(path, startMenuLnk, StringComparison.OrdinalIgnoreCase),
            (root, _) => string.Equals(root, startMenuRoot, StringComparison.OrdinalIgnoreCase) ? [startMenuLnk] : Array.Empty<string>());

        repository.SetList([oldDesktopApp]);

        repository.HandleAppChanged(desktopLnk);

        var items = repository.Items;
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(startMenuLnk, items[0].LnkFilePath);
        Assert.AreEqual(@"C:\Program Files\Readest\readest.exe", items[0].FullPath);
        Assert.IsTrue(repository.ShouldReload());
    }

    [TestMethod]
    public void HandleAppDeleted_DoesNotRemoveOtherInstallationWithSameShortcutName()
    {
        var programDataLnk = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Readest.lnk";
        var desktopLnk = @"C:\Users\Test\Desktop\Readest.lnk";
        var deletedUserStartMenuLnk = @"C:\Users\Test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Readest.lnk";

        var programFilesApp = CreateShortcutProgram("Readest", programDataLnk, @"C:\Program Files\Readest\readest.exe");
        var localUserApp = CreateShortcutProgram("Readest", desktopLnk, @"C:\Users\Test\AppData\Local\Programs\Readest\readest.exe");

        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            programDataLnk,
            desktopLnk,
        };

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            Array.Empty<string>(),
            _ => null,
            existingFiles.Contains,
            (_, _) => Array.Empty<string>());

        repository.SetList([programFilesApp, localUserApp]);

        repository.HandleAppDeleted(deletedUserStartMenuLnk);

        var items = repository.Items;
        Assert.AreEqual(2, items.Count);
        Assert.IsTrue(items.Any(i => string.Equals(i.LnkFilePath, programDataLnk, StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(items.Any(i => string.Equals(i.LnkFilePath, desktopLnk, StringComparison.OrdinalIgnoreCase)));
    }

    [TestMethod]
    public void HandleAppDeleted_PromotesSurvivingDuplicateShortcutWhenIndexedShortcutIsDeleted()
    {
        var startMenuRoot = @"C:\ProgramData\Microsoft\Windows\Start Menu";
        var desktopRoot = @"C:\Users\Test\Desktop";
        var startMenuLnk = Path.Combine(startMenuRoot, "Programs", "Readest.lnk");
        var desktopLnk = Path.Combine(desktopRoot, "Readest.lnk");
        var targetExe = @"C:\Program Files\Readest\readest.exe";

        var startMenuApp = CreateShortcutProgram("Readest", startMenuLnk, targetExe);
        var desktopApp = CreateShortcutProgram("Readest", desktopLnk, targetExe);

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            [startMenuRoot, desktopRoot],
            path => string.Equals(path, desktopLnk, StringComparison.OrdinalIgnoreCase) ? desktopApp : null,
            path => string.Equals(path, desktopLnk, StringComparison.OrdinalIgnoreCase),
            (root, _) => string.Equals(root, desktopRoot, StringComparison.OrdinalIgnoreCase) ? [desktopLnk] : Array.Empty<string>());

        repository.SetList([startMenuApp]);

        repository.HandleAppDeleted(startMenuLnk);

        var items = repository.Items;
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(desktopLnk, items[0].LnkFilePath);
        Assert.AreEqual(targetExe, items[0].FullPath);
        Assert.IsTrue(repository.ShouldReload());
    }

    [TestMethod]
    public void HandleAppDeleted_RemovesStaleEntryWhenSourceFileDoesNotExist()
    {
        var staleLnk = @"C:\Users\Test\Desktop\Cancelled.lnk";
        var deletedLnk = @"C:\Users\Test\Start Menu\Cancelled.lnk";
        var staleApp = CreateShortcutProgram("Cancelled", staleLnk, @"C:\Temp\cancelled.exe");

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            Array.Empty<string>(),
            _ => null,
            _ => false,
            (_, _) => Array.Empty<string>());

        repository.SetList([staleApp]);

        repository.HandleAppDeleted(deletedLnk);

        Assert.AreEqual(0, repository.Items.Count);
        Assert.IsTrue(repository.ShouldReload());
    }

    [TestMethod]
    public void HandleAppRenamed_RemovesOldShortcutAndAddsNewShortcut()
    {
        var oldLnk = @"C:\Users\Test\Desktop\Readest.lnk";
        var newLnk = @"C:\Users\Test\Desktop\Readest New.lnk";
        var targetExe = @"C:\Program Files\Readest\readest.exe";

        var oldApp = CreateShortcutProgram("Readest", oldLnk, targetExe);
        var newApp = CreateShortcutProgram("Readest New", newLnk, targetExe);

        var repository = new Win32ProgramRepository(
            Array.Empty<IFileSystemWatcherWrapper>(),
            AllAppsSettings.Instance,
            Array.Empty<string>(),
            path => string.Equals(path, newLnk, StringComparison.OrdinalIgnoreCase) ? newApp : null,
            path => string.Equals(path, newLnk, StringComparison.OrdinalIgnoreCase),
            (_, _) => Array.Empty<string>());

        repository.SetList([oldApp]);

        repository.HandleAppRenamed(oldLnk, newLnk);

        var items = repository.Items;
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(newLnk, items[0].LnkFilePath);
        Assert.AreEqual("Readest New", items[0].Name);
        Assert.IsTrue(repository.ShouldReload());
    }
}
