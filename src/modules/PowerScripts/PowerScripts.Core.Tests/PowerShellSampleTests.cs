// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PowerScripts.Core.Tests;

[TestClass]
public sealed class PowerShellSampleTests
{
    private static string Samples => Path.Combine(AppContext.BaseDirectory, "samples");

    [TestMethod]
    public async Task MarkdownPreservesBomlessUtf8OnWindowsPowerShell()
    {
        var workspace = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Combine(workspace.FullName, "notes.md");
            const string text = "Caf\u00e9 \u6771\u4eac";
            File.WriteAllText(input, "# " + text, new UTF8Encoding(false));
            var output = await RunSampleAsync(workspace.FullName, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", "convert_md_to_txt.ps1", input]);
            using var result = JsonDocument.Parse(output);
            var path = result.RootElement.GetProperty("files").EnumerateArray().Single().GetString()!;
            Assert.AreEqual(text, File.ReadAllText(path).TrimEnd('\r', '\n'));
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }

    [TestMethod]
    public async Task WordCountRecipeRunsWithRestrictedParentAndReturnsUtf8FileName()
    {
        var workspace = Directory.CreateTempSubdirectory();
        try
        {
            const string name = "\u6771\u4eac notes.txt";
            var input = Path.Combine(workspace.FullName, name);
            File.WriteAllText(input, "one\u3000two");
            using var descriptor = JsonDocument.Parse(File.ReadAllText(Path.Combine(Samples, "word_count.ps1.tool.json")));
            var recipe = descriptor.RootElement.GetProperty("x-execute").GetProperty("command").EnumerateArray().Select(token => token.GetString()!).ToArray();
            Assert.AreEqual("powershell", recipe[0]);
            var output = await RunSampleAsync(workspace.FullName, [.. recipe.Skip(1), input]);
            Assert.AreEqual($"{name}: 2 words", output.TrimEnd('\r', '\n'));
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }

    private static async Task<string> RunSampleAsync(string workspace, string[] arguments)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = Samples,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        start.Environment["PSExecutionPolicyPreference"] = "Restricted";
        start.Environment["POWERSCRIPTS_MXC_WORKSPACE"] = workspace;
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await child.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
            }
        }

        Assert.AreEqual(0, child.ExitCode, await stderr);
        return await stdout;
    }
}
