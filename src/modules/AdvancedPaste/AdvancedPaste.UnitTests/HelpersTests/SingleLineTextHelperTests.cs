// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;

using AdvancedPaste.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AdvancedPaste.UnitTests.HelpersTests;

[TestClass]
public sealed class SingleLineTextHelperTests
{
    [TestMethod]
    [DataRow("First\r\nSecond", "First Second")]
    [DataRow("First\nSecond", "First Second")]
    [DataRow("First\rSecond", "First Second")]
    [DataRow("First\n\nSecond", "First Second")]
    [DataRow("First\n  \nSecond", "First Second")]
    [DataRow("  First \r\n\t Second  ", "First Second")]
    [DataRow("Already on one line", "Already on one line")]
    [DataRow("  indented", "indented")]
    [DataRow("\u200B\nX", "\u200B X")]
    [DataRow("Keep\tinternal\ttabs", "Keep\tinternal\ttabs")]
    [DataRow("One\u00A0\r\n\u2003Two", "One Two")]
    [DataRow("One\u2028\u202F\t\u2029\u3000Two", "One Two")]
    [DataRow("Keep\u00A0internal\u2003spacing", "Keep\u00A0internal\u2003spacing")]
    [DataRow("", "")]
    [DataRow(" \t ", "")]
    [DataRow("\r\n\u2028 \t\u0085", "")]
    [DataRow("a\0\r\n\u200B\uFEFFb", "a\0 \u200B\uFEFFb")]
    public void Convert_ReplacesLineBreaksWithSingleSpace(string input, string expected)
    {
        Assert.AreEqual(expected, SingleLineTextHelper.Convert(input));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("Already on one line")]
    [DataRow("Keep\tinternal\u00A0spacing")]
    public void Convert_UnchangedInput_ReturnsEqualString(string input)
    {
        Assert.AreEqual(input, SingleLineTextHelper.Convert(input));
    }

    [TestMethod]
    [DataRow("  First \r\n\t Second  ")]
    [DataRow("One\u2028\u202F\t\u2029\u3000Two")]
    [DataRow("  trimmed only  ")]
    public void Convert_IsIdempotent(string input)
    {
        var once = SingleLineTextHelper.Convert(input);
        Assert.AreEqual(once, SingleLineTextHelper.Convert(once));
    }

    [TestMethod]
    public void Convert_PreservesUnpairedSurrogates()
    {
        Assert.AreEqual("a\uD800 b\uDC00", SingleLineTextHelper.Convert("a\uD800\nb\uDC00"));
    }

    [TestMethod]
    public void Convert_ReplacesUnicodeLineSeparators()
    {
        const string input = "One\u0085Two\u2028Three\u2029Four\u000BFive\u000CSix";
        const string expected = "One Two Three Four Five Six";

        Assert.AreEqual(expected, SingleLineTextHelper.Convert(input));
    }

    [TestMethod]
    public void Convert_PreservesUnicodeText()
    {
        const string input = "Caffè ☕\r\nمرحبا 🌍";
        const string expected = "Caffè ☕ مرحبا 🌍";

        Assert.AreEqual(expected, SingleLineTextHelper.Convert(input));
    }

    [TestMethod]
    public void Convert_CollapsesLongRunsOfIndentedBlankLines()
    {
        var input = "One" + string.Concat(Enumerable.Repeat("\u2003\r\n\t", 32_768)) + "Two";
        Assert.AreEqual("One Two", SingleLineTextHelper.Convert(input));
    }

    [TestMethod]
    public void Convert_NullInput_Throws()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => SingleLineTextHelper.Convert(null));
    }
}
