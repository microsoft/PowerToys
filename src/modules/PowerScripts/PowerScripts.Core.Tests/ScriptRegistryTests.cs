// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Registry;

namespace PowerScripts.Core.Tests;

[TestClass]
public class ScriptRegistryTests
{
    private const string ScriptRegistryTestsScript = """
            # @powerscript.id legacy
            # @powerscript.name Legacy
            Write-Output 'not registered'
            """;

    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "powerscripts-tests-" + Guid.NewGuid().ToString("N"));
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

    private void WriteScript(
        string fileName,
        object? metadata = null,
        string? id = null,
        string? title = null,
        string[]? extensions = null,
        int minimum = 1,
        int? maximum = null)
    {
        var entry = Path.Combine(_root, fileName + ".ps1");
        File.WriteAllText(entry, "# noop\n");
        var descriptor = TestTool.Descriptor(extensions is null ? "none" : "files", name: id ?? fileName);
        descriptor["title"] = title ?? fileName;
        descriptor["x-powerscript"] = JsonSerializer.SerializeToNode(metadata ?? new { });
        if (extensions is not null)
        {
            var files = descriptor["inputSchema"]!["properties"]!["files"]!;
            files["minItems"] = minimum;
            if (maximum.HasValue)
            {
                files["maxItems"] = maximum.Value;
            }

            files["items"]!["x-powerscript"] = new JsonObject { ["extensions"] = JsonSerializer.SerializeToNode(extensions) };
        }

        File.WriteAllText(entry + ".tool.json", descriptor.ToJsonString());
    }

    [TestMethod]
    public void Load_Skips_Invalid_And_Records_Error()
    {
        WriteScript("good");

        WriteScript("bad");
        File.WriteAllText(Path.Combine(_root, "bad.ps1.tool.json"), """{ "title": "Bad" }""");

        var registry = new ScriptRegistry(_root);
        registry.Load();

        Assert.AreEqual(1, registry.Scripts.Count);
        Assert.AreEqual("good", registry.Scripts[0].Id);
        Assert.AreEqual(1, registry.Errors.Count);
    }

    [TestMethod]
    public void Load_SkipsUnavailableChildButReportsUnavailableRoot()
    {
        WriteScript("good");
        var target = Path.Combine(_root, "target");
        var child = Path.Combine(_root, "offline");
        Directory.CreateDirectory(target);
        if (OperatingSystem.IsWindows())
        {
            // Directory junctions, unlike Windows symbolic links, do not require elevation.
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /j offline target")
            {
                WorkingDirectory = _root,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            process.WaitForExit();
            Assert.AreEqual(0, process.ExitCode);
        }
        else
        {
            Directory.CreateSymbolicLink(child, target);
        }

        Directory.Delete(target);
        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual("good", registry.Scripts.Single().Id);
        if (OperatingSystem.IsWindows())
        {
            // Windows still enumerates the dangling junction as a directory.
            Assert.AreEqual(child, registry.Errors.Single().FolderPath);
        }

        Assert.ThrowsException<DirectoryNotFoundException>(() => new ScriptRegistry(target).Load());
    }

    [TestMethod]
    public void Load_ResolvesPackageRelativeIcon()
    {
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        File.WriteAllBytes(
            Path.Combine(_root, "assets", "script icon.ico"),
            Convert.FromBase64String("AAABAAEAAQEAAAEAIAAwAAAAFgAAACgAAAABAAAAAgAAAAEAIAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAD///8AAAAAAA=="));
        WriteScript("icon", new { icon = @"assets\script icon.ico" });

        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual(Path.Combine(_root, "assets", "script icon.ico"), registry.Get("icon")!.IconPath);
        Assert.AreEqual(0, registry.Errors.Count);
    }

    [DataTestMethod]
    [DataRow(1048576, true)]
    [DataRow(1048577, false)]
    public void Load_EnforcesIconSizeLimitWithoutDroppingTheScript(int size, bool accepted)
    {
        var bytes = new byte[size];
        Convert.FromBase64String(
            "AAABAAEAAQEAAAEAIAAwAAAAFgAAACgAAAABAAAAAgAAAAEAIAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAD///8AAAAAAA==")
            .CopyTo(bytes, 0);
        File.WriteAllBytes(Path.Combine(_root, "script.ico"), bytes);
        WriteScript("icon", new { icon = "script.ico" });
        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual(1, registry.Scripts.Count);
        Assert.AreEqual(accepted, registry.Get("icon")!.IconPath is not null);
        Assert.AreEqual(accepted ? 0 : 1, registry.Errors.Count);
    }

    [DataTestMethod]
    [DataRow(@"..\outside.ico")]
    [DataRow(@"C:\outside.ico")]
    [DataRow(@"\\server\share\icon.ico")]
    [DataRow("https://example.com/icon.ico")]
    [DataRow("missing.ico")]
    [DataRow("script.png")]
    [DataRow("invalid.ico")]
    public void Load_InvalidOptionalIconKeepsScriptAndSurfacesWarning(string icon)
    {
        File.WriteAllText(Path.Combine(_root, "invalid.ico"), "not an icon");
        WriteScript("icon", new { icon });

        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual(1, registry.Scripts.Count);
        Assert.IsNull(registry.Get("icon")!.IconPath);
        Assert.IsFalse(string.IsNullOrEmpty(registry.Get("icon")!.IconWarning));
        Assert.AreEqual(1, registry.Errors.Count);
    }

    [TestMethod]
    public void Load_Allows_IdDecoupledFromFileName()
    {
        // The file name differs from the id; the script is still loaded and keyed by its id.
        WriteScript("some-file", id: "portable.id", title: "Portable");

        var registry = new ScriptRegistry(_root);
        registry.Load();

        Assert.AreEqual(1, registry.Scripts.Count);
        Assert.AreEqual("portable.id", registry.Scripts[0].Id);
        Assert.AreEqual(0, registry.Errors.Count);
        Assert.IsNotNull(registry.Get("portable.id"));
    }

    [TestMethod]
    public void Load_Rejects_DuplicateIds()
    {
        WriteScript("file-a", id: "dup", title: "First");
        WriteScript("file-b", id: "dup", title: "Second");

        var registry = new ScriptRegistry(_root);
        registry.Load();

        // Neither source may inherit the other's bindings or approvals through scan order.
        Assert.AreEqual(0, registry.Scripts.Count);
        Assert.AreEqual(2, registry.UnconfiguredScripts.Count);
        Assert.AreEqual(2, registry.Errors.Count);
        Assert.IsTrue(registry.Errors[0].Message.Contains("duplicate id"));
    }

    [TestMethod]
    public void FileScriptsFor_Matches_Extension_And_Wildcard()
    {
        WriteScript("png-only", extensions: (string[])[".png"]);
        WriteScript("any-file", extensions: (string[])["*"]);

        var registry = new ScriptRegistry(_root);
        registry.Load();

        var forPng = registry.FileScriptsFor(".PNG").Select(s => s.Id).OrderBy(x => x).ToList();
        CollectionAssert.AreEqual((string[])["any-file", "png-only"], forPng);

        var forTxt = registry.FileScriptsFor(".txt").Select(s => s.Id).ToList();
        CollectionAssert.AreEqual((string[])["any-file"], forTxt);
    }

    [TestMethod]
    public void FileScriptsForSelection_Respects_MinMax_And_MixedExtensions()
    {
        WriteScript("single-png", extensions: (string[])[".png"], maximum: 1);

        var registry = new ScriptRegistry(_root);
        registry.Load();

        // Two files exceeds maxFiles=1.
        Assert.AreEqual(0, registry.FileScriptsForSelection((string[])["a.png", "b.png"]).Count());

        // One file is fine.
        Assert.AreEqual(1, registry.FileScriptsForSelection((string[])["a.png"]).Count());

        // Mixed extensions: not all match .png.
        Assert.AreEqual(0, registry.FileScriptsForSelection((string[])["a.txt"]).Count());
    }

    [TestMethod]
    public void SystemScripts_ExcludesFileScripts()
    {
        WriteScript("sys");
        WriteScript("file", extensions: (string[])["*"]);

        var registry = new ScriptRegistry(_root);
        registry.Load();

        // "System" is now derived: any script whose resolved input shape is not files.
        var system = registry.SystemScripts.Select(s => s.Id).ToList();
        CollectionAssert.AreEqual((string[])["sys"], system);
    }

    [TestMethod]
    public void Load_IgnoresInlineMetadataWithoutADescriptor()
    {
        File.WriteAllText(Path.Combine(_root, "legacy.ps1"), ScriptRegistryTestsScript);
        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual(0, registry.Scripts.Count);
        Assert.AreEqual(0, registry.Errors.Count);
    }

    [TestMethod]
    public void Load_EmptyRoot_YieldsNoScripts()
    {
        var registry = new ScriptRegistry(_root);
        registry.Load();
        Assert.AreEqual(0, registry.Scripts.Count);
        Assert.AreEqual(0, registry.Errors.Count);
    }
}
