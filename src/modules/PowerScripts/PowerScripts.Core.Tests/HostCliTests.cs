// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Client;
using PowerScripts.Core;
using PowerScripts.Core.Activity;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Security;
using PowerScripts.Core.Storage;
using PowerScripts.Core.Templates;

namespace PowerScripts.Core.Tests;

/// <summary>
/// Guards the <c>PowerScripts.Host.exe</c> CLI contract that every consuming module (Keyboard
/// Manager, Command Palette, Advanced Paste, the C++ Explorer menu) depends on. These tests spawn the
/// real host against a throw-away scripts folder (<c>--root</c>) and assert the shape of <c>list</c>
/// and its discovery filters, so a change that breaks basic enumeration fails here rather than in a
/// shipped surface. The host is force-built via a build-order ProjectReference, so a missing exe is a
/// hard failure — never a silent skip.
/// </summary>
[TestClass]
public class HostCliTests
{
    private static readonly JsonSerializerOptions EscapedJsonOptions = new() { Encoder = JavaScriptEncoder.Default };
    private static readonly JsonSerializerOptions UnescapedJsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string ActHelloPs1ToolJsonScript = """
            {
              "name": "act_hello",
              "description": "act_hello",
              "inputSchema": {
                "type": "object",
                "properties": {
                  "parameters": {
                    "type": "object",
                    "properties": {
                      "format": {
                        "type": "string",
                        "description": "Output format",
                        "enum": [
                          "short",
                          "long"
                        ],
                        "default": "short"
                      }
                    },
                    "required": [
                      "format"
                    ],
                    "additionalProperties": false
                  }
                },
                "required": [],
                "additionalProperties": false
              },
              "outputSchema": {
                "type": "object",
                "properties": {
                  "text": {
                    "type": "string"
                  }
                },
                "required": [
                  "text"
                ],
                "additionalProperties": false
              }
            }
            """;

    private const string Md2htmlPs1Script = """
            param([string]$Text)
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            $output = Join-Path $env:POWERSCRIPTS_MXC_WORKSPACE 'result.html'
            Set-Content -LiteralPath $output -Value "<p>$Text</p>" -Encoding UTF8
            @{ files = @($output) } | ConvertTo-Json -Compress
            """;

    private const string RecipePyToolJsonScript = """
            {
              "name": "recipe",
              "description": "Explicit Python command",
              "inputSchema": {
                "type": "object",
                "properties": {},
                "required": [],
                "additionalProperties": false
              },
              "x-execute": {
                "command": [
                  "python",
                  "recipe.py"
                ]
              },
              "outputSchema": {
                "type": "object",
                "properties": {
                  "text": {
                    "type": "string"
                  }
                },
                "required": [
                  "text"
                ],
                "additionalProperties": false
              }
            }
            """;

    private const string UnicodeTextPs1Script = """
            param([string]$Text)
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            Write-Output $Text
            """;

    private const string UnicodeFilesPs1Script = """
            param([string[]]$Files)
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            [IO.File]::ReadAllText($Files[0])
            """;

    private static string _hostPath = string.Empty;
    private string _root = string.Empty;

    internal static string IsolatedHostPath => Path.Combine(AppContext.BaseDirectory, "session-host", "SessionHost.exe");

    [TestMethod]
    public void ListingKeepsOtherScriptsWhenAnApprovedEntryIsBusy()
    {
        RunHostOk("trust", "approve", "act_hello", "--root", _root);
        using var busy = File.Open(Path.Combine(_root, "act_hello.ps1"), FileMode.Open, FileAccess.Read, FileShare.None);
        var (exit, stdout, stderr) = RunHost("list", "--json", "--include-disabled", "--root", _root);
        Assert.AreEqual(0, exit, stderr);
        using var list = JsonDocument.Parse(stdout);
        var rows = list.RootElement.EnumerateArray().ToDictionary(row => row.GetProperty("id").GetString()!);
        Assert.IsFalse(rows["act_hello"].GetProperty("trusted").GetBoolean());
        Assert.IsTrue(rows.ContainsKey("wc"));
        StringAssert.Contains(stderr, "act_hello");
    }

    [ClassInitialize]
    public static void ClassInit(TestContext testContext)
    {
        _hostPath = Path.Combine(AppContext.BaseDirectory, "session-host", PowerScriptsProtocol.HostExeName);
        Assert.IsTrue(File.Exists(_hostPath), "The test project must stage the real Host for CLI tests.");
    }

