// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class WallpaperPreviewCacheTests
{
    [TestMethod]
    public void GetCachesFallbackUntilAnExplicitRefresh()
    {
        var loadCount = 0;
        var cache = new WallpaperPreviewCache(() =>
        {
            loadCount++;
            return loadCount == 1
                ? new WallpaperPreviewSnapshot(null, null)
                : new WallpaperPreviewSnapshot(null, Color.FromArgb(255, 12, 34, 56));
        });

        var initial = cache.Get();
        var cached = cache.Get();

        Assert.AreEqual(1, loadCount);
        Assert.IsFalse(initial.IsAvailable);
        Assert.AreEqual(initial, cached);

        var refreshed = cache.Refresh();
        Assert.AreEqual(2, loadCount);
        Assert.IsTrue(refreshed.IsAvailable);
    }

    [TestMethod]
    public void AColorOnlyWallpaperRemainsAValidPreviewContext()
    {
        var snapshot = new WallpaperPreviewSnapshot(
            null,
            Color.FromArgb(255, 64, 96, 128));

        Assert.IsTrue(snapshot.IsAvailable);
    }

    [TestMethod]
    public void RefreshRetainsLastAvailableSnapshotWhenReloadFails()
    {
        var expected = new WallpaperPreviewSnapshot(
            null,
            Color.FromArgb(255, 0, 99, 177));
        var loadCount = 0;
        var cache = new WallpaperPreviewCache(() =>
        {
            loadCount++;
            return loadCount == 1
                ? expected
                : new WallpaperPreviewSnapshot(null, null);
        });

        Assert.AreEqual(expected, cache.Get());
        Assert.AreEqual(expected, cache.Refresh());
        Assert.AreEqual(2, loadCount);
    }
}
