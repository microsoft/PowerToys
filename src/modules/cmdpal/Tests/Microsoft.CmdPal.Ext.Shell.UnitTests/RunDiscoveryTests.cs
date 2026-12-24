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
using Microsoft.CmdPal.Ext.UnitTestBase;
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
        var catalog = RunShellCatalog.Detect(
            @"C:\tools",
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path is Alias or @"C:\tools\wt.exe" or @"C:\tools\wezterm.exe" or @"C:\tools\alacritty.exe",
            [Example]);

        Assert.HasCount(4, catalog.Hosts);
        var host = catalog.Hosts.Single(item => item.UsesTerminalArguments);
        Assert.AreEqual(Alias, host.Executable);
        Assert.AreEqual("Example Terminal", host.Name);
        Assert.AreEqual("package:" + Family, host.Id);
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.WezTerm));
        Assert.IsTrue(catalog.Hosts.Any(item => item.Kind == TerminalHost.Alacritty));
    }

    [TestMethod]
    public void Registration_IntelligentAliasDoesNotHideStandaloneTerminal()
    {
        var catalog = RunShellCatalog.Detect(
            @"C:\tools",
            @"C:\Programs",
            @"C:\local",
            null,
            false,
            path => path is @"C:\local\Microsoft\WindowsApps\Example.Terminal_123\wtai.exe" or @"C:\tools\wt.exe",
            [Example]);

        Assert.HasCount(3, catalog.Hosts);
        Assert.AreEqual("package:" + Family, catalog.Hosts[1].Id);
        Assert.AreEqual("Terminal", catalog.Hosts[2].Id);
    }

    [TestMethod]
    public void Registration_NoKnownLauncher_ExplainsCustomTemplateInsteadOfGuessing()
    {
        var catalog = RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, _ => false, [Example]);
        Assert.AreEqual(TerminalHost.System, catalog.Hosts.Single().Kind);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var manager = new SettingsManager(path, catalog);
        var form = Assert.IsInstanceOfType<SettingsForm>(manager.Settings.ToContent().Single());
        using var card = JsonDocument.Parse(form.TemplateJson);
        var list = card.RootElement.GetProperty("body")[5];
        StringAssert.Contains(list.GetProperty("description").GetString(), Example.DisplayName);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public void Registration_KeepsSavedChannelAndOmitsSharedAlias()
    {
        const string family = "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe";
        var preview = new TerminalRegistration("Microsoft.WindowsTerminalPreview_1_8wekyb3d8bbwe", family, "Windows Terminal Preview");
        var catalog = RunShellCatalog.Detect(
            string.Empty, @"C:\Programs", @"C:\local", null, false, path => Path.GetFileName(path) == "wt.exe", [preview]);

        Assert.HasCount(2, catalog.Hosts);
        Assert.AreEqual("TerminalPreview", catalog.Hosts[1].Id);
        Assert.AreEqual(Path.Combine(@"C:\local\Microsoft\WindowsApps", family, "wt.exe"), catalog.Hosts[1].Executable);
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
        var form = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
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
        Assert.AreEqual(original, form.TemplateJson);
        Assert.AreEqual(saved, File.ReadAllText(path));
        Assert.AreEqual(Alias, manager.GetRunSettings().Host.Executable);
        var reopened = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
        StringAssert.Contains(reopened.TemplateJson, Example.DisplayName);
        using var card = JsonDocument.Parse(reopened.TemplateJson);
        Assert.AreEqual("package:" + Family, card.RootElement.GetProperty("body")[2].GetProperty("value").GetString());

        form.SubmitForm("""{"shell.TerminalHost":"System"}""", string.Empty);
        StringAssert.Contains(form.TemplateJson, Example.DisplayName);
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
        var form = Assert.IsInstanceOfType<FormContent>(provider.Settings!.SettingsPage.GetContent().Single());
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
        var form = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
        StringAssert.Contains(form.TemplateJson, Example.DisplayName);
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.AreEqual(2, attempts);

        var retry = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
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

        using var provider = CreateProvider(manager, Discover, TimeSpan.FromSeconds(1));
        var token = await started.Task.WaitAsync(TestTimeout);
        await provider.Discovery.WaitAsync(TestTimeout);
        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(1, attempts);
        var page = provider.Settings!.SettingsPage;
        Assert.IsFalse(page.IsLoading);
        Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
        await provider.Discovery.WaitAsync(TestTimeout);
        stalled.SetResult(RunShellCatalog.Initial);
        var refreshed = Assert.IsInstanceOfType<FormContent>(page.GetContent().Single());
        StringAssert.Contains(refreshed.TemplateJson, Example.DisplayName);
        Assert.AreEqual(2, attempts);
        Assert.IsFalse(File.Exists(path));
    }

    private static RunShellCatalog ExampleCatalog()
    {
        return RunShellCatalog.Detect(string.Empty, @"C:\Programs", @"C:\local", null, false, path => path == Alias, [Example]);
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
        return new ShellCommandsProvider(Mock.Of<IRunHistoryService>(), Mock.Of<ITelemetryService>(), manager, discover, timeout);
    }
}