    [TestInitialize]
    public void Init()
    {
        _root = Path.Combine(Path.GetTempPath(), "ps-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        // A system action: consumes nothing, produces text (its stdout).  io = none -> text
        Write("act_hello.ps1", "Write-Output 'hi'");
        Write("act_hello.ps1.tool.json", ActHelloPs1ToolJsonScript);

        Write("py_upper.py", "def uppercase(text):\n    return text.upper()\n");
        Write("py_upper.py.tool.json", "{\"name\": \"py_upper\", \"description\": \"py_upper\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}}");

        // The same PNG file contract applies to clipboard temporary files and Explorer selections.
        Write("py_named.py", "def inspect_files(paths):\n    return '\\n'.join(paths)\n");
        Write("py_named.py.tool.json", "{\"name\": \"py_named\", \"description\": \"py_named\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\", \"x-powerscript\": {\"extensions\": [\".png\"]}}, \"minItems\": 1, \"maxItems\": 1}}, \"required\": [\"files\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}}");

        // Rich HTML is a file output; literal markup would be a text output.
        Write("md2html.ps1", Md2htmlPs1Script);
        Write("md2html.ps1.tool.json", "{\"name\": \"md2html\", \"description\": \"md2html\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}}, \"required\": [\"files\"], \"additionalProperties\": false}}");

        // A file script: acts on selected files (file-driven because it declares extensions).  io = files -> none
        Write("wc.ps1", "param([string]$file)\n(Get-Content $file).Length");
        Write("wc.ps1.tool.json", "{\"name\": \"wc\", \"description\": \"wc\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\", \"x-powerscript\": {\"extensions\": [\".md\"]}}, \"minItems\": 1}}, \"required\": [\"files\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}}");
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
    [DataRow("run")]
    [DataRow("transform")]
    public void ExecutionRequiresConsumerIdentity(string command)
    {
        var (exit, _) = RunHostInProcess(command, "act_hello", "--no-consent", "--root", _root);
        Assert.AreEqual(1, exit);
        (exit, _) = RunHostInProcess(command, "act_hello", "--consumer", "Advanced Paste", "--no-consent", "--root", _root);
        Assert.AreEqual(1, exit);
        (exit, _) = RunHostInProcess(command, "act_hello", "--consumer", "advanced-paste", "command-line", "--no-consent", "--root", _root);
        Assert.AreEqual(1, exit);
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow("run")]
    [DataRow("transform")]
    public void RefusedExecutionIsAttributedWithoutRecordingInput(string command)
    {
        var originalStore = SettingsStore.Current;
        var directory = Directory.CreateDirectory(Path.Combine(_root, "private-settings")).FullName;
        try
        {
            SettingsStore.Current = new FileSettingsStore(directory);
            PowerScriptsPaths.SaveEnabled(true);
            new ConsumerSettings().Set("advanced-paste", true);
            var (exit, _) = RunHostInProcess(
                command,
                "act_hello",
                "--consumer",
                "advanced-paste",
                "--no-consent",
                "--root",
                _root);
            Assert.AreEqual(3, exit);
            var activity = new ActivityStore(directory).List().Single();
            Assert.AreEqual("advanced-paste", activity.ConsumerId);
            Assert.AreEqual("act_hello", activity.ScriptId);
            Assert.AreEqual(ActivityStatus.Failed, activity.Status);
            Assert.AreEqual(3, activity.ExitCode);
            var (listExit, json) = RunHostInProcess("activity", "list");
            Assert.AreEqual(0, listExit);
            StringAssert.Contains(json, "\"consumerId\":\"advanced-paste\"");
            var (clearExit, _) = RunHostInProcess("activity", "clear");
            Assert.AreEqual(0, clearExit);
            Assert.AreEqual(0, new ActivityStore(directory).List().Count);
        }
        finally
        {
            SettingsStore.Current = originalStore;
        }
    }

    [TestMethod]
    [DataRow("linux-container-status")]
    [DataRow("LINUX-CONTAINER-SETUP")]
    public void LinuxEnvironmentCommandsRejectUnexpectedArgumentsBeforePreparation(string command)
    {
        var (exit, _, error) = RunHost(command, "unexpected");
        Assert.AreEqual(1, exit);
        StringAssert.Contains(error, "do not accept arguments");
    }

    [TestMethod]
    [DataRow("""{"python":{"mode":"wsl","wsl":{"containerImage":"--invalid-image"}}}""", "--invalid-image", "linux-container-status")]
    [DataRow("""{"python":{"mode":"wsl"}}""", "", "linux-container-status")]
    [DataRow("""{"python":{"mode":"wsl"}}""", "", "linux-container-setup")]
    [DoNotParallelize]
    public void LinuxEnvironmentCommandsReportTheConfiguredImageAndDoNotFallback(string configuration, string image, string command)
    {
        var previous = SettingsStore.Current;
        var previousError = Console.Error;
        using var error = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            SettingsStore.Current = new FileSettingsStore(Path.Combine(_root, "settings"));
            SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, configuration);
            Console.SetError(error);
            var (exit, stdout) = RunHostInProcess(command);
            if (command == "linux-container-setup")
            {
                Assert.AreEqual(2, exit);
                Assert.AreEqual(string.Empty, stdout);
                StringAssert.Contains(error.ToString(), "image reference");
            }
            else
            {
                Assert.AreEqual(0, exit);
                using var status = JsonDocument.Parse(stdout);
                Assert.IsFalse(status.RootElement.GetProperty("isReady").GetBoolean());
                Assert.AreEqual(image, status.RootElement.GetProperty("image").GetString());
                StringAssert.Contains(status.RootElement.GetProperty("message").GetString()!, "image reference");
            }
        }
        finally
        {
            Console.SetError(previousError);
            SettingsStore.Current = previous;
        }
    }

    [TestMethod]
    [DataRow("WslcListSessionImages failed: HRESULT 0x80370102", "virtualization_unavailable")]
    [DataRow("WSLC image 'python:test' not found locally.", "image_not_cached")]
    [DoNotParallelize]
    public void LinuxPrerequisiteStatusIsNotReadyAndDoesNotOfferRuntimeRecovery(string diagnostic, string expectedStatus)
    {
        var program = Assembly.LoadFrom(Path.ChangeExtension(_hostPath, ".dll")).EntryPoint!.DeclaringType!;
        var writeStatus = program.GetMethod("WriteLinuxStatus", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(writeStatus);
        var previousOutput = Console.Out;
        using var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(output);
            writeStatus.Invoke(null, new object[] { "python:test", new ProcessRunResult(1, diagnostic, string.Empty) });
            using var json = JsonDocument.Parse(output.ToString());
            Assert.IsFalse(json.RootElement.GetProperty("isReady").GetBoolean());
            Assert.IsFalse(json.RootElement.GetProperty("canRecover").GetBoolean());
            Assert.AreEqual(expectedStatus, json.RootElement.GetProperty("status").GetString());
            StringAssert.Contains(json.RootElement.GetProperty("message").GetString()!, diagnostic);
        }
        finally
        {
            Console.SetOut(previousOutput);
        }
    }

