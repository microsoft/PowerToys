// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PowerScripts.Core.Cli;
using PowerScripts.Core.Execution;
using PowerScripts.Core.Manifest;

namespace PowerScripts.Core.Security;

/// <summary>A single-use terminal request, not an unrestricted host RPC or subprocess escape.</summary>
internal sealed class HostActionInvocation
{
    internal const string EnvironmentVariable = "POWERSCRIPTS_HOST_ACTION_REQUEST";
    internal const int MaximumRequestBytes = 16384;
    internal static readonly string[] Actions =
        ["notify", "show-dialog", "launch-application", "open-file", "open-url", "registry-read", "registry-write"];

    internal const string PowerShellHelper = """
        function Invoke-PowerToysHostAction {
            param([Parameter(Mandatory)][string]$Action, [hashtable]$Data = @{})
            if (!$env:POWERSCRIPTS_HOST_ACTION_REQUEST) { throw 'This script has no approved host-action request.' }
            $json = @{ protocolVersion = 1; token = $env:POWERSCRIPTS_HOST_ACTION_REQUEST; action = $Action; data = $Data } | ConvertTo-Json -Compress -Depth 8
            [Console]::Out.WriteLine($json)
            exit 0
        }
        """;

    internal const string PythonBootstrap = """
        import json, os, runpy, sys, types
        def invoke(action, **data):
            token = os.environ.get('POWERSCRIPTS_HOST_ACTION_REQUEST')
            if not token:
                raise RuntimeError('This script has no approved host-action request.')
            print(json.dumps(dict(protocolVersion=1, token=token, action=action, data=data)), flush=True)
            raise SystemExit(0)
        helper = types.ModuleType('powertoys_host')
        helper.invoke = invoke
        sys.modules['powertoys_host'] = helper
        entry = sys.argv[1]
        sys.argv = sys.argv[1:]
        sys.path.insert(0, os.path.dirname(os.path.abspath(entry)))
        runpy.run_path(entry, run_name='__main__')
        """;

    private readonly PowerScriptManifest _manifest;
    private bool _used;

    private HostActionInvocation(PowerScriptManifest manifest)
    {
        _manifest = manifest;
    }

    internal string Token { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    internal static IEnumerable<string> Validate(PowerScriptManifest manifest)
    {
        if (manifest.HostActions is null)
        {
            return Array.Empty<string>();
        }

        return manifest.HostActions.Count is < 1 or > 7 ||
               manifest.HostActions.Distinct(StringComparer.Ordinal).Count() != manifest.HostActions.Count ||
               manifest.HostActions.Any(action => !Actions.Contains(action, StringComparer.Ordinal)) ||
               !manifest.Capabilities.Contains("hostActions", StringComparer.Ordinal) ||
               manifest.Execute is not null || manifest.HostCli is not null ||
               manifest.Runtime is not (ScriptRuntime.PowerShell or ScriptRuntime.Python) ||
               manifest.OutputFormat is not (PowerScriptDataFormat.None or PowerScriptDataFormat.Text)
            ? new[] { "hostActions requires known, unique action IDs, the hostActions capability, a built-in PowerShell/Python runtime, and none/text output; it cannot be combined with custom execution or hostCli." }
            : Array.Empty<string>();
    }

    internal static HostActionInvocation? Create(PowerScriptManifest manifest)
    {
        if (manifest.HostActions is null)
        {
            return null;
        }

        if (Validate(manifest).FirstOrDefault() is { } error)
        {
            throw new InvalidDataException(error);
        }

        return new HostActionInvocation(manifest);
    }

    internal JsonElement ValidateRequest(string json)
    {
        if (_used)
        {
            throw new InvalidDataException("The host-action request has already been consumed.");
        }

        _used = true;
        if (Encoding.UTF8.GetByteCount(json) > MaximumRequestBytes)
        {
            throw new InvalidDataException("The host-action request exceeds 16 KiB.");
        }

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement;
        CliActionProvider.CheckDuplicateProperties(root);
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 4 ||
            !root.TryGetProperty("protocolVersion", out var version) || !version.TryGetInt32(out var protocol) || protocol != 1 ||
            !root.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String || token.GetString() != Token ||
            !root.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
            !_manifest.HostActions!.Contains(action.GetString()!, StringComparer.Ordinal) ||
            !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The terminal request does not match this execution's approved host action.");
        }

        return root.Clone();
    }

    internal ProcessRunResult Run(string json, string workspace, int timeoutMs, IProcessLauncher? launcher = null)
    {
        try
        {
            var request = ValidateRequest(json);
            var settings = MxcSettings.Load();
            HostActionPolicy.Authorize(request, MxcPolicyResolver.Resolve(settings).Access, string.IsNullOrWhiteSpace(_manifest.ScriptsRoot) ? _manifest.FolderPath : _manifest.ScriptsRoot);
            var worker = Path.Combine(AppContext.BaseDirectory, "PowerScripts.Host.exe");
            if (!File.Exists(worker))
            {
                throw new InvalidDataException("The trusted PowerScripts host-action worker is missing.");
            }

            using var imageLease = new FileStream(worker, FileMode.Open, FileAccess.Read, FileShare.Read);
            var start = new ProcessStartInfo(worker)
            {
                WorkingDirectory = AppContext.BaseDirectory,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            start.ArgumentList.Add("host-action-worker");
            var payload = JsonSerializer.Serialize(new
            {
                action = request.GetProperty("action").GetString(),
                data = request.GetProperty("data"),
                scriptsRoot = string.IsNullOrWhiteSpace(_manifest.ScriptsRoot) ? _manifest.FolderPath : _manifest.ScriptsRoot,
            });
            var result = (launcher ?? ProcessRunner.SecureLauncher).Run(start, payload, timeoutMs);
            if (result.ExitCode == 0 && _manifest.Runtime == ScriptRuntime.Python &&
                _manifest.OutputFormat == PowerScriptDataFormat.Text)
            {
                result = result with { StdOut = JsonSerializer.Serialize(new { text = result.StdOut }) };
            }

            return result;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new ProcessRunResult(2, string.Empty, $"PowerScripts refused the host action: {error.Message}");
        }
    }
}
