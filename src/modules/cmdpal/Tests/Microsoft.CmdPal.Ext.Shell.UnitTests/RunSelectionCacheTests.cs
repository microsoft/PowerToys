// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunSelectionCacheTests : CommandPaletteUnitTestBase
{
    private const string ShellPath = @"C:\tools\pwsh.exe";
    private const string PreviewPath = @"C:\local\Microsoft\WindowsApps\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\wt.exe";
    private const string Family = "Example.Terminal_123";
    private const string PackagePath = @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\wezterm.exe";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task Restart_VerifiesSelectedPairBeforeFullScanAndNeverWritesDuringDiscoveryAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var catalog = Detect(null, candidate => candidate is ShellPath or PreviewPath or @"C:\tools\nu.exe");
        var manager = new SettingsManager(path, catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm("""{"shell.DefaultAction":"shell","shell.ShellCommandExecution":"6","shell.TerminalHost":"TerminalPreview"}""", string.Empty);
        var saved = File.ReadAllText(path);
        using var json = JsonDocument.Parse(saved);
        var savedPair = json.RootElement.GetProperty("shell.SelectionCache");
        Assert.AreEqual(ShellPath, savedPair.GetProperty("shellPath").GetString());
        Assert.AreEqual(PreviewPath, savedPair.GetProperty("hostPath").GetString());
        Assert.IsFalse(saved.Contains("nu.exe", StringComparison.OrdinalIgnoreCase));

        var reloaded = new SettingsManager(path);
        Assert.AreEqual(string.Empty, reloaded.GetRunSettings().Shell.Executable);
        Assert.IsNull(reloaded.GetRunSettings().Host.Executable);
        var probes = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowFullScan = new ManualResetEventSlim();
        var registrations = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            reloaded,
            token =>
            {
                started.SetResult();
                allowFullScan.Wait(TestTimeout, token);
                return catalog;
            },
            _ => registrations.Task,
            verifySelection: (pair, _) => Detect(pair, candidate =>
            {
                probes.Add(candidate);
                return true;
            }));
        try
        {
            await started.Task.WaitAsync(TestTimeout);
            Assert.IsFalse(provider.Discovery.IsCompleted);
            CollectionAssert.AreEqual(new[] { ShellPath, PreviewPath }, probes);
            var active = reloaded.GetRunSettings();
            Assert.AreEqual(ShellPath, active.Primary?.Executable);
            Assert.AreEqual(PreviewPath, active.Host.Executable);
            Assert.IsNotNull(RunShellLauncher.CreateStartInfo(active.Shell, active.Host, "echo hello", false));
        }
        finally
        {
            allowFullScan.Set();
            registrations.SetResult(RunShellCatalog.Initial);
        }

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(saved, File.ReadAllText(path));
        Assert.IsTrue(reloaded.GetRunSettings().Choices.Any(shell => shell.Kind == ExecutionShell.Nushell));
    }

    [TestMethod]
    public void Restart_ExistingSettingsWithoutCachePrioritizeSelectedIds()
    {
        var manager = new SettingsManager(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        manager.Settings.Update("""{"shell.ShellCommandExecution":"6","shell.TerminalHost":"TerminalPreview"}""");
        manager.UpdateCatalog(RunShellCatalog.Initial);
        var catalog = Detect(manager.GetSelection(), path => path is ShellPath or PreviewPath or @"C:\tools\nu.exe");
        manager.UpdateCatalog(catalog);
        Assert.AreEqual(ShellPath, manager.GetRunSettings().Shell.Executable);
        Assert.AreEqual(PreviewPath, manager.GetRunSettings().Host.Executable);
        Assert.IsFalse(catalog.Shells.Any(shell => shell.Kind == ExecutionShell.Nushell));
    }

    [TestMethod]
    public void Restart_RejectsCachedExecutablesOutsideCurrentCandidates()
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        const string saved = """
            {
              "shell.ShellCommandExecution":"6",
              "shell.TerminalHost":"TerminalPreview",
              "shell.SelectionCache":{
                "shellId":"6","shellPath":"D:\\old\\pwsh.exe",
                "hostId":"TerminalPreview","hostPath":"C:\\local\\Microsoft\\WindowsApps\\wt.exe"
              }
            }
            """;
        File.WriteAllText(path, saved);
        var manager = new SettingsManager(path);
        var verified = Detect(manager.GetSelection(), _ => throw new AssertFailedException("Unexpected file probe"));
        manager.UpdateCatalog(verified);
        Assert.IsNull(RunShellLauncher.CreateStartInfo(manager.GetRunSettings().Shell, manager.GetRunSettings().Host, "echo hello", false));
        Assert.AreEqual(string.Empty, manager.GetRunSettings().Shell.Executable);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
    }

    [TestMethod]
    public void Restart_UsesOnlyTheSavedPackagesOwnSupportedAlias()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var catalog = RunShellCatalog.FromRegistrations(
            [new TerminalRegistration("Example_1", Family, "My Terminal")],
            @"C:\local",
            candidate => candidate == PackagePath);
        var manager = new SettingsManager(path, catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm("""{"shell.TerminalHost":"package:Example.Terminal_123"}""", string.Empty);
        var reloaded = new SettingsManager(path);
        var pair = reloaded.GetSelection();
        Assert.AreEqual("My Terminal", pair.Host.Name);
        Assert.IsNull(pair.Host.Executable);
        var verified = Detect(pair, candidate => candidate == PackagePath);
        reloaded.UpdateCatalog(verified);
        Assert.AreEqual(PackagePath, reloaded.GetRunSettings().Host.Executable);
        Assert.AreEqual(TerminalHost.WezTerm, reloaded.GetRunSettings().Host.Kind);
        Assert.HasCount(1, Detect(pair with { HostPath = PreviewPath }, _ => true).Hosts);
        Assert.HasCount(1, Detect(pair, _ => false).Hosts);
    }

    [TestMethod]
    public void Restart_KeepsSelectedSharedAliasWhenPreviewIsDiscovered()
    {
        const string shared = @"C:\local\Microsoft\WindowsApps\wt.exe";
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Detect(null, candidate => candidate == shared));
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm("""{"shell.TerminalHost":"TerminalAlias"}""", string.Empty);
        var reloaded = new SettingsManager(path);
        reloaded.UpdateCatalog(Detect(reloaded.GetSelection(), candidate => candidate == shared));
        Assert.AreEqual(shared, reloaded.GetRunSettings().Host.Executable);
        var full = Detect(null, candidate => candidate is shared or PreviewPath);
        reloaded.UpdateCatalog(full);
        Assert.AreEqual(shared, reloaded.GetRunSettings().Host.Executable);
        Assert.IsFalse(full.VisibleHosts(null).Any(host => host.Executable == shared));
        Assert.IsTrue(full.VisibleHosts("TerminalAlias").Any(host => host.Executable == shared));
    }

    [TestMethod]
    [DataRow("wezterm.exe", "WezTerm", "WezTermAlias")]
    [DataRow("alacritty.exe", "Alacritty", "AlacrittyAlias")]
    [DataRow("wt.exe", "TerminalStandalone", "TerminalAlias")]
    public void Restart_DoesNotReplaceVerifiedStandaloneToolWithWindowsAppsAlias(string file, string id, string aliasId)
    {
        const string apps = @"C:\local\Microsoft\WindowsApps";
        const string directories = apps + ";" + apps + @"\Example.Terminal_123;C:\tools";
        var standalone = Path.Combine(@"C:\tools", file);
        var shared = Path.Combine(apps, file);
        var package = Path.Combine(apps, Family, file);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var cleanup = new ScopeExit(() => File.Delete(path));
        var manager = new SettingsManager(path, Detect(null, candidate => candidate == standalone));
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        form.SubmitForm($$"""{"shell.TerminalHost":"{{id}}"}""", string.Empty);
        var reloaded = new SettingsManager(path);

        bool Exists(string candidate)
        {
            return candidate == standalone || candidate == shared || candidate == package;
        }

        reloaded.UpdateCatalog(RunShellCatalog.Detect(directories, @"C:\Programs", @"C:\local", null, false, Exists, reloaded.GetSelection()));
        Assert.AreEqual(standalone, reloaded.GetRunSettings().Host.Executable);
        var full = RunShellCatalog.Detect(directories, @"C:\Programs", @"C:\local", null, false, Exists);
        reloaded.UpdateCatalog(full);
        Assert.AreEqual(standalone, reloaded.GetRunSettings().Host.Executable);
        var alias = full.Hosts.Single(host => host.Id == aliasId);
        Assert.AreEqual(shared, RunShellLauncher.CreateStartInfo(RunShell.CommandPrompt, alias, "echo hello", false)?.FileName);

        reloaded.UpdateCatalog(RunShellCatalog.Detect(directories, @"C:\Programs", @"C:\local", null, false, candidate => candidate == shared || candidate == package));
        Assert.IsNull(reloaded.GetRunSettings().Host.Executable);
    }

    [TestMethod]
    [DataRow("TerminalAlias", @"C:\tools\wt.exe", "TerminalStandalone")]
    [DataRow("TerminalAlias", PreviewPath, "TerminalPreview")]
    [DataRow("TerminalAlias", @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\wt.exe", "package:Example.Terminal_123")]
    [DataRow("WezTerm", PackagePath, "package:Example.Terminal_123")]
    [DataRow("Alacritty", @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\alacritty.exe", "package:Example.Terminal_123")]
    [DataRow("WezTerm", @"C:\local\Microsoft\WindowsApps\wezterm.exe", "WezTermAlias")]
    [DataRow("Alacritty", @"C:\local\Microsoft\WindowsApps\alacritty.exe", "AlacrittyAlias")]
    public void Restart_MigratesAmbiguousHostIdsUsingSavedCandidate(string id, string executable, string expected)
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["shell.TerminalHost"] = id,
            ["shell.SelectionCache"] = new { hostId = id, hostPath = executable },
        }));
        var manager = new SettingsManager(path);
        var pair = manager.GetSelection();
        Assert.AreEqual(expected, pair.Host.Id);
        Assert.AreEqual(executable, pair.HostPath);
        manager.UpdateCatalog(RunShellCatalog.Detect(
            @"C:\local\Microsoft\WindowsApps;C:\tools", @"C:\Programs", @"C:\local", null, false, candidate => candidate == executable, pair));
        Assert.AreEqual(executable, manager.GetRunSettings().Host.Executable);
        manager.UpdateCatalog(Detect(null, candidate => candidate != executable && Path.GetFileName(candidate) == Path.GetFileName(executable)));
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual(expected, manager.GetRunSettings().Host.Id);
    }

    private static RunShellCatalog Detect(RunShellSelection? selection, Func<string, bool> exists)
    {
        return RunShellCatalog.Detect(@"C:\tools", @"C:\Programs", @"C:\local", null, false, exists, selection);
    }
}
