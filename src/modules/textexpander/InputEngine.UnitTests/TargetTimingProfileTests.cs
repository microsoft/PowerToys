// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class TargetTimingProfileTests
{
    [TestMethod]
    public void StandardProfileMatchesExpectedValues()
    {
        TargetTimingProfile profile = TargetTimingProfile.Standard;

        Assert.AreEqual(0, profile.KeyDelayMs);
        Assert.AreEqual(0, profile.SentenceBoundaryDelayMs);
        Assert.AreEqual(15, profile.PreBackspaceDelayMs);
        Assert.AreEqual(30, profile.PrePasteDelayMs);
        Assert.AreEqual(150, profile.PasteSettleMs);
        Assert.AreEqual(50, profile.PasteSettleFloorMs);
    }

    [TestMethod]
    public void Windows11NotepadProfileMatchesExpectedValues()
    {
        TargetTimingProfile profile = TargetTimingProfile.Windows11Notepad;

        Assert.AreEqual(25, profile.KeyDelayMs);
        Assert.AreEqual(25, profile.SentenceBoundaryDelayMs);
        Assert.AreEqual(15, profile.PreBackspaceDelayMs);
        Assert.AreEqual(300, profile.PrePasteDelayMs);
        Assert.AreEqual(350, profile.PasteSettleMs);
        Assert.AreEqual(150, profile.PasteSettleFloorMs);
    }

    [TestMethod]
    public void ValueEqualityAndWithExpressionWork()
    {
        TargetTimingProfile copy = TargetTimingProfile.Standard with { PrePasteDelayMs = 80 };

        Assert.AreNotEqual(TargetTimingProfile.Standard, copy);
        Assert.AreEqual(80, copy.PrePasteDelayMs);
        Assert.AreEqual(TargetTimingProfile.Standard.KeyDelayMs, copy.KeyDelayMs);
        Assert.AreEqual(TargetTimingProfile.Standard, new TargetTimingProfile(0, 0, 15, 30, 150, 50));
    }
}
