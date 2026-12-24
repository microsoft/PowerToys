// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Client;
using PowerScripts.Core.Execution;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Security;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core.Tests;

[TestClass]
public class SandboxAccessTests
{
    private static readonly string[] RegistryScope = { @"HKCU\Software\Example" };
    private static readonly JsonSerializerOptions AccessJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private string _root = string.Empty;
    private ISettingsStore _previousStore = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "powerscripts-access-" + Guid.NewGuid().ToString("N"));
        foreach (var name in new[] { "scripts", "workspace", "data", "state" })
        {
            Directory.CreateDirectory(Path.Combine(_root, name));
        }

        _previousStore = SettingsStore.Current;
        SettingsStore.Current = new FileSettingsStore(Path.Combine(_root, "state"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        SettingsStore.Current = _previousStore;
        Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    public void Unaccepted_Grants_Are_Removed_Without_Removing_Blocks()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(Path.Combine(_root, "data"));
        access.Filesystem.BlockedPaths.Add(Path.Combine(_root, "data"));
        access.Desktop.AllowDialogs = true;
        var effective = MxcPolicyResolver.Resolve(new MxcSettings { Access = access });
        Assert.IsFalse(effective.Access.HasGrants);
        Assert.AreEqual(1, effective.Access.Filesystem.BlockedPaths.Count);
    }

    [TestMethod]
    public void Broad_Parent_Write_Grant_Preserves_Protected_Script_And_Settings_Paths()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(_root);
        using var config = Configuration(access, filesystemOff: true);
        var paths = config.RootElement.GetProperty("filesystem").GetProperty("readonlyPaths").EnumerateArray().Select(path => path.GetString()).ToArray();
        CollectionAssert.Contains(paths, Path.Combine(_root, "scripts"));
        CollectionAssert.Contains(paths, Path.Combine(_root, "state"));
        CollectionAssert.Contains(paths, Path.GetFullPath(AppContext.BaseDirectory));
    }

    [TestMethod]
    [DataRow("scripts")]
    [DataRow("state")]
    public void Direct_Protected_Write_Grants_Are_Refused(string name)
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(Path.Combine(_root, name));
        Assert.ThrowsExactly<InvalidDataException>(() => Configuration(access));
    }

    [TestMethod]
    public void Explicit_Writable_Input_Is_Not_Also_Granted_Readonly()
    {
        var input = Path.Combine(_root, "data", "selected.txt");
        File.WriteAllText(input, "selected");
        using var baseline = Configuration(new SandboxAccessSettings(), input: input);
        Assert.IsTrue(baseline.RootElement.GetProperty("filesystem").GetProperty("readonlyPaths").EnumerateArray().Any(path => path.GetString() == input));
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(Path.Combine(_root, "data"));
        using var writable = Configuration(access, input: input);
        Assert.IsFalse(writable.RootElement.GetProperty("filesystem").GetProperty("readonlyPaths").EnumerateArray().Any(path => path.GetString() == input));
    }

    [TestMethod]
    public void Read_Block_Of_Protected_Folder_And_Conflicting_Write_Block_Are_Refused()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.BlockedPaths.Add(Path.Combine(_root, "scripts"));
        Assert.ThrowsExactly<InvalidDataException>(() => Configuration(access));
        access.Filesystem.BlockedPaths.Clear();
        access.Filesystem.WriteBlockedPaths.Add(Path.Combine(_root, "data"));
        access.Filesystem.ReadWritePaths.Add(Path.Combine(_root, "data"));
        Assert.ThrowsExactly<InvalidDataException>(() => Configuration(access));
    }

    [TestMethod]
    [DataRow("write-protected")]
    [DataRow("read-protected")]
    [DataRow("write-blocked")]
    public void Save_Rejects_Known_Filesystem_Conflicts(string conflict)
    {
        var access = new SandboxAccessSettings();
        var scripts = Path.Combine(_root, "scripts");
        switch (conflict)
        {
            case "write-protected":
                access.Filesystem.ReadWritePaths.Add(scripts);
                break;
            case "read-protected":
                access.Filesystem.BlockedPaths.Add(_root);
                break;
            case "write-blocked":
                access.Filesystem.ReadWritePaths.Add(Path.Combine(_root, "data"));
                access.Filesystem.WriteBlockedPaths.Add(_root);
                break;
        }

        Assert.ThrowsExactly<InvalidDataException>(() => MxcProcessRunner.ValidateAccessSettings(access, scripts));
    }

    [TestMethod]
    public void Save_Allows_Writable_Parents_With_Narrower_Protected_Or_Blocked_Children()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(_root);
        access.Filesystem.WriteBlockedPaths.Add(Path.Combine(_root, "data"));

        MxcProcessRunner.ValidateAccessSettings(access, Path.Combine(_root, "scripts"));
        using var config = Configuration(access);
        Assert.IsTrue(config.RootElement.GetProperty("filesystem").GetProperty("readonlyPaths").EnumerateArray()
            .Any(path => path.GetString() == Path.Combine(_root, "data")));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WriteBlockCannotCreateAReadGrant(bool filesystemOff)
    {
        var access = new SandboxAccessSettings();
        var data = Path.Combine(_root, "data");
        access.Filesystem.WriteBlockedPaths.Add(data);
        access.Filesystem.ReadOnlyPaths.Add(Directory.CreateDirectory(data + "-public").FullName);
        Assert.ThrowsExactly<InvalidDataException>(() => Configuration(access, filesystemOff: filesystemOff));
    }

    [TestMethod]
    public void StrippedWriteGrantCannotAuthorizeARetainedWriteBlock()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(_root);
        access.Filesystem.WriteBlockedPaths.Add(Path.Combine(_root, "data"));
        Assert.ThrowsExactly<InvalidDataException>(() => Configuration(access, riskAccepted: false));
    }

    [TestMethod]
    [DataRow(@"..\data")]
    [DataRow(@"\\server\share")]
    [DataRow(@"C:\data\file.txt:stream")]
    [DataRow(@"C:\data\*")]
    public void Unsafe_Path_Forms_Are_Refused(string path) =>
        Assert.ThrowsExactly<InvalidDataException>(() => SandboxAccessPolicy.NormalizePath(path));

    [TestMethod]
    public void Path_And_Registry_Scopes_Are_Boundary_Safe()
    {
        Assert.IsTrue(SandboxAccessPolicy.IsSameOrChild(@"C:\data\child", @"C:\data"));
        Assert.IsFalse(SandboxAccessPolicy.IsSameOrChild(@"C:\database", @"C:\data"));
        Assert.IsTrue(SandboxAccessPolicy.MatchesRegistryKey(@"HKCU:\Software\Example\Options", RegistryScope));
        Assert.IsFalse(SandboxAccessPolicy.MatchesRegistryKey(@"HKCU\Software\ExampleOther", RegistryScope));
        Assert.ThrowsExactly<InvalidDataException>(() => SandboxAccessPolicy.NormalizeRegistryKey(@"HKCU\Software"));
    }

    [TestMethod]
    public void Basic_Network_Policy_Is_Explicit_Without_Endpoint_Filtering()
    {
        var access = new SandboxAccessSettings();
        using var config = Configuration(access, networkOff: true);
        var network = config.RootElement.GetProperty("network");
        var egress = network.GetProperty("egress");
        Assert.AreEqual("allow", egress.GetProperty("default").GetString());
        Assert.IsFalse(egress.TryGetProperty("allow", out _));
        Assert.IsFalse(egress.TryGetProperty("deny", out _));
        Assert.AreEqual("deny", network.GetProperty("ingress").GetProperty("hostLoopback").GetString());
        using var blocked = Configuration(access);
        Assert.AreEqual("deny", blocked.RootElement.GetProperty("network").GetProperty("egress").GetProperty("default").GetString());
    }

    [TestMethod]
    public void Advanced_DriveRoot_Grant_Is_Refused_Rather_Than_Treated_As_Recursive()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.ReadWritePaths.Add(@"C:\");
        Assert.ThrowsExactly<InvalidDataException>(() => SandboxAccessPolicy.Validate(access));
    }

    [TestMethod]
    public void Window_And_Input_Exceptions_Do_Not_Open_Clipboard_Or_System_Settings()
    {
        var access = new SandboxAccessSettings();
        access.Desktop.AllowWindowInteraction = true;
        using var config = Configuration(access);
        var ui = config.RootElement.GetProperty("processContainer").GetProperty("ui");
        Assert.AreEqual("desktop", ui.GetProperty("isolation").GetString());
        Assert.AreEqual("none", config.RootElement.GetProperty("ui").GetProperty("clipboard").GetString());
        Assert.AreEqual("none", ui.GetProperty("systemSettings").GetString());
        Assert.IsFalse(config.RootElement.GetProperty("ui").GetProperty("injection").GetBoolean());
    }

    [TestMethod]
    public void Managed_Linux_Refuses_Advanced_Lists()
    {
        var access = new SandboxAccessSettings();
        access.Filesystem.BlockedPaths.Add(Path.Combine(_root, "data"));
        Assert.IsNotNull(MxcLinuxProcessRunner.GetPolicyError(MxcPolicyResolver.Resolve(new MxcSettings { Access = access })));
    }

    [TestMethod]
    public void Removed_Endpoint_Settings_Cannot_Grant_Access_Or_Block_Managed_Linux()
    {
        var access = JsonSerializer.Deserialize<SandboxAccessSettings>(
            """{"network":{"allowedEndpoints":["192.0.2.0/24 tcp 443"],"blockedEndpoints":["203.0.113.0/24"]}}""",
            AccessJsonOptions)!;
        Assert.IsFalse(access.HasGrants);
        Assert.IsNull(MxcLinuxProcessRunner.GetPolicyError(MxcPolicyResolver.Resolve(new MxcSettings { Access = access })));
        Assert.IsFalse(JsonSerializer.Serialize(access).Contains("Endpoints", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Host_Action_Requires_Declared_Action_Fresh_Token_And_No_Replay()
    {
        var invocation = HostActionInvocation.Create(Manifest())!;
        var request = JsonSerializer.Serialize(new { protocolVersion = 1, token = invocation.Token, action = "notify", data = new { title = "Done", message = "Test" } });
        invocation.ValidateRequest(request);
        Assert.ThrowsExactly<InvalidDataException>(() => invocation.ValidateRequest(request));
        var other = HostActionInvocation.Create(Manifest())!;
        Assert.ThrowsExactly<InvalidDataException>(() => other.ValidateRequest(request));
        var wrongAction = HostActionInvocation.Create(Manifest())!;
        Assert.ThrowsExactly<InvalidDataException>(() => wrongAction.ValidateRequest(
            JsonSerializer.Serialize(new { protocolVersion = 1, token = wrongAction.Token, action = "show-dialog", data = new { title = "Done", message = "Test" } })));
    }

    [TestMethod]
    [DataRow("Registry value\n\"quoted\"")]
    [DataRow("{\"text\":\"literal JSON\"}")]
    [DataRow("")]
    public void Python_Host_Action_Text_Is_Unwrapped_Exactly_Once(string text)
    {
        var manifest = Manifest();
        manifest.Runtime = ScriptRuntime.Python;
        manifest.OutputFormat = PowerScriptDataFormat.Text;
        manifest.OutputSchema = new() { Type = "object" };
        var result = new PythonRuntime(new PythonSettings()).RunAndParse(
            manifest,
            new PythonTransformInput(),
            (context, _) =>
            {
            Assert.IsNotNull(context.HostAction);
            return new ProcessRunResult(0, JsonSerializer.Serialize(new { text }), "diagnostic");
            },
            translateResultPaths: false);

        Assert.AreEqual(0, result.ExitCode, result.StdErr);
        Assert.AreEqual(text, result.Text);
        Assert.AreEqual("diagnostic", result.StdErr);
    }

    [TestMethod]
    public void Ordinary_Python_Text_Is_Not_Treated_As_A_Host_Action_Envelope()
    {
        const string text = "{\"text\":\"literal JSON\"}";
        var result = new PythonRuntime(new PythonSettings()).RunAndParse(
            new PowerScriptManifest { OutputFormat = PowerScriptDataFormat.Text, OutputSchema = new() { Type = "object" } },
            new PythonTransformInput(),
            (_, _) => new ProcessRunResult(0, text, string.Empty),
            translateResultPaths: false);

        Assert.AreEqual(0, result.ExitCode, result.StdErr);
        Assert.AreEqual(text, result.Text);
    }

    [TestMethod]
    public void Host_Action_Rejects_Duplicate_Or_Unknown_Data_And_Unaccepted_Permissions()
    {
        var access = new SandboxAccessSettings();
        using var request = JsonDocument.Parse("""{"action":"notify","data":{"title":"Done","message":"Test"}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(request.RootElement, access, _root));
        access.Desktop.AllowNotifications = true;
        HostActionPolicy.Authorize(request.RootElement, access, _root);
        using var duplicate = JsonDocument.Parse("""{"action":"notify","data":{"title":"Done","message":"Test","message":"Other"}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(duplicate.RootElement, access, _root));
        using var extra = JsonDocument.Parse("""{"action":"notify","data":{"title":"Done","message":"Test","executable":"cmd.exe"}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(extra.RootElement, access, _root));
    }

    [TestMethod]
    public void Registry_Action_Enforces_Read_Write_Scopes_And_Value_Types()
    {
        var access = new SandboxAccessSettings();
        access.Desktop.RegistryReadKeys.Add(@"HKCU\Software\Example");
        using var read = JsonDocument.Parse("""{"action":"registry-read","data":{"key":"HKCU\\Software\\Example","name":"Option"}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(read.RootElement, access, _root));
        access.Desktop.AllowRegistryAccess = true;
        HostActionPolicy.Authorize(read.RootElement, access, _root);
        using var write = JsonDocument.Parse("""{"action":"registry-write","data":{"key":"HKCU\\Software\\Example","name":"Option","kind":"dword","value":1}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(write.RootElement, access, _root));
        access.Desktop.RegistryWriteKeys.Add(@"HKCU\Software\Example");
        HostActionPolicy.Authorize(write.RootElement, access, _root);
        using var outside = JsonDocument.Parse("""{"action":"registry-write","data":{"key":"HKCU\\Software\\ExampleOther","name":"Option","kind":"string","value":"data"}}""");
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(outside.RootElement, access, _root));
    }

    [TestMethod]
    public void Application_Action_Rejects_Arbitrary_Arguments_And_Unapproved_Urls()
    {
        var access = new SandboxAccessSettings();
        var application = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        access.Desktop.AllowedApplications.Add(application);
        access.Desktop.AllowedUrlHosts.Add("example.com");
        using var valid = JsonDocument.Parse(JsonSerializer.Serialize(new { action = "open-url", data = new { application, url = "https://example.com/test" } }));
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(valid.RootElement, access, _root));
        access.Desktop.AllowApplicationLaunch = true;
        HostActionPolicy.Authorize(valid.RootElement, access, _root);
        using var otherHost = JsonDocument.Parse(JsonSerializer.Serialize(new { action = "open-url", data = new { application, url = "https://example.com.evil.test/" } }));
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(otherHost.RootElement, access, _root));
        using var command = JsonDocument.Parse(JsonSerializer.Serialize(new { action = "launch-application", data = new { application, arguments = "-command Remove-Item" } }));
        Assert.ThrowsExactly<InvalidDataException>(() => HostActionPolicy.Authorize(command.RootElement, access, _root));
    }

    private PowerScriptManifest Manifest() => new()
    {
        Id = "test",
        FolderPath = Path.Combine(_root, "scripts"),
        ScriptsRoot = Path.Combine(_root, "scripts"),
        Runtime = ScriptRuntime.PowerShell,
        OutputFormat = PowerScriptDataFormat.None,
        Capabilities = new List<string> { "hostActions" },
        HostActions = new List<string> { "notify" },
    };

    private JsonDocument Configuration(SandboxAccessSettings access, bool filesystemOff = false, bool networkOff = false, string? input = null, bool riskAccepted = true)
    {
        var settings = new MxcSettings { RiskAccepted = riskAccepted, Access = access };
        if (filesystemOff)
        {
            settings.DisabledPolicies.Add(MxcPolicies.Filesystem);
        }

        if (networkOff)
        {
            settings.DisabledPolicies.Add(MxcPolicies.Network);
        }

        var target = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { WorkingDirectory = Path.Combine(_root, "scripts") };
        var context = new ProcessExecutionContext
        {
            ScriptDirectory = target.WorkingDirectory,
            ScriptsRoot = target.WorkingDirectory,
            InputPaths = input is null ? Array.Empty<string>() : new[] { input },
        };
        return JsonDocument.Parse(MxcProcessRunner.BuildConfigurationJson(
            target, target.FileName, context, MxcPolicyResolver.Resolve(settings), Path.Combine(_root, "workspace"), 1000));
    }
}
