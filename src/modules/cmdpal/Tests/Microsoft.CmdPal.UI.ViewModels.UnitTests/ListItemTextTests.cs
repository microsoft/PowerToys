// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public class ListItemTextTests
{
    [TestMethod]
    public void Labels_PreserveTextUpToTheLimit()
    {
        var text = new string('a', 512);

        var display = new ListItemText(text);
        Assert.AreSame(text, display.Label);
        Assert.AreSame(text, display.GalleryLabel);
        Assert.AreSame(text, display.ToolTip);
        Assert.AreEqual("first\r\nsecond", new ListItemText("first\r\nsecond").Label);
    }

    [TestMethod]
    public void LongSingleLineClipboardText_IsBoundedForListAndGrid()
    {
        var text = Convert.ToBase64String(new byte[80_000]);

        var display = new ListItemText(text);
        Assert.AreEqual(text[..512], display.Label);
        Assert.AreEqual(text[..512], display.GalleryLabel);
        Assert.AreEqual(text[..1023] + "…", display.ToolTip);
    }

    [TestMethod]
    public void Label_KeepsOnlyCompleteSurrogatePairs()
    {
        var prefix = new string('x', 510);
        var text = prefix + "\U0001F600";

        Assert.AreEqual(text, new ListItemText(text + "y").Label);
        Assert.AreEqual(prefix + "x", new ListItemText(prefix + "x\U0001F600").Label);
    }

    [TestMethod]
    [DataRow("\U0001F600")]
    [DataRow("e\u0301")]
    [DataRow("\r\n")]
    public void ToolTip_DoesNotSplitTextElements(string element)
    {
        var prefix = new string('x', 1022);

        Assert.AreEqual(prefix + "…", new ListItemText(prefix + element + "y").ToolTip);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t")]
    public void GalleryLabel_ReservesALineForBlankText(string? text)
    {
        var display = new ListItemText(text);
        Assert.AreEqual(" ", display.GalleryLabel);
        Assert.AreEqual(text ?? string.Empty, display.Label);
    }
}
