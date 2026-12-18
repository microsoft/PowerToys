// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Core.Execution;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Security;
using PowerScripts.Core.Templates;

namespace PowerScripts.Core.Tests;

[TestClass]
public class WslRuntimeTests
{
    [TestMethod]
    [DataRow(@"\\server\share\script.py")]
    [DataRow(@"\\wsl.localhost\Ubuntu\home\user\script.py")]
    [DataRow(@"\\?\C:\script.py")]
    [DataRow(@"C:script.py")]
    [DataRow(@"C:\script.py:stream")]
    [DataRow("/home/user/script.py")]
    [DataRow("script.py")]
    public void Unsupported_Windows_Paths_Are_Refused_Before_Launch(string path)
    {
        var error = Assert.ThrowsException<NotSupportedException>(() => PythonRuntime.ToWslPath(path));
        StringAssert.Contains(error.Message, "absolute local Windows drive paths");
    }

    [TestMethod]
    [DataRow("/home/user/result.txt")]
    [DataRow("/tmp/result.txt")]
    [DataRow("/mnt/catalogue/result.txt")]
    [DataRow("/mnt/1/result.txt")]
    [DataRow("/mnt/c")]
    [DataRow("result.txt")]
    public void Linux_Only_Or_Ambiguous_File_Outputs_Are_Refused(string path)
    {
        var result = new PythonRuntime(new PythonSettings()).RunAndParse(
            new PowerScriptManifest { OutputFormat = PowerScriptDataFormat.Files },
            new PythonTransformInput(),
            (_, _) => new ProcessRunResult(0, System.Text.Json.JsonSerializer.Serialize(new { files = new[] { path } }), string.Empty),
            translateResultPaths: true);

        Assert.AreEqual(2, result.ExitCode);
        StringAssert.Contains(result.StdErr, "TMPDIR");
        Assert.IsNull(result.FilePaths);
    }

    [TestMethod]
    public void Mounted_Output_Paths_Are_Translated_Before_Schema_Validation()
    {
        var schema = new JsonSchemaObject
        {
            Type = "object",
            Properties = new()
            {
                ["files"] = new()
                {
                    Type = "array",
                    Items = new() { Type = "string", Pattern = @"^C:\\" },
                    MinItems = 1,
                },
            },
            Required = ["files"],
        };
        var result = new PythonRuntime(new PythonSettings()).RunAndParse(
            new PowerScriptManifest { OutputFormat = PowerScriptDataFormat.Files, OutputSchema = schema },
            new PythonTransformInput(),
            (_, _) => new ProcessRunResult(0, """{"files":["/mnt/c/test folder/result.txt"]}""", string.Empty),
            translateResultPaths: true);

        Assert.AreEqual(0, result.ExitCode, result.StdErr);
        Assert.AreEqual(@"C:\test folder\result.txt", result.FilePaths!.Single());
    }

