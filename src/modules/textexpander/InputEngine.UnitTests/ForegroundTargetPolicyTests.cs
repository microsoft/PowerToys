// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class ForegroundTargetPolicyTests
{
    [TestMethod]
    public void ApplyIntegrityCeilingMatchesOurIntegrityLevelAgainstMedium()
    {
        uint? ourLevel = ForegroundTargetPolicy.OurIntegrityLevel;

        Assert.IsNotNull(ourLevel, "Current process integrity level should be readable.");
        Assert.AreEqual(
            ourLevel.Value <= ForegroundTargetPolicy.MediumIntegrity,
            ForegroundTargetPolicy.ApplyIntegrityCeiling());
    }

    [TestMethod]
    public void CanDriveWindowReturnsFalseForZeroHandle()
    {
        Assert.IsFalse(ForegroundTargetPolicy.CanDriveWindow(IntPtr.Zero));
        Assert.IsFalse(ForegroundTargetPolicy.CanDriveWindow(IntPtr.Zero, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PowerToys.Settings.exe" }));
    }

    [TestMethod]
    public void TryGetProcessImageNameResizesBufferOnErrorInsufficientBuffer()
    {
        string? fullPath = ForegroundTargetPolicy.TryGetProcessImageName(ForegroundTargetPolicy.CurrentProcessHandle);
        string? resizedPath = ForegroundTargetPolicy.TryGetProcessImageName(ForegroundTargetPolicy.CurrentProcessHandle, initialCapacity: 4);

        Assert.IsFalse(string.IsNullOrWhiteSpace(fullPath));
        Assert.IsTrue(fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase), $"Unexpected image path '{fullPath}'.");
        Assert.AreEqual(fullPath, resizedPath);
        Assert.IsNull(ForegroundTargetPolicy.TryGetProcessImageName(IntPtr.Zero));
    }

    [TestMethod]
    public void IsExcludedProcessImagePathMatchesCaseInsensitively()
    {
        var ignoreCaseSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PowerToys.Settings.exe",
            "PowerToys.TextExpander.Editor.exe",
        };
        var defaultComparerSet = new HashSet<string>
        {
            "PowerToys.Settings.exe",
        };

        Assert.IsTrue(ForegroundTargetPolicy.IsExcludedProcessImagePath(@"C:\Program Files\PowerToys\powertoys.settings.exe", ignoreCaseSet));
        Assert.IsTrue(ForegroundTargetPolicy.IsExcludedProcessImagePath(@"C:\Program Files\PowerToys\PowerToys.TextExpander.Editor.exe", ignoreCaseSet));
        Assert.IsTrue(ForegroundTargetPolicy.IsExcludedProcessImagePath(@"C:\Program Files\PowerToys\POWERTOYS.SETTINGS.EXE", defaultComparerSet));
        Assert.IsFalse(ForegroundTargetPolicy.IsExcludedProcessImagePath(@"C:\Windows\System32\notepad.exe", ignoreCaseSet));
        Assert.IsFalse(ForegroundTargetPolicy.IsExcludedProcessImagePath(null, ignoreCaseSet));
        Assert.IsFalse(ForegroundTargetPolicy.IsExcludedProcessImagePath(string.Empty, ignoreCaseSet));
    }
}
