// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class RunEventTests
{
    [TestMethod]
    public void RunEvents_KeepLegacyInputFieldsEmpty()
    {
        var query = new CmdPalRunQuery(2, 10);
        var uri = new CmdPalOpenUri(isWeb: true, success: false);
        var resolution = new CmdPalRunBuildListPathResolution(true, true, false, 10, 0);
        var directory = new CmdPalRunBuildItemsForDirectory(4);
        var filtered = new CmdPalRunCreatePathItemsFiltered(2);

        Assert.AreEqual(string.Empty, query.Query);
        Assert.AreEqual(string.Empty, uri.Uri);
        Assert.AreEqual(string.Empty, resolution.NewSearch);
        Assert.AreEqual(string.Empty, resolution.CorrectedSearchText);
        Assert.AreEqual(string.Empty, resolution.Expanded);
        Assert.AreEqual(string.Empty, directory.Dir);
        Assert.AreEqual(string.Empty, filtered.Dir);
        Assert.AreEqual(string.Empty, filtered.FuzzyString);
    }

    [TestMethod]
    [DataRow(false, false, "null")]
    [DataRow(false, true, "null")]
    [DataRow(true, false, "RunExeItem")]
    [DataRow(true, true, "ListItem")]
    public void HistoryItem_UsesFixedResultCategories(bool hasItem, bool isUri, string expectedType)
    {
        var item = new CmdPalRunLoadHistoryItem(hasItem, false, 10, 5, isUri, 0);

        Assert.AreEqual(expectedType, item.Type);
        Assert.AreEqual(isUri, item.IsUri);
        Assert.AreEqual(string.Empty, item.Target);
        Assert.AreEqual(string.Empty, item.Args);
    }

    [TestMethod]
    public void UnknownEvent_RecordsOnlyName()
    {
        var payload = new CmdPalGenericLogEvent("NewEvent");

        Assert.AreEqual("CmdPal_GenericLogEvent", payload.EventName);
        Assert.AreEqual("NewEvent", payload.Name);
        Assert.AreEqual(string.Empty, payload.Message);
    }
}