    [TestMethod]
    public void CatalogueDistinguishesDescriptorLaunchCommandsFromBuiltInPython()
    {
        Write("recipe.py", "print('custom interpreter')");
        Write("recipe.py.tool.json", RecipePyToolJsonScript);
        using var json = JsonDocument.Parse(RunHostOk("list", "--json", "--include-disabled", "--root", _root));
        var scripts = json.RootElement.EnumerateArray().ToDictionary(row => row.GetProperty("id").GetString()!);
        Assert.IsTrue(scripts["recipe"].GetProperty("hasExplicitExecution").GetBoolean());
        Assert.IsFalse(scripts["recipe"].TryGetProperty("transform", out _));
        Assert.IsFalse(scripts["py_upper"].GetProperty("hasExplicitExecution").GetBoolean());
        Assert.AreEqual(JsonValueKind.Object, scripts["py_upper"].GetProperty("inputSchema").ValueKind);
    }

    [TestMethod]
    public void TemplateConfigurationFlowsFromStdinIntoDiscoverableMetadata()
    {
        var (exit, stdout, error) = RunHostWithInput(
            """{"projectName":"My input files","description":"Configured from the wizard.","fileExtensions":"TXT; *.md"}""",
            "template",
            "create",
            "file-info",
            "--configure",
            "--root",
            _root);
        Assert.AreEqual(0, exit, error);
        using var created = JsonDocument.Parse(stdout);
        var entry = created.RootElement.GetProperty("entryPath").GetString()!;
        var manifest = ToolDescriptorParser.TryParseFile(entry + ".tool.json")!;
        Assert.AreEqual("My input files", manifest.Name);
        CollectionAssert.AreEqual((string[])[".txt", ".md"], manifest.Input!.Extensions);

        var before = Directory.GetDirectories(_root);
        (exit, _, error) = RunHostWithInput(
            """{"projectName":"Invalid","fileExtensions":"../txt"}""",
            "template",
            "create",
            "file-info",
            "--configure",
            "--root",
            _root);
        Assert.AreNotEqual(0, exit);
        StringAssert.Contains(error, "extensions");
        CollectionAssert.AreEquivalent(before, Directory.GetDirectories(_root));
    }

    [TestMethod]
    public void CliScenarioMatrixComesFromTheSameCatalogueAsEditorDiscovery()
    {
        var matrix = RunHostOk("template", "cli-matrix").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(PowerShellCliTemplates.CreateScenarioMatrix(), matrix);
        using var catalogue = JsonDocument.Parse(RunHostOk("template", "cli-list"));
        foreach (var recipe in catalogue.RootElement.EnumerateArray())
        {
            StringAssert.Contains(matrix, "`" + recipe.GetProperty("id").GetString() + "`");
        }
    }

    [TestMethod]
    public void TemplateDiscoveryIncludesOperationSchemasWithoutASeparateCliCatalogueCommand()
    {
        using var document = JsonDocument.Parse(RunHostOk("template", "list"));
        var operation = document.RootElement.EnumerateArray().Single(
            item =>
            item.TryGetProperty("commandId", out var id) && id.GetString() == "filelocksmith.query");
        Assert.AreEqual("powertoys:filelocksmith.query", operation.GetProperty("id").GetString());
        Assert.AreEqual("File Locksmith", operation.GetProperty("group").GetString());
        var path = operation.GetProperty("parameters").EnumerateArray().Single(parameter => parameter.GetProperty("name").GetString() == "path");
        Assert.IsTrue(path.GetProperty("required").GetBoolean());
        Assert.AreEqual("file-path", path.GetProperty("schema").GetProperty("format").GetString());
        Assert.IsTrue(document.RootElement.EnumerateArray().Any(item => item.GetProperty("id").GetString() == "greeting"));
    }

    [TestMethod]
    public void ConfiguredOperationsAreDiscoveredAsOrdinaryUntrustedScriptsWithTheirActualRuntime()
    {
        var (exit, stdout, error) = RunHostWithInput(
            """{"projectName":"Inspect from template","runtime":"powertoys-cli","operation":{"commandId":"filelocksmith.query"}}""",
            "template",
            "create",
            "--configure",
            "--root",
            _root);
        Assert.AreEqual(0, exit, error);
        using var created = JsonDocument.Parse(stdout);
        var entry = created.RootElement.GetProperty("entryPath").GetString()!;
        Assert.AreEqual("action.json", Path.GetFileName(entry));
        using var catalogue = JsonDocument.Parse(RunHostOk("list", "--json", "--include-disabled", "--root", _root));
        var operation = catalogue.RootElement.EnumerateArray().Single(item => item.GetProperty("entryFullPath").GetString() == entry);
        Assert.AreEqual("PowerToysOperation", operation.GetProperty("runtime").GetString());
        Assert.IsFalse(operation.GetProperty("trusted").GetBoolean());
        Assert.AreEqual("none", operation.GetProperty("io").GetProperty("input").GetString());
        Assert.AreEqual("text", operation.GetProperty("io").GetProperty("output").GetString());
        Assert.AreEqual("path", operation.GetProperty("parameters").EnumerateArray().Single().GetProperty("name").GetString());

        var before = Directory.GetDirectories(_root);
        (exit, _, error) = RunHostWithInput(
            """{"projectName":"first","projectName":"second","operation":{"commandId":"filelocksmith.query"}}""",
            "template",
            "create",
            "--configure",
            "--root",
            _root);
        Assert.AreNotEqual(0, exit);
        StringAssert.Contains(error, "duplicate");
        CollectionAssert.AreEquivalent(before, Directory.GetDirectories(_root));
    }

