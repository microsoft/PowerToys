// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Text;
using System.Xml.Linq;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunExecutableTrustTests : CommandPaletteUnitTestBase
{
    private static readonly string[] ExpectedVerbs = [string.Empty, string.Empty, "RunAs", "RunAs", "RunAsUser", "RunAsUser"];
    private static readonly RunShell Shell = new(ExecutionShell.Nushell, @"C:\Tools\nu.exe");
    private static readonly RunTerminal Host = new(TerminalHost.WezTerm, @"C:\Tools\wezterm.exe");

    internal static RunExecutableTrust InstalledTools()
    {
        // Argument and menu tests use a synthetic installation, including package aliases.
        return new RunExecutableTrust((path, family) => string.IsNullOrEmpty(path) ? null :
            new RunExecutableResolver.Lease(new(path, path, family, true, "installed")));
    }

    internal static ICommandResult Accept(ICommandResult result)
    {
        Assert.AreEqual(CommandResultKind.Confirm, result.Kind);
        var prompt = Assert.IsInstanceOfType<IConfirmationArgs>(result.Args);
        Assert.IsTrue(prompt.IsPrimaryCommandCritical);
        return Invoke(prompt.PrimaryCommand);
    }

    [TestMethod]
    public void InboxShells_UseAbsolutePathsAndValidateTheActualFiles()
    {
        Assert.AreEqual(Path.Combine(Environment.SystemDirectory, "cmd.exe"), RunShell.CommandPrompt.Executable);
        Assert.AreEqual(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), RunShell.WindowsPowerShell.Executable);
        using var file = RunExecutableResolver.Open(RunShell.CommandPrompt.Executable, null);
        Assert.IsNotNull(file);
        Assert.IsTrue(string.Equals(RunShell.CommandPrompt.Executable, file.Identity.LaunchPath, StringComparison.OrdinalIgnoreCase));
        Assert.IsNull(RunExecutableResolver.Open("cmd.exe", null));
        Assert.IsNull(RunExecutableResolver.Open(RunShell.CommandPrompt.Executable, "Example.Host_123"));
    }

    [TestMethod]
    public void ProtectedRoots_RespectDirectoryBoundaries()
    {
        const string root = @"C:\Program Files";
        Assert.AreEqual(root, RunProtectedPath.FindRoot(@"C:\PROGRAM FILES\Tools\tool.exe", root));
        Assert.IsNull(RunProtectedPath.FindRoot(@"C:\Program Files extra\tool.exe", root));
        Assert.IsNull(RunProtectedPath.FindRoot(@"C:\Users\user\tool.exe", root));
    }

    [TestMethod]
    [DataRow("O:SYD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;BU)", true)]
    [DataRow("O:BAD:(A;;FA;;;SY)(A;OICIIO;FA;;;CO)", true)]
    [DataRow("O:SYD:(A;;FW;;;BU)", false)]
    [DataRow("O:SYD:(A;;0x40;;;WD)", false)]
    [DataRow("O:SYD:(A;;WD;;;AU)", false)]
    [DataRow("O:BUD:(A;;FR;;;BU)", false)]
    [DataRow("O:SY", false)]
    public void ProtectedPaths_RequirePrivilegedOwnershipAndWriteAccess(string sddl, bool expected)
    {
        Assert.AreEqual(expected, RunProtectedPath.IsProtected(new RawSecurityDescriptor(sddl)));
    }

    [TestMethod]
    public void PackageAlias_MatchesTheApplicationAliasAndTargetTogether()
    {
        var fields = Encoding.Unicode.GetBytes("Vendor.Term_123\0Vendor.Term_123!App\0C:\\Packages\\Term\\bin\\term.exe\0" + "0\0");
        var data = new byte[12 + fields.Length];
        BitConverter.GetBytes(0x8000001Bu).CopyTo(data, 0);
        BitConverter.GetBytes((ushort)(data.Length - 8)).CopyTo(data, 4);
        data[8] = 3;
        fields.CopyTo(data, 12);
        var alias = RunPackageAlias.Parse(data);
        Assert.IsNotNull(alias);
        Assert.AreEqual("Vendor.Term_123", alias.Family);
        Assert.AreEqual(@"C:\Packages\Term\bin\term.exe", alias.Target);
        var manifest = XDocument.Parse("""
            <Package><Applications><Application Id="App">
              <Extensions><Extension Category="windows.appExecutionAlias" Executable="bin\term.exe">
                <AppExecutionAlias><ExecutionAlias Alias="term.exe" /></AppExecutionAlias>
              </Extension></Extensions>
            </Application></Applications></Package>
            """);
        Assert.IsTrue(alias.MatchesManifest(manifest, "term.exe", @"bin\term.exe"));
        Assert.IsFalse(alias.MatchesManifest(manifest, "other.exe", @"bin\term.exe"));
        Assert.IsFalse(alias.MatchesManifest(manifest, "term.exe", @"other\term.exe"));
        Assert.IsFalse((alias with { Application = "Other" }).MatchesManifest(manifest, "term.exe", @"bin\term.exe"));
        Assert.ThrowsExactly<InvalidDataException>(() => RunPackageAlias.Parse(data.AsSpan(0, 15)));
        data[8] = 99;
        Assert.ThrowsExactly<InvalidDataException>(() => RunPackageAlias.Parse(data));
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void Approval_CoversBothTargetsAndOnlyTheChosenAction(bool shellProtected, bool hostProtected)
    {
        var trust = new RunExecutableTrust((path, _) =>
            new RunExecutableResolver.Lease(new(path, path, null, path == Shell.Executable ? shellProtected : hostProtected, "1")));
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(trust, launches);
        var first = Invoke(item.Command);
        var prompt = Assert.IsInstanceOfType<IConfirmationArgs>(first.Args);
        StringAssert.Contains(prompt.Description, Shell.Executable);
        StringAssert.Contains(prompt.Description, Host.Executable!);
        Assert.IsEmpty(launches);
        Assert.AreEqual(CommandResultKind.Dismiss, Accept(first).Kind);
        Assert.AreEqual(CommandResultKind.KeepOpen, Invoke(prompt.PrimaryCommand).Kind);
        Assert.HasCount(1, launches);

        var next = CreateItem(trust, launches, query: "second");
        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(next.Command).Kind);
        Assert.HasCount(2, launches);
        StringAssert.Contains(launches[1].Arguments, "second");

        var actions = next.MoreCommands.OfType<CommandContextItem>().ToArray();
        var admin = actions.Single(a => a.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command;
        var other = actions.Single(a => a.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command;
        Assert.AreEqual(CommandResultKind.Dismiss, Accept(Invoke(admin)).Kind);
        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(admin).Kind);
        Assert.AreEqual(CommandResultKind.Dismiss, Accept(Invoke(other)).Kind);
        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(other).Kind);
        CollectionAssert.AreEqual(ExpectedVerbs, launches.Select(info => info.Verb).ToArray());
        var freshSession = new RunExecutableTrust((path, _) => new RunExecutableResolver.Lease(new(path, path, null, false, "1")));
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(CreateItem(freshSession, launches).Command).Kind);
    }

    [TestMethod]
    public void Approval_DecliningDoesNotLaunchRecordOrApprove()
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var settings = new RunSettings(Shell, true, false, Host);
        var item = new RunCommandLineItem("echo test", null, settings, history.Object, telemetry.Object, RunCommandSource.Fallback)
        {
            Trust = new RunExecutableTrust((path, _) => new RunExecutableResolver.Lease(new(path, path, null, false, "1"))),
            Launch = _ => Assert.Fail("Unexpected process launch"),
        };

        // Dismissing a confirmation never invokes its primary command.
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(item.Command).Kind);
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(item.Command).Kind);
        history.Verify(service => service.ParseCommandline("echo test", string.Empty), Times.Exactly(2));
        history.VerifyNoOtherCalls();
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void Approval_DirectLaunchNeverInspectsShellOrHost()
    {
        var launches = new List<ProcessStartInfo>();
        var trust = new RunExecutableTrust((_, _) => throw new InvalidOperationException("Unexpected file lookup"));
        var item = new RunCommandLineItem("tool", new ParseCommandlineResult { FilePath = "tool.exe" }, new RunSettings(Shell, false, false, Host), Mock.Of<IRunHistoryService>(), null, RunCommandSource.History)
        {
            Trust = trust,
            Launch = launches.Add,
        };

        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(item.Command).Kind);
        Assert.AreEqual("tool.exe", launches.Single().FileName);
    }

    [TestMethod]
    public void Approval_RechecksOnAcceptAndRejectsChangedFilesAndSettings()
    {
        var shellVersion = "1";
        var hostVersion = "1";
        var launches = new List<ProcessStartInfo>();
        var trust = new RunExecutableTrust((path, _) =>
            new RunExecutableResolver.Lease(new(path, path, null, false, path == Shell.Executable ? shellVersion : hostVersion)));
        var item = CreateItem(trust, launches);
        var first = Invoke(item.Command);
        hostVersion = "2";
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(first).Kind);
        var second = Invoke(item.Command);
        shellVersion = "2";
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(second).Kind);
        var third = Invoke(item.Command);
        item.UpdateSettings(new RunSettings(RunShell.WindowsPowerShell, true, false));
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(third).Kind);
        Assert.IsEmpty(launches);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Approval_SurvivesEquivalentCatalogRefresh(bool runWith)
    {
        var path = RunShell.CommandPrompt.Executable;
        var shell = new RunShell(ExecutionShell.Custom, path, "Console", ["/c"]);
        var host = new RunTerminal(TerminalHost.Custom, path, "Window", ["/k"]);
        var settings = new RunSettings(runWith ? RunShell.WindowsPowerShell : shell, true, false, host, [shell]);
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(InstalledTools(), launches, settings);
        var menu = Assert.IsInstanceOfType<CommandContextItem>(item.MoreCommands[1]);
        var prompt = Invoke(runWith ? menu.Command : item.Command);

        var refreshed = shell with { Arguments = ["/c"] };
        item.UpdateSettings(settings with
        {
            SelectedShell = runWith ? RunShell.WindowsPowerShell : refreshed,
            AvailableShells = [RunShell.CommandPrompt, refreshed],
            Host = host with { Arguments = ["/k"] },
        });

        Assert.AreEqual(CommandResultKind.Dismiss, Accept(prompt).Kind);
        Assert.AreEqual(path, launches.Single().FileName);
        StringAssert.Contains(launches.Single().Arguments, "/c");
        StringAssert.Contains(launches.Single().Arguments, "/k");
    }

    [TestMethod]
    public void Approval_RejectsEditedOrRemovedRunWithChoice()
    {
        var shell = new RunShell(ExecutionShell.Custom, RunShell.CommandPrompt.Executable, "Console", ["/c"]);
        var settings = new RunSettings(RunShell.WindowsPowerShell, false, false, AvailableShells: [shell]);
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(InstalledTools(), launches, settings);
        var menu = Assert.IsInstanceOfType<CommandContextItem>(item.MoreCommands[1]);
        var first = Invoke(menu.Command);
        item.UpdateSettings(settings with { AvailableShells = [shell with { Arguments = ["/k"] }] });
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(first).Kind);

        var second = Invoke(Assert.IsInstanceOfType<CommandContextItem>(item.MoreCommands[1]).Command);
        item.UpdateSettings(settings with { AvailableShells = RunShellCatalog.Inbox });
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(second).Kind);
        Assert.IsEmpty(launches);
    }

    [TestMethod]
    public void Approval_ShowsTheLaunchAliasAndRejectsADifferentApplicationInTheSamePackage()
    {
        const string target = @"C:\Packages\Term\term.exe";
        const string alias = @"C:\WindowsApps\term.exe";
        var appId = "Vendor.Term_123!App";
        var trust = new RunExecutableTrust((path, _) => new RunExecutableResolver.Lease(new(path, target, appId, false, "1")));
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(trust, launches, new RunSettings(Shell with { Executable = alias }, true, false));
        var first = Invoke(item.Command);
        var prompt = Assert.IsInstanceOfType<IConfirmationArgs>(first.Args);
        StringAssert.Contains(prompt.Description, alias);
        StringAssert.Contains(prompt.Description, target);
        StringAssert.Contains(prompt.Description, appId);

        appId = "Vendor.Term_123!Other";
        Assert.AreEqual(CommandResultKind.ShowToast, Accept(first).Kind);
        Assert.IsEmpty(launches);
    }

    [TestMethod]
    public void Approval_CustomTemplatesRequireConsentEvenForProtectedFiles()
    {
        var path = RunShell.CommandPrompt.Executable;
        var shell = new RunShell(ExecutionShell.Custom, path, "Console", ["/c"]);
        var host = new RunTerminal(TerminalHost.Custom, path, "Window", ["/k"]);
        var settings = new RunSettings(shell, true, false, host);
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(InstalledTools(), launches, settings);
        var first = Invoke(item.Command);
        var prompt = Assert.IsInstanceOfType<IConfirmationArgs>(first.Args);
        StringAssert.Contains(prompt.Description, "/c");
        StringAssert.Contains(prompt.Description, "/k");
        Assert.AreEqual(CommandResultKind.Dismiss, Accept(first).Kind);
        item.UpdateSettings(settings with { Host = host with { Arguments = ["/q"] } });
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(item.Command).Kind);
        item.UpdateSettings(settings with { SelectedShell = shell with { Arguments = ["/q"] } });
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(item.Command).Kind);
        Assert.HasCount(1, launches);
    }

    [TestMethod]
    public void Approval_DetectsAReplacementAtTheSamePathAndNeverSubstitutesAMissingShell()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".exe");
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var settings = new RunSettings(new RunShell(ExecutionShell.Nushell, path), true, false);
        var launches = new List<ProcessStartInfo>();
        var item = CreateItem(new RunExecutableTrust(RunExecutableResolver.Open), launches, settings);
        File.WriteAllText(path, "first");
        var lastWrite = File.GetLastWriteTimeUtc(path);
        Assert.AreEqual(CommandResultKind.Dismiss, Accept(Invoke(item.Command)).Kind);
        File.WriteAllText(path, "other");
        File.SetLastWriteTimeUtc(path, lastWrite);
        Assert.AreEqual(CommandResultKind.Confirm, Invoke(item.Command).Kind);
        File.Delete(path);
        Assert.AreEqual(CommandResultKind.ShowToast, Invoke(item.Command).Kind);
        Assert.HasCount(1, launches);
    }

    private static RunCommandLineItem CreateItem(RunExecutableTrust trust, List<ProcessStartInfo> launches, RunSettings? settings = null, string query = "first")
    {
        return new RunCommandLineItem(query, null, settings ?? new RunSettings(Shell, true, false, Host), Mock.Of<IRunHistoryService>(), null, RunCommandSource.History)
        {
            Trust = trust,
            Launch = launches.Add,
        };
    }

    private static ICommandResult Invoke(ICommand? command)
    {
        return Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(null);
    }
}
