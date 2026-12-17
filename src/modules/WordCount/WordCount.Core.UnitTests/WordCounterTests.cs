// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WordCount.Core.UnitTests
{
    [TestClass]
    public sealed class WordCounterTests
    {
        [TestMethod]
        [DataRow("", 0)]
        [DataRow(" \r\n\t... !!! \U0001F600", 0)]
        [DataRow("one  two\r\nthree\tfour", 4)]
        [DataRow("don't mother-in-law O\u2019Reilly", 3)]
        [DataRow("caf\u00e9 nai\u0308ve \u4e2d\u6587 123", 4)]
        [DataRow("one\u2014two", 2)]
        [DataRow("non\u2011breaking", 1)]
        public void Count_RecognizesWords(string text, int expected)
        {
            Assert.AreEqual(expected, WordCounter.Count(text));
        }

        [TestMethod]
        public void Count_LongSelection_DoesNotRequireBacktracking()
        {
            Assert.AreEqual(1, WordCounter.Count(new string('a', 1_000_000)));
        }

        [TestMethod]
        public void Count_Null_RejectsInput()
        {
            Assert.ThrowsExactly<ArgumentNullException>(() => WordCounter.Count(null!));
        }

        [TestMethod]
        public void Count_UnpairedSurrogates_AreNotWords()
        {
            Assert.AreEqual(1, WordCounter.Count("\ud800 word \udfff"));
        }

        [TestMethod]
        public void FuzzTarget_HandlesArbitraryUtf16()
        {
            var random = new Random(27043);
            for (var iteration = 0; iteration < 1_000; iteration++)
            {
                var data = new byte[random.Next(2_049)];
                random.NextBytes(data);
                FuzzTests.WordCounterFuzzer.FuzzTest(data);
            }
        }
    }
}