    [TestMethod]
    public void SharedCatalogueRetainsIoFilteringWithoutModuleAudience()
    {
        var all = RunHostOk("list", "--json", "--include-disabled", "--root", _root);
        Assert.AreEqual(5, ParseList(all).Count);
        var text = RunHostOk("list", "--json", "--include-disabled", "--input", "text", "--output", "text", "--root", _root);
        CollectionAssert.AreEqual((string[])["py_upper"], Ids(text));
        text = RunHostOk("list", "--json", "--include-disabled", "--input", "text", "--root", _root);
        CollectionAssert.AreEquivalent((string[])["py_upper", "md2html"], Ids(text));
        foreach (var script in ParseList(all).Values)
        {
            Assert.IsFalse(script.TryGetProperty("consumers", out _));
        }
    }

    [TestMethod]
    [DataRow("Advanced Paste")]
    [DataRow("")]
    public void ConsumerDiscoveryRejectsInvalidIdentity(string consumer)
    {
        var (exit, _, error) = RunHost("list", "--json", "--consumer", consumer, "--root", _root);
        Assert.AreEqual(1, exit);
        StringAssert.Contains(error, "--consumer requires exactly one valid consumer ID");
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow("run", "keyboard-manager")]
    [DataRow("transform", "keyboard-manager")]
    [DataRow("run", "command-palette")]
    [DataRow("transform", "command-palette")]
    public void CentralConsumerDisableFiltersDiscoveryAndRecordsRefusedExistingBindings(string command, string consumer)
    {
        var originalStore = SettingsStore.Current;
        var directory = Directory.CreateDirectory(Path.Combine(_root, "consumer-settings")).FullName;
        try
        {
            SettingsStore.Current = new FileSettingsStore(directory);
            SettingsStore.Current.WriteBlob("config.json", $$"""{"enabled":true,"consumers": {"{{consumer}}":false,"advanced-paste":true} }""");
            var (listExit, json) = RunHostInProcess(
                "list",
                "--json",
                "--consumer",
                consumer,
                "--include-disabled",
                "--include-unconfigured",
                "--root",
                _root);
            Assert.AreEqual(0, listExit);
            Assert.AreEqual(0, ParseList(json).Count);
            var (adminExit, catalogue) = RunHostInProcess("list", "--json", "--include-disabled", "--root", _root);
            Assert.AreEqual(0, adminExit);
            Assert.IsTrue(ParseList(catalogue).Count > 0, "Settings must retain administrative discovery.");

            var (exit, _) = RunHostInProcess(command, "act_hello", "--consumer", consumer, "--no-consent", "--root", _root);
            Assert.AreEqual(4, exit, "A saved binding must be refused before consent or execution.");
            var activity = new ActivityStore(directory).List().Single();
            Assert.AreEqual(consumer, activity.ConsumerId);
            Assert.AreEqual(4, activity.ExitCode);

            var (setExit, _) = RunHostInProcess("consumers", "set", consumer, "on");
            Assert.AreEqual(0, setExit);
            (listExit, json) = RunHostInProcess("list", "--json", "--consumer", consumer, "--include-disabled", "--root", _root);
            Assert.AreEqual(0, listExit);
            Assert.IsTrue(ParseList(json).Count > 0);
            (exit, _) = RunHostInProcess(command, "act_hello", "--consumer", consumer, "--no-consent", "--root", _root);
            Assert.AreEqual(3, exit, "Re-enabling restores the existing ID without bypassing trust.");
        }
        finally
        {
            SettingsStore.Current = originalStore;
        }
    }

    [TestMethod]
    [DoNotParallelize]
    public void ConsumerSettingsSnapshotIsCompatibleWithClientAndAddingCommandPalettePreservesExistingConsumers()
    {
        var originalStore = SettingsStore.Current;
        var directory = Directory.CreateDirectory(Path.Combine(_root, "consumer-settings")).FullName;
        try
        {
            SettingsStore.Current = new FileSettingsStore(directory);
            SettingsStore.Current.WriteBlob("config.json", """{"enabled":true,"consumers":{"keyboard-manager":false,"advanced-paste":true},"custom":"keep"}""");
            var (listExit, json) = RunHostInProcess("consumers", "list");
            Assert.AreEqual(0, listExit);
            Assert.IsTrue(PowerScriptConsumerState.ParseSnapshot(json, PowerScriptConsumer.CommandPalette).IsEnabled);
            Assert.IsTrue(PowerScriptConsumerState.ParseSnapshot(json, PowerScriptConsumer.AdvancedPaste).IsEnabled);
            Assert.IsFalse(PowerScriptConsumerState.ParseSnapshot(json, PowerScriptConsumer.KeyboardManager).IsEnabled);

            var (setExit, savedJson) = RunHostInProcess("consumers", "set", "command-palette", "off");
            Assert.AreEqual(0, setExit);
            Assert.IsFalse(PowerScriptConsumerState.ParseSnapshot(savedJson, PowerScriptConsumer.CommandPalette).IsEnabled);
            Assert.IsTrue(PowerScriptConsumerState.ParseSnapshot(savedJson, PowerScriptConsumer.AdvancedPaste).IsEnabled);
            Assert.IsFalse(PowerScriptConsumerState.ParseSnapshot(savedJson, PowerScriptConsumer.KeyboardManager).IsEnabled);
            using var config = JsonDocument.Parse(SettingsStore.Current.ReadBlob("config.json")!);
            Assert.AreEqual("keep", config.RootElement.GetProperty("custom").GetString());
        }
        finally
        {
            SettingsStore.Current = originalStore;
        }
    }

    [TestMethod]
    public void RemovedScriptSettingsCliIsNotAvailable()
    {
        var (exit, _, error) = RunHost("script-settings", "get", "--root", _root);
        Assert.AreNotEqual(0, exit);
        StringAssert.Contains(error, "Unknown command");
    }

