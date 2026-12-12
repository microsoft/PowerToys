// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using static PowerAccent.Core.PowerAccent;

namespace PowerAccent.Core.UnitTests;

[TestClass]
public sealed class CharacterRankingTests
{
    private static readonly string[] ExpectedUpperOmegaFirst = ["Ω", "Α"];
    private static readonly string[] ExpectedLowerMappingOrder = ["α", "ω"];
    private static readonly string[] ExpectedUpperMappingOrder = ["Α", "Ω"];
    private static readonly string[] ExpectedSortingDisabled = ["Α", "ẞ"];
    private static readonly string[] ExpectedSigmaDeduplicated = ["Σ", "Ϛ"];

    [TestMethod]
    public void FrequencyUsesDisplayedCase()
    {
        static uint Frequency(string character) => character is "Ω" or "α" ? 2u : 1u;

        string[] mapped = ["α", "ω"];
        CollectionAssert.AreEqual(ExpectedUpperOmegaFirst, RankCharacters(mapped, true, true, Frequency, _ => 0));
        CollectionAssert.AreEqual(ExpectedLowerMappingOrder, RankCharacters(mapped, false, true, Frequency, _ => 0));
    }

    [TestMethod]
    public void EqualCountsUseRecencyThenMappingOrder()
    {
        string[] mapped = ["α", "ω"];
        CollectionAssert.AreEqual(ExpectedUpperOmegaFirst, RankCharacters(mapped, true, true, _ => 1, c => c == "Ω" ? 2 : 1));
        CollectionAssert.AreEqual(ExpectedUpperMappingOrder, RankCharacters(mapped, true, true, _ => 1, _ => 1));
    }

    [TestMethod]
    public void SortingDisabledPreservesUppercaseMappingOrder()
    {
        var result = RankCharacters(["α", "ϑ", "ß"], true, false, c => c == "ẞ" ? 2u : 1u, _ => 0);

        CollectionAssert.AreEqual(ExpectedSortingDisabled, result);
    }

    [TestMethod]
    public void UppercaseDuplicatesAreRemovedBeforeUsageSort()
    {
        string[] mapped = ["σ", "ς", "ϛ"];
        var result = RankCharacters(mapped, true, true, c => c == "Σ" ? 2u : 1u, _ => 0);

        CollectionAssert.AreEqual(ExpectedSigmaDeduplicated, result);
    }
}
