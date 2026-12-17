// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinRT;

namespace Microsoft.CommandPalette.Extensions.Toolkit.UnitTests;

[TestClass]
public class WinRTMarshallingTests
{
    private const string ChildProcessVariable = "POWERTOYS_TEST_WINRT_MARSHALING_CHILD";

    [TestMethod]
    [DataRow(typeof(CommandItem))]
    [DataRow(typeof(IconData))]
    [DataRow(typeof(FallbackQueryResult))]
    public void ToolkitTypesExposeGeneratedWinRTMetadata(Type type)
    {
        Assert.IsTrue(type.IsDefined(typeof(WinRTExposedTypeAttribute), inherit: false), $"{type.Name} requires generated WinRT marshalling metadata.");
    }

    [TestMethod]
    public async Task FallbackLoadMoreMarshalsWithoutDynamicCode()
    {
        if (Environment.GetEnvironmentVariable(ChildProcessVariable) == "1")
        {
            Assert.IsFalse(RuntimeFeature.IsDynamicCodeSupported, "The child runner must have dynamic code disabled.");

            using var snapshot = new FallbackQueryResult(
                "query",
                "first",
                [],
                true,
                static (_, _, _) => Task.FromResult<IFallbackCommandResult>(new FallbackQueryResult("query", "more", [])));
            using var marshaler = MarshalInterface<IFallbackCommandResult>.CreateMarshaler(snapshot);

            // The ABI call requires a COM wrapper for the returned async adapter.
            var operation = ABI.Microsoft.CommandPalette.Extensions.IFallbackCommandResultMethods.LoadMoreItemsAsync(marshaler, 1);
            var result = await operation;
            Assert.AreEqual("more", result.QueryId);
            return;
        }

        var assemblyPath = typeof(WinRTMarshallingTests).Assembly.Location;
        var runtimeConfig = JsonNode.Parse(await File.ReadAllTextAsync(Path.ChangeExtension(assemblyPath, ".runtimeconfig.json")))!;
        runtimeConfig["runtimeOptions"]!["configProperties"]!["System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported"] = false;

        var configPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.runtimeconfig.json");
        try
        {
            await File.WriteAllTextAsync(configPath, runtimeConfig.ToJsonString());

            var dotnet = Path.GetFullPath(@"..\..\..\dotnet.exe", RuntimeEnvironment.GetRuntimeDirectory());
            var startInfo = new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                ArgumentList =
                {
                    "exec", "--runtimeconfig", configPath, assemblyPath,
                    "--filter", $"FullyQualifiedName={typeof(WinRTMarshallingTests).FullName}.{nameof(FallbackLoadMoreMarshalsWithoutDynamicCode)}",
                    "--minimum-expected-tests", "1",
                    "--no-ansi", "--no-progress",
                },
                Environment = { [ChildProcessVariable] = "1" },
            };

            using var process = Process.Start(startInfo)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill();
                Assert.Fail("The async marshaling test subprocess timed out.");
            }

            Assert.AreEqual(0, process.ExitCode, $"{await output}{await error}");
        }
        finally
        {
            File.Delete(configPath);
        }
    }
}