    [TestMethod]
    public void List_Json_ReturnsScripts_WithResolvedIo()
    {
        var (exit, stdout, _) = RunHost("list", "--json", "--include-disabled", "--root", _root);
        Assert.AreEqual(0, exit);

        var byId = ParseList(stdout);
        Assert.AreEqual(5, byId.Count, "expected all five temp scripts to be listed");

        AssertIo(byId, "act_hello", "none", "text");
        AssertIo(byId, "py_upper", "text", "text");
        AssertIo(byId, "py_named", "files", "text");
        AssertIo(byId, "md2html", "text", "files");
        AssertIo(byId, "wc", "files", "none");

        // The system/file "kind" is gone from the contract; consumers derive it from io.input.
        Assert.IsFalse(byId["act_hello"].TryGetProperty("kind", out _), "the 'kind' field must no longer be emitted");
        Assert.IsFalse(byId["act_hello"].TryGetProperty("surfaces", out _), "consumers must filter on the 'io' block");
        Assert.IsFalse(byId["act_hello"].TryGetProperty("promptForParameters", out _), "the Host must not project prompt ownership");
        var parameter = byId["act_hello"].GetProperty("parameters")[0];
        Assert.AreEqual("format", parameter.GetProperty("name").GetString());
        Assert.AreEqual("choice", parameter.GetProperty("type").GetString());
        Assert.IsTrue(parameter.GetProperty("isRequired").GetBoolean());
        Assert.AreEqual("Output format", parameter.GetProperty("description").GetString());
        Assert.AreEqual("short", parameter.GetProperty("default").GetString());
        CollectionAssert.AreEqual(
            (string[])["short", "long"],
            parameter.GetProperty("options").EnumerateArray().Select(value => value.GetString()!).ToArray());
        Assert.AreEqual("Python", byId["py_upper"].GetProperty("runtime").GetString());
        Assert.IsFalse(byId["py_upper"].TryGetProperty("transform", out _));
        Assert.IsFalse(byId["act_hello"].TryGetProperty("mxc", out _));
        Assert.IsFalse(byId["act_hello"].TryGetProperty("hasLocalSettings", out _));
        Assert.AreEqual("string", byId["py_upper"].GetProperty("inputSchema").GetProperty("properties").GetProperty("text").GetProperty("type").GetString());
        Assert.AreEqual("array", byId["py_named"].GetProperty("inputSchema").GetProperty("properties").GetProperty("files").GetProperty("type").GetString());
    }

    [TestMethod]
    [DoNotParallelize]
    public void DisabledConsumerDiscoveryDoesNotResolveTheRegistryRoot()
    {
        var previous = SettingsStore.Current;
        try
        {
            SettingsStore.Current = new FileSettingsStore(Path.Combine(_root, "settings"));
            PowerScriptsPaths.SaveEnabled(true);
            new ConsumerSettings().Set("advanced-paste", false);
            const string invalidRoot = "invalid\0root";
            var (exit, json) = RunHostInProcess("list", "--json", "--consumer", "advanced-paste", "--root", invalidRoot);
            Assert.AreEqual(0, exit);
            Assert.AreEqual("[]", json.Trim());
            Assert.AreEqual(1, RunHostInProcess("list", "--input", "unknown", "--consumer", "advanced-paste", "--root", invalidRoot).Exit);

            new ConsumerSettings().Set("advanced-paste", true);
            Assert.AreEqual(2, RunHostInProcess("list", "--json", "--consumer", "advanced-paste", "--root", invalidRoot).Exit);
        }
        finally
        {
            SettingsStore.Current = previous;
        }
    }

    [TestMethod]
    [DataRow(null, false)]
    [DataRow("Disabled", false)]
    [DataRow("Windows", true)]
    [DataRow("Wsl", true)]
    [DoNotParallelize]
    public void Discovery_RespectsPythonMode_WhileConfigurationCanListAll(string? mode, bool pythonEnabled)
    {
        Write("py_files.py", "def inspect_files(files):\n    pass\n");
        Write("py_files.py.tool.json", "{\"name\": \"py_files\", \"description\": \"py_files\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\", \"x-powerscript\": {\"extensions\": [\".md\"]}}, \"minItems\": 1}}, \"required\": [\"files\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}}");
        var previousStore = SettingsStore.Current;
        try
        {
            SettingsStore.Current = new FileSettingsStore(Path.Combine(_root, "settings"));
            PowerScriptsPaths.SaveEnabled(true);
            if (mode is not null)
            {
                new PythonSettings { Mode = Enum.Parse<PythonRuntimeMode>(mode) }.Save();
            }

            var expected = pythonEnabled
                ? new[] { "act_hello", "md2html", "wc", "py_upper", "py_named", "py_files" }
                : new[] { "act_hello", "md2html", "wc" };
            var (exit, json) = RunHostInProcess("list", "--json", "--root", _root);
            Assert.AreEqual(0, exit);
            CollectionAssert.AreEquivalent(expected, Ids(json));

            (exit, json) = RunHostInProcess("list", "--json", "--input", "text", "--root", _root);
            Assert.AreEqual(0, exit);
            CollectionAssert.AreEquivalent(
                pythonEnabled ? (string[])["md2html", "py_upper"] : (string[])["md2html"],
                Ids(json));

            var (textExit, text) = RunHostInProcess("list", "--root", _root);
            Assert.AreEqual(0, textExit);
            StringAssert.Contains(text, "act_hello");
            if (pythonEnabled)
            {
                StringAssert.Contains(text, "py_upper");
            }
            else
            {
                Assert.IsFalse(text.Contains("py_", StringComparison.Ordinal));
            }

            (exit, json) = RunHostInProcess("list", "--json", "--include-disabled", "--root", _root);
            Assert.AreEqual(0, exit);
            CollectionAssert.AreEquivalent(
                (string[])["act_hello", "md2html", "wc", "py_upper", "py_named", "py_files"],
                Ids(json));
        }
        finally
        {
            SettingsStore.Current = previousStore;
        }
    }

