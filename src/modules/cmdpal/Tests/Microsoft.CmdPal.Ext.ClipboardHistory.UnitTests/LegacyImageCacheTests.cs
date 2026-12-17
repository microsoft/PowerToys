// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using Microsoft.CmdPal.Ext.ClipboardHistory.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.ClipboardHistory.UnitTests;

[TestClass]
public class LegacyImageCacheTests
{
    private string _directory = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"{nameof(LegacyImageCacheTests)}-{Guid.NewGuid():N}");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestMethod]
    public void CacheDirectoryMatchesTheFolderEarlierVersionsUsed()
    {
        Assert.AreEqual(
            Path.Combine(Path.GetTempPath(), "PowerToys", "CmdPal", "ClipboardHistory"),
            LegacyImageCache.CacheDirectory);
    }

    [TestMethod]
    public void RemovesCachedPreviewsAndTheEmptyFolder()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(Path.Combine(_directory, "0123ABCD.png"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_directory, "4567EF01.png"), [4, 5, 6]);

        LegacyImageCache.Remove(_directory);

        Assert.IsFalse(Directory.Exists(_directory));
    }

    [TestMethod]
    public void KeepsTheFolderWhenItHoldsOtherFiles()
    {
        Directory.CreateDirectory(_directory);
        var preview = Path.Combine(_directory, "0123ABCD.png");
        var other = Path.Combine(_directory, "notes.txt");
        File.WriteAllBytes(preview, [1, 2, 3]);
        File.WriteAllText(other, "keep");

        LegacyImageCache.Remove(_directory);

        Assert.IsFalse(File.Exists(preview));
        Assert.IsTrue(File.Exists(other));
    }

    [TestMethod]
    public void IgnoresAMissingFolder()
    {
        LegacyImageCache.Remove(_directory);

        Assert.IsFalse(Directory.Exists(_directory));
    }

    [TestMethod]
    public void LeavesPreviewsThatAreStillOpen()
    {
        Directory.CreateDirectory(_directory);
        var preview = Path.Combine(_directory, "0123ABCD.png");
        File.WriteAllBytes(preview, [1, 2, 3]);

        using (new FileStream(preview, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            LegacyImageCache.Remove(_directory);
        }

        Assert.IsTrue(File.Exists(preview));
    }
}
