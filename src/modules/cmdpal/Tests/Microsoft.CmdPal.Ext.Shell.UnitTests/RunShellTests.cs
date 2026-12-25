// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunShellTests : CommandPaletteUnitTestBase
{
    private const string TestCommand = "echo \"two words\"; echo {args} & echo ěšč\\";
    private static readonly RunShellCatalog Inbox = new(RunShellCatalog.Inbox, [default]);
    private static readonly string ExampleExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [TestMethod]
    [DataRow("Microsoft.IntelligentTerminal_8wekyb3d8bbwe", "wtai.exe", "IntelligentTerminal")]
    [DataRow("Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", "wt.exe", "TerminalPreview")]
    [DataRow("Example.Host_123", "wezterm.exe", "package:Example.Host_123")]
    public void SystemDefault_RequiresBothWindowsRegistrationsAndAnInstalledLauncher(string family, string file, string expected)
    {
        var console = new TerminalRegistration("Host_1", family, "Host") { ClassId = Guid.NewGuid() };
        var terminal = console with { ClassId = Guid.NewGuid() };
        var pair = TerminalRegistration.Pair([console], [terminal]);
        var alias = Path.Combine(@"C:\local\Microsoft\WindowsApps", family, file);
        var local = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == alias);
        var registered = RunShellCatalog.FromRegistrations(pair, @"C:\local", path => path == alias);
        var catalog = local.Merge(registered.RegisteredChoices());

        var selected = catalog.FindSystemHost(console.ClassId, terminal.ClassId);
        Assert.AreEqual(expected, selected.Id);
        Assert.AreEqual(alias, selected.Executable);
        Assert.AreEqual(TerminalHost.System, catalog.FindSystemHost(Guid.NewGuid(), terminal.ClassId).Kind);
        Assert.AreEqual(TerminalHost.System, catalog.FindSystemHost(console.ClassId, Guid.NewGuid()).Kind);
        Assert.AreEqual(TerminalHost.System, catalog.FindSystemHost(Guid.Empty, Guid.Empty).Kind);
        Assert.AreEqual(TerminalHost.System, local.FindSystemHost(console.ClassId, terminal.ClassId).Kind);

        var missing = RunShellCatalog.FromRegistrations(pair, @"C:\local", _ => false);
        Assert.AreEqual(TerminalHost.System, missing.FindSystemHost(console.ClassId, terminal.ClassId).Kind);
    }

    [TestMethod]
    public void SystemDefault_ResolvesAtLaunchAndLeavesDirectAndRunAsActionsAlone()
    {
        var current = new RunTerminal(TerminalHost.IntelligentTerminal, "wtai.exe");
        var lookups = 0;
        var settings = new RunSettings(RunShell.WindowsPowerShell, true, false, ResolveSystemHost: () =>
        {
            lookups++;
            return current;
        });
        var launches = new List<ProcessStartInfo>();
        var item = new RunCommandLineItem(TestCommand, new ParseCommandlineResult { FilePath = "tool.exe" }, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.History)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = launches.Add,
        };

        Assert.AreEqual(0, lookups);
        Invoke(item.Command);
        Assert.AreEqual("wtai.exe", launches.Single().FileName);
        StringAssert.Contains(launches.Single().Arguments, "-EncodedCommand");
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Invoke(actions.First().Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);
        Assert.AreEqual(1, lookups);
        Assert.AreEqual("tool.exe", launches[1].FileName);
        Assert.AreEqual(RunShell.WindowsPowerShell.Executable, launches[2].FileName);
        Assert.AreEqual("RunAs", launches[2].Verb);
        Assert.AreEqual(RunShell.WindowsPowerShell.Executable, launches[3].FileName);
        Assert.AreEqual("RunAsUser", launches[3].Verb);

        current = new RunTerminal(TerminalHost.TerminalPreview, "preview.exe");
        Invoke(actions.Single(action => action.Title == Resources.run_with).Command);
        Assert.AreEqual("preview.exe", launches.Last().FileName);
        current = default;
        Invoke(item.Command);
        Assert.AreEqual(RunShell.WindowsPowerShell.Executable, launches.Last().FileName);
        Assert.AreEqual(3, lookups);

        item.UpdateSettings(settings with { Host = new RunTerminal(TerminalHost.ConsoleHost, "conhost.exe") });
        Invoke(item.Command);
        Assert.AreEqual("conhost.exe", launches.Last().FileName);
        Assert.AreEqual(3, lookups);
    }

    [TestMethod]
    public void Discovery_UsesInstalledToolsAndNeverProbesRelativeOrUncDirectories()
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Programs\Git\bin\bash.exe",
            @"C:\local\Microsoft\WindowsApps\wt.exe",
            @"D:\tools\pwsh.exe",
            @"D:\tools\nu.exe",
            @"D:\tools\alacritty.exe",
            @"D:\tools\wezterm-gui.exe",
            Path.Combine(Environment.SystemDirectory, "wsl.exe"),
            Path.Combine(Environment.SystemDirectory, "conhost.exe"),
        };

        var catalog = RunShellCatalog.Detect(
            @"relative;\\server\tools;""D:\tools"";D:\TOOLS",
            @"C:\Programs",
            @"C:\local",
            null,
            true,
            path =>
            {
                Assert.IsTrue(Path.IsPathFullyQualified(path));
                Assert.IsFalse(path.StartsWith(@"\\", StringComparison.Ordinal));
                return installed.Contains(path);
            });

        CollectionAssert.AreEqual(
            new[] { ExecutionShell.Cmd, ExecutionShell.Powershell, ExecutionShell.PowerShellSeven, ExecutionShell.GitBash, ExecutionShell.Wsl, ExecutionShell.Nushell },
            catalog.Shells.Select(s => s.Kind).ToArray());
        CollectionAssert.AreEqual(
            new[] { TerminalHost.System, TerminalHost.ConsoleHost, TerminalHost.TerminalAlias, TerminalHost.WezTerm, TerminalHost.Alacritty },
            catalog.Hosts.Select(h => h.Kind).ToArray());
    }

    [TestMethod]
    public void Discovery_DoesNotListTheSharedAliasAgainWhenOnlyPreviewIsInstalled()
    {
        const string shared = @"C:\local\Microsoft\WindowsApps\wt.exe";
        const string preview = @"C:\local\Microsoft\WindowsApps\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\wt.exe";
        var catalog = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path is shared or preview);
        var choices = catalog.VisibleHosts(null).ToArray();
        Assert.HasCount(2, choices);
        Assert.AreEqual(TerminalHost.System, choices[0].Kind);
        Assert.AreEqual(new RunTerminal(TerminalHost.TerminalPreview, preview), choices[1]);
    }

    [TestMethod]
    [DataRow("Terminal", @"Microsoft.WindowsTerminal_8wekyb3d8bbwe\wt.exe")]
    [DataRow("TerminalPreview", @"Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\wt.exe")]
    [DataRow("TerminalCanary", @"Microsoft.WindowsTerminalCanary_8wekyb3d8bbwe\wt.exe")]
    [DataRow("IntelligentTerminal", @"Microsoft.IntelligentTerminal_8wekyb3d8bbwe\wtai.exe")]
    public void PackagedTerminal_RoundTripsAndLaunchesTheSelectedApp(string id, string alias)
    {
        const string windowsApps = @"C:\local\Microsoft\WindowsApps";
        var catalog = RunShellCatalog.Detect(
            string.Empty,
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => Path.GetFileName(path) is "wt.exe" or "wtai.exe");
        Assert.HasCount(5, catalog.VisibleHosts(null).ToArray());
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm($$"""{"shell.TerminalHost":"{{id}}"}""", string.Empty);

        var host = new SettingsManager(path, catalog).GetRunSettings().Host;
        Assert.AreEqual(id, host.Id);
        var command = RunShellLauncher.CreateStartInfo(RunShell.CommandPrompt, host, "echo a;b", false);
        var script = RunShellLauncher.CreateStartInfo(RunShell.WindowsPowerShell, host, TestCommand, true);
        Assert.IsNotNull(command);
        Assert.IsNotNull(script);
        Assert.AreEqual(Path.Combine(windowsApps, alias), command.FileName);
        Assert.AreEqual(command.FileName, script.FileName);
        Assert.AreEqual(ShellArgumentBuilder.BuildArguments(ExampleExe) + @" /s /c ""echo a\;b""", command.Arguments);
        CollectionAssert.AreEqual(
            new[] { RunShell.WindowsPowerShell.Executable, "-NoExit", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(TestCommand)) },
            CommandLineParser.ParseArguments(script.Arguments));
    }

    [TestMethod]
    public void Discovery_DoesNotMistakeWslStubsForInstalledShells()
    {
        var catalog = RunShellCatalog.Detect(
            Environment.SystemDirectory,
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path == Path.Combine(Environment.SystemDirectory, "bash.exe") || path == Path.Combine(Environment.SystemDirectory, "wsl.exe"));

        CollectionAssert.AreEqual(Inbox.Shells.ToArray(), catalog.Shells.ToArray());
        Assert.AreEqual(TerminalHost.System, catalog.Hosts.Single().Kind);
    }

    [TestMethod]
    [DataRow(ExecutionShell.GitBash, false, "-c")]
    [DataRow(ExecutionShell.GitBash, true, "-c")]
    [DataRow(ExecutionShell.Wsl, false, "-c")]
    [DataRow(ExecutionShell.Wsl, true, "-c")]
    [DataRow(ExecutionShell.Nushell, false, "-c")]
    [DataRow(ExecutionShell.Nushell, true, "-e")]
    public void AdditionalShell_PreservesTheScriptAsOneArgument(ExecutionShell kind, bool keepOpen, string flag)
    {
        var shell = new RunShell(kind, @"C:\Programs\My shell.exe");
        var launch = RunShellLauncher.CreateStartInfo(shell, default, TestCommand, keepOpen);
        Assert.IsNotNull(launch);
        var args = CommandLineParser.ParseArguments(launch.Arguments);

        Assert.AreEqual(shell.Executable, launch.FileName);
        Assert.AreEqual(flag, args[^2]);
        Assert.AreEqual(kind == ExecutionShell.Wsl ? 4 : 2, args.Length);
        if (keepOpen && kind != ExecutionShell.Nushell)
        {
            StringAssert.StartsWith(args[^1], TestCommand + "\nexec ");
        }
        else
        {
            Assert.AreEqual(TestCommand, args[^1]);
        }
    }

    [TestMethod]
    public void ConsoleHost_UsesOnlyTheSystemCopy()
    {
        var catalog = RunShellCatalog.Detect(
            @"C:\tools",
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path == @"C:\tools\conhost.exe");

        Assert.AreEqual(TerminalHost.System, catalog.Hosts.Single().Kind);
    }

    [TestMethod]
    public void ConsoleHost_RoundTripsIndependentlyOfTheDefaultAndShell()
    {
        var consolePath = Path.Combine(Environment.SystemDirectory, "conhost.exe");
        var catalog = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == consolePath);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, catalog);
        Assert.AreEqual(TerminalHost.System, manager.GetRunSettings().Host.Kind);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var choice = card.RootElement.GetProperty("body")[2].GetProperty("choices")[1];
        Assert.AreEqual(Resources.host_console, choice.GetProperty("title").GetString());
        Assert.AreEqual("ConsoleHost", choice.GetProperty("value").GetString());
        form.SubmitForm("""{"shell.TerminalHost":"ConsoleHost"}""", string.Empty);

        var settings = new SettingsManager(path, catalog).GetRunSettings();
        Assert.IsNull(settings.Primary);
        Assert.AreEqual(TerminalHost.ConsoleHost, settings.Host.Kind);
        var shell = new RunShell(ExecutionShell.PowerShellSeven, @"C:\My Tools\pwsh.exe");
        var launch = RunShellLauncher.CreateStartInfo(shell, settings.Host, TestCommand, true);
        Assert.IsNotNull(launch);
        Assert.AreEqual(consolePath, launch.FileName);
        CollectionAssert.AreEqual(new[] { "--", shell.Executable, "-NoExit", "-Command", TestCommand }, CommandLineParser.ParseArguments(launch.Arguments));
    }

    [TestMethod]
    [DataRow(false, "/c")]
    [DataRow(true, "/k")]
    public void ConsoleHost_PreservesQuotedCmdPaths(bool keepOpen, string option)
    {
        const string command = "echo \"C:\\My Files\\test.txt\"";
        var host = new RunTerminal(TerminalHost.ConsoleHost, Path.Combine(Environment.SystemDirectory, "conhost.exe"));
        var launch = RunShellLauncher.CreateStartInfo(RunShell.CommandPrompt, host, command, keepOpen);
        Assert.IsNotNull(launch);
        Assert.AreEqual($"-- {ShellArgumentBuilder.BuildArguments(ExampleExe)} {option} {command}", launch.Arguments);
    }

    [TestMethod]
    public void Hosts_KeepTheShellExecutableAndArgumentsSeparate()
    {
        var shell = new RunShell(ExecutionShell.Nushell, @"C:\My Tools\nu.exe");
        var wez = RunShellLauncher.CreateStartInfo(shell, new RunTerminal(TerminalHost.WezTerm, "wezterm-gui.exe"), TestCommand, false);
        var alacritty = RunShellLauncher.CreateStartInfo(shell, new RunTerminal(TerminalHost.Alacritty, "alacritty.exe"), TestCommand, false);
        var terminal = RunShellLauncher.CreateStartInfo(shell, new RunTerminal(TerminalHost.Terminal, "wt.exe"), TestCommand, false);
        Assert.IsNotNull(wez);
        Assert.IsNotNull(alacritty);
        Assert.IsNotNull(terminal);
        CollectionAssert.AreEqual(new[] { "start", "--always-new-process", "--", shell.Executable, "-c", TestCommand }, CommandLineParser.ParseArguments(wez.Arguments));
        CollectionAssert.AreEqual(new[] { "-e", shell.Executable, "-c", TestCommand }, CommandLineParser.ParseArguments(alacritty.Arguments));
        CollectionAssert.AreEqual(new[] { shell.Executable, "-c", TestCommand.Replace(";", @"\;", StringComparison.Ordinal) }, CommandLineParser.ParseArguments(terminal.Arguments));
    }

    [TestMethod]
    public void CustomLists_RoundTripAndRunWithUsesTheSelectedHost()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Inbox);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var body = card.RootElement.GetProperty("body");
        Assert.AreEqual("shell.TerminalHost", body[2].GetProperty("id").GetString());
        var shells = body.EnumerateArray().Single(field => field.TryGetProperty("id", out var id) && id.GetString() == "shell.CustomShells");
        var hosts = body.EnumerateArray().Single(field => field.TryGetProperty("id", out var id) && id.GetString() == "shell.CustomTerminalHosts");
        Assert.AreEqual("Input.CommandPalette.KeyValueList", shells.GetProperty("type").GetString());
        Assert.AreEqual("Input.CommandPalette.KeyValueList", hosts.GetProperty("type").GetString());
        Assert.IsTrue(shells.GetProperty("preventDuplicateKeys").GetBoolean());
        var shellTemplate = "\"" + ExampleExe + "\" --profile \"dev mode\" -c {command}";
        var hostTemplate = "\"" + ExampleExe + "\" -e {shell} {args}";
        var shellPattern = shells.GetProperty("valueValidationPattern").GetString()!;
        var hostPattern = hosts.GetProperty("valueValidationPattern").GetString()!;
        Assert.IsTrue(Regex.IsMatch(shellTemplate, shellPattern));
        Assert.IsTrue(Regex.IsMatch(hostTemplate, hostPattern));
        Assert.IsFalse(Regex.IsMatch(shellTemplate + " {command}", shellPattern));
        Assert.IsFalse(Regex.IsMatch(hostTemplate + " {shell} {args}", hostPattern));
        Assert.IsFalse(Regex.IsMatch(@"C:\bad.exe {COMMAND}", shellPattern));

        // KeyValueList submits its array as a JSON string and persists it as an array.
        var payload = new Dictionary<string, string>
        {
            ["shell.CustomShells"] = JsonSerializer.Serialize(new[] { new { key = "Dev", value = shellTemplate }, new { key = "QA", value = shellTemplate } }),
            ["shell.CustomTerminalHosts"] = JsonSerializer.Serialize(new[] { new { key = "Tabs", value = hostTemplate }, new { key = "Split", value = hostTemplate } }),
        };
        form.SubmitForm(JsonSerializer.Serialize(payload), string.Empty);
        var updated = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var next = JsonDocument.Parse(updated.TemplateJson);
        var saved = next.RootElement.GetProperty("body");
        Assert.AreEqual(4, saved[1].GetProperty("choices").GetArrayLength());
        Assert.AreEqual(3, saved[2].GetProperty("choices").GetArrayLength());
        updated.SubmitForm("""{"shell.DefaultAction":"shell","shell.ShellCommandExecution":"custom:QA","shell.TerminalHost":"custom:Tabs"}""", string.Empty);

        var settings = new SettingsManager(path, Inbox).GetRunSettings();
        Assert.AreEqual("QA", settings.Primary?.Name);
        Assert.AreEqual("Tabs", settings.Host.Name);
        var launches = new List<ProcessStartInfo>();
        var item = new RunCommandLineItem(TestCommand, new ParseCommandlineResult { FilePath = "tool.exe" }, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.History)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = launches.Add,
        };

        RunExecutableTrustTests.Accept(Invoke(item.Command));
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        RunExecutableTrustTests.Accept(Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command));
        RunExecutableTrustTests.Accept(Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command));
        var submenu = actions.Single(action => action.Title == Resources.run_with);
        var choices = submenu.MoreCommands.OfType<CommandContextItem>().Select(action => action.Command).Prepend(submenu.Command).ToArray();
        Assert.HasCount(4, choices);
        RunExecutableTrustTests.Accept(Invoke(choices.Single(command => command?.Name == "Dev")));
        RunExecutableTrustTests.Accept(Invoke(choices.Single(command => command?.Name == RunShell.CommandPrompt.Name)));

        CollectionAssert.AreEqual(new[] { string.Empty, "RunAs", "RunAsUser", string.Empty, string.Empty }, launches.Select(info => info.Verb).ToArray());
        foreach (var launch in launches.Take(4))
        {
            Assert.AreEqual(ExampleExe, launch.FileName);
            CollectionAssert.AreEqual(new[] { "-e", ExampleExe, "--profile", "dev mode", "-c", TestCommand }, CommandLineParser.ParseArguments(launch.Arguments));
        }

        CollectionAssert.AreEqual(new[] { "-e", ExampleExe, "/s", "/c", TestCommand }, CommandLineParser.ParseArguments(launches[4].Arguments));
        Assert.AreEqual("QA", settings.Primary?.Name);
    }

    [TestMethod]
    [DataRow("shell.ShellCommandExecution", "custom:removed")]
    [DataRow("shell.ShellCommandExecution", "6")]
    [DataRow("shell.TerminalHost", "custom:removed")]
    [DataRow("shell.TerminalHost", "ConsoleHost")]
    [DataRow("shell.TerminalHost", "TerminalPreview")]
    [DataRow("shell.TerminalHost", "IntelligentTerminal")]
    [DataRow("shell.TerminalHost", "WezTerm")]
    public void UnavailableSelection_NeverSubstitutesAnotherProgram(string key, string value)
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, $$"""{"shell.DefaultAction":"shell","{{key}}":"{{value}}"}""");
        var manager = new SettingsManager(path, Inbox);
        var settings = manager.GetRunSettings();
        CollectionAssert.AreEqual(Inbox.Shells.ToArray(), settings.Choices.ToArray());
        var history = new Mock<IRunHistoryService>();
        var item = new RunCommandLineItem(TestCommand, null, settings, history.Object, null, RunCommandSource.History)
        {
            Launch = _ => Assert.Fail("Unexpected process launch"),
        };

        Assert.AreEqual(CommandResultKind.ShowToast, Invoke(item.Command).Kind);
        history.Verify(service => service.ParseCommandline(TestCommand, string.Empty), Times.Once);
        history.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void RemoveSelectedShell_KeepsSelectionVisibleOnlyInSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Inbox);
        manager.Settings.Update("""
            {
              "shell.ShellCommandExecution":"custom:Dev",
              "shell.CustomShells":[{"key":"Dev","value":"C:\\Tools\\MyShell.exe -c {command}"}]
            }
            """);
        manager.SaveSettings();
        Assert.HasCount(3, manager.GetRunSettings().Choices);

        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm("""{"shell.CustomShells":"[]"}""", string.Empty);
        var reloaded = new SettingsManager(path, Inbox);
        var settings = reloaded.GetRunSettings();
        CollectionAssert.AreEqual(Inbox.Shells.ToArray(), settings.Choices.ToArray());
        Assert.AreEqual("custom:Dev", settings.Shell.Id);
        Assert.IsEmpty(settings.Shell.Executable);

        var updated = Assert.IsInstanceOfType<SettingsForm>(reloaded.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(updated.TemplateJson);
        var choice = card.RootElement.GetProperty("body")[1].GetProperty("choices")[2];
        Assert.AreEqual("custom:Dev", choice.GetProperty("value").GetString());
        StringAssert.Contains(choice.GetProperty("title").GetString(), "Dev");
    }

    [TestMethod]
    public void SavedTerminalSetting_TakesPrecedenceOverLegacyCombinedChoice()
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, """{"shell.ShellCommandExecution":"3","shell.TerminalHost":"System"}""");
        var settings = new SettingsManager(path, Inbox).GetRunSettings();
        Assert.AreEqual(ExecutionShell.Powershell, settings.Shell.Kind);
        Assert.AreEqual(TerminalHost.System, settings.Host.Kind);
    }

    [TestMethod]
    public void Templates_RequireExecutableAndStandalonePlaceholders()
    {
        Assert.IsNull(RunShellCatalog.ParseShell("Bad", @"relative.exe -c {command}"));
        Assert.IsNull(RunShellCatalog.ParseShell("Bad", @"C:\bad.cmd -c {command}"));
        Assert.IsNull(RunShellCatalog.ParseShell("Bad", @"C:\bad.exe -c {command} {command}"));
        Assert.IsNull(RunShellCatalog.ParseShell("Bad", @"C:\bad.exe -c missing"));
        Assert.IsNull(RunShellCatalog.ParseHost("Bad", @"C:\host.exe {args} {shell}"));
        Assert.IsNull(RunShellCatalog.ParseHost("Bad", @"C:\host.exe {shell}"));
        Assert.IsNull(RunShellCatalog.ParseShell("Bad", @"C:\bad.exe {command} -c"));
        Assert.IsNull(RunShellCatalog.ParseHost("Bad", @"C:\host.exe {shell} -c {args}"));
        Assert.IsNull(RunShellCatalog.ParseHost("Bad", @"C:\host.exe {args} {shell} {args}"));
    }

    private static ICommandResult Invoke(ICommand? command)
    {
        return Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(null);
    }
}