    [TestMethod]
    public void Catalogue_ProjectsResolvedIcons_ToJsonClient()
    {
        var icon = Path.Combine(_root, "script icon.ico");
        File.WriteAllBytes(
            icon,
            Convert.FromBase64String("AAABAAEAAQEAAAEAIAAwAAAAFgAAACgAAAABAAAAAgAAAAEAIAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAD///8AAAAAAA=="));
        Write("wc.ps1.tool.json", "{\"name\": \"wc\", \"description\": \"wc\", \"x-powerscript\": {\"icon\": \"script icon.ico\"}, \"inputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\", \"x-powerscript\": {\"extensions\": [\".md\"]}}, \"minItems\": 1}}, \"required\": [\"files\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}}");
        var json = RunHostOk("list", "--json", "--root", _root);
        Assert.AreEqual(icon, ParseList(json)["wc"].GetProperty("iconPath").GetString());
        Assert.AreEqual(icon, PowerScriptInfo.ParseList(json).Single(script => script.Id == "wc").IconPath);
        Assert.IsNull(PowerScriptInfo.ParseList(json).Single(script => script.Id == "act_hello").IconPath);

        File.Delete(icon);
        json = RunHostOk("list", "--json", "--root", _root);
        var missing = PowerScriptInfo.ParseList(json).Single(script => script.Id == "wc");
        Assert.IsNull(missing.IconPath);
        Assert.IsFalse(string.IsNullOrEmpty(missing.IconWarning));
    }

