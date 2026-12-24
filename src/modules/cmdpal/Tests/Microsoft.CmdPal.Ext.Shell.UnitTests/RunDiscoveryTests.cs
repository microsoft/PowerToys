// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
public class RunDiscoveryTests : CommandPaletteUnitTestBase
{
    private const string Family = "Example.Terminal_123";
    private const string Alias = @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\wt.exe";
    private static readonly TerminalRegistration Example = new("Example.Terminal_1_123", Family, "Example Terminal");
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public void Registration_PairsOnlyTheSamePackageAndVersion()
    {
        var oldVersion = Example with { FullName = "Example.Terminal_0_123" };
        var orphan = new TerminalRegistration("Other_1_123", "Other_123", "Example Terminal");
        Assert.IsEmpty(TerminalRegistration.Pair([oldVersion, orphan], [Example]));
        var paired = TerminalRegistration.Pair([Example], [orphan, Example, Example]);
        Assert.AreEqual(Example, paired.Single());
    }

    [TestMethod]
    public void Registration_UsesPackageAliasAndKeepsStandaloneHosts()
    {
        var catalog = DetectWithRegistrations(
            @"C:\tools",
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path is Alias or @"C:\tools\wt.exe" or @"C:\tools\wezterm.exe" or @"C:\tools\alacritty.exe",
            [Example]);

        Assert.HasCount(5, catalog.Hosts);
        var host = catalog.Hosts.Single(item => item.PackageFamily == Family);
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.TerminalStandalone));
        Assert.AreEqual(Alias, host.Executable);
        Assert.AreEqual("Example Terminal", host.Name);
        Assert.AreEqual("package:" + Family, host.Id);
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.WezTerm));
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.Alacritty));
    }

    [TestMethod]
    public void Registration_IntelligentAliasDoesNotHideStandaloneTerminal()
    {
        var catalog = DetectWithRegistrations(
            @"C:\tools",
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path is @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\wtai.exe" or @"C:\tools\wt.exe",
            [Example]);

        Assert.HasCount(3, catalog.Hosts);
        Assert.IsTrue(catalog.Hosts.Any(item => item.Id == "package:" + Family));
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.TerminalStandalone));
    }

    [TestMethod]
    public void Registration_NoKnownLauncher_ExplainsCustomTemplateInsteadOfGuessing()
    {
        var catalog = DetectWithRegistrations(string.Empty, @"C:\Programs", @"C:\local", null, false, _ => false, [Example]);
        Assert.AreEqual(TerminalHost.System, catalog.Hosts.Single().Kind);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path, catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var list = card.RootElement.GetProperty("body").EnumerateArray()
            .Single(field => field.TryGetProperty("id", out var id) && id.GetString() == "shell.CustomTerminalHosts");
        StringAssert.Contains(list.GetProperty("description").GetString(), Example.DisplayName);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public void Registration_KeepsSavedChannelAndOmitsSharedAlias()
    {
        const string family = "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe";
        var preview = new TerminalRegistration("Microsoft.WindowsTerminalPreview_1_8wekyb3d8bbwe", family, "Windows Terminal Preview");
        var catalog = DetectWithRegistrations(
            string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == Path.Combine(@"C:\local\Microsoft\WindowsApps", family, "wt.exe"), [preview]);

        Assert.HasCount(2, catalog.Hosts);
        Assert.AreEqual("TerminalPreview", catalog.Hosts[1].Id);
        Assert.AreEqual(Path.Combine(@"C:\local\Microsoft\WindowsApps", family, "wt.exe"), catalog.Hosts[1].Executable);
    }

    [TestMethod]
    public void Registration_EmptyCatalogDoesNotAssignSharedAliasToStableTerminal()
    {
        const string shared = @"C:\local\Microsoft\WindowsApps\wt.exe";
        const string preview = @"C:\local\Microsoft\WindowsApps\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\wt.exe";
        var catalog = DetectWithRegistrations(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path is preview or shared, []);
        Assert.HasCount(2, catalog.VisibleHosts(null).ToArray());
        Assert.AreEqual(new RunTerminal(TerminalHost.TerminalPreview, preview), catalog.Hosts[1]);

        var onlyShared = DetectWithRegistrations(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == shared, []);
        Assert.AreEqual(TerminalHost.TerminalAlias, onlyShared.Hosts[1].Kind);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path);
        manager.Settings.Update("""{"shell.TerminalHost":"Terminal"}""");
        manager.UpdateCatalog(onlyShared);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        manager.UpdateCatalog(catalog);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        manager.Settings.Update("""{"shell.TerminalHost":"TerminalPreview"}""");
        Assert.AreEqual(preview, manager.GetRunSettings().Host.Executable);
    }

    [TestMethod]
    [DataRow("wezterm.exe", "WezTerm")]
    [DataRow("alacritty.exe", "Alacritty")]
    public void Registration_KeepsStandaloneAndRegisteredHostIds(string executable, string id)
    {
        var standalone = Path.Combine(@"C:\tools", executable);
        var packaged = Path.Combine(@"C:\local\Microsoft\WindowsApps", Family, executable);
        var catalog = DetectWithRegistrations(@"C:\tools", @"C:\Programs", @"C:\local", null, false, path => path == standalone || path == packaged, [Example]);
        Assert.AreEqual(standalone, catalog.Hosts.Single(host => host.Id == id).Executable);
        Assert.AreEqual(packaged, catalog.Hosts.Single(host => host.Id == "package:" + Family).Executable);
    }

    [TestMethod]
    public async Task Registration_ReadFailurePreservesOtherPackagesAndMarksAttemptPartialAsync()
    {
        var (registrations, partial) = await TerminalRegistration.ReadEntriesAsync<int>(
            [0, 1, 2],
            (index, _) => index switch
            {
                0 => throw new InvalidOperationException(),
                1 => Task.FromResult<TerminalRegistration?>(Example),
                _ => Task.FromResult<TerminalRegistration?>(null),
            },
            CancellationToken.None);
        Assert.IsTrue(partial);
        Assert.AreEqual(Example, registrations.Single());
    }

    [TestMethod]
    public async Task Discovery_InlineRetryPreservesEditsAndNeverSubmitsSettingsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path);
        var failure = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var success = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ => throw new IOException(),
            _ => Interlocked.Increment(ref attempts) == 1 ? failure.Task : success.Task);
        var items = provider.Settings!.SettingsPage.GetContent();
        var status = Assert.IsInstanceOfType<RunDiscoveryStatus>(items[0]);
        var form = Assert.IsInstanceOfType<FormContent>(items[1]);
        var original = form.TemplateJson;
        AssertStatus(status, Resources.discovery_searching, retry: false);
        failure.SetException(new IOException());
        await provider.Discovery.WaitAsync(TestTimeout);
        var notifications = 0;
        status.PropChanged += (_, _) => Interlocked.Increment(ref notifications);
        Assert.AreEqual(1, notifications);
        AssertStatus(status, Resources.discovery_failed, retry: true);
        var result = status.SubmitForm("""{"shell.LeaveShellOpen":"true"}""", string.Empty);
        Assert.AreEqual(CommandResultKind.KeepOpen, result.Kind);
        var retry = provider.Discovery;
        AssertStatus(status, Resources.discovery_searching, retry: false);
        status.SubmitForm("{}", string.Empty);
        Assert.AreSame(retry, provider.Discovery);
        success.SetResult(ExampleCatalog());
        await retry.WaitAsync(TestTimeout);
        AssertStatus(status, Resources.discovery_partial, retry: true);
        Assert.AreEqual(original, form.TemplateJson);
        Assert.IsFalse(manager.LeaveShellOpen);
        Assert.AreEqual(2, attempts);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public async Task Discovery_RefreshesEachSourceIndependentlyAcrossPartialAttemptsAsync()
    {
        const string pwsh = @"C:\Programs\PowerShell\7\pwsh.exe";
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path);
        manager.Settings.Update("""{"shell.TerminalHost":"package:Example.Terminal_123","shell.ShellCommandExecution":"6"}""");
        manager.UpdateCatalog(RunShellCatalog.Initial);
        var local = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, file => file == pwsh);
        var attempt = 1;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ => attempt switch
            {
                2 => local,
                3 => RunShellCatalog.Initial,
                _ => throw new IOException(),
            },
            _ => attempt switch
            {
                1 => Task.FromResult(ExampleCatalog()),
                4 => Task.FromResult(RunShellCatalog.Initial),
                _ => throw new IOException(),
            });

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        var page = provider.Settings!.SettingsPage;
        attempt = 2;
        _ = page.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        Assert.AreEqual(pwsh, manager.GetRunSettings().Shell.Executable);

        attempt = 3;
        _ = page.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(string.Empty, manager.GetRunSettings().Shell.Executable);
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);

        attempt = 4;
        _ = page.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual("package:" + Family, manager.GetRunSettings().Host.Id);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public async Task Discovery_CompleteRegistrationSupersedesVerifiedPackageWhenLocalProbeFailsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path);
        manager.Settings.Update("""{"shell.TerminalHost":"package:Example.Terminal_123"}""");
        manager.UpdateCatalog(RunShellCatalog.Initial);
        var verified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registrations = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = false;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ =>
            {
                verified.TrySetResult();
                throw new IOException();
            },
            _ => retry ? throw new IOException() : registrations.Task,
            verifySelection: (_, _) => ExampleCatalog());

        await verified.Task.WaitAsync(TestTimeout);
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        registrations.SetResult(RunShellCatalog.Initial);
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual("package:" + Family, manager.GetRunSettings().Host.Id);

        retry = true;
        _ = provider.Settings!.SettingsPage.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public async Task Discovery_LocalRefreshRemovesLegacyAliasAfterRegistrationFailureAsync()
    {
        const string family = "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe";
        var preview = new TerminalRegistration("Preview_1", family, "Preview");
        var previous = RunShellCatalog.FromRegistrations([preview], @"C:\local", _ => true);
        var manager = new SettingsManager(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        manager.Settings.Update("""{"shell.TerminalHost":"TerminalPreview"}""");
        var retry = false;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ => retry ? RunShellCatalog.Initial : throw new IOException(),
            _ => retry ? throw new IOException() : Task.FromResult(previous));

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNotNull(manager.GetRunSettings().Host.Executable);
        retry = true;
        _ = provider.Settings!.SettingsPage.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual(TerminalHost.TerminalPreview, manager.GetRunSettings().Host.Kind);
    }

    [TestMethod]
    public async Task Discovery_RegistrationRefreshRemovesLegacyAliasAfterLocalFailureAsync()
    {
        const string family = "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe";
        var preview = new TerminalRegistration("Preview_1", family, "Preview");
        var missing = RunShellCatalog.FromRegistrations([preview], @"C:\local", _ => false);
        var previous = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path.Contains(family, StringComparison.Ordinal));
        var manager = new SettingsManager(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        manager.Settings.Update("""{"shell.TerminalHost":"TerminalPreview"}""");
        var retry = false;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ => retry ? throw new IOException() : previous,
            _ => retry ? Task.FromResult(missing) : throw new IOException());

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNotNull(manager.GetRunSettings().Host.Executable);
        retry = true;
        _ = provider.Settings!.SettingsPage.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual("Preview", manager.Installed.NeedsTemplate.Values.Single());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Discovery_PartialScanSupersedesVerifiedAliasForCheckedPackageAsync(bool verifyFirst)
    {
        var manager = new SettingsManager(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        manager.Settings.Update("""{"shell.TerminalHost":"package:Example.Terminal_123"}""");
        manager.UpdateCatalog(RunShellCatalog.Initial);
        var missing = RunShellCatalog.FromRegistrations([Example], @"C:\local", _ => false) with { IsPartial = true };
        var registration = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var verified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(verifyFirst);
        var retry = false;
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ =>
            {
                verified.TrySetResult();
                return RunShellCatalog.Initial;
            },
            _ => retry ? Task.FromResult(ExampleCatalog() with { IsPartial = true }) : registration.Task,
            verifySelection: (_, token) =>
            {
                release.Wait(TestTimeout, token);
                return ExampleCatalog();
            });

        if (verifyFirst)
        {
            await verified.Task.WaitAsync(TestTimeout);
            Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        }

        registration.SetResult(missing);
        try
        {
            Assert.IsTrue(SpinWait.SpinUntil(() => manager.Installed.NeedsTemplate.Count == 1, TestTimeout));
        }
        finally
        {
            release.Set();
        }

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual(Example.DisplayName, manager.Installed.NeedsTemplate.Values.Single());

        retry = true;
        _ = provider.Settings!.SettingsPage.GetContent();
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        Assert.IsEmpty(manager.Installed.NeedsTemplate);
    }

    [TestMethod]
    public async Task Discovery_ReturnsEditableFormAndPreservesOpenCardUntilSaveAsync()
    {
        const string saved = """{"shell.DefaultAction":"shell","shell.TerminalHost":"package:Example.Terminal_123"}""";
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        File.WriteAllText(path, saved);
        var manager = new SettingsManager(path);
        var release = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var creatingThread = Environment.CurrentManagedThreadId;
        var constructing = true;
        using var provider = CreateProvider(manager, _ =>
        {
            started.SetResult(Environment.CurrentManagedThreadId == creatingThread && constructing);
            return release.Task;
        });
        constructing = false;
        Assert.IsFalse(await started.Task.WaitAsync(TestTimeout));
        var page = provider.Settings!.SettingsPage;

        Assert.IsFalse(page.IsLoading);
        var content = page.GetContent();
        var status = Assert.IsInstanceOfType<RunDiscoveryStatus>(content[0]);
        AssertStatus(status, Resources.discovery_searching, retry: false);
        var form = Assert.IsInstanceOfType<FormContent>(content[1]);
        var original = form.TemplateJson;
        Assert.IsFalse(original.Contains(Example.DisplayName, StringComparison.Ordinal));
        Assert.IsNull(manager.GetRunSettings().Host.Executable);
        Assert.AreEqual("package:" + Family, manager.GetRunSettings().Host.Id);
        var changes = 0;
        page.ItemsChanged += (_, _) => Interlocked.Increment(ref changes);
        var catalog = ExampleCatalog();
        release.SetResult(catalog);
        await provider.Discovery.WaitAsync(TestTimeout);

        Assert.AreEqual(0, changes);
        AssertStatus(status, Resources.discovery_ready, retry: false);
        Assert.AreEqual(original, form.TemplateJson);
        Assert.AreEqual(saved, File.ReadAllText(path));
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        var reopened = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
        StringAssert.Contains(reopened.TemplateJson, Example.DisplayName);
        using var card = JsonDocument.Parse(reopened.TemplateJson);
        Assert.AreEqual("package:" + Family, card.RootElement.GetProperty("body")[2].GetProperty("value").GetString());

        form.SubmitForm("""{"shell.TerminalHost":"System"}""", string.Empty);
        StringAssert.Contains(form.TemplateJson, Example.DisplayName);
        AssertStatus(status, Resources.discovery_current, retry: false);
        Assert.AreEqual(TerminalHost.System, new SettingsManager(path, catalog).GetRunSettings().Host.Kind);
    }

    [TestMethod]
    public async Task Discovery_SaveDuringDiscoveryKeepsCustomShellAndSelectionAsync()
    {
        var path = Path.GetTempFileName();
        using var cleanup = new ScopeExit(() => File.Delete(path));
        const string saved = """
            {
              "shell.ShellCommandExecution":"custom:Dev",
              "shell.CustomShells":[{"key":"Dev","value":"C:\\Tools\\MyShell.exe -c {command}"}]
            }
            """;
        File.WriteAllText(path, saved);
        var manager = new SettingsManager(path);
        var release = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = CreateProvider(manager, _ => release.Task);
        var form = Assert.IsInstanceOfType<FormContent>(provider.Settings!.SettingsPage.GetContent().Last());
        StringAssert.Contains(form.TemplateJson, "custom:Dev");
        form.SubmitForm("""{"shell.LeaveShellOpen":"true"}""", string.Empty);
        var submitted = form.TemplateJson;
        var persisted = File.ReadAllText(path);
        release.SetResult(ExampleCatalog());
        await provider.Discovery.WaitAsync(TestTimeout);

        Assert.AreEqual(submitted, form.TemplateJson);
        Assert.AreEqual(persisted, File.ReadAllText(path));
        Assert.IsTrue(manager.LeaveShellOpen);
        Assert.AreEqual(@"C:\Tools\MyShell.exe", manager.GetRunSettings().Shell.Executable);
    }

    [TestMethod]
    public async Task Discovery_RetriesFailureOnceOnReopenAndKeepsCachedChoicesAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path, ExampleCatalog());
        var attempts = 0;
        var release = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = CreateProvider(manager, _ => Interlocked.Increment(ref attempts) switch
        {
            1 => throw new InvalidOperationException(),
            2 => Task.FromResult(RunShellCatalog.Initial with { IsPartial = true }),
            _ => release.Task,
        });

        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(1, attempts);
        var page = provider.Settings!.SettingsPage;
        Assert.IsFalse(page.IsLoading);
        var form = Assert.IsInstanceOfType<FormContent>(page.GetContent().Last());
        StringAssert.Contains(form.TemplateJson, Example.DisplayName);
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(2, attempts);

        var retry = Assert.IsInstanceOfType<FormContent>(page.GetContent().Last());
        StringAssert.Contains(retry.TemplateJson, Example.DisplayName);
        var pending = provider.Discovery;
        _ = page.GetContent();
        Assert.AreSame(pending, provider.Discovery);
        release.SetResult(RunShellCatalog.Initial);
        await pending.WaitAsync(TestTimeout);
        _ = page.GetContent();
        Assert.AreSame(pending, provider.Discovery);
        Assert.AreEqual(3, attempts);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public async Task Discovery_TimeoutAllowsRetryEvenWhenProbeIgnoresCancellationAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path);
        var stalled = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        Task<RunShellCatalog> Discover(CancellationToken token)
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                started.SetResult(token);
                return stalled.Task;
            }

            return Task.FromResult(ExampleCatalog());
        }

        var local = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == @"C:\Programs\PowerShell\7\pwsh.exe");
        using var provider = new ShellCommandsProvider(
            Mock.Of<IRunHistoryService>(),
            Mock.Of<ITelemetryService>(),
            manager,
            _ => local,
            Discover,
            TimeSpan.FromSeconds(1));
        var token = await started.Task.WaitAsync(TestTimeout);
        var status = Assert.IsInstanceOfType<RunDiscoveryStatus>(provider.Settings!.SettingsPage.GetContent()[0]);
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsTrue(token.IsCancellationRequested);
        AssertStatus(status, Resources.discovery_timeout, retry: true);
        Assert.IsTrue(manager.GetRunSettings().Choices.Any(shell => shell.Kind == ExecutionShell.PowerShellSeven));
        Assert.AreEqual(1, attempts);
        var page = provider.Settings!.SettingsPage;
        Assert.IsFalse(page.IsLoading);
        status.SubmitForm("{}", string.Empty);
        await provider.Discovery.WaitAsync(TestTimeout);
        AssertStatus(status, Resources.discovery_ready, retry: false);
        stalled.SetResult(RunShellCatalog.Initial);
        var refreshed = Assert.IsInstanceOfType<FormContent>(page.GetContent().Last());
        StringAssert.Contains(refreshed.TemplateJson, Example.DisplayName);
        Assert.AreEqual(2, attempts);
        Assert.IsFalse(File.Exists(path));
    }

    private static void AssertStatus(RunDiscoveryStatus status, string message, bool retry)
    {
        using var card = JsonDocument.Parse(status.TemplateJson);
        var root = card.RootElement;
        Assert.AreEqual(message, root.GetProperty("body")[0].GetProperty("text").GetString());
        Assert.AreEqual(retry, root.TryGetProperty("actions", out var actions));
        if (retry)
        {
            Assert.AreEqual(Resources.discovery_retry, actions[0].GetProperty("title").GetString());
            Assert.AreEqual("Action.Submit", actions[0].GetProperty("type").GetString());
        }
    }

    private static RunShellCatalog DetectWithRegistrations(string path, string programs, string local, string? git, bool hasDistribution, Func<string, bool> exists, TerminalRegistration[] registrations)
    {
        var localCatalog = RunShellCatalog.Detect(path, programs, local, git, hasDistribution, exists);
        return localCatalog.Merge(RunShellCatalog.FromRegistrations(registrations, local, exists));
    }

    private static RunShellCatalog ExampleCatalog()
    {
        return DetectWithRegistrations(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == Alias, [Example]);
    }

    [TestMethod]
    public async Task Dispose_CancelsPendingDiscoveryWithoutPublishingAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<RunShellCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = CreateProvider(new SettingsManager(path), token =>
        {
            started.SetResult(token);
            return release.Task;
        });
        var changes = 0;
        provider.Settings!.SettingsPage.ItemsChanged += (_, _) => Interlocked.Increment(ref changes);
        var token = await started.Task.WaitAsync(TestTimeout);
        provider.Dispose();
        release.SetResult(RunShellCatalog.Initial);
        await provider.Discovery.WaitAsync(TestTimeout);

        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(0, changes);
        Assert.IsFalse(File.Exists(path));
    }

    private static ShellCommandsProvider CreateProvider(SettingsManager manager, Func<CancellationToken, Task<RunShellCatalog>> discover, TimeSpan? timeout = null)
    {
        return new ShellCommandsProvider(Mock.Of<IRunHistoryService>(), Mock.Of<ITelemetryService>(), manager, _ => RunShellCatalog.Initial, discover, timeout);
    }
}
