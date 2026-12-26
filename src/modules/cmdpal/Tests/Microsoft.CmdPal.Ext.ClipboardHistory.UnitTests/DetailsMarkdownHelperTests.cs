// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;
using Microsoft.CmdPal.Ext.ClipboardHistory.Helpers;
using Microsoft.CmdPal.Ext.ClipboardHistory.Models;
using Microsoft.CmdPal.Ext.ClipboardHistory.Properties;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.ClipboardHistory.UnitTests;

[TestClass]
public class DetailsMarkdownHelperTests
{
    [TestMethod]
    public void BuildTextBody_PreservesLineBreaksAndIndentation()
    {
        var body = DetailsMarkdownHelper.BuildTextBody("first line\n    indented line\nlast line");

        Assert.AreEqual("```text\nfirst line\n    indented line\nlast line\n```", body);
    }

    [TestMethod]
    public void BuildTextBody_UsesLongerFence_WhenTextContainsFence()
    {
        var body = DetailsMarkdownHelper.BuildTextBody("before ``` after");

        Assert.AreEqual("````text\nbefore ``` after\n````", body);
    }

    [TestMethod]
    public void BuildTextBody_TruncatesBeforeChoosingTheFence()
    {
        var prefix = "before ``` after".PadRight(16_382, 'x');
        var body = DetailsMarkdownHelper.BuildTextBody(prefix + "\U0001F600`````");

        Assert.AreEqual($"````text\n{prefix}…\n````", body);
    }

    [TestMethod]
    public void CreateDetails_LongTextPreservesClipboardContentAndCharacterCount()
    {
        var text = Convert.ToBase64String(new byte[80_000]);
        var item = new ClipboardItem { Item = null!, Settings = null!, Content = text };

        var details = ClipboardListItem.CreateDetails(item);

        Assert.AreEqual($"```text\n{text[..16_383]}…\n```", details.Body);
        Assert.AreSame(text, item.Content);
        var characters = details.Metadata.Single(entry => entry.Key == Resources.metadata_text_characters_key);
        Assert.AreEqual(text.Length.ToString(CultureInfo.CurrentCulture), ((DetailsLink)characters.Data).Text);
    }
}
