// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class CmdPalRunCommandTests
{
    [TestMethod]
    [DataRow(RunCommandSource.Unspecified, ShellRunAsType.None, false, "Unspecified", "Normal", false)]
    [DataRow(RunCommandSource.RunPage, ShellRunAsType.None, true, "RunPage", "Normal", false)]
    [DataRow(RunCommandSource.Fallback, ShellRunAsType.Administrator, false, "Fallback", "Administrator", true)]
    [DataRow(RunCommandSource.History, ShellRunAsType.OtherUser, true, "History", "OtherUser", false)]
    [DataRow(RunCommandSource.PathSuggestion, ShellRunAsType.None, false, "PathSuggestion", "Normal", false)]
    public void Launch_RecordsSeparateFieldsAndPreservesCompatibility(
        RunCommandSource source,
        ShellRunAsType runAs,
        bool success,
        string expectedSource,
        string expectedRunAs,
        bool expectedAsAdmin)
    {
        var payload = new CmdPalRunCommand(source, runAs, success);

        Assert.AreEqual("CmdPal_RunCommand", payload.EventName);
        Assert.AreEqual(expectedSource, payload.Source);
        Assert.AreEqual(expectedRunAs, payload.RunAs);
        Assert.AreEqual(success, payload.Success);
        Assert.AreEqual(string.Empty, payload.Command);
        Assert.AreEqual(expectedAsAdmin, payload.AsAdmin);
    }
}