    [TestMethod]
    [TestCategory("WslIntegration")]
    [DataRow(false)]
    [DataRow(true)]
    public void User_Distribution_Receives_Translated_Input_Parameters_And_Returns_Windows_Results(bool fileOutput)
    {
        const string source = """
            import json, os, sys, tempfile
            from pathlib import Path
            request = json.load(sys.stdin)
            text = Path(request['files'][0]).read_text(encoding='utf-8')
            text += Path(request['parameters']['source']).read_text(encoding='utf-8')
            text += request['parameters']['label']
            if 'TMPDIR' in os.environ:
                output = Path(tempfile.mkdtemp()) / 'result.txt'
                output.write_text(text, encoding='utf-8')
                print(json.dumps({'files': [str(output)]}))
            else:
                print(text)
            """;
        var distribution = IntegrationDistribution();
        var root = Path.Combine(Path.GetTempPath(), "powerscripts-wsl-' $literal \u4e16\u754c " + Guid.NewGuid().ToString("N"));
        string? outputDirectory = null;
        try
        {
            var package = ScriptTemplates.Create(
                root,
                new(
                    "WSL fixture",
                    Runtime: "python",
                    Input: "files",
                    Output: fileOutput ? "files" : "text"));
            var descriptorPath = package.EntryPath + ToolDescriptorParser.DescriptorSuffix;
            var descriptor = JsonNode.Parse(File.ReadAllText(descriptorPath))!;
            descriptor["inputSchema"]!["properties"]!["parameters"] = JsonNode.Parse("""
                {"type":"object","properties":{"source":{"type":"string","format":"file-path"},"label":{"type":"string"}},
                 "required":["source","label"],"additionalProperties":false}
                """);
            File.WriteAllText(descriptorPath, descriptor.ToJsonString());
            File.WriteAllText(package.EntryPath, source, new UTF8Encoding(false));
            var primary = Path.Combine(root, "one [input].txt");
            var parameter = Path.Combine(root, "other ' input.txt");
            File.WriteAllText(primary, "primary \u4e16\u754c ", new UTF8Encoding(false));
            File.WriteAllText(parameter, "parameter ", new UTF8Encoding(false));
            var manifest = ToolDescriptorParser.TryParseFile(descriptorPath)!;
            manifest.FolderPath = Path.GetDirectoryName(package.EntryPath)!;
            manifest.ScriptsRoot = root;
            var settings = new PythonSettings { Mode = PythonRuntimeMode.Wsl, TimeoutSeconds = 30 };
            settings.Wsl.Distribution = distribution;
            var result = new PythonRuntime(settings, new MxcSettings { Enabled = false, RiskAccepted = true }).Run(
                manifest,
                new PythonTransformInput
                {
                    FilePaths = [primary],
                    Params = new() { ["source"] = parameter, ["label"] = @"C:\ordinary string" },
                });

            Assert.AreEqual(0, result.ExitCode, result.StdErr);
            const string expected = "primary \u4e16\u754c parameter C:\\ordinary string";
            if (fileOutput)
            {
                Assert.AreEqual(1, result.FilePaths!.Count);
                var output = result.FilePaths[0];
                var candidate = Path.GetDirectoryName(Path.GetDirectoryName(output))!;
                Assert.IsTrue(string.Equals(Path.Combine(Path.GetTempPath(), "PowerScripts"), Path.GetDirectoryName(candidate), StringComparison.OrdinalIgnoreCase));
                var name = Path.GetFileName(candidate);
                Assert.IsTrue(name.StartsWith("mxc-", StringComparison.Ordinal));
                Assert.IsTrue(Guid.TryParseExact(name[4..], "N", out _));
                outputDirectory = candidate;
                Assert.AreEqual(expected, File.ReadAllText(output));
            }
            else
            {
                Assert.AreEqual(expected, result.Text!.TrimEnd('\r', '\n'));
            }
        }
        finally
        {
            if (outputDirectory is not null && Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestMethod]
    [TestCategory("WslIntegration")]
    [DataRow("wslpath() { printf '%s\\n' '/custom/c'; }; ", "Custom automount roots")]
    [DataRow("PATH=/powerscripts-missing-tools; ", "requires python3")]
    public void Unsupported_Distribution_Setup_Fails_Before_Executing_Script(string setup, string diagnostic)
    {
        var distribution = IntegrationDistribution();
        var root = Path.Combine(Path.GetTempPath(), "powerscripts-wsl-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var script = Path.Combine(root, "script.py");
            var marker = Path.Combine(root, "executed");
            File.WriteAllText(script, "from pathlib import Path\nPath(__file__).with_name('executed').touch()\n", new UTF8Encoding(false));
            var start = new ProcessStartInfo("wsl.exe")
            {
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in new[] { "-d", distribution, "--exec", "bash", "-l", "-c", setup + PythonRuntime.BuildWslCommand(script, [], null) })
            {
                start.ArgumentList.Add(argument);
            }

            var result = ProcessRunner.SecureLauncher.Run(start, "{}", 30000);

            Assert.AreEqual(2, result.ExitCode, result.StdErr);
            StringAssert.Contains(result.StdErr, diagnostic);
            Assert.AreEqual(string.Empty, result.StdOut);
            Assert.IsFalse(File.Exists(marker));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string IntegrationDistribution()
    {
        var distribution = Environment.GetEnvironmentVariable("POWERSCRIPTS_TEST_WSL_DISTRO");
        if (string.IsNullOrWhiteSpace(distribution))
        {
            Assert.Inconclusive("Set POWERSCRIPTS_TEST_WSL_DISTRO to opt into user-distribution tests; bash, python3, wslpath, and standard drive mounts are required.");
        }

        return distribution;
    }
}
