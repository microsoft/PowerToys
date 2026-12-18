// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerAccent.Core.Tools;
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
        static string[] Sort(string[] candidates) => CharactersUsageInfo.SortByUsage(candidates, Frequency, static _ => 0);

        string[] mapped = ["α", "ω"];
        CollectionAssert.AreEqual(ExpectedUpperOmegaFirst, RankCharacters(mapped, true, true, Sort));
        CollectionAssert.AreEqual(ExpectedLowerMappingOrder, RankCharacters(mapped, false, true, Sort));
    }

    [TestMethod]
    public void EqualCountsUseRecencyThenMappingOrder()
    {
        string[] mapped = ["α", "ω"];
        CollectionAssert.AreEqual(
            ExpectedUpperOmegaFirst,
            RankCharacters(mapped, true, true, static candidates => CharactersUsageInfo.SortByUsage(candidates, static _ => 1, static c => c == "Ω" ? 2 : 1)));
        CollectionAssert.AreEqual(
            ExpectedUpperMappingOrder,
            RankCharacters(mapped, true, true, static candidates => CharactersUsageInfo.SortByUsage(candidates, static _ => 1, static _ => 1)));
    }

    [TestMethod]
    public void SortingDisabledPreservesUppercaseMappingOrder()
    {
        var result = RankCharacters(
            ["α", "ϑ", "ß"],
            true,
            false,
            static _ => throw new AssertFailedException("Sort should not be called when usage sorting is disabled."));

        CollectionAssert.AreEqual(ExpectedSortingDisabled, result);
    }

    [TestMethod]
    public void UppercaseDuplicatesAreRemovedBeforeUsageSort()
    {
        string[] mapped = ["σ", "ς", "ϛ"];
        var result = RankCharacters(
            mapped,
            true,
            true,
            static candidates => CharactersUsageInfo.SortByUsage(candidates, static c => c == "Σ" ? 2u : 1u, static _ => 0));

        CollectionAssert.AreEqual(ExpectedSigmaDeduplicated, result);
    }
}
