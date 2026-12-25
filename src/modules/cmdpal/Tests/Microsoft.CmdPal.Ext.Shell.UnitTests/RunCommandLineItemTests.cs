// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
using Windows.Graphics.Imaging;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunCommandLineItemTests : CommandPaletteUnitTestBase
{
    private const string ShellQuery = "my-alias \"two words\"; Write-Output 'ěšč'";

    private static readonly RunShell PowerShellSeven = new(ExecutionShell.PowerShellSeven, "pwsh.exe");
    private static readonly RunTerminal Terminal = new(TerminalHost.Terminal, "wt.exe");
    private static readonly RunShellCatalog Catalog = new([.. RunShellCatalog.Inbox, PowerShellSeven], [default, Terminal]);

    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static readonly string[] TerminalCmdArguments = [RunShell.CommandPrompt.Executable, "/s", "/c", "echo \"a b\\;c\" && dir"];

    private static readonly ParseCommandlineResult Parsed = new()
    {
        FilePath = @"C:\Tools\resolved.exe",
        Arguments = "parsed arguments",
    };

    [TestMethod]
    [DataRow(ExecutionShell.Cmd, false, false, "/s /c \"Get-Date\"")]
    [DataRow(ExecutionShell.Cmd, false, true, "/s /k \"Get-Date\"")]
    [DataRow(ExecutionShell.Powershell, false, false, "-Command Get-Date")]
    [DataRow(ExecutionShell.Powershell, false, true, "-NoExit -Command Get-Date")]
    [DataRow(ExecutionShell.PowerShellSeven, false, false, "-Command Get-Date")]
    [DataRow(ExecutionShell.PowerShellSeven, false, true, "-NoExit -Command Get-Date")]
    [DataRow(ExecutionShell.Cmd, true, false, "/s /c Get-Date")]
    [DataRow(ExecutionShell.Cmd, true, true, "/s /k Get-Date")]
    [DataRow(ExecutionShell.Powershell, true, false, "-EncodedCommand RwBlAHQALQBEAGEAdABlAA==")]
    [DataRow(ExecutionShell.Powershell, true, true, "-NoExit -EncodedCommand RwBlAHQALQBEAGEAdABlAA==")]
    [DataRow(ExecutionShell.PowerShellSeven, true, false, "-EncodedCommand RwBlAHQALQBEAGEAdABlAA==")]
    [DataRow(ExecutionShell.PowerShellSeven, true, true, "-NoExit -EncodedCommand RwBlAHQALQBEAGEAdABlAA==")]
    public void ShellAction_UsesSelectedHostAndKeepOpen(ExecutionShell shell, bool useTerminal, bool keepOpen, string arguments)
    {
        var settings = new RunSettings(Catalog.Shells.Single(s => s.Kind == shell), true, keepOpen, useTerminal ? Terminal : default);
        var item = new RunCommandLineItem("Get-Date", Parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info =>
            {
                var executable = settings.Shell.Executable;
                var prefix = useTerminal ? ShellArgumentBuilder.BuildArguments(executable) + " " : string.Empty;
                Assert.AreEqual(useTerminal ? Terminal.Executable : executable, info.FileName);
                Assert.AreEqual(prefix + arguments, info.Arguments);
                Assert.IsTrue(info.UseShellExecute);
                Assert.AreEqual(string.Empty, info.Verb);
                Assert.AreEqual(UserProfile, info.WorkingDirectory);
            },
        };

        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(item.Command).Kind);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Default_SwapsPrimaryAndAlternateAndBothIdentities(bool useShell)
    {
        var history = new Mock<IRunHistoryService>();
        var launches = new List<(string File, string Arguments, string Verb)>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, new RunSettings(PowerShellSeven, useShell, true), history.Object, null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add((info.FileName, info.Arguments, info.Verb)),
        };

        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Invoke(item.Command);
        Invoke(actions[0].Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);

        Assert.HasCount(4, launches);
        var primary = launches[0];
        var direct = launches[useShell ? 1 : 0];
        var shell = launches[useShell ? 0 : 1];
        Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, string.Empty), direct);
        Assert.AreEqual("pwsh.exe", shell.File);
        CollectionAssert.AreEqual(new[] { "-NoExit", "-Command", ShellQuery }, CommandLineParser.ParseArguments(shell.Arguments));
        Assert.AreEqual(string.Empty, shell.Verb);
        Assert.AreEqual((primary.File, primary.Arguments, "RunAs"), launches[2]);
        Assert.AreEqual((primary.File, primary.Arguments, "RunAsUser"), launches[3]);
        history.Verify(service => service.AddRunHistoryItem(ShellQuery), Times.Exactly(4));
    }

    [TestMethod]
    public void TerminalPowerShell_PreservesScriptAndDoesNotRecordFailedLaunch()
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var settings = new RunSettings(PowerShellSeven, false, true, Terminal);
        var item = new RunCommandLineItem(ShellQuery, Parsed, settings, history.Object, telemetry.Object, RunCommandSource.History)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info =>
            {
                Assert.AreEqual("wt.exe", info.FileName);
                var args = CommandLineParser.ParseArguments(info.Arguments);
                Assert.AreEqual(ShellQuery, Encoding.Unicode.GetString(Convert.FromBase64String(args[^1])));
                throw new Win32Exception(2);
            },
        };

        var result = Invoke(((CommandContextItem)item.MoreCommands[0]).Command);

        Assert.AreEqual(CommandResultKind.ShowToast, result.Kind);
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.History, ShellRunAsType.None, false), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void TerminalCmd_PreservesQuotesAndEscapesCommandSeparators()
    {
        const string query = "echo \"a b;c\" && dir";
        var item = new RunCommandLineItem(query, Parsed, new RunSettings(RunShell.CommandPrompt, true, false, Terminal), Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => CollectionAssert.AreEqual(TerminalCmdArguments, CommandLineParser.ParseArguments(info.Arguments)),
        };

        Assert.AreEqual(CommandResultKind.Dismiss, Invoke(item.Command).Kind);
    }

    [TestMethod]
    [DataRow(RunCommandSource.History)]
    [DataRow(RunCommandSource.Fallback)]
    public void DirectLaunch_UsesUserProfileExceptForDifferentUser(RunCommandSource source)
    {
        const string query = "cmd /K ping";
        var parsed = RunHistory.ParseCommandline(query, string.Empty);
        var launches = new List<(string Verb, string Directory)>();
        var item = new RunCommandLineItem(query, parsed, default, Mock.Of<IRunHistoryService>(), null, source)
        {
            Launch = info => launches.Add((info.Verb, info.WorkingDirectory)),
        };

        Invoke(item.Command);
        var actions = item.MoreCommands.OfType<CommandContextItem>();
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);

        Assert.HasCount(3, launches);
        Assert.AreEqual((string.Empty, UserProfile), launches[0]);
        Assert.AreEqual(("RunAs", UserProfile), launches[1]);
        Assert.AreEqual(("RunAsUser", string.Empty), launches[2]);
    }

    [TestMethod]
    public void TypedDirectAction_UsesRunDialogExceptForDifferentUser()
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, default, history.Object, telemetry.Object, RunCommandSource.RunPage)
        {
            Launch = info =>
            {
                Assert.IsTrue(info.UseShellExecute);
                Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, "RunAsUser"), (info.FileName, info.Arguments, info.Verb));
                Assert.AreEqual(string.Empty, info.WorkingDirectory);
            },
        };

        Invoke(item.Command);
        var actions = item.MoreCommands.OfType<CommandContextItem>();
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);

        history.Verify(service => service.RunCommand(ShellQuery, UserProfile, false, 0), Times.Once);
        history.Verify(service => service.RunCommand(ShellQuery, UserProfile, true, 0), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.None, true), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.Administrator, true), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.OtherUser, true), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void ShellActions_UseAppIconsWithoutChangingMenuAndRunAsIcons()
    {
        var pwsh = new RunShell(ExecutionShell.PowerShellSeven, @"C:\Program Files\PowerShell\7\pwsh.exe");
        var gitBash = new RunShell(ExecutionShell.GitBash, @"C:\Tools\Git\bin\bash.exe");
        var custom = new RunShell(ExecutionShell.Custom, @"D:\Tools\My Shell.exe", "Custom", ["-c"]);
        var settings = new RunSettings(pwsh, false, false, Terminal, [.. RunShellCatalog.Inbox, pwsh, gitBash, custom]);
        var item = new RunCommandLineItem(ShellQuery, Parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.History);
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Assert.AreSame(Icons.RunV2Icon, item.Command?.Icon);
        AssertAppIcon(actions[0].Command, pwsh.Executable);

        var submenu = actions.Single(action => action.Title == Resources.run_with);
        Assert.AreSame(Icons.ShellIcon, submenu.Icon);

        // The parent command is the first shell inside the submenu.
        AssertAppIcon(submenu.Command, Path.Combine(Environment.SystemDirectory, "cmd.exe"));
        var children = submenu.MoreCommands.OfType<CommandContextItem>().ToArray();
        AssertAppIcon(children[0].Command, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        AssertAppIcon(children[1].Command, pwsh.Executable);
        AssertAppIcon(children[2].Command, @"C:\Tools\Git\git-bash.exe", gitBash.Executable);
        AssertAppIcon(children[3].Command, custom.Executable);

        item.UpdateSettings(settings with { UseShellByDefault = true });
        AssertAppIcon(item.Command, pwsh.Executable);
        actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Assert.AreSame(Icons.RunV2Icon, actions[0].Command?.Icon);
        Assert.AreSame(Icons.AdminIcon, actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command?.Icon);
        Assert.AreSame(Icons.UserIcon, actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command?.Icon);

        static void AssertAppIcon(ICommand? command, params string[] paths)
        {
            Assert.IsTrue(AppIconProtocol.TryParse(command?.Icon?.Light?.Icon, out var candidates, out var jumbo));
            Assert.IsFalse(jumbo);
            CollectionAssert.AreEqual(paths, candidates);
        }
    }

    [TestMethod]
    public void ShellActions_KeepGenericIconUntilSelectedShellIsAvailable()
    {
        var settings = new RunSettings(new RunShell(ExecutionShell.Nushell, string.Empty), true, false);
        var item = new RunCommandLineItem(ShellQuery, Parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback);
        Assert.AreSame(Icons.ShellIcon, item.Command?.Icon);

        var shell = new RunShell(ExecutionShell.Nushell, @"C:\Tools\nu.exe");
        item.UpdateSettings(settings with { SelectedShell = shell });
        Assert.AreEqual(AppIconProtocol.Create(shell.Executable), item.Command?.Icon?.Light?.Icon);
    }

    [TestMethod]
    public void RunWith_OptionalRunAsActionsStayNextToEachShellAndUseItsArguments()
    {
        var custom = new RunShell(ExecutionShell.Custom, Path.Combine(Environment.SystemDirectory, "cmd.exe"), "Dev", ["/k"]);
        var settings = new RunSettings(PowerShellSeven, false, false, Terminal, [.. Catalog.Shells, custom], ShowAdminInRunWith: true, ShowDifferentUserInRunWith: true);
        var launches = new List<(string File, string Arguments, string Verb)>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.History)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add((info.FileName, info.Arguments, info.Verb)),
        };

        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        var menu = actions.Single(action => action.Title == Resources.run_with);
        var children = menu.MoreCommands.OfType<CommandContextItem>().ToArray();
        Assert.IsTrue(children.All(child => child.MoreCommands.Length == 0 && child.RequestedShortcut == default));
        var commands = children.Select(child => child.Command).Prepend(menu.Command).ToArray();
        Assert.HasCount(settings.Choices.Count * 3, commands);
        var adminFormat = CompositeFormat.Parse(Resources.shell_choice_as_admin);
        var userFormat = CompositeFormat.Parse(Resources.shell_choice_as_user);

        for (var i = 0; i < settings.Choices.Count; i++)
        {
            var shell = settings.Choices[i];
            var normal = commands[i * 3];
            var admin = commands[(i * 3) + 1];
            var otherUser = commands[(i * 3) + 2];
            Assert.AreEqual(shell.Name, normal?.Name);
            Assert.AreEqual(string.Format(System.Globalization.CultureInfo.CurrentCulture, adminFormat, shell.Name), admin?.Name);
            Assert.AreEqual(string.Format(System.Globalization.CultureInfo.CurrentCulture, userFormat, shell.Name), otherUser?.Name);
            if (shell == PowerShellSeven)
            {
                // This stub has no absolute icon path.
                Assert.AreSame(Icons.AdminIcon, admin?.Icon);
                Assert.AreSame(Icons.UserIcon, otherUser?.Icon);
            }
            else
            {
                Assert.AreSame(ShellIconWithBadge.For(shell, ShellRunAsType.Administrator), admin?.Icon);
                Assert.AreSame(ShellIconWithBadge.For(shell, ShellRunAsType.OtherUser), otherUser?.Icon);
                Assert.IsNotNull(admin?.Icon?.Light?.Data);
                Assert.IsNotNull(otherUser?.Icon?.Light?.Data);
            }

            launches.Clear();
            foreach (var command in new[] { normal, admin, otherUser })
            {
                var result = Invoke(command);
                if (shell == custom)
                {
                    result = RunExecutableTrustTests.Accept(result);
                }

                Assert.AreEqual(CommandResultKind.Dismiss, result.Kind);
            }

            var expected = RunShellLauncher.CreateStartInfo(shell, Terminal, ShellQuery, false);
            Assert.IsNotNull(expected);
            Assert.HasCount(3, launches);
            Assert.AreEqual((expected.FileName, expected.Arguments, string.Empty), launches[0]);
            Assert.AreEqual((expected.FileName, expected.Arguments, "RunAs"), launches[1]);
            Assert.AreEqual((expected.FileName, expected.Arguments, "RunAsUser"), launches[2]);
        }

        // Parent shortcuts still use the configured default, independent of the one-off choices.
        launches.Clear();
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);
        Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, "RunAs"), launches[0]);
        Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, "RunAsUser"), launches[1]);
    }

    [TestMethod]
    public async Task RunWith_BadgesReuseTheShellImageAndCanBeReadMoreThanOnce()
    {
        var shell = RunShell.CommandPrompt;
        var admin = ShellIconWithBadge.For(shell, ShellRunAsType.Administrator);
        var user = ShellIconWithBadge.For(shell, ShellRunAsType.OtherUser);
        Assert.AreSame(admin, ShellIconWithBadge.For(shell, ShellRunAsType.Administrator));
        Assert.AreSame(user, ShellIconWithBadge.For(shell, ShellRunAsType.OtherUser));

        var shield = await ReadPixelsAsync(admin);
        var person = await ReadPixelsAsync(user);
        CollectionAssert.AreEqual(shield, await ReadPixelsAsync(admin));

        var custom = new RunShell(ExecutionShell.Custom, Environment.SystemDirectory + "/cmd.exe", "Custom", ["/k"]);
        CollectionAssert.AreEqual(shield, await ReadPixelsAsync(ShellIconWithBadge.For(custom, ShellRunAsType.Administrator)));

        // At 4x scale the 12 px badges start four menu pixels below the top of the icon.
        const int rowBytes = 64 * 4;
        const int top = 16 * rowBytes;
        Assert.IsTrue(shield.AsSpan(0, top).ContainsAnyExcept((byte)0));
        Assert.IsTrue(shield.AsSpan(0, top).SequenceEqual(person.AsSpan(0, top)));
        Assert.IsFalse(shield.AsSpan(top, 4 * rowBytes).SequenceEqual(person.AsSpan(top, 4 * rowBytes)));

        static async Task<byte[]> ReadPixelsAsync(IconInfo icon)
        {
            Assert.IsNotNull(icon.Light.Data);
            using var stream = await icon.Light.Data.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            Assert.AreEqual(64u, decoder.PixelWidth);
            Assert.AreEqual(64u, decoder.PixelHeight);
            return (await decoder.GetPixelDataAsync()).DetachPixelData();
        }
    }

    [TestMethod]
    public async Task RunWith_MissingShellRetriesWithNewBadgeStreamsAfterCooldown()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".exe");
        var custom = new RunShell(ExecutionShell.Custom, path, "Custom", ["/k"]);
        var clock = new Mock<TimeProvider> { CallBase = true };
        var timestamp = 0L;
        clock.Setup(provider => provider.GetTimestamp()).Returns(() => timestamp);
        var admin = ShellIconWithBadge.For(custom, ShellRunAsType.Administrator, clock.Object);
        var user = ShellIconWithBadge.For(custom, ShellRunAsType.OtherUser, clock.Object);
        Assert.IsNotNull(admin.Light.Data);
        using var fallback = await admin.Light.Data.OpenReadAsync();
        Assert.IsGreaterThan(0UL, fallback.Size);

        Assert.AreSame(admin, ShellIconWithBadge.For(custom, ShellRunAsType.Administrator, clock.Object));
        timestamp += 5 * clock.Object.TimestampFrequency;
        var retry = ShellIconWithBadge.For(custom, ShellRunAsType.Administrator, clock.Object);
        Assert.IsNotNull(retry.Light.Data);
        Assert.AreNotSame(admin.Light.Data, retry.Light.Data);
        Assert.AreNotSame(user.Light.Data, ShellIconWithBadge.For(custom, ShellRunAsType.OtherUser, clock.Object).Light.Data);
    }

    [TestMethod]
    public void SettingsForm_RunAsChoicesAreIndependentAndUpdateExistingItems()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var body = card.RootElement.GetProperty("body");
        AssertToggle(4, "shell.ShowAdminInRunWith");
        AssertToggle(5, "shell.ShowDifferentUserInRunWith");

        var launches = new List<string>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, manager.GetRunSettings(), Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add(info.Verb),
        };

        AssertChoices(string.Empty);
        SaveAndReload("""{"shell.ShowAdminInRunWith":"true"}""");
        AssertChoices(string.Empty, "RunAs");
        SaveAndReload("""{"shell.ShowDifferentUserInRunWith":"true"}""");
        AssertChoices(string.Empty, "RunAs", "RunAsUser");
        SaveAndReload("""{"shell.ShowAdminInRunWith":"false"}""");
        AssertChoices(string.Empty, "RunAsUser");
        SaveAndReload("""{"shell.ShowDifferentUserInRunWith":"false"}""");
        AssertChoices(string.Empty);

        void AssertToggle(int index, string id)
        {
            var toggle = body[index].GetProperty("columns")[0].GetProperty("items")[0];
            Assert.AreEqual("Input.Toggle", toggle.GetProperty("type").GetString());
            Assert.AreEqual(id, toggle.GetProperty("id").GetString());
            Assert.AreEqual("false", toggle.GetProperty("value").GetString());
        }

        void SaveAndReload(string json)
        {
            form.SubmitForm(json, string.Empty);
            manager = new SettingsManager(path, Catalog);
            form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
            item.UpdateSettings(manager.GetRunSettings());
        }

        void AssertChoices(params string[] verbs)
        {
            launches.Clear();
            var menu = item.MoreCommands.OfType<CommandContextItem>().Single(action => action.Title == Resources.run_with);
            Invoke(menu.Command);
            foreach (var child in menu.MoreCommands.OfType<CommandContextItem>())
            {
                Invoke(child.Command);
            }

            CollectionAssert.AreEqual(Catalog.Shells.SelectMany(_ => verbs).ToArray(), launches);
        }
    }

    [TestMethod]
    public void SettingsForm_CombinedRunAsSettingOnlySuppliesMissingChoices()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, """{"shell.ShowRunAsInRunWith":"true"}""");
        var settings = new SettingsManager(path, Catalog).GetRunSettings();
        Assert.IsTrue(settings.ShowAdminInRunWith);
        Assert.IsTrue(settings.ShowDifferentUserInRunWith);

        File.WriteAllText(path, """{"shell.ShowRunAsInRunWith":"true","shell.ShowAdminInRunWith":"false"}""");
        var manager = new SettingsManager(path, Catalog);
        manager.SaveSettings();
        using var saved = JsonDocument.Parse(File.ReadAllText(path));
        Assert.IsFalse(saved.RootElement.TryGetProperty("shell.ShowRunAsInRunWith", out _));
        settings = new SettingsManager(path, Catalog).GetRunSettings();
        Assert.IsFalse(settings.ShowAdminInRunWith);
        Assert.IsTrue(settings.ShowDifferentUserInRunWith);
    }

    [TestMethod]
    public void RunWith_SubmenuKeepsBothRunAsActionsOnTheParent()
    {
        var settings = new RunSettings(RunShell.CommandPrompt, true, true, AvailableShells: Catalog.Shells);
        var launches = new List<(string File, string Arguments, string Verb)>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add((info.FileName, info.Arguments, info.Verb)),
        };

        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        var submenu = actions.Single(action => action.Title == Resources.run_with);
        Assert.AreNotSame(actions[0], submenu);
        var children = submenu.MoreCommands.OfType<CommandContextItem>().ToArray();
        Assert.HasCount(Catalog.Shells.Count - 1, children);
        Assert.IsTrue(children.All(child => child.MoreCommands.Length == 0));

        // The host prepends the parent command to the explicit children.
        var choices = children.Select(child => child.Command).Prepend(submenu.Command).ToArray();
        CollectionAssert.AreEqual(Catalog.Shells.Select(choice => choice.Name).ToArray(), choices.Select(command => command?.Name).ToArray());
        Invoke(choices.Single(command => command?.Name == PowerShellSeven.Name));
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);
        Invoke(item.Command);
        Invoke(actions[0].Command);

        Assert.HasCount(5, launches);
        var arguments = launches[0].Arguments;
        CollectionAssert.AreEqual(new[] { "-NoExit", "-Command", ShellQuery }, CommandLineParser.ParseArguments(arguments));
        Assert.AreEqual(("pwsh.exe", arguments, string.Empty), launches[0]);
        Assert.AreEqual((RunShell.CommandPrompt.Executable, $"/s /k \"{ShellQuery}\"", "RunAs"), launches[1]);
        Assert.AreEqual((RunShell.CommandPrompt.Executable, $"/s /k \"{ShellQuery}\"", "RunAsUser"), launches[2]);
        Assert.AreEqual((RunShell.CommandPrompt.Executable, $"/s /k \"{ShellQuery}\"", string.Empty), launches[3]);
        Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, string.Empty), launches[4]);
    }

    [TestMethod]
    [DataRow(@"C:\Tools", false)]
    [DataRow("https://example.org/", true)]
    public void ShellDefault_OpensStandaloneTargetsDirectlyAndKeepsExplicitShellActions(string target, bool isUri)
    {
        var history = new Mock<IRunHistoryService>();
        var parsed = new ParseCommandlineResult { FilePath = target, Arguments = string.Empty, IsUri = isUri };
        var settings = new RunSettings(RunShell.CommandPrompt, true, false);
        var shells = new List<string>();
        var item = new RunCommandLineItem(target, parsed, settings, history.Object, null, RunCommandSource.RunPage, isDirectory: !isUri)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => shells.Add(info.FileName),
        };

        Assert.AreEqual(Resources.run_directly, item.Command?.Name);
        Invoke(item.Command);
        history.Verify(service => service.RunCommand(target, UserProfile, false, 0), Times.Once);
        Assert.IsEmpty(shells);

        item.UpdateSettings(new RunSettings(PowerShellSeven, true, false));
        Assert.AreEqual(Resources.run_directly, item.Command?.Name);
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Invoke(actions[0].Command);
        Assert.AreEqual("pwsh.exe", shells.Single());
        var submenu = actions.Single(action => action.Title == Resources.run_with);
        Invoke(submenu.Command);
        Assert.AreEqual(RunShell.CommandPrompt.Executable, shells[1]);
    }

    [TestMethod]
    public void ShellDefault_TimedOutHistoryOpensRecoveredFolderDirectly()
    {
        var folder = Environment.SystemDirectory;
        var history = RunPageTests.CreateMockHistoryService([folder]);
        var release = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline(folder, string.Empty))
            .Returns(() => release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        using var page = new RunListPage(history.Object, null);
        page.UpdateSettings(new RunSettings(RunShell.CommandPrompt, true, false));

        RunCommandLineItem item;
        try
        {
            item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());
            history.Verify(service => service.ParseCommandline(folder, string.Empty), Times.Once);
        }
        finally
        {
            release.SetResult(new ParseCommandlineResult { FilePath = folder, Arguments = string.Empty });
        }

        var launches = new List<string>();
        item.Launch = info => launches.Add(info.FileName);
        Invoke(item.Command);

        Assert.AreEqual(folder, launches.Single());
        history.Verify(service => service.ParseCommandline(folder, string.Empty), Times.Exactly(2));
    }

    [TestMethod]
    public void ShellDefault_RetriesOnlyTheUnfinishedDirectoryCheck()
    {
        var history = new Mock<IRunHistoryService>();
        var folder = Environment.SystemDirectory;
        var parsed = new ParseCommandlineResult { FilePath = folder };
        var settings = new RunSettings(RunShell.CommandPrompt, true, false);
        var launches = new List<string>();
        var item = new RunCommandLineItem(folder, parsed, settings, history.Object, null, RunCommandSource.Fallback, isDirectory: null)
        {
            Launch = info => launches.Add(info.FileName),
        };

        Invoke(item.Command);

        Assert.AreEqual(folder, launches.Single());
        history.Verify(service => service.ParseCommandline(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public void ShellDefault_PendingUriOpensDirectlyButExplicitShellSkipsResolution()
    {
        const string uri = "https://example.org/";
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(uri, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = uri, IsUri = true });
        var launches = new List<string>();
        var item = new RunCommandLineItem(uri, null, new RunSettings(RunShell.CommandPrompt, false, false), history.Object, null, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add(info.FileName),
        };

        Invoke(item.MoreCommands.OfType<CommandContextItem>().First().Command);
        Assert.AreEqual("cmd.exe", Path.GetFileName(launches.Single()));
        history.Verify(service => service.ParseCommandline(uri, string.Empty), Times.Never);

        item.UpdateSettings(new RunSettings(RunShell.CommandPrompt, true, false));
        Invoke(item.Command);
        Assert.HasCount(2, launches);
        Assert.AreEqual(uri, launches[1]);
        history.Verify(service => service.ParseCommandline(uri, string.Empty), Times.Once);
    }

    [TestMethod]
    public void ShellDefault_RecoveredCommandWithArgumentsStillUsesOriginalShellText()
    {
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = Environment.SystemDirectory, Arguments = "extra" });
        var launches = new List<(string File, string Arguments)>();
        var settings = new RunSettings(RunShell.CommandPrompt, true, false);
        var item = new RunCommandLineItem(ShellQuery, null, settings, history.Object, null, RunCommandSource.RunPage)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info => launches.Add((Path.GetFileName(info.FileName), info.Arguments)),
        };

        Invoke(item.Command);

        Assert.AreEqual(("cmd.exe", $"/s /c \"{ShellQuery}\""), launches.Single());
        history.Verify(service => service.ParseCommandline(ShellQuery, string.Empty), Times.Once);
        history.Verify(service => service.RunCommand(It.IsAny<string>(), It.IsAny<string>(), false, 0), Times.Never);
    }

    [TestMethod]
    public void ShellDefault_DirectoryFollowedByArgumentsStillUsesTheShell()
    {
        var parsed = new ParseCommandlineResult { FilePath = @"C:\Tools", Arguments = "extra" };
        var settings = new RunSettings(RunShell.CommandPrompt, true, false);
        var item = new RunCommandLineItem(@"C:\Tools extra", parsed, settings, Mock.Of<IRunHistoryService>(), null, RunCommandSource.Fallback, isDirectory: true);

        Assert.AreEqual(Resources.run_command_in_command_prompt, item.Command?.Name);
    }

    [TestMethod]
    public void ShellMode_KeepsRunAsActionsWhenTheParsedTargetIsADirectory()
    {
        var history = RunPageTests.CreateMockHistoryService(["."]);
        history.Setup(service => service.ParseCommandline(".", string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = Environment.SystemDirectory, Arguments = string.Empty });
        using var page = new RunListPage(history.Object, null);
        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());
        Assert.IsFalse(item.MoreCommands.OfType<CommandContextItem>().Any(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator));

        item.UpdateSettings(new RunSettings(PowerShellSeven, true, false));

        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Assert.HasCount(1, actions.Where(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator));
        Assert.HasCount(1, actions.Where(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser));
    }

    [TestMethod]
    [DataRow(@"~\Documents")]
    [DataRow(@"\Windows")]
    public void History_ParsesTheExpandedTargetAndKeepsTheOriginalCommand(string query)
    {
        var expected = query.StartsWith('~')
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents")
            : Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows");
        var history = RunPageTests.CreateMockHistoryService([query]);
        history.Setup(service => service.ParseCommandline(expected, string.Empty)).Returns(new ParseCommandlineResult { FilePath = expected });
        using var page = new RunListPage(history.Object, null);

        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());

        Assert.AreEqual(query, item.TextToSuggest);
        Assert.AreEqual(expected, item.FullPath);
        history.Verify(service => service.ParseCommandline(expected, string.Empty), Times.Once);
    }

    [TestMethod]
    public async Task TypedCommand_ExpandsVariablesForDirectLaunchOnly()
    {
        const string query = @"%SystemRoot%\System32\cmd.exe /c echo %SystemRoot%";
        var expanded = Environment.ExpandEnvironmentVariables(query);
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(expanded, string.Empty)).Returns(Parsed);
        using var page = new RunListPage(history.Object, null);

        await UpdatePageAndWaitForItems(page, () => { page.SearchText = query; });
        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems()[0]);

        Assert.AreEqual(Parsed.FilePath, item.FullPath);
        Assert.AreEqual(query, item.TextToSuggest);
        history.Verify(service => service.ParseCommandline(expanded, string.Empty), Times.Once);
    }

    [TestMethod]
    public void History_SettingsChangedWhileParsingApplyToLoadedItems()
    {
        var history = RunPageTests.CreateMockHistoryService([ShellQuery]);
        using var page = new RunListPage(history.Object, null);
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty)).Returns(() =>
        {
            page.UpdateSettings(new RunSettings(PowerShellSeven, true, false));
            return Parsed;
        });

        var item = page.GetItems().Single();

        Assert.AreEqual(Resources.run_command_in_powershell_seven, item.Command.Name);
        Assert.AreEqual(Resources.run_directly, ((CommandContextItem)item.MoreCommands[0]).Command?.Name);
    }

    [TestMethod]
    public async Task ShellDefault_OpensTypedFolderAndUriDirectlyAndClearsSuggestions()
    {
        var folder = Directory.CreateTempSubdirectory();
        using var cleanup = new ScopeExit(() => folder.Delete(recursive: true));
        folder.CreateSubdirectory("example");
        using var page = new RunListPage(RunPageTests.CreateMockHistoryService().Object, null);
        page.UpdateSettings(new RunSettings(RunShell.CommandPrompt, true, false));
        page.SearchText = folder.FullName + Path.DirectorySeparatorChar;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        var folderItems = page.GetItems();
        Assert.HasCount(2, folderItems);
        Assert.AreEqual(Resources.run_directly, folderItems[0].Command.Name);

        page.SearchText = "ms-settings:";
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        var uri = page.GetItems().Single();
        Assert.AreEqual("ms-settings:", uri.TextToSuggest);
        Assert.AreEqual(Resources.run_directly, uri.Command.Name);
    }

    [TestMethod]
    public async Task SlowDirectoryCheck_PreservesParsedExecutableAndArguments()
    {
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty)).Returns(Parsed);
        using var release = new ManualResetEventSlim();

        try
        {
            var result = await RunDialogHelpers.ResolveCommandLineAsync(
                ShellQuery,
                history.Object,
                directoryExists: _ => release.Wait(TimeSpan.FromSeconds(5)));

            Assert.IsTrue(result.TimedOut);
            Assert.AreEqual(Parsed.FilePath, result.Parsed?.FilePath);
            Assert.AreEqual(Parsed.Arguments, result.Parsed?.Arguments);
            Assert.IsNull(result.IsDirectory);
        }
        finally
        {
            release.Set();
        }
    }

    [TestMethod]
    [DataRow(1223, CommandResultKind.Dismiss)]
    [DataRow(2, CommandResultKind.ShowToast)]
    public void FailedLaunch_OnlyShowsAnErrorForFailuresOtherThanCancellation(int error, CommandResultKind expected)
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, new RunSettings(RunShell.CommandPrompt, true, false), history.Object, telemetry.Object, RunCommandSource.Fallback)
        {
            Trust = RunExecutableTrustTests.InstalledTools(),
            Launch = info =>
            {
                Assert.AreEqual("RunAs", info.Verb);
                throw new Win32Exception(error);
            },
        };

        var admin = item.MoreCommands.OfType<CommandContextItem>().Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator);
        var result = Assert.IsInstanceOfType<IInvokableCommand>(admin.Command).Invoke(item);

        Assert.AreEqual(expected, result.Kind);
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.Fallback, ShellRunAsType.Administrator, false), Times.Once);
    }

    [TestMethod]
    public void Fallback_ClearingQueryRemovesPreviousActions()
    {
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty)).Returns(Parsed);
        using var fallback = new FallbackExecuteItem(history.Object, Mock.Of<ITelemetryService>(), history.Object.AddRunHistoryItem);
        fallback.UpdateQuery(ShellQuery);
        Assert.IsNotEmpty(fallback.MoreCommands);

        fallback.UpdateQuery(string.Empty);
        fallback.UpdateSettings(new RunSettings(PowerShellSeven, true, false));

        Assert.IsNull(fallback.Command);
        Assert.IsEmpty(fallback.MoreCommands);
        Assert.IsEmpty(fallback.Subtitle);
    }

    [TestMethod]
    public async Task SettingsChange_UpdatesRunPageHistoryAndFallback()
    {
        var history = RunPageTests.CreateMockHistoryService(["my-alias"]);
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty)).Returns(Parsed);
        using var page = new RunListPage(history.Object, null);
        using var fallback = new FallbackExecuteItem(history.Object, Mock.Of<ITelemetryService>(), page.AddToHistory);
        fallback.UpdateQuery(ShellQuery);

        var saved = page.GetItems().Single();
        Assert.AreEqual("my-alias", saved.Title);
        Assert.AreEqual(Parsed.FilePath, saved.Subtitle);
        Assert.AreEqual(Resources.run_directly, saved.Command.Name);
        Assert.AreEqual(Resources.run_directly, fallback.Command?.Name);

        var settings = new RunSettings(PowerShellSeven, true, true, Terminal);
        page.UpdateSettings(settings);
        fallback.UpdateSettings(settings);

        Assert.AreEqual(Resources.run_command_in_powershell_seven, saved.Command.Name);
        Assert.AreEqual(Parsed.FilePath, saved.Subtitle);
        Assert.AreEqual(Resources.run_command_in_powershell_seven, fallback.Command?.Name);
        await UpdatePageAndWaitForItems(page, () => { page.SearchText = ShellQuery; });
        var typed = page.GetItems()[0];
        Assert.AreEqual(Resources.run_command_in_powershell_seven, typed.Command.Name);
        Assert.AreEqual(Resources.run_directly, ((CommandContextItem)typed.MoreCommands[0]).Command?.Name);
        page.UpdateSettings(default);
        Assert.AreEqual(Resources.run_directly, typed.Command.Name);
        Assert.AreEqual(Resources.run_command_in_command_prompt, ((CommandContextItem)typed.MoreCommands[0]).Command?.Name);
    }

    [TestMethod]
    public void SettingsForm_DefaultActionComesFirstAndStartsDirectly()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var body = card.RootElement.GetProperty("body");
        var action = body[0];
        var choices = action.GetProperty("choices");

        Assert.AreEqual("Input.ChoiceSet", action.GetProperty("type").GetString());
        Assert.AreEqual("shell.DefaultAction", action.GetProperty("id").GetString());
        Assert.AreEqual(Resources.default_action_description, action.GetProperty("label").GetString());
        Assert.AreEqual("default", action.GetProperty("value").GetString());
        Assert.AreEqual(3, choices.GetArrayLength());
        Assert.AreEqual(Resources.default_action_default, choices[0].GetProperty("title").GetString());
        Assert.AreEqual("default", choices[0].GetProperty("value").GetString());
        Assert.AreEqual(Resources.default_action_direct, choices[1].GetProperty("title").GetString());
        Assert.AreEqual("direct", choices[1].GetProperty("value").GetString());
        Assert.AreEqual(Resources.default_action_shell, choices[2].GetProperty("title").GetString());
        Assert.AreEqual("shell", choices[2].GetProperty("value").GetString());
        Assert.AreEqual("shell.ShellCommandExecution", body[1].GetProperty("id").GetString());
        Assert.AreEqual(Resources.shell_command_execution_description, body[1].GetProperty("label").GetString());
    }

    [TestMethod]
    [DataRow("default", ExecutionShell.RunCommand, ExecutionShell.PowerShellSeven)]
    [DataRow("direct", ExecutionShell.RunCommand, ExecutionShell.PowerShellSeven)]
    [DataRow("shell", ExecutionShell.PowerShellSeven, ExecutionShell.RunCommand)]
    public void SettingsForm_RoundTripsDefaultAction(string action, ExecutionShell primary, ExecutionShell secondary)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm($$"""{"shell.DefaultAction":"{{action}}","shell.ShellCommandExecution":"6"}""", string.Empty);

        var reopened = new SettingsManager(path, Catalog);
        Assert.AreEqual(action, reopened.Settings.GetSetting<string>("shell.DefaultAction"));
        Assert.AreEqual(primary, reopened.GetRunSettings().Primary?.Kind ?? ExecutionShell.RunCommand);
        Assert.AreEqual(secondary, reopened.GetRunSettings().Secondary?.Kind ?? ExecutionShell.RunCommand);
    }

    [TestMethod]
    [DataRow("2", ExecutionShell.Cmd, false)]
    [DataRow("unknown", ExecutionShell.Cmd, false)]
    [DataRow("3", ExecutionShell.Powershell, true)]
    [DataRow("4", ExecutionShell.PowerShellSeven, true)]
    [DataRow("5", ExecutionShell.Cmd, true)]
    public void SavedSettings_KeepDirectDefaultAndRoundTripShellChoice(string oldValue, ExecutionShell expectedShell, bool terminal)
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, $$"""{"shell.ShellCommandExecution":"{{oldValue}}","shell.LeaveShellOpen":"true"}""");
        var manager = new SettingsManager(path, Catalog);

        var original = manager.GetRunSettings();
        Assert.AreEqual(expectedShell, original.Shell.Kind);
        Assert.AreEqual(terminal ? Terminal : default, original.Host);
        Assert.IsFalse(original.UseShellByDefault);
        Assert.IsTrue(original.LeaveShellOpen);

        manager.Settings.Update("""{"shell.DefaultAction":"shell","shell.ShellCommandExecution":"6"}""");
        manager.SaveSettings();

        var reopened = new SettingsManager(path, Catalog).GetRunSettings();
        Assert.AreEqual(PowerShellSeven, reopened.Shell);
        Assert.AreEqual(original.Host, reopened.Host);
        Assert.IsTrue(reopened.UseShellByDefault);
        Assert.IsTrue(reopened.LeaveShellOpen);
    }

    private static ICommandResult Invoke(ICommand? command)
    {
        return Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(null);
    }
}
