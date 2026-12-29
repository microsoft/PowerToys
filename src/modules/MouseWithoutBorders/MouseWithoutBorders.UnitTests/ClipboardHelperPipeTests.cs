// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class ClipboardHelperPipeTests
{
    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MatchedAppAndHelperExchangeSyntheticData(bool startClientBeforeServer)
    {
        var result = await RunPairAsync("PowerToys.MouseWithoutBorders.exe", "PowerToys.MouseWithoutBordersHelper.exe", startClientBeforeServer: startClientBeforeServer);

        Assert.AreEqual(0, result.ServerExit, result.ServerOutput);
        Assert.AreEqual(0, result.ClientExit, result.ClientOutput);
        StringAssert.Contains(result.ServerOutput, "accepted;calls:1");
        StringAssert.Contains(result.ClientOutput, "synthetic-handoff");
    }

    [DataTestMethod]
    [DataRow("OtherHelper.exe", null, null, "wrong-image")]
    [DataRow("PowerToys.MouseWithoutBordersHelper.exe", "S-1-5-18", null, "wrong-user")]
    [DataRow("PowerToys.MouseWithoutBordersHelper.exe", null, "-1", "wrong-session")]
    public async Task AppRejectsOtherParticipantsBeforeDispatch(string helperName, string? user, string? session, string reason)
    {
        using var identity = WindowsIdentity.GetCurrent();
        Assert.IsFalse(identity.IsSystem, "The disposable fixture must run as a normal user.");
        var result = await RunPairAsync("PowerToys.MouseWithoutBorders.exe", helperName, user, session);

        Assert.AreEqual(3, result.ServerExit, result.ServerOutput);
        StringAssert.Contains(result.ServerOutput, $"rejected:{reason};calls:0");
        Assert.AreNotEqual(0, result.ClientExit, result.ClientOutput);
    }

    [TestMethod]
    public async Task HelperRejectsOtherServerBeforeSendingData()
    {
        var result = await RunPairAsync("OtherApp.exe", "PowerToys.MouseWithoutBordersHelper.exe", capture: true);

        Assert.AreNotEqual(0, result.ClientExit, result.ClientOutput);
        StringAssert.Contains(result.ClientOutput, "connection rejected: wrong-image");
        Assert.AreEqual(0, result.ServerExit, result.ServerOutput);
        StringAssert.Contains(result.ServerOutput, "bytes:0");
    }

    [TestMethod]
    public async Task ExistingPipeInstanceCannotBeReplaced()
    {
        string executable = Path.Combine(AppContext.BaseDirectory, "ClipboardHelper.PipeTestHost", "ClipboardHelper.PipeTestHost.exe");
        string pipe = $"PowerToys.ClipboardFixture.{Guid.NewGuid():N}";
        using var server = StartFixture(executable, "capture", pipe);
        Process? secondServer = null;
        try
        {
            Assert.AreEqual("ready", await server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
            secondServer = StartFixture(executable, "capture", pipe);
            var secondOutput = secondServer.StandardOutput.ReadToEndAsync();
            await secondServer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(4, secondServer.ExitCode, await secondOutput);
            StringAssert.Contains(await secondOutput, "Win32Exception");

            using (var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                await client.ConnectAsync(5000);
            }

            await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, server.ExitCode, await server.StandardOutput.ReadToEndAsync());
        }
        finally
        {
            StopFixture(secondServer);
            StopFixture(server);
            secondServer?.Dispose();
        }
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task MatchedAppAndHelperExchangeSyntheticDataThroughNtfsJunction(bool launchServerThroughJunction, bool launchClientThroughJunction)
    {
        string fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "ClipboardHelper.PipeTestHost");
        string junctionRoot = Path.Combine(AppContext.BaseDirectory, Path.GetRandomFileName());
        try
        {
            await CreateDirectoryJunctionAsync(junctionRoot, fixtureDirectory);
            var result = await RunPairAsync(
                "PowerToys.MouseWithoutBorders.exe",
                "PowerToys.MouseWithoutBordersHelper.exe",
                serverLaunchDirectory: launchServerThroughJunction ? junctionRoot : fixtureDirectory,
                clientLaunchDirectory: launchClientThroughJunction ? junctionRoot : fixtureDirectory);

            Assert.AreEqual(0, result.ServerExit, result.ServerOutput);
            Assert.AreEqual(0, result.ClientExit, result.ClientOutput);
            StringAssert.Contains(result.ServerOutput, "accepted;calls:1");
            StringAssert.Contains(result.ClientOutput, "synthetic-handoff");
        }
        finally
        {
            if (Directory.Exists(junctionRoot))
            {
                Directory.Delete(junctionRoot, recursive: false);
            }
        }
    }

    private static async Task<(int ServerExit, string ServerOutput, int ClientExit, string ClientOutput)> RunPairAsync(
        string serverName,
        string clientName,
        string? user = null,
        string? session = null,
        bool capture = false,
        bool startClientBeforeServer = false,
        string? serverLaunchDirectory = null,
        string? clientLaunchDirectory = null)
    {
        string fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "ClipboardHelper.PipeTestHost");
        string executable = Path.Combine(fixtureDirectory, "ClipboardHelper.PipeTestHost.exe");
        string serverExecutable = Path.Combine(fixtureDirectory, serverName);
        string clientExecutable = Path.Combine(fixtureDirectory, clientName);
        string serverLaunchExecutable = Path.Combine(serverLaunchDirectory ?? fixtureDirectory, serverName);
        string clientLaunchExecutable = Path.Combine(clientLaunchDirectory ?? fixtureDirectory, clientName);
        File.Copy(executable, serverExecutable, true);
        File.Copy(executable, clientExecutable, true);
        string pipe = $"PowerToys.ClipboardFixture.{Guid.NewGuid():N}";
        using var identity = WindowsIdentity.GetCurrent();
        using var currentProcess = Process.GetCurrentProcess();
        Process? server = null;
        Process? client = null;
        StreamReader? serverStdout = null;
        StreamReader? clientStdout = null;
        try
        {
            if (startClientBeforeServer)
            {
                client = StartFixture(clientLaunchExecutable, "client", pipe);
                clientStdout = client.StandardOutput;
                Assert.AreEqual("connecting", await clientStdout.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
                await Task.Delay(TimeSpan.FromSeconds(6));
            }

            server = StartFixture(
                serverLaunchExecutable,
                capture ? "capture" : "server",
                pipe,
                user ?? identity.User!.Value,
                session ?? currentProcess.SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            serverStdout = server.StandardOutput;
            Assert.AreEqual("ready", await serverStdout.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
            if (client == null)
            {
                client = StartFixture(clientLaunchExecutable, "client", pipe);
                clientStdout = client.StandardOutput;
            }

            var clientOutput = clientStdout!.ReadToEndAsync();
            var serverOutput = serverStdout.ReadToEndAsync();
            await Task.WhenAll(server.WaitForExitAsync(), client.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(20));
            return (server.ExitCode, await serverOutput, client.ExitCode, await clientOutput);
        }
        finally
        {
            StopFixture(client);
            StopFixture(server);
            clientStdout?.Dispose();
            serverStdout?.Dispose();
            client?.Dispose();
            server?.Dispose();
            File.Delete(serverExecutable);
            File.Delete(clientExecutable);
        }
    }

    private static async Task CreateDirectoryJunctionAsync(string junctionPath, string targetPath)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = "/d /v:off /c mklink /J \"%PT_JUNCTION_LINK%\" \"%PT_JUNCTION_TARGET%\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment["PT_JUNCTION_LINK"] = junctionPath;
        startInfo.Environment["PT_JUNCTION_TARGET"] = targetPath;

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("cmd.exe did not start.");
        using var standardOutput = process.StandardOutput;
        using var standardError = process.StandardError;
        var stdoutTask = standardOutput.ReadToEndAsync();
        var stderrTask = standardError.ReadToEndAsync();
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask, process.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }

            Assert.Fail("mklink /J did not complete within timeout.");
        }

        Assert.AreEqual(0, process.ExitCode, $"mklink /J failed: {await stdoutTask} {await stderrTask}");
    }

    private static Process StartFixture(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("The fixture process did not start.");
    }

    private static void StopFixture(Process? process)
    {
        if (process != null && !process.HasExited)
        {
            _ = process.CloseMainWindow();
            if (!process.WaitForExit(1000))
            {
                process.Kill();
                Assert.IsTrue(process.WaitForExit(5000), $"Fixture PID {process.Id} did not exit.");
            }
        }
    }
}