    [TestMethod]
    public void Host_Bundles_Pinned_Mxc_Without_User_Configuration()
    {
        var hostDirectory = Path.GetDirectoryName(_hostPath)!;
        using var hostStream = File.OpenRead(_hostPath);
        using var hostImage = new PEReader(hostStream);

        // Hashes from the pinned MXC 0.8.0 archive, independent of the machine that built the test payload.
        var arm64 = hostImage.PEHeaders.CoffHeader.Machine == Machine.Arm64;
        foreach (var (name, hash) in new[]
        {
            ("wxc-exec.exe", arm64 ? "DDE1C592270E9A659B01DCCAD70362DA7B99FEC114885FA4D625507AA775A503" : "6049C64723AF1173C3739DC6CD6B2F33F6C021BB2832C4216233CBA7F71AEE9A"),
            ("plm.exe", arm64 ? "F8060C7D463479F6E64DA7F1E082553113CA0A9C1C39347AE513ECA4A0439DFD" : "F0DDECB7A1097E5108A14FCFC609DEA692733D77F9F8E2435B05085B0B7B25F0"),
        })
        {
            var deployed = Path.Combine(hostDirectory, name);
            Assert.IsTrue(File.Exists(deployed), $"The Host is missing its automatic MXC dependency: {name}");
            using var stream = File.OpenRead(deployed);
            Assert.AreEqual(hash, Convert.ToHexString(SHA256.HashData(stream)), $"The bundled {name} differs from the pinned runtime.");
            stream.Position = 0;
            using var image = new PEReader(stream);
            Assert.AreEqual(hostImage.PEHeaders.CoffHeader.Machine, image.PEHeaders.CoffHeader.Machine);
        }

        Assert.IsTrue(File.Exists(Path.Combine(hostDirectory, "Mxc.LICENSE.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(hostDirectory, "Mxc.spdx.json")));
    }

    [TestMethod]
    public void MxcSupport_Json_ReturnsPlatformStatus()
    {
        var (exit, stdout, _) = RunHost("mxc-support", "--json");
        Assert.AreEqual(0, exit);

        using var document = JsonDocument.Parse(stdout);
        var root = document.RootElement;
        Assert.IsTrue(root.GetProperty("isSupported").ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.AreEqual(JsonValueKind.String, root.GetProperty("reason").ValueKind);
        Assert.AreEqual(JsonValueKind.Number, root.GetProperty("windowsBuild").ValueKind);
        Assert.AreEqual(JsonValueKind.Array, root.GetProperty("warnings").ValueKind);
    }

    [TestMethod]
    public void List_NoInput_ReturnsOnlyActions()
    {
        var ids = Ids(RunHostOk("list", "--json", "--no-input", "--root", _root));
        CollectionAssert.AreEquivalent((string[])["act_hello"], ids);
    }

    [TestMethod]
    public void List_InputText_FiltersToTextConsumers()
    {
        var ids = Ids(RunHostOk("list", "--json", "--include-disabled", "--input", "text", "--root", _root));
        CollectionAssert.AreEquivalent((string[])["py_upper", "md2html"], ids);
    }

    [TestMethod]
    public void List_OutputFiles_FiltersToFileProducers()
    {
        var ids = Ids(RunHostOk("list", "--json", "--output", "files", "--root", _root));
        CollectionAssert.AreEquivalent((string[])["md2html"], ids);
    }

    [TestMethod]
    public void List_InputFiles_FiltersToFileScripts()
    {
        var ids = Ids(RunHostOk("list", "--json", "--include-disabled", "--input", "files", "--root", _root));
        CollectionAssert.AreEquivalent((string[])["wc", "py_named"], ids);
    }

    [TestMethod]
    public void ListUsesSchemaIoWithoutAnEntryFunction()
    {
        var byId = ParseList(RunHostOk("list", "--json", "--include-disabled", "--root", _root));
        AssertIo(byId, "py_named", "files", "text");
    }

    [TestMethod]
    public void List_ComposedFilters_Intersect()
    {
        // input text AND output text -> only the python transform, not the file producer.
        var ids = Ids(RunHostOk("list", "--json", "--include-disabled", "--input", "text", "--output", "text", "--root", _root));
        CollectionAssert.AreEquivalent((string[])["py_upper"], ids);
    }

    [TestMethod]
    [DataRow("bogus")]
    [DataRow("html")]
    [DataRow("video")]
    public void List_UnsupportedInputFilter_FailsWithUsageError(string input)
    {
        var (exit, _, stderr) = RunHost("list", "--json", "--input", input, "--root", _root);
        Assert.AreEqual(1, exit, "an unknown --input token must be a usage failure");
        StringAssert.Contains(stderr, "unknown --input");
        StringAssert.Contains(stderr, "none, text, files");
    }

    [TestMethod]
    public void DiagnosticsPreserveUnicodeFromArguments()
    {
        const string option = "unknown-\u4e16\u754c";
        var (exit, _, stderr) = RunHost("list", "--" + option, "--root", _root);
        Assert.AreEqual(1, exit);
        StringAssert.Contains(stderr, option);
    }

    [TestMethod]
    [DataRow("image")]
    [DataRow("audio")]
    public void MediaDiscoveryFiltersUseTheDeclaredSchemas(string category)
    {
        var created = PowerScripts.Core.Templates.ScriptTemplates.Create(
            _root,
            new PowerScripts.Core.Templates.ScriptTemplateOptions("Media discovery", Input: category, Output: category));
        var manifest = ToolDescriptorParser.TryParseFile(created.EntryPath + ".tool.json")!;
        var input = PowerScriptInfo.ParseList(RunHostOk("list", "--json", "--input", category, "--root", _root));
        Assert.AreEqual(1, input.Count);
        Assert.AreEqual(manifest.Id, input[0].Id);
        var output = PowerScriptInfo.ParseList(RunHostOk("list", "--json", "--output", category, "--root", _root));
        Assert.AreEqual(manifest.Id, output.Single().Id);
    }

    [TestMethod]
    [DataRow("bogus")]
    [DataRow("html")]
    [DataRow("video")]
    public void List_UnsupportedOutputFilter_FailsWithUsageError(string output)
    {
        var (exit, _, stderr) = RunHost("list", "--json", "--output", output, "--root", _root);
        Assert.AreEqual(1, exit);
        StringAssert.Contains(stderr, "unknown --output");
        StringAssert.Contains(stderr, "none, text, files");
    }

    [TestMethod]
    [DataRow("a-path.png")]
    [DataRow("{\"image_path\":\"a-path.png\"}")]
    [DataRow("{\"text\":\"a-path.png\"}")]
    [DataRow("{\"text\":\"mixed\",\"file_paths\":[]}")]
    [DataRow("{\"file_paths\":[null]}")]
    public void Transform_FileOutputRejectsLegacyAndMismatchedPayloads(string payload)
    {
        Write("bad-output.ps1", "Write-Output '" + payload + "'");
        Write("bad-output.ps1.tool.json", "{\"name\": \"bad-output\", \"description\": \"bad-output\", \"inputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}}, \"required\": [\"files\"], \"additionalProperties\": false}}");
        var client = new PowerScriptsClient("test-harness", IsolatedHostPath, _root);
        try
        {
            Assert.IsTrue(client.TrustApprove("bad-output"));
            var result = client.TransformAsync(
                "bad-output",
                new PowerScriptTransformInput(),
                noConsent: true)
                .GetAwaiter().GetResult();
            Assert.AreEqual(PowerScriptsProtocol.ExitCode.Error, result.ExitCode);
            StringAssert.Contains(result.StdErr, "Invalid script output");
            Assert.IsNull(result.Text);
            Assert.IsNull(result.FilePaths);
        }
        finally
        {
            client.TrustRevoke("bad-output");
        }
    }

    [TestMethod]
    public void Transform_NoneReturnsNoDataAndPreservesActionDiagnostics()
    {
        Write("no-output.ps1", "Write-Output 'action completed'");
        Write("no-output.ps1.tool.json", "{\"name\": \"no-output\", \"description\": \"no-output\", \"inputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {}, \"required\": [], \"additionalProperties\": false}}");
        var client = new PowerScriptsClient("test-harness", IsolatedHostPath, _root);
        try
        {
            Assert.IsTrue(client.TrustApprove("no-output"));
            var result = client.TransformAsync(
                "no-output",
                new PowerScriptTransformInput(),
                noConsent: true)
                .GetAwaiter().GetResult();
            Assert.IsTrue(result.Succeeded, result.StdErr);
            Assert.IsNull(result.Text);
            Assert.IsNull(result.FilePaths);
            StringAssert.Contains(result.StdErr, "action completed");
        }
        finally
        {
            client.TrustRevoke("no-output");
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Transform_Utf8TextPreservesUnicode(bool escapeUnicode)
    {
        Write("unicode-text.ps1", UnicodeTextPs1Script);
        Write("unicode-text.ps1.tool.json", "{\"name\": \"unicode-text\", \"description\": \"unicode-text\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}}");
        const string text = "\u6D4B\u8BD5 caf\u00E9 \U0001F600";
        var payload = JsonSerializer.Serialize(
            new { text },
            escapeUnicode ? EscapedJsonOptions : UnescapedJsonOptions);
        var client = new PowerScriptsClient("test-harness", IsolatedHostPath, _root);
        try
        {
            Assert.IsTrue(client.TrustApprove("unicode-text"));
            var (exit, stdout, stderr) = RunHostWithInput(payload, "transform", "unicode-text", "--no-consent", "--root", _root);
            Assert.AreEqual(0, exit, stderr);
            using var result = JsonDocument.Parse(stdout);
            Assert.AreEqual(text, result.RootElement.GetProperty("text").GetString()!.TrimEnd('\r', '\n'));
        }
        finally
        {
            client.TrustRevoke("unicode-text");
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Transform_Utf8FilePathsRemainReadable(bool escapeUnicode)
    {
        Write("unicode-files.ps1", UnicodeFilesPs1Script);
        Write("unicode-files.ps1.tool.json", "{\"name\": \"unicode-files\", \"description\": \"unicode-files\", \"inputSchema\": {\"type\": \"object\", \"properties\": {\"files\": {\"type\": \"array\", \"items\": {\"type\": \"string\", \"x-powerscript\": {\"extensions\": [\".txt\"]}}, \"minItems\": 1}}, \"required\": [\"files\"], \"additionalProperties\": false}, \"outputSchema\": {\"type\": \"object\", \"properties\": {\"text\": {\"type\": \"string\"}}, \"required\": [\"text\"], \"additionalProperties\": false}}");
        var path = Path.Combine(_root, "input \u6D4B\u8BD5 \U0001F600.txt");
        const string content = "selected Unicode file";
        File.WriteAllText(path, content);
        var payload = JsonSerializer.Serialize(
            new { files = new[] { path } },
            escapeUnicode ? EscapedJsonOptions : UnescapedJsonOptions);
        var client = new PowerScriptsClient("test-harness", IsolatedHostPath, _root);
        try
        {
            Assert.IsTrue(client.TrustApprove("unicode-files"));
            var (exit, stdout, stderr) = RunHostWithInput(payload, "transform", "unicode-files", "--no-consent", "--root", _root);
            Assert.AreEqual(0, exit, stderr);
            using var result = JsonDocument.Parse(stdout);
            Assert.AreEqual(content, result.RootElement.GetProperty("text").GetString()!.TrimEnd('\r', '\n'));
        }
        finally
        {
            client.TrustRevoke("unicode-files");
        }
    }

    [TestMethod]
    public void List_Text_ShowsIoColumn()
    {
        var (exit, stdout, _) = RunHost("list", "--root", _root);
        Assert.AreEqual(0, exit);
        StringAssert.Contains(stdout, "none->text");
        StringAssert.Contains(stdout, "files->none");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ValidateAccess_Command_Rejects_Protected_Write_Grants_Without_Saving(bool conflict)
    {
        var previousStore = SettingsStore.Current;
        var previousInput = Console.In;
        try
        {
            SettingsStore.Current = new FileSettingsStore(Path.Combine(_root, "settings"));
            var scripts = Path.Combine(_root, "scripts");
            var data = Path.Combine(_root, "data");
            Directory.CreateDirectory(scripts);
            Directory.CreateDirectory(data);
            var configuration = JsonSerializer.Serialize(new { scriptsRoot = scripts });
            SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, configuration);
            Console.SetIn(new StringReader(JsonSerializer.Serialize(new
            {
                filesystem = new { readWritePaths = new[] { conflict ? scripts : data } },
            })));

            var (exit, _) = RunHostInProcess("validate-access");

            Assert.AreEqual(conflict ? 2 : 0, exit);
            Assert.AreEqual(configuration, SettingsStore.Current.ReadBlob(PowerScriptsPaths.ConfigFileName));
        }
        finally
        {
            Console.SetIn(previousInput);
            SettingsStore.Current = previousStore;
        }
    }

    // ---- helpers ----
    private void Write(string name, string body) => File.WriteAllText(Path.Combine(_root, name), body);

    private (int Exit, string StdOut, string StdErr) RunHost(params string[] args) => RunHostWithInput(null, args);

    private (int Exit, string StdOut, string StdErr) RunHostWithInput(string? stdin, params string[] args)
    {
        var psi = new ProcessStartInfo(
            args.Contains("--root") ? IsolatedHostPath : _hostPath)
        {
            RedirectStandardInput = stdin is not null,
            StandardInputEncoding = stdin is null ? null : new UTF8Encoding(false),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        if (args[0] is "run" or "transform")
        {
            psi.ArgumentList.Add("--consumer");
            psi.ArgumentList.Add("test-harness");
        }

        psi.Environment[ModuleState.IgnoreEnabledEnvironmentVariable] = "1";

        using var p = Process.Start(psi)!;
        var result = ProcessPipeCapture.Collect(p, stdin, 15000);
        return (result.ExitCode, result.StdOut, result.StdErr);
    }

    private string RunHostOk(params string[] args)
    {
        var (exit, stdout, stderr) = RunHost(args);
        Assert.AreEqual(0, exit, $"host exited {exit}: {stderr}");
        return stdout;
    }

    private static (int Exit, string StdOut) RunHostInProcess(params string[] args)
    {
        // Keep runtime-policy tests hermetic without adding a production override for security settings.
        var entryPoint = Assembly.LoadFrom(Path.ChangeExtension(_hostPath, ".dll")).EntryPoint;
        Assert.IsNotNull(entryPoint);
        var previousOutput = Console.Out;
        var previousEncoding = Console.OutputEncoding;
        using var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(output);
            var exit = (int)entryPoint.Invoke(null, new object[] { args })!;
            return (exit, output.ToString());
        }
        finally
        {
            Console.OutputEncoding = previousEncoding;
            Console.SetOut(previousOutput);
        }
    }

    private static Dictionary<string, JsonElement> ParseList(string json)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            map[el.GetProperty("id").GetString()!] = el.Clone();
        }

        return map;
    }

    private static string[] Ids(string json) => ParseList(json).Keys.ToArray();

    private static void AssertIo(Dictionary<string, JsonElement> byId, string id, string input, string output)
    {
        Assert.IsTrue(byId.ContainsKey(id), $"missing script '{id}'");
        var io = byId[id].GetProperty("io");
        Assert.AreEqual(input, io.GetProperty("input").GetString(), $"{id} input");
        Assert.AreEqual(output, io.GetProperty("output").GetString(), $"{id} output");
    }
}
