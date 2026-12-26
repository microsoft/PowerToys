// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UITests;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public class PeekArchiveCountCueContractTests
{
    [TestMethod]
    [DataRow("1 directories", 1, true)]
    [DataRow("4 files", 4, true)]
    [DataRow("Dateien: (4)", 4, true)]
    [DataRow("11 directories", 1, false)]
    [DataRow("14 files", 4, false)]
    [DataRow("Files: (40)", 4, false)]
    [DataRow("-4 files", 4, false)]
    [DataRow("4 of 14 files", 4, false)]
    [DataRow("Files", 4, false)]
    public void RequiresOneCompleteExpectedTotal(string caption, int expectedCount, bool expectedMatch)
    {
        Assert.AreEqual(expectedMatch, PeekArchiveCountCue.HasExpectedCount(caption, expectedCount));
    }
}
