// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UITests;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public sealed class PeekArchiveSizeCueContractTests
{
    // The first four labels are from the existing x64Win11 golden for 7.zip.
    [TestMethod]
    [DataRow("122 bytes (122 bytes)", 122L, "en-US", true)]
    [DataRow("433 KB (443,579 bytes)", 443579L, "en-US", true)]
    [DataRow("43.6 KB (44,743 bytes)", 44743L, "en-US", true)]
    [DataRow("16.1 KB (16,488 bytes)", 16488L, "en-US", true)]
    [DataRow("1 byte (1 byte)", 1L, "en-US", true)]
    [DataRow("433 KB (443.579 bytes)", 443579L, "de-DE", true)]
    [DataRow("433 KB (443,578 bytes)", 443579L, "en-US", false)]
    [DataRow("433 KB (443,579 bytes) (extracted 493 KB)", 443579L, "en-US", false)]
    [DataRow(" (443,579 bytes)", 443579L, "en-US", false)]
    [DataRow("(443,579 bytes)", 443579L, "en-US", false)]
    [DataRow("433 KB (443579 bytes)", 443579L, "en-US", false)]
    public void RequiresExactByteCountAfterReadableSize(string label, long byteCount, string culture, bool expectedMatch)
    {
        var suffix = PeekArchiveSizeCue.GetByteCountSuffix(byteCount, CultureInfo.GetCultureInfo(culture));
        Assert.AreEqual(expectedMatch, PeekArchiveSizeCue.HasByteCountSuffix(label, suffix));
    }
}
