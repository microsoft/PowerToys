// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class RegistryEnvironmentTests
{
    [TestMethod]
    [DataRow("machine", RegistryValueKind.String)]
    [DataRow("machine;", RegistryValueKind.ExpandString)]
    public void ReadLayerExpandsAndAppendsPathInShellOrder(string machinePath, RegistryValueKind pathKind)
    {
        var location = $@"Software\Microsoft\PowerToys\Tests\CmdPalEnvironment-{Guid.NewGuid():N}";
        try
        {
            using var machine = Registry.CurrentUser.CreateSubKey(location + @"\Machine");
            using var user = Registry.CurrentUser.CreateSubKey(location + @"\User");
            using var session = Registry.CurrentUser.CreateSubKey(location + @"\Session");
            machine.SetValue("Path", machinePath);
            machine.SetValue("Tool", @"%ProgramFiles%\Tools", RegistryValueKind.ExpandString);
            machine.SetValue("LibPath", "libraries");
            user.SetValue("PATH", @"%root%\bin;%TOOL%;%missing%;%unclosed", pathKind);
            user.SetValue("LIBPATH", "%ROOT%");
            user.SetValue("Root", @"D:\User");
            user.SetValue("Other", "first\0ignored");
            user.SetValue("Number", 123);
            session.SetValue("Root", "session");
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ProgramFiles"] = @"C:\Apps",
            };

            var snapshot = new EnvironmentSnapshot(variables);
            RegistryEnvironment.ReadLayer(snapshot, machine);
            RegistryEnvironment.ReadLayer(snapshot, user);
            RegistryEnvironment.ReadLayer(snapshot, session);

            Assert.AreEqual(@"machine;D:\User\bin;C:\Apps\Tools;%missing%;%unclosed", variables["Path"]);
            Assert.AreEqual(@"libraries;D:\User", variables["LibPath"]);
            Assert.AreEqual("session", variables["ROOT"]);
            Assert.AreEqual("first", variables["Other"]);
            Assert.IsFalse(variables.ContainsKey("Number"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(location, throwOnMissingSubKey: false);
        }
    }
}
