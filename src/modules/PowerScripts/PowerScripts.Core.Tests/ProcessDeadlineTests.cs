// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerScripts.Core.Security;

namespace PowerScripts.Core.Tests;

[TestClass]
public sealed class ProcessDeadlineTests
{
    [TestMethod]
    public async Task TerminatingJobStopsAChildEvenAfterItsParentExited()
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "session-host", "SessionHost.exe"))
        {
            ArgumentList = { "job-parent" },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        using var job = new ScriptProcessJob();
        using var parent = Process.Start(start)!;
        try
        {
            Assert.IsTrue(job.TryAttach(parent.Handle));
            parent.StandardInput.WriteLine("start");
            var id = await parent.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var child = Process.GetProcessById(int.Parse(id!, System.Globalization.CultureInfo.InvariantCulture));
            parent.StandardInput.Close();
            await parent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(child.HasExited);

            job.Terminate();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsTrue(child.HasExited);
        }
        finally
        {
            if (!parent.HasExited)
            {
                parent.Kill(entireProcessTree: true);
            }
        }
    }

    [TestMethod]
    public void OrdinaryLauncherStopsChildHoldingOutputAfterParentExit()
    {
        var start = EchoHelper("job-parent");
        var path = Path.GetTempFileName();
        try
        {
            start.ArgumentList.Add(path);
            var result = ProcessRunner.SecureLauncher.Run(start, "start\n", 3000);
            Assert.AreEqual(124, result.ExitCode, result.StdErr);
            var id = int.Parse(File.ReadAllText(path), System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                using var child = Process.GetProcessById(id);
                Assert.IsTrue(child.WaitForExit(2000), "The child survived the launcher's deadline.");
            }
            catch (ArgumentException)
            {
                // Windows has already released the child's process ID.
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".parent");
        }
    }

    [TestMethod]
    public void TimeoutIncludesWritingInputToAnOrdinarySlowReader()
    {
        var start = EchoHelper("slow-echo-stdin");
        var elapsed = Stopwatch.StartNew();
        var result = ProcessRunner.SecureLauncher.Run(start, new string('a', 256 * 1024), 500);
        Assert.AreEqual(124, result.ExitCode, result.StdErr);
        Assert.IsTrue(elapsed.Elapsed < TimeSpan.FromSeconds(8), $"Waited {elapsed.Elapsed} for a 500 ms deadline.");
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(10000)]
    public void CapturesBothStreamsAndDeliversInputEof(int timeoutMs)
    {
        var text = new string('b', 32 * 1024);
        var result = ProcessRunner.SecureLauncher.Run(EchoHelper("echo-stdin"), text, timeoutMs);
        Assert.AreEqual(0, result.ExitCode, result.StdErr);
        Assert.AreEqual(text, result.StdOut);
        Assert.AreEqual("done", result.StdErr);
    }

    [TestMethod]
    public void TimeoutIncludesOutputEofEvenWhenExitAlreadySucceeded()
    {
        using var pipe = new AnonymousPipeServerStream(PipeDirection.In);
        using var output = new StreamReader(pipe);
        using var error = new StreamReader(Stream.Null);
        using var fallback = new Timer(_ => pipe.DisposeLocalCopyOfClientHandle(), null, TimeSpan.FromSeconds(8), Timeout.InfiniteTimeSpan);

        var result = ProcessPipeCapture.Collect(output, error, null, null, 250, _ => true, () => 0, () => { });
        Assert.AreEqual(124, result.ExitCode);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void OversizedCaptureFailsWithoutReturningPartialContent(bool onStdout)
    {
        using var data = new MemoryStream("abc"u8.ToArray());
        using var output = new StreamReader(onStdout ? data : Stream.Null);
        using var error = new StreamReader(onStdout ? Stream.Null : data);
        var stopped = false;
        var result = ProcessPipeCapture.Collect(output, error, null, null, 0, _ => true, () => 0, () => stopped = true, 2, 2);
        Assert.IsTrue(stopped);
        Assert.AreEqual(2, result.ExitCode);
        Assert.AreEqual(string.Empty, result.StdOut);
        StringAssert.Contains(result.StdErr, "capture limit");
    }

    private static ProcessStartInfo EchoHelper(string mode)
    {
        if (ProcessElevation.IsElevated)
        {
            Assert.Inconclusive("Ordinary process deadline tests require a non-elevated test host.");
        }

        return new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "session-host", "SessionHost.exe")) { ArgumentList = { mode } };
    }
}
