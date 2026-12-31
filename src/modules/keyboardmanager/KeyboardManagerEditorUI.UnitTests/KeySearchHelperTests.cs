// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class KeySearchHelperTests
    {
        private static readonly List<KeyNameEntry> SampleKeys =
        [
            new(0x13, "Pause"),
            new(0xFA, "Play"),
            new(0xB3, "Play/Pause Media"),
            new(0xB0, "Next Track"),
            new(0x41, "A"),
        ];

        [TestMethod]
        public void FilterAndRank_EmptyQuery_ReturnsOriginalOrder()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "  ");
            CollectionAssert.AreEqual(SampleKeys.Select(k => k.DisplayName).ToList(), result.Select(k => k.DisplayName).ToList());
        }

        [TestMethod]
        public void FilterAndRank_ExactPlay_KeepsPlayAheadOfPlayPauseMedia()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "Play");
            Assert.AreEqual("Play", result[0].DisplayName);
            Assert.IsTrue(result.Any(k => k.DisplayName == "Play/Pause Media"));
        }

        [TestMethod]
        public void FilterAndRank_PlayPauseSlash_SelectsPlayPauseMedia()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "Play/Pause");
            Assert.AreEqual("Play/Pause Media", result[0].DisplayName);
            Assert.AreEqual(0xB3, result[0].KeyCode);
        }

        [TestMethod]
        public void FilterAndRank_PlayPauseWithSpace_SelectsPlayPauseMedia()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "play pause");
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("Play/Pause Media", result[0].DisplayName);
        }

        [TestMethod]
        public void FilterAndRank_PlayPauseMediaFullName_SelectsPlayPauseMedia()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "Play/Pause Media");
            Assert.AreEqual("Play/Pause Media", result[0].DisplayName);
        }

        [TestMethod]
        public void FilterAndRank_Pause_KeepsExactPauseFirst()
        {
            var result = KeySearchHelper.FilterAndRank(SampleKeys, "Pause");
            Assert.AreEqual("Pause", result[0].DisplayName);
            Assert.IsTrue(result.Any(k => k.DisplayName == "Play/Pause Media"));
        }

        [TestMethod]
        public void Normalize_TreatsSlashAndSpacesAsEquivalent()
        {
            Assert.AreEqual("play pause media", KeySearchHelper.Normalize("Play/Pause Media"));
            Assert.AreEqual("play pause", KeySearchHelper.Normalize(" play-pause "));
        }
    }
}
