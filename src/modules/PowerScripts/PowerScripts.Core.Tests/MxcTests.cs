// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Core.Cli;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Security;
using PowerScripts.Core.Storage;
using PowerScripts.Core.Templates;

namespace PowerScripts.Core.Tests;

[TestClass]
public class MxcTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "powerscripts-mxc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [TestMethod]
    public void FileResultsMustBelongToThisRunOrAnExplicitGrant()
    {
        var workspace = Directory.CreateDirectory(Path.Combine(_root, "workspace")).FullName;
        var produced = Path.Combine(workspace, "result.txt");
        var selected = Path.Combine(_root, "selected.txt");
        var unrelated = Path.Combine(_root, "other.txt");
        foreach (var file in new[] { produced, selected, unrelated })
        {
            File.WriteAllText(file, "test");
        }

        var context = new ProcessExecutionContext { InputPaths = [selected] };
        var policy = new MxcEffectivePolicy();
        MxcProcessRunner.ValidateOutputFiles([produced, selected], context, policy, workspace);
        Assert.ThrowsExactly<InvalidDataException>(() => MxcProcessRunner.ValidateOutputFiles([unrelated], context, policy, workspace));
    }

    [TestMethod]
    public void Settings_Defaults_Enable_All_Restrictions()
    {
        var settings = MxcSettings.Load(new FileSettingsStore(_root), _ => SupportedPlatform());
        Assert.IsTrue(settings.Enabled);
        Assert.IsTrue(settings.UsesPlatformDefault);
        Assert.IsFalse(settings.RiskAccepted);
        Assert.AreEqual(string.Empty, settings.ExecutorPath);
        Assert.AreEqual(0, settings.DisabledPolicies.Count);

        var effective = MxcPolicyResolver.Resolve(settings);
        Assert.IsTrue(effective.Enabled);
        CollectionAssert.AreEquivalent(MxcPolicies.All.ToArray(), effective.EnabledPolicies.ToArray());
    }

    [TestMethod]
    [DataRow(MxcPolicies.Network)]
    [DataRow(MxcPolicies.SystemSettings)]
    public void Settings_RoundTrip_Preserves_Other_Config_Keys(string disabledPolicy)
    {
        var store = new FileSettingsStore(_root);
        store.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"scriptsRoot":"C:\\scripts","enabled":true}""");

        var settings = new MxcSettings
        {
            ExecutorPath = @"C:\tools\wxc-exec.exe",
            RiskAccepted = true,
            DisabledPolicies = new List<string> { disabledPolicy },
        };
        settings.Save(store);

        var loaded = MxcSettings.Load(store);
        Assert.AreEqual(settings.ExecutorPath, loaded.ExecutorPath);
        CollectionAssert.AreEqual(new[] { disabledPolicy }, loaded.DisabledPolicies);

        using var document = JsonDocument.Parse(store.ReadBlob(PowerScriptsPaths.ConfigFileName)!);
        Assert.AreEqual(@"C:\scripts", document.RootElement.GetProperty("scriptsRoot").GetString());
        Assert.IsTrue(document.RootElement.GetProperty("enabled").GetBoolean());
        Assert.IsTrue(document.RootElement.TryGetProperty("mxc", out _));
    }

    [TestMethod]
    public void Corrupt_Settings_Fall_Back_To_Fully_Restricted()
    {
        var store = new FileSettingsStore(_root);
        store.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"mxc":{"enabled":"no","riskAccepted":true,"disabledPolicies":["filesystem"]}}""");

        var settings = MxcSettings.Load(store, _ => SupportedPlatform());
        var effective = MxcPolicyResolver.Resolve(settings);

        Assert.IsTrue(effective.Enabled);
        CollectionAssert.AreEquivalent(MxcPolicies.All.ToArray(), effective.EnabledPolicies.ToArray());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("""{"mxc":{"riskAccepted":true,"disabledPolicies":["network"]}}""")]
    [DataRow("""{"mxc":{"enabled":"invalid","riskAccepted":true}}""")]
    public void UnsupportedPlatformRefusesWindowsExecutionWithoutExplicitOptOut(string? config)
    {
        var store = new FileSettingsStore(_root);
        if (config is not null)
        {
            store.WriteBlob(PowerScriptsPaths.ConfigFileName, config);
        }

        var settings = MxcSettings.Load(
            store,
            _ => new MxcPlatformSupportResult
            {
                Status = MxcSupportStatus.Unsupported,
                Reason = "unsupported test host",
            });

        Assert.IsTrue(settings.Enabled);
        Assert.IsTrue(settings.UsesPlatformDefault);
        Assert.IsTrue(MxcPolicyResolver.Resolve(settings).Enabled);
        var result = ProcessRunner.Run(new ProcessStartInfo("must-not-start.exe"), new ProcessExecutionContext(), mxcSettings: settings);
        Assert.AreEqual(ProcessRunner.UnsupportedIsolationExitCode, result.ExitCode);
        StringAssert.Contains(result.StdErr, "unsupported test host");
    }

    [TestMethod]
    public void Saving_Platform_Default_Does_Not_Create_Explicit_Preference()
    {
        var store = new FileSettingsStore(_root);
        var unsupported = new MxcPlatformSupportResult
        {
            Status = MxcSupportStatus.Unsupported,
            Reason = "unsupported test host",
        };
        var settings = MxcSettings.Load(store, _ => unsupported);

        settings.ExecutorPath = @"C:\tools\wxc-exec.exe";
        settings.Save(store);

        using var document = JsonDocument.Parse(store.ReadBlob(PowerScriptsPaths.ConfigFileName)!);
        Assert.IsFalse(document.RootElement.GetProperty("mxc").TryGetProperty("enabled", out _));

        var reloaded = MxcSettings.Load(store, _ => unsupported);
        Assert.IsTrue(reloaded.Enabled);
        Assert.IsTrue(reloaded.UsesPlatformDefault);
        Assert.IsTrue(MxcPolicyResolver.Resolve(reloaded).Enabled);

        reloaded.Enabled = false;
        reloaded.Save(store);
        Assert.IsTrue(MxcPolicyResolver.Resolve(MxcSettings.Load(store, _ => unsupported)).Enabled);

        reloaded.RiskAccepted = true;
        reloaded.Save(store);
        Assert.IsFalse(MxcPolicyResolver.Resolve(MxcSettings.Load(store, _ => unsupported)).Enabled);
    }

    [TestMethod]
    public void Explicit_Mxc_Preference_Is_Preserved_On_Unsupported_Platform()
    {
        var store = new FileSettingsStore(_root);
        store.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"mxc":{"enabled":true}}""");
        var probeCalled = false;

        var settings = MxcSettings.Load(
            store,
            _ =>
            {
                probeCalled = true;
                return new MxcPlatformSupportResult { Status = MxcSupportStatus.Unsupported };
            });

        Assert.IsTrue(settings.Enabled);
        Assert.IsFalse(settings.UsesPlatformDefault);
        Assert.IsFalse(probeCalled);
    }

    [TestMethod]
    [DataRow(124, "")]
    [DataRow(0, "not json")]
    [DataRow(0, "[]")]
    [DataRow(0, "{}")]
    [DataRow(0, "{\"tier\":null}")]
    public void InconclusiveProbeKeepsContainmentEnabled(int exitCode, string output)
    {
        var settings = MxcSettings.Load(
            new FileSettingsStore(_root),
            _ => MxcPlatformSupport.EvaluateProbe(MxcPlatformSupport.MinimumWindowsBuild, "wxc-exec.exe", exitCode, output, string.Empty));

        Assert.AreEqual(MxcSupportStatus.Unknown, settings.PlatformSupport?.Status);
        Assert.IsTrue(MxcPolicyResolver.Resolve(settings).Enabled);
    }

    [TestMethod]
    public void Platform_Probe_Requires_Supported_Build_And_Valid_Tier()
    {
        var belowFloor = MxcPlatformSupport.EvaluateProbe(
            MxcPlatformSupport.MinimumWindowsBuild - 1,
            @"C:\wxc-exec.exe",
            0,
            """{"tier":"appcontainer-dacl","warnings":[]}""",
            string.Empty);
        Assert.IsFalse(belowFloor.IsSupported);

        var supported = MxcPlatformSupport.EvaluateProbe(
            MxcPlatformSupport.MinimumWindowsBuild,
            @"C:\wxc-exec.exe",
            0,
            """{"tier":"appcontainer-dacl","warnings":[]}""",
            string.Empty);
        Assert.IsTrue(supported.IsSupported);
        Assert.AreEqual("appcontainer-dacl", supported.Tier);

        var invalid = MxcPlatformSupport.EvaluateProbe(
            MxcPlatformSupport.MinimumWindowsBuild,
            @"C:\wxc-exec.exe",
            0,
            "not json",
            string.Empty);
        Assert.IsFalse(invalid.IsSupported);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Explicit_Wsl_Recipes_Never_Bypass_Enabled_Mxc(bool platformDefault)
    {
        var settings = platformDefault
            ? MxcSettings.Load(
                new FileSettingsStore(_root),
                _ => SupportedPlatform())
            : new MxcSettings { Enabled = true };
        var result = ProcessRunner.Run(
            new ProcessStartInfo { FileName = "wsl.exe" },
            new ProcessExecutionContext(),
            mxcSettings: settings);
        Assert.AreEqual(ProcessRunner.UnsupportedIsolationExitCode, result.ExitCode);
        StringAssert.Contains(result.StdErr, "WSLC");
    }

    [TestMethod]
    [DataRow(MxcPolicies.Network)]
    [DataRow(MxcPolicies.SystemSettings)]
    public void GlobalWeakeningRequiresRiskAcceptance(string disabledPolicy)
    {
        var globalRejected = MxcPolicyResolver.Resolve(
            new MxcSettings
            {
                DisabledPolicies = new List<string> { disabledPolicy },
            });
        CollectionAssert.AreEquivalent(MxcPolicies.All.ToArray(), globalRejected.EnabledPolicies.ToArray());

        var disableRejected = MxcPolicyResolver.Resolve(new MxcSettings { Enabled = false });
        Assert.IsTrue(disableRejected.Enabled);
        CollectionAssert.AreEquivalent(MxcPolicies.All.ToArray(), disableRejected.EnabledPolicies.ToArray());

        var disableAccepted = MxcPolicyResolver.Resolve(
            new MxcSettings { Enabled = false, RiskAccepted = true });
        Assert.IsFalse(disableAccepted.Enabled);

        var globalAccepted = MxcPolicyResolver.Resolve(
            new MxcSettings
            {
                RiskAccepted = true,
                DisabledPolicies = new List<string> { disabledPolicy },
            });
        Assert.IsFalse(globalAccepted.IsEnabled(disabledPolicy));
    }

    [TestMethod]
    public void RemovedScriptOverridesAreNotLoadedOrSaved()
    {
        var store = new FileSettingsStore(_root);
        store.WriteBlob(
            PowerScriptsPaths.ConfigFileName,
            """{"mxc":{"enabled":true,"scripts":{"demo":{"enabled":false,"riskAccepted":true}}}}""");
        var settings = MxcSettings.Load(store);
        var effective = MxcPolicyResolver.Resolve(settings);
        CollectionAssert.AreEquivalent(MxcPolicies.All.ToArray(), effective.EnabledPolicies.ToArray());
        settings.Save(store);
        using var document = JsonDocument.Parse(store.ReadBlob(PowerScriptsPaths.ConfigFileName)!);
        Assert.IsFalse(document.RootElement.GetProperty("mxc").TryGetProperty("scripts", out _));
    }

    [TestMethod]
    public void Config_Uses_Stable_Schema_And_Readonly_Script_Root()
    {
        var scriptsRoot = Path.Combine(_root, "scripts");
        var package = Path.Combine(scriptsRoot);
        var workspace = Path.Combine(_root, "workspace");
        var input = Path.Combine(_root, "input.txt");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(workspace);
        File.WriteAllText(input, "input");

        var target = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            WorkingDirectory = package,
        };
        target.ArgumentList.Add("/c");
        target.ArgumentList.Add(Path.Combine(package, "demo.cmd"));
        var undeclaredAbsoluteArgument = Path.Combine(_root, "not-an-input");
        Directory.CreateDirectory(undeclaredAbsoluteArgument);
        target.ArgumentList.Add(undeclaredAbsoluteArgument);
        target.Environment["SECRET_TOKEN"] = "must-not-leak";

        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = package,
            ScriptsRoot = scriptsRoot,
            InputPaths = new[] { input },
        };
        var policy = MxcPolicyResolver.Resolve(new MxcSettings());
        var json = MxcProcessRunner.BuildConfigurationJson(
            target,
            target.FileName,
            context,
            policy,
            workspace,
            timeoutMs: 1234);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.AreEqual("0.8.0-alpha", root.GetProperty("version").GetString());
        Assert.IsFalse(root.GetProperty("fallback").GetProperty("allowDaclMutation").GetBoolean());
        Assert.AreEqual("processcontainer", root.GetProperty("containment").GetString());
        Assert.AreEqual(1234, root.GetProperty("process").GetProperty("timeout").GetInt32());

        var filesystem = root.GetProperty("filesystem");
        var readonlyPaths = filesystem.GetProperty(
            "readonlyPaths")
            .EnumerateArray()
            .Select(
                value => value.GetString()!)
            .ToArray();
        var readwritePaths = filesystem.GetProperty(
            "readwritePaths")
            .EnumerateArray()
            .Select(
                value => value.GetString()!)
            .ToArray();
        CollectionAssert.Contains(readonlyPaths, Path.GetFullPath(scriptsRoot));
        CollectionAssert.Contains(readonlyPaths, Path.GetFullPath(package));
        CollectionAssert.Contains(readonlyPaths, Path.GetFullPath(input));
        CollectionAssert.Contains(readonlyPaths, Path.GetPathRoot(Path.GetFullPath(scriptsRoot))!);
        CollectionAssert.DoesNotContain(readonlyPaths, Path.GetFullPath(undeclaredAbsoluteArgument));
        CollectionAssert.AreEqual(new[] { Path.GetFullPath(workspace) }, readwritePaths);
        Assert.IsFalse(readwritePaths.Any(path => IsSameOrChild(scriptsRoot, path)));

        Assert.AreEqual("deny", root.GetProperty("network").GetProperty("egress").GetProperty("default").GetString());
        Assert.AreEqual("deny", root.GetProperty("network").GetProperty("ingress").GetProperty("hostLoopback").GetString());
        Assert.IsFalse(root.GetProperty("ui").GetProperty("disable").GetBoolean());
        Assert.AreEqual("none", root.GetProperty("ui").GetProperty("clipboard").GetString());
        Assert.IsTrue(root.GetProperty("processContainer").GetProperty("leastPrivilege").GetBoolean());
        Assert.AreEqual(
            "none",
            root.GetProperty("processContainer").GetProperty("ui").GetProperty("systemSettings").GetString());

        var environment = root.GetProperty("process").GetProperty(
            "env")
            .EnumerateArray()
            .Select(
                value => value.GetString()!)
            .ToArray();
        Assert.IsTrue(environment.Any(value => value.StartsWith("LOCALAPPDATA=", StringComparison.OrdinalIgnoreCase)));
        CollectionAssert.Contains(
            environment,
            $"{MxcProcessRunner.WorkspaceEnvironmentVariable}={Path.GetFullPath(workspace)}");
        Assert.IsFalse(environment.Any(value => value.StartsWith("SECRET_TOKEN=", StringComparison.OrdinalIgnoreCase)));

        Assert.ThrowsExactly<InvalidOperationException>(
            () =>
            MxcProcessRunner.BuildConfigurationJson(
                target,
                target.FileName,
                context,
                policy,
                Path.Combine(scriptsRoot, "unsafe-workspace"),
                timeoutMs: 0));
    }

    [TestMethod]
    public void Config_Keeps_Script_Package_Readonly_When_Filesystem_Restriction_Is_Disabled()
    {
        var scriptsRoot = Path.Combine(_root, "scripts");
        var package = Path.Combine(scriptsRoot);
        var workspace = Path.Combine(_root, "workspace");
        var input = Path.Combine(_root, "input.txt");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(workspace);
        File.WriteAllText(input, "input");

        var target = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            WorkingDirectory = package,
        };
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = package,
            ScriptsRoot = scriptsRoot,
            InputPaths = new[] { input },
        };
        var policy = MxcPolicyResolver.Resolve(
            new MxcSettings
            {
                RiskAccepted = true,
                DisabledPolicies = new List<string> { MxcPolicies.Filesystem },
            });

        Assert.IsTrue(policy.Enabled);
        Assert.IsFalse(policy.IsEnabled(MxcPolicies.Filesystem));

        var json = MxcProcessRunner.BuildConfigurationJson(
            target,
            target.FileName,
            context,
            policy,
            workspace,
            timeoutMs: 0);

        using var document = JsonDocument.Parse(json);
        var filesystem = document.RootElement.GetProperty("filesystem");
        var readonlyPaths = filesystem.GetProperty(
            "readonlyPaths")
            .EnumerateArray()
            .Select(
                value => value.GetString()!)
            .ToArray();
        var readwritePaths = filesystem.GetProperty(
            "readwritePaths")
            .EnumerateArray()
            .Select(
                value => value.GetString()!)
            .ToArray();

        CollectionAssert.Contains(readonlyPaths, Path.GetFullPath(scriptsRoot));
        CollectionAssert.Contains(readonlyPaths, Path.GetFullPath(package));
        CollectionAssert.DoesNotContain(readonlyPaths, Path.GetFullPath(input));
        CollectionAssert.Contains(readwritePaths, Path.GetFullPath(workspace));
        CollectionAssert.Contains(readwritePaths, Path.GetPathRoot(Path.GetFullPath(_root))!);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void Config_System_Settings_And_Desktop_Protection_Are_Independent(bool protectUi, bool protectSystemSettings)
    {
        var scriptsRoot = Path.Combine(_root, "scripts");
        var workspace = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(scriptsRoot);
        Directory.CreateDirectory(workspace);
        var settings = new MxcSettings { RiskAccepted = true };
        if (!protectUi)
        {
            settings.DisabledPolicies.Add(MxcPolicies.Ui);
        }

        if (!protectSystemSettings)
        {
            settings.DisabledPolicies.Add(MxcPolicies.SystemSettings);
        }

        var target = new ProcessStartInfo { FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe") };
        var context = new ProcessExecutionContext { ScriptsRoot = scriptsRoot, ScriptDirectory = scriptsRoot };
        using var config = JsonDocument.Parse(MxcProcessRunner.BuildConfigurationJson(
            target, target.FileName, context, MxcPolicyResolver.Resolve(settings), workspace, 0));
        var root = config.RootElement;
        var ui = root.GetProperty("ui");
        Assert.IsFalse(ui.GetProperty("disable").GetBoolean(), "Win32k must remain available for Windows interpreters.");
        Assert.AreEqual(protectUi ? "none" : "all", ui.GetProperty("clipboard").GetString());
        Assert.AreEqual(!protectUi, ui.GetProperty("injection").GetBoolean());
        var processContainer = root.GetProperty("processContainer");
        var processUi = processContainer.GetProperty("ui");
        Assert.AreEqual(protectSystemSettings ? "none" : "all", processUi.GetProperty("systemSettings").GetString());
        Assert.AreEqual(protectUi ? "container" : "desktop", processUi.GetProperty("isolation").GetString());
        Assert.AreEqual(!protectUi, processUi.GetProperty("desktopSystemControl").GetBoolean());
        Assert.AreEqual(!protectUi, processUi.GetProperty("ime").GetBoolean());
        Assert.IsTrue(processContainer.GetProperty("leastPrivilege").GetBoolean());
        Assert.AreEqual("deny", root.GetProperty("network").GetProperty("egress").GetProperty("default").GetString());
        Assert.AreEqual(workspace, root.GetProperty("filesystem").GetProperty("readwritePaths")[0].GetString());
    }

    [TestMethod]
    public void Config_Is_Not_Built_When_Mxc_Is_Disabled()
    {
        var workspace = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(workspace);
        var target = new ProcessStartInfo { FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe") };
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = _root,
            ScriptsRoot = _root,
        };
        var policy = MxcPolicyResolver.Resolve(
            new MxcSettings
            {
                Enabled = false,
                RiskAccepted = true,
            });

        Assert.IsFalse(policy.Enabled);
        Assert.ThrowsExactly<InvalidOperationException>(
            () =>
            MxcProcessRunner.BuildConfigurationJson(
                target,
                target.FileName,
                context,
                policy,
                workspace,
                timeoutMs: 0));
    }

    [TestMethod]
    public void Executor_Discovery_Uses_Documented_Priority()
    {
        var explicitPath = Path.Combine(_root, "explicit.exe");
        var environmentPath = Path.Combine(_root, "environment.exe");
        var adjacentDirectory = Path.Combine(_root, "adjacent");
        var adjacentPath = Path.Combine(adjacentDirectory, "wxc-exec.exe");
        Directory.CreateDirectory(adjacentDirectory);
        File.WriteAllText(explicitPath, string.Empty);
        File.WriteAllText(environmentPath, string.Empty);
        File.WriteAllText(adjacentPath, string.Empty);

        var resolved = MxcProcessRunner.ResolveExecutor(
            new MxcSettings { ExecutorPath = explicitPath },
            environmentPath,
            adjacentDirectory,
            pathEnvironment: string.Empty);
        Assert.AreEqual(Path.GetFullPath(explicitPath), resolved);

        resolved = MxcProcessRunner.ResolveExecutor(
            new MxcSettings(),
            environmentPath,
            adjacentDirectory,
            pathEnvironment: string.Empty);
        Assert.AreEqual(Path.GetFullPath(environmentPath), resolved);

        resolved = MxcProcessRunner.ResolveExecutor(
            new MxcSettings(),
            environmentOverride: null,
            adjacentDirectory,
            pathEnvironment: string.Empty);
        Assert.AreEqual(Path.GetFullPath(adjacentPath), resolved);
    }

    [TestMethod]
    public void Missing_Executor_Fails_Closed_Without_Launching_Target()
    {
        var launched = false;
        var launcher = new RecordingLauncher(() => launched = true);
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = _root,
            ScriptsRoot = _root,
        };

        var result = MxcProcessRunner.Run(
            new ProcessStartInfo { FileName = "cmd.exe" },
            context,
            MxcPolicyResolver.Resolve(new MxcSettings()),
            new MxcSettings(),
            launcher: launcher,
            executorResolver: _ => null);

        Assert.AreEqual(MxcProcessRunner.UnavailableExitCode, result.ExitCode);
        StringAssert.Contains(result.StdErr, "wxc-exec.exe is unavailable");
        Assert.IsFalse(launched);
    }

    [TestMethod]
    public void Host_Cli_Token_Is_Added_Only_For_An_Authorized_Invocation()
    {
        var target = new ProcessStartInfo { FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe") };
        target.Environment[HostCliBroker.EnvironmentVariable] = "untrusted-inherited-token";
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = Path.Combine(_root, "scripts"),
            ScriptsRoot = Path.Combine(_root, "scripts"),
        };
        var workspace = Path.Combine(_root, "workspace");
        var policy = MxcPolicyResolver.Resolve(new MxcSettings());

        using var unapproved = JsonDocument.Parse(
            MxcProcessRunner.BuildConfigurationJson(
            target,
            target.FileName,
            context,
            policy,
            workspace,
            0));
        Assert.IsFalse(
            unapproved.RootElement.GetProperty("process").GetProperty("env").EnumerateArray()
            .Any(value => value.GetString()!.StartsWith(HostCliBroker.EnvironmentVariable + "=", StringComparison.Ordinal)));

        context.HostCli = new HostCliInvocation(
            PowerShellCliTemplates.All.Single(recipe => recipe.Id == "settings-query"),
            new Dictionary<string, JsonElement>(),
            [],
            _root);
        using var approved = JsonDocument.Parse(
            MxcProcessRunner.BuildConfigurationJson(
            target,
            target.FileName,
            context,
            policy,
            workspace,
            0));
        CollectionAssert.Contains(
            approved.RootElement.GetProperty("process").GetProperty("env").EnumerateArray().Select(value => value.GetString()).ToArray(),
            HostCliBroker.EnvironmentVariable + "=" + context.HostCli.Token);
    }

    [TestMethod]
    [DataRow(17, 0, 17)]
    [DataRow(0, 30, 124)]
    [DataRow(0, 0, 2)]
    public void Host_Cli_Never_Falls_Back_After_Contained_Failure_Timeout_Or_Invalid_Request(
        int containedExitCode, int delayMs, int expectedExitCode)
    {
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = Path.Combine(_root, "scripts"),
            ScriptsRoot = Path.Combine(_root, "scripts"),
            HostCli = new HostCliInvocation(
                PowerShellCliTemplates.All.Single(recipe => recipe.Id == "settings-query"),
                new Dictionary<string, JsonElement>(),
                [],
                _root),
        };
        var result = MxcProcessRunner.Run(
            new ProcessStartInfo { FileName = "cmd.exe" },
            context,
            MxcPolicyResolver.Resolve(new MxcSettings()),
            new MxcSettings(),
            timeoutMs: delayMs > 0 ? 1 : 10000,
            launcher: new ResultLauncher(containedExitCode, delayMs),
            executorResolver: _ => "wxc-exec.exe",
            runDirectoryFactory: () => Path.Combine(_root, "run"));

        Assert.AreEqual(expectedExitCode, result.ExitCode);
        StringAssert.Contains(result.StdErr, "contained diagnostic");
        if (expectedExitCode == 124)
        {
            StringAssert.Contains(result.StdErr, "before the approved host CLI action");
        }
        else if (expectedExitCode == 2)
        {
            StringAssert.Contains(result.StdErr, "refused the host CLI request");
            Assert.AreEqual(string.Empty, result.StdOut);
        }
    }

    [TestMethod]
    public void PruningRequiresOwnershipAndNeverRunsInsideTheCatalogue()
    {
        var root = Directory.CreateDirectory(Path.Combine(_root, "runs")).FullName;
        var package = Directory.CreateDirectory(Path.Combine(root, "mxc-" + Guid.NewGuid().ToString("N")));
        var entry = Path.Combine(package.FullName, "main.ps1");
        File.WriteAllText(entry, "# user script");
        var owned = MxcProcessRunner.CreateOwnedRunDirectory(root);
        Directory.SetLastWriteTimeUtc(package.FullName, DateTime.UtcNow.AddDays(-2));
        Directory.SetLastWriteTimeUtc(owned, DateTime.UtcNow.AddDays(-2));

        Assert.ThrowsExactly<InvalidOperationException>(() => MxcProcessRunner.CreateRunDirectory(new() { ScriptsRoot = root }, root));
        Assert.IsTrue(Directory.Exists(owned));
        MxcProcessRunner.CreateRunDirectory(new() { ScriptsRoot = Path.Combine(_root, "catalogue") }, root);
        Assert.IsFalse(Directory.Exists(owned));
        Assert.AreEqual("# user script", File.ReadAllText(entry));
    }

    [TestMethod]
    public void Successful_Run_Preserves_NonEmpty_Workspace_Output()
    {
        var scriptsRoot = Path.Combine(_root, "scripts");
        var scriptDirectory = Path.Combine(scriptsRoot);
        var runDirectory = Path.Combine(_root, "runs", "mxc-test");
        Directory.CreateDirectory(scriptDirectory);

        var launcher = new OutputCreatingLauncher();
        var context = new ProcessExecutionContext
        {
            ScriptId = "demo",
            ScriptDirectory = scriptDirectory,
            ScriptsRoot = scriptsRoot,
        };

        var result = MxcProcessRunner.Run(
            new ProcessStartInfo { FileName = "cmd.exe" },
            context,
            MxcPolicyResolver.Resolve(new MxcSettings()),
            new MxcSettings(),
            launcher: launcher,
            executorResolver: _ => "wxc-exec.exe",
            runDirectoryFactory: () => runDirectory);

        Assert.AreEqual(0, result.ExitCode);
        Assert.IsTrue(File.Exists(result.StdOut));
        Assert.IsFalse(File.Exists(Path.Combine(runDirectory, "mxc-config.json")));
    }

    private static bool IsSameOrChild(string root, string candidate)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(candidate));
        return relative == "." ||
            (!Path.IsPathRooted(relative) &&
             !relative.Equals("..", StringComparison.Ordinal) &&
             !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static MxcPlatformSupportResult SupportedPlatform() =>
        new()
        {
            Status = MxcSupportStatus.Supported,
            Reason = "supported test host",
            WindowsBuild = MxcPlatformSupport.MinimumWindowsBuild,
            Tier = "test",
        };

    private sealed class RecordingLauncher(Action onRun) : IProcessLauncher
    {
        public ProcessRunResult Run(ProcessStartInfo startInfo, string? standardInput, int timeoutMs)
        {
            onRun();
            return new ProcessRunResult(0, string.Empty, string.Empty);
        }
    }

    private sealed class ResultLauncher(int exitCode, int delayMs) : IProcessLauncher
    {
        public ProcessRunResult Run(ProcessStartInfo startInfo, string? standardInput, int timeoutMs)
        {
            Thread.Sleep(delayMs);
            return new ProcessRunResult(exitCode, "not-a-request", "contained diagnostic\n");
        }
    }

    private sealed class OutputCreatingLauncher : IProcessLauncher
    {
        public ProcessRunResult Run(ProcessStartInfo startInfo, string? standardInput, int timeoutMs)
        {
            using var config = JsonDocument.Parse(File.ReadAllText(startInfo.ArgumentList[0]));
            var workspace = config.RootElement.GetProperty("process").GetProperty("cwd").GetString()!;
            var outputPath = Path.Combine(workspace, "output.txt");
            File.WriteAllText(outputPath, "result");
            return new ProcessRunResult(0, outputPath, string.Empty);
        }
    }
}
